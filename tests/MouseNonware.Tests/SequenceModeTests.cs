using MouseNonware.Engine;
using MouseNonware.Engine.Actions;
using MouseNonware.Engine.Macros;
using MouseNonware.Engine.Mapping;
using MouseNonware.Storage;
using MouseNonware.Tests.Fakes;

namespace MouseNonware.Tests;

/// <summary>
/// Fase 5, etapa 8: o modo Sequência da macro (ao apertar / enquanto segura / ao soltar).
/// </summary>
public class SequenceModeTests
{
    private const MouseButton X1 = MouseButton.XButton1;
    private static readonly string Shift = KeyChord.KeyDisplayName(VirtualKey.LShift);

    private readonly EngineHarness _h = new();

    /// <summary>Shift ao apertar; clique esquerdo repetindo; ao soltar, solta o Shift e clica o direito.</summary>
    private static ButtonBinding ShiftClicks(int intervalMs = 100)
    {
        Macro macro = Macro.CreateSequence("Shift+cliques",
            onPress: [new KeyDownStep(VirtualKey.LShift)],
            whileHolding: [new ClickStep(MouseButton.Left)],
            onRelease: [new KeyUpStep(VirtualKey.LShift), new ClickStep(MouseButton.Right)],
            TimeSpan.FromMilliseconds(intervalMs));
        return new ButtonBinding(new MacroAction(macro), TriggerMode.Sequence, macro.RepeatInterval);
    }

    [Fact]
    public void PressHoldRelease_RunTheThreePartsInOrder()
    {
        ButtonBinding binding = ShiftClicks();
        _h.Press(X1, binding);
        _h.Time.AdvanceMs(250); // voltas em t = 0, 100, 200
        Assert.Equal([$"{Shift}↓", "Left↓ Left↑", "Left↓ Left↑", "Left↓ Left↑"], _h.SentBatches);

        _h.Release(X1, binding);
        _h.Time.AdvanceMs(500);
        Assert.Equal($"{Shift}↑ Right↓ Right↑", _h.SentBatches[^1]);
        Assert.Equal(5, _h.SentBatches.Count); // nada repete depois de soltar
        Assert.Equal(0, _h.Dispatcher.RunningActivations);
        Assert.Equal(1, _h.Dispatcher.ExecutedCount);
    }

    [Fact]
    public void QuickClick_StillRunsPressHoldOnceAndRelease()
    {
        ButtonBinding binding = ShiftClicks();
        _h.Press(X1, binding);
        _h.Release(X1, binding);
        _h.Time.AdvanceMs(500);

        Assert.Equal([$"{Shift}↓", "Left↓ Left↑", $"{Shift}↑ Right↓ Right↑"], _h.SentBatches);
    }

    [Fact]
    public void EmergencyStop_ReleasesWhatIsHeld_WithoutRunningOnRelease()
    {
        ButtonBinding binding = ShiftClicks();
        _h.Press(X1, binding);
        _h.Time.AdvanceMs(150);
        _h.CancelAll();
        _h.Time.AdvanceMs(500);

        Assert.Equal($"{Shift}↑", _h.SentBatches[^1]); // só solta o Shift: o clique direito não acontece
        Assert.DoesNotContain(_h.SentBatches, b => b.Contains("Right", StringComparison.Ordinal));
        Assert.Equal(0, _h.Dispatcher.RunningActivations);
    }

    [Fact]
    public void ReleasingMidLoop_FinishesTheCurrentLoopFirst()
    {
        Macro macro = Macro.CreateSequence("Segura A",
            onPress: [],
            whileHolding: [new KeyDownStep(VirtualKey.A), new DelayStep(50), new KeyUpStep(VirtualKey.A)],
            onRelease: [new ClickStep(MouseButton.Right)],
            TimeSpan.FromMilliseconds(10));
        var binding = new ButtonBinding(new MacroAction(macro), TriggerMode.Sequence, macro.RepeatInterval);

        _h.Press(X1, binding);
        _h.Time.AdvanceMs(20);
        _h.Release(X1, binding); // no meio da volta (A está apertado)
        Assert.Equal(["A↓"], _h.SentBatches);

        _h.Time.AdvanceMs(100);
        Assert.Equal(["A↓", "A↑", "Right↓ Right↑"], _h.SentBatches); // termina a volta, depois "ao soltar"
    }

    [Fact]
    public void Abort_StopsLikeTheEmergency()
    {
        ButtonBinding binding = ShiftClicks();
        _h.Press(X1, binding);
        _h.Abort(X1, binding);
        _h.Time.AdvanceMs(500);

        Assert.Equal($"{Shift}↑", _h.SentBatches[^1]);
        Assert.Equal(0, _h.Dispatcher.RunningActivations);
    }

    // ---------- Arquivo e validação ----------

    private static ConfigDocument V3(string bindings, string macros) => ConfigSerializer.Deserialize($$"""
        {
          "formatVersion": 3,
          "profiles": [ { "name": "Padrão", "layers": [ { "name": "Base", "bindings": [ {{bindings}} ] } ] } ],
          "macros": [ {{macros}} ]
        }
        """);

    private const string Sequence = """
        { "name": "S", "mode": "sequence", "repeatIntervalMs": 50,
          "onPress": [ { "type": "keyDown", "key": "LShift" } ],
          "whileHolding": [ { "type": "click", "button": "Left" } ],
          "onRelease": [ { "type": "keyUp", "key": "LShift" } ] }
        """;

    [Fact]
    public void SequenceMacro_OnAButtonUsesTheSequenceMode_OnTheWheelRunsOnce()
    {
        ConfigDocument doc = V3(
            """
            { "button": "XButton1", "action": { "type": "macro", "macro": "S" } },
            { "button": "WheelUp", "action": { "type": "macro", "macro": "S" } }
            """,
            Sequence);

        ProfileBuildResult result = ConfigMapper.BuildProfiles(doc);
        Assert.Empty(result.Errors);
        MappingTable table = result.Profiles.Default.Layers[0].Table;
        ButtonBinding x1 = table.GetDirect(MouseButton.XButton1)!;
        Assert.Equal(TriggerMode.Sequence, x1.Mode);
        Assert.Equal(TimeSpan.FromMilliseconds(50), x1.RepeatInterval);

        ButtonBinding wheel = table.GetDirect(MouseButton.WheelUp)!;
        Assert.Equal(TriggerMode.Once, wheel.Mode); // a roda não tem "segurar"
        Macro macro = ((MacroAction)wheel.Action).Macro;
        Assert.Equal(2, macro.Steps.Length); // uma vez = "ao apertar" + "ao soltar"
    }

    [Fact]
    public void SequenceMacro_SurvivesSaveAndLoad()
    {
        ConfigDocument doc = V3("", Sequence);
        ConfigDocument again = ConfigSerializer.Deserialize(ConfigSerializer.Serialize(doc));

        MacroDocument macro = again.Macros[0];
        Assert.Equal("sequence", macro.Mode);
        Assert.Single(macro.OnPress!);
        Assert.Single(macro.WhileHolding!);
        Assert.Single(macro.OnRelease!);
        Assert.Empty(macro.Steps);
    }

    [Theory]
    [InlineData("""{ "name": "X", "mode": "sequence", "steps": [ { "type": "delay", "ms": 1 } ], "onPress": [ { "type": "delay", "ms": 1 } ] }""", "\"steps\" deve ficar vazio")]
    [InlineData("""{ "name": "X", "steps": [], "onPress": [ { "type": "delay", "ms": 1 } ] }""", "só valem no modo")]
    [InlineData("""{ "name": "X", "mode": "sequence", "onRelease": [ { "type": "keyDown", "key": "TeclaQueNaoExiste" } ] }""", "ao soltar, passo 1")]
    public void InvalidSequence_IsReported(string macro, string expected)
    {
        ProfileBuildResult result = ConfigMapper.BuildProfiles(V3("", macro));
        Assert.Contains(expected, Assert.Single(result.Errors), StringComparison.Ordinal);
    }

    [Fact]
    public void SequenceBinding_OnlyForSequenceMacros() =>
        Assert.Throws<ArgumentException>(() => new ButtonBinding(new MacroAction(new Macro("X", [])), TriggerMode.Sequence));
}
