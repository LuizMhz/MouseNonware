using MouseNonware.Engine;
using MouseNonware.Engine.Actions;
using MouseNonware.Engine.Macros;
using MouseNonware.Engine.Mapping;

namespace MouseNonware.App.ViewModels.Editor;

/// <summary>Um modo de macro mostrado como cartão: título, explicação e ícone.</summary>
public sealed record ModeCard(MacroMode Mode, string Title, string Description, string IconKey);

/// <summary>Opção de um ComboBox: valor guardado + texto mostrado.</summary>
public sealed record Choice<T>(T Value, string Text)
{
    public override string ToString() => Text;
}

/// <summary>Nomes em português para os botões, modos e comandos (um lugar só para todos os textos).</summary>
public static class Labels
{
    /// <summary>Ordem dos botões no editor e no arquivo.</summary>
    public static IReadOnlyList<MouseButton> AllButtons { get; } =
    [
        MouseButton.Left, MouseButton.Right, MouseButton.Middle, MouseButton.XButton1, MouseButton.XButton2,
        MouseButton.WheelUp, MouseButton.WheelDown, MouseButton.WheelLeft, MouseButton.WheelRight,
    ];

    public static IReadOnlyList<Choice<MouseButton>> HeldButtons { get; } =
        [.. AllButtons.Where(b => !b.IsWheel()).Select(b => new Choice<MouseButton>(b, ButtonName(b)))];

    public static IReadOnlyList<Choice<string>> ClickButtons { get; } =
    [
        new("Left", "Botão esquerdo"),
        new("Right", "Botão direito"),
        new("Middle", "Botão do meio"),
        new("XButton1", "Lateral de trás (XButton1)"),
        new("XButton2", "Lateral da frente (XButton2)"),
    ];

    public static IReadOnlyList<Choice<string>> MediaCommands { get; } =
    [
        new("PlayPause", "Tocar / pausar"),
        new("NextTrack", "Próxima faixa"),
        new("PreviousTrack", "Faixa anterior"),
        new("Stop", "Parar"),
        new("VolumeUp", "Volume +"),
        new("VolumeDown", "Volume −"),
        new("Mute", "Mudo"),
    ];

    public static IReadOnlyList<Choice<ActionKind>> ActionKinds { get; } =
    [
        new(ActionKind.None, "Nenhuma (comportamento normal)"),
        new(ActionKind.Keys, "Atalho de teclado"),
        new(ActionKind.KeySequence, "Sequência de atalhos"),
        new(ActionKind.MouseClick, "Clique de outro botão"),
        new(ActionKind.Launch, "Abrir programa, pasta ou site"),
        new(ActionKind.Media, "Mídia e volume"),
        new(ActionKind.Macro, "Macro"),
        new(ActionKind.Layer, "Trocar de camada"),
        new(ActionKind.Disable, "Desativar o botão"),
    ];

    /// <summary>Ações possíveis no clique longo e nas combinações (sem trocar de camada).</summary>
    public static IReadOnlyList<Choice<ActionKind>> SimpleActionKinds { get; } =
        [.. ActionKinds.Where(k => k.Value != ActionKind.Layer)];

    /// <summary>
    /// Modos do BOTÃO. Desde a Fase 5, repetir e ligar/desligar são escolhidos na macro
    /// (<see cref="MacroModes"/>); no botão sobra o normal e o clique curto/longo.
    /// </summary>
    public static IReadOnlyList<Choice<TriggerMode>> TriggerModes { get; } =
    [
        new(TriggerMode.Once, "Normal (uma macro repete se ela estiver configurada para repetir)"),
        new(TriggerMode.ShortLong, "Clique curto e clique longo"),
    ];

    public static IReadOnlyList<Choice<MacroMode>> MacroModes { get; } =
    [
        new(MacroMode.Once, "Sem repetição: roda uma vez a cada clique"),
        new(MacroMode.RepeatWhileHeld, "Repetir enquanto segura o botão"),
        new(MacroMode.Toggle, "Ligar/desligar: um clique liga a repetição, outro desliga"),
        new(MacroMode.Sequence, "Sequência: uma parte ao apertar, outra repetindo enquanto segura e outra ao soltar"),
    ];

    /// <summary>Os quatro modos da macro como cartões (título curto + explicação), no editor de macro.</summary>
    public static IReadOnlyList<ModeCard> MacroModeCards { get; } =
    [
        new(MacroMode.Once, "Uma vez", "Roda a macro inteira a cada clique.", "IconArrowRight"),
        new(MacroMode.RepeatWhileHeld, "Repetir enquanto segura", "Roda e repete até você soltar o botão.", "IconRepeat"),
        new(MacroMode.Toggle, "Ligar e desligar", "Um clique liga a repetição; o próximo desliga.", "IconPower"),
        new(MacroMode.Sequence, "Sequência", "Uma parte ao apertar, outra repetindo enquanto segura e outra ao soltar.", "IconSequence"),
    ];

    public static IReadOnlyList<Choice<LayerSwitchMode>> LayerModes { get; } =
    [
        new(LayerSwitchMode.Hold, "Segurar para ativar"),
        new(LayerSwitchMode.Toggle, "Alternar (liga / desliga)"),
    ];

    public static string ButtonName(MouseButton button) => button switch
    {
        MouseButton.Left => "Botão esquerdo",
        MouseButton.Right => "Botão direito",
        MouseButton.Middle => "Botão do meio (clique na roda)",
        MouseButton.XButton1 => "Lateral de trás (XButton1)",
        MouseButton.XButton2 => "Lateral da frente (XButton2)",
        MouseButton.WheelUp => "Roda para cima",
        MouseButton.WheelDown => "Roda para baixo",
        MouseButton.WheelLeft => "Roda para a esquerda",
        MouseButton.WheelRight => "Roda para a direita",
        _ => button.ToString(),
    };

    public static string ShortButtonName(MouseButton button) => button switch
    {
        MouseButton.Left => "Esquerdo",
        MouseButton.Right => "Direito",
        MouseButton.Middle => "Meio",
        MouseButton.XButton1 => "Lateral de trás",
        MouseButton.XButton2 => "Lateral da frente",
        MouseButton.WheelUp => "Roda ↑",
        MouseButton.WheelDown => "Roda ↓",
        MouseButton.WheelLeft => "Roda ←",
        MouseButton.WheelRight => "Roda →",
        _ => button.ToString(),
    };

    public static string ModeSuffix(TriggerMode mode) => mode == TriggerMode.ShortLong ? " · curto/longo" : "";

    public static string MacroModeSuffix(MacroMode mode) => mode switch
    {
        MacroMode.RepeatWhileHeld => " · repete segurando",
        MacroMode.Toggle => " · liga/desliga",
        MacroMode.Sequence => " · sequência",
        _ => "",
    };

    /// <summary>Chave do ícone do modo (Themes/Icons.xaml), usado na lista de macros.</summary>
    public static string MacroModeIcon(MacroMode mode) => mode switch
    {
        MacroMode.RepeatWhileHeld => "IconRepeat",
        MacroMode.Toggle => "IconPower",
        MacroMode.Sequence => "IconSequence",
        _ => "IconArrowRight",
    };

    /// <summary>Nome do botão nas legendas do desenho do mouse (curto, sem o nome técnico).</summary>
    public static string CalloutName(MouseButton button) => button switch
    {
        MouseButton.Left => "Botão esquerdo",
        MouseButton.Right => "Botão direito",
        MouseButton.Middle => "Botão do meio",
        MouseButton.XButton1 => "Lateral de trás",
        MouseButton.XButton2 => "Lateral da frente",
        MouseButton.WheelUp => "Roda para cima",
        MouseButton.WheelDown => "Roda para baixo",
        MouseButton.WheelLeft => "Roda para a esquerda",
        MouseButton.WheelRight => "Roda para a direita",
        _ => button.ToString(),
    };

    /// <summary>O que o botão faz sem nenhuma regra (o padrão do Windows).</summary>
    public static string DefaultBehavior(MouseButton button) => button switch
    {
        MouseButton.Left => "Clique esquerdo",
        MouseButton.Right => "Clique direito",
        MouseButton.Middle => "Clique do meio",
        MouseButton.XButton1 => "Voltar (padrão)",
        MouseButton.XButton2 => "Avançar (padrão)",
        MouseButton.WheelUp => "Rolar para cima",
        MouseButton.WheelDown => "Rolar para baixo",
        MouseButton.WheelLeft => "Rolar para a esquerda",
        MouseButton.WheelRight => "Rolar para a direita",
        _ => "Padrão",
    };

    /// <summary>"repeatWhileHeld" etc.: o nome do modo da macro como fica no arquivo (null = once).</summary>
    public static string? MacroModeToFile(MacroMode mode) =>
        mode == MacroMode.Once ? null : char.ToLowerInvariant(mode.ToString()[0]) + mode.ToString()[1..];

}
