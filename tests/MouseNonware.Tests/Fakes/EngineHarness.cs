using MouseNonware.Engine;
using MouseNonware.Engine.Actions;
using MouseNonware.Engine.Execution;
using MouseNonware.Engine.Mapping;

namespace MouseNonware.Tests.Fakes;

/// <summary>Monta despachante + executor de ações com tudo falso, para testes de tempo.</summary>
public sealed class EngineHarness
{
    public EngineHarness(int seed = 1)
    {
        Runner = new ActionRunner(Sender, Time, Launcher, new Random(seed));
        Dispatcher = new TriggerDispatcher(Runner, Time, Time);
        Dispatcher.ActionFailed += (action, ex) => Failures.Add((action, ex));
    }

    public RecordingInputSender Sender { get; } = new();

    public ManualTime Time { get; } = new();

    public FakeLauncher Launcher { get; } = new();

    public ActionRunner Runner { get; }

    public TriggerDispatcher Dispatcher { get; }

    public List<(InputAction? Action, Exception Error)> Failures { get; } = [];

    public void Press(MouseButton button, ButtonBinding binding) => Handle(TriggerSignal.Pressed, button, binding);

    public void Release(MouseButton button, ButtonBinding binding) => Handle(TriggerSignal.Released, button, binding);

    public void Abort(MouseButton button, ButtonBinding binding) => Handle(TriggerSignal.Aborted, button, binding);

    public void Fire(MouseButton button, ButtonBinding binding) => Handle(TriggerSignal.Fired, button, binding);

    /// <summary>Cancelar dispara continuações (ex.: soltar teclas); roda em contexto neutro.</summary>
    public void CancelAll() => ManualTime.RunInline(Dispatcher.CancelAll);

    private void Handle(TriggerSignal signal, MouseButton button, ButtonBinding binding) =>
        ManualTime.RunInline(() => Dispatcher.Handle(new TriggerEvent(signal, button, binding)));

    /// <summary>Cada lote enviado, resumido como texto ("A↓ A↑"), para asserts legíveis.</summary>
    public List<string> SentBatches => [.. Sender.Batches.Select(Describe)];

    public static string Describe(SyntheticInput[] batch) => string.Join(" ", batch.Select(i => i.Kind switch
    {
        SyntheticInputKind.KeyDown => $"{KeyChord.KeyDisplayName(i.Key)}↓",
        SyntheticInputKind.KeyUp => $"{KeyChord.KeyDisplayName(i.Key)}↑",
        SyntheticInputKind.MouseDown => $"{i.Button}↓",
        SyntheticInputKind.MouseUp => $"{i.Button}↑",
        _ => $"{i.Button}",
    }));
}
