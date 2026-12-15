using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MouseNonware.App.Controls;
using MouseNonware.App.ViewModels.Editor;
using MouseNonware.Engine;
using MouseNonware.Engine.Mapping;

namespace MouseNonware.App.ViewModels;

/// <summary>
/// Detalhes de UM botão numa camada (abre no centro, com "← Voltar"): a ação, o clique curto/longo e
/// as combinações. As duas últimas ficam em "Avançado" (decisões 2 e 6 da Fase 5).
/// </summary>
public sealed partial class ButtonDetailViewModel : ObservableObject, IDropHighlight
{
    public ButtonDetailViewModel(ButtonsPageViewModel page, MouseButton button)
    {
        Page = page;
        Layer = page.SelectedLayer ?? page.Profile.Layers[0];
        Slot = page.SlotOf(button);
        Binding = Layer.GetDirect(button);
        RefreshChords();
        IsAdvancedOpen = Binding.Mode == TriggerMode.ShortLong || Chords.Count > 0;
        Binding.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(BindingViewModel.IsEmpty))
            {
                OnPropertyChanged(nameof(InheritedText));
                OnPropertyChanged(nameof(HasRule));
            }
        };
    }

    public ButtonsPageViewModel Page { get; }

    public ProfileViewModel Profile => Page.Profile;

    public LayerViewModel Layer { get; }

    public ButtonSlotViewModel Slot { get; }

    public MouseButton Button => Slot.Button;

    /// <summary>A regra do botão "sozinho" nesta camada.</summary>
    public BindingViewModel Binding { get; }

    public ObservableCollection<BindingViewModel> Chords { get; } = [];

    [ObservableProperty]
    public partial bool IsAdvancedOpen { get; set; }

    /// <summary>Um item da biblioteca está sendo arrastado por cima da página.</summary>
    [ObservableProperty]
    public partial bool IsDropTarget { get; set; }

    public string Title => Slot.Name;

    public string Subtitle => $"{Slot.FullName} · camada {Layer.Name} · perfil {Profile.Name}";

    public bool HasRule => !Binding.IsEmpty;

    public bool IsLeftButton => Button == MouseButton.Left;

    public bool IsWheel => Button.IsWheel();

    /// <summary>Clique curto/longo não existe na roda (ela não tem "segurar").</summary>
    public bool CanShortLong => !IsWheel;

    public string DefaultText => Labels.DefaultBehavior(Button);

    /// <summary>Aviso "sem regra aqui, vale a da Base: ..." (camadas que herdam).</summary>
    public string? InheritedText
    {
        get
        {
            if (Layer.IsBase || !Layer.InheritBase || !Binding.IsEmpty)
            {
                return null;
            }

            BindingViewModel baseRule = Profile.Layers[0].GetDirect(Button);
            return baseRule.IsEmpty ? null : $"Sem regra nesta camada: vale a da {Profile.Layers[0].Name} ({baseRule.Summary}).";
        }
    }

    [RelayCommand]
    private void AddChord()
    {
        MouseButton held = Button == MouseButton.XButton1 ? MouseButton.XButton2 : MouseButton.XButton1;
        BindingViewModel chord = Layer.AddChord(Button, held);
        chord.Action.Kind = ActionKind.Keys;
        RefreshChords();
        IsAdvancedOpen = true;
    }

    [RelayCommand]
    private void RemoveChord(BindingViewModel? chord)
    {
        if (chord is not null)
        {
            Layer.Chords.Remove(chord);
            RefreshChords();
        }
    }

    /// <summary>"Restaurar padrão": tira a regra; o botão volta a fazer o que faz no Windows.</summary>
    [RelayCommand]
    private void ClearRule()
    {
        Binding.Action.Kind = ActionKind.None;
        Binding.Mode = TriggerMode.Once;
    }

    private void RefreshChords()
    {
        Chords.Clear();
        foreach (BindingViewModel chord in Layer.Chords.Where(c => c.Button == Button))
        {
            Chords.Add(chord);
        }
    }
}
