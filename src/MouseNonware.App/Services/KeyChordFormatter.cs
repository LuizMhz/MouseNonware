using MouseNonware.Engine;

namespace MouseNonware.App.Services;

/// <summary>Transforma "teclas apertadas agora" no texto de atalho que o arquivo entende ("Ctrl+Shift+K").</summary>
public static class KeyChordFormatter
{
    private const int VkCancel = 0x03;

    /// <param name="virtualKey">Código da tecla principal no Windows (VK_...).</param>
    /// <returns>Nulo se a tecla não tem nome conhecido.</returns>
    public static string? Format(bool ctrl, bool alt, bool shift, bool win, int virtualKey)
    {
        // Com Ctrl segurado, o Windows entrega a tecla Pause como "Cancel" (Break): volta a ser Pause.
        if (virtualKey == VkCancel)
        {
            virtualKey = (int)VirtualKey.Pause;
        }

        var key = (VirtualKey)virtualKey;
        if (virtualKey <= 0 || virtualKey > ushort.MaxValue || !Enum.IsDefined(key) || key == VirtualKey.None || key.IsModifier())
        {
            return null;
        }

        var parts = new List<string>(5);
        if (ctrl)
        {
            parts.Add("Ctrl");
        }

        if (alt)
        {
            parts.Add("Alt");
        }

        if (shift)
        {
            parts.Add("Shift");
        }

        if (win)
        {
            parts.Add("Win");
        }

        parts.Add(KeyChord.KeyDisplayName(key));
        return string.Join('+', parts);
    }
}
