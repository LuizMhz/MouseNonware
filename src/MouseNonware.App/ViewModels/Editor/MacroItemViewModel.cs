using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using MouseNonware.Engine.Macros;
using MouseNonware.Storage;

namespace MouseNonware.App.ViewModels.Editor;

/// <summary>Uma macro: nome, modo (uma vez, repetir, ligar/desligar ou sequência) e passos.</summary>
/// <remarks>
/// O modo Sequência tem três listas próprias (ao apertar, enquanto segura, ao soltar). As quatro
/// listas existem sempre na memória: trocar de modo e voltar não perde nada. No arquivo vai só o
/// que o modo escolhido usa.
/// </remarks>
public sealed partial class MacroItemViewModel : EditorNode
{
    public MacroItemViewModel(ConfigEditorViewModel editor, string name)
        : base(editor.Tracker)
    {
        Editor = editor;
        Name = name;
        foreach (ObservableCollection<MacroStepViewModel> list in AllLists)
        {
            list.CollectionChanged += OnStepsChanged;
        }
    }

    public ConfigEditorViewModel Editor { get; }

    [ObservableProperty]
    public partial string Name { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Repeats), nameof(ModeText), nameof(IsSequence), nameof(StepCountText), nameof(StepCount))]
    public partial MacroMode Mode { get; set; }

    /// <summary>Intervalo entre repetições, em ms (vazio = 100).</summary>
    [ObservableProperty]
    public partial int? RepeatIntervalMs { get; set; }

    /// <summary>O modo usa o intervalo (repetir, ligar/desligar e a parte "enquanto segura" da sequência).</summary>
    public bool Repeats => Mode != MacroMode.Once;

    public bool IsSequence => Mode == MacroMode.Sequence;

    /// <summary>Ex.: "3 passos · repete segurando".</summary>
    public string ModeText => StepCountText + Labels.MacroModeSuffix(Mode);

    /// <summary>Passos dos modos uma vez, repetir e ligar/desligar.</summary>
    public ObservableCollection<MacroStepViewModel> Steps { get; } = [];

    /// <summary>Sequência: ao apertar.</summary>
    public ObservableCollection<MacroStepViewModel> PressSteps { get; } = [];

    /// <summary>Sequência: enquanto segura (repete).</summary>
    public ObservableCollection<MacroStepViewModel> HoldSteps { get; } = [];

    /// <summary>Sequência: ao soltar.</summary>
    public ObservableCollection<MacroStepViewModel> ReleaseSteps { get; } = [];

    private IEnumerable<ObservableCollection<MacroStepViewModel>> AllLists => [Steps, PressSteps, HoldSteps, ReleaseSteps];

    public int StepCount => IsSequence ? PressSteps.Count + HoldSteps.Count + ReleaseSteps.Count : Steps.Count;

    public string StepCountText => StepCount == 1 ? "1 passo" : $"{StepCount} passos";

    protected override bool IsViewState(string? propertyName) =>
        propertyName is nameof(StepCountText) or nameof(Repeats) or nameof(ModeText) or nameof(IsSequence) or nameof(StepCount);

    partial void OnNameChanged(string value) => Editor.RefreshSummaries();

    partial void OnModeChanged(MacroMode oldValue, MacroMode newValue)
    {
        // Trocar para Sequência com as três partes vazias: os passos atuais viram "ao apertar".
        // Voltar da Sequência com a lista normal vazia: "ao apertar" volta a ser a lista normal.
        // (São cópias: as duas versões continuam existindo.)
        if (!Tracker.IsSuspended)
        {
            if (newValue == MacroMode.Sequence && PressSteps.Count + HoldSteps.Count + ReleaseSteps.Count == 0)
            {
                CopyInto(Steps, PressSteps);
            }
            else if (oldValue == MacroMode.Sequence && Steps.Count == 0)
            {
                CopyInto(PressSteps, Steps);
            }
        }

        Editor.RefreshSummaries();
    }

    private static void CopyInto(IEnumerable<MacroStepViewModel> from, ObservableCollection<MacroStepViewModel> to)
    {
        foreach (MacroStepViewModel step in from.ToList())
        {
            to.Add(MacroStepViewModel.FromDocument(step.ToDocument()));
        }
    }

    public void Load(MacroDocument document)
    {
        Mode = document.Mode is not null && Enum.TryParse(document.Mode, ignoreCase: true, out MacroMode mode) && Enum.IsDefined(mode)
            ? mode
            : MacroMode.Once;
        RepeatIntervalMs = document.RepeatIntervalMs;
        Fill(Steps, document.Steps);
        Fill(PressSteps, document.OnPress);
        Fill(HoldSteps, document.WhileHolding);
        Fill(ReleaseSteps, document.OnRelease);
    }

    private static void Fill(ObservableCollection<MacroStepViewModel> list, List<MacroStepDocument>? steps)
    {
        foreach (MacroStepDocument step in steps ?? [])
        {
            list.Add(MacroStepViewModel.FromDocument(step));
        }
    }

    private void OnStepsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        // Editar um passo (não só incluir/remover) também é alteração.
        foreach (MacroStepViewModel step in e.NewItems?.OfType<MacroStepViewModel>() ?? [])
        {
            step.PropertyChanged += OnStepChanged;
        }

        foreach (MacroStepViewModel step in e.OldItems?.OfType<MacroStepViewModel>() ?? [])
        {
            step.PropertyChanged -= OnStepChanged;
        }

        OnPropertyChanged(nameof(StepCount));
        OnPropertyChanged(nameof(StepCountText));
        OnPropertyChanged(nameof(ModeText));
        Tracker.MarkDirty();
    }

    private void OnStepChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MacroStepViewModel.Description))
        {
            Tracker.MarkDirty();
        }
    }

    public MacroDocument ToDocument() => new()
    {
        Name = Name.Trim(),
        Mode = Labels.MacroModeToFile(Mode),
        RepeatIntervalMs = Repeats ? RepeatIntervalMs : null,
        Steps = IsSequence ? [] : [.. Steps.Select(s => s.ToDocument())],
        OnPress = IsSequence ? [.. PressSteps.Select(s => s.ToDocument())] : null,
        WhileHolding = IsSequence ? [.. HoldSteps.Select(s => s.ToDocument())] : null,
        OnRelease = IsSequence ? [.. ReleaseSteps.Select(s => s.ToDocument())] : null,
    };
}
