using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace MouseNonware.Storage;

/// <summary>Converte <see cref="ConfigDocument"/> de e para texto JSON, com controle de versão.</summary>
public static class ConfigSerializer
{
    public static JsonSerializerOptions Options { get; } = new()
    {
        WriteIndented = true,
        // Escreve "Ctrl+C" e acentos como texto normal (o padrão escaparia para "Ctrl\u002BC").
        // Seguro aqui porque o arquivo é local e nunca vai parar dentro de uma página HTML.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip, // o usuário pode comentar o arquivo com //
        AllowTrailingCommas = true,
        // Aceita o "type" da ação em qualquer posição do objeto (o padrão exige que venha primeiro).
        AllowOutOfOrderMetadataProperties = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string Serialize(ConfigDocument document) => JsonSerializer.Serialize(document, Options);

    /// <summary>Lê o JSON, verifica a versão e aplica migrações se o arquivo for antigo.</summary>
    /// <exception cref="ConfigFormatException">JSON inválido ou versão não suportada.</exception>
    public static ConfigDocument Deserialize(string json) => Deserialize(json, out _);

    /// <summary>Cópia independente (para a interface editar sem mexer no original).</summary>
    public static ConfigDocument Clone(ConfigDocument document) => Deserialize(Serialize(document));

    /// <param name="originalVersion">Versão que estava no arquivo (menor que a atual = foi migrado).</param>
    public static ConfigDocument Deserialize(string json, out int originalVersion) =>
        Deserialize(json, out originalVersion, out _);

    /// <param name="migrationNotes">O que a conversão de um formato antigo mudou (vazio se não converteu).</param>
    public static ConfigDocument Deserialize(string json, out int originalVersion, out IReadOnlyList<string> migrationNotes)
    {
        JsonObject obj = ParseObject(json);
        originalVersion = ReadVersion(obj);
        if (originalVersion > ConfigDocument.CurrentFormatVersion)
        {
            throw new ConfigFormatException(
                $"O arquivo usa o formato versão {originalVersion}, mais novo que o suportado por esta versão do app ({ConfigDocument.CurrentFormatVersion}).");
        }

        var notes = new List<string>();
        ConfigMigrations.MigrateToCurrent(obj, originalVersion, notes);
        migrationNotes = notes;
        return ToDocument<ConfigDocument>(obj);
    }

    internal static JsonObject ParseObject(string json)
    {
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
            });
        }
        catch (JsonException ex)
        {
            throw new ConfigFormatException($"O arquivo não é um JSON válido: {ex.Message}", ex);
        }

        return root as JsonObject
            ?? throw new ConfigFormatException("O arquivo deveria conter um objeto JSON { ... }.");
    }

    internal static T ToDocument<T>(JsonObject obj)
        where T : class
    {
        try
        {
            return obj.Deserialize<T>(Options) ?? throw new ConfigFormatException("O arquivo está vazio.");
        }
        catch (JsonException ex)
        {
            throw new ConfigFormatException($"Formato inesperado no arquivo: {ex.Message}", ex);
        }
    }

    internal static int ReadVersion(JsonObject obj)
    {
        JsonNode? node = ConfigMigrations.Find(obj, "formatVersion");
        if (node is JsonValue value && value.TryGetValue(out int version) && version >= 1)
        {
            return version;
        }

        throw new ConfigFormatException("Campo \"formatVersion\" ausente ou inválido.");
    }
}

/// <summary>
/// Migrações entre versões do formato. Cada migração transforma o JSON da versão N para N+1,
/// e elas são aplicadas em sequência até chegar na versão atual.
/// </summary>
/// <remarks>
/// As migrações trabalham no JSON "cru" (JsonObject), ANTES de virar classes C#. Assim as
/// classes só precisam conhecer o formato atual, e cada versão antiga tem um único passo de
/// conversão, fácil de testar.
/// </remarks>
internal static class ConfigMigrations
{
    public static void MigrateToCurrent(JsonObject root, int fromVersion, List<string> notes)
    {
        if (fromVersion < 2)
        {
            MigrateV1ToV2(root);
        }

        if (fromVersion < 3)
        {
            MacroModeMigration.Migrate(
                Find(root, "profiles") as JsonArray ?? [],
                GetOrAddArray(root, "macros"),
                notes);
            Take(root, "formatVersion");
            root["formatVersion"] = 3;
        }

        if (fromVersion < 4)
        {
            MigrateV3ToV4(root, notes);
        }

        // Próxima versão: if (fromVersion < 5) { ... }
    }

    /// <summary>
    /// v3 → v4 (Fase 6): os perfis passam a pertencer a um mouse. A configuração inteira vira o
    /// cartão "Mouse genérico", sem aparelho ligado, então continua valendo para qualquer mouse.
    /// </summary>
    private static void MigrateV3ToV4(JsonObject root, List<string> notes)
    {
        JsonNode profiles = Take(root, "profiles") ?? new JsonArray();
        var mouse = new JsonObject
        {
            ["id"] = MouseDocument.NewId(),
            ["name"] = MouseDocument.GenericName,
            ["model"] = MouseCatalogIds.Generic,
            ["devices"] = new JsonArray(),
            ["profiles"] = profiles,
        };

        Take(root, "mice");
        root["mice"] = new JsonArray(mouse);
        notes.Add($"Seus perfis agora ficam no cartão \"{MouseDocument.GenericName}\", que vale para qualquer mouse até você ligar um aparelho a ele.");
        Take(root, "formatVersion");
        root["formatVersion"] = 4;
    }

    /// <summary>A lista com esse nome (criando uma vazia se não existir).</summary>
    public static JsonArray GetOrAddArray(JsonObject obj, string name)
    {
        if (Find(obj, name) is JsonArray existing)
        {
            return existing;
        }

        Take(obj, name);
        var created = new JsonArray();
        obj[name] = created;
        return created;
    }

    /// <summary>
    /// v1 → v2: a lista "bindings" vira a camada "Base" do perfil "Padrão", e a lista de
    /// exclusão nasce com os jogos sugeridos.
    /// </summary>
    private static void MigrateV1ToV2(JsonObject root)
    {
        JsonNode bindings = Take(root, "bindings") ?? new JsonArray();
        var baseLayer = new JsonObject
        {
            ["name"] = LayerDocument.BaseName,
            ["bindings"] = bindings,
        };
        var profile = new JsonObject
        {
            ["name"] = ProfileDocument.DefaultName,
            ["apps"] = new JsonArray(),
            ["layers"] = new JsonArray(baseLayer),
        };

        root["profiles"] = new JsonArray(profile);
        if (Find(root, "excludedApps") is null)
        {
            root["excludedApps"] = new JsonArray([.. ConfigDocument.DefaultExcludedApps.Select(app => (JsonNode)app)]);
        }

        Take(root, "formatVersion");
        root["formatVersion"] = 2;
    }

    /// <summary>Procura uma propriedade sem diferenciar maiúsculas (o leitor também não diferencia).</summary>
    public static JsonNode? Find(JsonObject obj, string name) =>
        obj.FirstOrDefault(p => string.Equals(p.Key, name, StringComparison.OrdinalIgnoreCase)).Value;

    /// <summary>Remove a propriedade e devolve o valor (solto, pronto para ir para outro lugar).</summary>
    public static JsonNode? Take(JsonObject obj, string name)
    {
        string? key = obj.FirstOrDefault(p => string.Equals(p.Key, name, StringComparison.OrdinalIgnoreCase)).Key;
        if (key is null)
        {
            return null;
        }

        JsonNode? value = obj[key];
        obj.Remove(key);
        return value;
    }
}

public sealed class ConfigFormatException : Exception
{
    public ConfigFormatException(string message)
        : base(message)
    {
    }

    public ConfigFormatException(string message, Exception inner)
        : base(message, inner)
    {
    }
}
