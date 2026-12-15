using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using MouseNonware.App.ViewModels.Editor;
using MouseNonware.Engine.Actions;

namespace MouseNonware.App.ViewModels;

/// <summary>Abas do painel da esquerda (decisão 1 da Fase 5).</summary>
public enum LibraryTab
{
    Macros,
    Keys,
    Actions,
}

/// <summary>
/// Um item da biblioteca: algo que pode ir para um botão (arrastando, ou Enter e depois o botão).
/// </summary>
/// <remarks>
/// Cada tipo de item sabe se "aplicar" numa ação do editor (<see cref="ApplyTo"/>). Assim a tela
/// não precisa saber o que é uma macro, um atalho ou um comando de mídia: ela só entrega o item.
/// </remarks>
public abstract partial class LibraryItem : ObservableObject
{
    public abstract string Title { get; }

    public virtual string Subtitle => "";

    /// <summary>Chave do ícone em Themes/Icons.xaml.</summary>
    public abstract string IconKey { get; }

    /// <summary>Texto do selo (ex.: "M" nas macros); vazio = sem selo, só o ícone.</summary>
    public virtual string Badge => "";

    /// <summary>Depois de aplicar, abre os detalhes do botão (falta preencher algo: atalho, programa).</summary>
    public virtual bool NeedsDetails => false;

    /// <summary>Sendo arrastado agora (a linha fica "fantasma").</summary>
    [ObservableProperty]
    public partial bool IsDragging { get; set; }

    /// <summary>Texto usado na busca.</summary>
    public virtual string SearchText => $"{Title} {Subtitle}";

    /// <summary>Coloca o item na ação. Falso = cancelado (ex.: não confirmou o botão esquerdo).</summary>
    public abstract bool ApplyTo(ActionViewModel action);

    /// <summary>Troca o tipo da ação; devolve falso se a troca foi recusada (confirmação do botão esquerdo).</summary>
    protected static bool SetKind(ActionViewModel action, ActionKind kind)
    {
        action.Kind = kind;
        return action.Kind == kind;
    }
}

/// <summary>Uma macro na biblioteca. O texto "usada em" mostra em quais botões ela está.</summary>
public sealed class MacroLibraryItem : LibraryItem
{
    private string _usedOn = "";

    public MacroLibraryItem(MacroItemViewModel macro)
    {
        Macro = macro;
        macro.PropertyChanged += OnMacroChanged;
    }

    public MacroItemViewModel Macro { get; }

    public override string Title => Macro.Name;

    public override string Subtitle => _usedOn.Length == 0 ? Macro.ModeText : $"{Macro.ModeText} · {_usedOn}";

    public override string IconKey => Labels.MacroModeIcon(Macro.Mode);

    public override string Badge => "M";

    public override bool ApplyTo(ActionViewModel action)
    {
        if (!SetKind(action, ActionKind.Macro))
        {
            return false;
        }

        action.Macro = Macro;
        return true;
    }

    /// <summary>Recalcula "usada em …" (chamado depois das edições).</summary>
    public void RefreshUses(ConfigEditorViewModel editor)
    {
        var where = new List<string>();
        foreach (ProfileViewModel profile in editor.Profiles)
        {
            foreach (LayerViewModel layer in profile.Layers)
            {
                foreach (BindingViewModel binding in layer.AllBindings)
                {
                    if ((binding.Action.Kind == ActionKind.Macro && ReferenceEquals(binding.Action.Macro, Macro))
                        || (binding.UsesLongPress && binding.LongAction.Kind == ActionKind.Macro && ReferenceEquals(binding.LongAction.Macro, Macro)))
                    {
                        where.Add(Labels.ShortButtonName(binding.Button));
                    }
                }
            }
        }

        string text = where.Count switch
        {
            0 => "",
            1 => $"em {where[0]}",
            2 => $"em {where[0]} e {where[1]}",
            _ => $"em {where.Count} botões",
        };
        if (text != _usedOn)
        {
            _usedOn = text;
            OnPropertyChanged(nameof(Subtitle));
        }
    }

    public void Detach() => Macro.PropertyChanged -= OnMacroChanged;

    private void OnMacroChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MacroItemViewModel.Name))
        {
            OnPropertyChanged(nameof(Title));
        }

        if (e.PropertyName is nameof(MacroItemViewModel.ModeText) or nameof(MacroItemViewModel.Mode) or nameof(MacroItemViewModel.StepCountText))
        {
            OnPropertyChanged(nameof(Subtitle));
            OnPropertyChanged(nameof(IconKey));
        }
    }
}

/// <summary>Um atalho de teclado pronto (Copiar = Ctrl+C...). Sem teclas = "Atalho personalizado…".</summary>
public sealed class KeyLibraryItem(string title, string keys) : LibraryItem
{
    public string Keys { get; } = keys;

    public override string Title { get; } = title;

    public override string Subtitle => Keys.Length > 0 ? Keys : "Você escolhe as teclas depois";

    public override string IconKey => "IconKeyboard";

    public override bool NeedsDetails => Keys.Length == 0;

    public override bool ApplyTo(ActionViewModel action)
    {
        if (!SetKind(action, ActionKind.Keys))
        {
            return false;
        }

        if (Keys.Length > 0)
        {
            action.Keys = Keys;
        }

        return true;
    }
}

/// <summary>Uma ação pronta (mídia, clique, desativar, camada, abrir programa, comportamento normal).</summary>
public sealed class ActionLibraryItem(string title, string subtitle, string iconKey, ActionKind kind, Action<ActionViewModel>? fill = null,
    bool needsDetails = false) : LibraryItem
{
    public override string Title { get; } = title;

    public override string Subtitle { get; } = subtitle;

    public override string IconKey { get; } = iconKey;

    public ActionKind Kind { get; } = kind;

    public override bool NeedsDetails { get; } = needsDetails;

    public override bool ApplyTo(ActionViewModel action)
    {
        if (!SetKind(action, Kind))
        {
            return false;
        }

        fill?.Invoke(action);
        return true;
    }
}

/// <summary>
/// O painel da esquerda (Fase 5): Macros, Teclas e Ações, com busca. Os itens vão para os botões
/// arrastando até o desenho do mouse ou pelo teclado (Enter no item, escolher o botão, Enter).
/// </summary>
public sealed partial class LibraryViewModel : ObservableObject
{
    private readonly ConfigEditorViewModel _editor;
    private readonly List<MacroLibraryItem> _macros = [];
    private readonly List<LibraryItem> _keys;
    private readonly List<LibraryItem> _actions = [];
    private ProfileViewModel? _profile;

    public LibraryViewModel(ConfigEditorViewModel editor)
    {
        _editor = editor;
        _keys =
        [
            new KeyLibraryItem("Copiar", "Ctrl+C"),
            new KeyLibraryItem("Colar", "Ctrl+V"),
            new KeyLibraryItem("Recortar", "Ctrl+X"),
            new KeyLibraryItem("Desfazer", "Ctrl+Z"),
            new KeyLibraryItem("Refazer", "Ctrl+Y"),
            new KeyLibraryItem("Selecionar tudo", "Ctrl+A"),
            new KeyLibraryItem("Trocar de janela", "Alt+Tab"),
            new KeyLibraryItem("Mostrar a área de trabalho", "Win+D"),
            new KeyLibraryItem("Fechar a aba", "Ctrl+W"),
            new KeyLibraryItem("Reabrir a aba fechada", "Ctrl+Shift+T"),
            new KeyLibraryItem("Atalho personalizado…", ""),
        ];
        editor.Macros.CollectionChanged += (_, _) => ReloadMacros();
        editor.Tracker.Changed += RefreshUses;
        ReloadMacros();
        BuildActions();
    }

    [ObservableProperty]
    public partial LibraryTab Tab { get; set; }

    [ObservableProperty]
    public partial string SearchText { get; set; } = "";

    [ObservableProperty]
    public partial LibraryItem? SelectedItem { get; set; }

    /// <summary>Itens da aba atual que passam na busca.</summary>
    public ObservableCollection<LibraryItem> Items { get; } = [];

    /// <summary>Texto quando a lista está vazia (sem macros, ou a busca não achou nada).</summary>
    public string EmptyText => SearchText.Trim().Length > 0
        ? $"Nada encontrado para \"{SearchText.Trim()}\"."
        : Tab == LibraryTab.Macros ? "Nenhuma macro ainda. Crie a primeira com o botão acima." : "";

    public bool IsMacrosTab => Tab == LibraryTab.Macros;

    partial void OnTabChanged(LibraryTab value)
    {
        OnPropertyChanged(nameof(IsMacrosTab));
        Rebuild();
    }

    partial void OnSearchTextChanged(string value) => Rebuild();

    /// <summary>O perfil escolhido mudou: as ações "Trocar para a camada…" são as dele.</summary>
    public void SetProfile(ProfileViewModel? profile)
    {
        if (_profile is not null)
        {
            _profile.Layers.CollectionChanged -= OnLayersChanged;
        }

        _profile = profile;
        if (profile is not null)
        {
            profile.Layers.CollectionChanged += OnLayersChanged;
        }

        BuildActions();
    }

    /// <summary>A configuração foi recarregada (desfazer, importar): as macros são objetos novos.</summary>
    public void ReloadMacros()
    {
        foreach (MacroLibraryItem item in _macros)
        {
            item.Detach();
        }

        _macros.Clear();
        foreach (MacroItemViewModel macro in _editor.Macros)
        {
            var item = new MacroLibraryItem(macro);
            item.RefreshUses(_editor);
            _macros.Add(item);
        }

        if (Tab == LibraryTab.Macros)
        {
            Rebuild();
        }
    }

    public MacroLibraryItem? FindMacro(MacroItemViewModel macro) => _macros.FirstOrDefault(m => ReferenceEquals(m.Macro, macro));

    private void OnLayersChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) => BuildActions();

    private void RefreshUses()
    {
        foreach (MacroLibraryItem item in _macros)
        {
            item.RefreshUses(_editor);
        }
    }

    private void BuildActions()
    {
        _actions.Clear();
        foreach (Choice<string> media in Labels.MediaCommands)
        {
            string command = media.Value;
            _actions.Add(new ActionLibraryItem(media.Text, "Mídia e volume", "IconMusic", ActionKind.Media, a => a.MediaCommand = command));
        }

        foreach (Choice<string> click in Labels.ClickButtons)
        {
            string button = click.Value;
            _actions.Add(new ActionLibraryItem($"Clique: {click.Text}", "Clica como se fosse outro botão", "IconPointer", ActionKind.MouseClick,
                a => a.ClickButton = button));
        }

        if (_profile is not null)
        {
            foreach (LayerViewModel layer in _profile.Layers.Skip(1))
            {
                LayerViewModel target = layer;
                _actions.Add(new ActionLibraryItem($"Segurar para usar \"{layer.Name}\"", "Camada: vale enquanto o botão está apertado", "IconLayers",
                    ActionKind.Layer, a => { a.Layer = target; a.LayerMode = LayerSwitchMode.Hold; }));
                _actions.Add(new ActionLibraryItem($"Ligar/desligar \"{layer.Name}\"", "Camada: um clique liga, outro volta", "IconLayers",
                    ActionKind.Layer, a => { a.Layer = target; a.LayerMode = LayerSwitchMode.Toggle; }));
            }
        }

        _actions.Add(new ActionLibraryItem("Abrir programa, pasta ou site…", "Você escolhe o que abrir depois", "IconExternal", ActionKind.Launch,
            needsDetails: true));
        _actions.Add(new ActionLibraryItem("Sequência de atalhos…", "Vários atalhos em ordem", "IconSequence", ActionKind.KeySequence,
            needsDetails: true));
        _actions.Add(new ActionLibraryItem("Desativar o botão", "O botão não faz nada", "IconBan", ActionKind.Disable));
        _actions.Add(new ActionLibraryItem("Comportamento normal", "Tira a regra do botão", "IconRotate", ActionKind.None));
        if (Tab == LibraryTab.Actions)
        {
            Rebuild();
        }
    }

    private void Rebuild()
    {
        IEnumerable<LibraryItem> source = Tab switch
        {
            LibraryTab.Macros => _macros,
            LibraryTab.Keys => _keys,
            _ => _actions,
        };
        string search = SearchText.Trim();
        LibraryItem? selected = SelectedItem;
        Items.Clear();
        foreach (LibraryItem item in source)
        {
            if (search.Length == 0 || item.SearchText.Contains(search, StringComparison.CurrentCultureIgnoreCase))
            {
                Items.Add(item);
            }
        }

        SelectedItem = selected is not null && Items.Contains(selected) ? selected : null;
        OnPropertyChanged(nameof(EmptyText));
    }
}
