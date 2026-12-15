using MouseNonware.Engine;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace MouseNonware.Input;

/// <summary>
/// Atalho global (RegisterHotKey) já convertido para o formato do Windows. Usado pelo atalho de
/// emergência e, desde a Fase 3, pelos atalhos de camada.
/// </summary>
public sealed class GlobalHotkey
{
    private GlobalHotkey(HOT_KEY_MODIFIERS modifiers, VirtualKey key, string text)
    {
        Modifiers = modifiers;
        Key = key;
        Text = text;
    }

    internal HOT_KEY_MODIFIERS Modifiers { get; }

    public VirtualKey Key { get; }

    public string Text { get; }

    /// <summary>
    /// Aceita combinações como "Ctrl+Alt+Pause": um ou mais modificadores e UMA tecla comum.
    /// Exige pelo menos um modificador, para o atalho não roubar uma tecla do dia a dia.
    /// </summary>
    public static bool TryParse(string? text, out GlobalHotkey? hotkey, out string? error)
    {
        hotkey = null;
        return KeyChord.TryParse(text, out KeyChord? chord, out error) && TryFromChord(chord, out hotkey, out error);
    }

    public static bool TryFromChord(KeyChord chord, out GlobalHotkey? hotkey, out string? error)
    {
        hotkey = null;
        if (!chord.TryGetHotkeyKey(out VirtualKey mainKey, out error))
        {
            return false;
        }

        HOT_KEY_MODIFIERS modifiers = 0;
        foreach (VirtualKey key in chord.Keys)
        {
            modifiers |= key switch
            {
                VirtualKey.LControl or VirtualKey.RControl => HOT_KEY_MODIFIERS.MOD_CONTROL,
                VirtualKey.LAlt or VirtualKey.RAlt => HOT_KEY_MODIFIERS.MOD_ALT,
                VirtualKey.LShift or VirtualKey.RShift => HOT_KEY_MODIFIERS.MOD_SHIFT,
                VirtualKey.LWin or VirtualKey.RWin => HOT_KEY_MODIFIERS.MOD_WIN,
                _ => 0,
            };
        }

        // MOD_NOREPEAT: segurar o atalho não gera vários WM_HOTKEY seguidos.
        hotkey = new GlobalHotkey(modifiers | HOT_KEY_MODIFIERS.MOD_NOREPEAT, mainKey, chord.ToString());
        return true;
    }
}
