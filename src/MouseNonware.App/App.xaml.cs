using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using MouseNonware.App.Services;
using MouseNonware.App.ViewModels;
using MouseNonware.Input;
using MouseNonware.Storage;
using Serilog;

namespace MouseNonware.App;

/// <summary>
/// Ponto de entrada e ciclo de vida do app.
/// </summary>
/// <remarks>
/// <para>Fase 4: o app roda em <b>segundo plano</b>, com um ícone perto do relógio (a "área de
/// notificação" do Windows; em inglês, "tray", daí os nomes TrayIconService e --tray). Fechar a
/// janela pode deixá-lo em segundo plano ou encerrá-lo (o usuário escolhe na primeira vez).</para>
/// <para>As janelas são criadas ao abrir e destruídas ao fechar, para não ocupar memória enquanto
/// o app está em segundo plano.</para>
/// <para>Argumento <c>--tray</c>: usado ao iniciar com o Windows; abre direto em segundo plano, sem a janela.</para>
/// <para>Fase 7: <c>--wait-pid N</c> e <c>--updated</c> são usados pelo próprio app ao reiniciar depois
/// de se atualizar (espera a cópia antiga fechar; depois avisa "Atualizado para…").</para>
/// </remarks>
public partial class App : Application
{
    private SingleInstance? _instance;
    private AppHost? _host;
    private TrayIconService? _tray;
    private LayerToastService? _toast;
    private StartupRegistration? _startup;
    private readonly IDialogService _dialogs = new WpfDialogService();
    private MainWindow? _mainWindow;
    private DiagnosticsWindow? _diagnosticsWindow;
    private PreferencesService? _preferences;
    private UpdateCoordinator? _updates;
    private bool _exiting;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Desenho por software (CPU) em vez de DirectX (placa de vídeo).
        // Medido na Fase 4: a janela aberta ocupa ~30 MB a menos (o DirectX reserva memória para
        // texturas e não devolve). A interface é simples (sem animações pesadas), então o custo
        // na CPU ao desenhar é desprezível; parado, o consumo é o mesmo.
        RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;

        bool startInTray = e.Args.Any(a => string.Equals(a, StartupRegistration.TrayArgument, StringComparison.OrdinalIgnoreCase));
        bool justUpdated = e.Args.Contains(UpdatedArgument, StringComparer.OrdinalIgnoreCase);
        WaitForPreviousCopy(e.Args);

        // Instância única. Abrir de novo (pelo atalho) mostra a janela da cópia que já está rodando.
        _instance = SingleInstance.TryAcquire(() => Dispatcher.BeginInvoke(ShowMainWindow), notifyExisting: !startInTray && !justUpdated);
        if (_instance is null)
        {
            Shutdown();
            return;
        }

        AppPaths.EnsureCreated();
        ConfigureLogging();
        Log.Information("MouseNonware {Version} iniciando{Tray}{Admin}", typeof(App).Assembly.GetName().Version,
            startInTray ? " (em segundo plano)" : "", AppHost.IsElevated ? " como administrador" : "");

        try
        {
            _host = AppHost.Start(Log.Logger, ConfirmLeftButton);
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "Falha ao iniciar");
            MessageBox.Show($"Não foi possível iniciar o MouseNonware:\n\n{ex.Message}", "MouseNonware",
                MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        _preferences = new PreferencesService(new PreferencesStore(AppPaths.PreferencesFile), Log.Logger);

        // Tema escolhido em Opções → Aparência (antes de criar qualquer janela).
        ThemeService.Apply(_preferences.Theme);
        _startup = new StartupRegistration(Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "MouseNonware.exe"));
        _tray = new TrayIconService(_host, ShowMainWindow, ShowDiagnostics, ExitApp);
        _toast = new LayerToastService(_host);
        StartUpdates(justUpdated);

        if (!startInTray)
        {
            ShowMainWindow();
        }
        else
        {
            if (_host.ConfigMessages.Any(m => m.StartsWith("Erro", StringComparison.Ordinal)))
            {
                _tray.ShowNotice("MouseNonware: configuração com erro", "Clique no ícone para abrir e ver o problema.");
            }

            // Iniciando com o Windows: libera a memória usada só para carregar o app.
            TrimMemoryLater();
        }
    }

    // ===================== Atualização automática (Fase 7) =====================

    private const string WaitPidArgument = "--wait-pid";
    private const string UpdatedArgument = "--updated";

    /// <summary>
    /// Reiniciando depois de atualizar: espera a cópia antiga fechar (ela segura a "instância única").
    /// </summary>
    private static void WaitForPreviousCopy(string[] args)
    {
        int index = Array.FindIndex(args, a => string.Equals(a, WaitPidArgument, StringComparison.OrdinalIgnoreCase));
        if (index < 0 || index + 1 >= args.Length || !int.TryParse(args[index + 1], out int pid))
        {
            return;
        }

        try
        {
            using Process previous = Process.GetProcessById(pid);
            previous.WaitForExit(TimeSpan.FromSeconds(20));
        }
        catch (ArgumentException)
        {
            // já fechou
        }
    }

    private void StartUpdates(bool justUpdated)
    {
        string? exe = Environment.ProcessPath;
        if (exe is not null)
        {
            UpdateService.CleanupLeftovers(exe, Log.Logger);
        }

        UpdateService? service = UpdateCoordinator.CreateService(Log.Logger, out string? disabledReason);
        _updates = new UpdateCoordinator(service, disabledReason, _preferences!, () => _host?.IsRecording == true,
            result => Dispatcher.BeginInvoke(() => RestartAfterUpdate(result)), AppPaths.LastUpdateFile, Log.Logger);

        if (justUpdated && _updates.LastUpdate is { } last)
        {
            string firstLine = last.Notes.Split('\n', 2)[0].Trim();
            _tray?.ShowNotice($"MouseNonware atualizado para {last.Version}", firstLine.Length > 0 ? firstLine : "Veja as novidades em Opções → Atualizações.");
        }

        if (service is not null && !justUpdated)
        {
            _ = _updates.CheckOnStartupAsync(); // em segundo plano: o app abre na hora, sem esperar a internet
        }
    }

    /// <summary>O .exe novo já está no lugar: abre a cópia nova e fecha esta.</summary>
    private void RestartAfterUpdate(UpdateCheckResult result)
    {
        string? exe = Environment.ProcessPath;
        if (exe is null || _exiting)
        {
            return;
        }

        string args = $"{WaitPidArgument} {Environment.ProcessId} {UpdatedArgument}" + (_mainWindow is null ? $" {StartupRegistration.TrayArgument}" : "");
        try
        {
            Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log.Error(ex, "A versão {Version} foi instalada, mas não deu para reiniciar; ela abre na próxima vez", result.Release?.Version.ToString(3));
            return;
        }

        if (_mainWindow is not null)
        {
            _mainWindow.SkipCloseConfirmation = true; // as mudanças já são gravadas na hora
        }

        _exiting = true;
        _mainWindow?.Close();
        _diagnosticsWindow?.Close();
        Shutdown();
    }

    /// <summary>Abre (ou traz para a frente) a janela principal.</summary>
    private void ShowMainWindow()
    {
        if (_host is null || _exiting)
        {
            return;
        }

        if (_mainWindow is not null)
        {
            if (_mainWindow.WindowState == WindowState.Minimized)
            {
                _mainWindow.WindowState = WindowState.Normal;
            }

            _mainWindow.Activate();
            return;
        }

        var viewModel = new MainViewModel(_host, _dialogs, _startup!, _preferences!, ShowDiagnostics, _updates);
        var window = new MainWindow { DataContext = viewModel };
        window.CloseGuard = () => CanCloseMainWindow(viewModel);
        window.Closed += (_, _) =>
        {
            viewModel.Dispose();
            _mainWindow = null;
            OnMainWindowClosed();
        };
        _mainWindow = window;
        MainWindow = window;
        window.Show();
        window.Activate();
        viewModel.Start();
    }

    private void OnMainWindowClosed()
    {
        if (_exiting)
        {
            return;
        }

        TrimMemoryLater();
    }

    /// <summary>
    /// X (ou Alt+F4) na janela principal: continuar em segundo plano ou encerrar?
    /// </summary>
    /// <remarks>
    /// Na primeira vez, pergunta; a resposta fica guardada em preferences.json e não é perguntada
    /// de novo (dá para mudar em Opções). Depois, ainda pergunta sobre alterações não salvas.
    /// Devolve false para a janela continuar aberta.
    /// </remarks>
    private bool CanCloseMainWindow(MainViewModel viewModel)
    {
        CloseAction action = _preferences!.CloseAction;
        if (action == CloseAction.Ask)
        {
            if (_dialogs.AskCloseAction() is not { } chosen)
            {
                return false; // Cancelar: continua com a janela aberta
            }

            action = chosen;
            _preferences.SetCloseAction(action);
            Log.Information("Ao fechar a janela: {Action} (escolhido pelo usuário)", action);
        }

        if (!viewModel.ConfirmClose())
        {
            return false;
        }

        if (action == CloseAction.Exit)
        {
            // A janela termina de fechar e, logo depois, o app encerra (como "Sair" no menu do ícone).
            _exiting = true;
            Dispatcher.BeginInvoke(() =>
            {
                _diagnosticsWindow?.Close();
                Shutdown();
            });
        }

        return true;
    }

    private void ShowDiagnostics()
    {
        if (_host is null || _exiting)
        {
            return;
        }

        if (_diagnosticsWindow is not null)
        {
            _diagnosticsWindow.Activate();
            return;
        }

        var viewModel = new DiagnosticsViewModel(_host);
        var window = new DiagnosticsWindow { DataContext = viewModel };
        window.Closed += (_, _) =>
        {
            viewModel.Dispose();
            _diagnosticsWindow = null;
            TrimMemoryLater();
        };
        _diagnosticsWindow = window;
        window.Show();
        viewModel.Start();
    }

    /// <summary>"Sair" no menu do ícone: pergunta sobre alterações não salvas e encerra.</summary>
    private void ExitApp()
    {
        if (_mainWindow is { DataContext: MainViewModel vm })
        {
            _mainWindow.Activate();
            if (!vm.ConfirmClose())
            {
                return;
            }

            _mainWindow.SkipCloseConfirmation = true;
        }

        _exiting = true;
        _mainWindow?.Close();
        _diagnosticsWindow?.Close();
        Shutdown();
    }

    /// <summary>
    /// Depois de fechar uma janela (ou de iniciar em segundo plano), devolve a memória ao Windows.
    /// </summary>
    /// <remarks>
    /// <para>1) Coleta de lixo: o GC do .NET só roda quando precisa; sem janelas abertas o app quase
    /// não aloca nada, então a memória das janelas fechadas ficaria "esquecida" por muito tempo.</para>
    /// <para>2) Aparar o working set: as páginas que só a janela usava saem da RAM (ver
    /// <see cref="ProcessMemory.TrimWorkingSet"/>). Medido: 124 MB → 26 MB depois de fechar.</para>
    /// <para>Roda com prioridade baixa, depois que tudo foi desenhado.</para>
    /// </remarks>
    private void TrimMemoryLater() => Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
    {
        if (_mainWindow is null && _diagnosticsWindow is null)
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            ProcessMemory.TrimWorkingSet(); // tira da RAM as páginas que só as janelas usavam
        }
    });

    protected override void OnExit(ExitEventArgs e)
    {
        _toast?.Dispose();
        _tray?.Dispose();
        _host?.Dispose(); // desinstala o hook ANTES de o processo terminar
        if (_host is not null)
        {
            Log.Information("MouseNonware encerrado");
        }

        Log.CloseAndFlush();
        _instance?.Dispose();
        base.OnExit(e);
    }

    private void ConfigureLogging()
    {
        // Log em arquivo rotativo: um arquivo por dia, no máximo 5 MB cada, guardando os últimos 14.
        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .WriteTo.File(
                Path.Combine(AppPaths.LogsDirectory, "mousenonware-.log"),
                rollingInterval: RollingInterval.Day,
                fileSizeLimitBytes: 5 * 1024 * 1024,
                rollOnFileSizeLimit: true,
                retainedFileCountLimit: 14,
                outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{Level:u3}] {SourceContext}: {Message:lj}{NewLine}{Exception}")
            .CreateLogger();

        // Ao sair do Windows (logoff/desligar), fecha sem perguntas: não dá para esperar respostas.
        SessionEnding += (_, _) =>
        {
            _exiting = true;
            if (_mainWindow is not null)
            {
                _mainWindow.SkipCloseConfirmation = true;
            }
        };

        // Erros não tratados vão para o log em vez de sumirem.
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            Log.Fatal(args.ExceptionObject as Exception, "Exceção não tratada");
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Log.Error(args.Exception, "Exceção em tarefa não observada");
            args.SetObserved();
        };
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error(e.Exception, "Erro na interface");
        MessageBox.Show($"Ocorreu um erro:\n\n{e.Exception.Message}\n\nDetalhes no log.", "MouseNonware",
            MessageBoxButton.OK, MessageBoxImage.Warning);
        e.Handled = true; // o app continua rodando
    }

    /// <summary>Confirmação obrigatória para remapear o botão esquerdo (ao abrir o app).</summary>
    private static bool ConfirmLeftButton() =>
        MessageBox.Show(
            "A configuração remapeia o BOTÃO ESQUERDO do mouse.\n\n" +
            "Se algo der errado, você pode ficar sem conseguir clicar. O atalho de emergência " +
            "pausa tudo.\n\nDeseja ativar essas regras?",
            "MouseNonware: confirmar botão esquerdo",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No) == MessageBoxResult.Yes;
}
