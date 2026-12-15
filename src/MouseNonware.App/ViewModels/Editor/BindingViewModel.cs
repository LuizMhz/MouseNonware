using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using MouseNonware.Engine;
using MouseNonware.Engine.Mapping;
using MouseNonware.Storage;

namespace MouseNonware.App.ViewModels.Editor;

/// <summary>Uma regra de um botão numa camada: ação, modo de disparo e (nas combinações) o botão segurado.</summary>
public sealed partial class BindingViewModel : EditorNode
{
    public BindingViewModel(ConfigEditorViewModel editor, ProfileViewModel profile, MouseButton button, MouseButton heldButton)
        : base(editor.Tracker)
    {
        Editor = editor;
        Button = button;
        Action = new ActionViewModel(editor, profile, button);
        LongAction = new ActionViewModel(editor, profile, button);
        Action.PropertyChanged += OnActionChanged;
        LongAction.PropertyChanged += OnActionChanged;
        HeldButton = heldButton;
    }

    public ConfigEditorViewModel Editor { get; }

    public MouseButton Button { get; }

    /// <summary>Combinação: o botão que precisa estar segurado (None = regra do botão sozinho).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary))]
    public partial MouseButton HeldButton { get; set; }

    /// <summary>Normal ou clique curto/longo (repetir é escolhido na macro desde a Fase 5).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary), nameof(UsesLongPress), nameof(IsShortLong))]
    public partial TriggerMode Mode { get; set; }

    [ObservableProperty]
    public partial int? LongPressMs { get; set; }

    public ActionViewModel Action { get; }

    public ActionViewModel LongAction { get; }

    public bool IsChord => HeldButton != MouseButton.None;

    public bool IsEmpty => Action.Kind == ActionKind.None;

    /// <summary>Mostra o modo de disparo? Não na roda, nas combinações nem nas ações que não repetem.</summary>
    public bool ShowMode => !IsChord && !Button.IsWheel() && Action.Kind is not (ActionKind.None or ActionKind.Layer or ActionKind.Disable);

    public bool UsesLongPress => ShowMode && Mode == TriggerMode.ShortLong;

    /// <summary>"Clique longo faz outra coisa" (a caixa de marcar em Avançado).</summary>
    public bool IsShortLong
    {
        get => Mode == TriggerMode.ShortLong;
        set => Mode = value ? TriggerMode.ShortLong : TriggerMode.Once;
    }

    public string Summary
    {
        get
        {
            string prefix = IsChord ? $"Com {Labels.ShortButtonName(HeldButton)} segurado: " : "";
            string text = prefix + Action.Summary + (ShowMode ? Labels.ModeSuffix(Mode) : "");
            return UsesLongPress ? $"{text} (longo: {LongAction.Summary})" : text;
        }
    }

    protected override bool IsViewState(string? propertyName) =>
        propertyName is nameof(Summary) or nameof(ShowMode) or nameof(UsesLongPress) or nameof(IsEmpty) or nameof(IsShortLong);

    partial void OnHeldButtonChanged(MouseButton value)
    {
        // Segurar o botão esquerdo como parte de uma combinação também mexe no clique dele.
        if (value == MouseButton.Left && !Editor.ConfirmLeftButtonOnce())
        {
            HeldButton = MouseButton.Right;
        }
    }

    private void OnActionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ActionViewModel.Summary) or nameof(ActionViewModel.Kind))
        {
            OnPropertyChanged(nameof(Summary));
            OnPropertyChanged(nameof(ShowMode));
            OnPropertyChanged(nameof(UsesLongPress));
            OnPropertyChanged(nameof(IsEmpty));
        }
    }

    public void Load(BindingDocument document)
    {
        Mode = string.Equals(document.Mode, "shortLong", StringComparison.OrdinalIgnoreCase) ? TriggerMode.ShortLong : TriggerMode.Once;
        LongPressMs = document.LongPressMs;
        Action.Load(document.Action);
        LongAction.Load(document.LongAction);
    }

    /// <summary>Monta a regra no formato do arquivo; nula se não há ação.</summary>
    public BindingDocument? ToDocument()
    {
        if (IsEmpty)
        {
            return null;
        }

        TriggerMode mode = ShowMode && Mode == TriggerMode.ShortLong ? TriggerMode.ShortLong : TriggerMode.Once;
        return new BindingDocument
        {
            Button = Button.ToString(),
            WhileHeld = IsChord ? HeldButton.ToString() : null,
            Mode = mode == TriggerMode.ShortLong ? "shortLong" : null,
            LongPressMs = mode == TriggerMode.ShortLong ? LongPressMs : null,
            Action = Action.ToDocument(),
            LongAction = mode == TriggerMode.ShortLong ? LongAction.ToDocument() : null,
        };
    }

    public void RefreshSummary()
    {
        Action.RefreshSummary();
        LongAction.RefreshSummary();
        OnPropertyChanged(nameof(Summary));
    }
}
