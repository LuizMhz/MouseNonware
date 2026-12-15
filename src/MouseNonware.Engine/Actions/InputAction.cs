using System.Collections.Immutable;
using MouseNonware.Engine.Macros;

namespace MouseNonware.Engine.Actions;

/// <summary>
/// Algo que o app faz quando um gatilho dispara. Objetos imutáveis, criados ao carregar
/// a configuração: o hook só passa a REFERÊNCIA adiante, sem alocar nada.
/// </summary>
public abstract record InputAction
{
    /// <summary>Descrição curta para a interface, ex.: "Teclas Ctrl+C".</summary>
    public abstract string Describe();
}

/// <summary>Aperta e solta uma combinação de teclas (inclui teclas de mídia, como VolumeUp).</summary>
public sealed record KeyChordAction(KeyChord Chord) : InputAction
{
    public override string Describe() => $"Teclas {Chord}";
}

/// <summary>Digita várias combinações em sequência, ex.: Ctrl+A, depois Ctrl+C.</summary>
/// <param name="Gap">Espera entre uma combinação e a próxima (alguns programas perdem teclas rápidas demais).</param>
public sealed record KeySequenceAction(ImmutableArray<KeyChord> Chords, TimeSpan Gap) : InputAction
{
    public static readonly TimeSpan DefaultGap = TimeSpan.FromMilliseconds(20);

    public override string Describe() => $"Sequência {string.Join(", ", Chords)}";
}

/// <summary>Clica um botão do mouse (ou gira um degrau da roda).</summary>
public sealed record MouseClickAction(MouseButton Button) : InputAction
{
    public override string Describe() => $"Clique: {Button.DisplayName()}";
}

/// <summary>Abre um programa, arquivo, pasta ou URL (como dar dois cliques nele no Explorer).</summary>
public sealed record LaunchAction(string Target, string? Arguments) : InputAction
{
    public override string Describe() => $"Abrir {Target}";
}

public enum MediaCommand
{
    PlayPause,
    NextTrack,
    PreviousTrack,
    Stop,
    VolumeUp,
    VolumeDown,
    Mute,
}

/// <summary>Controle de mídia (tocar/pausar, volume...). Usa as teclas de mídia do Windows.</summary>
public sealed record MediaAction(MediaCommand Command) : InputAction
{
    public VirtualKey Key => Command switch
    {
        MediaCommand.PlayPause => VirtualKey.MediaPlayPause,
        MediaCommand.NextTrack => VirtualKey.MediaNextTrack,
        MediaCommand.PreviousTrack => VirtualKey.MediaPrevTrack,
        MediaCommand.Stop => VirtualKey.MediaStop,
        MediaCommand.VolumeUp => VirtualKey.VolumeUp,
        MediaCommand.VolumeDown => VirtualKey.VolumeDown,
        _ => VirtualKey.VolumeMute,
    };

    public override string Describe() => Command switch
    {
        MediaCommand.PlayPause => "Mídia: tocar/pausar",
        MediaCommand.NextTrack => "Mídia: próxima faixa",
        MediaCommand.PreviousTrack => "Mídia: faixa anterior",
        MediaCommand.Stop => "Mídia: parar",
        MediaCommand.VolumeUp => "Volume +",
        MediaCommand.VolumeDown => "Volume −",
        _ => "Mudo",
    };
}

/// <summary>Desativa o botão: o clique é engolido e nada acontece.</summary>
public sealed record DisableAction : InputAction
{
    public static DisableAction Instance { get; } = new();

    public override string Describe() => "Desativado";
}

/// <summary>Executa uma macro (lista de passos com esperas).</summary>
public sealed record MacroAction(Macro Macro) : InputAction
{
    public override string Describe() => $"Macro \"{Macro.Name}\"";
}

/// <summary>Como um botão ou atalho troca de camada.</summary>
public enum LayerSwitchMode
{
    /// <summary>A camada fica ativa só enquanto o botão/atalho estiver segurado.</summary>
    Hold,

    /// <summary>Cada aperto liga a camada; o próximo volta para a base.</summary>
    Toggle,
}

/// <summary>
/// Troca a camada ativa do perfil. Diferente das outras ações, ela não vai para a fila: o
/// próprio roteador a aplica, na thread do hook, para o PRÓXIMO clique já usar a camada nova.
/// </summary>
/// <param name="LayerIndex">Posição da camada no perfil (0 = base). Resolvida ao carregar a configuração.</param>
public sealed record LayerAction(int LayerIndex, string LayerName, LayerSwitchMode Mode) : InputAction
{
    public override string Describe() =>
        $"Camada \"{LayerName}\" ({(Mode == LayerSwitchMode.Hold ? "segurar" : "alternar")})";
}
