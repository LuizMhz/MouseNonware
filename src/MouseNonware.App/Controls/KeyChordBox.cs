using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using MouseNonware.App.Services;

namespace MouseNonware.App.Controls;

/// <summary>
/// Caixa para atalhos de teclado: dá para digitar ("Ctrl+C") ou clicar em "Gravar" e apertar a combinação.
/// </summary>
/// <remarks>
/// Gravar evita erros de nome de tecla. Algumas combinações (Win+L, Ctrl+Alt+Del, alguns Win+...)
/// são do próprio Windows e nunca chegam aos programas: essas precisam ser digitadas.
/// <para>A aparência (caixa + botão) fica no tema (Themes/Controls.xaml); aqui só o comportamento.</para>
/// </remarks>
public sealed class KeyChordBox : Control
{
    public static readonly DependencyProperty ChordProperty = DependencyProperty.Register(
        nameof(Chord), typeof(string), typeof(KeyChordBox),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    public static readonly DependencyProperty IsCapturingProperty = DependencyProperty.Register(
        nameof(IsCapturing), typeof(bool), typeof(KeyChordBox), new PropertyMetadata(false, OnIsCapturingChanged));

    private TextBox? _box;

    public string Chord
    {
        get => (string)GetValue(ChordProperty);
        set => SetValue(ChordProperty, value);
    }

    /// <summary>Esperando a combinação (o botão "Gravar" está ligado).</summary>
    public bool IsCapturing
    {
        get => (bool)GetValue(IsCapturingProperty);
        set => SetValue(IsCapturingProperty, value);
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (_box is not null)
        {
            _box.PreviewKeyDown -= OnPreviewKeyDown;
            _box.LostKeyboardFocus -= OnLostFocus;
        }

        _box = GetTemplateChild("PART_Box") as TextBox;
        if (_box is not null)
        {
            _box.PreviewKeyDown += OnPreviewKeyDown;
            _box.LostKeyboardFocus += OnLostFocus;
        }

        if (GetTemplateChild("PART_Record") is ToggleButton record)
        {
            // O botão não pega o foco: o foco fica na caixa, que recebe as teclas.
            record.Focusable = false;
        }
    }

    private static void OnIsCapturingChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is KeyChordBox { _box: { } box } && (bool)e.NewValue)
        {
            box.Focus();
            box.SelectAll();
        }
    }

    private void OnLostFocus(object sender, KeyboardFocusChangedEventArgs e) => IsCapturing = false;

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!IsCapturing)
        {
            return;
        }

        // Com Alt, o WPF entrega a tecla em SystemKey (Key.System no lugar da tecla real).
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        e.Handled = true;
        if (key == Key.Escape)
        {
            IsCapturing = false;
            return;
        }

        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift
            or Key.LWin or Key.RWin or Key.ImeProcessed or Key.DeadCharProcessed)
        {
            return; // só modificador por enquanto: espera a tecla principal
        }

        ModifierKeys modifiers = Keyboard.Modifiers;
        bool win = Keyboard.IsKeyDown(Key.LWin) || Keyboard.IsKeyDown(Key.RWin);
        string? text = KeyChordFormatter.Format(
            modifiers.HasFlag(ModifierKeys.Control), modifiers.HasFlag(ModifierKeys.Alt), modifiers.HasFlag(ModifierKeys.Shift),
            win, KeyInterop.VirtualKeyFromKey(key));
        if (text is not null)
        {
            Chord = text;
            IsCapturing = false;
        }
    }
}
