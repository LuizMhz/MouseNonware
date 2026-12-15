using System.Threading.Channels;
using MouseNonware.Engine.Actions;

namespace MouseNonware.Engine.Execution;

/// <summary>
/// A fila entre o hook e a execução.
/// </summary>
/// <remarks>
/// <para>
/// Por que uma fila? O callback do hook precisa terminar em microssegundos. Enviar teclas,
/// esperar (macros) ou abrir programas demora muito mais. Então o hook só "anota" o evento
/// (<see cref="TryEnqueue"/>) e o laço desta classe, em outra thread, entrega cada evento ao
/// <see cref="TriggerDispatcher"/>, na ordem em que aconteceram.
/// </para>
/// <para>
/// A fila é um <see cref="Channel{T}"/> com um único leitor: escrever nela não trava
/// (usa estruturas lock-free) e o leitor fica dormindo sem gastar CPU até chegar algo.
/// </para>
/// <para>
/// Cancelamento: cada item carrega a "geração" em que foi enfileirado. <see cref="CancelAll"/>
/// avança a geração (descartando o que estava na fila) e manda o despachante parar tudo.
/// </para>
/// </remarks>
public sealed class ActionExecutor : ITriggerSink, IDisposable
{
    private readonly record struct QueuedEvent(TriggerEvent Event, long Generation);

    private readonly Channel<QueuedEvent> _queue = Channel.CreateUnbounded<QueuedEvent>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });

    private readonly TriggerDispatcher _dispatcher;
    private readonly CancellationTokenSource _stop = new();
    private long _generation;
    private Task? _runner;

    public ActionExecutor(TriggerDispatcher dispatcher) => _dispatcher = dispatcher;

    /// <summary>Uma ação falhou (ex.: SendInput bloqueado). Ação nula = erro interno.</summary>
    public event Action<InputAction?, Exception>? ActionFailed
    {
        add => _dispatcher.ActionFailed += value;
        remove => _dispatcher.ActionFailed -= value;
    }

    /// <summary>Total de ações executadas com sucesso (para diagnóstico).</summary>
    public long ExecutedCount => _dispatcher.ExecutedCount;

    public int RunningActivations => _dispatcher.RunningActivations;

    public void Start()
    {
        if (_runner is not null)
        {
            throw new InvalidOperationException("O executor já foi iniciado.");
        }

        // Task.Run: o laço roda no thread pool, separado da UI e do hook.
        _runner = Task.Run(() => RunAsync(_stop.Token));
    }

    public bool TryEnqueue(in TriggerEvent triggerEvent) =>
        _queue.Writer.TryWrite(new QueuedEvent(triggerEvent, Interlocked.Read(ref _generation)));

    /// <summary>
    /// Descarta tudo que está na fila e para tudo que está rodando (botão de emergência).
    /// Pode ser chamado de qualquer thread.
    /// </summary>
    public void CancelAll()
    {
        Interlocked.Increment(ref _generation);
        _dispatcher.CancelAll();
    }

    private async Task RunAsync(CancellationToken stopToken)
    {
        ChannelReader<QueuedEvent> reader = _queue.Reader;
        try
        {
            while (await reader.WaitToReadAsync(stopToken).ConfigureAwait(false))
            {
                while (reader.TryRead(out QueuedEvent item))
                {
                    if (item.Generation != Interlocked.Read(ref _generation))
                    {
                        continue; // Enfileirado antes de um CancelAll: descarta.
                    }

                    _dispatcher.Handle(item.Event);
                }
            }
        }
        catch (OperationCanceledException) when (stopToken.IsCancellationRequested)
        {
            // Encerrando o app.
        }
    }

    public void Dispose()
    {
        _dispatcher.CancelAll(); // solta teclas de macros em andamento antes de sair
        _queue.Writer.TryComplete();
        _stop.Cancel();
        try
        {
            _runner?.Wait(TimeSpan.FromSeconds(2));
        }
        catch (AggregateException)
        {
            // Já estamos encerrando; erros aqui não importam mais.
        }

        _stop.Dispose();
    }
}
