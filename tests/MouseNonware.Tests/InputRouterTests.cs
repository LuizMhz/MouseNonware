using MouseNonware.Engine;
using MouseNonware.Engine.Actions;
using MouseNonware.Engine.Execution;
using MouseNonware.Engine.Mapping;
using MouseNonware.Tests.Fakes;

namespace MouseNonware.Tests;

/// <summary>
/// Testes da máquina de estados de bloqueio. A regra de ouro:
/// o "soltar" de um botão SEMPRE recebe a mesma decisão que o "apertar" dele.
/// O roteador não executa nada: ele envia eventos (Pressed/Released/Fired) para a fila.
/// </summary>
public class InputRouterTests
{
    private static readonly KeyChordAction CtrlC = new(KeyChord.Parse("Ctrl+C"));
    private static readonly KeyChordAction CtrlV = new(KeyChord.Parse("Ctrl+V"));
    private static readonly KeyChordAction VolumeUp = new(KeyChord.Parse("VolumeUp"));

    private readonly RecordingTriggerSink _sink = new();

    private static DirectRule Rule(MouseButton trigger, InputAction action) => new(trigger, new ButtonBinding(action));

    private static MappingTable Table(params DirectRule[] rules) => new(rules, []);

    /// <summary>Ações que de fato disparariam no modo "uma vez": Pressed e Fired.</summary>
    private List<InputAction> FiredActions =>
        [.. _sink.Events.Where(e => e.Signal is TriggerSignal.Pressed or TriggerSignal.Fired).Select(e => e.Binding.Action)];

    private static MouseInputEvent Down(MouseButton b, bool injected = false, bool own = false) =>
        new(b, MouseTransition.Down, 0, injected, own);

    private static MouseInputEvent Up(MouseButton b, bool injected = false, bool own = false) =>
        new(b, MouseTransition.Up, 0, injected, own);

    private static MouseInputEvent Wheel(MouseButton direction) =>
        new(direction, MouseTransition.Wheel, (short)(direction is MouseButton.WheelUp or MouseButton.WheelRight ? 120 : -120), false, false);

    private InputRouter Router(MappingTable table) => new(_sink, table);

    [Fact]
    public void UnmappedButton_PassesDownAndUp_WithoutActions()
    {
        InputRouter router = Router(Table(Rule(MouseButton.XButton1, CtrlC)));

        Assert.Equal(HookDecision.Pass, router.OnMouseEvent(Down(MouseButton.Middle)));
        Assert.Equal(HookDecision.Pass, router.OnMouseEvent(Up(MouseButton.Middle)));
        Assert.Empty(FiredActions);
    }

    [Fact]
    public void MappedButton_BlocksDownAndUp_AndFiresOnceOnDown()
    {
        InputRouter router = Router(Table(Rule(MouseButton.XButton1, CtrlC)));

        Assert.Equal(HookDecision.Block, router.OnMouseEvent(Down(MouseButton.XButton1)));
        Assert.Equal([CtrlC], FiredActions);
        Assert.Equal(HookDecision.Block, router.OnMouseEvent(Up(MouseButton.XButton1)));
        Assert.Single(FiredActions);
        Assert.Equal([(TriggerSignal.Pressed, MouseButton.XButton1), (TriggerSignal.Released, MouseButton.XButton1)], _sink.Signals);
    }

    [Fact]
    public void ReleaseUsesTheBindingFromThePress_EvenAfterTableChange()
    {
        var first = new ButtonBinding(CtrlC, TriggerMode.RepeatWhileHeld);
        InputRouter router = Router(new MappingTable([new DirectRule(MouseButton.XButton1, first)], []));

        router.OnMouseEvent(Down(MouseButton.XButton1));
        router.UpdateTable(Table(Rule(MouseButton.XButton1, CtrlV)));
        router.OnMouseEvent(Up(MouseButton.XButton1));

        Assert.Same(first, _sink.Events[1].Binding); // o Released para a repetição certa
    }

    [Fact]
    public void ReleaseWhilePaused_SendsAbortedInsteadOfReleased()
    {
        InputRouter router = Router(Table(Rule(MouseButton.XButton1, CtrlC)));

        router.OnMouseEvent(Down(MouseButton.XButton1));
        router.SetPaused(true);
        router.OnMouseEvent(Up(MouseButton.XButton1));

        Assert.Equal(TriggerSignal.Aborted, _sink.Events[1].Signal);
    }

    [Fact]
    public void MappingRemovedWhileHeld_UpIsStillBlocked()
    {
        InputRouter router = Router(Table(Rule(MouseButton.XButton1, CtrlC)));

        router.OnMouseEvent(Down(MouseButton.XButton1));
        router.UpdateTable(MappingTable.Empty); // perfil mudou no meio
        Assert.Equal(HookDecision.Block, router.OnMouseEvent(Up(MouseButton.XButton1)));
    }

    [Fact]
    public void MappingAddedWhileHeld_UpStillPasses()
    {
        InputRouter router = Router(MappingTable.Empty);

        Assert.Equal(HookDecision.Pass, router.OnMouseEvent(Down(MouseButton.XButton2)));
        router.UpdateTable(Table(Rule(MouseButton.XButton2, CtrlV)));
        Assert.Equal(HookDecision.Pass, router.OnMouseEvent(Up(MouseButton.XButton2)));
        Assert.Empty(FiredActions);
    }

    [Fact]
    public void PausedWhileHeld_UpIsStillBlocked()
    {
        InputRouter router = Router(Table(Rule(MouseButton.XButton1, CtrlC)));

        router.OnMouseEvent(Down(MouseButton.XButton1));
        router.SetPaused(true);
        Assert.Equal(HookDecision.Block, router.OnMouseEvent(Up(MouseButton.XButton1)));
    }

    [Fact]
    public void Paused_EverythingPasses_AndNothingFires()
    {
        InputRouter router = Router(Table(
            Rule(MouseButton.XButton1, CtrlC),
            Rule(MouseButton.WheelUp, VolumeUp)));
        router.SetPaused(true);

        Assert.Equal(HookDecision.Pass, router.OnMouseEvent(Down(MouseButton.XButton1)));
        Assert.Equal(HookDecision.Pass, router.OnMouseEvent(Up(MouseButton.XButton1)));
        Assert.Equal(HookDecision.Pass, router.OnMouseEvent(Wheel(MouseButton.WheelUp)));
        Assert.Empty(FiredActions);
    }

    [Fact]
    public void ResumedWhileHeld_UpOfPassedPressStillPasses()
    {
        InputRouter router = Router(Table(Rule(MouseButton.XButton1, CtrlC)));
        router.SetPaused(true);

        router.OnMouseEvent(Down(MouseButton.XButton1));
        router.SetPaused(false);
        Assert.Equal(HookDecision.Pass, router.OnMouseEvent(Up(MouseButton.XButton1)));
        Assert.Empty(FiredActions);
    }

    [Fact]
    public void UpWithoutDown_Passes()
    {
        InputRouter router = Router(Table(Rule(MouseButton.XButton1, CtrlC)));
        Assert.Equal(HookDecision.Pass, router.OnMouseEvent(Up(MouseButton.XButton1)));
    }

    [Fact]
    public void OwnInjection_AlwaysPasses_AndDoesNotTouchState()
    {
        InputRouter router = Router(Table(Rule(MouseButton.XButton1, CtrlC)));

        router.OnMouseEvent(Down(MouseButton.XButton1));                 // físico: bloqueado
        Assert.Equal(HookDecision.Pass, router.OnMouseEvent(Down(MouseButton.XButton1, injected: true, own: true)));
        Assert.Equal(HookDecision.Pass, router.OnMouseEvent(Up(MouseButton.XButton1, injected: true, own: true)));
        Assert.Equal(HookDecision.Block, router.OnMouseEvent(Up(MouseButton.XButton1))); // o par físico segue intacto
        Assert.Single(FiredActions);
    }

    [Fact]
    public void InjectedByOtherProgram_IsRemappedByDefault()
    {
        InputRouter router = Router(Table(Rule(MouseButton.XButton1, CtrlC)));
        Assert.Equal(HookDecision.Block, router.OnMouseEvent(Down(MouseButton.XButton1, injected: true)));
    }

    [Fact]
    public void InjectedByOtherProgram_PassesWhenOptionIsOn()
    {
        var table = new MappingTable([Rule(MouseButton.XButton1, CtrlC)], [], ignoreAllInjectedInput: true);
        InputRouter router = Router(table);

        Assert.Equal(HookDecision.Pass, router.OnMouseEvent(Down(MouseButton.XButton1, injected: true)));
        Assert.Equal(HookDecision.Block, router.OnMouseEvent(Down(MouseButton.XButton1))); // físico continua remapeado
    }

    [Fact]
    public void UnmappedWheel_Passes()
    {
        InputRouter router = Router(Table(Rule(MouseButton.XButton1, CtrlC)));
        Assert.Equal(HookDecision.Pass, router.OnMouseEvent(Wheel(MouseButton.WheelDown)));
    }

    [Fact]
    public void MappedWheel_BlocksAndFiresEachStep()
    {
        InputRouter router = Router(Table(Rule(MouseButton.WheelUp, VolumeUp)));

        Assert.Equal(HookDecision.Block, router.OnMouseEvent(Wheel(MouseButton.WheelUp)));
        Assert.Equal(HookDecision.Block, router.OnMouseEvent(Wheel(MouseButton.WheelUp)));
        Assert.Equal([VolumeUp, VolumeUp], FiredActions);
    }

    [Fact]
    public void Chord_HeldX1PlusWheel_FiresChord_AndSuppressesX1OwnAction()
    {
        var table = new MappingTable(
            [Rule(MouseButton.XButton1, CtrlC)],
            [new ChordRule(MouseButton.XButton1, MouseButton.WheelUp, VolumeUp)]);
        InputRouter router = Router(table);

        Assert.Equal(HookDecision.Block, router.OnMouseEvent(Down(MouseButton.XButton1)));
        Assert.Empty(FiredActions); // modificador: ainda não sabemos se vai haver combinação
        Assert.Equal(HookDecision.Block, router.OnMouseEvent(Wheel(MouseButton.WheelUp)));
        Assert.Equal(HookDecision.Block, router.OnMouseEvent(Wheel(MouseButton.WheelUp)));
        Assert.Equal(HookDecision.Block, router.OnMouseEvent(Up(MouseButton.XButton1)));
        Assert.Equal([VolumeUp, VolumeUp], FiredActions);
    }

    [Fact]
    public void Chord_ModifierClickedAlone_FiresItsOwnActionOnRelease()
    {
        var table = new MappingTable(
            [Rule(MouseButton.XButton1, CtrlC)],
            [new ChordRule(MouseButton.XButton1, MouseButton.WheelUp, VolumeUp)]);
        InputRouter router = Router(table);

        router.OnMouseEvent(Down(MouseButton.XButton1));
        Assert.Empty(FiredActions);
        router.OnMouseEvent(Up(MouseButton.XButton1));
        Assert.Equal([CtrlC], FiredActions);
    }

    [Fact]
    public void Chord_ModifierWithoutOwnAction_ReplaysOriginalClick()
    {
        var table = new MappingTable([], [new ChordRule(MouseButton.XButton1, MouseButton.WheelUp, VolumeUp)]);
        InputRouter router = Router(table);

        Assert.Equal(HookDecision.Block, router.OnMouseEvent(Down(MouseButton.XButton1)));
        Assert.Equal(HookDecision.Block, router.OnMouseEvent(Up(MouseButton.XButton1)));
        Assert.Equal([new MouseClickAction(MouseButton.XButton1)], FiredActions);
        Assert.Same(MappingTable.GetReplayBinding(MouseButton.XButton1), _sink.Events[0].Binding); // pré-criado: sem alocação no hook
    }

    [Fact]
    public void Chord_WheelWithoutModifierHeld_UsesNormalWheel()
    {
        var table = new MappingTable([], [new ChordRule(MouseButton.XButton1, MouseButton.WheelUp, VolumeUp)]);
        InputRouter router = Router(table);

        Assert.Equal(HookDecision.Pass, router.OnMouseEvent(Wheel(MouseButton.WheelUp)));
        Assert.Empty(FiredActions);
    }

    [Fact]
    public void Chord_ModifierPressedWhilePaused_DoesNotActivateChord()
    {
        var table = new MappingTable([], [new ChordRule(MouseButton.XButton1, MouseButton.WheelUp, VolumeUp)]);
        InputRouter router = Router(table);

        router.SetPaused(true);
        router.OnMouseEvent(Down(MouseButton.XButton1)); // passou direto
        router.SetPaused(false);
        Assert.Equal(HookDecision.Pass, router.OnMouseEvent(Wheel(MouseButton.WheelUp)));
        Assert.Equal(HookDecision.Pass, router.OnMouseEvent(Up(MouseButton.XButton1)));
        Assert.Empty(FiredActions);
    }

    [Fact]
    public void Chord_ButtonTrigger_BlocksTriggerPair()
    {
        var table = new MappingTable([], [new ChordRule(MouseButton.XButton1, MouseButton.XButton2, CtrlV)]);
        InputRouter router = Router(table);

        router.OnMouseEvent(Down(MouseButton.XButton1));
        Assert.Equal(HookDecision.Block, router.OnMouseEvent(Down(MouseButton.XButton2)));
        Assert.Equal(HookDecision.Block, router.OnMouseEvent(Up(MouseButton.XButton2)));
        Assert.Equal(HookDecision.Block, router.OnMouseEvent(Up(MouseButton.XButton1)));
        Assert.Equal([CtrlV], FiredActions); // sem replay do X1: a combinação foi usada
    }

    /// <summary>
    /// Teste "de estresse": 100 mil eventos aleatórios, trocando a tabela e pausando no meio.
    /// Para cada botão, o "soltar" precisa ter a mesma decisão do último "apertar".
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(42)]
    [InlineData(2026)]
    public void RandomSequences_DownAndUpDecisionsAlwaysMatch(int seed)
    {
        var random = new Random(seed);
        MappingTable[] tables =
        [
            MappingTable.Empty,
            Table(Rule(MouseButton.XButton1, CtrlC), Rule(MouseButton.Middle, CtrlV)),
            new MappingTable(
                [Rule(MouseButton.XButton2, CtrlV)],
                [
                    new ChordRule(MouseButton.XButton1, MouseButton.WheelUp, VolumeUp),
                    new ChordRule(MouseButton.Right, MouseButton.XButton2, CtrlC),
                ]),
        ];
        MouseButton[] buttons = [MouseButton.Left, MouseButton.Right, MouseButton.Middle, MouseButton.XButton1, MouseButton.XButton2];
        MouseButton[] wheels = [MouseButton.WheelUp, MouseButton.WheelDown];

        InputRouter router = Router(tables[1]);
        var held = new Dictionary<MouseButton, HookDecision>();

        for (int step = 0; step < 100_000; step++)
        {
            int roll = random.Next(100);
            if (roll < 3)
            {
                router.UpdateTable(tables[random.Next(tables.Length)]);
            }
            else if (roll < 5)
            {
                router.SetPaused(!router.IsPaused);
            }
            else if (roll < 15)
            {
                router.OnMouseEvent(Wheel(wheels[random.Next(wheels.Length)]));
            }
            else
            {
                MouseButton button = buttons[random.Next(buttons.Length)];
                if (held.TryGetValue(button, out HookDecision downDecision))
                {
                    Assert.Equal(downDecision, router.OnMouseEvent(Up(button)));
                    held.Remove(button);
                }
                else
                {
                    held[button] = router.OnMouseEvent(Down(button));
                }
            }
        }

        foreach ((MouseButton button, HookDecision downDecision) in held)
        {
            Assert.Equal(downDecision, router.OnMouseEvent(Up(button)));
        }
    }
}
