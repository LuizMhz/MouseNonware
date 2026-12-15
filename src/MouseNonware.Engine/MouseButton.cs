namespace MouseNonware.Engine;

/// <summary>
/// "Gatilhos" do mouse que o app entende: os 5 botões e as 4 direções da roda.
/// </summary>
/// <remarks>
/// A roda é tratada como gatilho porque cada "notch" (degrau) chega como um evento isolado,
/// sem par apertar/soltar. Os valores numéricos são usados como índice de arrays
/// (veja <see cref="MouseButtons.Count"/>), então não mude a ordem sem revisar o código.
/// </remarks>
public enum MouseButton : byte
{
    None = 0,
    Left = 1,
    Right = 2,
    Middle = 3,
    XButton1 = 4,
    XButton2 = 5,
    WheelUp = 6,
    WheelDown = 7,
    WheelLeft = 8,
    WheelRight = 9,
}

/// <summary>O que aconteceu com o gatilho.</summary>
public enum MouseTransition : byte
{
    /// <summary>Botão apertado.</summary>
    Down,
    /// <summary>Botão solto.</summary>
    Up,
    /// <summary>Um degrau da roda (vertical ou horizontal).</summary>
    Wheel,
}

/// <summary>Resposta do roteador para o hook: deixar o evento seguir ou engoli-lo.</summary>
public enum HookDecision : byte
{
    Pass,
    Block,
}

/// <summary>
/// Um evento de mouse já traduzido da Win32 para termos da Engine.
/// É um <c>struct</c> para não alocar memória dentro do callback do hook.
/// </summary>
/// <param name="Button">Botão ou direção da roda.</param>
/// <param name="Transition">Apertou, soltou ou girou a roda.</param>
/// <param name="WheelDelta">Delta da roda com sinal (múltiplos de 120 num mouse comum). Zero para botões.</param>
/// <param name="IsInjected">O Windows marcou o evento como simulado (LLMHF_INJECTED).</param>
/// <param name="IsOwnInjection">O evento foi simulado pelo próprio MouseNonware (assinatura em dwExtraInfo).</param>
public readonly record struct MouseInputEvent(
    MouseButton Button,
    MouseTransition Transition,
    short WheelDelta,
    bool IsInjected,
    bool IsOwnInjection);

public static class MouseButtons
{
    /// <summary>Tamanho dos arrays indexados por <see cref="MouseButton"/>.</summary>
    public const int Count = 10;

    public static bool IsWheel(this MouseButton button) => button >= MouseButton.WheelUp;

    /// <summary>Botão físico de verdade (tem apertar e soltar).</summary>
    public static bool IsPhysical(this MouseButton button) =>
        button is >= MouseButton.Left and <= MouseButton.XButton2;

    /// <summary>Nome amigável em português, usado na interface.</summary>
    public static string DisplayName(this MouseButton button) => button switch
    {
        MouseButton.Left => "Esquerdo",
        MouseButton.Right => "Direito",
        MouseButton.Middle => "Meio",
        MouseButton.XButton1 => "Lateral X1 (voltar)",
        MouseButton.XButton2 => "Lateral X2 (avançar)",
        MouseButton.WheelUp => "Roda para cima",
        MouseButton.WheelDown => "Roda para baixo",
        MouseButton.WheelLeft => "Roda para a esquerda",
        MouseButton.WheelRight => "Roda para a direita",
        _ => "Nenhum",
    };
}
