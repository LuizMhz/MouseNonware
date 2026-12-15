using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using MouseNonware.Engine.Devices;
using Serilog;
using Windows.Win32;
using Windows.Win32.Devices.DeviceAndDriverInstallation;
using Windows.Win32.Devices.Properties;
using Windows.Win32.Foundation;
using Windows.Win32.Storage.FileSystem;
using Windows.Win32.UI.Input;
using Windows.Win32.UI.WindowsAndMessaging;

namespace MouseNonware.Input;

/// <summary>
/// Descobre QUAL mouse está sendo usado (Fase 6), pelo Raw Input do Windows. Só lê: não bloqueia
/// nem altera nada.
/// </summary>
/// <remarks>
/// <para><b>Por que não pelo hook?</b> O gancho <c>WH_MOUSE_LL</c> recebe o clique antes de todo
/// mundo, mas não diz de qual aparelho ele veio. O Raw Input diz (cada mensagem <c>WM_INPUT</c>
/// traz o "handle" do aparelho), mas chega um instante DEPOIS. Por isso o app usa a regra
/// "o mouse que se mexeu por último é o mouse em uso".</para>
///
/// <para><b>Janela só de mensagens.</b> O Raw Input é entregue a uma janela. Esta classe cria uma
/// janela invisível do tipo "message-only" (pai <c>HWND_MESSAGE</c>) numa thread própria, com o
/// próprio loop de mensagens; assim ela nunca disputa tempo com a thread do hook nem com a
/// interface. Com <c>RIDEV_INPUTSINK</c> as mensagens chegam mesmo com outro programa em foco.</para>
///
/// <para><b>Entrada simulada</b> (SendInput, inclusive as nossas macros) chega sem aparelho
/// (handle zero) e é ignorada: uma macro nunca troca o mouse em uso.</para>
///
/// <para><b>Mesmo mouse, várias interfaces.</b> Muitos mouses de jogo aparecem como 2 ou 3
/// "mouses" para o Windows (uma interface para o modo 8K, outra para teclas...). Todas pertencem
/// ao mesmo "contêiner" (o aparelho físico), e é ele que vira a identidade (<see cref="MouseDevice.Key"/>).</para>
/// </remarks>
public sealed class RawMouseWatcher : IDisposable
{
    private const uint WmSuspend = PInvoke.WM_APP + 20;
    private const uint WmResume = PInvoke.WM_APP + 21;
    private const string WindowClassName = "MouseNonware.RawMouse";

    /// <summary>Contêiner que o Windows dá a tudo que é "parte do computador" (touchpad de notebook etc.).</summary>
    private static readonly Guid BuiltInContainer = new("00000000-0000-0000-ffff-ffffffffffff");

    // Referência estática ao delegate: o Windows guarda só o ponteiro.
    private static WNDPROC? s_wndProc;
    private static bool s_classRegistered;
    private static RawMouseWatcher? s_active;

    private readonly ILogger _log;
    private readonly ConcurrentDictionary<nint, MouseDevice> _devices = new();
    private readonly Lock _startLock = new();
    private Thread? _thread;
    private uint _threadId;
    private HWND _window;
    private bool _registered;
    private bool _suspended;
    private nint _lastHandle;
    private MouseDevice? _active;
    private long _reports;
    private bool _disposed;

    public RawMouseWatcher(ILogger log) => _log = log.ForContext<RawMouseWatcher>();

    /// <summary>O mouse que se mexeu (ou clicou) por último. Nulo até o primeiro movimento.</summary>
    public MouseDevice? ActiveDevice => Volatile.Read(ref _active);

    /// <summary>Total de relatórios recebidos de mouses reais (mostra a taxa de envio no diagnóstico).</summary>
    public long ReportCount => Interlocked.Read(ref _reports);

    public bool IsRunning => Volatile.Read(ref _threadId) != 0;

    /// <summary>Desligado porque um programa da lista de exclusão está em foco.</summary>
    public bool IsSuspended => Volatile.Read(ref _suspended);

    /// <summary>Outro mouse passou a ser o mouse em uso. Chamado na thread do Raw Input.</summary>
    public event Action<MouseDevice>? ActiveDeviceChanged;

    /// <summary>Um mouse foi ligado ou desligado. Chamado na thread do Raw Input.</summary>
    public event Action? DevicesChanged;

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        lock (_startLock)
        {
            if (_thread is not null)
            {
                return;
            }

            if (Interlocked.CompareExchange(ref s_active, this, null) is not null)
            {
                throw new InvalidOperationException("Só pode existir um leitor de Raw Input por processo.");
            }

            using var ready = new ManualResetEventSlim();
            _thread = new Thread(() => ThreadMain(ready)) { IsBackground = true, Name = "MouseNonware.RawMouse" };
            _thread.Start();
            ready.Wait(TimeSpan.FromSeconds(5));
        }
    }

    public void Stop()
    {
        lock (_startLock)
        {
            if (_thread is null)
            {
                return;
            }

            uint id = Volatile.Read(ref _threadId);
            if (id != 0)
            {
                PInvoke.PostThreadMessage(id, PInvoke.WM_QUIT, default, default);
            }

            _thread.Join(TimeSpan.FromSeconds(2));
            _thread = null;
            Volatile.Write(ref _active, null);
            _lastHandle = 0;
            Interlocked.CompareExchange(ref s_active, null, this);
        }
    }

    /// <summary>Para de receber (true) ou volta a receber (false). Qualquer thread.</summary>
    public void SetSuspended(bool suspended)
    {
        Volatile.Write(ref _suspended, suspended);
        uint id = Volatile.Read(ref _threadId);
        if (id != 0)
        {
            PInvoke.PostThreadMessage(id, suspended ? WmSuspend : WmResume, default, default);
        }
    }

    /// <summary>Mouses ligados agora (um por aparelho físico). Qualquer thread.</summary>
    public unsafe IReadOnlyList<MouseDevice> GetConnectedMice()
    {
        uint count = 0;
        uint itemSize = (uint)sizeof(RAWINPUTDEVICELIST);
        if (PInvoke.GetRawInputDeviceList(null, &count, itemSize) == unchecked((uint)-1) || count == 0)
        {
            return [];
        }

        var list = new RAWINPUTDEVICELIST[count + 4]; // folga: um aparelho pode chegar entre as duas chamadas
        count = (uint)list.Length;
        uint found;
        fixed (RAWINPUTDEVICELIST* items = list)
        {
            found = PInvoke.GetRawInputDeviceList(items, &count, itemSize);
        }

        if (found == unchecked((uint)-1))
        {
            return [];
        }

        var result = new Dictionary<string, MouseDevice>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < found; i++)
        {
            if (list[i].dwType != RID_DEVICE_INFO_TYPE.RIM_TYPEMOUSE)
            {
                continue;
            }

            MouseDevice? device = Resolve(list[i].hDevice);
            if (device is null)
            {
                continue;
            }

            // Várias interfaces do mesmo mouse: fica a que tem nome.
            if (!result.TryGetValue(device.Key, out MouseDevice? existing) || existing.Name is null && device.Name is not null)
            {
                result[device.Key] = device;
            }
        }

        return [.. result.Values.OrderBy(d => d.DisplayName, StringComparer.CurrentCultureIgnoreCase)];
    }

    private unsafe void ThreadMain(ManualResetEventSlim ready)
    {
        try
        {
            PInvoke.PeekMessage(out _, HWND.Null, 0, 0, PEEK_MESSAGE_REMOVE_TYPE.PM_NOREMOVE);
            _window = CreateMessageWindow();
            if (_window.IsNull)
            {
                _log.Error("Não foi possível criar a janela do Raw Input; o mouse em uso não será detectado");
                return;
            }

            if (!Volatile.Read(ref _suspended))
            {
                Register(true);
            }

            Volatile.Write(ref _threadId, PInvoke.GetCurrentThreadId());
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Falha ao iniciar o Raw Input");
            return;
        }
        finally
        {
            ready.Set();
        }

        while (PInvoke.GetMessage(out MSG msg, HWND.Null, 0, 0) > 0)
        {
            if (msg.hwnd.IsNull && msg.message == WmSuspend)
            {
                Register(false);
            }
            else if (msg.hwnd.IsNull && msg.message == WmResume)
            {
                Register(true);
            }
            else
            {
                PInvoke.DispatchMessage(msg);
            }
        }

        Register(false);
        PInvoke.DestroyWindow(_window);
        _window = HWND.Null;
        Volatile.Write(ref _threadId, 0);
    }

    private static unsafe HWND CreateMessageWindow()
    {
        fixed (char* className = WindowClassName)
        {
            if (!s_classRegistered)
            {
                s_wndProc ??= WindowProc;
                var windowClass = new WNDCLASSEXW
                {
                    cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
                    lpfnWndProc = s_wndProc,
                    hInstance = (HINSTANCE)PInvoke.GetModuleHandle((char*)null).Value,
                    lpszClassName = className,
                };
                s_classRegistered = PInvoke.RegisterClassEx(windowClass) != 0;
            }

            // HWND_MESSAGE = -3: janela que só recebe mensagens (não aparece, não tem tamanho).
            return PInvoke.CreateWindowEx(0, className, null, 0, 0, 0, 0, 0,
                new HWND((void*)-3), HMENU.Null, HINSTANCE.Null, null);
        }
    }

    /// <summary>Liga ou desliga a entrega de Raw Input do mouse para a nossa janela.</summary>
    private unsafe void Register(bool on)
    {
        if (on == _registered || _window.IsNull)
        {
            return;
        }

        var device = new RAWINPUTDEVICE
        {
            usUsagePage = 0x01, // Generic Desktop
            usUsage = 0x02,     // Mouse
            dwFlags = on ? RAWINPUTDEVICE_FLAGS.RIDEV_INPUTSINK | RAWINPUTDEVICE_FLAGS.RIDEV_DEVNOTIFY : RAWINPUTDEVICE_FLAGS.RIDEV_REMOVE,
            hwndTarget = on ? _window : HWND.Null,
        };

        if (PInvoke.RegisterRawInputDevices(&device, 1, (uint)sizeof(RAWINPUTDEVICE)))
        {
            _registered = on;
            if (!on)
            {
                Volatile.Write(ref _active, null);
                _lastHandle = 0;
            }

            _log.Debug(on ? "Raw Input do mouse ligado" : "Raw Input do mouse desligado");
        }
        else
        {
            _log.Warning("RegisterRawInputDevices falhou (erro {Error})", Marshal.GetLastPInvokeError());
        }
    }

    private static LRESULT WindowProc(HWND hwnd, uint message, WPARAM wParam, LPARAM lParam)
    {
        try
        {
            RawMouseWatcher? self = s_active;
            if (self is not null)
            {
                if (message == PInvoke.WM_INPUT)
                {
                    self.OnInput(lParam);
                }
                else if (message == PInvoke.WM_INPUT_DEVICE_CHANGE)
                {
                    self.OnDeviceChange((uint)wParam.Value, lParam.Value);
                }
            }
        }
        catch (Exception ex)
        {
            // Nunca deixar uma exceção escapar para o Windows.
            s_active?._log.Error(ex, "Erro ao tratar o Raw Input");
        }

        // WM_INPUT também precisa do DefWindowProc (é ele que libera os dados da mensagem).
        return PInvoke.DefWindowProc(hwnd, message, wParam, lParam);
    }

    private unsafe void OnInput(LPARAM lParam)
    {
        RAWINPUT input;
        uint size = (uint)sizeof(RAWINPUT);
        uint read = PInvoke.GetRawInputData(new HRAWINPUT(lParam.Value), RAW_INPUT_DATA_COMMAND_FLAGS.RID_INPUT,
            &input, &size, (uint)sizeof(RAWINPUTHEADER));
        if (read == unchecked((uint)-1) || input.header.dwType != (uint)RID_DEVICE_INFO_TYPE.RIM_TYPEMOUSE)
        {
            return;
        }

        nint handle = (nint)input.header.hDevice.Value;
        if (handle == 0)
        {
            return; // entrada simulada (SendInput)
        }

        // Só conta movimento de verdade ou botão/roda: alguns mouses parados mandam relatórios vazios.
        RAWMOUSE mouse = input.data.mouse;
        if (mouse.lLastX == 0 && mouse.lLastY == 0 && mouse.Anonymous.Anonymous.usButtonFlags == 0)
        {
            return;
        }

        Interlocked.Increment(ref _reports);
        if (handle == _lastHandle)
        {
            return; // o mesmo mouse de antes: o caminho comum, sem custo nenhum
        }

        _lastHandle = handle;
        MouseDevice? device = Resolve(new HANDLE((void*)handle));
        if (device is null || device.Key == Volatile.Read(ref _active)?.Key)
        {
            return; // outra interface do MESMO mouse
        }

        Volatile.Write(ref _active, device);
        _log.Debug("Mouse em uso: {Name} ({Ids})", device.DisplayName, device.HardwareText);
        ActiveDeviceChanged?.Invoke(device);
    }

    private void OnDeviceChange(uint change, nint handle)
    {
        if (change == PInvoke.GIDC_REMOVAL)
        {
            _devices.TryRemove(handle, out MouseDevice? removed);
            if (handle == _lastHandle)
            {
                _lastHandle = 0;
            }

            if (removed is not null && removed.Key == Volatile.Read(ref _active)?.Key)
            {
                Volatile.Write(ref _active, null);
            }
        }

        DevicesChanged?.Invoke();
    }

    /// <summary>Descobre caminho, VID/PID, nome e contêiner do aparelho (uma vez por aparelho; depois vem do cache).</summary>
    private unsafe MouseDevice? Resolve(HANDLE handle)
    {
        if (_devices.TryGetValue((nint)handle.Value, out MouseDevice? cached))
        {
            return cached;
        }

        string? path = GetDevicePath(handle);
        if (path is null)
        {
            return null;
        }

        MouseDevice.TryParseIds(path, out ushort vendorId, out ushort productId);
        string key = GetContainerKey(path) ?? path.ToUpperInvariant();
        var device = new MouseDevice(key, vendorId, productId, GetProductName(path));
        _devices[(nint)handle.Value] = device;
        return device;
    }

    private static unsafe string? GetDevicePath(HANDLE handle)
    {
        uint chars = 0;
        PInvoke.GetRawInputDeviceInfo(handle, RAW_INPUT_DEVICE_INFO_COMMAND.RIDI_DEVICENAME, null, &chars);
        if (chars == 0 || chars > 4096)
        {
            return null;
        }

        char* buffer = stackalloc char[(int)chars];
        uint result = PInvoke.GetRawInputDeviceInfo(handle, RAW_INPUT_DEVICE_INFO_COMMAND.RIDI_DEVICENAME, buffer, &chars);
        return result == unchecked((uint)-1) ? null : new string(buffer).TrimEnd('\0');
    }

    /// <summary>Nome que o próprio mouse informa (ex.: "ULX"). Abre o aparelho só para consulta (sem ler nada dele).</summary>
    private static unsafe string? GetProductName(string path)
    {
        using SafeFileHandle file = PInvoke.CreateFile(path, 0,
            FILE_SHARE_MODE.FILE_SHARE_READ | FILE_SHARE_MODE.FILE_SHARE_WRITE, null,
            FILE_CREATION_DISPOSITION.OPEN_EXISTING, 0, null);
        if (file.IsInvalid)
        {
            return null;
        }

        const int capacity = 127; // limite do USB: 126 caracteres + o zero final
        char* buffer = stackalloc char[capacity];
        bool ok = false;
        bool added = false;
        try
        {
            file.DangerousAddRef(ref added);
            ok = PInvoke.HidD_GetProductString(new HANDLE((void*)file.DangerousGetHandle()), buffer, capacity * sizeof(char));
        }
        finally
        {
            if (added)
            {
                file.DangerousRelease();
            }
        }

        string name = ok ? new string(buffer).Trim() : "";
        return name.Length > 0 ? name : null;
    }

    /// <summary>Contêiner (aparelho físico) do Windows: caminho → instância → nó → ContainerId.</summary>
    private static unsafe string? GetContainerKey(string path)
    {
        DEVPROPTYPE type;
        uint size = 0;
        DEVPROPKEY instanceKey = PInvoke.DEVPKEY_Device_InstanceId;
        fixed (char* pathPtr = path)
        {
            PInvoke.CM_Get_Device_Interface_Property(pathPtr, &instanceKey, &type, null, &size, 0);
            if (size == 0 || size > 2048)
            {
                return null;
            }

            byte* instanceBuffer = stackalloc byte[(int)size];
            if (PInvoke.CM_Get_Device_Interface_Property(pathPtr, &instanceKey, &type, instanceBuffer, &size, 0) != CONFIGRET.CR_SUCCESS)
            {
                return null;
            }

            uint node;
            if (PInvoke.CM_Locate_DevNode(&node, (char*)instanceBuffer, CM_LOCATE_DEVNODE_FLAGS.CM_LOCATE_DEVNODE_NORMAL) != CONFIGRET.CR_SUCCESS)
            {
                return null;
            }

            Guid container;
            uint guidSize = (uint)sizeof(Guid);
            DEVPROPKEY containerKey = PInvoke.DEVPKEY_Device_ContainerId;
            if (PInvoke.CM_Get_DevNode_Property(node, &containerKey, &type, (byte*)&container, &guidSize, 0) != CONFIGRET.CR_SUCCESS
                || container == Guid.Empty || container == BuiltInContainer)
            {
                return null;
            }

            return "container:" + container.ToString("D");
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        Stop();
        _disposed = true;
    }
}
