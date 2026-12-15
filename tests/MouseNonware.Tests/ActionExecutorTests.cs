using MouseNonware.Engine;
using MouseNonware.Engine.Actions;
using MouseNonware.Engine.Execution;
using MouseNonware.Engine.Mapping;
using MouseNonware.Tests.Fakes;

namespace MouseNonware.Tests;

/// <summary>Testes da fila real (Channel + thread do executor), com tempo e envio reais/falsos.</summary>
public class ActionExecutorTests
{
    private static (ActionExecutor Executor, RecordingInputSender Sender) Create(RecordingInputSender? sender = null)
    {
        sender ??= new RecordingInputSender();
        var time = new ManualTime();
        var runner = new ActionRunner(sender, time, new FakeLauncher(), new Random(1));
        var executor = new ActionExecutor(new TriggerDispatcher(runner, time, time));
        executor.Start();
        return (executor, sender);
    }

    /// <summary>
    /// Um disparo único (como o de uma combinação). Desde a Fase 5, um "apertar" com tecla
    /// SEGURA a tecla até soltar; aqui o assunto é a fila, então o disparo único é mais simples.
    /// </summary>
    private static TriggerEvent Pressed(MouseButton button, InputAction action) =>
        new(TriggerSignal.Fired, button, new ButtonBinding(action));

    [Fact]
    public async Task KeyChordAction_SendsOneAtomicBatch()
    {
        (ActionExecutor executor, RecordingInputSender sender) = Create();
        using (executor)
        {
            executor.TryEnqueue(Pressed(MouseButton.XButton1, new KeyChordAction(KeyChord.Parse("Ctrl+C"))));
            await sender.WaitForBatchesAsync(1);

            Assert.Equal(
                [
                    SyntheticInput.KeyDown(VirtualKey.LControl),
                    SyntheticInput.KeyDown(VirtualKey.C),
                    SyntheticInput.KeyUp(VirtualKey.C),
                    SyntheticInput.KeyUp(VirtualKey.LControl),
                ],
                Assert.Single(sender.Batches));
        }
    }

    [Fact]
    public async Task CancelAll_DiscardsQueuedEvents()
    {
        var gate = new ManualResetEventSlim(false);
        (ActionExecutor executor, RecordingInputSender sender) = Create(new RecordingInputSender { Gate = gate });
        using (executor)
        {
            executor.TryEnqueue(Pressed(MouseButton.XButton1, new KeyChordAction(KeyChord.Parse("A")))); // preso no Gate
            await Task.Delay(100);
            executor.TryEnqueue(Pressed(MouseButton.XButton2, new KeyChordAction(KeyChord.Parse("B"))));
            executor.TryEnqueue(Pressed(MouseButton.Middle, new KeyChordAction(KeyChord.Parse("C"))));

            executor.CancelAll(); // B e C são descartadas
            gate.Set();
            await sender.WaitForBatchesAsync(1);

            executor.TryEnqueue(Pressed(MouseButton.Right, new KeyChordAction(KeyChord.Parse("D"))));
            await sender.WaitForBatchesAsync(1);

            Assert.Equal(2, sender.Batches.Count);
            Assert.Equal(VirtualKey.A, sender.Batches[0][0].Key);
            Assert.Equal(VirtualKey.D, sender.Batches[1][0].Key);
        }
    }

    [Fact]
    public async Task FailingSender_RaisesActionFailed_AndKeepsRunning()
    {
        var sender = new ThrowOnceSender();
        var time = new ManualTime();
        using var executor = new ActionExecutor(new TriggerDispatcher(new ActionRunner(sender, time, new FakeLauncher(), new Random(1)), time, time));
        var failed = new TaskCompletionSource<(InputAction?, Exception)>();
        executor.ActionFailed += (action, ex) => failed.TrySetResult((action, ex));
        executor.Start();

        var a = new KeyChordAction(KeyChord.Parse("A"));
        executor.TryEnqueue(Pressed(MouseButton.XButton1, a));
        (InputAction? action, Exception error) = await failed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(a, action);
        Assert.IsType<InvalidOperationException>(error);

        executor.TryEnqueue(Pressed(MouseButton.XButton2, new KeyChordAction(KeyChord.Parse("B"))));
        await sender.Inner.WaitForBatchesAsync(1);
    }

    private sealed class ThrowOnceSender : Engine.Abstractions.IInputSender
    {
        private int _calls;

        public RecordingInputSender Inner { get; } = new();

        public void Send(ReadOnlySpan<SyntheticInput> inputs)
        {
            if (Interlocked.Increment(ref _calls) == 1)
            {
                throw new InvalidOperationException("falha simulada");
            }

            Inner.Send(inputs);
        }
    }
}
