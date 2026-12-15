using System.Diagnostics;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MouseNonware.App.Services;
using MouseNonware.App.ViewModels.Editor;
using MouseNonware.Storage;

namespace MouseNonware.App.ViewModels;

/// <summary>Um tema na seção Aparência: nome, descrição e três cores para a miniatura (fixas, de propósito).</summary>
public sealed record ThemeChoice(AppTheme Theme, string Title, string Description, string Window, string Panel, string Accent);

/// <summary>Página de opções: iniciar com o Windows, atalho de emergência, aviso de camada, arquivos.</summary>
/// <remarks>
/// "Iniciar com o Windows" NÃO faz parte do config.json: quem guarda isso é o próprio Windows
/// (registro ou Agendador de Tarefas). Por isso essa opção não entra no Desfazer.
/// </remarks>
public sealed partial class OptionsPageViewModel : ObservableObject
{
    private readonly StartupRegistration _startup;
    private readonly PreferencesService _preferences;
    private readonly IDialogService _dialogs;
    private readonly Action<ConfigDocument> _loadIntoEditor;
    private StartupStatus? _status;
    private bool _applying;

    public OptionsPageViewModel(ConfigEditorViewModel editor, StartupRegistration startup, PreferencesService preferences,
        IDialogService dialogs, Action<ConfigDocument> loadIntoEditor, UpdateCoordinator? updates = null)
    {
        Editor = editor;
        Updates = updates;
        _startup = startup;
        _preferences = preferences;
        _dialogs = dialogs;
        _loadIntoEditor = loadIntoEditor;
        _ = RefreshStartupAsync();
    }

    public ConfigEditorViewModel Editor { get; }

    // ===================== Atualizações e Sobre (Fase 7) =====================

    /// <summary>Nulo nos testes; no app, sempre existe (mesmo quando não pode atualizar, para dizer o motivo).</summary>
    public UpdateCoordinator? Updates { get; }

    public bool AutoUpdate
    {
        get => _preferences.AutoUpdate;
        set
        {
            _preferences.SetAutoUpdate(value);
            OnPropertyChanged();
        }
    }

    public bool CanCheckUpdates => Updates?.CanUpdate == true;

    public string RepositoryUrl => UpdateKeys.RepositoryPage.ToString();

    /// <summary>"Atualizado para 0.7.1 em 15/12: notas…" (a última atualização instalada).</summary>
    public string LastUpdateText => Updates?.LastUpdate is { } last
        ? $"Última atualização: {last.Version}, em {last.InstalledAt:dd/MM/yyyy}." + (last.Notes.Length > 0 ? $"\n{last.Notes}" : "")
        : "";

    [RelayCommand]
    private async Task CheckUpdatesAsync()
    {
        if (Updates is not null)
        {
            await Updates.CheckAsync(userAsked: true);
        }
    }

    [RelayCommand]
    private void OpenRepository() => Process.Start(new ProcessStartInfo { FileName = RepositoryUrl, UseShellExecute = true });

    public string Version { get; } = typeof(App).Assembly.GetName().Version?.ToString(3) ?? "?";

    public string ElevationText { get; } = AppHost.IsElevated
        ? "Rodando como administrador: alcança também janelas de administrador."
        : "Rodando sem administrador: não remapeia dentro de janelas abertas como administrador (UIPI).";

    public string ConfigFolder => AppPaths.Root;

    // "Ao fechar a janela": vale na hora (preferences.json), como o iniciar com o Windows.
    // Três propriedades bool porque cada RadioButton liga num bool; o valor de verdade é um só.

    public bool IsCloseAsk
    {
        get => _preferences.CloseAction == CloseAction.Ask;
        set => SetCloseAction(value, CloseAction.Ask);
    }

    public bool IsCloseToBackground
    {
        get => _preferences.CloseAction == CloseAction.RunInBackground;
        set => SetCloseAction(value, CloseAction.RunInBackground);
    }

    public bool IsCloseExit
    {
        get => _preferences.CloseAction == CloseAction.Exit;
        set => SetCloseAction(value, CloseAction.Exit);
    }

    private void SetCloseAction(bool selected, CloseAction action)
    {
        if (!selected)
        {
            return;
        }

        _preferences.SetCloseAction(action);
        OnPropertyChanged(nameof(IsCloseAsk));
        OnPropertyChanged(nameof(IsCloseToBackground));
        OnPropertyChanged(nameof(IsCloseExit));
    }

    /// <summary>Os três temas, como cartões na seção Aparência.</summary>
    public IReadOnlyList<ThemeChoice> Themes { get; } =
    [
        new(AppTheme.Estudio, "Estúdio", "Preto, ciano e títulos em maiúsculas. Mais técnico, com cantos retos.", "#0B0C0D", "#16181A", "#33D1E0"),
        new(AppTheme.Grafite, "Grafite", "Cinza-grafite e azul. Sóbrio, parecido com o Windows.", "#121316", "#1E2026", "#4D86F0"),
        new(AppTheme.Aurora, "Aurora", "Violeta escuro com degradê. Mais suave, cantos bem arredondados.", "#0F0E1A", "#1B1930", "#8B7BFF"),
    ];

    /// <summary>Tema em uso. Trocar redesenha a janela na hora e guarda no preferences.json.</summary>
    public ThemeChoice SelectedTheme
    {
        get => Themes.First(t => t.Theme == _preferences.Theme);
        set
        {
            if (value is null || value.Theme == _preferences.Theme)
            {
                return;
            }

            ThemeService.Apply(value.Theme);
            _preferences.SetTheme(value.Theme);
            OnPropertyChanged();
        }
    }

    /// <summary>Modo escolhido na tela (aplicado na hora).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStartupOff), nameof(IsStartupRegistry), nameof(IsStartupTask), nameof(CanReapplyStartup))]
    public partial StartupMode StartupMode { get; set; }

    [ObservableProperty]
    public partial bool IsStartupBusy { get; set; } = true;

    [ObservableProperty]
    public partial string StartupStatusText { get; set; } = "Verificando…";

    public bool IsStartupOff
    {
        get => StartupMode == StartupMode.Off;
        set
        {
            if (value)
            {
                _ = ApplyStartupAsync(StartupMode.Off);
            }
        }
    }

    public bool IsStartupRegistry
    {
        get => StartupMode == StartupMode.Registry;
        set
        {
            if (value)
            {
                _ = ApplyStartupAsync(StartupMode.Registry);
            }
        }
    }

    public bool IsStartupTask
    {
        get => StartupMode == StartupMode.ScheduledTask;
        set
        {
            if (value)
            {
                _ = ApplyStartupAsync(StartupMode.ScheduledTask);
            }
        }
    }

    /// <summary>Mostra o botão "Registrar de novo" (só quando o app está configurado para iniciar).</summary>
    public bool CanReapplyStartup => StartupMode != StartupMode.Off;

    /// <summary>
    /// Refaz o modo atual. Clicar no botão de opção que já está marcado não faz nada, então este botão
    /// é o jeito de reativar (depois de desativar no Gerenciador de Tarefas) ou de atualizar o caminho
    /// (depois de mudar o programa de pasta).
    /// </summary>
    [RelayCommand]
    private Task ReapplyStartup() => ApplyStartupAsync(StartupMode);

    private async Task RefreshStartupAsync()
    {
        IsStartupBusy = true;
        try
        {
            // Consultar o Agendador abre o schtasks.exe: fora da thread da interface.
            _status = await Task.Run(_startup.GetStatus);
            StartupMode = _status.Mode;
            // Mesmo sem mudança (ex.: UAC recusado), os botões de opção voltam a mostrar o estado real.
            OnPropertyChanged(nameof(IsStartupOff));
            OnPropertyChanged(nameof(IsStartupRegistry));
            OnPropertyChanged(nameof(IsStartupTask));
            StartupStatusText = _status.Mode switch
            {
                StartupMode.Registry when _status.RegistryDisabledByUser =>
                    "Registrado, mas DESATIVADO no Gerenciador de Tarefas (aba Inicializar). Clique em \"Registrar de novo\" para reativar.",
                StartupMode.Registry when !string.Equals(_status.RegistryCommand, _startup.RunCommand, StringComparison.OrdinalIgnoreCase) =>
                    "Registrado para outra pasta do programa. Clique em \"Registrar de novo\" para corrigir.",
                StartupMode.Registry => "Inicia ao entrar no Windows, em segundo plano.",
                StartupMode.ScheduledTask => "Tarefa Agendada \"MouseNonware\": inicia como administrador ao entrar no Windows. Se mudar o programa de pasta, clique em \"Registrar de novo\".",
                _ => "Não inicia sozinho.",
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            StartupStatusText = $"Não foi possível ler o estado: {ex.Message}";
        }
        finally
        {
            IsStartupBusy = false;
        }
    }

    private async Task ApplyStartupAsync(StartupMode mode)
    {
        if (_applying || _status is null || (mode == _status.Mode && mode == StartupMode.Off))
        {
            return;
        }

        _applying = true;
        IsStartupBusy = true;
        StartupStatusText = mode == StartupMode.ScheduledTask || _status.TaskExists
            ? "Aguardando a permissão de administrador (UAC)…"
            : "Aplicando…";
        try
        {
            StartupStatus current = _status;
            await Task.Run(() => _startup.SetMode(mode, current));
        }
        catch (OperationCanceledException)
        {
            _dialogs.Inform("Nada mudou: a permissão de administrador foi recusada.");
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            _dialogs.Inform($"Não foi possível mudar o início com o Windows:\n\n{ex.Message}");
        }
        finally
        {
            _applying = false;
            await RefreshStartupAsync();
        }
    }

    [RelayCommand]
    private void ExportConfig()
    {
        if (_dialogs.SaveJson("MouseNonware-config.json", "configuração completa") is { } path)
        {
            File.WriteAllText(path, ConfigSerializer.Serialize(Editor.ToDocument()));
            _dialogs.Inform("Configuração exportada.");
        }
    }

    [RelayCommand]
    private void ImportConfig()
    {
        if (_dialogs.OpenJson("configuração completa") is not { } path
            || !_dialogs.Confirm("Trocar TODA a configuração pela do arquivo?\n\nVale na hora. Para voltar, use Desfazer (Ctrl+Z); a configuração atual também vai para os backups."))
        {
            return;
        }

        try
        {
            _loadIntoEditor(ConfigSerializer.Deserialize(File.ReadAllText(path)));
        }
        catch (Exception ex) when (ex is ConfigFormatException or IOException)
        {
            _dialogs.Inform($"Não foi possível importar:\n\n{ex.Message}");
        }
    }

    [RelayCommand]
    private static void OpenFolder(string? which)
    {
        string folder = which switch
        {
            "logs" => AppPaths.LogsDirectory,
            "backups" => Path.Combine(AppPaths.Root, "backups"),
            _ => AppPaths.Root,
        };
        Directory.CreateDirectory(folder);
        Process.Start(new ProcessStartInfo { FileName = folder, UseShellExecute = true });
    }
}
