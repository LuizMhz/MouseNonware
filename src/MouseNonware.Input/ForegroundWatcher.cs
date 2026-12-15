using System.Diagnostics;
using System.Runtime.InteropServices;
using MouseNonware.Engine.Abstractions;
using MouseNonware.Engine.Profiles;
using Serilog;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Threading;
using Windows.Win32.UI.Accessibility;
using Windows.Win32.UI.WindowsAndMessaging;

namespace MouseNonware.Input;

/// <summary>
/// Descobre qual programa está em primeiro plano e avisa quando ele muda.
/// </summary>
/// <remarks>
/// <para><b>SetWinEventHook.</b> Diferente do hook de mouse, este não intercepta nada: o Windows
/// só AVISA que algo aconteceu (aqui, EVENT_SYSTEM_FOREGROUND = "outra janela ganhou o foco").
/// Com WINEVENT_OUTOFCONTEXT o aviso chega como mensagem para a thread que registrou, então,
/// de novo, é preciso uma thread com loop de mensagens. Ela é separada da thread do mouse de
/// propósito: descobrir o nome do programa leva alguns microssegundos a mais (abrir o
/// processo), e isso nunca pode atrasar um clique.</para>
///
/// <para><b>Do "handle" da janela ao nome do programa:</b>
/// janela → GetWindowThreadProcessId → número do processo (PID) → OpenProcess com
/// PROCESS_QUERY_LIMITED_INFORMATION (o mínimo de acesso, que funciona até para processos de
/// administrador) → QueryFullProcessImageName → "C:\...\chrome.exe".</para>
///
/// <para><b>Processos protegidos</b> (alguns jogos com anti-cheat) recusam até esse acesso mínimo.
/// Para eles usamos a lista de processos do sistema (System.Diagnostics.Process), que dá o nome
/// sem abrir o processo. Assim a lista de exclusão funciona justamente nesses jogos.</para>
/// </remarks>
public sealed class ForegroundWatcher : IForegroundAppProvider, IDisposable
{
    // Referência estática ao delegate: o Windows guarda só o ponteiro (mesmo cuidado do hook do mouse).
    private static WINEVENTPROC? s_callback;
    private static ForegroundWatcher? s_active;

    private readonly ILogger _log;
    private readonly ManualResetEventSlim _ready = new();
    private Thread? _thread;
    private uint _threadId;
    private HWINEVENTHOOK _hook;
    private ForegroundApp _current = ForegroundApp.Unknown;
    private bool _disposed;

    public ForegroundWatcher(ILogger log) => _log = log.ForContext<ForegroundWatcher>();

    public ForegroundApp Current => Volatile.Read(ref _current);

    /// <inheritdoc />
    public event Action<ForegroundApp>? ForegroundAppChanged;

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (Interlocked.CompareExchange(ref s_active, this, null) is not null)
        {
            throw new InvalidOperationException("Só pode existir um vigia de foco por processo.");
        }

        _thread = new Thread(ThreadMain) { IsBackground = true, Name = "MouseNonware.Foreground" };
        _thread.Start();
        _ready.Wait(TimeSpan.FromSeconds(5));
    }

    private void ThreadMain()
    {
        try
        {
            _threadId = PInvoke.GetCurrentThreadId();
            PInvoke.PeekMessage(out _, HWND.Null, 0, 0, PEEK_MESSAGE_REMOVE_TYPE.PM_NOREMOVE);

            s_callback ??= WinEventCallback;
            _hook = PInvoke.SetWinEventHook(
                PInvoke.EVENT_SYSTEM_FOREGROUND, PInvoke.EVENT_SYSTEM_FOREGROUND,
                HINSTANCE.Null, s_callback, 0, 0, PInvoke.WINEVENT_OUTOFCONTEXT);
            if (_hook.IsNull)
            {
                _log.Error("SetWinEventHook falhou; os perfis por aplicativo não vão trocar sozinhos");
            }

            // Estado inicial: quem já estava em foco quando o app abriu.
            Update(PInvoke.GetForegroundWindow());
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Falha ao iniciar o vigia de foco");
        }
        finally
        {
            _ready.Set();
        }

        while (PInvoke.GetMessage(out MSG _, HWND.Null, 0, 0) > 0)
        {
            // Nada a fazer aqui: o GetMessage é quem faz o Windows chamar o WinEventCallback.
        }

        if (!_hook.IsNull)
        {
            PInvoke.UnhookWinEvent(_hook);
        }
    }

    private static void WinEventCallback(HWINEVENTHOOK hook, uint @event, HWND hwnd, int idObject, int idChild,
        uint eventThread, uint eventTime)
    {
        try
        {
            s_active?.Update(hwnd);
        }
        catch (Exception ex)
        {
            // Nunca deixar uma exceção escapar para o Windows.
            s_active?._log.Error(ex, "Erro ao tratar a troca de foco");
        }
    }

    private void Update(HWND hwnd)
    {
        if (hwnd.IsNull)
        {
            return; // acontece por um instante durante Alt+Tab; o próximo evento traz a janela certa
        }

        ForegroundApp app = Describe(hwnd);
        ForegroundApp previous = Current;
        if (app.ProcessId == previous.ProcessId && app.ExecutableName == previous.ExecutableName)
        {
            return; // outra janela do MESMO programa: nada muda
        }

        Volatile.Write(ref _current, app);
        ForegroundAppChanged?.Invoke(app);
    }

    /// <summary>Nome e caminho do programa dono da janela.</summary>
    private static unsafe ForegroundApp Describe(HWND hwnd)
    {
        uint pid;
        PInvoke.GetWindowThreadProcessId(hwnd, &pid);
        if (pid == 0)
        {
            return ForegroundApp.Unknown;
        }

        string? path = TryGetImagePath(pid);
        string? name = path is not null ? Path.GetFileName(path) : TryGetNameFromProcessList(pid);
        return new ForegroundApp((int)pid, name, path);
    }

    private static unsafe string? TryGetImagePath(uint pid)
    {
        HANDLE process = PInvoke.OpenProcess(PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (process.IsNull)
        {
            return null; // acesso negado (processo protegido) ou o processo já fechou
        }

        try
        {
            const int capacity = 1024;
            char* buffer = stackalloc char[capacity];
            uint length = capacity;
            return PInvoke.QueryFullProcessImageName(process, PROCESS_NAME_FORMAT.PROCESS_NAME_WIN32, buffer, &length)
                ? new string(buffer, 0, (int)length)
                : null;
        }
        finally
        {
            PInvoke.CloseHandle(process);
        }
    }

    private static string? TryGetNameFromProcessList(uint pid)
    {
        try
        {
            using var process = Process.GetProcessById((int)pid);
            return process.ProcessName + ".exe";
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or ExternalException)
        {
            return null; // o processo fechou nesse meio-tempo
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_threadId != 0)
        {
            PInvoke.PostThreadMessage(_threadId, PInvoke.WM_QUIT, default, default);
            _thread?.Join(TimeSpan.FromSeconds(2));
        }

        Interlocked.CompareExchange(ref s_active, null, this);
        _ready.Dispose();
    }
}
