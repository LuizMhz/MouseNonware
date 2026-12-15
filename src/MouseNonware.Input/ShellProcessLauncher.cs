using System.Diagnostics;
using MouseNonware.Engine.Abstractions;

namespace MouseNonware.Input;

/// <summary>
/// Abre programas, arquivos, pastas e URLs pelo shell do Windows (o mesmo que dar dois cliques
/// no Explorer). Aceita variáveis de ambiente, ex.: %USERPROFILE%\Downloads.
/// </summary>
public sealed class ShellProcessLauncher : IProcessLauncher
{
    public void Launch(string target, string? arguments)
    {
        var info = new ProcessStartInfo
        {
            FileName = Environment.ExpandEnvironmentVariables(target),
            Arguments = arguments ?? "",
            UseShellExecute = true, // necessário para URLs e arquivos (abre com o programa padrão)
        };

        using Process? _ = Process.Start(info);
    }
}
