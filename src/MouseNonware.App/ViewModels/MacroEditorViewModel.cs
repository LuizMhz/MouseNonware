using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MouseNonware.App.Services;
using MouseNonware.App.ViewModels.Editor;
using MouseNonware.Engine.Macros;
using MouseNonware.Engine.Recording;
using MouseNonware.Storage;

namespace MouseNonware.App.ViewModels;

/// <summary>Argumentos de "arrastar e soltar" numa lista: mover o item de uma posição para outra.</summary>
public sealed record MoveRequest(int From, int To);

/// <summary>Soltar um bloco novo (da paleta) numa posição da lista.</summary>
public sealed record InsertRequest(object Payload, int Index);

/// <summary>Um bloco da paleta de passos: tipo, texto e ícone.</summary>
public sealed record PaletteBlock(StepKind Kind, string Text, string IconKey);

/// <summary>
/// Uma lista de passos no editor. Nos modos normais há uma só; na Sequência, três
/// (ao apertar, enquanto segura, ao soltar). Cada lista aceita arrastar para reordenar e blocos da paleta.
/// </summary>
public sealed partial class StepListViewModel(MacroEditorViewModel owner, string title, string hint, ObservableCollection<MacroStepViewModel> steps)
    : ObservableObject
{
    public string Title { get; } = title;

    public string Hint { get; } = hint;

    public ObservableCollection<MacroStepViewModel> Steps { get; } = steps;

    [ObservableProperty]
    public partial MacroStepViewModel? SelectedStep { get; set; }

    partial void OnSelectedStepChanged(MacroStepViewModel? value)
    {
        if (value is not null)
        {
            owner.Activate(this);
        }

        owner.NotifyStepChanged();
    }

    /// <summary>Arrastou um passo para outra posição.</summary>
    [RelayCommand]
    private void Move(MoveRequest? request)
    {
        if (request is null || request.From == request.To || request.From < 0 || request.From >= Steps.Count)
        {
            return;
        }

        MacroStepViewModel step = Steps[request.From];
        Steps.Move(request.From, Math.Clamp(request.To, 0, Steps.Count - 1));
        SelectedStep = step;
    }

    /// <summary>Soltou um bloco da paleta nesta lista.</summary>
    [RelayCommand]
    private void Insert(InsertRequest? request)
    {
        if (request?.Payload is StepKind kind)
        {
            owner.Activate(this);
            InsertAt(kind, request.Index);
        }
    }

    public void InsertAt(StepKind kind, int index)
    {
        MacroStepViewModel step = MacroStepViewModel.CreateDefault(kind);
        Steps.Insert(Math.Clamp(index, 0, Steps.Count), step);
        SelectedStep = step;
    }
}

/// <summary>
/// Editor de UMA macro, aberto no centro da janela com "← Voltar" (decisão 3 da Fase 5): nome, modo
/// (em cartões), passos arrastáveis, paleta de blocos e gravador.
/// </summary>
/// <remarks>
/// Não há botão Salvar: como todo o resto, cada mudança é aplicada sozinha logo depois (e o
/// Desfazer volta atrás). Quem aplica é o MainViewModel, que observa as edições.
/// </remarks>
public sealed partial class MacroEditorViewModel : ObservableObject
{
    private readonly ConfigEditorViewModel _editor;
    private readonly AppHost _host;
    private readonly IDialogService _dialogs;
    private readonly Action _close;

    public MacroEditorViewModel(MacroItemViewModel macro, ConfigEditorViewModel editor, AppHost host, IDialogService dialogs, Action close)
    {
        Macro = macro;
        _editor = editor;
        _host = host;
        _dialogs = dialogs;
        _close = close;
        macro.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MacroItemViewModel.Mode))
            {
                BuildLists();
            }
        };
        BuildLists();
        RefreshUses();
    }

    public MacroItemViewModel Macro { get; }

    public IReadOnlyList<ModeCard> ModeCards => Labels.MacroModeCards;

    /// <summary>Blocos da paleta (clique para inserir ou arraste para a posição).</summary>
    public IReadOnlyList<PaletteBlock> Palette { get; } =
    [
        new(StepKind.KeyDown, "Apertar tecla", "IconKeyDown"),
        new(StepKind.KeyUp, "Soltar tecla", "IconKeyUp"),
        new(StepKind.Click, "Clique", "IconPointer"),
        new(StepKind.MouseDown, "Apertar botão", "IconKeyDown"),
        new(StepKind.MouseUp, "Soltar botão", "IconKeyUp"),
        new(StepKind.Wheel, "Roda", "IconWheel"),
        new(StepKind.Delay, "Espera", "IconClock"),
        new(StepKind.RandomDelay, "Espera aleatória", "IconDice"),
    ];

    /// <summary>As listas de passos mostradas (uma, ou três na Sequência).</summary>
    public ObservableCollection<StepListViewModel> Lists { get; } = [];

    /// <summary>A lista em que a paleta e o gravador inserem (a última que você usou).</summary>
    [ObservableProperty]
    public partial StepListViewModel? ActiveList { get; set; }

    public MacroStepViewModel? SelectedStep => ActiveList?.SelectedStep;

    [ObservableProperty]
    public partial string UsesText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RecordButtonText))]
    public partial bool IsRecording { get; set; }

    [ObservableProperty]
    public partial bool RecordMouse { get; set; } = true;

    [ObservableProperty]
    public partial bool RecordDelays { get; set; } = true;

    [ObservableProperty]
    public partial string StatusText { get; set; } =
        "Arraste os blocos para a lista (ou clique para inserir depois do passo escolhido). Arraste os passos para mudar a ordem.";

    public string RecordButtonText => IsRecording ? "Parar gravação" : "Gravar";

    public void Activate(StepListViewModel list)
    {
        if (!ReferenceEquals(ActiveList, list))
        {
            ActiveList = list;
        }
    }

    public void NotifyStepChanged()
    {
        OnPropertyChanged(nameof(SelectedStep));
        RemoveStepCommand.NotifyCanExecuteChanged();
    }

    partial void OnActiveListChanged(StepListViewModel? value) => NotifyStepChanged();

    private void BuildLists()
    {
        Lists.Clear();
        if (Macro.IsSequence)
        {
            Lists.Add(new StepListViewModel(this, "Ao apertar", "Roda uma vez quando você aperta o botão.", Macro.PressSteps));
            Lists.Add(new StepListViewModel(this, "Enquanto segura", "Repete enquanto o botão estiver apertado.", Macro.HoldSteps));
            Lists.Add(new StepListViewModel(this, "Ao soltar", "Roda uma vez quando você solta o botão.", Macro.ReleaseSteps));
        }
        else
        {
            Lists.Add(new StepListViewModel(this, "Passos", "", Macro.Steps));
        }

        ActiveList = Lists[0];
        ActiveList.SelectedStep = ActiveList.Steps.FirstOrDefault();
    }

    /// <summary>"Usada em: Lateral da frente (Base) …" — onde a macro está agora.</summary>
    public void RefreshUses()
    {
        var where = new List<string>();
        // Fase 6: a macro pode estar em botões de qualquer mouse; o nome do mouse aparece quando há mais de um.
        foreach (MouseItemViewModel mouse in _editor.Mice)
        {
            IReadOnlyList<ProfileViewModel> profiles = _editor.ProfilesOf(mouse);
            foreach (ProfileViewModel profile in profiles)
            {
                foreach (LayerViewModel layer in profile.Layers)
                {
                    foreach (BindingViewModel binding in layer.AllBindings)
                    {
                        if ((binding.Action.Kind == ActionKind.Macro && ReferenceEquals(binding.Action.Macro, Macro))
                            || (binding.UsesLongPress && binding.LongAction.Kind == ActionKind.Macro && ReferenceEquals(binding.LongAction.Macro, Macro)))
                        {
                            var parts = new List<string> { layer.Name };
                            if (profiles.Count > 1)
                            {
                                parts.Add(profile.Name);
                            }

                            if (_editor.Mice.Count > 1)
                            {
                                parts.Add(mouse.Name);
                            }

                            where.Add($"{Labels.ShortButtonName(binding.Button)} ({string.Join(", ", parts)})");
                        }
                    }
                }
            }
        }

        UsesText = where.Count == 0
            ? "Ainda não está em nenhum botão. Arraste a macro da biblioteca até um botão do mouse."
            : $"Usada em: {string.Join(" · ", where)}";
    }

    [RelayCommand]
    private void Back()
    {
        StopRecordingIfNeeded();
        _close();
    }

    [RelayCommand]
    private void AddStep(StepKind kind)
    {
        StepListViewModel list = ActiveList ?? Lists[0];
        int index = list.SelectedStep is null ? list.Steps.Count : list.Steps.IndexOf(list.SelectedStep) + 1;
        list.InsertAt(kind, index);
    }

    private bool HasStep() => SelectedStep is not null;

    [RelayCommand(CanExecute = nameof(HasStep))]
    private void RemoveStep()
    {
        if (ActiveList is not { SelectedStep: { } step } list)
        {
            return;
        }

        int index = list.Steps.IndexOf(step);
        list.Steps.RemoveAt(index);
        list.SelectedStep = list.Steps.Count == 0 ? null : list.Steps[Math.Min(index, list.Steps.Count - 1)];
    }

    [RelayCommand]
    private void Delete()
    {
        int uses = _editor.CountUses(Macro);
        string usesText = uses > 0 ? $"\n\n{uses} regra(s) usam esta macro e vão ficar com erro até receberem outra ação." : "";
        if (!_dialogs.Confirm($"Excluir a macro \"{Macro.Name}\"?{usesText}\n\nCtrl+Z desfaz."))
        {
            return;
        }

        StopRecordingIfNeeded();
        _editor.Macros.Remove(Macro);
        _close();
    }

    [RelayCommand]
    private void ToggleRecording()
    {
        if (!IsRecording)
        {
            if (!_host.StartRecording())
            {
                StatusText = "Não foi possível iniciar a gravação (veja o log).";
                return;
            }

            IsRecording = true;
            StatusText = $"Gravando em \"{ActiveList?.Title ?? "Passos"}\"… use o teclado e o mouse. Os remapeamentos estão pausados. Clique em Parar ao terminar.";
            return;
        }

        RecordingResult result = _host.StopRecording(new RecordingOptions(RecordMouse, RecordDelays), out long dropped);
        IsRecording = false;
        StepListViewModel list = ActiveList ?? Lists[0];
        foreach (MacroStep step in result.Steps)
        {
            list.Steps.Add(MacroStepViewModel.FromDocument(ConfigMapper.ToDocument(step)));
        }

        StatusText = $"Gravação concluída: {result.Steps.Count} passos adicionados ao fim de \"{list.Title}\"."
            + (result.SkippedUnknownKeys > 0 ? $" {result.SkippedUnknownKeys} tecla(s) sem nome ficaram de fora." : "")
            + (dropped > 0 ? $" {dropped} evento(s) perdidos (gravação longa demais)." : "");
    }

    /// <summary>A página saiu da tela ou a janela fechou: não deixa a gravação ligada.</summary>
    public void StopRecordingIfNeeded()
    {
        if (IsRecording)
        {
            ToggleRecording();
        }
    }
}
