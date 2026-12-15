using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using MouseNonware.Engine;
using MouseNonware.Engine.Concurrency;
using MouseNonware.Engine.Actions;
using MouseNonware.Engine.Mapping;
using MouseNonware.Engine.Profiles;
using MouseNonware.Engine.Recording;
using Serilog;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace MouseNonware.Input;

/// <summary>
/// Instala o hook global de mouse (WH_MOUSE_LL) numa thread dedicada e cuida dele.
/// Durante a gravação de macros, instala também o hook de teclado (WH_KEYBOARD_LL).
/// </summary>
/// <remarks>
/// <para><b>Como um hook de baixo nível funciona.</b> Com WH_MOUSE_LL, o Windows chama a nossa
/// função (o "callback") ANTES de entregar cada evento de mouse a qualquer programa. O callback
/// decide: repassar (CallNextHookEx) ou engolir (retornar 1). Mas a chamada não acontece "do nada":
/// o Windows entrega o evento como uma mensagem para a thread que instalou o hook, e o callback
/// só roda quando essa thread está dentro de GetMessage/PeekMessage. Por isso esta classe cria uma
/// thread só para o hook, com um loop de mensagens que não faz mais nada.</para>
///
/// <para><b>Por que tão rápido.</b> Enquanto o callback não retorna, o cursor do usuário inteiro
/// fica parado. Se passar do LowLevelHooksTimeout (cerca de 1 s no Windows 10/11), o Windows remove
/// o hook EM SILÊNCIO. Então o callback só lê o evento, consulta o <see cref="InputRouter"/>
/// (arrays em memória) e escreve em filas sem lock.</para>
///
/// <para><b>O bug clássico do GC.</b> O Windows guarda só um ponteiro para a função. Se o delegate
/// .NET que gerou esse ponteiro for coletado pelo GC, o ponteiro passa a apontar para lixo e o app
/// cai minutos depois. Solução: o delegate fica num campo ESTÁTICO (<see cref="s_hookProc"/>),
/// que vive enquanto o processo viver.</para>
///
/// <para><b>Vigia (watchdog).</b> Não existe API para perguntar "meu hook ainda está ativo?".
/// A cada 2 s um timer compara: o cursor mexeu, mas o callback não foi chamado nenhuma vez?
/// Duas checagens seguidas assim indicam que o Windows removeu o hook, e ele é reinstalado.</para>
///
/// <para><b>Desligar em programas excluídos</b> (Fase 3): <see cref="SetSuspended"/> REMOVE o hook
/// do mouse (não só ignora os eventos), para o app realmente não estar no caminho do mouse em
/// jogos com anti-cheat. O vigia não reinstala enquanto estiver suspenso.</para>
///
/// <para><b>Atalhos de camada</b> (Fase 3): registrados com RegisterHotKey nesta mesma thread.
/// O Windows só avisa quando o atalho é APERTADO; para o modo "segurar", um timer de 15 ms
/// confere com GetAsyncKeyState quando a tecla foi solta (sem hook de teclado).</para>
///
/// <para><b>Teclado só na gravação.</b> O hook de teclado existe apenas entre
/// <see cref="StartRecording"/> e <see cref="StopRecording"/>. Ele nunca bloqueia teclas, nunca
/// grava no log, e só coloca os eventos numa fila em memória que vira passos de macro.</para>
/// </remarks>
public sealed class InputHookThread : IDisposable
{
    private const int HotkeyIdPrimary = 1;
    private const int HotkeyIdBreak = 2;
    private const uint WmReinstallHook = PInvoke.WM_APP + 1;
    private const uint WmStartKeyboardHook = PInvoke.WM_APP + 2;
    private const uint WmStopKeyboardHook = PInvoke.WM_APP + 3;
    private const uint WmSuspendHook = PInvoke.WM_APP + 4;
    private const uint WmResumeHook = PInvoke.WM_APP + 5;
    private const uint WmUpdateLayerHotkeys = PInvoke.WM_APP + 6;
    private const uint WmUpdateEmergencyHotkey = PInvoke.WM_APP + 7;
    private const int FirstLayerHotkeyId = 100;
    private const uint HoldPollMilliseconds = 15;
    private static readonly TimeSpan WatchdogPeriod = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan MaxReinstallBackoff = TimeSpan.FromSeconds(60);

    // Referência estática ao delegate: impede que o GC o colete enquanto o Windows o usa.
    private static HOOKPROC? s_hookProc;
    private static HOOKPROC? s_keyboardProc;

    // O callback é estático (exigência do ponteiro fixo); ele encontra a instância por aqui.
    private static InputHookThread? s_active;

    private readonly InputRouter _router;
    private readonly SpscRingBuffer<MouseEventRecord> _diagnostics;
    private readonly ILogger _log;
    private readonly ManualResetEventSlim _ready = new();

    private Thread? _thread;
    private uint _threadId;
    private HHOOK _hook;
    private HHOOK _keyboardHook;
    private readonly ManualResetEventSlim _keyboardAck = new();

    // Fila da gravação em andamento (nula = não está gravando). Escrita pelos dois callbacks,
    // que rodam na MESMA thread, então continua havendo um único produtor.
    private volatile SpscRingBuffer<RecordedInput>? _recording;
    private GlobalHotkey? _hotkey;
    private GlobalHotkey? _pendingHotkey;
    private bool _hotkeyRegistered;
    private Timer? _watchdog;
    private volatile bool _disposed;
    private volatile bool _suspended;

    // Atalhos de camada: a lista nova é deixada aqui por outra thread e aplicada pela thread do hook.
    private (LayerHotkey Layer, GlobalHotkey Hotkey)[] _pendingLayerHotkeys = [];
    private (LayerHotkey Layer, GlobalHotkey Hotkey)[] _registeredLayerHotkeys = [];
    private string[] _layerHotkeyStatus = [];
    private nuint _holdTimer;
    private VirtualKey _holdKey;

    // Contadores escritos pelo callback (Interlocked = atômico, alguns nanossegundos).
    private long _lastCallbackTick;
    private long _totalEvents;
    private long _moveEvents;
    private long _blockedEvents;
    private long _callbackErrors;
    private int _reinstallCount;

    // Estado do vigia (só a thread do timer mexe).
    private Point _lastCursor;
    private long _lastSeenCallbackTick;
    private int _suspicionStrikes;
    private long _loggedCallbackErrors;
    private TimeSpan _reinstallBackoff = WatchdogPeriod;
    private long _nextReinstallAllowedTick;

    public InputHookThread(InputRouter router, SpscRingBuffer<MouseEventRecord> diagnostics, ILogger log)
    {
        _router = router;
        _diagnostics = diagnostics;
        _log = log.ForContext<InputHookThread>();
    }

    /// <summary>
    /// O atalho de emergência foi pressionado. O roteador JÁ foi pausado quando este evento
    /// dispara; os assinantes cancelam macros e atualizam a interface. Roda no thread pool.
    /// </summary>
    public event Action? EmergencyHotkeyPressed;

    public bool IsHotkeyRegistered => Volatile.Read(ref _hotkeyRegistered);

    /// <summary>O hook do mouse está removido de propósito (programa excluído em foco).</summary>
    public bool IsSuspended => _suspended;

    /// <summary>Atalhos de camada do perfil ativo, com a situação de cada um (para a interface).</summary>
    public IReadOnlyList<string> LayerHotkeyStatus => Volatile.Read(ref _layerHotkeyStatus);

    public string? HotkeyText => Volatile.Read(ref _hotkey)?.Text;

    public HookStatistics GetStatistics() => new(
        Interlocked.Read(ref _totalEvents),
        Interlocked.Read(ref _moveEvents),
        Interlocked.Read(ref _blockedEvents),
        Interlocked.Read(ref _callbackErrors),
        Volatile.Read(ref _reinstallCount),
        IsHookPresent());

    /// <summary>Cria a thread, instala o hook e registra o atalho. Espera até tudo estar pronto.</summary>
    public void Start(GlobalHotkey? hotkey)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (Interlocked.CompareExchange(ref s_active, this, null) is not null)
        {
            throw new InvalidOperationException("Só pode existir um hook de mouse por processo.");
        }

        _hotkey = hotkey;
        _thread = new Thread(ThreadMain)
        {
            IsBackground = true,
            Name = "MouseNonware.Hook",
            // Prioridade alta: o callback é atendido mesmo com a CPU ocupada.
            Priority = ThreadPriority.Highest,
        };
        _thread.Start();

        if (!_ready.Wait(TimeSpan.FromSeconds(5)) || !IsHookPresent())
        {
            throw new InvalidOperationException("Não foi possível instalar o hook do mouse. Veja o log.");
        }

        _watchdog = new Timer(WatchdogTick, null, WatchdogPeriod, WatchdogPeriod);
    }

    /// <summary>Pede à thread do hook que o reinstale (pode ser chamado de qualquer thread).</summary>
    public void RequestReinstall()
    {
        if (_threadId != 0)
        {
            PInvoke.PostThreadMessage(_threadId, WmReinstallHook, default, default);
        }
    }

    /// <summary>
    /// Remove (true) ou reinstala (false) o hook do mouse. Usado quando um programa da lista de
    /// exclusão ganha ou perde o foco. Pode ser chamado de qualquer thread.
    /// </summary>
    public void SetSuspended(bool suspended)
    {
        if (_threadId != 0)
        {
            PInvoke.PostThreadMessage(_threadId, suspended ? WmSuspendHook : WmResumeHook, default, default);
        }
    }

    /// <summary>
    /// Troca o atalho de emergência sem reiniciar (Fase 4: editado na tela de opções).
    /// Qualquer thread; o registro acontece na thread do hook, dona do atalho.
    /// </summary>
    public void SetEmergencyHotkey(GlobalHotkey? hotkey)
    {
        Volatile.Write(ref _pendingHotkey, hotkey);
        if (_threadId != 0)
        {
            PInvoke.PostThreadMessage(_threadId, WmUpdateEmergencyHotkey, default, default);
        }
        else
        {
            _hotkey = hotkey; // a thread ainda não começou: Start registra este
        }
    }

    /// <summary>Troca os atalhos de camada registrados (os do perfil ativo). Qualquer thread.</summary>
    public void SetLayerHotkeys(IEnumerable<LayerHotkey> hotkeys)
    {
        var converted = new List<(LayerHotkey, GlobalHotkey)>();
        foreach (LayerHotkey layer in hotkeys)
        {
            if (GlobalHotkey.TryFromChord(layer.Chord, out GlobalHotkey? hotkey, out _))
            {
                converted.Add((layer, hotkey!));
            }
        }

        Volatile.Write(ref _pendingLayerHotkeys, [.. converted]);
        if (_threadId != 0)
        {
            PInvoke.PostThreadMessage(_threadId, WmUpdateLayerHotkeys, default, default);
        }
    }

    /// <summary>
    /// Começa a gravar teclado e cliques na fila indicada. Instala o hook de teclado e espera
    /// a confirmação da thread do hook.
    /// </summary>
    /// <returns>Falso se o hook de teclado não pôde ser instalado.</returns>
    public bool StartRecording(SpscRingBuffer<RecordedInput> buffer)
    {
        _recording = buffer;
        _keyboardAck.Reset();
        PInvoke.PostThreadMessage(_threadId, WmStartKeyboardHook, default, default);
        bool acknowledged = _keyboardAck.Wait(TimeSpan.FromSeconds(2));
        bool installed = acknowledged && IsKeyboardHookPresent();
        if (!installed)
        {
            _recording = null;
        }

        return installed;
    }

    /// <summary>Para a gravação e remove o hook de teclado.</summary>
    public void StopRecording()
    {
        _recording = null;
        _keyboardAck.Reset();
        PInvoke.PostThreadMessage(_threadId, WmStopKeyboardHook, default, default);
        _keyboardAck.Wait(TimeSpan.FromSeconds(2));
    }

    // ---------------------------------------------------------------------------------------
    // Thread do hook
    // ---------------------------------------------------------------------------------------

    private void ThreadMain()
    {
        try
        {
            _threadId = PInvoke.GetCurrentThreadId();

            // Uma thread só ganha fila de mensagens na primeira chamada a uma função de mensagens.
            // Este PeekMessage "vazio" cria a fila agora, para PostThreadMessage funcionar desde já.
            PInvoke.PeekMessage(out _, HWND.Null, 0, 0, PEEK_MESSAGE_REMOVE_TYPE.PM_NOREMOVE);

            InstallHook();
            RegisterHotkey();
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Falha ao preparar a thread do hook");
        }
        finally
        {
            _ready.Set();
        }

        RunMessageLoop();

        UninstallHook();
        UninstallKeyboardHook();
        UnregisterHotkey();
        StopHeldLayerHotkey();
        UnregisterLayerHotkeys();
        _log.Information("Thread do hook encerrada");
    }

    private void RunMessageLoop()
    {
        // GetMessage dorme até chegar uma mensagem. Enquanto dorme, o Windows ainda consegue
        // chamar o callback do hook: é exatamente para isso que este loop existe.
        while (true)
        {
            int result = PInvoke.GetMessage(out MSG msg, HWND.Null, 0, 0);
            if (result == 0)
            {
                return; // WM_QUIT: pedido de encerramento.
            }

            if (result == -1)
            {
                _log.Error("GetMessage falhou (erro Win32 {Error})", Marshal.GetLastPInvokeError());
                return;
            }

            try
            {
                switch (msg.message)
                {
                    case PInvoke.WM_HOTKEY:
                        OnHotkey((int)msg.wParam.Value);
                        break;
                    case PInvoke.WM_TIMER:
                        if (_holdTimer != 0 && msg.wParam.Value == _holdTimer)
                        {
                            PollHeldLayerHotkey();
                        }

                        break;
                    case WmReinstallHook:
                        ReinstallHook();
                        break;
                    case WmSuspendHook:
                        Suspend();
                        break;
                    case WmResumeHook:
                        Resume();
                        break;
                    case WmUpdateLayerHotkeys:
                        ApplyLayerHotkeys();
                        break;
                    case WmUpdateEmergencyHotkey:
                        GlobalHotkey? wanted = Volatile.Read(ref _pendingHotkey);
                        if (wanted?.Text != _hotkey?.Text || !_hotkeyRegistered)
                        {
                            UnregisterHotkey();
                            Volatile.Write(ref _hotkey, wanted);
                            RegisterHotkey();
                        }

                        break;
                    case WmStartKeyboardHook:
                        InstallKeyboardHook();
                        _keyboardAck.Set();
                        break;
                    case WmStopKeyboardHook:
                        UninstallKeyboardHook();
                        _keyboardAck.Set();
                        break;
                }
            }
            catch (Exception ex)
            {
                _log.Error(ex, "Erro ao tratar a mensagem {Message:X}", msg.message);
            }
        }
    }

    private unsafe void InstallHook()
    {
        s_hookProc ??= HookCallback;

        // hmod = módulo do processo. Para hooks de baixo nível o código fica no nosso processo
        // (não é injetado em outros), mas o Windows ainda pede um módulo válido.
        HMODULE module = PInvoke.GetModuleHandle((PCWSTR)null);
        HHOOK hook = PInvoke.SetWindowsHookEx(WINDOWS_HOOK_ID.WH_MOUSE_LL, s_hookProc, new HINSTANCE(module.Value), 0);
        if (hook.IsNull)
        {
            _log.Error("SetWindowsHookEx falhou (erro Win32 {Error})", Marshal.GetLastPInvokeError());
            return;
        }

        _hook = hook;
        Volatile.Write(ref _lastCallbackTick, Environment.TickCount64);
        _log.Information("Hook do mouse instalado");
    }

    private void UninstallHook()
    {
        if (!_hook.IsNull)
        {
            PInvoke.UnhookWindowsHookEx(_hook);
            _hook = HHOOK.Null;
        }
    }

    private void ReinstallHook()
    {
        if (_suspended)
        {
            return; // removido de propósito: não reinstalar
        }

        UninstallHook();
        InstallHook();
        int count = Interlocked.Increment(ref _reinstallCount);
        _log.Warning("Hook do mouse reinstalado pelo vigia (reinstalação nº {Count}). " +
            "Causas comuns: o callback demorou demais ou uma janela de administrador estava em foco.", count);
    }

    private unsafe bool IsHookPresent() => !_hook.IsNull;

    private unsafe bool IsKeyboardHookPresent() => !_keyboardHook.IsNull;

    private unsafe void InstallKeyboardHook()
    {
        if (!_keyboardHook.IsNull)
        {
            return;
        }

        s_keyboardProc ??= KeyboardCallback;
        HMODULE module = PInvoke.GetModuleHandle((PCWSTR)null);
        _keyboardHook = PInvoke.SetWindowsHookEx(WINDOWS_HOOK_ID.WH_KEYBOARD_LL, s_keyboardProc, new HINSTANCE(module.Value), 0);
        if (_keyboardHook.IsNull)
        {
            _log.Error("Não foi possível instalar o hook de teclado para gravação (erro Win32 {Error})", Marshal.GetLastPInvokeError());
            return;
        }

        _log.Information("Gravação de macro iniciada (hook de teclado ligado)");
    }

    private unsafe void UninstallKeyboardHook()
    {
        if (_keyboardHook.IsNull)
        {
            return;
        }

        PInvoke.UnhookWindowsHookEx(_keyboardHook);
        _keyboardHook = HHOOK.Null;
        _log.Information("Gravação de macro encerrada (hook de teclado desligado)");
    }

    private void RegisterHotkey()
    {
        if (_hotkey is null)
        {
            return;
        }

        // hWnd nulo: o WM_HOTKEY vai para a fila DESTA thread, tratado no RunMessageLoop.
        bool ok = PInvoke.RegisterHotKey(HWND.Null, HotkeyIdPrimary, _hotkey.Modifiers, (uint)_hotkey.Key);
        if (!ok)
        {
            _log.Warning("Não foi possível registrar o atalho de emergência {Hotkey} (erro Win32 {Error}). " +
                "Outro programa pode estar usando a mesma combinação.", _hotkey.Text, Marshal.GetLastPInvokeError());
            return;
        }

        // Detalhe do Windows: com Ctrl segurado, a tecla Pause chega como "Break" (VK_CANCEL, 0x03).
        // Registramos as duas formas para Ctrl+...+Pause funcionar em qualquer teclado.
        if (_hotkey.Key == VirtualKey.Pause)
        {
            PInvoke.RegisterHotKey(HWND.Null, HotkeyIdBreak, _hotkey.Modifiers, 0x03);
        }

        Volatile.Write(ref _hotkeyRegistered, true);
        _log.Information("Atalho de emergência registrado: {Hotkey}", _hotkey.Text);
    }

    private void UnregisterHotkey()
    {
        PInvoke.UnregisterHotKey(HWND.Null, HotkeyIdPrimary);
        PInvoke.UnregisterHotKey(HWND.Null, HotkeyIdBreak);
        Volatile.Write(ref _hotkeyRegistered, false);
    }

    private void Suspend()
    {
        if (_suspended)
        {
            return;
        }

        StopHeldLayerHotkey();
        _suspended = true;
        UninstallHook();
        _log.Information("Programa excluído em foco: hook do mouse removido");
    }

    private void Resume()
    {
        if (!_suspended)
        {
            return;
        }

        // Enquanto o hook estava fora, cliques e "soltar" passaram sem nós: zera o estado dos botões.
        _router.ResetButtons();
        InstallHook();
        _suspended = false;
    }

    private void OnHotkey(int id)
    {
        if (id is HotkeyIdPrimary or HotkeyIdBreak)
        {
            OnEmergencyHotkey();
            return;
        }

        int index = id - FirstLayerHotkeyId;
        if ((uint)index >= (uint)_registeredLayerHotkeys.Length)
        {
            return;
        }

        (LayerHotkey layer, GlobalHotkey hotkey) = _registeredLayerHotkeys[index];
        StopHeldLayerHotkey(); // outro atalho "segurar" ainda ativo? encerra antes
        _router.OnLayerHotkey(layer.LayerIndex, layer.Mode, pressed: true);
        if (layer.Mode == LayerSwitchMode.Hold)
        {
            // hWnd nulo: o WM_TIMER vem para a fila desta thread, com wParam = id do timer.
            _holdKey = hotkey.Key;
            _holdTimer = PInvoke.SetTimer(HWND.Null, 0, HoldPollMilliseconds, null);
        }
    }

    private void PollHeldLayerHotkey()
    {
        // Bit mais alto ligado = tecla está apertada AGORA.
        if ((PInvoke.GetAsyncKeyState((int)_holdKey) & 0x8000) == 0)
        {
            StopHeldLayerHotkey();
        }
    }

    private void StopHeldLayerHotkey()
    {
        if (_holdTimer == 0)
        {
            return;
        }

        PInvoke.KillTimer(HWND.Null, _holdTimer);
        _holdTimer = 0;
        _router.OnLayerHotkey(0, LayerSwitchMode.Hold, pressed: false);
    }

    private void ApplyLayerHotkeys()
    {
        StopHeldLayerHotkey();
        UnregisterLayerHotkeys();

        (LayerHotkey Layer, GlobalHotkey Hotkey)[] wanted = Volatile.Read(ref _pendingLayerHotkeys);
        var status = new string[wanted.Length];
        for (int i = 0; i < wanted.Length; i++)
        {
            (LayerHotkey layer, GlobalHotkey hotkey) = wanted[i];
            string description = $"{hotkey.Text} → camada \"{layer.LayerName}\" ({(layer.Mode == LayerSwitchMode.Hold ? "segurar" : "alternar")})";
            if (PInvoke.RegisterHotKey(HWND.Null, FirstLayerHotkeyId + i, hotkey.Modifiers, (uint)hotkey.Key))
            {
                status[i] = description;
            }
            else
            {
                status[i] = $"{description}: NÃO registrado (outro programa usa esta combinação)";
                _log.Warning("Não foi possível registrar o atalho de camada {Hotkey} (erro Win32 {Error})",
                    hotkey.Text, Marshal.GetLastPInvokeError());
            }
        }

        _registeredLayerHotkeys = wanted;
        Volatile.Write(ref _layerHotkeyStatus, status);
    }

    private void UnregisterLayerHotkeys()
    {
        for (int i = 0; i < _registeredLayerHotkeys.Length; i++)
        {
            PInvoke.UnregisterHotKey(HWND.Null, FirstLayerHotkeyId + i);
        }

        _registeredLayerHotkeys = [];
    }

    private void OnEmergencyHotkey()
    {
        // Pausa IMEDIATAMENTE, nesta mesma thread que processa os eventos do mouse:
        // o próximo clique já passa direto.
        _router.SetPaused(true);
        _log.Warning("Atalho de emergência acionado: remapeamentos pausados e macros canceladas");

        // O resto (cancelar macros, atualizar a interface) roda fora da thread do hook.
        Action? handler = EmergencyHotkeyPressed;
        if (handler is not null)
        {
            ThreadPool.QueueUserWorkItem(_ => handler());
        }
    }

    // ---------------------------------------------------------------------------------------
    // Callback do hook: roda MILHARES de vezes por segundo. Cada nanossegundo conta.
    // ---------------------------------------------------------------------------------------

    private static LRESULT HookCallback(int nCode, WPARAM wParam, LPARAM lParam)
    {
        // nCode < 0: o Windows pede para não processarmos, só repassar.
        InputHookThread? self = s_active;
        if (nCode >= 0 && self is not null)
        {
            try
            {
                if (self.ProcessEvent((uint)wParam.Value, lParam))
                {
                    return new LRESULT(1); // Diferente de zero = evento engolido.
                }
            }
            catch
            {
                // Uma exceção que escapasse daqui derrubaria o processo. Contamos e deixamos o
                // evento passar; o vigia registra o erro no log, fora do callback.
                Interlocked.Increment(ref self._callbackErrors);
            }
        }

        return PInvoke.CallNextHookEx(HHOOK.Null, nCode, wParam, lParam);
    }

    /// <returns>Verdadeiro para bloquear o evento.</returns>
    private unsafe bool ProcessEvent(uint message, LPARAM lParam)
    {
        Volatile.Write(ref _lastCallbackTick, Environment.TickCount64);
        Interlocked.Increment(ref _totalEvents);

        // Movimento: o evento mais frequente (até 8000/s em mouses de alta taxa).
        // Só contamos e deixamos passar, sem nenhum outro trabalho.
        if (message == PInvoke.WM_MOUSEMOVE)
        {
            Interlocked.Increment(ref _moveEvents);
            return false;
        }

        // lParam aponta para a estrutura MSLLHOOKSTRUCT preenchida pelo Windows.
        MSLLHOOKSTRUCT* data = (MSLLHOOKSTRUCT*)lParam.Value;
        if (!TryTranslate(message, data->mouseData, out MouseButton button, out MouseTransition transition, out short delta))
        {
            return false;
        }

        bool injected = (data->flags & PInvoke.LLMHF_INJECTED) != 0;
        bool own = data->dwExtraInfo == InjectionSignature.Value;

        if (_recording is { } recording && !own)
        {
            RecordedInputKind kind = transition switch
            {
                MouseTransition.Down => RecordedInputKind.MouseDown,
                MouseTransition.Up => RecordedInputKind.MouseUp,
                _ => RecordedInputKind.Wheel,
            };
            recording.TryWrite(new RecordedInput(kind, 0, button, Stopwatch.GetTimestamp()));
        }

        HookDecision decision = _router.OnMouseEvent(new MouseInputEvent(button, transition, delta, injected, own));
        if (decision == HookDecision.Block)
        {
            Interlocked.Increment(ref _blockedEvents);
        }

        _diagnostics.TryWrite(new MouseEventRecord(
            DateTime.UtcNow.Ticks, button, transition, delta, decision, injected, own));

        return decision == HookDecision.Block;
    }

    /// <summary>
    /// Callback do teclado: só existe durante a gravação. Nunca bloqueia a tecla (sempre chama
    /// CallNextHookEx) e não grava nada além da fila em memória.
    /// </summary>
    private static unsafe LRESULT KeyboardCallback(int nCode, WPARAM wParam, LPARAM lParam)
    {
        InputHookThread? self = s_active;
        if (nCode >= 0 && self?._recording is { } recording)
        {
            try
            {
                KBDLLHOOKSTRUCT* data = (KBDLLHOOKSTRUCT*)lParam.Value;
                // Teclas que o próprio app simulou não entram na gravação.
                if (data->dwExtraInfo != InjectionSignature.Value)
                {
                    bool up = (data->flags & KBDLLHOOKSTRUCT_FLAGS.LLKHF_UP) != 0;
                    recording.TryWrite(new RecordedInput(
                        up ? RecordedInputKind.KeyUp : RecordedInputKind.KeyDown,
                        (ushort)data->vkCode,
                        MouseButton.None,
                        Stopwatch.GetTimestamp()));
                }
            }
            catch
            {
                Interlocked.Increment(ref self._callbackErrors);
            }
        }

        return PInvoke.CallNextHookEx(HHOOK.Null, nCode, wParam, lParam);
    }

    /// <summary>Converte a mensagem Win32 + mouseData no vocabulário da Engine.</summary>
    private static bool TryTranslate(
        uint message, uint mouseData, out MouseButton button, out MouseTransition transition, out short delta)
    {
        delta = 0;
        // HIWORD(mouseData): para botões X diz qual (1 ou 2); para a roda é o delta com sinal.
        ushort high = (ushort)(mouseData >> 16);

        (button, transition) = message switch
        {
            PInvoke.WM_LBUTTONDOWN => (MouseButton.Left, MouseTransition.Down),
            PInvoke.WM_LBUTTONUP => (MouseButton.Left, MouseTransition.Up),
            PInvoke.WM_RBUTTONDOWN => (MouseButton.Right, MouseTransition.Down),
            PInvoke.WM_RBUTTONUP => (MouseButton.Right, MouseTransition.Up),
            PInvoke.WM_MBUTTONDOWN => (MouseButton.Middle, MouseTransition.Down),
            PInvoke.WM_MBUTTONUP => (MouseButton.Middle, MouseTransition.Up),
            PInvoke.WM_XBUTTONDOWN => (XButtonFrom(high), MouseTransition.Down),
            PInvoke.WM_XBUTTONUP => (XButtonFrom(high), MouseTransition.Up),
            PInvoke.WM_MOUSEWHEEL or PInvoke.WM_MOUSEHWHEEL => (MouseButton.None, MouseTransition.Wheel),
            _ => (MouseButton.None, MouseTransition.Down),
        };

        if (transition == MouseTransition.Wheel)
        {
            delta = unchecked((short)high); // o delta é um número COM sinal de 16 bits
            if (delta == 0)
            {
                return false;
            }

            button = message == PInvoke.WM_MOUSEWHEEL
                ? (delta > 0 ? MouseButton.WheelUp : MouseButton.WheelDown)
                : (delta > 0 ? MouseButton.WheelRight : MouseButton.WheelLeft);
        }

        return button != MouseButton.None;
    }

    private static MouseButton XButtonFrom(ushort high) => high switch
    {
        PInvoke.XBUTTON1 => MouseButton.XButton1,
        PInvoke.XBUTTON2 => MouseButton.XButton2,
        _ => MouseButton.None,
    };

    // ---------------------------------------------------------------------------------------
    // Vigia: roda no thread pool a cada 2 s
    // ---------------------------------------------------------------------------------------

    private void WatchdogTick(object? state)
    {
        try
        {
            LogNewCallbackErrors();
            if (_suspended)
            {
                // Hook removido de propósito: nada a vigiar.
                _suspicionStrikes = 0;
                _lastSeenCallbackTick = Volatile.Read(ref _lastCallbackTick);
                return;
            }

            // GetCursorPos falha, por exemplo, na tela de bloqueio ou no aviso do UAC: só ignoramos.
            if (!PInvoke.GetCursorPos(out Point cursor))
            {
                return;
            }

            long lastCallback = Volatile.Read(ref _lastCallbackTick);
            bool cursorMoved = cursor != _lastCursor;
            bool hookSilent = lastCallback == _lastSeenCallbackTick;
            _lastCursor = cursor;
            _lastSeenCallbackTick = lastCallback;

            if (!hookSilent)
            {
                _suspicionStrikes = 0;
                _reinstallBackoff = WatchdogPeriod; // hook saudável: volta ao intervalo normal
                return;
            }

            if (!cursorMoved)
            {
                return;
            }

            // O cursor mexeu e o callback não foi chamado. Duas vezes seguidas = hook removido.
            if (++_suspicionStrikes < 2 || Environment.TickCount64 < _nextReinstallAllowedTick)
            {
                return;
            }

            _suspicionStrikes = 0;
            // Espera crescente entre reinstalações (2 s, 4 s, 8 s... até 60 s). Evita encher o log
            // quando a causa é uma janela de administrador em foco (o Windows não nos entrega
            // os eventos dela, e não há o que reinstalar).
            _nextReinstallAllowedTick = Environment.TickCount64 + (long)_reinstallBackoff.TotalMilliseconds;
            _reinstallBackoff = TimeSpan.FromTicks(Math.Min(_reinstallBackoff.Ticks * 2, MaxReinstallBackoff.Ticks));
            RequestReinstall();
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Erro no vigia do hook");
        }
    }

    private void LogNewCallbackErrors()
    {
        long errors = Interlocked.Read(ref _callbackErrors);
        if (errors != _loggedCallbackErrors)
        {
            _log.Error("O callback do hook teve {Count} exceções (total {Total}); os eventos foram repassados",
                errors - _loggedCallbackErrors, errors);
            _loggedCallbackErrors = errors;
        }
    }

    // ---------------------------------------------------------------------------------------

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _watchdog?.Dispose();

        if (_threadId != 0)
        {
            // WM_QUIT faz o GetMessage retornar 0 e a thread sai do loop, desinstalando o hook.
            PInvoke.PostThreadMessage(_threadId, PInvoke.WM_QUIT, default, default);
            _thread?.Join(TimeSpan.FromSeconds(2));
        }

        Interlocked.CompareExchange(ref s_active, null, this);
        _ready.Dispose();
        _keyboardAck.Dispose();
    }
}
