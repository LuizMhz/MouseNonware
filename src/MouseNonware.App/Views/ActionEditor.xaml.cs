using System.Collections;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using MouseNonware.App.ViewModels.Editor;

namespace MouseNonware.App.Views;

/// <summary>Editor de uma ação. <see cref="KindChoices"/> define quais tipos aparecem.</summary>
public partial class ActionEditor : UserControl
{
    public static readonly DependencyProperty KindChoicesProperty = DependencyProperty.Register(
        nameof(KindChoices), typeof(IEnumerable), typeof(ActionEditor), new PropertyMetadata(Labels.ActionKinds));

    public ActionEditor() => InitializeComponent();

    public IEnumerable KindChoices
    {
        get => (IEnumerable)GetValue(KindChoicesProperty);
        set => SetValue(KindChoicesProperty, value);
    }

    private void OnBrowseTarget(object sender, RoutedEventArgs e)
    {
        if (DataContext is not ActionViewModel action)
        {
            return;
        }

        var dialog = new OpenFileDialog { Title = "Escolher o que abrir", Filter = "Programas (*.exe)|*.exe|Todos os arquivos (*.*)|*.*", CheckFileExists = true };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true)
        {
            action.Target = dialog.FileName;
        }
    }
}
