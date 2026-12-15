using MouseNonware.App.ViewModels.Editor;
using MouseNonware.Engine.Devices;
using MouseNonware.Storage;
using MouseNonware.Storage.Catalog;

namespace MouseNonware.App.Tests;

/// <summary>Fase 6: o editor com vários mouses (cada cartão com os próprios perfis).</summary>
public class MiceEditorTests
{
    private static ConfigDocument TwoMice()
    {
        var doc = new ConfigDocument();
        doc.Mice.Add(Mouse("a1", "ULX", "finalmouse-ulx", "Ctrl+A", "container:ulx"));
        doc.Mice.Add(Mouse("b2", "Zowie", "zowie-fk2-dw", "Ctrl+B"));
        doc.Macros.Add(new MacroDocument { Name = "M", Steps = [new DelayStepDocument { Ms = 5 }] });
        doc.Mice[1].Profiles[0].Layers[0].Bindings.Insert(0, new BindingDocument { Button = "Middle", Action = new MacroActionDocument { Macro = "M" } });
        return doc;
    }

    private static MouseDocument Mouse(string id, string name, string model, string keys, string? device = null) => new()
    {
        Id = id,
        Name = name,
        Model = model,
        Devices = device is null ? [] : [new MouseDeviceDocument { Key = device, VendorId = "361D", ProductId = "0100", Name = "ULX" }],
        Profiles =
        [
            new ProfileDocument
            {
                Name = ProfileDocument.DefaultName,
                Layers = [new LayerDocument { Name = LayerDocument.BaseName, Bindings = [new() { Button = "XButton1", Action = new KeysActionDocument { Keys = keys } }] }],
            },
        ],
    };

    private static ConfigEditorViewModel Load(ConfigDocument document)
    {
        var editor = new ConfigEditorViewModel { ConfirmLeftButton = () => true };
        editor.Load(document);
        return editor;
    }

    [Fact]
    public void OpenAndSave_KeepsEveryMouseIdentical()
    {
        ConfigDocument original = TwoMice();
        Assert.Equal(ConfigSerializer.Serialize(original), ConfigSerializer.Serialize(Load(original).ToDocument()));
    }

    [Fact]
    public void SelectingAMouse_ShowsItsProfiles_WithoutCountingAsChange()
    {
        ConfigEditorViewModel editor = Load(TwoMice());
        Assert.Equal("ULX", editor.SelectedMouse!.Name);
        Assert.Equal("Ctrl+A", Keys(editor));

        editor.SelectMouse(editor.Mice[1]);

        Assert.Equal("Ctrl+B", Keys(editor));
        Assert.False(editor.Tracker.IsDirty);
        Assert.Equal(ConfigSerializer.Serialize(TwoMice()), ConfigSerializer.Serialize(editor.ToDocument()));
    }

    [Fact]
    public void EditingOneMouse_DoesNotTouchTheOther()
    {
        ConfigEditorViewModel editor = Load(TwoMice());
        editor.Profiles[0].Layers[0].AllBindings.First(b => b.Button == Engine.MouseButton.XButton1).Action.Keys = "Ctrl+Z";
        editor.SelectMouse(editor.Mice[1]);

        ConfigDocument saved = editor.ToDocument();

        Assert.True(editor.Tracker.IsDirty);
        Assert.Equal("Ctrl+Z", ((KeysActionDocument)saved.Mice[0].Profiles[0].Layers[0].Bindings[0].Action!).Keys);
        Assert.Equal("Ctrl+B", ((KeysActionDocument)saved.Mice[1].Profiles[0].Layers[0].Bindings.Single(b => b.Button == "XButton1").Action!).Keys);
    }

    [Fact]
    public void Reload_KeepsTheSameMouseOpen()
    {
        ConfigEditorViewModel editor = Load(TwoMice());
        editor.SelectMouse(editor.Mice[1]);

        editor.Load(TwoMice());

        Assert.Equal("Zowie", editor.SelectedMouse!.Name);
        Assert.Equal("Ctrl+B", Keys(editor));
    }

    [Fact]
    public void MacroUses_CountEveryMouse()
    {
        ConfigEditorViewModel editor = Load(TwoMice()); // a macro está no Zowie, mas o ULX está aberto
        Assert.Equal(1, editor.CountUses(editor.Macros[0]));
    }

    [Fact]
    public void AddMouse_GetsAnEmptyDefaultProfile_AndAUniqueName()
    {
        ConfigEditorViewModel editor = Load(TwoMice());
        CatalogModel ulx = MouseCatalog.Default.Find("finalmouse-ulx");

        MouseItemViewModel first = editor.AddMouse(ulx, "Prophecy");
        MouseItemViewModel second = editor.AddMouse(ulx, "Prophecy");

        Assert.Equal("Finalmouse ULX Prophecy", first.Name);
        Assert.Equal("Finalmouse ULX Prophecy (2)", second.Name);
        Assert.True(editor.Tracker.IsDirty);
        MouseDocument saved = editor.ToDocument().Mice[2];
        Assert.Equal("finalmouse-ulx", saved.Model);
        Assert.Empty(Assert.Single(Assert.Single(saved.Profiles).Layers).Bindings);
        Assert.Empty(ConfigMapper.BuildMice(editor.ToDocument()).Errors);
    }

    [Fact]
    public void LinkingADevice_MovesItFromAnotherCard()
    {
        ConfigEditorViewModel editor = Load(TwoMice());
        var device = new MouseDevice("container:ulx", 0x361D, 0x0100, "ULX");

        editor.LinkDevice(editor.Mice[1], device);

        Assert.Empty(editor.Mice[0].Devices);
        MouseDeviceDocument linked = Assert.Single(editor.Mice[1].Devices);
        Assert.Equal(("361D", "0100", "ULX"), (linked.VendorId, linked.ProductId, linked.Name));
        Assert.Equal("Qualquer mouse", editor.Mice[0].DevicesText);
        Assert.Equal("ULX", editor.Mice[1].DevicesText);
    }

    [Fact]
    public void RemovingTheOpenMouse_OpensTheNextOne()
    {
        ConfigEditorViewModel editor = Load(TwoMice());

        editor.RemoveMouse(editor.Mice[0]);

        Assert.Equal("Zowie", editor.SelectedMouse!.Name);
        Assert.Equal("Ctrl+B", Keys(editor));
        Assert.Single(editor.ToDocument().Mice);

        editor.RemoveMouse(editor.Mice[0]);
        Assert.Null(editor.SelectedMouse);
        Assert.Empty(editor.Profiles);
        Assert.Empty(editor.ToDocument().Mice);
    }

    [Fact]
    public void Model_ComesFromTheCatalog()
    {
        ConfigEditorViewModel editor = Load(TwoMice());
        Assert.Equal(MouseFamily.Ambidextrous, editor.Mice[1].Family);
        Assert.Equal("Finalmouse ULX", editor.Mice[0].ModelText);
    }

    private static string Keys(ConfigEditorViewModel editor) =>
        editor.Profiles[0].Layers[0].AllBindings.First(b => b.Button == Engine.MouseButton.XButton1).Action.Keys;
}
