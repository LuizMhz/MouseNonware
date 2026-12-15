using MouseNonware.Engine.Abstractions;
using MouseNonware.Engine.Actions;
using MouseNonware.Engine.Mapping;

namespace MouseNonware.Engine.Execution;

/// <summary>
/// Aplica os MODOS de disparo (uma vez, repetir, alternar, curto/longo, sequência) aos eventos de botão.
/// </summary>
/// <remarks>
/// <para><b>Threads:</b> <see cref="Handle"/> é chamado por uma única thread (o laço do
/// <see cref="ActionExecutor"/>) e nunca espera: cada execução que demora (macro, repetição,
/// timer do clique longo) vira uma <see cref="Task"/> independente, a "ativação".
/// Só <see cref="CancelAll"/> pode vir de outra thread.</para>
/// <para><b>Cancelamento em dois níveis:</b> cada ativação tem o próprio token (ex.: soltar o botão
/// para a repetição) ligado a um token global (o botão de emergência para tudo).</para>
/// <para><b>Curto × longo sem corrida:</b> o timer do clique longo e o "soltar" disputam quem
/// chega primeiro com <see cref="Interlocked.CompareExchange(ref int, int, int)"/>. Só o vencedor
/// dispara; assim nunca saem as duas ações, mesmo soltando exatamente no limite.</para>
/// </remarks>
public sealed class TriggerDispatcher
{
    private const int RacePending = 0;
    private const int RaceLongWon = 1;
    private const int RaceShortWon = 2;

    private readonly ActionRunner _runner;
    private readonly IDelay _delay;
    private readonly IClock _clock;
    private readonly ButtonActivity[] _buttons = new ButtonActivity[MouseButtons.Count];
    private readonly Lock _globalLock = new();
    private CancellationTokenSource _global = new();
    private volatile bool _resetPending;
    private long _executed;

    public TriggerDispatcher(ActionRunner runner, IDelay delay, IClock clock)
    {
        _runner = runner;
        _delay = delay;
        _clock = clock;
        for (int i = 0; i < _buttons.Length; i++)
        {
            _buttons[i] = new ButtonActivity();
        }
    }

    /// <summary>Uma ação falhou (ação nula = erro interno fora de uma ação). Roda na thread em que a ação estava.</summary>
    public event Action<InputAction?, Exception>? ActionFailed;

    /// <summary>Quantas ações rodaram até o fim sem erro.</summary>
    public long ExecutedCount => Interlocked.Read(ref _executed);

    /// <summary>Número de ativações em andamento (repetições, macros, timers). Para diagnóstico e testes.</summary>
    public int RunningActivations => Volatile.Read(ref _running);

    private int _running;

    public void Handle(in TriggerEvent e)
    {
        if (_resetPending)
        {
            ResetButtons();
        }

        CancellationToken global = GlobalToken;
        ButtonActivity activity = _buttons[(int)e.Button];
        ButtonBinding binding = e.Binding;

        switch (e.Signal)
        {
            case TriggerSignal.Fired:
                Start(ct => RunCountedAsync(binding.Action, ct), CancellationTokenSource.CreateLinkedTokenSource(global));
                break;

            case TriggerSignal.Pressed:
                OnPressed(activity, binding, global);
                break;

            case TriggerSignal.Released:
                OnReleased(activity, binding, global);
                break;

            case TriggerSignal.Aborted:
                if (binding.Mode is TriggerMode.RepeatWhileHeld or TriggerMode.ShortLong or TriggerMode.Sequence || binding.HoldsWhilePressed)
                {
                    activity.Stop();
                }

                break;
        }
    }

    /// <summary>Para TUDO: repetições, alternâncias, timers e macros. Pode ser chamado de qualquer thread.</summary>
    public void CancelAll()
    {
        CancellationTokenSource old;
        lock (_globalLock)
        {
            old = _global;
            _global = new CancellationTokenSource();
        }

        _resetPending = true; // o estado por botão é limpo no próximo Handle, na thread certa
        old.Cancel();
    }

    private CancellationToken GlobalToken
    {
        get
        {
            lock (_globalLock)
            {
                return _global.Token;
            }
        }
    }

    private void OnPressed(ButtonActivity activity, ButtonBinding binding, CancellationToken global)
    {
        switch (binding.Mode)
        {
            case TriggerMode.Once when binding.HoldsWhilePressed:
                activity.Stop();
                activity.Begin(this, ct => HoldAsync(binding.Action, ct), global);
                break;

            case TriggerMode.Once:
                // Se a ação anterior deste botão (ex.: uma macro longa) ainda está rodando,
                // o novo clique é ignorado, para não empilhar execuções.
                if (activity.IsBusy)
                {
                    return;
                }

                activity.Begin(this, ct => RunCountedAsync(binding.Action, ct), global);
                break;

            case TriggerMode.RepeatWhileHeld:
                activity.Stop();
                activity.Begin(this, ct => RepeatAsync(binding, ct), global);
                break;

            case TriggerMode.Toggle:
                if (activity.ToggledOn)
                {
                    activity.Stop();
                    activity.ToggledOn = false;
                }
                else
                {
                    activity.Stop();
                    activity.Begin(this, ct => RepeatAsync(binding, ct), global);
                    activity.ToggledOn = true;
                }

                break;

            case TriggerMode.Sequence:
                // Um aperto novo interrompe a sequência anterior deste botão (o que ela segurava é solto).
                activity.Stop();
                var released = new CancellationTokenSource();
                activity.SequenceReleased = released;
                activity.Begin(this, ct => SequenceAsync(binding, released, ct), global);
                break;

            case TriggerMode.ShortLong:
                activity.Stop();
                var race = new StrongBox();
                activity.Race = race;
                activity.Begin(this, ct => LongPressAsync(binding, race, ct), global);
                break;
        }
    }

    private void OnReleased(ButtonActivity activity, ButtonBinding binding, CancellationToken global)
    {
        switch (binding.Mode)
        {
            case TriggerMode.RepeatWhileHeld:
            case TriggerMode.Once when binding.HoldsWhilePressed:
                activity.Stop(); // na "segurada", parar = soltar a tecla (veja HoldAsync)
                break;

            case TriggerMode.Sequence:
                // Soltar NÃO cancela: avisa a sequência, que termina a volta atual e roda "ao soltar".
                CancellationTokenSource? signal = activity.SequenceReleased;
                activity.SequenceReleased = null;
                try
                {
                    signal?.Cancel();
                }
                catch (ObjectDisposedException)
                {
                    // A sequência já tinha terminado.
                }

                break;

            case TriggerMode.ShortLong:
                StrongBox? race = activity.Race;
                activity.Race = null;
                if (race is not null && Interlocked.CompareExchange(ref race.Value, RaceShortWon, RacePending) == RacePending)
                {
                    // Soltou antes do limite: cancela o timer e faz a ação curta.
                    activity.Stop();
                    activity.Begin(this, ct => RunCountedAsync(binding.Action, ct), global);
                }

                // Senão o clique longo já venceu: a ação longa continua até o fim.
                break;
        }
    }

    private async Task RunCountedAsync(InputAction action, CancellationToken ct)
    {
        try
        {
            await _runner.RunAsync(action, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new ActionFailedException(action, ex);
        }

        Interlocked.Increment(ref _executed);
    }

    /// <summary>
    /// Aperta a tecla/botão e espera o botão ser solto (o token ser cancelado); então solta.
    /// O "finally" garante a soltura também na emergência, ao pausar ou ao trocar de configuração.
    /// </summary>
    private async Task HoldAsync(InputAction action, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            _runner.Press(action);
        }
        catch (Exception ex)
        {
            throw new ActionFailedException(action, ex);
        }

        Interlocked.Increment(ref _executed);
        var released = new TaskCompletionSource();
        try
        {
            // Espera o cancelamento sem gastar nada (sem timer, só um registro no token). Sem
            // RunContinuationsAsynchronously, o resto deste método roda DENTRO do Cancel(): a tecla
            // é solta no mesmo instante em que o botão é solto, antes do próximo evento.
            await using (ct.Register(static state => ((TaskCompletionSource)state!).TrySetCanceled(), released))
            {
                await released.Task.ConfigureAwait(false);
            }
        }
        finally
        {
            try
            {
                _runner.Release(action);
            }
            catch (Exception)
            {
                // Melhor esforço, como no fim das macros: o erro original (se houver) é o que importa.
            }
        }
    }

    /// <summary>
    /// Executa, espera o intervalo, executa de novo... até o token ser cancelado.
    /// Os instantes são calculados a partir do início (início + k × intervalo), então pequenos
    /// atrasos não se acumulam. Se uma execução demorar mais que o intervalo, a próxima começa
    /// logo em seguida, sem tentar "compensar" com uma rajada.
    /// </summary>
    private async Task RepeatAsync(ButtonBinding binding, CancellationToken ct)
    {
        long intervalTicks = (long)(binding.RepeatInterval.TotalSeconds * _clock.Frequency);
        long start = _clock.Timestamp;
        long k = 0;
        while (true)
        {
            await RunCountedAsync(binding.Action, ct).ConfigureAwait(false);
            k++;
            long wait = start + (k * intervalTicks) - _clock.Timestamp;
            if (wait > 0)
            {
                await _delay.DelayAsync(TimeSpan.FromSeconds(wait / (double)_clock.Frequency), ct).ConfigureAwait(false);
            }
            else
            {
                start = _clock.Timestamp;
                k = 0;
                ct.ThrowIfCancellationRequested();
            }
        }
    }

    /// <summary>
    /// Modo Sequência: "ao apertar" uma vez; "enquanto segura" repetindo (início a início a cada
    /// intervalo, como a repetição) até soltar; e "ao soltar" uma vez. As três partes dividem o
    /// registro do que está apertado, então um Shift apertado no começo pode ser solto no fim.
    /// </summary>
    /// <remarks>
    /// Soltar o botão não corta a volta que está rodando: ela termina e então vem "ao soltar".
    /// O cancelamento de verdade (emergência, pausa, troca de configuração, novo aperto) para tudo
    /// na hora e solta o que estiver apertado, sem rodar "ao soltar".
    /// </remarks>
    private async Task SequenceAsync(ButtonBinding binding, CancellationTokenSource released, CancellationToken ct)
    {
        var macro = ((MacroAction)binding.Action).Macro;
        using ActionRunner.StepSession session = _runner.BeginSteps();
        try
        {
            await RunPartAsync(session, macro.PressSteps, binding.Action, ct).ConfigureAwait(false);

            if (!macro.HoldSteps.IsEmpty)
            {
                long intervalTicks = (long)(binding.RepeatInterval.TotalSeconds * _clock.Frequency);
                long start = _clock.Timestamp;
                long k = 0;
                using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(ct, released.Token);
                while (!released.IsCancellationRequested)
                {
                    await RunPartAsync(session, macro.HoldSteps, binding.Action, ct).ConfigureAwait(false);
                    k++;
                    long wait = start + (k * intervalTicks) - _clock.Timestamp;
                    if (wait <= 0)
                    {
                        start = _clock.Timestamp;
                        k = 0;
                        ct.ThrowIfCancellationRequested();
                        continue;
                    }

                    try
                    {
                        await _delay.DelayAsync(TimeSpan.FromSeconds(wait / (double)_clock.Frequency), waitCts.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                    {
                        break; // soltou durante a espera: vai para "ao soltar"
                    }
                }
            }

            await RunPartAsync(session, macro.ReleaseSteps, binding.Action, ct).ConfigureAwait(false);
            Interlocked.Increment(ref _executed);
        }
        finally
        {
            released.Dispose();
        }
    }

    private static async Task RunPartAsync(ActionRunner.StepSession session, System.Collections.Immutable.ImmutableArray<Macros.MacroStep> steps,
        InputAction action, CancellationToken ct)
    {
        if (steps.IsEmpty)
        {
            return;
        }

        try
        {
            await session.RunAsync(steps, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new ActionFailedException(action, ex);
        }
    }

    private async Task LongPressAsync(ButtonBinding binding, StrongBox race, CancellationToken ct)
    {
        await _delay.DelayAsync(binding.LongPressThreshold, ct).ConfigureAwait(false);
        if (Interlocked.CompareExchange(ref race.Value, RaceLongWon, RacePending) == RacePending)
        {
            await RunCountedAsync(binding.LongAction!, ct).ConfigureAwait(false);
        }
    }

    private Task Start(Func<CancellationToken, Task> work, CancellationTokenSource cts) =>
        RunGuardedAsync(work, cts);

    /// <summary>Roda uma ativação tratando cancelamento e erros, e libera o token no fim.</summary>
    private async Task RunGuardedAsync(Func<CancellationToken, Task> work, CancellationTokenSource cts)
    {
        Interlocked.Increment(ref _running);
        try
        {
            await work(cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            // Parada pedida (soltou o botão, desligou, emergência): comportamento normal.
        }
        catch (ActionFailedException ex)
        {
            ActionFailed?.Invoke(ex.Action, ex.InnerException!);
        }
        catch (Exception ex)
        {
            ActionFailed?.Invoke(null, ex);
        }
        finally
        {
            Interlocked.Decrement(ref _running);
            // Um token "ligado" (linked) se registra no token global; sem Dispose ele ficaria
            // preso lá para sempre e acumularia memória a cada clique.
            cts.Dispose();
        }
    }

    private void ResetButtons()
    {
        _resetPending = false;
        foreach (ButtonActivity activity in _buttons)
        {
            activity.Stop();
            activity.ToggledOn = false;
            activity.Race = null;
            activity.SequenceReleased = null;
        }
    }

    /// <summary>Uma caixinha com um int, para o CompareExchange do curto × longo.</summary>
    private sealed class StrongBox
    {
        public int Value;
    }

    /// <summary>Estado de execução de um botão. Só a thread do <see cref="Handle"/> mexe aqui.</summary>
    private sealed class ButtonActivity
    {
        private CancellationTokenSource? _cts;
        private Task? _task;

        public bool ToggledOn { get; set; }

        public StrongBox? Race { get; set; }

        /// <summary>Sequência em andamento: cancelar este token = "o botão foi solto".</summary>
        public CancellationTokenSource? SequenceReleased { get; set; }

        public bool IsBusy => _task is { IsCompleted: false };

        public void Begin(TriggerDispatcher owner, Func<CancellationToken, Task> work, CancellationToken global)
        {
            _cts = CancellationTokenSource.CreateLinkedTokenSource(global);
            _task = owner.Start(work, _cts);
        }

        public void Stop()
        {
            CancellationTokenSource? cts = _cts;
            _cts = null;
            _task = null;
            if (cts is null)
            {
                return;
            }

            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // A ativação já terminou e liberou o token: nada a parar.
            }
        }
    }
}

/// <summary>Embrulha o erro de uma ação para o despachante saber QUAL ação falhou.</summary>
internal sealed class ActionFailedException(InputAction action, Exception inner)
    : Exception(inner.Message, inner)
{
    public InputAction Action { get; } = action;
}
