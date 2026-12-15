using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace MouseNonware.App.Controls;

/// <summary>
/// Texto que fica em MAIÚSCULAS quando o tema pede (só o Estúdio). O WPF não tem um "text-transform"
/// como o CSS, então esta propriedade anexada faz o papel dele.
/// </summary>
/// <remarks>
/// Uso: <c>&lt;TextBlock c:ThemeText.Text="{Binding Name}" Style="{StaticResource SectionTitle}" /&gt;</c>.
/// O estilo liga <c>ThemeText.Upper</c> ao recurso <c>UpperTitles</c> do tema com DynamicResource;
/// ao trocar de tema, Upper muda e o texto é refeito. O texto original nunca é alterado.
/// </remarks>
public static class ThemeText
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached(
        "Text", typeof(string), typeof(ThemeText), new PropertyMetadata(null, OnChanged));

    public static readonly DependencyProperty UpperProperty = DependencyProperty.RegisterAttached(
        "Upper", typeof(bool), typeof(ThemeText), new PropertyMetadata(false, OnChanged));

    public static string? GetText(DependencyObject d) => (string?)d.GetValue(TextProperty);

    public static void SetText(DependencyObject d, string? value) => d.SetValue(TextProperty, value);

    public static bool GetUpper(DependencyObject d) => (bool)d.GetValue(UpperProperty);

    public static void SetUpper(DependencyObject d, bool value) => d.SetValue(UpperProperty, value);

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock block || GetText(block) is not { } text)
        {
            return;
        }

        block.Text = GetUpper(block) ? text.ToUpper(CultureInfo.CurrentCulture) : text;
    }
}
