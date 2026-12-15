using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MouseNonware.App.ViewModels.Editor;
using MouseNonware.Engine.Devices;
using MouseNonware.Storage.Catalog;

namespace MouseNonware.App.ViewModels;

/// <summary>Um aparelho na lista "Ligados agora".</summary>
public sealed partial class ConnectedMouseItem(MouseDevice device, string? linkedTo) : ObservableObject
{
    public MouseDevice Device { get; } = device;

    public string Name => Device.DisplayName;

    public string HardwareText => Device.HardwareText;

    /// <summary>Nome do cartão a que o aparelho já está ligado (ou nulo).</summary>
    public string? LinkedTo { get; } = linkedTo;

    public string LinkedText => LinkedTo is null ? "" : $"Já usa \"{LinkedTo}\"";

    /// <summary>Foi o último a se mexer.</summary>
    [ObservableProperty]
    public partial bool IsActive { get; set; }
}

/// <summary>Um modelo na lista do catálogo.</summary>
public sealed record CatalogItem(CatalogModel Model)
{
    public string Name => Model.FullName;

    public string Detail => Model.IsGeneric
        ? "Qualquer mouse. Use se o seu não está na lista: todos os botões funcionam do mesmo jeito."
        : $"Formato {MouseStage.FamilyName(Model.Family)}" + (Model.Variants.Length > 0 ? $" · {Model.Variants.Length} versões" : "");
}

/// <summary>
/// "Adicionar mouse" (Fase 6): escolher o modelo no catálogo e, de preferência, o aparelho ligado
/// que é esse mouse. Também serve para "Trocar modelo" de um cartão (sem perder os perfis).
/// </summary>
/// <remarks>
/// Os mouses não dizem o modelo de forma confiável (a Zowie, por exemplo, usa o mesmo VID/PID em
/// vários modelos), então o modelo é sempre ESCOLHIDO por você. O nome que o aparelho informa só
/// serve de palpite: se ele contém o nome de um modelo do catálogo, a busca já vem preenchida.
/// </remarks>
public sealed partial class AddMousePageViewModel : ObservableObject
{
    private readonly ConfigEditorViewModel _editor;
    private readonly Action<MouseItemViewModel> _done;
    private readonly Action _cancel;
    private bool _searchTouched;

    /// <param name="connected">Os mouses ligados agora (um por aparelho físico).</param>
    /// <param name="active">O último que se mexeu (vem marcado).</param>
    /// <param name="target">Cartão cujo modelo vai ser trocado; nulo = adicionar um cartão novo.</param>
    /// <param name="done">Recebe o cartão criado ou alterado.</param>
    public AddMousePageViewModel(ConfigEditorViewModel editor, IReadOnlyList<MouseDevice> connected, MouseDevice? active,
        MouseItemViewModel? target, Action<MouseItemViewModel> done, Action cancel)
    {
        _editor = editor;
        _done = done;
        _cancel = cancel;
        Target = target;
        foreach (MouseDevice device in connected)
        {
            string? linked = editor.Mice.FirstOrDefault(m => m.Devices.Any(d => string.Equals(d.Key, device.Key, StringComparison.OrdinalIgnoreCase)))?.Name;
            Connected.Add(new ConnectedMouseItem(device, linked) { IsActive = device.Key == active?.Key });
        }

        // Já vem marcado o que se mexeu por último, se ainda não está num cartão.
        SelectedDevice = target is null ? Connected.FirstOrDefault(c => c.IsActive && c.LinkedTo is null) : null;
        if (Results.Count == 0)
        {
            Search();
        }

        if (target is not null)
        {
            SelectedResult = Results.FirstOrDefault(r => r.Model.Id == target.ModelId) ?? SelectedResult;
        }
    }

    /// <summary>Trocando o modelo deste cartão (nulo = cartão novo).</summary>
    public MouseItemViewModel? Target { get; }

    public bool IsChangingModel => Target is not null;

    public string Title => Target is null ? "Adicionar mouse" : $"Trocar o modelo de \"{Target.Name}\"";

    public string ConfirmText => Target is null ? "Adicionar" : "Trocar modelo";

    public ObservableCollection<ConnectedMouseItem> Connected { get; } = [];

    public ObservableCollection<CatalogItem> Results { get; } = [];

    public ObservableCollection<string> Variants { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DeviceHint))]
    public partial ConnectedMouseItem? SelectedDevice { get; set; }

    [ObservableProperty]
    public partial string SearchText { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    [NotifyPropertyChangedFor(nameof(HasVariants), nameof(ExtraText))]
    public partial CatalogItem? SelectedResult { get; set; }

    [ObservableProperty]
    public partial string? SelectedVariant { get; set; }

    public bool HasVariants => Variants.Count > 0;

    public string ExtraText => SelectedResult?.Model.Extra is { } extra ? $"Este mouse também tem: {extra} (o Windows não recebe esses botões)." : "";

    public string DeviceHint => SelectedDevice switch
    {
        null when Target is null => Connected.Count == 0
            ? "Nenhum mouse foi encontrado. Você pode adicionar mesmo assim: o cartão vale para qualquer mouse até ser ligado a um."
            : "Sem aparelho escolhido: o cartão vale para qualquer mouse até ser ligado a um (dá para ligar depois, no cartão).",
        null => "O aparelho do cartão não muda.",
        { LinkedTo: { } card } => $"Este aparelho sai de \"{card}\" e passa a usar o cartão {(Target is null ? "novo" : $"\"{Target.Name}\"")}.",
        _ => "Quando este aparelho for o último a se mexer, o app usa este cartão.",
    };

    partial void OnSelectedDeviceChanged(ConnectedMouseItem? value)
    {
        // Palpite pelo nome do aparelho, só enquanto você não digitou nada.
        if (value is not null && !_searchTouched && MouseCatalog.Default.Guess(value.Device.Name, value.Device.VendorId) is { } guess)
        {
            SetSearch(guess.FullName);
            SelectedResult = Results.FirstOrDefault(r => r.Model.Id == guess.Id) ?? SelectedResult;
            return;
        }

        Search();
    }

    partial void OnSearchTextChanged(string value)
    {
        _searchTouched = true;
        Search();
    }

    partial void OnSelectedResultChanged(CatalogItem? value)
    {
        Variants.Clear();
        foreach (string variant in value?.Model.Variants ?? [])
        {
            Variants.Add(variant);
        }

        SelectedVariant = Variants.FirstOrDefault();
        OnPropertyChanged(nameof(HasVariants));
    }

    private void SetSearch(string text)
    {
        bool touched = _searchTouched;
        SearchText = text;
        _searchTouched = touched;
    }

    /// <summary>Filtra o catálogo; com um aparelho escolhido, a marca dele vem primeiro.</summary>
    private void Search()
    {
        string? selectedId = SelectedResult?.Model.Id;
        Results.Clear();
        foreach (CatalogModel model in MouseCatalog.Default.Search(SearchText, SelectedDevice?.Device.VendorId))
        {
            Results.Add(new CatalogItem(model));
        }

        SelectedResult = Results.FirstOrDefault(r => r.Model.Id == selectedId) ?? Results.FirstOrDefault();
    }

    private bool CanConfirm() => SelectedResult is not null;

    [RelayCommand(CanExecute = nameof(CanConfirm))]
    private void Confirm()
    {
        if (SelectedResult is not { } result)
        {
            return;
        }

        MouseItemViewModel mouse;
        if (Target is null)
        {
            mouse = _editor.AddMouse(result.Model, HasVariants ? SelectedVariant : null, SelectedDevice?.Device);
        }
        else
        {
            mouse = Target;
            mouse.ModelId = result.Model.Id;
            if (SelectedDevice is { } device)
            {
                _editor.LinkDevice(mouse, device.Device);
            }
        }

        _done(mouse);
    }

    [RelayCommand]
    private void Cancel() => _cancel();

    /// <summary>"Sem aparelho": o cartão vale para qualquer mouse.</summary>
    [RelayCommand]
    private void ClearDevice() => SelectedDevice = null;
}
