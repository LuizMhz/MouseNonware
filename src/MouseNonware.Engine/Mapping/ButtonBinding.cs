using MouseNonware.Engine.Macros;
using MouseNonware.Engine.Actions;

namespace MouseNonware.Engine.Mapping;

/// <summary>Como o botão dispara a ação.</summary>
public enum TriggerMode
{
    /// <summary>
    /// Uma vez, ao apertar. Exceção: teclas e cliques de botão do mouse ficam APERTADOS enquanto
    /// o botão estiver segurado, como a tecla de verdade (veja <see cref="ButtonBinding.HoldsWhilePressed"/>).
    /// </summary>
    Once,

    /// <summary>Dispara ao apertar e repete a cada intervalo enquanto o botão estiver segurado.</summary>
    RepeatWhileHeld,

    /// <summary>Um clique liga a repetição; o clique seguinte desliga.</summary>
    Toggle,

    /// <summary>Clique curto faz uma ação; segurar além do limite faz outra.</summary>
    ShortLong,

    /// <summary>
    /// Macro no modo Sequência (Fase 5): "ao apertar" uma vez, "enquanto segura" repetindo e
    /// "ao soltar" uma vez. Vem da macro, nunca é escolhido no botão.
    /// </summary>
    Sequence,
}

/// <summary>
/// O que um botão faz: ação principal, modo de disparo e os tempos do modo.
/// </summary>
public sealed record ButtonBinding
{
    public static readonly TimeSpan DefaultRepeatInterval = TimeSpan.FromMilliseconds(100);
    public static readonly TimeSpan MinRepeatInterval = TimeSpan.FromMilliseconds(5);
    public static readonly TimeSpan DefaultLongPressThreshold = TimeSpan.FromMilliseconds(400);
    public static readonly TimeSpan MinLongPressThreshold = TimeSpan.FromMilliseconds(50);
    public static readonly TimeSpan MaxLongPressThreshold = TimeSpan.FromSeconds(10);

    public ButtonBinding(
        InputAction action,
        TriggerMode mode = TriggerMode.Once,
        TimeSpan? repeatInterval = null,
        InputAction? longAction = null,
        TimeSpan? longPressThreshold = null)
    {
        Action = action;
        Mode = mode;
        RepeatInterval = repeatInterval ?? DefaultRepeatInterval;
        LongAction = longAction;
        LongPressThreshold = longPressThreshold ?? DefaultLongPressThreshold;
        HoldsWhilePressed = mode == TriggerMode.Once && action switch
        {
            KeyChordAction => true,
            MouseClickAction click => click.Button.IsPhysical(),
            _ => false,
        };

        if (mode == TriggerMode.Sequence && action is not MacroAction { Macro.Mode: MacroMode.Sequence })
        {
            throw new ArgumentException("O modo Sequência só existe para macros no modo Sequência.");
        }

        if (mode is TriggerMode.RepeatWhileHeld or TriggerMode.Toggle or TriggerMode.Sequence && RepeatInterval < MinRepeatInterval)
        {
            throw new ArgumentException($"O intervalo de repetição mínimo é {MinRepeatInterval.TotalMilliseconds} ms.");
        }

        if (mode == TriggerMode.ShortLong)
        {
            if (longAction is null)
            {
                throw new ArgumentException("O modo clique curto/longo precisa de uma ação para o clique longo.");
            }

            if (LongPressThreshold < MinLongPressThreshold || LongPressThreshold > MaxLongPressThreshold)
            {
                throw new ArgumentException(
                    $"O limite do clique longo deve ficar entre {MinLongPressThreshold.TotalMilliseconds} e {MaxLongPressThreshold.TotalMilliseconds} ms.");
            }
        }
    }

    public InputAction Action { get; }

    public TriggerMode Mode { get; }

    public TimeSpan RepeatInterval { get; }

    /// <summary>Ação do clique longo (só no modo <see cref="TriggerMode.ShortLong"/>).</summary>
    public InputAction? LongAction { get; }

    public TimeSpan LongPressThreshold { get; }

    /// <summary>
    /// A ação fica "apertada" enquanto o botão estiver segurado e é solta junto com ele, como a
    /// tecla de verdade: teclas (Ctrl+C, Shift...) e cliques de botão do mouse no modo "uma vez".
    /// Assim Shift no botão lateral funciona como Shift, e um clique remapeado permite arrastar.
    /// </summary>
    /// <remarks>
    /// Diferença para um teclado: o Windows não faz a repetição automática de teclas simuladas.
    /// Segurar um botão com "V" escreve um "v" só; para repetir, use uma macro que repete.
    /// </remarks>
    public bool HoldsWhilePressed { get; }

    public string Describe() => Mode switch
    {
        TriggerMode.RepeatWhileHeld => $"{Action.Describe()} (repete a cada {RepeatInterval.TotalMilliseconds:0} ms enquanto segurado)",
        TriggerMode.Toggle => $"{Action.Describe()} (liga/desliga, a cada {RepeatInterval.TotalMilliseconds:0} ms)",
        TriggerMode.ShortLong => $"curto: {Action.Describe()} · longo (≥{LongPressThreshold.TotalMilliseconds:0} ms): {LongAction!.Describe()}",
        TriggerMode.Sequence => $"{Action.Describe()} (sequência: ao apertar, enquanto segura, ao soltar)",
        _ when HoldsWhilePressed => $"{Action.Describe()} (segura junto com o botão)",
        _ => Action.Describe(),
    };
}
