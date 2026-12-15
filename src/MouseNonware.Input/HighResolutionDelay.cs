using System.Diagnostics;
using Microsoft.Win32.SafeHandles;
using MouseNonware.Engine.Abstractions;
using Windows.Win32;
using Windows.Win32.Foundation;

namespace MouseNonware.Input;

/// <summary>
/// Esperas precisas para macros, usando o timer de ALTA RESOLUÇÃO do Windows.
/// </summary>
/// <remarks>
/// <para><b>O problema.</b> <c>Task.Delay</c> e <c>Thread.Sleep</c> dependem do "relógio do sistema",
/// que por padrão anda em passos de ~15,6 ms. Pedir 5 ms costuma dar 15 ms; pedir 20 ms pode dar 31 ms.
/// Para macros (ex.: clicar a cada 10 ms), isso é inaceitável.</para>
///
/// <para><b>A solução em duas etapas.</b></para>
/// <list type="number">
/// <item>Uma thread dedicada dorme num <i>waitable timer</i> criado com
/// <c>CREATE_WAITABLE_TIMER_HIGH_RESOLUTION</c> (Windows 10 1803+), que acorda com erro abaixo de
/// 1 ms sem mudar o relógio do sistema inteiro (como o antigo <c>timeBeginPeriod</c> fazia).</item>
/// <item>Ela acorda um pouco ANTES do prazo (a "margem") e gira no <see cref="Stopwatch"/> até o
/// instante exato. Girar gasta CPU, por isso a margem é curta (0,5 ms).</item>
/// </list>
///
/// <para><b>Uma thread para todas as esperas.</b> Os prazos pendentes ficam numa fila de prioridade
/// (o mais próximo primeiro). A thread sempre dorme até o próximo prazo; quando chega uma espera mais
/// curta, um evento (<c>_wake</c>) a acorda para recalcular. Ao vencer, a <see cref="Task"/> da espera
/// é concluída e a macro continua no thread pool.</para>
/// </remarks>
public sealed class HighResolutionDelay : IDelay, IDisposable
{
    // Direitos pedidos ao criar o timer (documentação de CreateWaitableTimerEx):
    // SYNCHRONIZE (0x00100000) para esperar nele e TIMER_MODIFY_STATE (0x0002) para programá-lo.
    private const uint TimerAccess = 0x00100000 | 0x0002;

    private readonly PriorityQueue<Entry, long> _queue = new();
    private readonly List<Entry> _due = [];
    private readonly Lock _lock = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly TimerWaitHandle _timer;
    private readonly Thread _thread;
    private readonly long _spinTicks;
    private volatile bool _disposed;

    /// <param name="spinMargin">Quanto antes do prazo parar de dormir e começar a girar. Padrão 0,5 ms.</param>
    public HighResolutionDelay(TimeSpan? spinMargin = null)
    {
        SafeWaitHandle? handle = CreateTimer(PInvoke.CREATE_WAITABLE_TIMER_HIGH_RESOLUTION);
        IsHighResolution = handle is not null;
        handle ??= CreateTimer(0) ?? throw new InvalidOperationException("Não foi possível criar o timer do Windows.");
        _timer = new TimerWaitHandle(handle);

        // Sem o timer de alta resolução (Windows antigo), o sono pode errar até ~16 ms;
        // a margem maior compensa girando mais (mais CPU, mesma precisão).
        TimeSpan margin = spinMargin ?? (IsHighResolution ? TimeSpan.FromMilliseconds(0.5) : TimeSpan.FromMilliseconds(16));
        _spinTicks = (long)(margin.TotalSeconds * Stopwatch.Frequency);

        _thread = new Thread(ThreadMain)
        {
            IsBackground = true,
            Name = "MouseNonware.Timer",
            Priority = ThreadPriority.Highest,
        };
        _thread.Start();
    }

    /// <summary>O Windows aceitou o timer de alta resolução.</summary>
    public bool IsHighResolution { get; }

    public Task DelayAsync(TimeSpan duration, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled(cancellationToken);
        }

        if (duration <= TimeSpan.Zero)
        {
            return Task.CompletedTask;
        }

        long deadline = Stopwatch.GetTimestamp() + (long)(duration.TotalSeconds * Stopwatch.Frequency);
        var entry = new Entry();
        if (cancellationToken.CanBeCanceled)
        {
            entry.Registration = cancellationToken.Register(
                static state =>
                {
                    var (e, token) = ((Entry, CancellationToken))state!;
                    e.TrySetCanceled(token);
                },
                (entry, cancellationToken));
        }

        lock (_lock)
        {
            _queue.Enqueue(entry, deadline);
            if (_queue.Peek() == entry)
            {
                _wake.Set(); // é o prazo mais próximo: a thread precisa recalcular o sono
            }
        }

        return entry.Task;
    }

    private unsafe void ThreadMain()
    {
        WaitHandle[] handles = [_timer, _wake];
        while (!_disposed)
        {
            long nextDeadline = CollectDue(Stopwatch.GetTimestamp());
            foreach (Entry entry in _due)
            {
                entry.Complete();
            }

            _due.Clear();

            if (nextDeadline == long.MaxValue)
            {
                _wake.WaitOne(); // nada pendente: dorme até chegar uma espera
                continue;
            }

            long remaining = nextDeadline - Stopwatch.GetTimestamp();
            if (remaining <= _spinTicks)
            {
                // Etapa 2: últimos instantes girando no Stopwatch (precisão de microssegundos).
                while (Stopwatch.GetTimestamp() < nextDeadline)
                {
                    Thread.SpinWait(20);
                }

                continue;
            }

            // Etapa 1: dorme no timer até (prazo − margem). Valor NEGATIVO = tempo relativo,
            // em unidades de 100 ns.
            long dueTime = -(long)((remaining - _spinTicks) * 10_000_000.0 / Stopwatch.Frequency);
            PInvoke.SetWaitableTimer(_timer.SafeWaitHandle, in dueTime, 0, null, null, false);
            WaitHandle.WaitAny(handles);
        }
    }

    /// <summary>Tira da fila as esperas vencidas (e as canceladas) e devolve o próximo prazo.</summary>
    private long CollectDue(long now)
    {
        lock (_lock)
        {
            while (_queue.TryPeek(out Entry? entry, out long deadline))
            {
                if (entry.Task.IsCompleted)
                {
                    _queue.Dequeue(); // cancelada antes do prazo
                    continue;
                }

                if (deadline > now)
                {
                    return deadline;
                }

                _queue.Dequeue();
                _due.Add(entry);
            }

            return long.MaxValue;
        }
    }

    private static unsafe SafeWaitHandle? CreateTimer(uint flags)
    {
        HANDLE handle = PInvoke.CreateWaitableTimerEx(null, (PCWSTR)null, flags, TimerAccess);
        return handle.IsNull ? null : new SafeWaitHandle((nint)handle.Value, ownsHandle: true);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _wake.Set();
        _thread.Join(TimeSpan.FromSeconds(1));
        lock (_lock)
        {
            while (_queue.TryDequeue(out Entry? entry, out _))
            {
                entry.TrySetCanceled();
            }
        }

        _timer.Dispose();
        _wake.Dispose();
    }

    /// <summary>Uma espera pendente. RunContinuationsAsynchronously: a macro continua no thread
    /// pool, e não na thread do timer (que precisa ficar livre para os outros prazos).</summary>
    private sealed class Entry() : TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)
    {
        public CancellationTokenRegistration Registration { get; set; }

        public void Complete()
        {
            TrySetResult();
            Registration.Dispose();
        }
    }

    /// <summary>Permite esperar no handle do timer com <see cref="WaitHandle.WaitAny(WaitHandle[])"/>.</summary>
    private sealed class TimerWaitHandle : WaitHandle
    {
        public TimerWaitHandle(SafeWaitHandle handle) => SafeWaitHandle = handle;
    }
}
