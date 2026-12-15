using MouseNonware.Input;

namespace MouseNonware.App.Services;

/// <summary>
/// Garante uma cópia só do app. Abrir o app de novo não mostra erro: a segunda cópia avisa a
/// primeira ("mostre a janela") e fecha.
/// </summary>
/// <remarks>
/// Dois objetos do Windows com nome, válidos para a sessão do usuário ("Local\"):
/// um <b>Mutex</b> (quem consegue criar é a primeira cópia) e um <b>EventWaitHandle</b>
/// (um "sino": a segunda cópia toca, a primeira acorda). A primeira cópia não fica com uma
/// thread parada esperando: <see cref="ThreadPool.RegisterWaitForSingleObject"/> deixa o
/// Windows avisar quando o sino tocar.
/// </remarks>
public sealed class SingleInstance : IDisposable
{
    // Fase 7: com MOUSENONWARE_HOME (cópias de teste, com outra pasta de configuração) os nomes
    // ganham um sufixo da pasta, para uma cópia de teste não esbarrar no app de verdade aberto.
    // Sem a variável (o uso normal), os nomes são os de sempre.
    private static readonly string Suffix = Environment.GetEnvironmentVariable("MOUSENONWARE_HOME") is { Length: > 0 }
        ? "." + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(AppPaths.Root.ToUpperInvariant())))[..12]
        : "";

    private static readonly string MutexName = @"Local\MouseNonware.SingleInstance" + Suffix;
    private static readonly string ShowEventName = @"Local\MouseNonware.ShowWindow" + Suffix;

    private readonly Mutex _mutex;
    private readonly EventWaitHandle? _showEvent;
    private readonly RegisteredWaitHandle? _registration;

    private SingleInstance(Mutex mutex, EventWaitHandle showEvent, Action onShowRequested)
    {
        _mutex = mutex;
        _showEvent = showEvent;
        _registration = ThreadPool.RegisterWaitForSingleObject(
            showEvent, (_, _) => onShowRequested(), null, Timeout.Infinite, executeOnlyOnce: false);
    }

    /// <summary>
    /// Tenta ser a primeira cópia. Se já existe outra, pede a ela que mostre a janela
    /// (a menos que <paramref name="notifyExisting"/> seja falso) e devolve nulo.
    /// </summary>
    /// <param name="onShowRequested">Chamado (em outra thread) quando outra cópia pedir "mostre-se".</param>
    public static SingleInstance? TryAcquire(Action onShowRequested, bool notifyExisting)
    {
        var mutex = new Mutex(initiallyOwned: true, MutexName, out bool createdNew);
        if (createdNew)
        {
            var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
            return new SingleInstance(mutex, showEvent, onShowRequested);
        }

        mutex.Dispose();
        if (notifyExisting && EventWaitHandle.TryOpenExisting(ShowEventName, out EventWaitHandle? existing))
        {
            using (existing)
            {
                // Esta cópia foi aberta pelo usuário agora, então pode trazer janelas para a frente;
                // repassa esse direito para a primeira cópia antes de tocar o sino.
                WindowInterop.AllowAnyProcessToTakeForeground();
                existing.Set();
            }
        }

        return null;
    }

    public void Dispose()
    {
        _registration?.Unregister(null);
        _showEvent?.Dispose();
        _mutex.ReleaseMutex();
        _mutex.Dispose();
    }
}
