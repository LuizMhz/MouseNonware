using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace MouseNonware.App.ViewModels;

/// <summary>Conversores simples usados nos bindings do XAML.</summary>
public static class Converters
{
    public static IValueConverter NotNull { get; } = new Lambda(v => v is not null);

    public static IValueConverter Not { get; } = new Lambda(v => v is not true, v => v is not true);

    public static IValueConverter NullToVisible { get; } = new Lambda(v => v is null ? Visibility.Visible : Visibility.Collapsed);

    public static IValueConverter NotNullToVisible { get; } = new Lambda(v => v is not null and not "" ? Visibility.Visible : Visibility.Collapsed);

    public static IValueConverter BoolToVisible { get; } = new Lambda(v => v is true ? Visibility.Visible : Visibility.Collapsed);

    public static IValueConverter BoolToCollapsed { get; } = new Lambda(v => v is true ? Visibility.Collapsed : Visibility.Visible);

    public static IValueConverter CountToVisible { get; } = new Lambda(v => v is int n && n > 0 ? Visibility.Visible : Visibility.Collapsed);

    public static IValueConverter ZeroToVisible { get; } = new Lambda(v => v is int n && n == 0 ? Visibility.Visible : Visibility.Collapsed);

    /// <summary>Nome de um ícone ("IconRepeat") → a geometria dele em Themes/Icons.xaml.</summary>
    public static IValueConverter IconFromKey { get; } = new Lambda(v => v is string key ? Application.Current?.TryFindResource(key)! : null!);

    /// <summary>
    /// Para RadioButtons ligados a um enum: marcado quando o valor é igual ao ConverterParameter; marcar
    /// escreve o parâmetro de volta (desmarcar não escreve nada).
    /// </summary>
    public static IValueConverter Equal { get; } = new EqualConverter();

    private sealed class EqualConverter : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => Equals(value, parameter);

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            value is true && parameter is not null ? parameter : Binding.DoNothing;
    }

    private sealed class Lambda(Func<object?, object> convert, Func<object?, object>? convertBack = null) : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => convert(value);

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            convertBack is null ? throw new NotSupportedException() : convertBack(value);
    }
}
