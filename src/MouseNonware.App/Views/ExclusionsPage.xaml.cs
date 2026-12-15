using System.Windows.Controls;
using MouseNonware.App.ViewModels;

namespace MouseNonware.App.Views;

/// <summary>Página da lista de exclusão (a lógica está no ExclusionsPageViewModel).</summary>
public partial class ExclusionsPage : UserControl
{
    public ExclusionsPage() => InitializeComponent();

    private void OnDropDownOpened(object? sender, EventArgs e) =>
        (DataContext as ExclusionsPageViewModel)?.RefreshRunningAppsCommand.Execute(null);
}
