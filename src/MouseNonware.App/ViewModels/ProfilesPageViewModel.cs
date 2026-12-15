using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MouseNonware.App.Services;
using MouseNonware.App.ViewModels.Editor;
using MouseNonware.Storage;

namespace MouseNonware.App.ViewModels;

/// <summary>
/// "Gerenciar perfis…" (decisão 4 da Fase 5): a lista de perfis (arrastar muda a ordem; o primeiro é
/// o padrão), o nome e os programas de cada um, e duplicar, excluir, importar e exportar.
/// </summary>
public sealed partial class ProfilesPageViewModel : ObservableObject
{
    private readonly IDialogService _dialogs;
    private readonly Action<ProfileViewModel> _select;
    private readonly Action<ConfigDocument, string> _loadImported;

    /// <param name="select">Avisa a janela do perfil escolhido aqui (o menu do topo acompanha).</param>
    /// <param name="loadImported">Carrega um documento importado na tela (e aplica) e escolhe o perfil pelo nome.</param>
    public ProfilesPageViewModel(ConfigEditorViewModel editor, IDialogService dialogs, ProfileViewModel? selected,
        Action<ProfileViewModel> select, Action<ConfigDocument, string> loadImported)
    {
        Editor = editor;
        _dialogs = dialogs;
        _select = select;
        _loadImported = loadImported;
        Selected = selected ?? editor.Profiles.FirstOrDefault();
    }

    public ConfigEditorViewModel Editor { get; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DuplicateCommand), nameof(DeleteCommand), nameof(ExportCommand), nameof(AddAppCommand), nameof(BrowseAppCommand))]
    public partial ProfileViewModel? Selected { get; set; }

    [ObservableProperty]
    public partial string NewApp { get; set; } = "";

    [ObservableProperty]
    public partial string MessageText { get; set; } = "";

    public ObservableCollection<string> RunningApps { get; } = [];

    private bool HasSelection() => Selected is not null;

    partial void OnSelectedChanged(ProfileViewModel? value)
    {
        if (value is not null)
        {
            _select(value);
        }
    }

    [RelayCommand]
    private void New()
    {
        Selected = Editor.AddProfile("Novo perfil");
        MessageText = "Perfil criado. Diga em quais programas ele vale e configure os botões na tela Botões.";
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Duplicate()
    {
        if (Selected is not null)
        {
            Selected = Editor.DuplicateProfile(Selected);
        }
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Delete()
    {
        if (Selected is not { } profile)
        {
            return;
        }

        if (Editor.Profiles.Count == 1)
        {
            _dialogs.Inform("É preciso ter pelo menos um perfil (o padrão).");
            return;
        }

        string extra = profile.IsDefault ? $"\n\nEle é o padrão; \"{Editor.Profiles[1].Name}\" passará a ser o padrão." : "";
        if (!_dialogs.Confirm($"Excluir o perfil \"{profile.Name}\"?{extra}\n\nCtrl+Z desfaz."))
        {
            return;
        }

        int index = Editor.Profiles.IndexOf(profile);
        Editor.Profiles.Remove(profile);
        Selected = Editor.Profiles[Math.Min(index, Editor.Profiles.Count - 1)];
    }

    /// <summary>Perfis arrastados na lista: o que ficar em primeiro vira o padrão.</summary>
    [RelayCommand]
    private void Move(MoveRequest? request)
    {
        if (request is null || request.From == request.To || request.From < 0 || request.From >= Editor.Profiles.Count)
        {
            return;
        }

        ProfileViewModel profile = Editor.Profiles[request.From];
        Editor.Profiles.Move(request.From, Math.Clamp(request.To, 0, Editor.Profiles.Count - 1));
        Selected = profile;
        if (Editor.Profiles[0] == profile)
        {
            MessageText = $"\"{profile.Name}\" agora é o perfil padrão.";
        }
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void Export()
    {
        if (Selected is not { } profile || _dialogs.SaveJson($"{profile.Name}.mousenonware.json", $"perfil {profile.Name}") is not { } path)
        {
            return;
        }

        try
        {
            File.WriteAllText(path, ProfileTransfer.ExportProfile(Editor.ToDocument(), profile.Name.Trim(), SelectedMouseIndex));
            MessageText = $"Perfil \"{profile.Name}\" exportado (com as macros que ele usa).";
        }
        catch (Exception ex) when (ex is IOException or ConfigFormatException or InvalidOperationException)
        {
            _dialogs.Inform($"Não foi possível exportar:\n\n{ex.Message}");
        }
    }

    [RelayCommand]
    private void Import()
    {
        if (_dialogs.OpenJson("perfil") is not { } path)
        {
            return;
        }

        try
        {
            ProfileImportResult result = ProfileTransfer.ImportProfile(Editor.ToDocument(), File.ReadAllText(path), SelectedMouseIndex);
            _loadImported(result.Document, result.ProfileName);
            string notes = string.Join(" ", result.Messages);
            _dialogs.Inform($"Perfil \"{result.ProfileName}\" importado e aplicado. Ctrl+Z desfaz.{(notes.Length > 0 ? $"\n\n{notes}" : "")}");
        }
        catch (Exception ex) when (ex is IOException or ConfigFormatException)
        {
            _dialogs.Inform($"Não foi possível importar:\n\n{ex.Message}");
        }
    }

    /// <summary>Posição do mouse aberto (os perfis importados e exportados são dele).</summary>
    private int SelectedMouseIndex => Editor.SelectedMouse is { } mouse ? Math.Max(0, Editor.Mice.IndexOf(mouse)) : 0;

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void AddApp(string? app)
    {
        string name = (app ?? NewApp).Trim().Trim('"');
        if (name.Length == 0 || Selected is null)
        {
            return;
        }

        if (!Selected.Apps.Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            Selected.Apps.Add(name);
        }

        NewApp = "";
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void BrowseApp()
    {
        if (_dialogs.OpenExecutable() is { } path)
        {
            // Só o nome do .exe: continua valendo se o programa for atualizado para outra pasta.
            AddApp(Path.GetFileName(path));
        }
    }

    [RelayCommand]
    private void RemoveApp(string? app)
    {
        if (app is not null)
        {
            Selected?.Apps.Remove(app);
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
