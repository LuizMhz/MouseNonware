using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using MouseNonware.Engine;
using MouseNonware.Engine.Actions;
using MouseNonware.Storage;

namespace MouseNonware.App.ViewModels.Editor;

/// <summary>Tipos de ação que o editor oferece (None = sem regra: o botão faz o que sempre fez).</summary>
public enum ActionKind
{
    None,
    Keys,
    KeySequence,
    MouseClick,
    Launch,
    Media,
    Macro,
    Layer,
    Disable,
}

/// <summary>Uma ação editável. Guarda os campos de TODOS os tipos, para trocar de tipo sem perder o que foi digitado.</summary>
/// <remarks>
/// Macro e camada são guardadas como REFERÊNCIA ao objeto (não pelo nome). Por isso renomear
/// uma macro ou camada atualiza sozinho todas as regras que a usam: o nome só é lido na hora
/// de gravar o arquivo (<see cref="ToDocument"/>).
/// </remarks>
public sealed partial class ActionViewModel : EditorNode
{
    private string? _missingMacroName;
    private string? _missingLayerName;

    public ActionViewModel(ConfigEditorViewModel editor, ProfileViewModel profile, MouseButton trigger)
        : base(editor.Tracker)
    {
        Editor = editor;
        Profile = profile;
        Trigger = trigger;
    }

    public ConfigEditorViewModel Editor { get; }

    public ProfileViewModel Profile { get; }

    /// <summary>Botão que dispara esta ação (para a confirmação do botão esquerdo).</summary>
    public MouseButton Trigger { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary), nameof(UsesKeys), nameof(UsesSequence), nameof(UsesClick), nameof(UsesLaunch),
        nameof(UsesMedia), nameof(UsesMacro), nameof(UsesLayer), nameof(IsSet))]
    public partial ActionKind Kind { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary))]
    public partial string Keys { get; set; } = "";

    /// <summary>Atalhos separados por vírgula: "Ctrl+A, Ctrl+C".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary))]
    public partial string SequenceText { get; set; } = "";

    [ObservableProperty]
    public partial int? SequenceDelayMs { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary))]
    public partial string ClickButton { get; set; } = "Left";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary))]
    public partial string Target { get; set; } = "";

    [ObservableProperty]
    public partial string Arguments { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary))]
    public partial string MediaCommand { get; set; } = "PlayPause";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary))]
    public partial MacroItemViewModel? Macro { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary))]
    public partial LayerViewModel? Layer { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Summary))]
    public partial LayerSwitchMode LayerMode { get; set; } = LayerSwitchMode.Hold;

    public bool IsSet => Kind != ActionKind.None;

    public bool UsesKeys => Kind == ActionKind.Keys;

    public bool UsesSequence => Kind == ActionKind.KeySequence;

    public bool UsesClick => Kind == ActionKind.MouseClick;

    public bool UsesLaunch => Kind == ActionKind.Launch;

    public bool UsesMedia => Kind == ActionKind.Media;

    public bool UsesMacro => Kind == ActionKind.Macro;

    public bool UsesLayer => Kind == ActionKind.Layer;

    /// <summary>Texto curto para o diagrama e as listas.</summary>
    public string Summary => Kind switch
    {
        ActionKind.None => "Comportamento normal",
        ActionKind.Keys => Keys.Length > 0 ? Keys : "(atalho vazio)",
        ActionKind.KeySequence => SequenceText.Length > 0 ? $"Sequência: {SequenceText}" : "(sequência vazia)",
        ActionKind.MouseClick => $"Clique: {Labels.ClickButtons.FirstOrDefault(c => c.Value == ClickButton)?.Text ?? ClickButton}",
        ActionKind.Launch => Target.Length > 0 ? $"Abrir: {ShortTarget(Target)}" : "(nada para abrir)",
        ActionKind.Media => Labels.MediaCommands.FirstOrDefault(c => c.Value == MediaCommand)?.Text ?? MediaCommand,
        ActionKind.Macro => $"Macro: {MacroName ?? "(escolha uma)"}",
        ActionKind.Layer => $"Camada \"{LayerName ?? "?"}\" ({(LayerMode == LayerSwitchMode.Hold ? "segurar" : "alternar")})",
        _ => "Desativado (não faz nada)",
    };

    private string? MacroName => Macro?.Name ?? _missingMacroName;

    private string? LayerName => Layer?.Name ?? _missingLayerName;

    protected override bool IsViewState(string? propertyName) => propertyName is nameof(Summary) or nameof(IsSet)
        or nameof(UsesKeys) or nameof(UsesSequence) or nameof(UsesClick) or nameof(UsesLaunch) or nameof(UsesMedia)
        or nameof(UsesMacro) or nameof(UsesLayer);

    /// <summary>Atualiza o resumo (ex.: a macro usada foi renomeada).</summary>
    public void RefreshSummary() => OnPropertyChanged(nameof(Summary));

    partial void OnKindChanged(ActionKind oldValue, ActionKind newValue)
    {
        if (newValue == ActionKind.None || oldValue != ActionKind.None)
        {
            return;
        }

        // Regra do projeto: remapear o botão esquerdo exige confirmação na interface.
        if (Trigger == MouseButton.Left && !Editor.ConfirmLeftButtonOnce())
        {
            Kind = ActionKind.None;
            return;
        }

        // Escolhas iniciais úteis ao trocar de tipo.
        if (newValue == ActionKind.Macro && Macro is null)
        {
            Macro = Editor.Macros.FirstOrDefault();
        }

        if (newValue == ActionKind.Layer && Layer is null)
        {
            Layer = Profile.Layers.Count > 1 ? Profile.Layers[1] : Profile.Layers.FirstOrDefault();
        }
    }

    public void Load(ActionDocument? document)
    {
        switch (document)
        {
            case null:
                Kind = ActionKind.None;
                break;
            case KeysActionDocument keys:
                Kind = ActionKind.Keys;
                Keys = keys.Keys;
                break;
            case KeySequenceActionDocument sequence:
                Kind = ActionKind.KeySequence;
                SequenceText = string.Join(", ", sequence.Sequence);
                SequenceDelayMs = sequence.DelayMs;
                break;
            case MouseClickActionDocument click:
                Kind = ActionKind.MouseClick;
                ClickButton = click.Button;
                break;
            case LaunchActionDocument launch:
                Kind = ActionKind.Launch;
                Target = launch.Target;
                Arguments = launch.Arguments ?? "";
                break;
            case MediaActionDocument media:
                Kind = ActionKind.Media;
                MediaCommand = media.Command;
                break;
            case MacroActionDocument macro:
                Kind = ActionKind.Macro;
                Macro = Editor.FindMacro(macro.Macro);
                _missingMacroName = Macro is null ? macro.Macro : null; // macro que não existe: mantém o nome (o erro aparece ao aplicar)
                break;
            case LayerActionDocument layer:
                Kind = ActionKind.Layer;
                Layer = Profile.FindLayer(layer.Layer);
                _missingLayerName = Layer is null ? layer.Layer : null;
                LayerMode = string.Equals(layer.Mode, "toggle", StringComparison.OrdinalIgnoreCase) ? LayerSwitchMode.Toggle : LayerSwitchMode.Hold;
                break;
            default:
                Kind = ActionKind.Disable;
                break;
        }
    }

    /// <summary>Monta a ação no formato do arquivo (nula = sem regra).</summary>
    public ActionDocument? ToDocument() => Kind switch
    {
        ActionKind.None => null,
        ActionKind.Keys => new KeysActionDocument { Keys = Keys.Trim() },
        ActionKind.KeySequence => new KeySequenceActionDocument
        {
            Sequence = [.. SequenceText.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)],
            DelayMs = SequenceDelayMs,
        },
        ActionKind.MouseClick => new MouseClickActionDocument { Button = ClickButton },
        ActionKind.Launch => new LaunchActionDocument { Target = Target.Trim(), Arguments = string.IsNullOrWhiteSpace(Arguments) ? null : Arguments.Trim() },
        ActionKind.Media => new MediaActionDocument { Command = MediaCommand },
        ActionKind.Macro => new MacroActionDocument { Macro = MacroName ?? "" },
        ActionKind.Layer => new LayerActionDocument { Layer = LayerName ?? "", Mode = LayerMode == LayerSwitchMode.Toggle ? "toggle" : null },
        _ => new DisableActionDocument(),
    };

    private static string ShortTarget(string target)
    {
        string trimmed = target.Trim().TrimEnd('\\', '/');
        if (trimmed.Contains("://", StringComparison.Ordinal))
        {
            return trimmed;
        }

        string name = Path.GetFileName(trimmed);
        return name.Length > 0 ? name : trimmed;
    }
}
