using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MouseNonware.App.Services;
using MouseNonware.App.ViewModels.Editor;

namespace MouseNonware.App.ViewModels;

/// <summary>Página da lista de exclusão: programas em que o app se desliga por completo.</summary>
public sealed partial class ExclusionsPageViewModel(ConfigEditorViewModel editor, IDialogService dialogs) : ObservableObject
{
    public ConfigEditorViewModel Editor { get; } = editor;

    public ObservableCollection<string> RunningApps { get; } = [];

    [ObservableProperty]
    public partial string NewApp { get; set; } = "";

    [RelayCommand]
    private void Add(string? app)
    {
        string name = (app ?? NewApp).Trim().Trim('"');
        if (name.Length > 0 && !Editor.ExcludedApps.Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            Editor.ExcludedApps.Add(name);
        }

        NewApp = "";
    }

    [RelayCommand]
    private void Browse()
    {
        if (dialogs.OpenExecutable() is { } path)
        {
            Add(System.IO.Path.GetFileName(path));
        }
    }

    [RelayCommand]
    private void Remove(string? app)
    {
        if (app is not null)
        {
            Editor.ExcludedApps.Remove(app);
        }
    }

    [RelayCommand]
    private void RefreshRunningApps()
    {
        RunningApps.Clear();
        foreach (string app in Services.RunningApps.List())
        {
            RunningApps.Add(app);
        }
    }
}
