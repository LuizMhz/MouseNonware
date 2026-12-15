using System.Windows;
using MouseNonware.Storage;

namespace MouseNonware.App.Views;

/// <summary>Pergunta "segundo plano ou encerrar?" ao fechar a janela pela primeira vez.</summary>
public partial class CloseChoiceDialog : Window
{
    public CloseChoiceDialog() => InitializeComponent();

    /// <summary>A escolha, ou null se a janela foi fechada por Cancelar, Esc ou X.</summary>
    public CloseAction? Choice { get; private set; }

    private void OnBackgroundClick(object sender, RoutedEventArgs e) => Finish(CloseAction.RunInBackground);

    private void OnExitClick(object sender, RoutedEventArgs e) => Finish(CloseAction.Exit);

    private void Finish(CloseAction choice)
    {
        Choice = choice;
        DialogResult = true; // fecha a janela e faz o ShowDialog devolver true
    }
}
