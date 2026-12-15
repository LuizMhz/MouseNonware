using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using MouseNonware.Input;

namespace MouseNonware.App;

/// <summary>
/// Aviso de camada (toast) e, na Fase 6, de troca de mouse. Uma janela só, reaproveitada: a cada troca, atualiza o texto,
/// aparece por 1,2 s e some com um fade. Não rouba o foco nem os cliques.
/// </summary>
public partial class LayerToastWindow : Window
{
    private static readonly TimeSpan VisibleFor = TimeSpan.FromMilliseconds(1200);
    private static readonly Duration FadeDuration = new(TimeSpan.FromMilliseconds(300));

    public LayerToastWindow()
    {
        InitializeComponent();
        // Os estilos "fantasma" (sem foco, sem cliques, fora do Alt+Tab) são do Win32: camada Input.
        SourceInitialized += (_, _) => WindowInterop.MakeOverlay(new WindowInteropHelper(this).Handle);
        SizeChanged += (_, _) => PlaceAtBottomCenter();
    }

    public void ShowLayer(string layerName) => ShowMessage("Camada", layerName);

    /// <summary>Mostra "<paramref name="label"/> <paramref name="text"/>" (ex.: "Mouse  Finalmouse ULX").</summary>
    public void ShowMessage(string label, string text)
    {
        Label.Text = label;
        LayerName.Text = text;
        BeginAnimation(OpacityProperty, null); // cancela um fade em andamento
        Opacity = 1;
        if (!IsVisible)
        {
            Show();
        }

        PlaceAtBottomCenter();
        var fade = new DoubleAnimation(1, 0, FadeDuration) { BeginTime = VisibleFor };
        fade.Completed += (_, _) =>
        {
            if (Opacity == 0)
            {
                Hide();
            }
        };
        BeginAnimation(OpacityProperty, fade, HandoffBehavior.SnapshotAndReplace);
    }

    private void PlaceAtBottomCenter()
    {
        Rect area = SystemParameters.WorkArea;
        Left = area.Left + ((area.Width - ActualWidth) / 2);
        Top = area.Bottom - ActualHeight - 60;
    }
}
