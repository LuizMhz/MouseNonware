using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace MouseNonware.App.Controls;

/// <summary>Algo da tela que acende quando o mouse passa por cima de QUALQUER uma das suas partes.</summary>
public interface IHotTrackable
{
    bool IsHot { get; set; }
}

/// <summary>
/// Propriedades anexadas usadas pelos estilos e telas: o ícone de um botão, o "acender junto"
/// (legenda e botão do desenho) e o foco automático.
/// </summary>
public static class Ui
{
    /// <summary>Ícone (geometria de Themes/Icons.xaml) mostrado antes do texto do botão.</summary>
    public static readonly DependencyProperty IconProperty = DependencyProperty.RegisterAttached(
        "Icon", typeof(Geometry), typeof(Ui), new FrameworkPropertyMetadata(null));

    /// <summary>
    /// Liga o "passar o mouse" deste elemento ao <see cref="IHotTrackable.IsHot"/> do DataContext. A
    /// legenda e a região do desenho do mesmo botão usam o mesmo objeto, então acendem juntas.
    /// </summary>
    public static readonly DependencyProperty TracksHotProperty = DependencyProperty.RegisterAttached(
        "TracksHot", typeof(bool), typeof(Ui), new PropertyMetadata(false, OnTracksHotChanged));

    /// <summary>Quando vira verdadeiro, o elemento recebe o foco do teclado (ex.: escolher o botão pelo teclado).</summary>
    public static readonly DependencyProperty FocusWhenProperty = DependencyProperty.RegisterAttached(
        "FocusWhen", typeof(bool), typeof(Ui), new PropertyMetadata(false, OnFocusWhenChanged));

    public static Geometry? GetIcon(DependencyObject d) => (Geometry?)d.GetValue(IconProperty);

    public static void SetIcon(DependencyObject d, Geometry? value) => d.SetValue(IconProperty, value);

    public static bool GetTracksHot(DependencyObject d) => (bool)d.GetValue(TracksHotProperty);

    public static void SetTracksHot(DependencyObject d, bool value) => d.SetValue(TracksHotProperty, value);

    public static bool GetFocusWhen(DependencyObject d) => (bool)d.GetValue(FocusWhenProperty);

    public static void SetFocusWhen(DependencyObject d, bool value) => d.SetValue(FocusWhenProperty, value);

    private static void OnTracksHotChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element)
        {
            return;
        }

        element.MouseEnter -= OnEnter;
        element.MouseLeave -= OnLeave;
        if (e.NewValue is true)
        {
            element.MouseEnter += OnEnter;
            element.MouseLeave += OnLeave;
        }
    }

    private static void OnEnter(object sender, MouseEventArgs e) => SetHot(sender, true);

    private static void OnLeave(object sender, MouseEventArgs e) => SetHot(sender, false);

    private static void SetHot(object sender, bool value)
    {
        if (sender is FrameworkElement { DataContext: IHotTrackable target })
        {
            target.IsHot = value;
        }
    }

    private static void OnFocusWhenChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true && d is UIElement element)
        {
            // Depois do layout: o elemento pode ter acabado de aparecer.
            element.Dispatcher.BeginInvoke(() => element.Focus(), System.Windows.Threading.DispatcherPriority.Input);
        }
    }
}
