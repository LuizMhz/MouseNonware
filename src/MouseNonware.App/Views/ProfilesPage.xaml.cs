using System.Windows.Controls;
using MouseNonware.App.ViewModels;

namespace MouseNonware.App.Views;

/// <summary>"Gerenciar perfis…" (a lógica está no ProfilesPageViewModel).</summary>
public partial class ProfilesPage : UserControl
{
    public ProfilesPage() => InitializeComponent();

    private void OnDropDownOpened(object? sender, EventArgs e) =>
        (DataContext as ProfilesPageViewModel)?.RefreshRunningAppsCommand.Execute(null);
}
