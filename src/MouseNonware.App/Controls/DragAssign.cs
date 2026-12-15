using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using MouseNonware.App.ViewModels;

namespace MouseNonware.App.Controls;

/// <summary>Algo que acende enquanto um item da biblioteca está sendo arrastado por cima.</summary>
public interface IDropHighlight
{
    bool IsDropTarget { get; set; }
}

/// <summary>
/// Arrastar um item da biblioteca até um botão (Fase 5), como propriedades anexadas:
/// <list type="bullet">
/// <item><c>DragAssign.Source="True"</c> na lista da biblioteca: os itens podem ser arrastados.</item>
/// <item><c>DragAssign.Target="{Binding}"</c> numa legenda, num botão do desenho ou nos detalhes: aceita o item.</item>
/// <item><c>DragAssign.DropCommand</c> num elemento de cima (é herdado pelos de dentro): recebe o <see cref="AssignRequest"/>.</item>
/// </list>
/// </summary>
/// <remarks>
/// Enquanto arrasta, uma "etiqueta fantasma" com o nome do item segue o mouse (um Adorner na janela)
/// e o item na lista fica a 35 %. O WPF não manda eventos de mouse durante o arrasto, só DragOver;
/// por isso a posição da etiqueta é atualizada no DragOver da janela inteira.
/// </remarks>
public static class DragAssign
{
    private const string Format = "MouseNonware.LibraryItem";

    public static readonly DependencyProperty SourceProperty = DependencyProperty.RegisterAttached(
        "Source", typeof(bool), typeof(DragAssign), new PropertyMetadata(false, OnSourceChanged));

    public static readonly DependencyProperty TargetProperty = DependencyProperty.RegisterAttached(
        "Target", typeof(object), typeof(DragAssign), new PropertyMetadata(null, OnTargetChanged));

    public static readonly DependencyProperty DropCommandProperty = DependencyProperty.RegisterAttached(
        "DropCommand", typeof(ICommand), typeof(DragAssign), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits));

    private static Point s_start;
    private static LibraryItem? s_pressed;
    private static GhostAdorner? s_ghost;

    public static bool GetSource(DependencyObject d) => (bool)d.GetValue(SourceProperty);

    public static void SetSource(DependencyObject d, bool value) => d.SetValue(SourceProperty, value);

    public static object? GetTarget(DependencyObject d) => d.GetValue(TargetProperty);

    public static void SetTarget(DependencyObject d, object? value) => d.SetValue(TargetProperty, value);

    public static ICommand? GetDropCommand(DependencyObject d) => (ICommand?)d.GetValue(DropCommandProperty);

    public static void SetDropCommand(DependencyObject d, ICommand? value) => d.SetValue(DropCommandProperty, value);

    private static void OnSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ListBox list || e.NewValue is not true)
        {
            return;
        }

        list.PreviewMouseLeftButtonDown += (_, args) =>
        {
            s_pressed = null;
            if (args.OriginalSource is DependencyObject source && !IsInsideButton(source, list)
                && ItemsControl.ContainerFromElement(list, source) is ListBoxItem { DataContext: LibraryItem item })
            {
                s_pressed = item;
                s_start = args.GetPosition(null);
            }
        };
        list.PreviewMouseMove += (_, args) =>
        {
            if (s_pressed is not { } item || args.LeftButton != MouseButtonState.Pressed)
            {
                return;
            }

            Point now = args.GetPosition(null);
            if (Math.Abs(now.X - s_start.X) < SystemParameters.MinimumHorizontalDragDistance
                && Math.Abs(now.Y - s_start.Y) < SystemParameters.MinimumVerticalDragDistance)
            {
                return;
            }

            s_pressed = null;
            RunDrag(list, item);
        };
    }

    private static void RunDrag(ListBox list, LibraryItem item)
    {
        UIElement? root = Window.GetWindow(list)?.Content as UIElement;
        bool rootAllowedDrop = root?.AllowDrop ?? false;
        item.IsDragging = true;
        if (root is not null)
        {
            // A janela inteira "aceita" o arrasto só para receber DragOver e mover a etiqueta;
            // fora dos alvos o efeito é "nenhum" (cursor de proibido).
            root.AllowDrop = true;
            root.PreviewDragOver += OnRootDragOver;
            root.DragOver += OnRootDragOverBubble;
            if (AdornerLayer.GetAdornerLayer(root) is { } layer)
            {
                s_ghost = new GhostAdorner(root, item.Title);
                layer.Add(s_ghost);
            }
        }

        try
        {
            DragDrop.DoDragDrop(list, new DataObject(Format, item), DragDropEffects.Copy);
        }
        finally
        {
            item.IsDragging = false;
            if (root is not null)
            {
                root.PreviewDragOver -= OnRootDragOver;
                root.DragOver -= OnRootDragOverBubble;
                root.AllowDrop = rootAllowedDrop;
                if (s_ghost is not null)
                {
                    AdornerLayer.GetAdornerLayer(root)?.Remove(s_ghost);
                }
            }

            s_ghost = null;
        }
    }

    private static void OnRootDragOver(object sender, DragEventArgs e) => s_ghost?.MoveTo(e.GetPosition((UIElement)sender));

    private static void OnRootDragOverBubble(object sender, DragEventArgs e)
    {
        // Chegou aqui = nenhum alvo tratou o DragOver.
        e.Effects = DragDropEffects.None;
        e.Handled = true;
    }

    private static void OnTargetChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement element || e.OldValue is not null)
        {
            return;
        }

        element.AllowDrop = true;
        element.DragEnter += (s, args) => Highlight(s, args, true);
        element.DragOver += (s, args) =>
        {
            args.Effects = args.Data.GetDataPresent(Format) ? DragDropEffects.Copy : DragDropEffects.None;
            args.Handled = true;
        };
        element.DragLeave += (s, args) => Highlight(s, args, false);
        element.Drop += (s, args) =>
        {
            Highlight(s, args, false);
            var target = (DependencyObject)s;
            if (args.Data.GetData(Format) is LibraryItem item && GetTarget(target) is { } value
                && GetDropCommand(target) is { } command)
            {
                var request = new AssignRequest(item, value);
                if (command.CanExecute(request))
                {
                    command.Execute(request);
                }
            }

            args.Handled = true;
        };
    }

    private static void Highlight(object sender, DragEventArgs e, bool on)
    {
        if (e.Data.GetDataPresent(Format) && GetTarget((DependencyObject)sender) is IDropHighlight target)
        {
            target.IsDropTarget = on;
        }
    }

    private static bool IsInsideButton(DependencyObject element, ListBox stop)
    {
        while (element is not null && !ReferenceEquals(element, stop))
        {
            if (element is ButtonBase)
            {
                return true;
            }

            element = VisualTreeHelper.GetParent(element);
        }

        return false;
    }

    /// <summary>A etiqueta com o nome do item que segue o mouse durante o arrasto.</summary>
    private sealed class GhostAdorner : Adorner
    {
        private readonly string _text;
        private Point _position = new(-1000, -1000);

        public GhostAdorner(UIElement adorned, string text)
            : base(adorned)
        {
            _text = text;
            IsHitTestVisible = false;
        }

        public void MoveTo(Point position)
        {
            _position = position;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            var element = (FrameworkElement)AdornedElement;
            Brush background = element.TryFindResource("PanelBrush") as Brush ?? Brushes.Black;
            Brush border = element.TryFindResource("AccentBrush") as Brush ?? Brushes.DodgerBlue;
            Brush foreground = element.TryFindResource("TextBrush") as Brush ?? Brushes.White;
            var typeface = new Typeface(TextElement.GetFontFamily(element), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
            var text = new FormattedText(_text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, 13, foreground,
                VisualTreeHelper.GetDpi(this).PixelsPerDip)
            {
                MaxTextWidth = 260,
                MaxLineCount = 1,
                Trimming = TextTrimming.CharacterEllipsis,
            };
            var box = new Rect(_position.X + 14, _position.Y + 10, text.Width + 24, text.Height + 14);
            dc.PushOpacity(0.92);
            dc.DrawRoundedRectangle(background, new Pen(border, 1.5), box, 6, 6);
            dc.DrawText(text, new Point(box.X + 12, box.Y + 7));
            dc.Pop();
        }
    }
}
