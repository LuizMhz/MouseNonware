using System.Text.Json;
using System.Text.Json.Nodes;

namespace MouseNonware.Storage;

/// <summary>Arquivo de um perfil exportado: o perfil e as macros que ele usa.</summary>
public sealed class ProfileExportDocument
{
    public const string ProfileKind = "mouseNonwareProfile";

    public int FormatVersion { get; set; } = ConfigDocument.CurrentFormatVersion;

    /// <summary>Marca o tipo do arquivo, para não confundir com um config.json inteiro.</summary>
    public string Kind { get; set; } = ProfileKind;

    public ProfileDocument Profile { get; set; } = new();

    public List<MacroDocument> Macros { get; set; } = [];
}

/// <summary>Resultado de importar um perfil.</summary>
/// <param name="Document">Cópia da configuração JÁ com o perfil novo (a original não é alterada).</param>
/// <param name="ProfileName">Nome com que o perfil entrou (pode ter ganhado um número).</param>
/// <param name="Messages">O que foi ajustado (nomes repetidos, programas já usados...).</param>
public sealed record ProfileImportResult(ConfigDocument Document, string ProfileName, IReadOnlyList<string> Messages);

/// <summary>
/// Importa e exporta perfis. Tudo aqui é "puro" (texto entra, texto sai): quem lê e grava
/// arquivos é a interface, e o resultado da importação só vale depois de salvo.
/// </summary>
public static class ProfileTransfer
{
    /// <summary>Perfis do mouse indicado (Fase 6: cada cartão tem os seus); o primeiro, se o índice não existir.</summary>
    private static List<ProfileDocument> ProfilesOf(ConfigDocument document, int mouseIndex) =>
        mouseIndex > 0 && mouseIndex < document.Mice.Count ? document.Mice[mouseIndex].Profiles : document.Profiles;

    /// <summary>Gera o JSON de um perfil, com as macros que ele usa (e só elas).</summary>
    public static string ExportProfile(ConfigDocument document, string profileName, int mouseIndex = 0)
    {
        ProfileDocument profile = ProfilesOf(document, mouseIndex).FirstOrDefault(p => NameEquals(p.Name, profileName))
            ?? throw new ArgumentException($"Perfil \"{profileName}\" não encontrado.", nameof(profileName));

        var used = new HashSet<string>(MacroReferences(profile).Select(m => m.Macro.Trim()), StringComparer.OrdinalIgnoreCase);
        var export = new ProfileExportDocument
        {
            Profile = profile,
            Macros = [.. document.Macros.Where(m => used.Contains(m.Name.Trim()))],
        };
        return JsonSerializer.Serialize(export, ConfigSerializer.Options);
    }

    /// <summary>
    /// Acrescenta o perfil do arquivo no FIM da lista (nunca substitui o padrão).
    /// </summary>
    /// <remarks>
    /// Conflitos são resolvidos sem perder nada:
    /// <list type="bullet">
    /// <item>perfil com nome já usado: ganha " (2)", " (3)"...;</item>
    /// <item>macro com o mesmo nome e os mesmos passos: reaproveitada;</item>
    /// <item>macro com o mesmo nome e passos diferentes: entra como "Nome (importada)", e as
    /// regras do perfil importado passam a apontar para ela.</item>
    /// </list>
    /// </remarks>
    /// <exception cref="ConfigFormatException">O texto não é um perfil exportado válido.</exception>
    public static ProfileImportResult ImportProfile(ConfigDocument target, string json, int mouseIndex = 0)
    {
        JsonObject root = ConfigSerializer.ParseObject(json);
        string? kind = (ConfigMigrations.Find(root, "kind") as JsonValue)?.TryGetValue(out string? k) == true ? k : null;
        if (kind != ProfileExportDocument.ProfileKind)
        {
            throw new ConfigFormatException(ConfigMigrations.Find(root, "profiles") is not null || ConfigMigrations.Find(root, "mice") is not null
                ? "Este arquivo é uma configuração inteira, não um perfil. Use \"Importar configuração\"."
                : "Este arquivo não é um perfil exportado do MouseNonware.");
        }

        int version = ConfigSerializer.ReadVersion(root);
        if (version > ConfigDocument.CurrentFormatVersion)
        {
            throw new ConfigFormatException($"O perfil foi exportado por uma versão mais nova do app (formato {version}).");
        }

        var messages = new List<string>();
        if (version < 3)
        {
            // Perfil exportado por uma versão antiga: a mesma conversão do config.json (formato 2 → 3).
            JsonArray profiles = ConfigMigrations.Find(root, "profile") is JsonObject p ? [p.DeepClone()] : [];
            JsonArray macros = (JsonArray)ConfigMigrations.GetOrAddArray(root, "macros");
            MacroModeMigration.Migrate(profiles, macros, messages);
            if (profiles.FirstOrDefault() is JsonObject converted)
            {
                ConfigMigrations.Take(root, "profile");
                root["profile"] = converted.DeepClone();
            }
        }

        ProfileExportDocument import = ConfigSerializer.ToDocument<ProfileExportDocument>(root);
        ConfigDocument result = ConfigSerializer.Clone(target);

        // 1) Macros: reaproveita iguais, renomeia as diferentes.
        var renamed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (MacroDocument macro in import.Macros)
        {
            string name = macro.Name.Trim();
            MacroDocument? existing = result.Macros.FirstOrDefault(m => NameEquals(m.Name, name));
            if (existing is null)
            {
                result.Macros.Add(macro);
            }
            else if (!SameMacro(existing, macro))
            {
                string newName = UniqueName($"{name} (importada)", result.Macros.Select(m => m.Name));
                macro.Name = newName;
                result.Macros.Add(macro);
                renamed[name] = newName;
                messages.Add($"Já existia uma macro \"{name}\" diferente; a importada se chama \"{newName}\".");
            }
        }

        foreach (MacroActionDocument reference in MacroReferences(import.Profile))
        {
            if (renamed.TryGetValue(reference.Macro.Trim(), out string? newName))
            {
                reference.Macro = newName;
            }
        }

        // 2) Nome do perfil.
        string profileName = string.IsNullOrWhiteSpace(import.Profile.Name) ? "Perfil importado" : import.Profile.Name.Trim();
        string uniqueName = UniqueName(profileName, ProfilesOf(result, mouseIndex).Select(p => p.Name));
        if (uniqueName != profileName)
        {
            messages.Add($"Já existia um perfil \"{profileName}\"; o importado se chama \"{uniqueName}\".");
        }

        import.Profile.Name = uniqueName;

        // 3) Avisos sobre programas (o perfil importado entra por último, então perde empates).
        foreach (string app in import.Profile.Apps)
        {
            ProfileDocument? owner = ProfilesOf(result, mouseIndex).Skip(1).FirstOrDefault(p => p.Apps.Contains(app, StringComparer.OrdinalIgnoreCase));
            if (owner is not null)
            {
                messages.Add($"{app} já pertence ao perfil \"{owner.Name}\", que vem antes e tem prioridade.");
            }

            if (result.ExcludedApps.Contains(app, StringComparer.OrdinalIgnoreCase))
            {
                messages.Add($"{app} está na lista de exclusão; o app continua desligado nele.");
            }
        }

        if (ProfilesOf(result, mouseIndex).Count == 0)
        {
            messages.Add("Não havia perfis; o importado virou o perfil padrão.");
        }
        else if (import.Profile.Apps.Count == 0)
        {
            messages.Add($"O perfil \"{uniqueName}\" não tem programas em \"apps\"; edite a lista para ele ser usado.");
        }

        ProfilesOf(result, mouseIndex).Add(import.Profile);
        return new ProfileImportResult(result, uniqueName, messages);
    }

    /// <summary>Todas as ações "macro" do perfil (inclusive as de clique longo).</summary>
    private static IEnumerable<MacroActionDocument> MacroReferences(ProfileDocument profile) =>
        profile.Layers
            .SelectMany(layer => layer.Bindings)
            .SelectMany(binding => new[] { binding.Action, binding.LongAction })
            .OfType<MacroActionDocument>();

    /// <summary>Mesmos passos e mesmo modo (o nome é comparado à parte).</summary>
    private static bool SameMacro(MacroDocument a, MacroDocument b)
    {
        string Content(MacroDocument m) => JsonSerializer.Serialize(
            new MacroDocument
            {
                Mode = string.Equals(m.Mode, "once", StringComparison.OrdinalIgnoreCase) ? null : m.Mode?.Trim().ToLowerInvariant(),
                RepeatIntervalMs = m.Mode is null || string.Equals(m.Mode, "once", StringComparison.OrdinalIgnoreCase) ? null : m.RepeatIntervalMs ?? 100,
                Steps = m.Steps,
                OnPress = m.OnPress,
                WhileHolding = m.WhileHolding,
                OnRelease = m.OnRelease,
            },
            ConfigSerializer.Options);
        return Content(a) == Content(b);
    }

    private static bool NameEquals(string? a, string? b) =>
        string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);

    private static string UniqueName(string wanted, IEnumerable<string> existing)
    {
        var taken = new HashSet<string>(existing.Select(n => n.Trim()), StringComparer.OrdinalIgnoreCase);
        if (!taken.Contains(wanted))
        {
            return wanted;
        }

        for (int n = 2; ; n++)
        {
            string candidate = $"{wanted} ({n})";
            if (!taken.Contains(candidate))
            {
                return candidate;
            }
        }
    }
}
