using System.IO;
using System.Windows;
using Microsoft.Win32;
using MouseNonware.App.Views;
using MouseNonware.Storage;

namespace MouseNonware.App.Services;

/// <summary>
/// Perguntas e janelas de arquivo que os ViewModels precisam. É uma interface para os testes
/// trocarem por respostas prontas: um ViewModel que chama MessageBox direto não dá para testar.
/// </summary>
public interface IDialogService
{
    bool Confirm(string message, string title = "MouseNonware");

    /// <summary>Sim = true, Não = false, Cancelar = null.</summary>
    bool? Ask(string message, string title = "MouseNonware");

    void Inform(string message, string title = "MouseNonware");

    string? SaveJson(string suggestedName, string title);

    string? OpenJson(string title);

    string? OpenExecutable();

    /// <summary>"Segundo plano ou encerrar?" ao fechar a janela. Null = cancelou (a janela fica aberta).</summary>
    CloseAction? AskCloseAction();
}

/// <summary>Implementação real, com as janelas padrão do Windows.</summary>
public sealed class WpfDialogService : IDialogService
{
    private const string JsonFilter = "Arquivos JSON (*.json)|*.json|Todos os arquivos (*.*)|*.*";

    private static Window? Owner =>
        Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive) ?? Application.Current?.MainWindow;

    public bool Confirm(string message, string title = "MouseNonware") =>
        Show(message, title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    public bool? Ask(string message, string title = "MouseNonware") =>
        Show(message, title, MessageBoxButton.YesNoCancel, MessageBoxImage.Question) switch
        {
            MessageBoxResult.Yes => true,
            MessageBoxResult.No => false,
            _ => null,
        };

    public void Inform(string message, string title = "MouseNonware") =>
        Show(message, title, MessageBoxButton.OK, MessageBoxImage.Information);

    public string? SaveJson(string suggestedName, string title)
    {
        var dialog = new SaveFileDialog
        {
            Title = $"Exportar: {title}",
            FileName = SafeFileName(suggestedName),
            Filter = JsonFilter,
            AddExtension = true,
            DefaultExt = ".json",
        };
        return dialog.ShowDialog(Owner) == true ? dialog.FileName : null;
    }

    public string? OpenJson(string title)
    {
        var dialog = new OpenFileDialog { Title = $"Importar: {title}", Filter = JsonFilter, CheckFileExists = true };
        return dialog.ShowDialog(Owner) == true ? dialog.FileName : null;
    }

    public string? OpenExecutable()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Escolher programa",
            Filter = "Programas (*.exe)|*.exe",
            CheckFileExists = true,
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        };
        return dialog.ShowDialog(Owner) == true ? dialog.FileName : null;
    }

    public CloseAction? AskCloseAction()
    {
        var dialog = new CloseChoiceDialog();
        if (Owner is { IsVisible: true } owner)
        {
            dialog.Owner = owner;
        }
        else
        {
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        return dialog.ShowDialog() == true ? dialog.Choice : null;
    }

    /// <summary>Troca caracteres que o Windows não aceita em nomes de arquivo.</summary>
    public static string SafeFileName(string name) =>
        string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));

    private static MessageBoxResult Show(string message, string title, MessageBoxButton buttons, MessageBoxImage image)
    {
        Window? owner = Owner;
        return owner is { IsVisible: true }
            ? MessageBox.Show(owner, message, title, buttons, image)
            : MessageBox.Show(message, title, buttons, image);
    }
}
