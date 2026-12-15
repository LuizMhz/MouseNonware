using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MouseNonware.App.Controls;
using MouseNonware.App.Services;
using MouseNonware.App.ViewModels.Editor;
using MouseNonware.Engine;
using MouseNonware.Engine.Mapping;
using MouseNonware.Storage.Catalog;

namespace MouseNonware.App.ViewModels;

/// <summary>Como um botão aparece no desenho: com regra própria, herdada da base ou sem regra.</summary>
public enum SlotState
{
    Empty,
    Inherited,
    Mapped,
}

/// <summary>Um botão do desenho do mouse (a região no desenho e a legenda ao lado).</summary>
public sealed partial class ButtonSlotViewModel(MouseButton button) : ObservableObject, IHotTrackable, IDropHighlight
{
    public MouseButton Button { get; } = button;

    /// <summary>Nome curto da legenda ("Lateral da frente").</summary>
    public string Name { get; } = Labels.CalloutName(button);

    /// <summary>Nome completo, com o nome técnico ("Lateral da frente (XButton2)").</summary>
    public string FullName { get; } = Labels.ButtonName(button);

    public string ShortName { get; } = Labels.ShortButtonName(button);

    /// <summary>Resumo completo da regra (dica ao passar o mouse).</summary>
    [ObservableProperty]
    public partial string Summary { get; set; } = "";

    /// <summary>O que a legenda mostra embaixo do nome: a ação, a macro ou o comportamento padrão.</summary>
    [ObservableProperty]
    public partial string ValueText { get; set; } = "";

    [ObservableProperty]
    public partial SlotState State { get; set; }

    /// <summary>A ação é uma macro (a legenda mostra o selo "M").</summary>
    [ObservableProperty]
    public partial bool IsMacro { get; set; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>O mouse está sobre a legenda OU sobre o botão no desenho: os dois acendem juntos.</summary>
    [ObservableProperty]
    public partial bool IsHot { get; set; }

    /// <summary>Um item da biblioteca está sendo arrastado por cima: "Soltar para atribuir".</summary>
    [ObservableProperty]
    public partial bool IsDropTarget { get; set; }

    /// <summary>Acabou de receber um item: a legenda pisca uma vez.</summary>
    [ObservableProperty]
    public partial bool JustAssigned { get; set; }
}

/// <summary>
/// Tela "Botões" (Fase 5): o desenho do mouse com as legendas, para UM perfil, e as camadas embaixo.
/// </summary>
/// <remarks>
/// Clicar numa legenda abre os detalhes do botão (<see cref="ButtonDetailViewModel"/>). Arrastar um
/// item da biblioteca até uma legenda atribui o item ao botão (quem faz isso é o MainViewModel).
/// </remarks>
public sealed partial class ButtonsPageViewModel : ObservableObject
{
    private readonly IDialogService _dialogs;

    public ButtonsPageViewModel(ProfileViewModel profile, IDialogService dialogs)
    {
        Profile = profile;
        _dialogs = dialogs;
        Slots = [.. Labels.AllButtons.Select(b => new ButtonSlotViewModel(b))];
        Slot = Slots.ToDictionary(s => s.Button.ToString());
        SelectedLayer = profile.Layers.FirstOrDefault();
        profile.Editor.Tracker.Changed += RefreshSlots;
        profile.Layers.CollectionChanged += (_, _) =>
        {
            AddLayerCommand.NotifyCanExecuteChanged();
            OnPropertyChanged(nameof(HasLayers));
        };
        ShowExtraButtons = UsesExtraButtons();
        RefreshStage();
    }

    /// <summary>A imagem do mouse com as áreas e as legendas (Fase 6: conforme a família do mouse aberto).</summary>
    [ObservableProperty]
    public partial MouseStage Stage { get; private set; } = null!;

    /// <summary>Avisos embaixo do desenho: desenho provisório e botões que só o mouse controla.</summary>
    [ObservableProperty]
    public partial string StageNote { get; private set; } = "";

    /// <summary>Remonta o palco (mudou a família do mouse ou a opção "outros botões").</summary>
    public void RefreshStage()
    {
        MouseFamily family = Editor.SelectedMouse?.Family ?? MouseFamily.Symmetric;
        if (Stage is { } current && current.Family == family && current.Callouts.Count == (ShowExtraButtons ? 9 : 7))
        {
            return;
        }

        Stage = MouseStage.Build(family, SlotOf, ShowExtraButtons);
        string? extra = Editor.SelectedMouse?.Extra;
        StageNote = string.Join("  ·  ", new[]
        {
            extra is null ? null : $"Este mouse também tem: {extra}.",
            Stage.IsPlaceholder ? Stage.PlaceholderText : null,
        }.Where(t => t is not null));
    }

    partial void OnShowExtraButtonsChanged(bool value) => RefreshStage();

    public ProfileViewModel Profile { get; }

    public ConfigEditorViewModel Editor => Profile.Editor;

    public IReadOnlyList<ButtonSlotViewModel> Slots { get; }

    /// <summary>Acesso por nome no XAML do desenho: Slot[Left], Slot[WheelUp]...</summary>
    public IReadOnlyDictionary<string, ButtonSlotViewModel> Slot { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRemoveLayer))]
    [NotifyCanExecuteChangedFor(nameof(RemoveLayerCommand))]
    public partial LayerViewModel? SelectedLayer { get; set; }

    /// <summary>Mostra a roda para os lados (inclinação). O ULX não tem; aparece se já houver regra nela.</summary>
    [ObservableProperty]
    public partial bool ShowExtraButtons { get; set; }

    /// <summary>A janelinha de ajustes da camada está aberta.</summary>
    [ObservableProperty]
    public partial bool IsLayerSettingsOpen { get; set; }

    public bool CanRemoveLayer => SelectedLayer is { IsBase: false };

    public bool HasLayers => Profile.Layers.Count > 1;

    public ButtonSlotViewModel SlotOf(MouseButton button) => Slots.First(s => s.Button == button);

    /// <summary>Marca o botão escolhido (usado pelo "Detectar botão" e ao voltar dos detalhes).</summary>
    public void SelectButton(MouseButton button)
    {
        foreach (ButtonSlotViewModel slot in Slots)
        {
            slot.IsSelected = slot.Button == button;
        }

        if (button is MouseButton.WheelLeft or MouseButton.WheelRight)
        {
            ShowExtraButtons = true;
        }
    }

    partial void OnSelectedLayerChanged(LayerViewModel? value) => RefreshSlots();

    private bool CanAddLayer() => Profile.Layers.Count < ConfigEditorViewModel.MaxLayers;

    [RelayCommand(CanExecute = nameof(CanAddLayer))]
    private void AddLayer()
    {
        SelectedLayer = Editor.AddLayer(Profile);
        IsLayerSettingsOpen = true;
    }

    [RelayCommand(CanExecute = nameof(CanRemoveLayer))]
    private void RemoveLayer()
    {
        if (SelectedLayer is not { IsBase: false } layer)
        {
            return;
        }

        int uses = ConfigEditorViewModel.CountUses(layer);
        string usesText = uses > 0 ? $"\n\n{uses} regra(s) trocam para esta camada; elas vão apontar para uma camada que não existe e precisarão ser corrigidas." : "";
        if (!_dialogs.Confirm($"Excluir a camada \"{layer.Name}\" e todas as regras dela?{usesText}\n\nCtrl+Z desfaz."))
        {
            return;
        }

        IsLayerSettingsOpen = false;
        int index = Profile.Layers.IndexOf(layer);
        Profile.Layers.Remove(layer);
        SelectedLayer = Profile.Layers[Math.Min(index, Profile.Layers.Count - 1)];
    }

    [RelayCommand]
    private void ToggleLayerSettings() => IsLayerSettingsOpen = !IsLayerSettingsOpen;

    [RelayCommand]
    private void ToggleExtraButtons() => ShowExtraButtons = !ShowExtraButtons;

    /// <summary>Menu do botão direito na legenda: tira a regra (o botão volta ao normal) nesta camada.</summary>
    [RelayCommand]
    private void RestoreSlot(ButtonSlotViewModel? slot)
    {
        if (slot is null || SelectedLayer is not { } layer)
        {
            return;
        }

        BindingViewModel binding = layer.GetDirect(slot.Button);
        binding.Action.Kind = ActionKind.None;
        binding.Mode = TriggerMode.Once;
        RefreshSlots();
    }

    /// <summary>Menu do botão direito na legenda: o botão passa a não fazer nada (o esquerdo pede confirmação).</summary>
    [RelayCommand]
    private void DisableSlot(ButtonSlotViewModel? slot)
    {
        if (slot is null || SelectedLayer is not { } layer)
        {
            return;
        }

        layer.GetDirect(slot.Button).Action.Kind = ActionKind.Disable;
        RefreshSlots();
    }

    private bool UsesExtraButtons() =>
        Profile.Layers.SelectMany(l => l.AllBindings).Any(b => !b.IsEmpty && b.Button is MouseButton.WheelLeft or MouseButton.WheelRight);

    /// <summary>Atualiza as legendas (chamado a cada edição; são só 9 textos).</summary>
    public void RefreshSlots()
    {
        if (SelectedLayer is null || Profile.Layers.Count == 0)
        {
            return;
        }

        LayerViewModel baseLayer = Profile.Layers[0];
        foreach (ButtonSlotViewModel slot in Slots)
        {
            BindingViewModel own = SelectedLayer.GetDirect(slot.Button);
            int chords = SelectedLayer.Chords.Count(c => c.Button == slot.Button && !c.IsEmpty);
            string chordText = chords == 0 ? "" : chords == 1 ? " · +1 combinação" : $" · +{chords} combinações";
            if (!own.IsEmpty)
            {
                slot.State = SlotState.Mapped;
                slot.IsMacro = own.Action.Kind == ActionKind.Macro;
                slot.ValueText = (slot.IsMacro ? own.Action.Macro?.Name ?? own.Action.Summary : own.Action.Summary)
                    + (own.UsesLongPress ? " · curto/longo" : "") + (chords > 0 ? $" · +{chords}" : "");
                slot.Summary = own.Summary + chordText;
            }
            else if (!SelectedLayer.IsBase && SelectedLayer.InheritBase && !baseLayer.GetDirect(slot.Button).IsEmpty)
            {
                BindingViewModel inherited = baseLayer.GetDirect(slot.Button);
                slot.State = SlotState.Inherited;
                slot.IsMacro = false;
                slot.ValueText = $"Da {baseLayer.Name}: {(inherited.Action.Kind == ActionKind.Macro ? inherited.Action.Macro?.Name : inherited.Action.Summary)}";
                slot.Summary = $"Sem regra nesta camada: vale a da {baseLayer.Name} ({inherited.Summary}).{chordText}";
            }
            else
            {
                slot.State = chords > 0 ? SlotState.Mapped : SlotState.Empty;
                slot.IsMacro = false;
                slot.ValueText = Labels.DefaultBehavior(slot.Button) + (chords > 0 ? $" · +{chords}" : "");
                slot.Summary = "Comportamento normal" + chordText;
            }
        }

        OnPropertyChanged(nameof(CanRemoveLayer));
    }

    /// <summary>Desliga o aviso de edições (a página saiu da tela).</summary>
    public void Detach() => Profile.Editor.Tracker.Changed -= RefreshSlots;
}
