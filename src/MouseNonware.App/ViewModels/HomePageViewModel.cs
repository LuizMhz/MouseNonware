using System.Collections.ObjectModel;
using System.Collections.Specialized;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MouseNonware.App.Services;
using MouseNonware.App.ViewModels.Editor;
using MouseNonware.Engine.Devices;

namespace MouseNonware.App.ViewModels;

/// <summary>O cartão "+ Adicionar mouse", que fica depois dos outros.</summary>
public sealed class AddMouseCard
{
    public static AddMouseCard Instance { get; } = new();

    private AddMouseCard()
    {
    }
}

/// <summary>
/// Tela inicial (Fase 6): um cartão para cada mouse adicionado, e o "+ Adicionar mouse".
/// Sem nenhum cartão, nada é remapeado (decisão "não adicionado = sem remapear").
/// </summary>
public sealed partial class HomePageViewModel : ObservableObject
{
    private readonly IDialogService _dialogs;
    private readonly Func<MouseDevice?> _activeDevice;
    private readonly Action<MouseItemViewModel> _open;
    private readonly Action<MouseItemViewModel?> _pickModel;

    /// <param name="activeDevice">O aparelho que se mexeu por último (Raw Input), ou nulo.</param>
    /// <param name="open">Abre o cartão (tela Botões daquele mouse).</param>
    /// <param name="pickModel">Abre "Adicionar mouse" (nulo) ou "Trocar modelo" de um cartão.</param>
    public HomePageViewModel(ConfigEditorViewModel editor, IDialogService dialogs, Func<MouseDevice?> activeDevice,
        Action<MouseItemViewModel> open, Action<MouseItemViewModel?> pickModel)
    {
        Editor = editor;
        _dialogs = dialogs;
        _activeDevice = activeDevice;
        _open = open;
        _pickModel = pickModel;
        editor.Mice.CollectionChanged += OnMiceChanged;
        RebuildCards();
    }

    public ConfigEditorViewModel Editor { get; }

    /// <summary>Os cartões dos mouses e, no fim, o "+ Adicionar mouse".</summary>
    public ObservableCollection<object> Cards { get; } = [];

    /// <summary>Nenhum mouse adicionado: a tela mostra só o convite para adicionar.</summary>
    public bool IsEmpty => Editor.Mice.Count == 0;

    private void OnMiceChanged(object? sender, NotifyCollectionChangedEventArgs e) => RebuildCards();

    private void RebuildCards()
    {
        Cards.Clear();
        foreach (MouseItemViewModel mouse in Editor.Mice)
        {
            Cards.Add(mouse);
        }

        Cards.Add(AddMouseCard.Instance);
        OnPropertyChanged(nameof(IsEmpty));
    }

    [ObservableProperty]
    public partial string MessageText { get; set; } = "";

    [RelayCommand]
    private void Open(MouseItemViewModel? mouse)
    {
        if (mouse is not null)
        {
            EndRenames();
            _open(mouse);
        }
    }

    [RelayCommand]
    private void Add()
    {
        EndRenames();
        _pickModel(null);
    }

    [RelayCommand]
    private void ChangeModel(MouseItemViewModel? mouse)
    {
        if (mouse is not null)
        {
            EndRenames();
            _pickModel(mouse);
        }
    }

    [RelayCommand]
    private void Rename(MouseItemViewModel? mouse)
    {
        if (mouse is null)
        {
            return;
        }

        EndRenames();
        mouse.IsRenaming = true;
    }

    /// <summary>Fecha a edição do nome (Enter, perder o foco ou outra ação). Nome vazio volta ao do modelo.</summary>
    [RelayCommand]
    private void EndRename(MouseItemViewModel? mouse)
    {
        if (mouse is null)
        {
            return;
        }

        mouse.IsRenaming = false;
        if (string.IsNullOrWhiteSpace(mouse.Name))
        {
            mouse.Name = ConfigEditorViewModel.UniqueName(mouse.ModelText, Editor.Mice.Where(m => m != mouse).Select(m => m.Name));
        }
    }

    private void EndRenames()
    {
        foreach (MouseItemViewModel mouse in Editor.Mice.Where(m => m.IsRenaming))
        {
            EndRename(mouse);
        }
    }

    /// <summary>Liga ao cartão o aparelho que se mexeu por último (ele sai do cartão em que estava).</summary>
    [RelayCommand]
    private void LinkActive(MouseItemViewModel? mouse)
    {
        if (mouse is null)
        {
            return;
        }

        if (_activeDevice() is not { } device)
        {
            MessageText = "Mexa o mouse que você quer ligar e tente de novo (o app ainda não viu nenhum mouse se mexer).";
            return;
        }

        if (mouse.Devices.Any(d => string.Equals(d.Key, device.Key, StringComparison.OrdinalIgnoreCase)))
        {
            MessageText = $"\"{device.DisplayName}\" já está ligado a \"{mouse.Name}\".";
            return;
        }

        MouseItemViewModel? previous = Editor.Mice.FirstOrDefault(m => m.Devices.Any(d => string.Equals(d.Key, device.Key, StringComparison.OrdinalIgnoreCase)));
        Editor.LinkDevice(mouse, device);
        MessageText = previous is null
            ? $"\"{device.DisplayName}\" agora usa \"{mouse.Name}\"."
            : $"\"{device.DisplayName}\" saiu de \"{previous.Name}\" e agora usa \"{mouse.Name}\".";
    }

    /// <summary>Tira os aparelhos do cartão: ele volta a valer para "qualquer mouse".</summary>
    [RelayCommand]
    private void Unlink(MouseItemViewModel? mouse)
    {
        if (mouse is null || mouse.Devices.Count == 0)
        {
            return;
        }

        mouse.Devices.Clear();
        MessageText = $"\"{mouse.Name}\" não tem mais aparelho ligado.";
    }

    [RelayCommand]
    private void Remove(MouseItemViewModel? mouse)
    {
        if (mouse is null)
        {
            return;
        }

        int profiles = Editor.ProfilesOf(mouse).Count;
        string what = profiles == 1 ? "o perfil dele" : $"os {profiles} perfis dele";
        if (!_dialogs.Confirm($"Remover \"{mouse.Name}\" e {what}?\n\nAs macros continuam na biblioteca. Desfazer (Ctrl+Z) traz o cartão de volta.", "Remover mouse"))
        {
            return;
        }

        Editor.RemoveMouse(mouse);
        MessageText = Editor.Mice.Count == 0
            ? "Nenhum mouse adicionado: nada é remapeado até você adicionar um."
            : $"\"{mouse.Name}\" removido.";
    }
}
