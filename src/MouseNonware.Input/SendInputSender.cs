using System.ComponentModel;
using System.Runtime.InteropServices;
using MouseNonware.Engine;
using MouseNonware.Engine.Abstractions;
using Windows.Win32;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace MouseNonware.Input;

/// <summary>
/// Implementação real do <see cref="IInputSender"/> usando a API SendInput.
/// </summary>
/// <remarks>
/// <para><b>Scan codes:</b> muitos jogos e alguns programas leem o "scan code" (o código
/// físico da tecla) e ignoram o código virtual. Por isso as teclas comuns são enviadas
/// com KEYEVENTF_SCANCODE. O scan code vem de MapVirtualKey(MAPVK_VK_TO_VSC_EX), que
/// também informa se a tecla é "estendida" (prefixo 0xE0: setas, Insert, Delete, Ctrl e Alt
/// da direita, Win...). Sem a flag KEYEVENTF_EXTENDEDKEY, a seta para cima viraria o 8 do
/// teclado numérico, por exemplo.</para>
/// <para><b>Teclas de mídia</b> (volume, tocar/pausar) não têm scan code no teclado padrão,
/// então vão pelo código virtual.</para>
/// <para><b>Atomicidade:</b> todo o lote vai numa única chamada de SendInput, então o
/// Windows não mistura teclas reais do usuário no meio de um Ctrl+C simulado.</para>
/// <para><b>Assinatura:</b> todo evento leva <see cref="InjectionSignature.Value"/> em
/// dwExtraInfo, para o nosso hook reconhecê-lo e não remapeá-lo de novo.</para>
/// </remarks>
public sealed class SendInputSender : IInputSender
{
    private const int StackLimit = 32;

    public unsafe void Send(ReadOnlySpan<SyntheticInput> inputs)
    {
        if (inputs.IsEmpty)
        {
            return;
        }

        Span<INPUT> buffer = inputs.Length <= StackLimit
            ? stackalloc INPUT[StackLimit]
            : new INPUT[inputs.Length];
        buffer = buffer[..inputs.Length];

        for (int i = 0; i < inputs.Length; i++)
        {
            buffer[i] = Convert(inputs[i]);
        }

        uint sent = PInvoke.SendInput(buffer, sizeof(INPUT));
        if (sent != (uint)inputs.Length)
        {
            // Causa mais comum: a janela em foco roda como administrador e nós não (UIPI).
            throw new Win32Exception(
                Marshal.GetLastPInvokeError(),
                $"SendInput aceitou {sent} de {inputs.Length} eventos. A janela em foco pode estar rodando como administrador.");
        }
    }

    private static INPUT Convert(SyntheticInput input) => input.Kind switch
    {
        SyntheticInputKind.KeyDown => Keyboard(input.Key, keyUp: false),
        SyntheticInputKind.KeyUp => Keyboard(input.Key, keyUp: true),
        SyntheticInputKind.MouseDown => MouseButtonEvent(input.Button, down: true),
        SyntheticInputKind.MouseUp => MouseButtonEvent(input.Button, down: false),
        SyntheticInputKind.Wheel => Wheel(input.Button),
        _ => throw new ArgumentOutOfRangeException(nameof(input), input.Kind, "Tipo de entrada desconhecido."),
    };

    private static INPUT Keyboard(VirtualKey key, bool keyUp)
    {
        var input = new INPUT { type = INPUT_TYPE.INPUT_KEYBOARD };
        ref KEYBDINPUT ki = ref input.Anonymous.ki;
        ki.dwExtraInfo = InjectionSignature.Value;
        KEYBD_EVENT_FLAGS upFlag = keyUp ? KEYBD_EVENT_FLAGS.KEYEVENTF_KEYUP : 0;

        // Pause usa uma sequência de scan code especial (E1 1D 45); pelo código virtual é mais confiável.
        uint scan = key.IsMediaOrBrowserKey() || key == VirtualKey.Pause
            ? 0
            : PInvoke.MapVirtualKey((uint)key, MAP_VIRTUAL_KEY_TYPE.MAPVK_VK_TO_VSC_EX);

        if (scan == 0)
        {
            // Envio pelo código virtual: o Windows descobre o resto.
            ki.wVk = (VIRTUAL_KEY)(ushort)key;
            ki.dwFlags = upFlag;
            return input;
        }

        // Envio pelo scan code. O byte alto (0xE0 ou 0xE1) indica tecla estendida.
        ki.wScan = (ushort)(scan & 0xFF);
        ki.dwFlags = KEYBD_EVENT_FLAGS.KEYEVENTF_SCANCODE | upFlag;
        if ((scan & 0xFF00) is 0xE000 or 0xE100)
        {
            ki.dwFlags |= KEYBD_EVENT_FLAGS.KEYEVENTF_EXTENDEDKEY;
        }

        return input;
    }

    private static INPUT MouseButtonEvent(MouseButton button, bool down)
    {
        var input = new INPUT { type = INPUT_TYPE.INPUT_MOUSE };
        ref MOUSEINPUT mi = ref input.Anonymous.mi;
        mi.dwExtraInfo = InjectionSignature.Value;
        (mi.dwFlags, mi.mouseData) = button switch
        {
            MouseButton.Left => (down ? MOUSE_EVENT_FLAGS.MOUSEEVENTF_LEFTDOWN : MOUSE_EVENT_FLAGS.MOUSEEVENTF_LEFTUP, 0u),
            MouseButton.Right => (down ? MOUSE_EVENT_FLAGS.MOUSEEVENTF_RIGHTDOWN : MOUSE_EVENT_FLAGS.MOUSEEVENTF_RIGHTUP, 0u),
            MouseButton.Middle => (down ? MOUSE_EVENT_FLAGS.MOUSEEVENTF_MIDDLEDOWN : MOUSE_EVENT_FLAGS.MOUSEEVENTF_MIDDLEUP, 0u),
            // Botões laterais: a mesma flag XDOWN/XUP, e mouseData diz qual dos dois.
            MouseButton.XButton1 => (down ? MOUSE_EVENT_FLAGS.MOUSEEVENTF_XDOWN : MOUSE_EVENT_FLAGS.MOUSEEVENTF_XUP, (uint)PInvoke.XBUTTON1),
            MouseButton.XButton2 => (down ? MOUSE_EVENT_FLAGS.MOUSEEVENTF_XDOWN : MOUSE_EVENT_FLAGS.MOUSEEVENTF_XUP, (uint)PInvoke.XBUTTON2),
            _ => throw new ArgumentOutOfRangeException(nameof(button), button, "Não é um botão físico."),
        };
        return input;
    }

    private static INPUT Wheel(MouseButton direction)
    {
        var input = new INPUT { type = INPUT_TYPE.INPUT_MOUSE };
        ref MOUSEINPUT mi = ref input.Anonymous.mi;
        mi.dwExtraInfo = InjectionSignature.Value;

        // mouseData é declarado como uint, mas o Windows o lê como int com sinal:
        // +120 = um degrau para cima/direita, -120 = para baixo/esquerda.
        int delta = direction is MouseButton.WheelUp or MouseButton.WheelRight
            ? (int)PInvoke.WHEEL_DELTA
            : -(int)PInvoke.WHEEL_DELTA;
        mi.mouseData = unchecked((uint)delta);
        mi.dwFlags = direction is MouseButton.WheelUp or MouseButton.WheelDown
            ? MOUSE_EVENT_FLAGS.MOUSEEVENTF_WHEEL
            : MOUSE_EVENT_FLAGS.MOUSEEVENTF_HWHEEL;
        return input;
    }
}
