using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace MouseNonware.App.ViewModels.Editor;

/// <summary>
/// Sabe se há alterações não salvas. Todos os objetos do editor avisam este "contador central"
/// quando o usuário muda algo; a janela usa isso para aplicar sozinha (Fase 5) e para o Desfazer.
/// </summary>
public sealed class ChangeTracker : ObservableObject
{
    private int _suspended;
    private bool _isDirty;

    public bool IsDirty
    {
        get => _isDirty;
        private set => SetProperty(ref _isDirty, value);
    }

    /// <summary>Carregando dados (não é edição do usuário).</summary>
    public bool IsSuspended => _suspended > 0;

    /// <summary>Qualquer edição (usado para atualizar resumos na tela).</summary>
    public event Action? Changed;

    public void MarkDirty()
    {
        if (_suspended > 0)
        {
            return;
        }

        IsDirty = true;
        Changed?.Invoke();
    }

    public void MarkClean() => IsDirty = false;

    /// <summary>Desliga o rastreio enquanto o código (não o usuário) preenche os dados.</summary>
    public IDisposable Suspend()
    {
        _suspended++;
        return new Resume(this);
    }

    private sealed class Resume(ChangeTracker tracker) : IDisposable
    {
        private bool _done;

        public void Dispose()
        {
            if (!_done)
            {
                _done = true;
                tracker._suspended--;
            }
        }
    }
}

/// <summary>Base dos objetos editáveis: toda mudança de propriedade conta como alteração.</summary>
public abstract class EditorNode(ChangeTracker tracker) : ObservableObject
{
    public ChangeTracker Tracker { get; } = tracker;

    /// <summary>Propriedades que são só "estado da tela" (seleção, resumos) e não alteram a configuração.</summary>
    protected virtual bool IsViewState(string? propertyName) => false;

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (!IsViewState(e.PropertyName))
        {
            Tracker.MarkDirty();
        }
    }

    protected void TrackCollection(INotifyCollectionChanged collection) =>
        collection.CollectionChanged += (_, _) => Tracker.MarkDirty();
}
