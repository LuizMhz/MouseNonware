using System.Drawing;
using System.Windows;
using System.Windows.Controls;
using CommunityToolkit.Mvvm.Input;
using H.NotifyIcon;
using MouseNonware.Engine.Profiles;
using MouseNonware.Input;

namespace MouseNonware.App.Services;

/// <summary>
/// Ícone perto do relógio (a "área de notificação" do Windows; "tray" em inglês) com menu:
/// abrir, pausar, escolher perfil, diagnóstico e sair. É por ele que se usa o app em segundo plano.
/// </summary>
/// <remarks>
/// <para>O ícone muda com o estado: azul = ativo, cinza com pausa laranja = pausado,
/// cinza com sinal vermelho = desligado (programa da lista de exclusão em foco).</para>
/// <para>O pacote H.NotifyIcon cuida do Shell_NotifyIcon (a API do Windows para esses ícones),
/// inclusive de recriar o ícone quando o Explorer reinicia.</para>
/// </remarks>
public sealed class TrayIconService : IDisposable
{
    private readonly AppHost _host;
    private readonly TaskbarIcon _icon;
    private readonly MenuItem _statusItem;
    private readonly MenuItem _pauseItem;
    private readonly MenuItem _profilesItem;
    private string? _currentIcon;

    public TrayIconService(AppHost host, Action openMain, Action openDiagnostics, Action exit)
    {
        _host = host;
        _statusItem = new MenuItem { IsEnabled = false };
        _pauseItem = new MenuItem { Command = new RelayCommand(() => _host.SetPaused(!_host.Router.IsPaused)) };
        _profilesItem = new MenuItem { Header = "Perfil" };

        var menu = new ContextMenu();
        menu.Items.Add(_statusItem);
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = "Abrir MouseNonware", FontWeight = FontWeights.SemiBold, Command = new RelayCommand(openMain) });
        menu.Items.Add(_pauseItem);
        menu.Items.Add(_profilesItem);
        menu.Items.Add(new MenuItem { Header = "Diagnóstico", Command = new RelayCommand(openDiagnostics) });
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = "Sair", Command = new RelayCommand(exit) });
        menu.Opened += (_, _) => RefreshMenu();

        _icon = new TaskbarIcon
        {
            ContextMenu = menu,
            NoLeftClickDelay = true,
            LeftClickCommand = new RelayCommand(openMain),
        };

        // Importante: ForceCreate liga o "Modo de eficiência" por padrão, que baixa a prioridade
        // do processo inteiro. Para um app que precisa responder ao mouse na hora, deixamos desligado.
        _icon.ForceCreate(enablesEfficiencyMode: false);
        _host.StateChanged += OnStateChanged;
        Refresh();
    }

    /// <summary>Balão do Windows saindo do ícone (ex.: "continuo rodando aqui").</summary>
    public void ShowNotice(string title, string message) => _icon.ShowNotification(title, message);

    private void OnStateChanged() => _icon.Dispatcher.BeginInvoke(Refresh);

    /// <summary>Troca ícone e dica conforme o estado.</summary>
    private void Refresh()
    {
        ProfileResolution? resolution = _host.CurrentResolution;
        bool excluded = resolution?.Kind == ProfileResolutionKind.Excluded;
        bool paused = _host.Router.IsPaused;
        string state = _host.IsRecording ? "gravando macro" : excluded ? "desligado" : paused ? "pausado" : "ativo";
        string iconName = excluded ? "tray-off" : paused || _host.IsRecording ? "tray-paused" : "tray-active";
        if (iconName != _currentIcon)
        {
            _icon.Icon = LoadIcon(iconName);
            _currentIcon = iconName;
        }

        string detail = excluded
            ? $"{resolution!.MatchedEntry} está na lista de exclusão"
            : $"{_host.Router.ActiveProfile.Name} › {_host.Router.ActiveProfile.Layers[_host.Router.ActiveLayerIndex].Name}";
        string tip = $"MouseNonware: {state}\n{detail}";
        _icon.ToolTipText = tip.Length > 127 ? tip[..127] : tip; // limite do Windows para a dica
    }

    /// <summary>O menu é montado na hora de abrir: mostra sempre o estado e os perfis atuais.</summary>
    private void RefreshMenu()
    {
        Refresh();
        ProfileResolution? resolution = _host.CurrentResolution;
        _statusItem.Header = _host.Router.IsPaused ? "Pausado" : resolution?.Kind == ProfileResolutionKind.Excluded ? "Desligado (programa excluído)" : "Ativo";
        _pauseItem.Header = _host.Router.IsPaused ? "Retomar remapeamentos" : "Pausar remapeamentos";
        _pauseItem.InputGestureText = _host.Hook.HotkeyText ?? "";

        _profilesItem.Items.Clear();
        string? forced = _host.ProfileOverride;
        _profilesItem.Items.Add(new MenuItem
        {
            Header = "Automático (pelo programa em foco)",
            IsCheckable = true,
            IsChecked = forced is null,
            Command = new RelayCommand(() => _host.SetProfileOverride(null)),
        });
        _profilesItem.Items.Add(new Separator());
        foreach (CompiledProfile profile in _host.Profiles)
        {
            string name = profile.Name;
            _profilesItem.Items.Add(new MenuItem
            {
                Header = name,
                IsCheckable = true,
                IsChecked = string.Equals(forced, name, StringComparison.OrdinalIgnoreCase),
                Command = new RelayCommand(() => _host.SetProfileOverride(name)),
                ToolTip = "Usa este perfil em qualquer programa até você voltar ao automático (a lista de exclusão continua valendo).",
            });
        }
    }

    /// <summary>Carrega o .ico no tamanho exato dos ícones perto do relógio (16 px a 100% de escala, 24 px a 150%...).</summary>
    /// <remarks>
    /// Cria um ícone NOVO a cada troca, de propósito: quando a propriedade <c>Icon</c> muda, o
    /// H.NotifyIcon descarta (Dispose) o ícone anterior. Guardar os ícones para reaproveitar fazia o
    /// app reusar um ícone já descartado na troca seguinte (erro "Cannot access a disposed object"
    /// ao pausar/retomar). Carregar um .ico pequeno só quando o estado muda custa quase nada.
    /// </remarks>
    private static Icon LoadIcon(string name)
    {
        // Endereço completo (com o nome do assembly): funciona mesmo quando quem roda é outro .exe (testes).
        var uri = new Uri($"pack://application:,,,/MouseNonware;component/Resources/{name}.ico");
        using System.IO.Stream stream = Application.GetResourceStream(uri)!.Stream;
        int size = WindowInterop.SmallIconSize();
        return new Icon(stream, size, size);
    }

    public void Dispose()
    {
        _host.StateChanged -= OnStateChanged;
        Icon? current = _icon.Icon;
        _icon.Dispose();
        current?.Dispose(); // Dispose pode ser chamado duas vezes sem problema
    }
}
