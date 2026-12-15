using MouseNonware.Engine.Actions;

namespace MouseNonware.Engine.Mapping;

/// <summary>Regra simples: este gatilho tem este comportamento.</summary>
public sealed record DirectRule(MouseButton Trigger, ButtonBinding Binding);

/// <summary>
/// Regra de combinação: com <paramref name="HeldButton"/> segurado, o gatilho
/// <paramref name="Trigger"/> dispara a ação UMA vez. Ex.: X1 segurado + roda para cima = Volume +.
/// </summary>
public sealed record ChordRule(MouseButton HeldButton, MouseButton Trigger, InputAction Action)
{
    /// <summary>Combinações sempre disparam uma vez; o binding é criado aqui para o hook não alocar.</summary>
    public ButtonBinding Binding { get; } = new(Action);
}

/// <summary>
/// Tabela de mapeamento PRONTA e IMUTÁVEL, consultada pelo hook a cada clique.
/// </summary>
/// <remarks>
/// Tudo é pré-calculado no construtor em arrays indexados pelo número do botão, para a
/// consulta dentro do hook ser só um acesso a array (nanossegundos, sem alocação).
/// Para trocar o mapeamento, cria-se uma tabela nova e troca-se a referência de uma vez
/// (<see cref="InputRouter.UpdateTable"/>); o hook nunca vê uma tabela "pela metade".
/// </remarks>
public sealed class MappingTable
{
    private static readonly ChordRule[] NoChords = [];

    // "Reenviar o clique original" de cada botão, criado uma vez só (o hook não aloca).
    private static readonly ButtonBinding?[] ReplayBindings = CreateReplayBindings();

    private readonly ButtonBinding?[] _direct = new ButtonBinding?[MouseButtons.Count];
    private readonly ChordRule[][] _chordsByTrigger = new ChordRule[MouseButtons.Count][];
    private readonly bool[] _isChordModifier = new bool[MouseButtons.Count];

    public MappingTable(
        IEnumerable<DirectRule> directRules,
        IEnumerable<ChordRule> chordRules,
        bool ignoreAllInjectedInput = false)
    {
        DirectRules = [.. directRules];
        ChordRules = [.. chordRules];
        IgnoreAllInjectedInput = ignoreAllInjectedInput;

        foreach (DirectRule rule in DirectRules)
        {
            ValidateTrigger(rule.Trigger);
            if (_direct[(int)rule.Trigger] is not null)
            {
                throw new ArgumentException($"O gatilho {rule.Trigger} foi mapeado mais de uma vez.");
            }

            if (rule.Trigger.IsWheel() && rule.Binding.Mode != TriggerMode.Once)
            {
                throw new ArgumentException($"A roda ({rule.Trigger}) não tem apertar/soltar; só aceita o modo \"uma vez\".");
            }

            _direct[(int)rule.Trigger] = rule.Binding;
        }

        var chordLists = new List<ChordRule>?[MouseButtons.Count];
        foreach (ChordRule rule in ChordRules)
        {
            ValidateTrigger(rule.Trigger);
            if (!rule.HeldButton.IsPhysical())
            {
                throw new ArgumentException($"Só um botão físico pode ser segurado numa combinação (recebido: {rule.HeldButton}).");
            }

            if (rule.HeldButton == rule.Trigger)
            {
                throw new ArgumentException($"A combinação {rule.HeldButton}+{rule.Trigger} usa o mesmo botão duas vezes.");
            }

            List<ChordRule> list = chordLists[(int)rule.Trigger] ??= [];
            if (list.Exists(r => r.HeldButton == rule.HeldButton))
            {
                throw new ArgumentException($"A combinação {rule.HeldButton}+{rule.Trigger} foi mapeada mais de uma vez.");
            }

            list.Add(rule);
            _isChordModifier[(int)rule.HeldButton] = true;
        }

        for (int i = 0; i < MouseButtons.Count; i++)
        {
            _chordsByTrigger[i] = chordLists[i]?.ToArray() ?? NoChords;
        }
    }

    public static MappingTable Empty { get; } = new([], []);

    public IReadOnlyList<DirectRule> DirectRules { get; }

    public IReadOnlyList<ChordRule> ChordRules { get; }

    /// <summary>
    /// Se verdadeiro, ignora TODA entrada simulada (de qualquer programa, ex.: acesso remoto).
    /// Padrão falso: só a entrada do próprio MouseNonware é ignorada.
    /// </summary>
    public bool IgnoreAllInjectedInput { get; }

    /// <summary>Comportamento direto do gatilho, ou nulo se não estiver mapeado.</summary>
    public ButtonBinding? GetDirect(MouseButton trigger) => _direct[(int)trigger];

    /// <summary>Combinações em que este gatilho é o "segundo" botão.</summary>
    public ChordRule[] GetChords(MouseButton trigger) => _chordsByTrigger[(int)trigger];

    /// <summary>Este botão é segurado como modificador em alguma combinação.</summary>
    public bool IsChordModifier(MouseButton button) => _isChordModifier[(int)button];

    /// <summary>Binding que reenvia o clique original do botão (pré-criado).</summary>
    public static ButtonBinding GetReplayBinding(MouseButton button) =>
        ReplayBindings[(int)button] ?? throw new ArgumentException("Não é um botão físico.", nameof(button));

    /// <summary>O botão aparece em alguma regra (como gatilho ou como botão segurado).</summary>
    public bool UsesButton(MouseButton button) =>
        _direct[(int)button] is not null
        || _isChordModifier[(int)button]
        || _chordsByTrigger[(int)button].Length > 0;

    /// <summary>Cópia da tabela sem nenhuma regra que envolva o botão.</summary>
    public MappingTable WithoutButton(MouseButton button) => new(
        DirectRules.Where(r => r.Trigger != button),
        ChordRules.Where(r => r.Trigger != button && r.HeldButton != button),
        IgnoreAllInjectedInput);

    /// <summary>Descrição de cada regra, para mostrar na interface.</summary>
    public IEnumerable<string> Describe()
    {
        foreach (DirectRule rule in DirectRules)
        {
            yield return $"{rule.Trigger.DisplayName()} → {rule.Binding.Describe()}";
        }

        foreach (ChordRule rule in ChordRules)
        {
            yield return $"{rule.HeldButton.DisplayName()} segurado + {rule.Trigger.DisplayName()} → {rule.Action.Describe()}";
        }
    }

    private static ButtonBinding?[] CreateReplayBindings()
    {
        var bindings = new ButtonBinding?[MouseButtons.Count];
        for (int i = 0; i < bindings.Length; i++)
        {
            var button = (MouseButton)i;
            if (button.IsPhysical())
            {
                bindings[i] = new ButtonBinding(new MouseClickAction(button));
            }
        }

        return bindings;
    }

    private static void ValidateTrigger(MouseButton trigger)
    {
        if (trigger == MouseButton.None || !Enum.IsDefined(trigger))
        {
            throw new ArgumentException($"Gatilho inválido: {trigger}.");
        }
    }
}
