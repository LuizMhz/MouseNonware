using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace MouseNonware.Input;

/// <summary>Ajustes de janela que o WPF não oferece (a interface chama; o Win32 fica aqui).</summary>
public static class WindowInterop
{
    /// <summary>
    /// Transforma a janela num aviso "fantasma": não aparece no Alt+Tab (WS_EX_TOOLWINDOW),
    /// não rouba o foco (WS_EX_NOACTIVATE) e deixa os cliques passarem para o que está
    /// embaixo (WS_EX_TRANSPARENT).
    /// </summary>
    public static void MakeOverlay(nint windowHandle)
    {
        var hwnd = new HWND(windowHandle);
        int style = PInvoke.GetWindowLong(hwnd, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE);
        style |= (int)(WINDOW_EX_STYLE.WS_EX_TRANSPARENT | WINDOW_EX_STYLE.WS_EX_NOACTIVATE | WINDOW_EX_STYLE.WS_EX_TOOLWINDOW);
        PInvoke.SetWindowLong(hwnd, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE, style);
    }

    /// <summary>Tamanho, em pixels, do ícone pequeno (o que fica perto do relógio) na escala atual da tela.</summary>
    public static int SmallIconSize()
    {
        int size = PInvoke.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_CXSMICON);
        return size > 0 ? size : 16;
    }

    /// <summary>
    /// Permite que OUTRO processo traga a própria janela para a frente.
    /// </summary>
    /// <remarks>
    /// O Windows só deixa trazer uma janela para a frente quem recebeu a última entrada do
    /// usuário (proteção contra janelas "roubando" o foco). Quando você abre o app de novo, é a
    /// segunda cópia que tem esse direito; ela o repassa à primeira antes de pedir "mostre-se".
    /// </remarks>
    public static void AllowAnyProcessToTakeForeground() => PInvoke.AllowSetForegroundWindow(unchecked((uint)-1));
}
