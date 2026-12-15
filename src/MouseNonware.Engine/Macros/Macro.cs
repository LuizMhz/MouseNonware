using System.Collections.Immutable;

namespace MouseNonware.Engine.Macros;

/// <summary>
/// Como a macro se comporta no botão em que for colocada (Fase 5: o modo é da macro, como no
/// G Hub, e não mais do botão).
/// </summary>
public enum MacroMode
{
    /// <summary>Roda uma vez a cada aperto.</summary>
    Once,

    /// <summary>Roda ao apertar e repete a cada intervalo enquanto o botão estiver segurado.</summary>
    RepeatWhileHeld,

    /// <summary>Um aperto liga a repetição; o aperto seguinte desliga.</summary>
    Toggle,

    /// <summary>
    /// Três partes: "ao apertar" (uma vez), "enquanto segura" (repete) e "ao soltar" (uma vez).
    /// Ex.: apertar Shift, clicar várias vezes e soltar o Shift no fim.
    /// </summary>
    Sequence,
}

/// <summary>Uma macro: nome, passos (executados em ordem) e modo.</summary>
public sealed class Macro
{
    public static readonly TimeSpan DefaultRepeatInterval = TimeSpan.FromMilliseconds(100);
    public static readonly TimeSpan MinRepeatInterval = TimeSpan.FromMilliseconds(5);

    public Macro(string name, IEnumerable<MacroStep> steps, MacroMode mode = MacroMode.Once, TimeSpan? repeatInterval = null)
    {
        Name = string.IsNullOrWhiteSpace(name) ? throw new ArgumentException("A macro precisa de um nome.", nameof(name)) : name.Trim();
        Steps = [.. steps];
        Mode = Enum.IsDefined(mode) ? mode : throw new ArgumentOutOfRangeException(nameof(mode));
        if (mode == MacroMode.Sequence)
        {
            throw new ArgumentException("Use Macro.CreateSequence para o modo Sequência.", nameof(mode));
        }

        RepeatInterval = repeatInterval ?? DefaultRepeatInterval;
        if (RepeatInterval < MinRepeatInterval)
        {
            throw new ArgumentException($"O intervalo de repetição mínimo é {MinRepeatInterval.TotalMilliseconds} ms.", nameof(repeatInterval));
        }
    }

    public string Name { get; }

    public MacroMode Mode { get; }

    /// <summary>Intervalo entre o início de uma repetição e o da próxima (modos que repetem).</summary>
    public TimeSpan RepeatInterval { get; }

    /// <summary>
    /// Passos de uma execução "inteira". No modo Sequência é "ao apertar" seguido de "ao soltar":
    /// o que a macro faz num clique rápido (roda, combinações e clique curto/longo usam isto).
    /// </summary>
    public ImmutableArray<MacroStep> Steps { get; private init; }

    /// <summary>Modo Sequência: roda uma vez quando o botão é apertado.</summary>
    public ImmutableArray<MacroStep> PressSteps { get; private init; } = [];

    /// <summary>Modo Sequência: repete enquanto o botão estiver segurado (a cada <see cref="RepeatInterval"/>).</summary>
    public ImmutableArray<MacroStep> HoldSteps { get; private init; } = [];

    /// <summary>Modo Sequência: roda uma vez quando o botão é solto.</summary>
    public ImmutableArray<MacroStep> ReleaseSteps { get; private init; } = [];

    /// <summary>Cria uma macro no modo Sequência (três partes).</summary>
    public static Macro CreateSequence(string name, IEnumerable<MacroStep> onPress, IEnumerable<MacroStep> whileHolding,
        IEnumerable<MacroStep> onRelease, TimeSpan? repeatInterval = null)
    {
        ImmutableArray<MacroStep> press = [.. onPress], hold = [.. whileHolding], release = [.. onRelease];
        if (press.IsEmpty && hold.IsEmpty && release.IsEmpty)
        {
            throw new ArgumentException("A sequência está vazia: coloque passos em pelo menos uma das três partes.");
        }

        Macro macro = new(name, [], MacroMode.Once, repeatInterval);
        return new Macro(macro, press, hold, release);
    }

    /// <summary>Construtor interno do modo Sequência (copia nome e intervalo já validados).</summary>
    private Macro(Macro validated, ImmutableArray<MacroStep> press, ImmutableArray<MacroStep> hold, ImmutableArray<MacroStep> release)
    {
        Name = validated.Name;
        RepeatInterval = validated.RepeatInterval;
        Mode = MacroMode.Sequence;
        PressSteps = press;
        HoldSteps = hold;
        ReleaseSteps = release;
        Steps = [.. press, .. release];
    }

    /// <summary>Duração mínima e máxima somando as esperas (útil para a interface).</summary>
    public (TimeSpan Min, TimeSpan Max) EstimatedDuration()
    {
        int min = 0, max = 0;
        foreach (MacroStep step in Mode == MacroMode.Sequence ? [.. PressSteps, .. HoldSteps, .. ReleaseSteps] : Steps)
        {
            switch (step)
            {
                case DelayStep d:
                    min += d.Milliseconds;
                    max += d.Milliseconds;
                    break;
                case RandomDelayStep r:
                    min += r.MinMilliseconds;
                    max += r.MaxMilliseconds;
                    break;
            }
        }

        return (TimeSpan.FromMilliseconds(min), TimeSpan.FromMilliseconds(max));
    }
}

/// <summary>Um passo de macro.</summary>
public abstract record MacroStep
{
    /// <summary>Maior espera aceita num passo (10 minutos).</summary>
    public const int MaxDelayMilliseconds = 600_000;

    public abstract string Describe();
}

/// <summary>Aperta (e mantém apertada) uma tecla.</summary>
public sealed record KeyDownStep(VirtualKey Key) : MacroStep
{
    public override string Describe() => $"Tecla ↓ {KeyChord.KeyDisplayName(Key)}";
}

/// <summary>Solta uma tecla.</summary>
public sealed record KeyUpStep(VirtualKey Key) : MacroStep
{
    public override string Describe() => $"Tecla ↑ {KeyChord.KeyDisplayName(Key)}";
}

/// <summary>Aperta (e mantém) um botão do mouse.</summary>
public sealed record MouseDownStep(MouseButton Button) : MacroStep
{
    public override string Describe() => $"Botão ↓ {Button.DisplayName()}";
}

/// <summary>Solta um botão do mouse.</summary>
public sealed record MouseUpStep(MouseButton Button) : MacroStep
{
    public override string Describe() => $"Botão ↑ {Button.DisplayName()}";
}

/// <summary>Clique completo (apertar e soltar) de um botão.</summary>
public sealed record ClickStep(MouseButton Button) : MacroStep
{
    public override string Describe() => $"Clique {Button.DisplayName()}";
}

/// <summary>Um degrau da roda.</summary>
public sealed record WheelStep(MouseButton Direction) : MacroStep
{
    public override string Describe() => Direction.DisplayName();
}

/// <summary>Espera um tempo fixo.</summary>
public sealed record DelayStep(int Milliseconds) : MacroStep
{
    public override string Describe() => $"Espera {Milliseconds} ms";
}

/// <summary>Espera um tempo sorteado entre mínimo e máximo (inclusive).</summary>
public sealed record RandomDelayStep(int MinMilliseconds, int MaxMilliseconds) : MacroStep
{
    public override string Describe() => $"Espera aleatória {MinMilliseconds}–{MaxMilliseconds} ms";
}
