using MouseNonware.Engine;
using MouseNonware.Storage;
using MouseNonware.Storage.Catalog;

namespace MouseNonware.Tests;

/// <summary>Fase 6: formato 4 (lista de mouses), escolha do mouse em uso e catálogo.</summary>
public class MiceConfigTests
{
    private const string V3 = """
        {
          "formatVersion": 3,
          "excludedApps": [ "VALORANT-Win64-Shipping.exe" ],
          "profiles": [
            { "name": "Padrão", "apps": [], "layers": [ { "name": "Base", "bindings": [
              { "button": "XButton1", "action": { "type": "keys", "keys": "Ctrl+C" } } ] } ] },
            { "name": "Chrome", "apps": [ "chrome.exe" ], "layers": [ { "name": "Base", "bindings": [] } ] }
          ],
          "macros": []
        }
        """;

    [Fact]
    public void Version3_BecomesTheGenericMouse_ValidForAnyMouse()
    {
        ConfigDocument doc = ConfigSerializer.Deserialize(V3, out int version, out IReadOnlyList<string> notes);

        Assert.Equal(3, version);
        Assert.Equal(4, doc.FormatVersion);
        MouseDocument mouse = Assert.Single(doc.Mice);
        Assert.Equal(MouseDocument.GenericName, mouse.Name);
        Assert.Equal(MouseCatalogIds.Generic, mouse.Model);
        Assert.Empty(mouse.Devices);
        Assert.Equal(["Padrão", "Chrome"], mouse.Profiles.Select(p => p.Name));
        Assert.Contains(notes, n => n.Contains("qualquer mouse", StringComparison.Ordinal));

        MiceBuildResult build = ConfigMapper.BuildMice(doc);
        Assert.Empty(build.Errors);
        CompiledMouse chosen = Assert.IsType<CompiledMouse>(build.Choose("container:qualquer-um"));
        Assert.True(chosen.IsCatchAll);
        Assert.False(build.NeedsDeviceDetection); // um cartão só, sem aparelho: o Raw Input nem liga
        Assert.Equal("Padrão", chosen.Profiles.Default.Name);
    }

    [Fact]
    public void Version4_RoundTrips_WithDevices()
    {
        ConfigDocument doc = ConfigSerializer.Deserialize(V3);
        doc.Mice[0].Devices.Add(new MouseDeviceDocument { Key = "container:a", VendorId = "1AF3", ProductId = "0001", Name = "ZOWIE Gaming mouse" });
        doc.Mice[0].Color = "white";

        ConfigDocument again = ConfigSerializer.Deserialize(ConfigSerializer.Serialize(doc), out int version);

        Assert.Equal(4, version);
        Assert.Equal("container:a", Assert.Single(again.Mice[0].Devices).Key);
        Assert.Equal("white", again.Mice[0].Color);
        Assert.DoesNotContain("\"profiles\": [\n    {", ConfigSerializer.Serialize(again)[..60], StringComparison.Ordinal);
    }

    [Fact]
    public void Choose_PrefersTheLinkedCard_ThenAnyMouse_ThenNothing()
    {
        var doc = new ConfigDocument();
        doc.Mice.Add(Mouse("ULX", ["container:ulx"], "Ctrl+A"));
        doc.Mice.Add(Mouse("Genérico", [], "Ctrl+B"));

        MiceBuildResult build = ConfigMapper.BuildMice(doc);

        Assert.True(build.NeedsDeviceDetection);
        Assert.Equal("ULX", build.Choose("CONTAINER:ULX")!.Name); // sem diferenciar maiúsculas
        Assert.Equal("Genérico", build.Choose("container:outro")!.Name);
        Assert.Equal("Genérico", build.Choose(null)!.Name); // ainda nenhum movimento

        doc.Mice.RemoveAt(1);
        MiceBuildResult onlyLinked = ConfigMapper.BuildMice(doc);
        Assert.Null(onlyLinked.Choose("container:emprestado")); // mouse fora dos cartões: sem remapear
        Assert.Null(onlyLinked.Choose(null));
    }

    [Fact]
    public void Unassigned_KeepsTheExclusionList()
    {
        var doc = new ConfigDocument { ExcludedApps = ["jogo.exe"] };
        doc.Mice.Add(Mouse("ULX", ["container:ulx"], "Ctrl+A"));

        MiceBuildResult build = ConfigMapper.BuildMice(doc);

        Assert.Equal("jogo.exe", Assert.Single(build.Unassigned.ExcludedApps));
        Assert.False(build.Unassigned.Default.UsesButton(MouseButton.XButton1));
    }

    [Fact]
    public void SameDeviceInTwoCards_IsReported_AndTheFirstWins()
    {
        var doc = new ConfigDocument();
        doc.Mice.Add(Mouse("A", ["container:x"], "Ctrl+A"));
        doc.Mice.Add(Mouse("B", ["container:x"], "Ctrl+B"));

        MiceBuildResult build = ConfigMapper.BuildMice(doc);

        Assert.Contains(build.Errors, e => e.Contains("já está ligado ao cartão \"A\"", StringComparison.Ordinal));
        Assert.Equal("A", build.Choose("container:x")!.Name);
    }

    [Fact]
    public void Errors_NameTheMouse_WhenThereAreSeveral()
    {
        var doc = new ConfigDocument();
        doc.Mice.Add(Mouse("A", [], "Ctrl+A"));
        doc.Mice.Add(new MouseDocument { Id = "b", Name = "B" }); // sem perfis

        IReadOnlyList<string> errors = ConfigMapper.BuildMice(doc).Errors;

        Assert.Contains(errors, e => e.StartsWith("Mouse \"B\", ", StringComparison.Ordinal) && e.Contains("nenhum perfil", StringComparison.Ordinal));
    }

    [Fact]
    public void NewInstall_HasNoMouse_AndRemapsNothing()
    {
        ConfigDocument doc = ConfigDocument.CreateForNewInstall();

        MiceBuildResult build = ConfigMapper.BuildMice(doc);

        Assert.Empty(doc.Mice);
        Assert.Empty(build.Errors);
        Assert.Null(build.Choose("container:qualquer"));
    }

    [Fact]
    public void Catalog_LoadsTheEmbeddedFile()
    {
        MouseCatalog catalog = MouseCatalog.Default;

        Assert.True(catalog.Models.Count > 80);
        Assert.True(catalog.Models[0].IsGeneric);
        Assert.Equal(catalog.Models.Count, catalog.Models.Select(m => m.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(Enum.GetValues<MouseFamily>(), family => Assert.Contains(catalog.Models, m => m.Family == family));
        Assert.Equal(MouseFamily.ErgonomicLeft, catalog.Find("pulsar-x3-lhd").Family);
        Assert.Contains("Prophecy Large", catalog.Find("finalmouse-ulx").Variants);
        Assert.Same(catalog.Generic, catalog.Find("modelo-que-nao-existe"));
    }

    [Fact]
    public void Catalog_Search_MatchesBrandNameAndVariant_IgnoringAccentsAndCase()
    {
        MouseCatalog catalog = MouseCatalog.Default;

        Assert.Equal("finalmouse-ulx", Assert.Single(catalog.Search("ulx")).Id);
        Assert.Equal("finalmouse-ulx", Assert.Single(catalog.Search("prophecy")).Id);
        Assert.Contains(catalog.Search("GENERICO"), m => m.IsGeneric);
        Assert.Contains(catalog.Search("razer deathadder"), m => m.Id == "razer-deathadder-v3-pro");
    }

    [Fact]
    public void Catalog_Search_PutsTheConnectedBrandFirst()
    {
        IReadOnlyList<CatalogModel> results = MouseCatalog.Default.Search("", vendorId: 0x1AF3);

        Assert.True(results[0].IsGeneric);
        Assert.Equal("Zowie", results[1].Brand);
        Assert.Equal("Zowie", MouseCatalog.Default.VendorName(0x1AF3));
        Assert.Null(MouseCatalog.Default.VendorName(0xBEEF));
    }

    private static MouseDocument Mouse(string name, string[] devices, string keys) => new()
    {
        Id = name.ToLowerInvariant(),
        Name = name,
        Devices = [.. devices.Select(d => new MouseDeviceDocument { Key = d })],
        Profiles =
        [
            new ProfileDocument
            {
                Name = ProfileDocument.DefaultName,
                Layers = [new LayerDocument { Name = LayerDocument.BaseName, Bindings = [new() { Button = "XButton1", Action = new KeysActionDocument { Keys = keys } }] }],
            },
        ],
    };
}
