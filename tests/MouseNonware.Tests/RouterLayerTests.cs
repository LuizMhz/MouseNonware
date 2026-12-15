using MouseNonware.Engine;
using MouseNonware.Engine.Actions;
using MouseNonware.Engine.Execution;
using MouseNonware.Engine.Mapping;
using MouseNonware.Engine.Profiles;
using MouseNonware.Tests.Fakes;

namespace MouseNonware.Tests;

/// <summary>Camadas e troca de perfil no roteador (a parte que roda na thread do hook).</summary>
public class RouterLayerTests
{
    private static readonly KeyChordAction BaseX1 = new(KeyChord.Parse("Ctrl+C"));
    private static readonly KeyChordAction EditX1 = new(KeyChord.Parse("Ctrl+Z"));
    private static readonly KeyChordAction BaseMiddle = new(KeyChord.Parse("F5"));

    private readonly RecordingTriggerSink _sink = new();

    private static MouseInputEvent Down(MouseButton b) => new(b, MouseTransition.Down, 0, false, false);

    private static MouseInputEvent Up(MouseButton b) => new(b, MouseTransition.Up, 0, false, false);

    private static MouseInputEvent Wheel(MouseButton b) => new(b, MouseTransition.Wheel, 120, false, false);

    private static DirectRule Rule(MouseButton trigger, InputAction action) => new(trigger, new ButtonBinding(action));

    /// <summary>
    /// Base: X1 = Ctrl+C, Meio = F5, X2 = segurar "Edição", RodaEsq = alternar "Edição".
    /// Edição (herda a base): X1 = Ctrl+Z.
    /// </summary>
    private static CompiledProfile TwoLayers(bool inheritBase = true, string name = "P")
    {
        var warnings = new List<string>();
        MappingTable baseTable = LayerComposer.Compose(
            [
                Rule(MouseButton.XButton1, BaseX1),
                Rule(MouseButton.Middle, BaseMiddle),
                Rule(MouseButton.XButton2, new LayerAction(1, "Edição", LayerSwitchMode.Hold)),
                Rule(MouseButton.WheelLeft, new LayerAction(1, "Edição", LayerSwitchMode.Toggle)),
            ], [], null, false, false, warnings, "base");
        MappingTable editTable = LayerComposer.Compose(
            [Rule(MouseButton.XButton1, EditX1)], [], baseTable, inheritBase, false, warnings, "edição");
        Assert.Empty(warnings);
        return new CompiledProfile(name, [], [new CompiledLayer("Base", baseTable), new CompiledLayer("Edição", editTable)]);
    }

    private InputRouter Router(CompiledProfile profile)
    {
        var router = new InputRouter(_sink);
        router.UpdateProfile(profile);
        return router;
    }

    private InputAction LastAction => _sink.Events[^1].Binding.Action;

    private void Click(InputRouter router, MouseButton button)
    {
        router.OnMouseEvent(Down(button));
        router.OnMouseEvent(Up(button));
    }

    [Fact]
    public void HoldLayer_ActiveOnlyWhileHeld()
    {
        InputRouter router = Router(TwoLayers());

        Click(router, MouseButton.XButton1);
        Assert.Equal(BaseX1, LastAction);

        Assert.Equal(HookDecision.Block, router.OnMouseEvent(Down(MouseButton.XButton2)));
        Assert.Equal(1, router.ActiveLayerIndex);
        Click(router, MouseButton.XButton1);
        Assert.Equal(EditX1, LastAction);

        Assert.Equal(HookDecision.Block, router.OnMouseEvent(Up(MouseButton.XButton2)));
        Assert.Equal(0, router.ActiveLayerIndex);
        Click(router, MouseButton.XButton1);
        Assert.Equal(BaseX1, LastAction);
    }

    [Fact]
    public void LayerButton_SendsNothingToTheQueue()
    {
        InputRouter router = Router(TwoLayers());
        Click(router, MouseButton.XButton2);
        Assert.Empty(_sink.Events);
        Assert.Equal(2, router.LayerChangeCount);
    }

    [Fact]
    public void ToggleLayer_ByWheel()
    {
        InputRouter router = Router(TwoLayers());

        Assert.Equal(HookDecision.Block, router.OnMouseEvent(Wheel(MouseButton.WheelLeft)));
        Click(router, MouseButton.XButton1);
        Assert.Equal(EditX1, LastAction);

        router.OnMouseEvent(Wheel(MouseButton.WheelLeft));
        Click(router, MouseButton.XButton1);
        Assert.Equal(BaseX1, LastAction);
    }

    [Fact]
    public void InheritedLayer_UsesBaseForUnmappedButtons()
    {
        InputRouter router = Router(TwoLayers(inheritBase: true));
        router.OnMouseEvent(Down(MouseButton.XButton2));
        Click(router, MouseButton.Middle);
        Assert.Equal(BaseMiddle, LastAction);
    }

    [Fact]
    public void LayerWithoutInheritance_PassesUnmappedButtons_ButKeepsWayBack()
    {
        InputRouter router = Router(TwoLayers(inheritBase: false));
        router.OnMouseEvent(Wheel(MouseButton.WheelLeft)); // liga "Edição"

        Assert.Equal(HookDecision.Pass, router.OnMouseEvent(Down(MouseButton.Middle)));
        router.OnMouseEvent(Up(MouseButton.Middle));

        // A roda que alterna veio da base mesmo sem herança: dá para voltar.
        router.OnMouseEvent(Wheel(MouseButton.WheelLeft));
        Assert.Equal(0, router.ActiveLayerIndex);
    }

    [Fact]
    public void ButtonPressedInLayer_ReleasesWithSameBinding_AfterLayerChanges()
    {
        InputRouter router = Router(TwoLayers());
        router.OnMouseEvent(Down(MouseButton.XButton2));        // Edição
        router.OnMouseEvent(Down(MouseButton.XButton1));        // Pressed Ctrl+Z
        router.OnMouseEvent(Up(MouseButton.XButton2));          // volta à base com X1 ainda apertado
        Assert.Equal(HookDecision.Block, router.OnMouseEvent(Up(MouseButton.XButton1)));

        Assert.Equal(TriggerSignal.Released, _sink.Events[^1].Signal);
        Assert.Equal(EditX1, LastAction); // o Released é do binding do apertar
    }

    [Fact]
    public void HoldBeatsToggle_AndReleaseReturnsToToggledLayer()
    {
        CompiledProfile three = ThreeLayers();
        InputRouter router = Router(three);

        router.OnMouseEvent(Wheel(MouseButton.WheelLeft));      // alterna para 1
        router.OnMouseEvent(Down(MouseButton.XButton2));        // segura 2
        Assert.Equal(2, router.ActiveLayerIndex);
        router.OnMouseEvent(Up(MouseButton.XButton2));
        Assert.Equal(1, router.ActiveLayerIndex);               // volta para a alternada, não para a base
    }

    [Fact]
    public void TwoHolds_NewestWins_ReleasingOlderKeepsNewer()
    {
        InputRouter router = Router(ThreeLayers());
        router.OnMouseEvent(Down(MouseButton.Middle));          // segura 1
        router.OnMouseEvent(Down(MouseButton.XButton2));        // segura 2
        Assert.Equal(2, router.ActiveLayerIndex);
        router.OnMouseEvent(Up(MouseButton.Middle));
        Assert.Equal(2, router.ActiveLayerIndex);
        router.OnMouseEvent(Up(MouseButton.XButton2));
        Assert.Equal(0, router.ActiveLayerIndex);
    }

    [Fact]
    public void ProfileChange_ResetsToBaseLayer_AndHeldLayerButtonStaysPaired()
    {
        InputRouter router = Router(TwoLayers(name: "A"));
        router.OnMouseEvent(Down(MouseButton.XButton2));
        Assert.Equal(1, router.ActiveLayerIndex);

        CompiledProfile other = TwoLayers(name: "B");
        router.UpdateProfile(other);
        Click(router, MouseButton.XButton1);
        Assert.Equal(BaseX1, LastAction);                        // camada base do perfil novo
        Assert.Equal(HookDecision.Block, router.OnMouseEvent(Up(MouseButton.XButton2))); // par mantido
        Assert.Equal(0, router.ActiveLayerIndex);
    }

    [Fact]
    public void LayerHotkey_Hold_And_Toggle()
    {
        InputRouter router = Router(TwoLayers());

        router.OnLayerHotkey(1, LayerSwitchMode.Hold, pressed: true);
        Assert.Equal(1, router.ActiveLayerIndex);
        router.OnLayerHotkey(1, LayerSwitchMode.Hold, pressed: false);
        Assert.Equal(0, router.ActiveLayerIndex);

        router.OnLayerHotkey(1, LayerSwitchMode.Toggle, pressed: true);
        Assert.Equal(1, router.ActiveLayerIndex);
        router.OnLayerHotkey(1, LayerSwitchMode.Toggle, pressed: true);
        Assert.Equal(0, router.ActiveLayerIndex);
    }

    [Fact]
    public void Paused_IgnoresLayerSwitches()
    {
        InputRouter router = Router(TwoLayers());
        router.SetPaused(true);
        Assert.Equal(HookDecision.Pass, router.OnMouseEvent(Down(MouseButton.XButton2)));
        router.OnLayerHotkey(1, LayerSwitchMode.Toggle, pressed: true);
        Assert.Equal(0, router.ActiveLayerIndex);
    }

    [Fact]
    public void InvalidLayerIndex_IsIgnored()
    {
        InputRouter router = Router(TwoLayers());
        router.OnLayerHotkey(7, LayerSwitchMode.Toggle, pressed: true);
        Assert.Equal(0, router.ActiveLayerIndex);
    }

    [Fact]
    public void ResetButtons_ForgetsHeldButtonsAndLayers()
    {
        InputRouter router = Router(TwoLayers());
        router.OnMouseEvent(Down(MouseButton.XButton2));
        router.OnMouseEvent(Down(MouseButton.XButton1));
        router.ResetButtons();                                   // hook voltou de uma exclusão

        Assert.Equal(0, router.ActiveLayerIndex);
        Assert.Equal(HookDecision.Pass, router.OnMouseEvent(Up(MouseButton.XButton1))); // não há par pendente
    }

    private static CompiledProfile ThreeLayers()
    {
        var warnings = new List<string>();
        MappingTable baseTable = LayerComposer.Compose(
            [
                Rule(MouseButton.Middle, new LayerAction(1, "Um", LayerSwitchMode.Hold)),
                Rule(MouseButton.XButton2, new LayerAction(2, "Dois", LayerSwitchMode.Hold)),
                Rule(MouseButton.WheelLeft, new LayerAction(1, "Um", LayerSwitchMode.Toggle)),
            ], [], null, false, false, warnings, "base");
        MappingTable one = LayerComposer.Compose([], [], baseTable, true, false, warnings, "um");
        MappingTable two = LayerComposer.Compose([], [], baseTable, true, false, warnings, "dois");
        return new CompiledProfile("3", [], [new("Base", baseTable), new("Um", one), new("Dois", two)]);
    }
}
