using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.IO;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MouseNonware.App.Services;
using MouseNonware.App.ViewModels.Editor;
using MouseNonware.Engine;
using MouseNonware.Engine.Profiles;
using MouseNonware.Input;
using MouseNonware.Storage;

namespace MouseNonware.App.ViewModels;

/// <summary>Seções da janela (a barra de ícones da esquerda; "Perfis" abre pelo menu de perfis).</summary>
public enum Section
{
    /// <summary>Tela inicial com os cartões dos mouses (Fase 6).</summary>
    Home,
    Buttons,
    Exclusions,
    Options,
    Profiles,
}

/// <summary>Pedido de "soltar um item da biblioteca num botão" (arrastando).</summary>
public sealed record AssignRequest(LibraryItem Item, object Target);

/// <summary>
/// Janela principal (Fase 5): barra de ícones, menu de perfis, biblioteca, a página do centro, o
/// estado do app, e o "aplicar na hora" com Desfazer/Refazer.
/// </summary>
/// <remarks>
/// <para><b>Aplicar na hora (decisão 7):</b> não há botão Salvar. Cada edição reinicia um timer curto
/// (<see cref="ApplyDelay"/>); quando você para de mexer, a configuração passa pela MESMA validação
/// de quando o app abre o arquivo e, se estiver certa, é gravada e aplicada. Se tiver problema, nada é
/// gravado e a faixa de baixo explica o que falta.</para>
/// <para><b>Desfazer/Refazer:</b> o histórico guarda o documento inteiro em JSON (uma "foto") a cada
/// mudança, no máximo <see cref="MaxHistory"/>. Desfazer recarrega a foto anterior e devolve você
/// para a mesma tela (mesmo botão, mesma macro). Fotos inteiras são simples e seguras: não há como
/// "desfazer pela metade".</para>
/// <para>A janela só existe enquanto está aberta. Ao ir para o segundo plano ela é fechada de verdade (não só
/// escondida), e este ViewModel é descartado: assim o WPF libera a memória dos controles.</para>
/// </remarks>
public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    public static readonly TimeSpan ApplyDelay = TimeSpan.FromMilliseconds(450);
    public const int MaxHistory = 50;
    private static readonly TimeSpan BackupEvery = TimeSpan.FromMinutes(10);

    private readonly AppHost _host;
    private readonly IDialogService _dialogs;
    private readonly Action _openDiagnostics;
    private readonly StartupRegistration _startup;
    private readonly PreferencesService _preferences;
    private readonly Dictionary<ProfileViewModel, ButtonsPageViewModel> _buttonPages = [];
    private readonly DispatcherTimer _statusTimer;
    private readonly DispatcherTimer _detectTimer;
    private readonly DispatcherTimer _applyTimer;
    private readonly LinkedList<string> _undo = new();
    private readonly Stack<string> _redo = new();
    private string _snapshot = "";
    private ExclusionsPageViewModel? _exclusionsPage;
    private HomePageViewModel? _homePage;
    private IDisposable? _rawMouseLease;
    private OptionsPageViewModel? _optionsPage;
    private MacroEditorViewModel? _macroEditor;
    private object? _macroReturnPage;
    private int _lastLayerChange = -1;
    private bool _saving;
    private bool _loading;
    private DateTime? _lastBackupUtc;
    private readonly UpdateCoordinator? _updates;

    public MainViewModel(AppHost host, IDialogService dialogs, StartupRegistration startup, PreferencesService preferences, Action openDiagnostics,
        UpdateCoordinator? updates = null)
    {
        _host = host;
        _updates = updates;
        _preferences = preferences;
        _dialogs = dialogs;
        _startup = startup;
        _openDiagnostics = openDiagnostics;

        // Este construtor do DispatcherTimer já LIGA o timer, então os três são parados aqui: o de
        // status liga em Start(), quando a janela aparece; o de detecção, só durante "Detectar botão";
        // o de aplicar, a cada edição.
        _statusTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (_, _) => RefreshLayerStatus(), Dispatcher.CurrentDispatcher);
        _detectTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(30), DispatcherPriority.Normal, (_, _) => PollDetection(), Dispatcher.CurrentDispatcher);
        _applyTimer = new DispatcherTimer(ApplyDelay, DispatcherPriority.Background, (_, _) => Commit(), Dispatcher.CurrentDispatcher);
        _statusTimer.Stop();
        _detectTimer.Stop();
        _applyTimer.Stop();

        Editor.ConfirmLeftButton = () => dialogs.Confirm(
            "Remapear o BOTÃO ESQUERDO pode deixar você sem conseguir clicar.\n\n" +
            $"Se algo der errado, o atalho de emergência ({host.Hook.HotkeyText ?? AppHost.DefaultEmergencyHotkey}) pausa tudo.\n\nContinuar?",
            "MouseNonware: botão esquerdo");
        Editor.Tracker.Changed += OnEditorChanged;
        Editor.Profiles.CollectionChanged += OnProfilesChanged;
        Library = new LibraryViewModel(Editor);

        _loading = true; // a seção é escolhida depois de carregar
        SelectedSection = Section.Home;
        _loading = false;
        LoadEditor(host.CloneCurrentDocument());
        _snapshot = ConfigSerializer.Serialize(Editor.ToDocument());
        if (host.CurrentDocument is null)
        {
            MessageText = "O config.json atual tem erro e não foi carregado. A primeira mudança que você fizer vai substituí-lo (o antigo fica em backups).";
        }

        _host.StateChanged += OnHostStateChanged;
        _host.ConfigurationReloaded += OnConfigurationReloaded;
        RefreshState();
    }

    public ConfigEditorViewModel Editor { get; } = new();

    public LibraryViewModel Library { get; }

    /// <summary>Problemas que impedem aplicar a última mudança (a faixa de baixo).</summary>
    public ObservableCollection<string> Problems { get; } = [];

    [ObservableProperty]
    public partial ProfileViewModel? SelectedProfile { get; set; }

    [ObservableProperty]
    public partial Section SelectedSection { get; set; } = Section.Profiles;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsLibrary))]
    public partial object? CurrentPage { get; set; }

    /// <summary>A biblioteca aparece nas telas de botões e no editor de macro.</summary>
    public bool ShowsLibrary => CurrentPage is ButtonsPageViewModel or ButtonDetailViewModel or MacroEditorViewModel;

    [ObservableProperty]
    public partial bool IsProfileMenuOpen { get; set; }

    [ObservableProperty]
    public partial string StatusText { get; set; } = "";

    [ObservableProperty]
    public partial string ActiveText { get; set; } = "";

    [ObservableProperty]
    public partial bool IsPaused { get; set; }

    [ObservableProperty]
    public partial bool IsExcluded { get; set; }

    [ObservableProperty]
    public partial bool IsRecording { get; set; }

    [ObservableProperty]
    public partial string MessageText { get; set; } = "";

    /// <summary>"Aplicado às 14:02:31" (vazio antes da primeira mudança).</summary>
    [ObservableProperty]
    public partial string AppliedText { get; set; } = "";

    [ObservableProperty]
    public partial bool IsDetecting { get; set; }

    /// <summary>Item escolhido pelo teclado esperando o botão de destino (Enter na biblioteca).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAssigning))]
    public partial LibraryItem? PendingAssign { get; set; }

    public bool IsAssigning => PendingAssign is not null;

    /// <summary>Há uma edição esperando o timer (ainda não entrou no histórico).</summary>
    private bool HasPendingChange => _applyTimer.IsEnabled;

    // ===================== Estado do app (topo) =====================

    private void OnHostStateChanged() => System.Windows.Application.Current?.Dispatcher.BeginInvoke(RefreshState);

    private void RefreshState()
    {
        IsPaused = _host.Router.IsPaused;
        IsRecording = _host.IsRecording;
        ProfileResolution? resolution = _host.CurrentResolution;
        IsExcluded = resolution?.Kind == ProfileResolutionKind.Excluded;
        StatusText = IsRecording ? "Gravando" : IsExcluded ? "Desligado" : IsPaused ? "Pausado" : "Ativo";
        RefreshMiceInUse();
        _lastLayerChange = -1;
        RefreshLayerStatus();
    }

    private void RefreshLayerStatus()
    {
        int changes = _host.Router.LayerChangeCount;
        if (changes == _lastLayerChange && ActiveText.Length > 0)
        {
            return;
        }

        _lastLayerChange = changes;
        ProfileResolution? resolution = _host.CurrentResolution;
        if (resolution?.Kind == ProfileResolutionKind.Excluded)
        {
            ActiveText = $"Desligado em {resolution.MatchedEntry} (lista de exclusão)";
            return;
        }

        if (_host.ActiveMouse is not { } mouse)
        {
            ActiveText = Editor.Mice.Count == 0
                ? "Nenhum mouse adicionado: nada é remapeado"
                : "O mouse em uso não está em nenhum cartão: nada é remapeado";
            return;
        }

        CompiledProfile profile = _host.Router.ActiveProfile;
        string how = resolution?.Kind switch
        {
            ProfileResolutionKind.App => $"por {resolution.MatchedEntry}",
            ProfileResolutionKind.Manual => "escolhido no menu do ícone",
            _ => "padrão",
        };
        ActiveText = $"Em uso: {mouse.Name} › {profile.Name} › {profile.Layers[_host.Router.ActiveLayerIndex].Name} ({how})";
    }

    [RelayCommand]
    private void TogglePause() => _host.SetPaused(!_host.Router.IsPaused);

    [RelayCommand]
    private void OpenDiagnostics() => _openDiagnostics();

    // ===================== Navegação =====================

    partial void OnSelectedSectionChanged(Section value)
    {
        if (!_loading)
        {
            ShowSection();
        }
    }

    partial void OnSelectedProfileChanged(ProfileViewModel? value)
    {
        Library.SetProfile(value);
        if (!_loading && SelectedSection == Section.Buttons)
        {
            ShowSection();
        }
    }

    /// <summary>Mostra a página principal da seção escolhida.</summary>
    private void ShowSection()
    {
        object? page = SelectedSection switch
        {
            // Sem mouse aberto, Botões e Perfis não têm o que mostrar: fica a tela inicial.
            Section.Home => HomePage,
            Section.Buttons or Section.Profiles when Editor.SelectedMouse is null => HomePage,
            Section.Buttons => SelectedProfile is null ? null : ButtonsPageFor(SelectedProfile),
            Section.Exclusions => _exclusionsPage ??= new ExclusionsPageViewModel(Editor, _dialogs),
            Section.Options => _optionsPage ??= new OptionsPageViewModel(Editor, _startup, _preferences, _dialogs, LoadEditorAsChange, _updates),
            _ => new ProfilesPageViewModel(Editor, _dialogs, SelectedProfile, p => SelectedProfile = p, LoadImportedProfile),
        };
        ShowPage(page);
    }

    private void ShowPage(object? page)
    {
        if (!ReferenceEquals(page, _macroEditor))
        {
            _macroEditor?.StopRecordingIfNeeded();
        }

        StopDetection();
        PendingAssign = null;
        IsProfileMenuOpen = false;
        CurrentPage = page;
    }

    private ButtonsPageViewModel ButtonsPageFor(ProfileViewModel profile)
    {
        if (!_buttonPages.TryGetValue(profile, out ButtonsPageViewModel? page))
        {
            page = new ButtonsPageViewModel(profile, _dialogs);
            page.RefreshSlots();
            _buttonPages[profile] = page;
        }

        page.RefreshStage(); // o modelo do mouse pode ter mudado (outra família = outro desenho)
        return page;
    }

    // ===================== Mouses (Fase 6) =====================

    private HomePageViewModel HomePage => _homePage ??= new HomePageViewModel(Editor, _dialogs, () => _host.RawMouse.ActiveDevice, OpenMouse, PickModel);

    /// <summary>Abre um cartão: os perfis dele vão para o menu e a tela Botões mostra o desenho dele.</summary>
    public void OpenMouse(MouseItemViewModel mouse)
    {
        _loading = true;
        try
        {
            Editor.SelectMouse(mouse);
            SelectedProfile = Editor.Profiles.FirstOrDefault();
            SelectedSection = Section.Buttons;
        }
        finally
        {
            _loading = false;
        }

        HomePage.MessageText = "";
        ShowSection();
    }

    [RelayCommand]
    private void GoHome()
    {
        if (SelectedSection == Section.Home)
        {
            ShowSection();
        }
        else
        {
            SelectedSection = Section.Home;
        }
    }

    /// <summary>"Adicionar mouse" (<paramref name="target"/> nulo) ou "Trocar modelo" de um cartão.</summary>
    private void PickModel(MouseItemViewModel? target)
    {
        IReadOnlyList<MouseNonware.Engine.Devices.MouseDevice> connected;
        try
        {
            connected = _host.RawMouse.GetConnectedMice();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            connected = []; // sem a lista, ainda dá para adicionar (o cartão vale para qualquer mouse)
        }

        ShowPage(new AddMousePageViewModel(Editor, connected, _host.RawMouse.ActiveDevice, target, OpenMouse, () =>
        {
            SelectedSection = Section.Home;
            ShowSection();
        }));
    }

    /// <summary>Marca "Em uso" no cartão cujos perfis estão valendo agora.</summary>
    private void RefreshMiceInUse()
    {
        string? id = _host.ActiveMouse?.Id;
        foreach (MouseItemViewModel mouse in Editor.Mice)
        {
            mouse.IsInUse = mouse.Id == id;
        }
    }

    private ButtonsPageViewModel? CurrentButtonsPage => SelectedProfile is null ? null : ButtonsPageFor(SelectedProfile);

    [RelayCommand]
    private void ChooseProfile(ProfileViewModel? profile)
    {
        IsProfileMenuOpen = false;
        if (profile is null)
        {
            return;
        }

        SelectedProfile = profile;
        if (SelectedSection != Section.Buttons)
        {
            SelectedSection = Section.Buttons;
        }
    }

    [RelayCommand]
    private void ManageProfiles()
    {
        IsProfileMenuOpen = false;
        if (SelectedSection == Section.Profiles)
        {
            ShowSection();
        }
        else
        {
            SelectedSection = Section.Profiles;
        }
    }

    [RelayCommand]
    private void NewProfile()
    {
        IsProfileMenuOpen = false;
        ProfileViewModel profile = Editor.AddProfile("Novo perfil");
        SelectedProfile = profile;
        ManageProfiles();
        MessageText = "Perfil criado. Diga em quais programas ele vale; depois configure os botões.";
    }

    /// <summary>Clique numa legenda ou no botão do desenho: abre os detalhes (ou recebe o item escolhido pelo teclado).</summary>
    [RelayCommand]
    private void SlotClick(ButtonSlotViewModel? slot)
    {
        if (slot is null)
        {
            return;
        }

        if (PendingAssign is { } item)
        {
            PendingAssign = null;
            Assign(item, slot);
            return;
        }

        OpenButton(slot.Button);
    }

    private void OpenButton(MouseButton button)
    {
        if (CurrentButtonsPage is not { } page)
        {
            return;
        }

        page.SelectButton(button);
        ShowPage(new ButtonDetailViewModel(page, button));
    }

    [RelayCommand]
    private void BackToButtons()
    {
        if (SelectedSection != Section.Buttons)
        {
            SelectedSection = Section.Buttons;
            return;
        }

        ShowSection();
    }

    [RelayCommand]
    private void EditMacro(MacroItemViewModel? macro)
    {
        if (macro is null)
        {
            return;
        }

        if (CurrentPage is not MacroEditorViewModel)
        {
            _macroReturnPage = CurrentPage is ButtonDetailViewModel or ButtonsPageViewModel ? CurrentPage : null;
        }

        _macroEditor?.StopRecordingIfNeeded();
        _macroEditor = new MacroEditorViewModel(macro, Editor, _host, _dialogs, CloseMacroEditor);
        Library.Tab = LibraryTab.Macros;
        Library.SelectedItem = Library.FindMacro(macro);
        ShowPage(_macroEditor);
    }

    [RelayCommand]
    private void NewMacro()
    {
        if (SelectedSection != Section.Buttons)
        {
            SelectedSection = Section.Buttons;
        }

        EditMacro(Editor.AddMacro());
    }

    private void CloseMacroEditor()
    {
        _macroEditor = null;
        object? back = _macroReturnPage;
        _macroReturnPage = null;
        if (back is ButtonDetailViewModel detail && Editor.Profiles.Contains(detail.Profile))
        {
            ShowPage(new ButtonDetailViewModel(detail.Page, detail.Button));
            return;
        }

        ShowSection();
    }

    // ===================== Biblioteca → botões =====================

    /// <summary>Item da biblioteca solto num botão (legenda, desenho ou a página de detalhes).</summary>
    [RelayCommand]
    private void Drop(AssignRequest? request)
    {
        switch (request?.Target)
        {
            case ButtonSlotViewModel slot:
                Assign(request.Item, slot);
                break;
            case ButtonDetailViewModel detail:
                Assign(request.Item, detail.Slot);
                break;
        }
    }

    /// <summary>
    /// "Usar" um item (Enter ou duplo clique na biblioteca). Nos detalhes de um botão, vai para ele;
    /// na tela dos botões, espera você escolher o botão (clique, ou Tab e Enter).
    /// </summary>
    [RelayCommand]
    private void UseItem(LibraryItem? item)
    {
        if (item is null)
        {
            return;
        }

        if (CurrentPage is ButtonDetailViewModel detail)
        {
            Assign(item, detail.Slot);
            return;
        }

        if (CurrentPage is MacroEditorViewModel && item is MacroLibraryItem macroItem)
        {
            EditMacro(macroItem.Macro);
            return;
        }

        if (CurrentPage is not ButtonsPageViewModel)
        {
            BackToButtons();
        }

        PendingAssign = item;
        MessageText = $"Escolha o botão para \"{item.Title}\": clique numa legenda (ou use Tab e Enter). Esc cancela.";
    }

    [RelayCommand]
    private void CancelAssign()
    {
        if (PendingAssign is not null)
        {
            PendingAssign = null;
            MessageText = "";
        }
    }

    private void Assign(LibraryItem item, ButtonSlotViewModel slot)
    {
        if (CurrentButtonsPage is not { SelectedLayer: { } layer } page)
        {
            return;
        }

        BindingViewModel binding = layer.GetDirect(slot.Button);
        if (!item.ApplyTo(binding.Action))
        {
            MessageText = "Nada mudou.";
            return;
        }

        page.RefreshSlots();
        ButtonSlotViewModel target = page.SlotOf(slot.Button);
        if (System.Windows.SystemParameters.ClientAreaAnimation)
        {
            target.JustAssigned = false;
            target.JustAssigned = true; // a legenda pisca uma vez (veja a tela)
        }
        MessageText = $"{item.Title} → {target.Name} (camada {layer.Name}). Ctrl+Z desfaz.";
        if (item.NeedsDetails && CurrentPage is not ButtonDetailViewModel)
        {
            OpenButton(slot.Button);
        }
    }

    // ===================== Aplicar na hora + Desfazer/Refazer =====================

    private void OnEditorChanged()
    {
        if (_loading)
        {
            return;
        }

        // Reinicia a contagem: só aplica quando você para de mexer por ApplyDelay.
        _applyTimer.Stop();
        _applyTimer.Start();
        UndoCommand.NotifyCanExecuteChanged();
        _macroEditor?.RefreshUses();
    }

    /// <summary>Leva o estado atual para o histórico e aplica (se mudou de verdade).</summary>
    private void Commit()
    {
        _applyTimer.Stop();
        if (_host.IsRecording)
        {
            _applyTimer.Start(); // aplicar recarrega o motor: espera a gravação acabar
            return;
        }

        ConfigDocument document = Editor.ToDocument();
        string json = ConfigSerializer.Serialize(document);
        if (json == _snapshot)
        {
            UndoCommand.NotifyCanExecuteChanged();
            return; // ex.: a tela reescreveu o mesmo valor; nada a guardar
        }

        _undo.AddLast(_snapshot);
        if (_undo.Count > MaxHistory)
        {
            _undo.RemoveFirst();
        }

        _redo.Clear();
        _snapshot = json;
        Apply(document);
        UndoCommand.NotifyCanExecuteChanged();
        RedoCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Valida e, se estiver tudo certo, grava e aplica. Senão, só mostra os problemas.</summary>
    private void Apply(ConfigDocument document)
    {
        IReadOnlyList<string> errors = ConfigMapper.BuildMice(document).Errors;
        Problems.Clear();
        if (errors.Count > 0)
        {
            foreach (string error in errors)
            {
                Problems.Add(error);
            }

            return;
        }

        if (Editor.LeftButtonConfirmed)
        {
            _host.ConfirmLeftButtonForSession();
        }

        // Backup do arquivo anterior: na primeira gravação da sessão e depois no máximo a cada 10 min.
        // (Gravar um backup a cada mudança encheria a pasta em segundos; o Desfazer cobre o curto prazo.)
        DateTime now = DateTime.UtcNow;
        bool backup = _lastBackupUtc is null || now - _lastBackupUtc.Value >= BackupEvery;
        try
        {
            _saving = true;
            _host.SaveConfiguration(document, backup);
            if (backup)
            {
                _lastBackupUtc = now;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Problems.Add($"Não foi possível gravar o config.json: {ex.Message}");
            return;
        }
        finally
        {
            _saving = false;
        }

        Editor.Tracker.MarkClean();
        AppliedText = $"Aplicado às {DateTime.Now:HH:mm:ss}";
        string notes = string.Join(" ", _host.ConfigMessages.Where(m => !m.Contains("confirmado por você", StringComparison.Ordinal)));
        if (notes.Length > 0)
        {
            MessageText = notes;
        }
    }

    private bool CanUndo() => _undo.Count > 0 || HasPendingChange;

    [RelayCommand(CanExecute = nameof(CanUndo))]
    private void Undo()
    {
        Commit(); // uma edição ainda no timer vira um passo do histórico antes de desfazer
        if (_undo.Last is not { } last)
        {
            return;
        }

        string previous = last.Value;
        _undo.RemoveLast();
        _redo.Push(_snapshot);
        Restore(previous);
        MessageText = "Desfeito.";
    }

    private bool CanRedo() => _redo.Count > 0;

    [RelayCommand(CanExecute = nameof(CanRedo))]
    private void Redo()
    {
        Commit();
        if (_redo.Count == 0)
        {
            return; // a edição que estava no timer apagou o "refazer"
        }

        _undo.AddLast(_snapshot);
        Restore(_redo.Pop());
        MessageText = "Refeito.";
    }

    /// <summary>Volta para uma foto do histórico, na mesma tela em que você estava.</summary>
    private void Restore(string json)
    {
        _snapshot = json;
        ViewState view = CaptureView();
        LoadEditor(ConfigSerializer.Deserialize(json));
        RestoreView(view);
        Apply(ConfigSerializer.Deserialize(json));
        UndoCommand.NotifyCanExecuteChanged();
        RedoCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Onde você estava: seção, perfil, camada, botão aberto e macro aberta.</summary>
    private sealed record ViewState(Section Section, int ProfileIndex, int LayerIndex, MouseButton? Button, int MacroIndex, LibraryTab Tab);

    private ViewState CaptureView()
    {
        int profile = SelectedProfile is null ? 0 : Editor.Profiles.IndexOf(SelectedProfile);
        ButtonsPageViewModel? page = CurrentButtonsPage;
        int layer = page?.SelectedLayer is { } l ? page.Profile.Layers.IndexOf(l) : 0;
        MouseButton? button = CurrentPage is ButtonDetailViewModel detail ? detail.Button : null;
        int macro = CurrentPage is MacroEditorViewModel editor ? Editor.Macros.IndexOf(editor.Macro) : -1;
        return new ViewState(SelectedSection, profile, layer, button, macro, Library.Tab);
    }

    private void RestoreView(ViewState view)
    {
        _loading = true;
        try
        {
            if (Editor.Profiles.Count > 0)
            {
                SelectedProfile = Editor.Profiles[Math.Clamp(view.ProfileIndex, 0, Editor.Profiles.Count - 1)];
            }

            SelectedSection = view.Section;
        }
        finally
        {
            _loading = false;
        }

        if (CurrentButtonsPage is { } page && page.Profile.Layers.Count > 0)
        {
            page.SelectedLayer = page.Profile.Layers[Math.Clamp(view.LayerIndex, 0, page.Profile.Layers.Count - 1)];
        }

        Library.Tab = view.Tab;
        ShowSection();
        if (view.Section != Section.Buttons)
        {
            return;
        }

        if (view.MacroIndex >= 0 && view.MacroIndex < Editor.Macros.Count)
        {
            EditMacro(Editor.Macros[view.MacroIndex]);
        }
        else if (view.Button is { } button)
        {
            OpenButton(button);
        }
    }

    /// <summary>Recria tudo a partir de um documento (abrir, desfazer, importar).</summary>
    private void LoadEditor(ConfigDocument document)
    {
        _loading = true;
        try
        {
            string? selectedName = SelectedProfile?.Name;
            foreach (ButtonsPageViewModel page in _buttonPages.Values)
            {
                page.Detach();
            }

            _buttonPages.Clear();
            _macroEditor?.StopRecordingIfNeeded();
            _macroEditor = null;
            _macroReturnPage = null;
            Editor.Load(document);
            if (_host.ConfigMessages.Any(m => m.Contains("botão esquerdo está remapeado", StringComparison.Ordinal)))
            {
                Editor.MarkLeftButtonConfirmed();
            }

            Library.ReloadMacros();
            RefreshMiceInUse();
            SelectedProfile = Editor.Profiles.FirstOrDefault(p => p.Name == selectedName) ?? Editor.Profiles.FirstOrDefault();
        }
        finally
        {
            _loading = false;
        }

        ShowSection();
    }

    /// <summary>Importação da configuração inteira (Opções): carrega, aplica e entra no histórico.</summary>
    private void LoadEditorAsChange(ConfigDocument document)
    {
        Commit();
        LoadEditor(document);
        Commit();
        MessageText = Problems.Count == 0 ? "Configuração importada e aplicada. Ctrl+Z desfaz." : "Configuração importada, mas tem problemas (veja abaixo).";
    }

    /// <summary>Importação de um perfil (Gerenciar perfis): igual, e escolhe o perfil novo.</summary>
    private void LoadImportedProfile(ConfigDocument document, string profileName)
    {
        Commit();
        LoadEditor(document);
        _loading = true;
        SelectedProfile = Editor.Profiles.FirstOrDefault(p => p.Name == profileName) ?? SelectedProfile;
        _loading = false;
        Commit();
        ShowSection();
    }

    private void OnProfilesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_loading || e.Action == NotifyCollectionChangedAction.Move)
        {
            return;
        }

        foreach (ProfileViewModel removed in e.OldItems?.OfType<ProfileViewModel>() ?? [])
        {
            if (_buttonPages.Remove(removed, out ButtonsPageViewModel? page))
            {
                page.Detach();
            }
        }

        if (SelectedProfile is not null && !Editor.Profiles.Contains(SelectedProfile))
        {
            SelectedProfile = Editor.Profiles.FirstOrDefault();
        }
    }

    /// <summary>
    /// O config.json foi relido do disco por fora desta janela (ex.: "Recarregar config" no
    /// Diagnóstico, depois de editar o arquivo à mão). A tela passa a mostrar o arquivo; o estado
    /// anterior fica no histórico (Desfazer volta para ele).
    /// </summary>
    private void OnConfigurationReloaded()
    {
        if (_saving)
        {
            return; // a recarga é a do próprio aplicar
        }

        Commit();
        ConfigDocument document = _host.CloneCurrentDocument();
        string json = ConfigSerializer.Serialize(document);
        if (json == _snapshot)
        {
            return;
        }

        ViewState view = CaptureView();
        _undo.AddLast(_snapshot);
        _snapshot = json;
        _redo.Clear();
        Problems.Clear();
        LoadEditor(document);
        RestoreView(view);
        MessageText = "Configuração recarregada do arquivo. Ctrl+Z volta para a anterior.";
        UndoCommand.NotifyCanExecuteChanged();
        RedoCommand.NotifyCanExecuteChanged();
    }

    // ===================== Detectar botão =====================

    /// <summary>"Detectar botão": o próximo botão apertado no mouse abre os detalhes dele.</summary>
    [RelayCommand]
    private void ToggleDetection()
    {
        if (IsDetecting)
        {
            StopDetection();
            MessageText = "";
            return;
        }

        // Descarta o que já estava na fila: só vale o que for apertado DEPOIS do clique em "Detectar".
        while (_host.Diagnostics.TryRead(out _))
        {
        }

        IsDetecting = true;
        MessageText = "Aperte o botão do mouse que você quer configurar (ou gire a roda)…";
        _detectTimer.Start();
    }

    private void PollDetection()
    {
        while (_host.Diagnostics.TryRead(out MouseEventRecord record))
        {
            if (record.IsOwnInjection || record.Transition == MouseTransition.Up || record.Button == MouseButton.None)
            {
                continue;
            }

            StopDetection();
            MessageText = $"Detectado: {Labels.ButtonName(record.Button)}.";
            OpenButton(record.Button);
            return;
        }
    }

    private void StopDetection()
    {
        _detectTimer.Stop();
        IsDetecting = false;
    }

    // ===================== Fechar =====================

    /// <summary>A janela vai fechar. Falso = cancelar o fechamento (há mudança com problema não aplicada).</summary>
    public bool ConfirmClose()
    {
        _macroEditor?.StopRecordingIfNeeded();
        Commit();
        if (Problems.Count == 0)
        {
            return true;
        }

        return _dialogs.Confirm(
            $"A última mudança tem um problema e NÃO foi aplicada:\n\n{Problems[0]}\n\nFechar mesmo assim? Essa mudança será perdida (o app continua com a configuração anterior).",
            "MouseNonware: mudança não aplicada");
    }

    /// <summary>
    /// A janela apareceu. Enquanto ela está aberta o Raw Input fica ligado, para a tela saber qual
    /// mouse está em uso e quais estão ligados (custa pouco; fechada, só liga se algum cartão tiver aparelho).
    /// </summary>
    public void Start()
    {
        _statusTimer.Start();
        _rawMouseLease ??= _host.UseRawMouse();
    }

    public void Dispose()
    {
        _statusTimer.Stop();
        _applyTimer.Stop();
        StopDetection();
        _macroEditor?.StopRecordingIfNeeded();
        foreach (ButtonsPageViewModel page in _buttonPages.Values)
        {
            page.Detach();
        }

        _rawMouseLease?.Dispose();
        _rawMouseLease = null;
        Editor.Tracker.Changed -= OnEditorChanged;
        _host.StateChanged -= OnHostStateChanged;
        _host.ConfigurationReloaded -= OnConfigurationReloaded;
    }
}
