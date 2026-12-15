using System.Diagnostics;

namespace MouseNonware.Engine.Abstractions;

/// <summary>Relógio monotônico (nunca anda para trás, não muda com o horário do Windows).</summary>
public interface IClock
{
    /// <summary>Instante atual em "ticks" deste relógio.</summary>
    long Timestamp { get; }

    /// <summary>Quantos ticks por segundo.</summary>
    long Frequency { get; }
}

/// <summary>Relógio real, baseado no <see cref="Stopwatch"/> (resolução abaixo de 1 µs).</summary>
public sealed class StopwatchClock : IClock
{
    public static StopwatchClock Instance { get; } = new();

    public long Timestamp => Stopwatch.GetTimestamp();

    public long Frequency => Stopwatch.Frequency;
}

public static class ClockExtensions
{
    public static TimeSpan ElapsedSince(this IClock clock, long startTimestamp) =>
        TimeSpan.FromSeconds((clock.Timestamp - startTimestamp) / (double)clock.Frequency);
}
