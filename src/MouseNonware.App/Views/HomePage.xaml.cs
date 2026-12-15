using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MouseNonware.App.ViewModels;
using MouseNonware.App.ViewModels.Editor;

namespace MouseNonware.App.Views;

/// <summary>Tela inicial com os cartões dos mouses (a lógica está no HomePageViewModel).</summary>
public partial class HomePage : UserControl
{
    public HomePage() => InitializeComponent();

    /// <summary>Clicou fora da caixa do nome: termina de renomear.</summary>
    private void OnRenameLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: MouseItemViewModel { IsRenaming: true } mouse } && DataContext is HomePageViewModel page)
        {
            page.EndRenameCommand.Execute(mouse);
        }
    }
}
