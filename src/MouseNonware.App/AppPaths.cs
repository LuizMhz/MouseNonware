using System.IO;

namespace MouseNonware.App;

/// <summary>Pastas do app: %AppData%\MouseNonware (configuração) e ...\logs.</summary>
public static class AppPaths
{
    /// <summary>
    /// Pasta da configuração. A variável de ambiente <c>MOUSENONWARE_HOME</c> troca a pasta: usada nos
    /// testes da interface, para nunca mexer na configuração real de quem está testando.
    /// </summary>
    public static string Root { get; } = Environment.GetEnvironmentVariable("MOUSENONWARE_HOME") is { Length: > 0 } home
        ? Path.GetFullPath(home)
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MouseNonware");

    public static string ConfigFile { get; } = Path.Combine(Root, "config.json");

    /// <summary>Preferências da interface (ex.: o que o X faz), separadas da configuração dos botões.</summary>
    public static string PreferencesFile { get; } = Path.Combine(Root, "preferences.json");

    public static string LogsDirectory { get; } = Path.Combine(Root, "logs");

    /// <summary>Fase 7: versão e notas da última atualização instalada.</summary>
    public static string LastUpdateFile { get; } = Path.Combine(Root, "ultima-atualizacao.json");

    public static void EnsureCreated()
    {
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(LogsDirectory);
    }
}
