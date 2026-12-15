using System.Windows.Threading;
using MouseNonware.Engine.Profiles;

namespace MouseNonware.App.Services;

/// <summary>
/// Mostra o aviso de camada (toast) quando a camada muda dentro do mesmo perfil e, na Fase 6,
/// o aviso de mouse quando o app troca sozinho de cartão (opção "showMouseToast").
/// </summary>
/// <remarks>
/// <para>O hook só atualiza números; este serviço confere esses números 20 vezes por segundo
/// (Fase 3: "contador em vez de evento").</para>
/// <para>Fase 4 (consumo parado): o timer só fica ligado quando faz sentido, ou seja, quando o
/// aviso está ativado E o perfil em uso tem mais de uma camada. No caso comum (perfil de uma
/// camada só), o app não acorda nenhuma vez por segundo por causa do aviso.</para>
/// </remarks>
public sealed class LayerToastService : IDisposable
{
    private readonly AppHost _host;
    private readonly DispatcherTimer _timer;
    private CompiledProfile? _lastProfile;
    private int _lastLayer;
    private LayerToastWindow? _window;

    public LayerToastService(AppHost host)
    {
        _host = host;
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(50), DispatcherPriority.Background, (_, _) => Check(), Dispatcher.CurrentDispatcher);
        _timer.Stop();
        _host.StateChanged += OnStateChanged;
        _host.ActiveMouseChanged += OnActiveMouseChanged;
        UpdateTimer();
    }

    /// <summary>Vem da thread do Raw Input: o aviso é mostrado na thread da tela.</summary>
    private void OnActiveMouseChanged(MouseNonware.Storage.CompiledMouse? mouse) =>
        _timer.Dispatcher.BeginInvoke(() => ShowMouse(mouse));

    private void ShowMouse(MouseNonware.Storage.CompiledMouse? mouse)
    {
        if (!_host.ShowMouseToast)
        {
            return;
        }

        string text = mouse?.Name ?? $"{_host.RawMouse.ActiveDevice?.DisplayName ?? "Este mouse"} não foi adicionado: sem remapear";
        _window ??= new LayerToastWindow();
        _window.ShowMessage("Mouse", text);
    }

    /// <summary>Indica se o timer está ligado (usado na medição de consumo).</summary>
    public bool IsWatching => _timer.IsEnabled;

    private void OnStateChanged() => _timer.Dispatcher.BeginInvoke(UpdateTimer);

    private void UpdateTimer()
    {
        bool needed = _host.ShowLayerToast && _host.Router.ActiveProfile.Layers.Length > 1;
        if (needed && !_timer.IsEnabled)
        {
            _lastProfile = _host.Router.ActiveProfile;
            _lastLayer = _host.Router.ActiveLayerIndex;
            _timer.Start();
        }
        else if (!needed && _timer.IsEnabled)
        {
            _timer.Stop();
        }
    }

    private void Check()
    {
        CompiledProfile profile = _host.Router.ActiveProfile;
        int layer = _host.Router.ActiveLayerIndex;
        if (!ReferenceEquals(profile, _lastProfile))
        {
            // Troca de programa: sem aviso (ele apareceria por cima de jogos e vídeos a cada Alt+Tab).
            _lastProfile = profile;
            _lastLayer = layer;
            UpdateTimer();
            return;
        }

        if (layer != _lastLayer)
        {
            _lastLayer = layer;
            _window ??= new LayerToastWindow();
            _window.ShowLayer(profile.Layers[layer].Name);
        }
    }

    public void Dispose()
    {
        _timer.Stop();
        _host.StateChanged -= OnStateChanged;
        _host.ActiveMouseChanged -= OnActiveMouseChanged;
        _window?.Close();
    }
}
