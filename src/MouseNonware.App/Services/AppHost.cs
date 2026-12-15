using System.Diagnostics;
using System.IO;
using MouseNonware.Engine;
using MouseNonware.Engine.Abstractions;
using MouseNonware.Engine.Actions;
using MouseNonware.Engine.Concurrency;
using MouseNonware.Engine.Execution;
using MouseNonware.Engine.Mapping;
using MouseNonware.Engine.Profiles;
using MouseNonware.Engine.Recording;
using MouseNonware.Input;
using MouseNonware.Storage;
using Serilog;

namespace MouseNonware.App.Services;

/// <summary>
/// Monta e liga todas as camadas (a "composição"): Storage → Engine → Input.
/// A interface conversa só com esta classe.
/// </summary>
/// <remarks>
/// <para>Caminho de um clique: hook (InputHookThread) → InputRouter → fila (ActionExecutor) →
/// TriggerDispatcher (modos) → ActionRunner (teclas, macros) → SendInputSender.</para>
/// <para>Troca de perfil (Fase 3): ForegroundWatcher avisa o programa em foco → ProfileResolver
/// escolhe (exclusão &gt; perfil do app &gt; padrão) → o roteador recebe o perfil novo, e o hook
/// recebe os atalhos de camada dele (ou é removido, se o programa estiver excluído).</para>
/// </remarks>
public sealed class AppHost : IDisposable
{
    public const string DefaultEmergencyHotkey = "Ctrl+Alt+Pause";

    private readonly ILogger _log;
    private readonly Func<bool> _confirmLeftButton;

    private AppHost(ILogger log, Func<bool> confirmLeftButton)
    {
        _log = log.ForContext<AppHost>();
        _confirmLeftButton = confirmLeftButton;
        ConfigStore = new ConfigStore(AppPaths.ConfigFile);
        Diagnostics = new SpscRingBuffer<MouseEventRecord>(4096);
        Delay = new HighResolutionDelay();
        var runner = new ActionRunner(new SendInputSender(), Delay, new ShellProcessLauncher(), Random.Shared);
        Executor = new ActionExecutor(new TriggerDispatcher(runner, Delay, StopwatchClock.Instance));
        Router = new InputRouter(Executor);
        Hook = new InputHookThread(Router, Diagnostics, log);
        Foreground = new ForegroundWatcher(log);
        RawMouse = new RawMouseWatcher(log);
    }

    // Protege a escolha de perfil: ela pode vir da thread do vigia de foco ou da interface.
    private readonly Lock _profileLock = new();
    private ProfileSet _profiles = ProfileSet.Empty;
    private MiceBuildResult? _mice;
    private CompiledMouse? _activeMouse;
    private IDisposable? _ownRawMouseLease;
    private ProfileResolution? _resolution;
    private string? _profileOverride;
    private bool _leftButtonConfirmed;
    private GlobalHotkey? _emergencyHotkey;

    /// <summary>O app está rodando como administrador (alcança janelas de administrador; veja UIPI no README).</summary>
    public static bool IsElevated { get; } = Environment.IsPrivilegedProcess;

    public HighResolutionDelay Delay { get; }

    /// <summary>Última configuração lida com sucesso (nula se o arquivo estava com erro).</summary>
    public ConfigDocument? CurrentDocument { get; private set; }

    public bool IsRecording => _recordingBuffer is not null;

    private SpscRingBuffer<RecordedInput>? _recordingBuffer;
    private bool _pausedBeforeRecording;

    public ConfigStore ConfigStore { get; }

    public SpscRingBuffer<MouseEventRecord> Diagnostics { get; }

    public ActionExecutor Executor { get; }

    public InputRouter Router { get; }

    public InputHookThread Hook { get; }

    public ForegroundWatcher Foreground { get; }

    /// <summary>Qual mouse está em uso (Raw Input, Fase 6). Só fica ligado enquanto alguém usa (veja <see cref="UseRawMouse"/>).</summary>
    public RawMouseWatcher RawMouse { get; }

    private readonly Lock _rawMouseLock = new();
    private int _rawMouseUsers;

    /// <summary>
    /// Liga o leitor de Raw Input enquanto o objeto devolvido não for descartado (o diagnóstico usa
    /// isto; na etapa da troca automática, o próprio app também). Com zero usuários ele desliga.
    /// </summary>
    public IDisposable UseRawMouse()
    {
        lock (_rawMouseLock)
        {
            if (_rawMouseUsers++ == 0)
            {
                RawMouse.Start();
            }
        }

        return new RawMouseLease(this);
    }

    private void ReleaseRawMouse()
    {
        lock (_rawMouseLock)
        {
            if (_rawMouseUsers > 0 && --_rawMouseUsers == 0)
            {
                RawMouse.Stop();
            }
        }
    }

    private sealed class RawMouseLease(AppHost host) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                host.ReleaseRawMouse();
            }
        }
    }

    /// <summary>Perfil escolhido para o programa em foco (ou exclusão).</summary>
    public ProfileResolution? CurrentResolution
    {
        get
        {
            lock (_profileLock)
            {
                return _resolution;
            }
        }
    }

    /// <summary>Mouse cujos perfis estão valendo agora (nulo = o mouse em uso não está em nenhum cartão).</summary>
    public CompiledMouse? ActiveMouse
    {
        get
        {
            lock (_profileLock)
            {
                return _activeMouse;
            }
        }
    }

    /// <summary>O app trocou sozinho de mouse (Fase 6). Vem da thread do Raw Input.</summary>
    public event Action<CompiledMouse?>? ActiveMouseChanged;

    /// <summary>Todos os perfis do mouse ativo (o primeiro é o padrão).</summary>
    public IReadOnlyList<CompiledProfile> Profiles
    {
        get
        {
            lock (_profileLock)
            {
                return [.. _profiles.All];
            }
        }
    }

    /// <summary>Perfil escolhido pelo usuário no menu do ícone (perto do relógio) (nulo = automático, pelo programa em foco).</summary>
    public string? ProfileOverride
    {
        get
        {
            lock (_profileLock)
            {
                return _profileOverride;
            }
        }
    }

    /// <summary>Fixa um perfil (ou volta ao automático com nulo). Vale até fechar o app.</summary>
    public void SetProfileOverride(string? profileName)
    {
        lock (_profileLock)
        {
            _profileOverride = profileName;
        }

        _log.Information(profileName is null ? "Perfil automático (pelo programa em foco)" : "Perfil fixado pelo usuário");
        ApplyForeground(Foreground.Current, force: true);
        StateChanged?.Invoke();
    }

    /// <summary>A interface já confirmou o botão esquerdo nesta sessão (não perguntar de novo ao salvar).</summary>
    public void ConfirmLeftButtonForSession() => _leftButtonConfirmed = true;

    /// <summary>Mostrar o aviso de camada na tela (opção "showLayerToast" do arquivo).</summary>
    public bool ShowLayerToast { get; private set; } = true;

    /// <summary>Mostrar o aviso quando o app troca de mouse (opção "showMouseToast" do arquivo).</summary>
    public bool ShowMouseToast { get; private set; } = true;

    /// <summary>Avisos e erros da última leitura da configuração (para mostrar na tela).</summary>
    public IReadOnlyList<string> ConfigMessages { get; private set; } = [];

    /// <summary>Pausa/retomada, emergência ou configuração recarregada. Pode vir de qualquer thread.</summary>
    public event Action? StateChanged;

    /// <summary>
    /// A configuração foi lida de novo do disco (botão "Recarregar config" ou depois de salvar).
    /// Chamado na thread que pediu a recarga (a da interface).
    /// </summary>
    public event Action? ConfigurationReloaded;

    /// <param name="confirmLeftButton">
    /// Pergunta ao usuário se aceita remapear o botão esquerdo (chamada na thread da interface).
    /// </param>
    public static AppHost Start(ILogger log, Func<bool> confirmLeftButton)
    {
        var host = new AppHost(log, confirmLeftButton);
        try
        {
            host.Executor.ActionFailed += host.OnActionFailed;
            host.Executor.Start();

            host.LoadConfiguration();
            host.Hook.EmergencyHotkeyPressed += host.OnEmergencyHotkey;
            host.Hook.Start(host._emergencyHotkey);

            host.RawMouse.ActiveDeviceChanged += host.OnActiveDeviceChanged;
            host.Foreground.ForegroundAppChanged += host.OnForegroundChanged;
            host.Foreground.Start();
            host.ApplyForeground(host.Foreground.Current, force: true);
            if (!host.Delay.IsHighResolution)
            {
                host._log.Warning("Timer de alta resolução indisponível; usando espera com margem maior (mais CPU nas macros)");
            }

            return host;
        }
        catch
        {
            host.Dispose();
            throw;
        }
    }

    /// <summary>Relê o config.json e troca a tabela de mapeamento sem reiniciar o hook.</summary>
    public void ReloadConfiguration()
    {
        LoadConfiguration();
        _log.Information("Configuração recarregada");
        StateChanged?.Invoke();
        ConfigurationReloaded?.Invoke();
    }

    /// <summary>Grava o documento no disco e aplica na hora.</summary>
    /// <param name="backupPrevious">Guarda o arquivo anterior em backups (a tela decide quando: veja MainViewModel).</param>
    public void SaveConfiguration(ConfigDocument document, bool backupPrevious = true)
    {
        ConfigStore.Save(document, backupPrevious);
        _log.Information("Configuração salva pela interface");
        ReloadConfiguration();
    }

    /// <summary>Cópia independente da configuração atual, para a interface editar à vontade.</summary>
    public ConfigDocument CloneCurrentDocument() =>
        CurrentDocument is null ? ConfigDocument.CreateDefault() : ConfigSerializer.Clone(CurrentDocument);

    /// <summary>
    /// Começa a gravar uma macro. Os remapeamentos ficam pausados durante a gravação, para
    /// gravar o que você FAZ com o mouse e o teclado, e não o resultado dos remapeamentos.
    /// </summary>
    public bool StartRecording()
    {
        if (IsRecording)
        {
            return true;
        }

        _pausedBeforeRecording = Router.IsPaused;
        Router.SetPaused(true);
        Executor.CancelAll();

        var buffer = new SpscRingBuffer<RecordedInput>(16384);
        if (!Hook.StartRecording(buffer))
        {
            Router.SetPaused(_pausedBeforeRecording);
            return false;
        }

        _recordingBuffer = buffer;
        StateChanged?.Invoke();
        return true;
    }

    /// <summary>Para a gravação e devolve os passos já limpos.</summary>
    /// <param name="dropped">Eventos perdidos por a gravação ter passado de 16 mil eventos.</param>
    public RecordingResult StopRecording(RecordingOptions options, out long dropped)
    {
        SpscRingBuffer<RecordedInput>? buffer = _recordingBuffer;
        dropped = 0;
        if (buffer is null)
        {
            return new RecordingResult([], 0);
        }

        Hook.StopRecording();
        _recordingBuffer = null;
        Router.SetPaused(_pausedBeforeRecording);

        var events = new List<RecordedInput>();
        while (buffer.TryRead(out RecordedInput item))
        {
            events.Add(item);
        }

        dropped = buffer.DroppedCount;
        StateChanged?.Invoke();
        // Importante: os eventos gravados NUNCA vão para o log (privacidade).
        return MacroRecording.ToSteps(events, Stopwatch.Frequency, options);
    }

    public void SetPaused(bool paused)
    {
        Router.SetPaused(paused);
        if (paused)
        {
            Executor.CancelAll();
        }

        _log.Information(paused ? "Remapeamentos pausados pelo usuário" : "Remapeamentos retomados pelo usuário");
        StateChanged?.Invoke();
    }

    private ConfigDocument LoadConfiguration()
    {
        var messages = new List<string>();
        ConfigLoadResult result = ConfigStore.LoadOrCreateDefault();
        if (result.CreatedDefault)
        {
            messages.Add("Arquivo de configuração criado. Adicione o seu mouse na tela inicial.");
        }

        ConfigDocument document = result.Document ?? new ConfigDocument();
        CurrentDocument = result.Document;
        if (result.Error is not null)
        {
            messages.Add($"Erro ao ler a configuração: {result.Error} Nenhum botão foi remapeado.");
            _log.Error("Erro ao ler a configuração: {Error}", result.Error);
        }

        if (result.Notice is not null)
        {
            messages.Add(result.Notice);
            _log.Information("Configuração convertida para o formato {Version}", ConfigDocument.CurrentFormatVersion);
        }

        MiceBuildResult build = ConfigMapper.BuildMice(document);
        messages.AddRange(build.Errors);
        foreach (string error in build.Errors)
        {
            _log.Warning("Configuração: {Message}", error);
        }

        if (build.Mice.Any(m => m.Profiles.All.Any(p => p.UsesButton(MouseButton.Left))))
        {
            if (_leftButtonConfirmed || _confirmLeftButton())
            {
                _leftButtonConfirmed = true;
                messages.Add("O botão esquerdo está remapeado (confirmado por você).");
                _log.Warning("Usuário confirmou o remapeamento do botão esquerdo");
            }
            else
            {
                build = build with { Mice = [.. build.Mice.Select(m => m with { Profiles = m.Profiles.WithoutButton(MouseButton.Left) })] };
                messages.Add("As regras do botão esquerdo foram ignoradas (não confirmadas).");
            }
        }

        // Atalho de emergência: vale na hora, também ao salvar pela tela de opções.
        if (!GlobalHotkey.TryParse(document.EmergencyHotkey, out GlobalHotkey? hotkey, out string? hotkeyError))
        {
            messages.Add($"Atalho de emergência inválido ({hotkeyError}). Usando {DefaultEmergencyHotkey}.");
            GlobalHotkey.TryParse(DefaultEmergencyHotkey, out hotkey, out _);
        }

        _emergencyHotkey = hotkey;
        Hook.SetEmergencyHotkey(hotkey);

        ShowLayerToast = document.ShowLayerToast;
        ShowMouseToast = document.ShowMouseToast;
        lock (_profileLock)
        {
            _mice = build;
            _activeMouse = build.Choose(RawMouse.ActiveDevice?.Key);
            _profiles = _activeMouse?.Profiles ?? build.Unassigned;
        }

        UpdateRawMouseNeed(build);
        ApplyForeground(Foreground.Current, force: true);
        ConfigMessages = messages;
        return document;
    }

    /// <summary>
    /// O Raw Input só fica ligado pelo app quando a escolha do mouse depende do aparelho (algum
    /// cartão tem aparelho ligado). Com um cartão só, sem aparelho, ele nem liga (zero custo).
    /// </summary>
    private void UpdateRawMouseNeed(MiceBuildResult build)
    {
        if (build.NeedsDeviceDetection && _ownRawMouseLease is null)
        {
            _ownRawMouseLease = UseRawMouse();
            _log.Information("Detecção do mouse em uso ligada ({Count} cartões)", build.Mice.Length);
        }
        else if (!build.NeedsDeviceDetection && _ownRawMouseLease is not null)
        {
            _ownRawMouseLease.Dispose();
            _ownRawMouseLease = null;
            _log.Information("Detecção do mouse em uso desligada (nenhum cartão tem aparelho ligado)");
        }
    }

    /// <summary>Outro aparelho passou a ser o mouse em uso: troca para o cartão dele (thread do Raw Input).</summary>
    private void OnActiveDeviceChanged(Engine.Devices.MouseDevice device)
    {
        CompiledMouse? chosen;
        lock (_profileLock)
        {
            if (_mice is null)
            {
                return;
            }

            chosen = _mice.Choose(device.Key);
            if (ReferenceEquals(chosen, _activeMouse))
            {
                return;
            }

            _activeMouse = chosen;
            _profiles = chosen?.Profiles ?? _mice.Unassigned;
            _profileOverride = null; // o perfil fixado era do outro mouse
        }

        Executor.CancelAll(); // nada do mouse anterior continua rodando (ex.: auto-clique)
        ApplyForeground(Foreground.Current, force: true);
        _log.Information(chosen is null ? "Mouse em uso não está em nenhum cartão: sem remapear" : "Mouse em uso: cartão {Mouse}", chosen?.Name);
        ActiveMouseChanged?.Invoke(chosen);
        StateChanged?.Invoke();
    }

    private void OnForegroundChanged(ForegroundApp app)
    {
        ApplyForeground(app, force: false);
        StateChanged?.Invoke();
    }

    /// <summary>
    /// Escolhe o perfil do programa em foco e aplica. Exclusão: remove o hook e cancela macros.
    /// </summary>
    /// <param name="force">Aplicar mesmo que o perfil não tenha mudado (configuração recarregada).</param>
    private void ApplyForeground(ForegroundApp app, bool force)
    {
        lock (_profileLock)
        {
            CompiledProfile? forced = null;
            if (_profileOverride is not null)
            {
                forced = _profiles.All.FirstOrDefault(p => string.Equals(p.Name, _profileOverride, StringComparison.OrdinalIgnoreCase));
                _profileOverride = forced?.Name; // o perfil fixado sumiu da configuração: volta ao automático
            }

            ProfileResolution resolution = ProfileResolver.Resolve(_profiles, app, forced);
            ProfileResolution? previous = _resolution;
            _resolution = resolution;
            bool wasExcluded = previous?.Kind == ProfileResolutionKind.Excluded;

            if (resolution.Kind == ProfileResolutionKind.Excluded)
            {
                if (!wasExcluded || force)
                {
                    Router.UpdateProfile(CompiledProfile.Empty);
                    Executor.CancelAll();
                    Hook.SetLayerHotkeys([]);
                    Hook.SetSuspended(true);
                    RawMouse.SetSuspended(true); // o Raw Input também desliga no programa excluído
                    _log.Information("App desligado: {Entry} está na lista de exclusão", resolution.MatchedEntry);
                }

                return;
            }

            if (wasExcluded)
            {
                Hook.SetSuspended(false);
                RawMouse.SetSuspended(false);
                _log.Information("Programa excluído saiu do foco: app ligado de novo");
            }

            CompiledProfile profile = resolution.Profile!;
            if (force || wasExcluded || !ReferenceEquals(previous?.Profile, profile))
            {
                Router.UpdateProfile(profile);
                Hook.SetLayerHotkeys(profile.Hotkeys);
                _log.Debug("Perfil ativo: {Profile}", profile.Name);
            }
        }
    }

    private void OnEmergencyHotkey()
    {
        // O hook já pausou o roteador; aqui cancelamos as ações e avisamos a interface.
        Executor.CancelAll();
        StateChanged?.Invoke();
    }

    private void OnActionFailed(InputAction? action, Exception ex) =>
        // Só o TIPO da ação vai para o log, nunca as teclas.
        _log.Warning(ex, "Falha ao executar ação {ActionType}", action?.GetType().Name ?? "(interno)");

    public void Dispose()
    {
        if (IsRecording)
        {
            Hook.StopRecording();
        }

        Foreground.Dispose();
        _ownRawMouseLease?.Dispose();
        RawMouse.Dispose();
        Hook.Dispose();
        Executor.Dispose();
        Delay.Dispose();
    }
}
