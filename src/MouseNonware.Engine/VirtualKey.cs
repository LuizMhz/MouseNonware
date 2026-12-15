namespace MouseNonware.Engine;

/// <summary>
/// Códigos de tecla virtual (Virtual-Key codes) do Windows.
/// </summary>
/// <remarks>
/// Os VALORES são os mesmos da documentação da Microsoft ("Virtual-Key Codes"), mas este
/// enum não depende de nenhuma API Win32: é só uma lista de números com nomes legíveis.
/// Assim a Engine continua testável fora do Windows, e a camada Input converte direto.
/// </remarks>
public enum VirtualKey : ushort
{
    None = 0x00,

    // Edição e navegação
    Back = 0x08,
    Tab = 0x09,
    Enter = 0x0D,
    Pause = 0x13,
    CapsLock = 0x14,
    Escape = 0x1B,
    Space = 0x20,
    PageUp = 0x21,
    PageDown = 0x22,
    End = 0x23,
    Home = 0x24,
    Left = 0x25,
    Up = 0x26,
    Right = 0x27,
    Down = 0x28,
    PrintScreen = 0x2C,
    Insert = 0x2D,
    Delete = 0x2E,

    // Números da linha de cima
    D0 = 0x30, D1 = 0x31, D2 = 0x32, D3 = 0x33, D4 = 0x34,
    D5 = 0x35, D6 = 0x36, D7 = 0x37, D8 = 0x38, D9 = 0x39,

    // Letras
    A = 0x41, B = 0x42, C = 0x43, D = 0x44, E = 0x45, F = 0x46, G = 0x47,
    H = 0x48, I = 0x49, J = 0x4A, K = 0x4B, L = 0x4C, M = 0x4D, N = 0x4E,
    O = 0x4F, P = 0x50, Q = 0x51, R = 0x52, S = 0x53, T = 0x54, U = 0x55,
    V = 0x56, W = 0x57, X = 0x58, Y = 0x59, Z = 0x5A,

    LWin = 0x5B,
    RWin = 0x5C,
    Apps = 0x5D,

    // Teclado numérico
    NumPad0 = 0x60, NumPad1 = 0x61, NumPad2 = 0x62, NumPad3 = 0x63, NumPad4 = 0x64,
    NumPad5 = 0x65, NumPad6 = 0x66, NumPad7 = 0x67, NumPad8 = 0x68, NumPad9 = 0x69,
    Multiply = 0x6A,
    Add = 0x6B,
    Subtract = 0x6D,
    Decimal = 0x6E,
    Divide = 0x6F,

    // Teclas de função
    F1 = 0x70, F2 = 0x71, F3 = 0x72, F4 = 0x73, F5 = 0x74, F6 = 0x75,
    F7 = 0x76, F8 = 0x77, F9 = 0x78, F10 = 0x79, F11 = 0x7A, F12 = 0x7B,
    F13 = 0x7C, F14 = 0x7D, F15 = 0x7E, F16 = 0x7F, F17 = 0x80, F18 = 0x81,
    F19 = 0x82, F20 = 0x83, F21 = 0x84, F22 = 0x85, F23 = 0x86, F24 = 0x87,

    NumLock = 0x90,
    ScrollLock = 0x91,

    // Modificadores com lado (o Windows distingue esquerdo e direito)
    LShift = 0xA0,
    RShift = 0xA1,
    LControl = 0xA2,
    RControl = 0xA3,
    LAlt = 0xA4,
    RAlt = 0xA5,

    // Navegador, volume e mídia
    BrowserBack = 0xA6,
    BrowserForward = 0xA7,
    BrowserRefresh = 0xA8,
    BrowserStop = 0xA9,
    BrowserSearch = 0xAA,
    BrowserFavorites = 0xAB,
    BrowserHome = 0xAC,
    VolumeMute = 0xAD,
    VolumeDown = 0xAE,
    VolumeUp = 0xAF,
    MediaNextTrack = 0xB0,
    MediaPrevTrack = 0xB1,
    MediaStop = 0xB2,
    MediaPlayPause = 0xB3,
    LaunchMail = 0xB4,
    LaunchMediaSelect = 0xB5,
    LaunchApp1 = 0xB6,
    LaunchApp2 = 0xB7,

    // Teclas "OEM" (dependem do layout; nomes pelo teclado americano)
    OemSemicolon = 0xBA,
    OemPlus = 0xBB,
    OemComma = 0xBC,
    OemMinus = 0xBD,
    OemPeriod = 0xBE,
    OemQuestion = 0xBF,
    OemTilde = 0xC0,
    AbntC1 = 0xC1,
    AbntC2 = 0xC2,
    OemOpenBrackets = 0xDB,
    OemPipe = 0xDC,
    OemCloseBrackets = 0xDD,
    OemQuotes = 0xDE,
    OemBackslash = 0xE2,
}

public static class VirtualKeys
{
    /// <summary>Ctrl, Shift, Alt ou Win (de qualquer lado).</summary>
    public static bool IsModifier(this VirtualKey key) => key is
        VirtualKey.LControl or VirtualKey.RControl or
        VirtualKey.LShift or VirtualKey.RShift or
        VirtualKey.LAlt or VirtualKey.RAlt or
        VirtualKey.LWin or VirtualKey.RWin;

    /// <summary>
    /// Teclas de mídia, volume, navegador e "launch". Elas não têm scan code fixo no teclado
    /// padrão, então a camada Input as envia pelo código virtual em vez do scan code.
    /// </summary>
    public static bool IsMediaOrBrowserKey(this VirtualKey key) =>
        key is >= VirtualKey.BrowserBack and <= VirtualKey.LaunchApp2;
}
