using MouseNonware.Engine;
using MouseNonware.Engine.Execution;

namespace MouseNonware.Tests.Fakes;

/// <summary>Fila falsa: só guarda os eventos que o roteador enviou.</summary>
public sealed class RecordingTriggerSink : ITriggerSink
{
    public List<TriggerEvent> Events { get; } = [];

    public IEnumerable<(TriggerSignal Signal, MouseButton Button)> Signals => Events.Select(e => (e.Signal, e.Button));

    public bool TryEnqueue(in TriggerEvent triggerEvent)
    {
        Events.Add(triggerEvent);
        return true;
    }
}
