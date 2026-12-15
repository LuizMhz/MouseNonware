namespace MouseNonware.Engine;

public enum SyntheticInputKind : byte
{
    KeyDown,
    KeyUp,
    MouseDown,
    MouseUp,
    /// <summary>Um degrau da roda na direção de <see cref="SyntheticInput.Button"/>.</summary>
    Wheel,
}

/// <summary>
/// Um único evento de entrada que a Engine quer simular (apertar tecla, soltar botão...).
/// A camada Input converte cada um em uma estrutura INPUT do SendInput.
/// </summary>
public readonly record struct SyntheticInput(SyntheticInputKind Kind, VirtualKey Key, MouseButton Button)
{
    public static SyntheticInput KeyDown(VirtualKey key) => new(SyntheticInputKind.KeyDown, key, MouseButton.None);

    public static SyntheticInput KeyUp(VirtualKey key) => new(SyntheticInputKind.KeyUp, key, MouseButton.None);

    public static SyntheticInput MouseDown(MouseButton button) => new(SyntheticInputKind.MouseDown, VirtualKey.None, button);

    public static SyntheticInput MouseUp(MouseButton button) => new(SyntheticInputKind.MouseUp, VirtualKey.None, button);

    public static SyntheticInput WheelStep(MouseButton direction) => new(SyntheticInputKind.Wheel, VirtualKey.None, direction);
}

/// <summary>Monta sequências de entrada prontas a partir de ações.</summary>
public static class InputSequences
{
    /// <summary>Maior sequência que <see cref="Tap(KeyChord, Span{SyntheticInput})"/> pode gerar.</summary>
    public const int MaxTapLength = KeyChord.MaxKeys * 2;

    /// <summary>
    /// "Toca" a combinação: aperta as teclas na ordem e solta na ordem INVERSA.
    /// Ex.: Ctrl+Shift+T = Ctrl↓ Shift↓ T↓ T↑ Shift↑ Ctrl↑.
    /// </summary>
    /// <returns>Quantos itens foram escritos em <paramref name="destination"/>.</returns>
    public static int Tap(KeyChord chord, Span<SyntheticInput> destination)
    {
        int n = 0;
        foreach (VirtualKey key in chord.Keys)
        {
            destination[n++] = SyntheticInput.KeyDown(key);
        }

        for (int i = chord.Keys.Length - 1; i >= 0; i--)
        {
            destination[n++] = SyntheticInput.KeyUp(chord.Keys[i]);
        }

        return n;
    }

    /// <summary>Clique completo de um botão, ou um degrau da roda.</summary>
    public static int Click(MouseButton button, Span<SyntheticInput> destination)
    {
        if (button.IsWheel())
        {
            destination[0] = SyntheticInput.WheelStep(button);
            return 1;
        }

        destination[0] = SyntheticInput.MouseDown(button);
        destination[1] = SyntheticInput.MouseUp(button);
        return 2;
    }
}
