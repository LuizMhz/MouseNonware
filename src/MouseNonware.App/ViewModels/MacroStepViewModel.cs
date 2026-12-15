using CommunityToolkit.Mvvm.ComponentModel;
using MouseNonware.Storage;

namespace MouseNonware.App.ViewModels;

public enum StepKind
{
    KeyDown,
    KeyUp,
    Click,
    MouseDown,
    MouseUp,
    Wheel,
    Delay,
    RandomDelay,
}

/// <summary>Um passo da macro, editável na tela. Guarda texto/números; a validação acontece ao aplicar.</summary>
public sealed partial class MacroStepViewModel : ObservableObject
{
    public MacroStepViewModel(StepKind kind) => Kind = kind;

    public StepKind Kind { get; }

    /// <summary>Todas as teclas conhecidas, para o ComboBox de tecla.</summary>
    public static IReadOnlyList<string> KeyNames { get; } =
        [.. Enum.GetNames<Engine.VirtualKey>().Where(n => n != nameof(Engine.VirtualKey.None))];

    public static IReadOnlyList<string> PhysicalButtons { get; } = ["Left", "Right", "Middle", "XButton1", "XButton2"];

    public static IReadOnlyList<string> WheelDirections { get; } = ["WheelUp", "WheelDown", "WheelLeft", "WheelRight"];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Description))]
    [NotifyPropertyChangedFor(nameof(KeyText))]
    public partial string Key { get; set; } = "A";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Description))]
    [NotifyPropertyChangedFor(nameof(PhysicalButton))]
    [NotifyPropertyChangedFor(nameof(WheelDirection))]
    public partial string Button { get; set; } = "Left";

    // Propriedades "de tela" para as caixas de seleção.
    // Quando uma página sai da tela (ou a lista de opções muda), o WPF às vezes escreve null de volta
    // no item escolhido: isso apagaria o valor do passo e marcaria a macro como alterada sem o usuário
    // mexer. Estas propriedades ignoram null/vazio; o valor de verdade continua em Key e Button.

    /// <summary>Tecla, para o ComboBox editável (aceita nomes digitados).</summary>
    public string KeyText
    {
        get => Key;
        set
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                Key = value.Trim();
            }
        }
    }

    /// <summary>Botão físico, ou null quando o valor atual não é um botão (ex.: passo de roda).</summary>
    public string? PhysicalButton
    {
        get => PhysicalButtons.Contains(Button) ? Button : null;
        set
        {
            if (value is not null)
            {
                Button = value;
            }
        }
    }

    /// <summary>Direção da roda, ou null quando o valor atual não é da roda.</summary>
    public string? WheelDirection
    {
        get => WheelDirections.Contains(Button) ? Button : null;
        set
        {
            if (value is not null)
            {
                Button = value;
            }
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Description))]
    public partial int Ms { get; set; } = 50;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Description))]
    public partial int MinMs { get; set; } = 20;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Description))]
    public partial int MaxMs { get; set; } = 60;

    public bool UsesKey => Kind is StepKind.KeyDown or StepKind.KeyUp;

    public bool UsesButton => Kind is StepKind.Click or StepKind.MouseDown or StepKind.MouseUp;

    public bool UsesWheel => Kind == StepKind.Wheel;

    public bool UsesDelay => Kind == StepKind.Delay;

    public bool UsesRandomDelay => Kind == StepKind.RandomDelay;

    /// <summary>Texto do passo na lista (o ícone vem de <see cref="IconKey"/>).</summary>
    public string Description => Kind switch
    {
        StepKind.KeyDown => $"Apertar {Key}",
        StepKind.KeyUp => $"Soltar {Key}",
        StepKind.Click => $"Clique {ButtonText(Button)}",
        StepKind.MouseDown => $"Apertar botão {ButtonText(Button)}",
        StepKind.MouseUp => $"Soltar botão {ButtonText(Button)}",
        StepKind.Wheel => ButtonText(Button),
        StepKind.Delay => $"Esperar {Ms} ms",
        _ => $"Esperar {MinMs}–{MaxMs} ms (sorteado)",
    };

    /// <summary>Ícone do passo (chave em Themes/Icons.xaml).</summary>
    public string IconKey => Kind switch
    {
        StepKind.KeyDown or StepKind.MouseDown => "IconKeyDown",
        StepKind.KeyUp or StepKind.MouseUp => "IconKeyUp",
        StepKind.Click => "IconPointer",
        StepKind.Wheel => "IconWheel",
        StepKind.Delay => "IconClock",
        _ => "IconDice",
    };

    private static string ButtonText(string button) => button switch
    {
        "Left" => "esquerdo",
        "Right" => "direito",
        "Middle" => "do meio",
        "XButton1" => "lateral de trás",
        "XButton2" => "lateral da frente",
        "WheelUp" => "Roda para cima",
        "WheelDown" => "Roda para baixo",
        "WheelLeft" => "Roda para a esquerda",
        "WheelRight" => "Roda para a direita",
        _ => button,
    };

    public static MacroStepViewModel FromDocument(MacroStepDocument document) => document switch
    {
        KeyDownStepDocument s => new(StepKind.KeyDown) { Key = s.Key },
        KeyUpStepDocument s => new(StepKind.KeyUp) { Key = s.Key },
        ClickStepDocument s => new(StepKind.Click) { Button = s.Button },
        MouseDownStepDocument s => new(StepKind.MouseDown) { Button = s.Button },
        MouseUpStepDocument s => new(StepKind.MouseUp) { Button = s.Button },
        WheelStepDocument s => new(StepKind.Wheel) { Button = s.Button },
        DelayStepDocument s => new(StepKind.Delay) { Ms = s.Ms },
        RandomDelayStepDocument s => new(StepKind.RandomDelay) { MinMs = s.MinMs, MaxMs = s.MaxMs },
        _ => throw new NotSupportedException(document.GetType().Name),
    };

    public static MacroStepViewModel CreateDefault(StepKind kind) => kind switch
    {
        StepKind.Wheel => new(kind) { Button = "WheelDown" },
        _ => new(kind),
    };

    public MacroStepDocument ToDocument() => Kind switch
    {
        StepKind.KeyDown => new KeyDownStepDocument { Key = Key },
        StepKind.KeyUp => new KeyUpStepDocument { Key = Key },
        StepKind.Click => new ClickStepDocument { Button = Button },
        StepKind.MouseDown => new MouseDownStepDocument { Button = Button },
        StepKind.MouseUp => new MouseUpStepDocument { Button = Button },
        StepKind.Wheel => new WheelStepDocument { Button = Button },
        StepKind.Delay => new DelayStepDocument { Ms = Ms },
        _ => new RandomDelayStepDocument { MinMs = MinMs, MaxMs = MaxMs },
    };
}
