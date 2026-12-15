using System.Diagnostics;

namespace MouseNonware.App.Services;

/// <summary>Programas abertos agora (com janela), para escolher sem digitar o nome do .exe.</summary>
public static class RunningApps
{
    public static IReadOnlyList<string> List()
    {
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        int self = Environment.ProcessId;
        foreach (Process process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (process.Id != self && process.MainWindowHandle != 0)
                    {
                        names.Add(process.ProcessName + ".exe");
                    }
                }
                catch (InvalidOperationException)
                {
                    // o processo terminou enquanto líamos: ignora
                }
            }
        }

        return [.. names];
    }
}
