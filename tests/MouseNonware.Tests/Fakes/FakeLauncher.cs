using MouseNonware.Engine.Abstractions;

namespace MouseNonware.Tests.Fakes;

public sealed class FakeLauncher : IProcessLauncher
{
    public List<(string Target, string? Arguments)> Launched { get; } = [];

    public void Launch(string target, string? arguments)
    {
        lock (Launched)
        {
            Launched.Add((target, arguments));
        }
    }
}
