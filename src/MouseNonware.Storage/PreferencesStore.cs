using System.Text.Json;
using System.Text.Json.Serialization;

namespace MouseNonware.Storage;

/// <summary>O que acontece ao fechar a janela principal (X ou Alt+F4).</summary>
public enum CloseAction
{
    /// <summary>Pergunta (só até o usuário escolher; a escolha fica guardada).</summary>
    Ask,

    /// <summary>Fecha a janela e o app continua funcionando em segundo plano.</summary>
    RunInBackground,

    /// <summary>Encerra o app (os remapeamentos param).</summary>
    Exit,
}

/// <summary>Visual da janela (Fase 5): os três temas têm a mesma estrutura e mudam só a aparência.</summary>
public enum AppTheme
{
    /// <summary>B · Estúdio: hardware, foco de luz atrás do mouse, ciano (padrão).</summary>
    Estudio,

    /// <summary>A · Grafite: sóbrio e preciso, azul.</summary>
    Grafite,

    /// <summary>C · Aurora: macio, cartões arredondados, violeta.</summary>
    Aurora,
}

/// <summary>
/// Preferências da própria interface, guardadas em <c>preferences.json</c>, separado do <c>config.json</c>.
/// </summary>
/// <remarks>
/// Ficam separadas porque valem na hora (não passam pelo "Salvar e aplicar"), não fazem parte dos
/// perfis e não devem ir junto quando você exporta ou importa a configuração.
/// </remarks>
public sealed class Preferences
{
    public const int CurrentFormatVersion = 1;

    public int FormatVersion { get; set; } = CurrentFormatVersion;

    public CloseAction CloseAction { get; set; } = CloseAction.Ask;

    /// <summary>Tema da janela (Opções → Aparência). Arquivos antigos, sem este campo, ficam com o padrão.</summary>
    public AppTheme Theme { get; set; } = AppTheme.Estudio;

    /// <summary>Fase 7: procurar e instalar a versão nova sozinho ao abrir (Opções → Atualizações).</summary>
    public bool AutoUpdate { get; set; } = true;
}

/// <summary>Lê e grava o <see cref="Preferences"/>. Nunca falha ao ler: na dúvida, usa os padrões.</summary>
public sealed class PreferencesStore(string filePath)
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }, // "runInBackground"
    };

    public string FilePath { get; } = filePath;

    /// <summary>
    /// Lê o arquivo. Se ele não existe, está corrompido ou é de uma versão mais nova, devolve os
    /// padrões: são só preferências, e o pior caso é o app perguntar de novo.
    /// </summary>
    public Preferences Load()
    {
        try
        {
            if (!File.Exists(FilePath))
            {
                return new Preferences();
            }

            Preferences? loaded = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(FilePath), Options);
            return loaded is null || loaded.FormatVersion > Preferences.CurrentFormatVersion
                ? new Preferences()
                : loaded;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return new Preferences();
        }
    }

    /// <summary>Grava num arquivo temporário e troca no fim, para nunca deixar um arquivo pela metade.</summary>
    public void Save(Preferences preferences)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(FilePath))!);
        string temp = FilePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(preferences, Options));
        File.Move(temp, FilePath, overwrite: true);
    }
}
