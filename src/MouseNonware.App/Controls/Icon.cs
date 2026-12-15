using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace MouseNonware.App.Controls;

/// <summary>
/// Desenha um ícone de linha (Themes/Icons.xaml) com a cor do texto em volta.
/// </summary>
/// <remarks>
/// <para>Herda <c>TextElement.Foreground</c>: dentro de um botão, o ícone fica da mesma cor do texto do
/// botão (e muda junto no "passar o mouse" e no tema), sem precisar ligar cor por cor.</para>
/// <para>É um FrameworkElement simples que desenha em <see cref="OnRender"/>: mais leve que um Path
/// dentro de um Viewbox, o que importa no desenho por software.</para>
/// </remarks>
public sealed class Icon : FrameworkElement
{
    /// <summary>Tamanho da grade em que os ícones foram desenhados.</summary>
    private const double GridSize = 24;

    public static readonly DependencyProperty DataProperty = DependencyProperty.Register(
        nameof(Data), typeof(Geometry), typeof(Icon),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(
        typeof(Icon), new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeThicknessProperty = DependencyProperty.Register(
        nameof(StrokeThickness), typeof(double), typeof(Icon),
        new FrameworkPropertyMetadata(2.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsFilledProperty = DependencyProperty.Register(
        nameof(IsFilled), typeof(bool), typeof(Icon),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public Icon()
    {
        Width = 18;
        Height = 18;
        SnapsToDevicePixels = true;
        IsHitTestVisible = false;
        Focusable = false;
    }

    public Geometry? Data
    {
        get => (Geometry?)GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    public Brush Foreground
    {
        get => (Brush)GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    /// <summary>Espessura do traço na grade de 24 (2 = 1,5 px num ícone de 18 px).</summary>
    public double StrokeThickness
    {
        get => (double)GetValue(StrokeThicknessProperty);
        set => SetValue(StrokeThicknessProperty, value);
    }

    /// <summary>Preenche a forma além do traço (ex.: o "play").</summary>
    public bool IsFilled
    {
        get => (bool)GetValue(IsFilledProperty);
        set => SetValue(IsFilledProperty, value);
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (Data is null || ActualWidth <= 0)
        {
            return;
        }

        var pen = new Pen(Foreground, StrokeThickness)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round,
        };
        double scale = Math.Min(ActualWidth, ActualHeight) / GridSize;
        dc.PushTransform(new ScaleTransform(scale, scale));
        dc.DrawGeometry(IsFilled ? Foreground : null, pen, Data);
        dc.Pop();
    }
}
