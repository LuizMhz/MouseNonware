using MouseNonware.App.ViewModels;
using MouseNonware.App.ViewModels.Editor;
using MouseNonware.Engine.Devices;
using MouseNonware.Storage;
using MouseNonware.Storage.Catalog;

namespace MouseNonware.App.Tests;

/// <summary>Fase 6: tela inicial (cartões) e "Adicionar mouse".</summary>
public class MicePagesTests
{
    private static readonly MouseDevice Viper = new("container:viper", 0x1532, 0x00C0, "Razer Viper V3 Pro");
    private static readonly MouseDevice Zowie = new("container:zowie", 0x1AF3, 0x0001, "ZOWIE Gaming mouse");

    private static ConfigEditorViewModel Editor(params string[] models)
    {
        var editor = new ConfigEditorViewModel { ConfirmLeftButton = () => true };
        editor.Load(ConfigDocument.CreateForNewInstall());
        foreach (string model in models)
        {
            editor.AddMouse(MouseCatalog.Default.Find(model));
        }

        return editor;
    }

    [Fact]
    public void Catalog_GuessesOnlyWhenTheDeviceNameContainsTheModel()
    {
        Assert.Equal("razer-viper-v3-pro", MouseCatalog.Default.Guess("Razer Viper V3 Pro", 0x1532)?.Id);
        Assert.Null(MouseCatalog.Default.Guess("ZOWIE Gaming mouse", 0x1AF3)); // a Zowie não diz o modelo
        Assert.Null(MouseCatalog.Default.Guess("Razer Viper V3 Pro", 0x046D)); // outra marca pelo VID: não arrisca
        Assert.Null(MouseCatalog.Default.Guess(null, 0x1532));
    }

    [Fact]
    public void Catalog_HasTheZowieZa12_TheUsersCurrentMouse()
    {
        // O usuário está com um Zowie ZA12 enquanto o ULX está na revisão (15/12/2026).
        // A Zowie não informa o modelo (o nome do aparelho é "ZOWIE Gaming mouse"), então a busca acha.
        Assert.Contains(MouseCatalog.Default.Search("za12", 0x1AF3), m => m.Id == "zowie-za12");
        Assert.Equal(MouseFamily.Ambidextrous, MouseCatalog.Default.Find("zowie-za12").Family);
    }

    [Fact]
    public void AddPage_PreselectsTheActiveDevice_GuessesTheModel_AndLinksIt()
    {
        ConfigEditorViewModel editor = Editor();
        MouseItemViewModel? added = null;
        var page = new AddMousePageViewModel(editor, [Zowie, Viper], Viper, null, m => added = m, () => { });

        Assert.Equal(Viper, page.SelectedDevice?.Device);
        Assert.Equal("razer-viper-v3-pro", page.SelectedResult?.Model.Id);
        Assert.True(page.HasVariants);

        page.ConfirmCommand.Execute(null);

        Assert.NotNull(added);
        Assert.Same(added, Assert.Single(editor.Mice));
        Assert.Equal("container:viper", Assert.Single(added.Devices).Key);
        Assert.StartsWith("Razer Viper V3 PRO ", added.Name, StringComparison.Ordinal); // com a versão escolhida
    }

    [Fact]
    public void AddPage_WithoutAGuess_StartsOnTheGenericModel_AndCanSkipTheDevice()
    {
        ConfigEditorViewModel editor = Editor();
        var page = new AddMousePageViewModel(editor, [Zowie], Zowie, null, _ => { }, () => { });

        Assert.Equal(MouseCatalogIds.Generic, page.SelectedResult?.Model.Id);
        page.SearchText = "fk2";
        Assert.Equal("zowie-fk2-dw", page.SelectedResult?.Model.Id);

        page.ClearDeviceCommand.Execute(null);
        page.ConfirmCommand.Execute(null);

        Assert.Empty(Assert.Single(editor.Mice).Devices); // sem aparelho: vale para qualquer mouse
    }

    [Fact]
    public void AddPage_ChangeModel_KeepsTheProfiles()
    {
        ConfigEditorViewModel editor = Editor("finalmouse-ulx");
        MouseItemViewModel card = editor.Mice[0];
        ProfileViewModel profile = editor.ProfilesOf(card)[0];
        var page = new AddMousePageViewModel(editor, [], null, card, _ => { }, () => { });

        Assert.Equal("finalmouse-ulx", page.SelectedResult?.Model.Id);
        page.SearchText = "x3 lhd";
        page.ConfirmCommand.Execute(null);

        Assert.Equal("pulsar-x3-lhd", card.ModelId);
        Assert.Equal(MouseFamily.ErgonomicLeft, card.Family);
        Assert.Same(profile, editor.ProfilesOf(card)[0]);
    }

    [Fact]
    public void Home_LinkActive_MovesTheDeviceBetweenCards()
    {
        ConfigEditorViewModel editor = Editor("finalmouse-ulx", "zowie-fk2-dw");
        MouseDevice? active = Zowie;
        var home = new HomePageViewModel(editor, new FakeDialogs(), () => active, _ => { }, _ => { });

        home.LinkActiveCommand.Execute(editor.Mice[0]);
        Assert.Single(editor.Mice[0].Devices);
        Assert.True(editor.Mice[1].IsUnused is false); // agora é o único sem aparelho: vale para qualquer mouse

        home.LinkActiveCommand.Execute(editor.Mice[1]);
        Assert.Empty(editor.Mice[0].Devices);
        Assert.Single(editor.Mice[1].Devices);
        Assert.Contains("saiu de", home.MessageText, StringComparison.Ordinal);

        active = null;
        home.LinkActiveCommand.Execute(editor.Mice[0]);
        Assert.Contains("Mexa o mouse", home.MessageText, StringComparison.Ordinal);
    }

    [Fact]
    public void Home_SecondCardWithoutDevice_IsMarkedUnused()
    {
        ConfigEditorViewModel editor = Editor("finalmouse-ulx", "lamzu-thorn");

        Assert.False(editor.Mice[0].IsUnused);
        Assert.True(editor.Mice[1].IsUnused);

        editor.LinkDevice(editor.Mice[0], Viper);
        Assert.False(editor.Mice[1].IsUnused);
    }

    [Fact]
    public void Home_RemoveAsksFirst_AndCards_EndWithTheAddCard()
    {
        ConfigEditorViewModel editor = Editor("finalmouse-ulx");
        var no = new HomePageViewModel(editor, new FakeDialogs(confirm: false), () => null, _ => { }, _ => { });
        Assert.Equal(2, no.Cards.Count);
        Assert.Same(AddMouseCard.Instance, no.Cards[^1]);

        no.RemoveCommand.Execute(editor.Mice[0]);
        Assert.Single(editor.Mice);

        var yes = new HomePageViewModel(editor, new FakeDialogs(), () => null, _ => { }, _ => { });
        yes.RemoveCommand.Execute(editor.Mice[0]);
        Assert.Empty(editor.Mice);
        Assert.True(yes.IsEmpty);
        Assert.Same(AddMouseCard.Instance, Assert.Single(yes.Cards));
    }

    [Fact]
    public void Home_BlankName_GoesBackToTheModelName()
    {
        ConfigEditorViewModel editor = Editor("finalmouse-ulx");
        var home = new HomePageViewModel(editor, new FakeDialogs(), () => null, _ => { }, _ => { });
        MouseItemViewModel card = editor.Mice[0];

        home.RenameCommand.Execute(card);
        Assert.True(card.IsRenaming);
        card.Name = "   ";
        home.EndRenameCommand.Execute(card);

        Assert.False(card.IsRenaming);
        Assert.Equal("Finalmouse ULX", card.Name);
    }
}
