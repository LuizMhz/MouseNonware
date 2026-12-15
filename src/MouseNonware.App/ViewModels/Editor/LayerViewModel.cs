using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using MouseNonware.Engine;
using MouseNonware.Engine.Actions;
using MouseNonware.Storage;

namespace MouseNonware.App.ViewModels.Editor;

/// <summary>Uma camada no editor: uma regra "sozinho" por botão (vazia = sem regra) e as combinações.</summary>
public sealed partial class LayerViewModel : EditorNode
{
    private readonly Dictionary<MouseButton, BindingViewModel> _direct = [];
    private readonly List<BindingDocument> _unparsed = [];

    public LayerViewModel(ConfigEditorViewModel editor, ProfileViewModel profile, string name)
        : base(editor.Tracker)
    {
        Editor = editor;
        Profile = profile;
        Name = name;
        foreach (MouseButton button in Labels.AllButtons)
        {
            _direct[button] = new BindingViewModel(editor, profile, button, MouseButton.None);
        }

        TrackCollection(Chords);
    }

    public ConfigEditorViewModel Editor { get; }

    public ProfileViewModel Profile { get; }

    [ObservableProperty]
    public partial string Name { get; set; }

    /// <summary>Atalho de teclado global (vazio = nenhum).</summary>
    [ObservableProperty]
    public partial string Hotkey { get; set; } = "";

    [ObservableProperty]
    public partial LayerSwitchMode HotkeyMode { get; set; } = LayerSwitchMode.Toggle;

    [ObservableProperty]
    public partial bool InheritBase { get; set; } = true;

    /// <summary>A primeira camada do perfil é a base.</summary>
    public bool IsBase => Profile.Layers.Count > 0 && ReferenceEquals(Profile.Layers[0], this);

    public ObservableCollection<BindingViewModel> Chords { get; } = [];

    public BindingViewModel GetDirect(MouseButton button) => _direct[button];

    public IEnumerable<BindingViewModel> AllBindings => _direct.Values.Concat(Chords);

    partial void OnNameChanged(string value) => Editor.RefreshSummaries();

    public BindingViewModel AddChord(MouseButton button, MouseButton held)
    {
        var chord = new BindingViewModel(Editor, Profile, button, held);
        Chords.Add(chord);
        return chord;
    }

    /// <summary>Segunda etapa da leitura: as regras (feita depois de TODAS as camadas existirem,
    /// porque uma regra pode apontar para uma camada que vem depois).</summary>
    public void LoadBindings(LayerDocument document)
    {
        foreach (BindingDocument binding in document.Bindings)
        {
            bool validButton = ConfigMapper.TryParseButton(binding.Button, out MouseButton button);
            MouseButton held = MouseButton.None;
            bool validHeld = binding.WhileHeld is null || ConfigMapper.TryParseButton(binding.WhileHeld, out held);
            if (!validButton || !validHeld || binding.Action is null || (binding.WhileHeld is null && !_direct[button].IsEmpty))
            {
                // Botão desconhecido ou regra repetida: guarda como está, para não perder nada.
                // O erro aparece na validação ao aplicar.
                _unparsed.Add(binding);
                continue;
            }

            BindingViewModel target = binding.WhileHeld is null ? _direct[button] : AddChord(button, held);
            target.Load(binding);
        }
    }

    public LayerDocument ToDocument()
    {
        var document = new LayerDocument
        {
            Name = Name.Trim(),
            Hotkey = string.IsNullOrWhiteSpace(Hotkey) ? null : Hotkey.Trim(),
            InheritBase = IsBase || InheritBase ? null : false,
        };
        document.HotkeyMode = document.Hotkey is not null && HotkeyMode == LayerSwitchMode.Hold ? "hold" : null;
        foreach (MouseButton button in Labels.AllButtons)
        {
            if (_direct[button].ToDocument() is { } binding)
            {
                document.Bindings.Add(binding);
            }
        }

        foreach (BindingViewModel chord in Chords)
        {
            if (chord.ToDocument() is { } binding)
            {
                document.Bindings.Add(binding);
            }
        }

        document.Bindings.AddRange(_unparsed);
        return document;
    }

    public void LoadSettings(LayerDocument document)
    {
        Hotkey = document.Hotkey ?? "";
        HotkeyMode = string.Equals(document.HotkeyMode, "hold", StringComparison.OrdinalIgnoreCase) ? LayerSwitchMode.Hold : LayerSwitchMode.Toggle;
        InheritBase = document.InheritBase ?? true;
    }

    public void NotifyPositionChanged() => OnPropertyChanged(nameof(IsBase));

    protected override bool IsViewState(string? propertyName) => propertyName is nameof(IsBase);
}
