using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;

namespace MouseNonware.Engine;

/// <summary>
/// Uma combinação de teclas, como <c>Ctrl+C</c> ou <c>Ctrl+Shift+Esc</c>.
/// </summary>
/// <remarks>
/// As teclas ficam na ordem em que devem ser APERTADAS. Para soltar, usa-se a ordem inversa
/// (a última apertada é a primeira solta), como uma pessoa faria.
/// O texto aceita apelidos comuns (Ctrl, Alt, Win, Esc, PgUp...) e ignora maiúsculas/minúsculas.
/// </remarks>
public sealed class KeyChord : IEquatable<KeyChord>
{
    /// <summary>Limite de teclas numa combinação (evita configurações absurdas).</summary>
    public const int MaxKeys = 8;

    private static readonly FrozenDictionary<string, VirtualKey> Aliases =
        new Dictionary<string, VirtualKey>(StringComparer.OrdinalIgnoreCase)
        {
            ["Ctrl"] = VirtualKey.LControl,
            ["Control"] = VirtualKey.LControl,
            ["Shift"] = VirtualKey.LShift,
            ["Alt"] = VirtualKey.LAlt,
            ["Win"] = VirtualKey.LWin,
            ["Windows"] = VirtualKey.LWin,
            ["Esc"] = VirtualKey.Escape,
            ["Return"] = VirtualKey.Enter,
            ["Backspace"] = VirtualKey.Back,
            ["Del"] = VirtualKey.Delete,
            ["Ins"] = VirtualKey.Insert,
            ["PgUp"] = VirtualKey.PageUp,
            ["PgDn"] = VirtualKey.PageDown,
            ["PrtSc"] = VirtualKey.PrintScreen,
            ["Break"] = VirtualKey.Pause,
            ["Menu"] = VirtualKey.Apps,
            ["PlayPause"] = VirtualKey.MediaPlayPause,
            ["NextTrack"] = VirtualKey.MediaNextTrack,
            ["PrevTrack"] = VirtualKey.MediaPrevTrack,
            ["Mute"] = VirtualKey.VolumeMute,
            ["Plus"] = VirtualKey.OemPlus,
            ["Minus"] = VirtualKey.OemMinus,
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private KeyChord(ImmutableArray<VirtualKey> keys) => Keys = keys;

    /// <summary>Teclas na ordem de apertar.</summary>
    public ImmutableArray<VirtualKey> Keys { get; }

    public static KeyChord Of(params VirtualKey[] keys)
    {
        string? error = Validate(keys);
        if (error is not null)
        {
            throw new ArgumentException(error, nameof(keys));
        }

        return new KeyChord([.. keys]);
    }

    public static KeyChord Parse(string text) =>
        TryParse(text, out KeyChord? chord, out string? error) ? chord : throw new FormatException(error);

    /// <summary>Converte um texto como "Ctrl+Shift+T" numa combinação.</summary>
    /// <param name="error">Mensagem em português explicando o problema, se houver.</param>
    public static bool TryParse(
        string? text,
        [NotNullWhen(true)] out KeyChord? chord,
        [NotNullWhen(false)] out string? error)
    {
        chord = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            error = "A combinação de teclas está vazia.";
            return false;
        }

        string[] tokens = text.Split('+', StringSplitOptions.TrimEntries);
        var keys = new List<VirtualKey>(tokens.Length);
        foreach (string token in tokens)
        {
            if (!TryParseKey(token, out VirtualKey key))
            {
                error = token.Length == 0
                    ? $"\"{text}\" tem um '+' sobrando. Para a tecla de mais, use \"Plus\"."
                    : $"Tecla desconhecida: \"{token}\".";
                return false;
            }

            keys.Add(key);
        }

        error = Validate(keys);
        if (error is not null)
        {
            return false;
        }

        chord = new KeyChord([.. keys]);
        return true;
    }

    /// <summary>Converte UMA tecla ("C", "Ctrl", "F5", "VolumeUp", "7").</summary>
    public static bool TryParseKey(string token, out VirtualKey key)
    {
        key = VirtualKey.None;
        if (token.Length == 0)
        {
            return false;
        }

        if (Aliases.TryGetValue(token, out key))
        {
            return true;
        }

        // Um único dígito vira a tecla da linha de cima ("1" -> D1).
        if (token.Length == 1 && char.IsAsciiDigit(token[0]))
        {
            key = (VirtualKey)((int)VirtualKey.D0 + (token[0] - '0'));
            return true;
        }

        // Enum.TryParse aceitaria "65" como número; só aceitamos NOMES.
        if (char.IsAsciiDigit(token[0]) || token[0] == '-')
        {
            return false;
        }

        return Enum.TryParse(token, ignoreCase: true, out key)
            && Enum.IsDefined(key)
            && key != VirtualKey.None;
    }

    private static string? Validate(IReadOnlyCollection<VirtualKey> keys)
    {
        if (keys.Count == 0)
        {
            return "A combinação de teclas está vazia.";
        }

        if (keys.Count > MaxKeys)
        {
            return $"Uma combinação pode ter no máximo {MaxKeys} teclas.";
        }

        if (keys.Distinct().Count() != keys.Count)
        {
            return "A combinação repete a mesma tecla.";
        }

        return keys.Any(k => k == VirtualKey.None || !Enum.IsDefined(k)) ? "A combinação tem uma tecla inválida." : null;
    }

    /// <summary>Nome curto e amigável de uma tecla ("Ctrl", "1", "F5").</summary>
    public static string KeyDisplayName(VirtualKey key) => key switch
    {
        VirtualKey.LControl => "Ctrl",
        VirtualKey.LShift => "Shift",
        VirtualKey.LAlt => "Alt",
        VirtualKey.LWin => "Win",
        >= VirtualKey.D0 and <= VirtualKey.D9 => ((char)('0' + (key - VirtualKey.D0))).ToString(),
        _ => key.ToString(),
    };

    /// <summary>
    /// Confere se a combinação serve como atalho GLOBAL (RegisterHotKey): pelo menos um
    /// modificador (Ctrl/Alt/Shift/Win) e exatamente uma tecla comum. Exigir um modificador
    /// evita que o atalho "roube" uma tecla do dia a dia de todos os programas.
    /// </summary>
    public bool TryGetHotkeyKey(out VirtualKey mainKey, out string? error)
    {
        mainKey = default;
        int mainCount = 0;
        bool hasModifier = false;
        foreach (VirtualKey key in Keys)
        {
            if (key.IsModifier())
            {
                hasModifier = true;
            }
            else
            {
                mainKey = key;
                mainCount++;
            }
        }

        if (mainCount != 1 || !hasModifier)
        {
            error = $"\"{this}\" não serve como atalho: use um ou mais modificadores (Ctrl/Alt/Shift/Win) e UMA tecla.";
            return false;
        }

        error = null;
        return true;
    }

    public override string ToString() => string.Join('+', Keys.Select(KeyDisplayName));

    public bool Equals(KeyChord? other) => other is not null && Keys.SequenceEqual(other.Keys);

    public override bool Equals(object? obj) => Equals(obj as KeyChord);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (VirtualKey key in Keys)
        {
            hash.Add(key);
        }

        return hash.ToHashCode();
    }
}
