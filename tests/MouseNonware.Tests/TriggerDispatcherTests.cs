using MouseNonware.Engine;
using MouseNonware.Engine.Actions;
using MouseNonware.Engine.Macros;
using MouseNonware.Engine.Mapping;
using MouseNonware.Tests.Fakes;

namespace MouseNonware.Tests;

/// <summary>Testes dos modos de disparo, com tempo falso (determinístico).</summary>
public class TriggerDispatcherTests
{
    private static readonly KeyChordAction A = new(KeyChord.Parse("A"));
    private static readonly KeyChordAction B = new(KeyChord.Parse("B"));
    private const MouseButton X1 = MouseButton.XButton1;

    private readonly EngineHarness _h = new();

    [Fact]
    public void Once_FiresOnPress_NothingOnRelease()
    {
        // Mídia não "segura": toca a tecla ao apertar, e soltar não faz nada.
        var binding = new ButtonBinding(new MediaAction(MediaCommand.VolumeUp));
        _h.Press(X1, binding);
        _h.Release(X1, binding);
        _h.Time.AdvanceMs(1000);

        Assert.Single(_h.SentBatches);
    }

    [Fact]
    public void Key_IsHeldWhileTheButtonIsHeld_LikeARealKey()
    {
        var binding = new ButtonBinding(new KeyChordAction(KeyChord.Parse("Ctrl+Shift+T")));
        Assert.True(binding.HoldsWhilePressed);

        string ctrl = KeyChord.KeyDisplayName(VirtualKey.LControl), shift = KeyChord.KeyDisplayName(VirtualKey.LShift);
        _h.Press(X1, binding);
        _h.Time.AdvanceMs(1000);
        Assert.Equal([$"{ctrl}↓ {shift}↓ T↓"], _h.SentBatches); // segurando: nada é solto ainda

        _h.Release(X1, binding);
        _h.Time.AdvanceMs(10);
        Assert.Equal([$"{ctrl}↓ {shift}↓ T↓", $"T↑ {shift}↑ {ctrl}↑"], _h.SentBatches); // solta na ordem inversa
    }

    [Fact]
    public void MouseClick_IsHeldWhileTheButtonIsHeld_SoDraggingWorks()
    {
        var binding = new ButtonBinding(new MouseClickAction(MouseButton.Left));
        _h.Press(X1, binding);
        _h.Time.AdvanceMs(500);
        _h.Release(X1, binding);
        _h.Time.AdvanceMs(10);

        Assert.Equal(2, _h.SentBatches.Count); // um "apertar" e, só ao soltar, um "soltar"
    }

    [Fact]
    public void HeldKey_IsReleased_ByTheEmergencyStop()
    {
        var binding = new ButtonBinding(A);
        _h.Press(X1, binding);
        _h.CancelAll();
        _h.Time.AdvanceMs(10);

        Assert.Equal(["A↓", "A↑"], _h.SentBatches);
    }

    [Fact]
    public void HeldKey_IsReleased_WhenTheButtonIsReleasedWhilePaused()
    {
        var binding = new ButtonBinding(A);
        _h.Press(X1, binding);
        _h.Abort(X1, binding);
        _h.Time.AdvanceMs(10);

        Assert.Equal(["A↓", "A↑"], _h.SentBatches);
    }

    [Theory]
    [InlineData(TriggerMode.RepeatWhileHeld)]
    [InlineData(TriggerMode.ShortLong)]
    public void OnlyNormalMode_Holds(TriggerMode mode) =>
        Assert.False(new ButtonBinding(A, mode, longAction: B).HoldsWhilePressed);

    [Fact]
    public void WheelClick_DoesNotHold() =>
        Assert.False(new ButtonBinding(new MouseClickAction(MouseButton.WheelUp)).HoldsWhilePressed);

    [Fact]
    public void RepeatWhileHeld_FiresImmediatelyThenEveryInterval_StopsOnRelease()
    {
        var binding = new ButtonBinding(A, TriggerMode.RepeatWhileHeld, TimeSpan.FromMilliseconds(100));

        _h.Press(X1, binding);
        Assert.Single(_h.SentBatches);          // t = 0
        _h.Time.AdvanceMs(250);                 // t = 100, 200
        Assert.Equal(3, _h.SentBatches.Count);
        _h.Release(X1, binding);
        _h.Time.AdvanceMs(1000);
        Assert.Equal(3, _h.SentBatches.Count);  // parou ao soltar
        Assert.Equal(0, _h.Dispatcher.RunningActivations);
    }

    [Fact]
    public void RepeatWhileHeld_AbortedStopsWithoutExtraFiring()
    {
        var binding = new ButtonBinding(A, TriggerMode.RepeatWhileHeld, TimeSpan.FromMilliseconds(50));
        _h.Press(X1, binding);
        _h.Abort(X1, binding);
        _h.Time.AdvanceMs(500);
        Assert.Single(_h.SentBatches);
    }

    [Fact]
    public void Toggle_FirstClickStartsRepeating_SecondClickStops()
    {
        var binding = new ButtonBinding(A, TriggerMode.Toggle, TimeSpan.FromMilliseconds(100));

        _h.Press(X1, binding);
        _h.Release(X1, binding);               // soltar não para no modo alternar
        _h.Time.AdvanceMs(450);
        Assert.Equal(5, _h.SentBatches.Count); // t = 0,100,200,300,400

        _h.Press(X1, binding);                 // desliga
        _h.Release(X1, binding);
        _h.Time.AdvanceMs(1000);
        Assert.Equal(5, _h.SentBatches.Count);

        _h.Press(X1, binding);                 // liga de novo
        Assert.Equal(6, _h.SentBatches.Count);
    }

    [Fact]
    public void ShortLong_QuickClick_FiresShortOnRelease()
    {
        var binding = new ButtonBinding(A, TriggerMode.ShortLong, longAction: B, longPressThreshold: TimeSpan.FromMilliseconds(400));

        _h.Press(X1, binding);
        _h.Time.AdvanceMs(150);
        Assert.Empty(_h.SentBatches);          // ainda não se sabe se é curto ou longo
        _h.Release(X1, binding);
        _h.Time.AdvanceMs(1000);

        Assert.Equal(["A↓ A↑"], _h.SentBatches);
    }

    [Fact]
    public void ShortLong_Hold_FiresLongAtThreshold_AndNothingOnRelease()
    {
        var binding = new ButtonBinding(A, TriggerMode.ShortLong, longAction: B, longPressThreshold: TimeSpan.FromMilliseconds(400));

        _h.Press(X1, binding);
        _h.Time.AdvanceMs(399);
        Assert.Empty(_h.SentBatches);
        _h.Time.AdvanceMs(1);                  // exatamente no limite
        Assert.Equal(["B↓ B↑"], _h.SentBatches);
        _h.Release(X1, binding);
        _h.Time.AdvanceMs(1000);
        Assert.Equal(["B↓ B↑"], _h.SentBatches);
    }

    [Fact]
    public void Once_IgnoresNewPressWhileMacroStillRunning()
    {
        var macro = new Macro("m", [new KeyDownStep(VirtualKey.A), new DelayStep(500), new KeyUpStep(VirtualKey.A)]);
        var binding = new ButtonBinding(new MacroAction(macro));

        _h.Press(X1, binding);
        _h.Time.AdvanceMs(100);
        _h.Press(X1, binding);                 // ignorado: a macro ainda está rodando
        _h.Time.AdvanceMs(1000);
        _h.Press(X1, binding);                 // agora roda de novo

        Assert.Equal(["A↓", "A↑", "A↓"], _h.SentBatches);
    }

    [Fact]
    public void CancelAll_StopsEverything_AndReleasesHeldKeys()
    {
        var macro = new Macro("m", [new KeyDownStep(VirtualKey.LShift), new DelayStep(1000), new KeyUpStep(VirtualKey.LShift)]);
        var toggle = new ButtonBinding(A, TriggerMode.Toggle, TimeSpan.FromMilliseconds(100));

        _h.Press(MouseButton.XButton2, toggle);
        _h.Fire(MouseButton.Middle, new ButtonBinding(new MacroAction(macro)));
        _h.Time.AdvanceMs(150);
        _h.CancelAll();
        _h.Time.AdvanceMs(2000);

        // A, A (toggle t=0 e 100), Shift↓ da macro, e o Shift↑ de segurança no cancelamento.
        Assert.Equal(["A↓ A↑", "Shift↓", "A↓ A↑", "Shift↑"], _h.SentBatches);
        Assert.Equal(0, _h.Dispatcher.RunningActivations);

        // Depois do cancelamento, o toggle volta ao estado "desligado": o próximo clique liga.
        _h.Press(MouseButton.XButton2, toggle);
        Assert.Equal(5, _h.SentBatches.Count);
    }

    [Fact]
    public void LaunchAction_UsesLauncher()
    {
        _h.Fire(X1, new ButtonBinding(new LaunchAction("https://example.com", null)));
        SpinWait.SpinUntil(() => _h.Launcher.Launched.Count > 0, TimeSpan.FromSeconds(5)); // roda fora da fila
        Assert.Equal(("https://example.com", null), _h.Launcher.Launched.Single());
    }

    [Fact]
    public void DisableAction_SendsNothing()
    {
        _h.Press(X1, new ButtonBinding(DisableAction.Instance));
        Assert.Empty(_h.SentBatches);
        Assert.Equal(1, _h.Dispatcher.ExecutedCount);
    }
}
