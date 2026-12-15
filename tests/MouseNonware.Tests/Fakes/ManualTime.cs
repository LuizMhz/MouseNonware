using MouseNonware.Engine.Abstractions;

namespace MouseNonware.Tests.Fakes;

/// <summary>
/// Relógio e espera FALSOS: o tempo só anda quando o teste chama <see cref="Advance"/>.
/// </summary>
/// <remarks>
/// As esperas vencidas são concluídas na própria chamada de Advance, e o código da Engine usa
/// ConfigureAwait(false), então a continuação roda ali mesmo, de forma síncrona. Resultado:
/// testes de tempo determinísticos e instantâneos (simular 10 s de macro leva microssegundos).
/// <para>Detalhe: o .NET só executa a continuação "na hora" se a thread atual não tiver um
/// SynchronizationContext nem um TaskScheduler especial. O xUnit usa os dois, então
/// <see cref="RunInline"/> conclui as esperas num contexto neutro.</para>
/// </remarks>
public sealed class ManualTime : IClock, IDelay
{
    private readonly Lock _lock = new();
    private readonly List<(long Deadline, long Order, TaskCompletionSource Tcs)> _pending = [];
    private long _now;
    private long _order;

    public long Timestamp => Volatile.Read(ref _now);

    public long Frequency => TimeSpan.TicksPerSecond;

    public TimeSpan Now => TimeSpan.FromTicks(Timestamp);

    /// <summary>Esperas registradas (duração pedida), na ordem.</summary>
    public List<TimeSpan> RequestedDelays { get; } = [];

    public Task DelayAsync(TimeSpan duration, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        RequestedDelays.Add(duration);
        if (duration <= TimeSpan.Zero)
        {
            return Task.CompletedTask;
        }

        var tcs = new TaskCompletionSource();
        var entry = (Timestamp + duration.Ticks, _order++, tcs);
        lock (_lock)
        {
            _pending.Add(entry);
        }

        cancellationToken.Register(() =>
        {
            lock (_lock)
            {
                _pending.Remove(entry);
            }

            tcs.TrySetCanceled(cancellationToken);
        });
        return tcs.Task;
    }

    public void Advance(TimeSpan by)
    {
        long target = Timestamp + by.Ticks;
        while (true)
        {
            (long Deadline, long Order, TaskCompletionSource Tcs) next;
            lock (_lock)
            {
                if (_pending.Count == 0)
                {
                    break;
                }

                next = _pending.MinBy(p => (p.Deadline, p.Order));
                if (next.Deadline > target)
                {
                    break;
                }

                _pending.Remove(next);
            }

            Volatile.Write(ref _now, next.Deadline);
            RunInline(() => next.Tcs.TrySetResult()); // continuação roda aqui (síncrona)
        }

        Volatile.Write(ref _now, target);
    }

    public void AdvanceMs(double ms) => Advance(TimeSpan.FromMilliseconds(ms));

    /// <summary>
    /// Executa a ação sem SynchronizationContext e no TaskScheduler padrão, para que as
    /// continuações de await (ConfigureAwait(false)) rodem imediatamente, na mesma thread.
    /// </summary>
    public static void RunInline(Action action)
    {
        SynchronizationContext? previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        try
        {
            var task = new Task(action);
            task.RunSynchronously(TaskScheduler.Default); // TaskScheduler.Current = Default lá dentro
            task.GetAwaiter().GetResult();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }
}
