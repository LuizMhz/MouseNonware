using MouseNonware.App.Services;
using MouseNonware.App.ViewModels;
using MouseNonware.App.ViewModels.Editor;
using MouseNonware.Engine;
using MouseNonware.Storage;

namespace MouseNonware.App.Tests;

/// <summary>Respostas prontas para as perguntas da interface.</summary>
internal sealed class FakeDialogs(bool confirm = true) : IDialogService
{
    public List<string> Messages { get; } = [];

    public bool Confirm(string message, string title = "MouseNonware")
    {
        Messages.Add(message);
        return confirm;
    }

    public bool? Ask(string message, string title = "MouseNonware") => confirm;

    public void Inform(string message, string title = "MouseNonware") => Messages.Add(message);

    public string? SaveJson(string suggestedName, string title) => null;

    public string? OpenJson(string title) => null;

    public string? OpenExecutable() => null;

    public CloseAction? AskCloseAction() => null;
}

/// <summary>Telas da janela principal (Fase 5): desenho do mouse, detalhes, perfis, biblioteca e editor de macro.</summary>
public class PagesTests
{
    private static ConfigEditorViewModel Editor()
    {
        var editor = new ConfigEditorViewModel { ConfirmLeftButton = () => true };
        ConfigDocument document = ConfigDocument.CreateDefault();
        document.Profiles[0].Layers.Add(new LayerDocument { Name = "Jogo" });
        document.Macros.Add(new MacroDocument { Name = "M", Steps = [new DelayStepDocument { Ms = 1 }, new DelayStepDocument { Ms = 2 }, new DelayStepDocument { Ms = 3 }] });
        editor.Load(document);
        return editor;
    }

    [Fact]
    public void Diagram_ShowsOwnInheritedAndEmptyButtons()
    {
        ConfigEditorViewModel editor = Editor();
        var page = new ButtonsPageViewModel(editor.Profiles[0], new FakeDialogs());

        ButtonSlotViewModel x1 = page.Slot["XButton1"];
        Assert.Equal(SlotState.Mapped, x1.State);
        Assert.Equal("Ctrl+C", x1.Summary);
        Assert.Equal("Ctrl+C", x1.ValueText);

        page.SelectedLayer = editor.Profiles[0].Layers[1]; // camada "Jogo", herda a base
        Assert.Equal(SlotState.Inherited, page.Slot["XButton1"].State);
        Assert.Equal("Da Base: Ctrl+C", page.Slot["XButton1"].ValueText);
        Assert.Equal(SlotState.Empty, page.Slot["Right"].State);
        Assert.Equal("Clique direito", page.Slot["Right"].ValueText);

        editor.Profiles[0].Layers[1].InheritBase = false;
        Assert.Equal(SlotState.Empty, page.Slot["XButton1"].State);
    }

    [Fact]
    public void Diagram_CountsCombinationsOnTheTrigger()
    {
        var page = new ButtonsPageViewModel(Editor().Profiles[0], new FakeDialogs());
        Assert.Equal(SlotState.Mapped, page.Slot["WheelUp"].State); // só tem combinação (lateral + roda)
        Assert.Contains("+1 combinação", page.Slot["WheelUp"].Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void Diagram_MarksMacros()
    {
        ConfigEditorViewModel editor = Editor();
        var page = new ButtonsPageViewModel(editor.Profiles[0], new FakeDialogs());
        editor.Profiles[0].Layers[0].GetDirect(MouseButton.Middle).Action.Kind = ActionKind.Macro;
        Assert.True(page.Slot["Middle"].IsMacro);
        Assert.Equal("M", page.Slot["Middle"].ValueText);
    }

    [Fact]
    public void Detail_InheritedTextExplainsTheRuleFromBase()
    {
        ConfigEditorViewModel editor = Editor();
        var page = new ButtonsPageViewModel(editor.Profiles[0], new FakeDialogs());
        page.SelectedLayer = editor.Profiles[0].Layers[1];
        var detail = new ButtonDetailViewModel(page, MouseButton.XButton2);
        Assert.Equal("Sem regra nesta camada: vale a da Base (Ctrl+V).", detail.InheritedText);
    }

    [Fact]
    public void Detail_ShowsCombinationsAndOpensAdvanced()
    {
        var page = new ButtonsPageViewModel(Editor().Profiles[0], new FakeDialogs());
        var detail = new ButtonDetailViewModel(page, MouseButton.WheelDown);
        BindingViewModel chord = Assert.Single(detail.Chords);
        Assert.Equal(MouseButton.XButton1, chord.HeldButton);
        Assert.True(detail.IsAdvancedOpen); // tem combinação: "Avançado" já abre aberto
        Assert.False(detail.CanShortLong); // a roda não tem clique longo

        detail.AddChordCommand.Execute(null);
        Assert.Equal(2, detail.Chords.Count);
    }

    [Fact]
    public void Detail_RestoreDefaultRemovesTheRule()
    {
        ConfigEditorViewModel editor = Editor();
        var page = new ButtonsPageViewModel(editor.Profiles[0], new FakeDialogs());
        var detail = new ButtonDetailViewModel(page, MouseButton.XButton1);
        detail.Binding.IsShortLong = true;
        Assert.True(detail.HasRule);

        detail.ClearRuleCommand.Execute(null);
        Assert.False(detail.HasRule);
        Assert.Equal(SlotState.Empty, page.Slot["XButton1"].State);
        Assert.Null(editor.Profiles[0].Layers[0].GetDirect(MouseButton.XButton1).ToDocument());
    }

    [Fact]
    public void RightClickMenu_RestoresOrDisablesTheButton()
    {
        ConfigEditorViewModel editor = Editor();
        var page = new ButtonsPageViewModel(editor.Profiles[0], new FakeDialogs());

        page.DisableSlotCommand.Execute(page.Slot["Middle"]);
        Assert.Equal(ActionKind.Disable, editor.Profiles[0].Layers[0].GetDirect(MouseButton.Middle).Action.Kind);
        Assert.Equal(SlotState.Mapped, page.Slot["Middle"].State);

        page.RestoreSlotCommand.Execute(page.Slot["XButton1"]);
        Assert.Equal(SlotState.Empty, page.Slot["XButton1"].State);
        Assert.Null(editor.Profiles[0].Layers[0].GetDirect(MouseButton.XButton1).ToDocument());
    }

    [Fact]
    public void BaseLayer_CannotBeRemoved_OtherLayersCan()
    {
        ConfigEditorViewModel editor = Editor();
        var page = new ButtonsPageViewModel(editor.Profiles[0], new FakeDialogs(confirm: true));
        Assert.False(page.RemoveLayerCommand.CanExecute(null));

        page.SelectedLayer = editor.Profiles[0].Layers[1];
        page.RemoveLayerCommand.Execute(null);
        Assert.Single(editor.Profiles[0].Layers);
        Assert.Same(editor.Profiles[0].Layers[0], page.SelectedLayer);
    }

    [Fact]
    public void Profiles_AddingAppsIgnoresDuplicatesAndQuotes()
    {
        ConfigEditorViewModel editor = Editor();
        ProfileViewModel profile = editor.AddProfile("Chrome");
        ProfileViewModel? chosen = null;
        var page = new ProfilesPageViewModel(editor, new FakeDialogs(), profile, p => chosen = p, (_, _) => { });
        page.AddAppCommand.Execute("\"chrome.exe\"");
        page.AddAppCommand.Execute("CHROME.EXE");
        Assert.Equal(["chrome.exe"], profile.Apps);
        Assert.Equal("chrome.exe", profile.Subtitle);
        Assert.Same(profile, chosen); // o menu do topo acompanha
    }

    [Fact]
    public void Profiles_DragToTopMakesItTheDefault()
    {
        ConfigEditorViewModel editor = Editor();
        ProfileViewModel chrome = editor.AddProfile("Chrome");
        var page = new ProfilesPageViewModel(editor, new FakeDialogs(), null, _ => { }, (_, _) => { });
        page.MoveCommand.Execute(new MoveRequest(1, 0));
        Assert.Same(chrome, editor.Profiles[0]);
        Assert.True(chrome.IsDefault);
        Assert.Contains("padrão", page.MessageText, StringComparison.Ordinal);
    }

    [Fact]
    public void Library_ItemsGoIntoTheButton()
    {
        ConfigEditorViewModel editor = Editor();
        var library = new LibraryViewModel(editor);
        library.SetProfile(editor.Profiles[0]);
        ActionViewModel action = editor.Profiles[0].Layers[0].GetDirect(MouseButton.Middle).Action;

        library.Tab = LibraryTab.Keys;
        LibraryItem copy = library.Items.First(i => i.Title == "Copiar");
        Assert.True(copy.ApplyTo(action));
        Assert.Equal((ActionKind.Keys, "Ctrl+C"), (action.Kind, action.Keys));

        library.Tab = LibraryTab.Macros;
        Assert.True(library.Items.Single().ApplyTo(action));
        Assert.Same(editor.Macros[0], action.Macro);
        Assert.Contains("em Meio", library.Items.Single().Subtitle, StringComparison.Ordinal); // "usada em"

        library.Tab = LibraryTab.Actions;
        LibraryItem layer = library.Items.First(i => i.Title.Contains("Jogo", StringComparison.Ordinal));
        Assert.True(layer.ApplyTo(action));
        Assert.Same(editor.Profiles[0].Layers[1], action.Layer);
    }

    [Fact]
    public void Library_SearchFiltersAndExplainsEmptyResults()
    {
        var library = new LibraryViewModel(Editor()) { Tab = LibraryTab.Keys, SearchText = "colar" };
        Assert.Equal("Colar", Assert.Single(library.Items).Title);

        library.SearchText = "xyz";
        Assert.Empty(library.Items);
        Assert.Equal("Nada encontrado para \"xyz\".", library.EmptyText);
    }

    [Fact]
    public void Library_LeftButtonNeedsConfirmation()
    {
        var editor = new ConfigEditorViewModel { ConfirmLeftButton = () => false };
        editor.Load(ConfigDocument.CreateDefault());
        var library = new LibraryViewModel(editor) { Tab = LibraryTab.Keys };
        ActionViewModel left = editor.Profiles[0].Layers[0].GetDirect(MouseButton.Left).Action;
        editor.Tracker.MarkClean();

        Assert.False(library.Items[0].ApplyTo(left)); // recusou: nada muda
        Assert.Equal(ActionKind.None, left.Kind);
    }

    private static MacroEditorViewModel MacroEditor(ConfigEditorViewModel editor, FakeDialogs? dialogs = null) =>
        new(editor.Macros[0], editor, null!, dialogs ?? new FakeDialogs(), () => { });

    [Fact]
    public void MacroSteps_DragToReorder()
    {
        ConfigEditorViewModel editor = Editor();
        MacroEditorViewModel page = MacroEditor(editor);
        StepListViewModel list = Assert.Single(page.Lists);

        list.MoveCommand.Execute(new MoveRequest(0, 2)); // primeiro passo vai para o fim
        Assert.Equal([2, 3, 1], editor.Macros[0].Steps.Select(s => s.Ms));
        Assert.Equal(1, page.SelectedStep!.Ms);
    }

    [Fact]
    public void MacroSteps_DropFromPalette()
    {
        ConfigEditorViewModel editor = Editor();
        MacroEditorViewModel page = MacroEditor(editor);

        page.Lists[0].InsertCommand.Execute(new InsertRequest(StepKind.KeyDown, 1));
        Assert.Equal(StepKind.KeyDown, editor.Macros[0].Steps[1].Kind);
        Assert.Equal(4, editor.Macros[0].Steps.Count);
        Assert.True(editor.Tracker.IsDirty);
    }

    [Fact]
    public void SequenceMode_ShowsThreeListsAndKeepsTheSteps()
    {
        ConfigEditorViewModel editor = Editor();
        MacroEditorViewModel page = MacroEditor(editor);
        MacroItemViewModel macro = editor.Macros[0];

        macro.Mode = Engine.Macros.MacroMode.Sequence;
        Assert.Equal(["Ao apertar", "Enquanto segura", "Ao soltar"], page.Lists.Select(l => l.Title));
        Assert.Equal(3, macro.PressSteps.Count); // os passos de antes viram "ao apertar"

        page.Activate(page.Lists[2]);
        page.AddStepCommand.Execute(StepKind.KeyUp);
        Assert.Single(macro.ReleaseSteps);

        MacroDocument document = macro.ToDocument();
        Assert.Equal("sequence", document.Mode);
        Assert.Empty(document.Steps);
        Assert.Equal(3, document.OnPress!.Count);
        Assert.Empty(document.WhileHolding!);
        Assert.Single(document.OnRelease!);
        Assert.Empty(editor.Validate());

        macro.Mode = Engine.Macros.MacroMode.Once; // voltar não perde nada
        Assert.Single(page.Lists);
        Assert.Equal(3, macro.Steps.Count);
        Assert.Null(macro.ToDocument().OnPress);
    }

    [Fact]
    public void DeletingMacroInUse_WarnsHowManyRulesUseIt()
    {
        ConfigEditorViewModel editor = Editor();
        editor.Profiles[0].Layers[0].GetDirect(MouseButton.Middle).Action.Kind = ActionKind.Macro; // escolhe a única macro
        var dialogs = new FakeDialogs(confirm: false);
        MacroEditorViewModel page = MacroEditor(editor, dialogs);
        Assert.Contains("Meio", page.UsesText, StringComparison.Ordinal);

        page.DeleteCommand.Execute(null);
        Assert.Contains("1 regra(s)", dialogs.Messages.Single(), StringComparison.Ordinal);
        Assert.Single(editor.Macros); // respondeu "não"
    }

    [Fact]
    public void StepComboBoxes_IgnoreTheNullWpfWritesWhenThePageCloses()
    {
        // Regressão: ao sair da página de Macros, o WPF escrevia null na tecla/botão do passo,
        // apagando o valor e marcando a macro como alterada.
        var key = new MacroStepViewModel(StepKind.KeyDown) { Key = "F5" };
        key.KeyText = null!;
        key.KeyText = "  ";
        Assert.Equal("F5", key.Key);

        var click = new MacroStepViewModel(StepKind.Click) { Button = "XButton1" };
        click.PhysicalButton = null;
        click.WheelDirection = null;
        Assert.Equal("XButton1", click.Button);
        Assert.Null(click.WheelDirection); // botão físico não aparece na caixa da roda

        click.PhysicalButton = "Right";
        Assert.Equal("Right", click.Button);
    }
}
