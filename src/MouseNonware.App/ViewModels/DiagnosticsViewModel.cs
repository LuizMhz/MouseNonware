using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MouseNonware.App.Services;
using MouseNonware.Engine.Devices;
using MouseNonware.Engine.Profiles;
using MouseNonware.Input;

namespace MouseNonware.App.ViewModels;

/// <summary>
/// ViewModel da janela de diagnóstico (padrão MVVM: a janela só "liga" os controles a estas
/// propriedades e comandos; nenhuma lógica fica no code-behind).
/// </summary>
/// <remarks>
/// Os eventos chegam do hook por uma fila sem lock. Um DispatcherTimer (que roda na thread
/// da interface) esvazia essa fila 20 vezes por segundo. Assim o hook nunca espera pela
/// interface, e a interface atualiza em lotes, sem travar com milhares de eventos.
/// </remarks>
public sealed partial class DiagnosticsViewModel : ObservableObject, IDisposable
{
    private const int MaxRows = 300;

    private readonly AppHost _host;
    private readonly DispatcherTimer _drainTimer;
    private readonly DispatcherTimer _rateTimer;
    private HookStatistics _previousStats;
    private int _lastLayerChange;
    private CompiledProfile? _lastLayerProfile;
    private long _previousTimestamp = Stopwatch.GetTimestamp();
    private long _previousRawReports;
    private IDisposable? _rawMouseLease;

    public DiagnosticsViewModel(AppHost host)
    {
        _host = host;
        ConfigPath = host.ConfigStore.FilePath;
        _host.StateChanged += OnHostStateChanged;

        _drainTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(50), DispatcherPriority.Background, (_, _) => DrainEvents(), Dispatcher.CurrentDispatcher);
        _rateTimer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => UpdateRates(), Dispatcher.CurrentDispatcher);
        _previousStats = host.Hook.GetStatistics();
        RefreshState();
    }

    public ObservableCollection<EventRow> Events { get; } = [];

    public ObservableCollection<string> Mappings { get; } = [];

    public ObservableCollection<string> ConfigMessages { get; } = [];

    public ObservableCollection<string> LayerHotkeys { get; } = [];

    /// <summary>Mouses ligados agora (Raw Input, Fase 6); o que está em uso fica marcado.</summary>
    public ObservableCollection<MouseDeviceRow> ConnectedMice { get; } = [];

    [ObservableProperty]
    public partial string ActiveMouseText { get; set; } = "Mexa um mouse para ver qual está em uso.";

    [ObservableProperty]
    public partial string RawInputStatusText { get; set; } = "";


    [ObservableProperty]
    public partial bool IsExcluded { get; set; }

    [ObservableProperty]
    public partial string ProfileText { get; set; } = "";

    [ObservableProperty]
    public partial string LayerText { get; set; } = "";

    [ObservableProperty]
    public partial string ForegroundAppText { get; set; } = "";


    public string ConfigPath { get; }

    [ObservableProperty]
    public partial bool IsPaused { get; set; }

    [ObservableProperty]
    public partial string StatusText { get; set; } = "";

    [ObservableProperty]
    public partial string HookStatusText { get; set; } = "";

    [ObservableProperty]
    public partial string HotkeyStatusText { get; set; } = "";

    [ObservableProperty]
    public partial string EventsPerSecond { get; set; } = "0";

    [ObservableProperty]
    public partial string MovesPerSecond { get; set; } = "0";

    [ObservableProperty]
    public partial string ButtonEventsPerSecond { get; set; } = "0";

    [ObservableProperty]
    public partial string BlockedTotal { get; set; } = "0";

    [ObservableProperty]
    public partial string ExecutedActions { get; set; } = "0";

    [ObservableProperty]
    public partial string PauseButtonText { get; set; } = "Pausar";

    [RelayCommand]
    private void TogglePause() => _host.SetPaused(!_host.Router.IsPaused);

    [RelayCommand]
    private void ReloadConfig() => _host.ReloadConfiguration();

    [RelayCommand]
    private void OpenConfigFolder() =>
        Process.Start(new ProcessStartInfo { FileName = AppPaths.Root, UseShellExecute = true });

    [RelayCommand]
    private void OpenLogsFolder() =>
        Process.Start(new ProcessStartInfo { FileName = AppPaths.LogsDirectory, UseShellExecute = true });

    [RelayCommand]
    private void ClearEvents() => Events.Clear();

    private void OnMiceChanged() =>
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(RefreshMice);

    private void OnActiveMouseChanged(MouseDevice device) =>
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(RefreshActiveMouse);

    /// <summary>Relê a lista de mouses ligados (ao abrir e quando um mouse é ligado ou desligado).</summary>
    private void RefreshMice()
    {
        ConnectedMice.Clear();
        foreach (MouseDevice device in _host.RawMouse.GetConnectedMice())
        {
            ConnectedMice.Add(new MouseDeviceRow(device));
        }

        RefreshActiveMouse();
    }

    private void RefreshActiveMouse()
    {
        MouseDevice? active = _host.RawMouse.ActiveDevice;
        foreach (MouseDeviceRow row in ConnectedMice)
        {
            row.IsActive = active is not null && row.Device.Key == active.Key;
        }

        ActiveMouseText = active is null
            ? "Mexa um mouse para ver qual está em uso."
            : $"Em uso: {active.DisplayName} ({active.HardwareText})";
    }

    private void OnHostStateChanged() =>
        // StateChanged pode vir de outra thread; a interface só pode ser alterada na thread dela.
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(RefreshState);

    private void RefreshState()
    {
        IsPaused = _host.Router.IsPaused;
        ProfileResolution? resolution = _host.CurrentResolution;
        IsExcluded = resolution?.Kind == ProfileResolutionKind.Excluded;
        StatusText = _host.IsRecording ? "GRAVANDO MACRO" : IsExcluded ? "DESLIGADO" : IsPaused ? "PAUSADO" : "ATIVO";
        ForegroundAppText = $"Em foco: {_host.Foreground.Current}";
        ProfileText = resolution?.Kind switch
        {
            ProfileResolutionKind.Excluded => $"Desligado: {resolution.MatchedEntry} está na lista de exclusão",
            ProfileResolutionKind.App => $"{resolution.Profile!.Name} (por {resolution.MatchedEntry})",
            ProfileResolutionKind.Manual => $"{resolution.Profile!.Name} (escolhido no menu do ícone)",
            _ => $"{resolution?.Profile?.Name ?? "-"} (padrão)",
        };

        RefreshLayer();
        PauseButtonText = IsPaused ? "Retomar" : "Pausar";
        HotkeyStatusText = _host.Hook.IsHotkeyRegistered
            ? $"Emergência: {_host.Hook.HotkeyText}"
            : "Emergência: atalho NÃO registrado (veja o log)";

        ConfigMessages.Clear();
        foreach (string message in _host.ConfigMessages)
        {
            ConfigMessages.Add(message);
        }
    }

    /// <summary>Atualiza camada, atalhos e a lista de regras ativas.</summary>
    private void RefreshLayer()
    {
        CompiledProfile profile = _host.Router.ActiveProfile;
        int index = _host.Router.ActiveLayerIndex;
        LayerText = IsExcluded ? "" : $"Camada: {profile.Layers[index].Name}" + (profile.Layers.Length > 1 ? $" ({index + 1} de {profile.Layers.Length})" : "");

        LayerHotkeys.Clear();
        foreach (string hotkey in _host.Hook.LayerHotkeyStatus)
        {
            LayerHotkeys.Add(hotkey);
        }

        Mappings.Clear();
        foreach (string line in profile.Layers[index].Table.Describe())
        {
            Mappings.Add(line);
        }
    }

    /// <summary>Confere se a camada mudou (para atualizar a lista de regras ativas).</summary>
    private void CheckLayerChange()
    {
        int changes = _host.Router.LayerChangeCount;
        CompiledProfile profile = _host.Router.ActiveProfile;
        if (changes != _lastLayerChange || !ReferenceEquals(profile, _lastLayerProfile))
        {
            _lastLayerChange = changes;
            _lastLayerProfile = profile;
            RefreshLayer();
        }
    }

    private void DrainEvents()
    {
        CheckLayerChange();

        // Lê no máximo um lote por vez para a interface continuar responsiva.
        int budget = 512;
        while (budget-- > 0 && _host.Diagnostics.TryRead(out MouseEventRecord record))
        {
            Events.Insert(0, new EventRow(record));
        }

        while (Events.Count > MaxRows)
        {
            Events.RemoveAt(Events.Count - 1);
        }
    }

    private void UpdateRates()
    {
        HookStatistics stats = _host.Hook.GetStatistics();
        long now = Stopwatch.GetTimestamp();
        double seconds = Stopwatch.GetElapsedTime(_previousTimestamp, now).TotalSeconds;
        if (seconds <= 0)
        {
            return;
        }

        long total = stats.TotalEvents - _previousStats.TotalEvents;
        long moves = stats.MoveEvents - _previousStats.MoveEvents;
        EventsPerSecond = (total / seconds).ToString("0");
        MovesPerSecond = (moves / seconds).ToString("0");
        ButtonEventsPerSecond = ((total - moves) / seconds).ToString("0");
        BlockedTotal = stats.BlockedEvents.ToString("N0");
        int running = _host.Executor.RunningActivations;
        ExecutedActions = _host.Executor.ExecutedCount.ToString("N0") + (running > 0 ? $" ({running} rodando)" : "");
        long rawReports = _host.RawMouse.ReportCount;
        RawInputStatusText = !_host.RawMouse.IsRunning
            ? "Raw Input NÃO ligado (veja o log)"
            : _host.RawMouse.IsSuspended
                ? "Raw Input desligado: programa excluído em foco"
                : $"Raw Input ligado · {(rawReports - _previousRawReports) / seconds:0} relatórios/s do mouse físico";
        _previousRawReports = rawReports;
        HookStatusText = _host.Hook.IsSuspended
            ? "Hook removido: programa excluído em foco"
            : stats.IsInstalled
                ? $"Hook instalado · reinstalações: {stats.ReinstallCount} · descartados no diagnóstico: {_host.Diagnostics.DroppedCount}"
                : "Hook NÃO instalado";
        if (!LayerHotkeys.SequenceEqual(_host.Hook.LayerHotkeyStatus))
        {
            RefreshLayer(); // os atalhos são registrados pela thread do hook logo depois da troca de perfil
        }

        _previousStats = stats;
        _previousTimestamp = now;
    }

    public void Start()
    {
        _host.RawMouse.DevicesChanged += OnMiceChanged;
        _host.RawMouse.ActiveDeviceChanged += OnActiveMouseChanged;
        _rawMouseLease = _host.UseRawMouse();
        _previousRawReports = _host.RawMouse.ReportCount;
        RefreshMice();
        _drainTimer.Start();
        _rateTimer.Start();
    }

    public void Dispose()
    {
        _drainTimer.Stop();
        _rateTimer.Stop();
        _host.StateChanged -= OnHostStateChanged;
        _host.RawMouse.DevicesChanged -= OnMiceChanged;
        _host.RawMouse.ActiveDeviceChanged -= OnActiveMouseChanged;
        _rawMouseLease?.Dispose();
        _rawMouseLease = null;
    }
}
