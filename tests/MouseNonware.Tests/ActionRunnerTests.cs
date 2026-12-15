using MouseNonware.Engine;
using MouseNonware.Engine.Actions;
using MouseNonware.Engine.Macros;
using MouseNonware.Tests.Fakes;

namespace MouseNonware.Tests;

/// <summary>Testes da execução de macros e das outras ações, com tempo falso.</summary>
public class ActionRunnerTests
{
    private readonly EngineHarness _h = new(seed: 7);

    private Task Run(InputAction action, CancellationToken token = default)
    {
        Task? task = null;
        ManualTime.RunInline(() => task = _h.Runner.RunAsync(action, token));
        return task!;
    }

    [Fact]
    public void Macro_StepsWithoutDelay_GoInOneBatch_DelaysSplitBatches()
    {
        var macro = new Macro("copiar", [
            new KeyDownStep(VirtualKey.LControl), new KeyDownStep(VirtualKey.C), new KeyUpStep(VirtualKey.C), new KeyUpStep(VirtualKey.LControl),
            new DelayStep(50),
            new ClickStep(MouseButton.Left),
        ]);

        Task task = Run(new MacroAction(macro));
        Assert.Equal(["Ctrl↓ C↓ C↑ Ctrl↑"], _h.SentBatches);
        _h.Time.AdvanceMs(49);
        Assert.Single(_h.SentBatches);
        _h.Time.AdvanceMs(1);
        Assert.Equal(["Ctrl↓ C↓ C↑ Ctrl↑", "Left↓ Left↑"], _h.SentBatches);
        Assert.True(task.IsCompletedSuccessfully);
    }

    [Fact]
    public void Macro_RandomDelay_StaysWithinBounds()
    {
        var steps = new List<MacroStep>();
        for (int i = 0; i < 200; i++)
        {
            steps.Add(new RandomDelayStep(20, 60));
        }

        Task task = Run(new MacroAction(new Macro("r", steps)));
        _h.Time.AdvanceMs(200 * 60);

        Assert.True(task.IsCompletedSuccessfully);
        Assert.Equal(200, _h.Time.RequestedDelays.Count);
        Assert.All(_h.Time.RequestedDelays, d => Assert.InRange(d.TotalMilliseconds, 20, 60));
        Assert.True(_h.Time.RequestedDelays.Distinct().Count() > 10); // de fato varia
        Assert.Contains(_h.Time.RequestedDelays, d => d.TotalMilliseconds == 60); // o máximo é inclusive
    }

    [Fact]
    public async Task Macro_CancelledInTheMiddle_ReleasesEverythingHeld_InReverseOrder()
    {
        var macro = new Macro("segura", [
            new KeyDownStep(VirtualKey.LShift),
            new MouseDownStep(MouseButton.Left),
            new DelayStep(1000),
            new MouseUpStep(MouseButton.Left),
            new KeyUpStep(VirtualKey.LShift),
        ]);
        using var cts = new CancellationTokenSource();

        Task task = Run(new MacroAction(macro), cts.Token);
        _h.Time.AdvanceMs(300);
        ManualTime.RunInline(cts.Cancel);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        Assert.Equal(["Shift↓ Left↓", "Left↑ Shift↑"], _h.SentBatches);
    }

    [Fact]
    public void Macro_ThatForgetsToRelease_IsCleanedUpAtTheEnd()
    {
        Task task = Run(new MacroAction(new Macro("esqueceu", [new KeyDownStep(VirtualKey.LControl), new KeyDownStep(VirtualKey.A)])));
        Assert.True(task.IsCompletedSuccessfully);
        Assert.Equal(["Ctrl↓ A↓", "A↑ Ctrl↑"], _h.SentBatches);
    }

    [Fact]
    public void Macro_KeysReleasedByTheMacroAreNotReleasedTwice()
    {
        Run(new MacroAction(new Macro("ok", [new KeyDownStep(VirtualKey.A), new DelayStep(10), new KeyUpStep(VirtualKey.A)])));
        _h.Time.AdvanceMs(10);
        Assert.Equal(["A↓", "A↑"], _h.SentBatches);
    }

    [Fact]
    public void KeySequence_TypesEachChordWithGap()
    {
        var action = new KeySequenceAction([KeyChord.Parse("Ctrl+A"), KeyChord.Parse("Ctrl+C")], TimeSpan.FromMilliseconds(20));
        Task task = Run(action);
        Assert.Equal(["Ctrl↓ A↓ A↑ Ctrl↑"], _h.SentBatches);
        _h.Time.AdvanceMs(20);
        Assert.Equal(["Ctrl↓ A↓ A↑ Ctrl↑", "Ctrl↓ C↓ C↑ Ctrl↑"], _h.SentBatches);
        Assert.True(task.IsCompletedSuccessfully);
    }

    [Theory]
    [InlineData(MediaCommand.PlayPause, VirtualKey.MediaPlayPause)]
    [InlineData(MediaCommand.VolumeUp, VirtualKey.VolumeUp)]
    [InlineData(MediaCommand.Mute, VirtualKey.VolumeMute)]
    public void Media_TapsMediaKey(MediaCommand command, VirtualKey expected)
    {
        Run(new MediaAction(command));
        Assert.Equal([SyntheticInput.KeyDown(expected), SyntheticInput.KeyUp(expected)], _h.Sender.Batches.Single());
    }

    [Fact]
    public void WheelStep_And_MouseClick()
    {
        Run(new MacroAction(new Macro("roda", [new WheelStep(MouseButton.WheelDown), new WheelStep(MouseButton.WheelDown)])));
        Run(new MouseClickAction(MouseButton.Middle));
        Assert.Equal(["WheelDown WheelDown", "Middle↓ Middle↑"], _h.SentBatches);
    }
}
