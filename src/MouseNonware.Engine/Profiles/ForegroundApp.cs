namespace MouseNonware.Engine.Profiles;

/// <summary>Programa em primeiro plano.</summary>
/// <param name="ProcessId">Número do processo (PID).</param>
/// <param name="ExecutableName">Só o nome do arquivo, ex.: "chrome.exe". Nulo se desconhecido.</param>
/// <param name="FullPath">Caminho completo do executável. Nulo quando o Windows não deixa ler
/// (ex.: alguns processos protegidos); nesse caso só o nome está disponível.</param>
public sealed record ForegroundApp(int ProcessId, string? ExecutableName, string? FullPath)
{
    public static ForegroundApp Unknown { get; } = new(0, null, null);

    public override string ToString() => ExecutableName ?? "(desconhecido)";
}
