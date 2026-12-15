using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using MouseNonware.Storage;
using MouseNonware.Storage.Catalog;

namespace MouseNonware.App.ViewModels.Editor;

/// <summary>Um mouse adicionado (um cartão da tela inicial), com os perfis dele.</summary>
/// <remarks>
/// As telas de Botões e Perfis mostram os perfis do mouse ESCOLHIDO (<see cref="ConfigEditorViewModel.SelectedMouse"/>),
/// que ficam na lista <see cref="ConfigEditorViewModel.Profiles"/>. Os perfis dos outros mouses
/// esperam guardados aqui (<see cref="StashedProfiles"/>) até o cartão deles ser aberto.
/// </remarks>
public sealed partial class MouseItemViewModel : EditorNode
{
    public MouseItemViewModel(ConfigEditorViewModel editor, string id, string name, string modelId)
        : base(editor.Tracker)
    {
        Editor = editor;
        Id = id;
        Name = name;
        ModelId = modelId;
        TrackCollection(Devices);
        Devices.CollectionChanged += (_, _) =>
        {
            foreach (MouseItemViewModel mouse in Editor.Mice)
            {
                mouse.RefreshDevicesText();
            }

            RefreshDevicesText();
        };
    }

    public ConfigEditorViewModel Editor { get; }

    /// <summary>Identificador fixo (não muda ao renomear).</summary>
    public string Id { get; }

    [ObservableProperty]
    public partial string Name { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Model), nameof(Family), nameof(ModelText), nameof(Extra), nameof(Image), nameof(ImageScaleX))]
    public partial string ModelId { get; set; }

    /// <summary>Cor do desenho: nulo/"black" = preto, "white" = branco.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWhite))]
    public partial string? Color { get; set; }

    /// <summary>Aparelhos ligados a este cartão (vazio = vale para qualquer mouse fora dos outros cartões).</summary>
    public ObservableCollection<MouseDeviceDocument> Devices { get; } = [];

    /// <summary>É o mouse em uso agora (estado da tela, não vai para o arquivo).</summary>
    [ObservableProperty]
    public partial bool IsInUse { get; set; }

    public CatalogModel Model => MouseCatalog.Default.Find(ModelId);

    public MouseFamily Family => Model.Family;

    public bool IsWhite => string.Equals(Color, "white", StringComparison.OrdinalIgnoreCase);

    public string ModelText => Model.FullName;

    /// <summary>Botões que o Windows não recebe (ex.: "botão de CPI embaixo").</summary>
    public string? Extra => Model.Extra;

    /// <summary>
    /// A que aparelho o cartão vale. Sem aparelho, o PRIMEIRO desses cartões vale para qualquer mouse;
    /// os outros nunca são usados (o app avisa no cartão).
    /// </summary>
    public string DevicesText => Devices.Count switch
    {
        0 => IsUnused ? "Sem aparelho: não é usado" : "Qualquer mouse",
        1 => Devices[0].Name ?? $"VID {Devices[0].VendorId} · PID {Devices[0].ProductId}",
        _ => $"{Devices.Count} aparelhos",
    };

    /// <summary>Sem aparelho, mas outro cartão sem aparelho vem antes: este nunca é escolhido.</summary>
    public bool IsUnused => Devices.Count == 0 && !ReferenceEquals(Editor.Mice.FirstOrDefault(m => m.Devices.Count == 0), this);

    /// <summary>Miniatura do cartão (imagem da família).</summary>
    public System.Windows.Media.ImageSource? Image => MouseStage.ImageFor(Family);

    /// <summary>Canhoto: a miniatura aparece espelhada.</summary>
    public double ImageScaleX => Family == MouseFamily.ErgonomicLeft ? -1 : 1;

    /// <summary>Avisa a tela que o texto de aparelhos pode ter mudado (outro cartão ganhou ou perdeu aparelho).</summary>
    public void RefreshDevicesText()
    {
        OnPropertyChanged(nameof(DevicesText));
        OnPropertyChanged(nameof(IsUnused));
    }

    /// <summary>Editando o nome no cartão (estado da tela).</summary>
    [ObservableProperty]
    public partial bool IsRenaming { get; set; }

    internal List<ProfileViewModel> StashedProfiles { get; } = [];

    protected override bool IsViewState(string? propertyName) =>
        propertyName is nameof(IsInUse) or nameof(Model) or nameof(Family) or nameof(ModelText) or nameof(Extra)
            or nameof(IsWhite) or nameof(DevicesText) or nameof(IsUnused) or nameof(Image) or nameof(ImageScaleX) or nameof(IsRenaming);

    public void Load(MouseDocument document)
    {
        Color = document.Color;
        foreach (MouseDeviceDocument device in document.Devices)
        {
            Devices.Add(new MouseDeviceDocument { Key = device.Key, VendorId = device.VendorId, ProductId = device.ProductId, Name = device.Name });
        }
    }

    public MouseDocument ToDocument(IEnumerable<ProfileViewModel> profiles) => new()
    {
        Id = Id,
        Name = Name.Trim(),
        Model = ModelId,
        Color = IsWhite ? "white" : null,
        Devices = [.. Devices.Select(d => new MouseDeviceDocument { Key = d.Key, VendorId = d.VendorId, ProductId = d.ProductId, Name = d.Name })],
        Profiles = [.. profiles.Select(p => p.ToDocument())],
    };
}
