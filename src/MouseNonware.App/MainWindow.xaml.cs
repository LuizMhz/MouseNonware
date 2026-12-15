using System.ComponentModel;
using System.Windows;
using MouseNonware.App.ViewModels;

namespace MouseNonware.App;

/// <summary>Janela principal. A lógica fica no MainViewModel; aqui só o "pode fechar?".</summary>
public partial class MainWindow : Window
{
    public MainWindow() => InitializeComponent();

    /// <summary>O app está saindo ("Sair" no menu do ícone): as perguntas já foram feitas.</summary>
    public bool SkipCloseConfirmation { get; set; }

    /// <summary>
    /// Decide se a janela pode fechar (X ou Alt+F4): o App pergunta "segundo plano ou encerrar?" e sobre
    /// alterações não salvas. Devolve false para a janela continuar aberta.
    /// </summary>
    public Func<bool>? CloseGuard { get; set; }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!SkipCloseConfirmation)
        {
            bool canClose = CloseGuard?.Invoke() ?? (DataContext is not MainViewModel vm || vm.ConfirmClose());
            if (!canClose)
            {
                e.Cancel = true;
                return;
            }
        }

        base.OnClosing(e);
    }
}
