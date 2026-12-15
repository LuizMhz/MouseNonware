namespace MouseNonware.Engine.Profiles;

/// <summary>
/// Regras para comparar uma entrada da configuração ("chrome.exe") com o programa em foco.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Sem barra: compara só o NOME do executável ("chrome.exe" vale em qualquer pasta).</item>
/// <item>Com barra: compara o CAMINHO completo ("C:\Jogos\jogo.exe").</item>
/// <item>Sem extensão: ".exe" é acrescentado ("chrome" = "chrome.exe").</item>
/// <item>Maiúsculas e minúsculas não importam (o Windows também não diferencia).</item>
/// </list>
/// </remarks>
public static class AppMatcher
{
    /// <summary>Padroniza a entrada (sem espaços nas pontas, com ".exe", barras invertidas).</summary>
    public static string Normalize(string entry)
    {
        string trimmed = entry.Trim().Trim('"').Replace('/', '\\');
        return Path.HasExtension(trimmed) ? trimmed : trimmed + ".exe";
    }

    public static bool IsPath(string normalizedEntry) => normalizedEntry.Contains('\\');

    public static bool Matches(string normalizedEntry, ForegroundApp app) =>
        IsPath(normalizedEntry)
            ? string.Equals(normalizedEntry, app.FullPath, StringComparison.OrdinalIgnoreCase)
            : string.Equals(normalizedEntry, app.ExecutableName, StringComparison.OrdinalIgnoreCase);
}
