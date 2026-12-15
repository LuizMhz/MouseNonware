using System.Windows;
using MouseNonware.Storage;

namespace MouseNonware.App.Services;

/// <summary>Troca o tema da janela na hora (Opções → Aparência).</summary>
/// <remarks>
/// <para>O App.xaml junta três dicionários de recursos: o 1º é o do tema (Tokens.*.xaml: cores, fonte,
/// cantos), o 2º os ícones e o 3º os estilos dos controles. Os estilos pedem as cores com
/// <c>DynamicResource</c>, que é "procure de novo quando o recurso mudar". Trocar só o 1º dicionário
/// redesenha a janela inteira com o tema novo, sem reabrir nada.</para>
/// <para>Só o tema em uso fica carregado na memória.</para>
/// </remarks>
public static class ThemeService
{
    public static AppTheme Current { get; private set; } = AppTheme.Estudio;

    public static Uri UriOf(AppTheme theme) => new($"pack://application:,,,/MouseNonware;component/Themes/Tokens.{theme}.xaml");

    public static void Apply(AppTheme theme)
    {
        if (Application.Current is not { } app)
        {
            return;
        }

        if (!Enum.IsDefined(theme))
        {
            theme = AppTheme.Estudio;
        }

        var tokens = new ResourceDictionary { Source = UriOf(theme) };
        var dictionaries = app.Resources.MergedDictionaries;
        if (dictionaries.Count > 0 && dictionaries[0].Source?.OriginalString.Contains("/Tokens.", StringComparison.Ordinal) == true)
        {
            dictionaries[0] = tokens;
        }
        else
        {
            dictionaries.Insert(0, tokens);
        }

        Current = theme;
    }
}
