using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using MouseNonware.Storage;

namespace MouseNonware.App.ViewModels.Editor;

/// <summary>Um perfil no editor: nome, programas e camadas.</summary>
public sealed partial class ProfileViewModel : EditorNode
{
    public ProfileViewModel(ConfigEditorViewModel editor, string name)
        : base(editor.Tracker)
    {
        Editor = editor;
        Name = name;
        TrackCollection(Apps);
        TrackCollection(Layers);
        Apps.CollectionChanged += (_, _) => OnPropertyChanged(nameof(Subtitle));
        Layers.CollectionChanged += (_, _) =>
        {
            foreach (LayerViewModel layer in Layers)
            {
                layer.NotifyPositionChanged();
            }
        };
    }

    public ConfigEditorViewModel Editor { get; }

    [ObservableProperty]
    public partial string Name { get; set; }

    /// <summary>O primeiro perfil é o padrão (vale em qualquer programa sem perfil próprio).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Subtitle))]
    public partial bool IsDefault { get; set; }

    public ObservableCollection<string> Apps { get; } = [];

    public ObservableCollection<LayerViewModel> Layers { get; } = [];

    public string Subtitle => IsDefault
        ? "Padrão: vale em qualquer programa"
        : Apps.Count == 0 ? "Sem programas (nunca é usado)" : string.Join(", ", Apps);

    protected override bool IsViewState(string? propertyName) => propertyName is nameof(IsDefault) or nameof(Subtitle);

    partial void OnNameChanged(string value) => Editor.RefreshSummaries();

    public LayerViewModel? FindLayer(string name) =>
        Layers.FirstOrDefault(l => string.Equals(l.Name.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase));

    public LayerViewModel AddLayer(string name)
    {
        var layer = new LayerViewModel(Editor, this, name);
        Layers.Add(layer);
        return layer;
    }

    public void Load(ProfileDocument document)
    {
        foreach (string app in document.Apps)
        {
            Apps.Add(app);
        }

        if (document.Layers.Count == 0)
        {
            AddLayer(LayerDocument.BaseName);
            return;
        }

        // Duas etapas: primeiro todas as camadas (com nome), depois as regras que podem apontar para elas.
        foreach (LayerDocument layer in document.Layers)
        {
            AddLayer(layer.Name).LoadSettings(layer);
        }

        for (int i = 0; i < document.Layers.Count; i++)
        {
            Layers[i].LoadBindings(document.Layers[i]);
        }
    }

    public ProfileDocument ToDocument() => new()
    {
        Name = Name.Trim(),
        Apps = [.. Apps],
        Layers = [.. Layers.Select(l => l.ToDocument())],
    };
}
