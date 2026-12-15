using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using MouseNonware.App.ViewModels;

namespace MouseNonware.App.Controls;

/// <summary>
/// "Arrastar e soltar" para listas, como propriedades anexadas (attached properties) do XAML:
/// <list type="bullet">
/// <item><c>DragReorder.MoveCommand</c> numa ListBox: arrastar um item muda a posição dele.</item>
/// <item><c>DragReorder.InsertCommand</c> numa ListBox: aceita blocos novos soltos nela.</item>
/// <item><c>DragReorder.Payload</c> num elemento qualquer (ex.: bloco da paleta): ele pode ser arrastado.</item>
/// </list>
/// </summary>
/// <remarks>
/// Uma propriedade anexada é um jeito de "acrescentar" comportamento a controles que já existem sem
/// criar subclasses. O ViewModel só recebe o pedido final (de onde para onde), sem saber de mouse.
/// </remarks>
public static class DragReorder
{
    private const string ReorderFormat = "MouseNonware.Reorder";
    private const string PayloadFormat = "MouseNonware.Payload";

    public static readonly DependencyProperty MoveCommandProperty = DependencyProperty.RegisterAttached(
        "MoveCommand", typeof(ICommand), typeof(DragReorder), new PropertyMetadata(null, OnListCommandChanged));

    public static readonly DependencyProperty InsertCommandProperty = DependencyProperty.RegisterAttached(
        "InsertCommand", typeof(ICommand), typeof(DragReorder), new PropertyMetadata(null, OnListCommandChanged));

    public static readonly DependencyProperty PayloadProperty = DependencyProperty.RegisterAttached(
        "Payload", typeof(object), typeof(DragReorder), new PropertyMetadata(null, OnPayloadChanged));

    private static readonly DependencyProperty IsAttachedProperty = DependencyProperty.RegisterAttached(
        "IsAttached", typeof(bool), typeof(DragReorder));

    private static Point s_start;
    private static int s_dragIndex = -1;
    private static UIElement? s_dragSource;
    private static InsertionAdorner? s_adorner;

    public static ICommand? GetMoveCommand(DependencyObject d) => (ICommand?)d.GetValue(MoveCommandProperty);

    public static void SetMoveCommand(DependencyObject d, ICommand? value) => d.SetValue(MoveCommandProperty, value);

    public static ICommand? GetInsertCommand(DependencyObject d) => (ICommand?)d.GetValue(InsertCommandProperty);

    public static void SetInsertCommand(DependencyObject d, ICommand? value) => d.SetValue(InsertCommandProperty, value);

    public static object? GetPayload(DependencyObject d) => d.GetValue(PayloadProperty);

    public static void SetPayload(DependencyObject d, object? value) => d.SetValue(PayloadProperty, value);

    private static void OnListCommandChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ListBox list || (bool)list.GetValue(IsAttachedProperty))
        {
            return;
        }

        list.SetValue(IsAttachedProperty, true);
        list.AllowDrop = true;
        list.PreviewMouseLeftButtonDown += OnListMouseDown;
        list.PreviewMouseMove += OnListMouseMove;
        list.DragOver += OnDragOver;
        list.DragLeave += (_, _) => RemoveAdorner();
        list.Drop += OnDrop;
    }

    private static void OnPayloadChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement element || (bool)element.GetValue(IsAttachedProperty))
        {
            return;
        }

        element.SetValue(IsAttachedProperty, true);
        element.PreviewMouseLeftButtonDown += (s, args) =>
        {
            s_start = args.GetPosition(null);
            s_dragSource = (UIElement)s!;
        };
        element.PreviewMouseMove += (s, args) =>
        {
            if (args.LeftButton != MouseButtonState.Pressed || !ReferenceEquals(s_dragSource, s) || !MovedEnough(args.GetPosition(null)))
            {
                return;
            }

            s_dragSource = null;
            var source = (DependencyObject)s!;
            DragDrop.DoDragDrop(source, new DataObject(PayloadFormat, GetPayload(source)!), DragDropEffects.Copy);
            RemoveAdorner();
        };
    }

    private static void OnListMouseDown(object sender, MouseButtonEventArgs e)
    {
        var list = (ListBox)sender;
        s_dragIndex = -1;
        // Não começa arrasto ao clicar em algo editável dentro do item (caixa de texto, botão).
        if (GetMoveCommand(list) is null || IsInsideInteractive(e.OriginalSource as DependencyObject, list))
        {
            return;
        }

        if (ItemsControl.ContainerFromElement(list, (DependencyObject)e.OriginalSource) is ListBoxItem item)
        {
            s_dragIndex = list.ItemContainerGenerator.IndexFromContainer(item);
            s_start = e.GetPosition(null);
            s_dragSource = list;
        }
    }

    private static void OnListMouseMove(object sender, MouseEventArgs e)
    {
        var list = (ListBox)sender;
        if (e.LeftButton != MouseButtonState.Pressed || s_dragIndex < 0 || !ReferenceEquals(s_dragSource, list)
            || !MovedEnough(e.GetPosition(null)))
        {
            return;
        }

        int index = s_dragIndex;
        s_dragIndex = -1;
        s_dragSource = null;
        DragDrop.DoDragDrop(list, new DataObject(ReorderFormat, new ReorderData(list, index)), DragDropEffects.Move);
        RemoveAdorner();
    }

    private static void OnDragOver(object sender, DragEventArgs e)
    {
        var list = (ListBox)sender;
        bool accepted = (e.Data.GetData(ReorderFormat) is ReorderData data && ReferenceEquals(data.List, list) && GetMoveCommand(list) is not null)
            || (e.Data.GetDataPresent(PayloadFormat) && GetInsertCommand(list) is not null);
        e.Effects = accepted ? (e.Data.GetDataPresent(ReorderFormat) ? DragDropEffects.Move : DragDropEffects.Copy) : DragDropEffects.None;
        e.Handled = true;
        if (!accepted)
        {
            RemoveAdorner();
            return;
        }

        (_, double lineY) = FindInsertion(list, e);
        ShowAdorner(list, lineY);
    }

    private static void OnDrop(object sender, DragEventArgs e)
    {
        var list = (ListBox)sender;
        RemoveAdorner();
        (int index, _) = FindInsertion(list, e);
        if (e.Data.GetData(ReorderFormat) is ReorderData data && ReferenceEquals(data.List, list))
        {
            // Soltar "depois" de si mesmo: o índice final desconta o item que saiu do lugar.
            int to = index > data.Index ? index - 1 : index;
            Execute(GetMoveCommand(list), new MoveRequest(data.Index, to));
        }
        else if (e.Data.GetData(PayloadFormat) is { } payload)
        {
            Execute(GetInsertCommand(list), new InsertRequest(payload, index));
        }

        e.Handled = true;
    }

    /// <summary>Posição de inserção: antes ou depois do item sob o mouse (metade de cima / de baixo).</summary>
    private static (int Index, double LineY) FindInsertion(ListBox list, DragEventArgs e)
    {
        int count = list.Items.Count;
        for (int i = 0; i < count; i++)
        {
            if (list.ItemContainerGenerator.ContainerFromIndex(i) is not ListBoxItem item || !item.IsVisible)
            {
                continue;
            }

            Point p = e.GetPosition(item);
            if (p.Y < item.ActualHeight)
            {
                bool after = p.Y > item.ActualHeight / 2;
                double y = item.TranslatePoint(new Point(0, after ? item.ActualHeight : 0), list).Y;
                return (after ? i + 1 : i, y);
            }
        }

        if (count > 0 && list.ItemContainerGenerator.ContainerFromIndex(count - 1) is ListBoxItem last)
        {
            return (count, last.TranslatePoint(new Point(0, last.ActualHeight), list).Y);
        }

        return (count, 4);
    }

    private static void Execute(ICommand? command, object parameter)
    {
        if (command?.CanExecute(parameter) == true)
        {
            command.Execute(parameter);
        }
    }

    private static bool MovedEnough(Point now) =>
        Math.Abs(now.X - s_start.X) >= SystemParameters.MinimumHorizontalDragDistance
        || Math.Abs(now.Y - s_start.Y) >= SystemParameters.MinimumVerticalDragDistance;

    private static bool IsInsideInteractive(DependencyObject? element, ListBox stop)
    {
        while (element is not null && !ReferenceEquals(element, stop))
        {
            if (element is TextBoxBase or ButtonBase or ComboBox)
            {
                return true;
            }

            element = element is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);
        }

        return false;
    }

    private static void ShowAdorner(ListBox list, double y)
    {
        if (s_adorner is null || !ReferenceEquals(s_adorner.AdornedElement, list))
        {
            RemoveAdorner();
            if (AdornerLayer.GetAdornerLayer(list) is not { } layer)
            {
                return;
            }

            s_adorner = new InsertionAdorner(list);
            layer.Add(s_adorner);
        }

        s_adorner.LineY = y;
    }

    private static void RemoveAdorner()
    {
        if (s_adorner is not null)
        {
            AdornerLayer.GetAdornerLayer(s_adorner.AdornedElement)?.Remove(s_adorner);
            s_adorner = null;
        }
    }

    private sealed record ReorderData(ListBox List, int Index);

    /// <summary>A linha que mostra onde o item vai entrar. Um "adorner" desenha por cima do controle.</summary>
    private sealed class InsertionAdorner : Adorner
    {
        private readonly Pen _pen;
        private double _lineY;

        public InsertionAdorner(UIElement adorned)
            : base(adorned)
        {
            // A cor de destaque do tema ATIVO (lida a cada arrasto: segue a troca de tema).
            Brush brush = (adorned as FrameworkElement)?.TryFindResource("AccentBrush") as Brush ?? Brushes.DodgerBlue;
            _pen = new Pen(brush, 2);
            _pen.Freeze();
            IsHitTestVisible = false;
        }

        public double LineY
        {
            get => _lineY;
            set
            {
                _lineY = value;
                InvalidateVisual();
            }
        }

        protected override void OnRender(DrawingContext dc)
        {
            double width = ((FrameworkElement)AdornedElement).ActualWidth;
            dc.DrawLine(_pen, new Point(4, _lineY), new Point(width - 4, _lineY));
            dc.DrawEllipse(_pen.Brush, null, new Point(4, _lineY), 3, 3);
        }
    }
}
