using MouseNonware.Engine;
using MouseNonware.Engine.Actions;
using MouseNonware.Engine.Macros;
using MouseNonware.Engine.Mapping;
using MouseNonware.Engine.Profiles;
using MouseNonware.Storage;

namespace MouseNonware.Tests;

/// <summary>
/// Fase 5, etapa 1: o modo de repetição é da macro (formato 3), e a conversão do formato 2
/// mantém o comportamento de cada botão.
/// </summary>
public class MacroModeTests
{
    /// <summary>Um config no formato 2 com uma camada Base só, com as regras e macros dadas.</summary>
    private static string V2(string bindings, string macros = "") => $$"""
        {
          "formatVersion": 2,
          "profiles": [ { "name": "Padrão", "layers": [ { "name": "Base", "bindings": [ {{bindings}} ] } ] } ],
          "macros": [ {{macros}} ]
        }
        """;

    private const string MacroM = """{ "name": "M", "steps": [ { "type": "delay", "ms": 1 } ] }""";

    private static (ConfigDocument Doc, IReadOnlyList<string> Notes) Migrate(string json)
    {
        ConfigDocument doc = ConfigSerializer.Deserialize(json, out int version, out IReadOnlyList<string> notes);
        Assert.Equal(2, version);
        Assert.Equal(ConfigDocument.CurrentFormatVersion, doc.FormatVersion);
        // A conversão para o formato 4 (mouses, Fase 6) sempre deixa um aviso; aqui interessam os das macros.
        return (doc, [.. notes.Where(n => !n.Contains(MouseDocument.GenericName, StringComparison.Ordinal))]);
    }

    private static List<BindingDocument> Rules(ConfigDocument doc) => doc.Profiles[0].Layers[0].Bindings;

    private static MappingTable Table(ConfigDocument doc, out IReadOnlyList<string> errors)
    {
        ProfileBuildResult result = ConfigMapper.BuildProfiles(doc);
        errors = result.Errors;
        return result.Profiles.Default.Layers[0].Table;
    }

    // ---------- Conversão do formato 2 ----------

    [Fact]
    public void MacroUsedWithOneMode_GetsThatMode()
    {
        (ConfigDocument doc, IReadOnlyList<string> notes) = Migrate(V2(
            """{ "button": "XButton1", "mode": "repeatWhileHeld", "repeatIntervalMs": 50, "action": { "type": "macro", "macro": "M" } }""",
            MacroM));

        MacroDocument macro = Assert.Single(doc.Macros);
        Assert.Equal("repeatWhileHeld", macro.Mode);
        Assert.Equal(50, macro.RepeatIntervalMs);
        Assert.Null(Rules(doc)[0].Mode); // o botão não guarda mais o modo
        Assert.Empty(notes);

        ButtonBinding x1 = Table(doc, out IReadOnlyList<string> errors).GetDirect(MouseButton.XButton1)!;
        Assert.Empty(errors);
        Assert.Equal(TriggerMode.RepeatWhileHeld, x1.Mode); // mesmo comportamento de antes
        Assert.Equal(TimeSpan.FromMilliseconds(50), x1.RepeatInterval);
    }

    [Fact]
    public void MacroUsedWithDifferentModes_KeepsOnceAndCopiesForTheRest()
    {
        (ConfigDocument doc, IReadOnlyList<string> notes) = Migrate(V2(
            """
            { "button": "XButton1", "mode": "toggle", "action": { "type": "macro", "macro": "M" } },
            { "button": "XButton2", "action": { "type": "macro", "macro": "M" } },
            { "button": "Middle", "mode": "repeatWhileHeld", "repeatIntervalMs": 30, "action": { "type": "macro", "macro": "M" } }
            """,
            MacroM));

        Assert.Equal(["M", "M (ligar/desligar)", "M (repetir)"], doc.Macros.Select(m => m.Name));
        Assert.Null(doc.Macros[0].Mode); // a original fica "uma vez", porque é usada assim
        Assert.Equal("toggle", doc.Macros[1].Mode);
        Assert.Equal(100, doc.Macros[1].RepeatIntervalMs); // o padrão antigo vira explícito
        Assert.Equal(30, doc.Macros[2].RepeatIntervalMs);
        Assert.Equal(["M (ligar/desligar)", "M", "M (repetir)"],
            Rules(doc).Select(r => ((MacroActionDocument)r.Action!).Macro));
        Assert.Equal(2, notes.Count);

        MappingTable table = Table(doc, out IReadOnlyList<string> errors);
        Assert.Empty(errors);
        Assert.Equal(TriggerMode.Toggle, table.GetDirect(MouseButton.XButton1)!.Mode);
        Assert.Equal(TriggerMode.Once, table.GetDirect(MouseButton.XButton2)!.Mode);
        Assert.Equal(TriggerMode.RepeatWhileHeld, table.GetDirect(MouseButton.Middle)!.Mode);
    }

    [Fact]
    public void SameModeWithDifferentIntervals_NamesTheCopiesByInterval()
    {
        (ConfigDocument doc, _) = Migrate(V2(
            """
            { "button": "XButton1", "mode": "repeatWhileHeld", "repeatIntervalMs": 50, "action": { "type": "macro", "macro": "M" } },
            { "button": "XButton2", "mode": "repeatWhileHeld", "repeatIntervalMs": 80, "action": { "type": "macro", "macro": "M" } }
            """,
            MacroM));

        Assert.Equal(["M", "M (repetir 80 ms)"], doc.Macros.Select(m => m.Name));
        Assert.Equal(50, doc.Macros[0].RepeatIntervalMs);
        Assert.Equal(80, doc.Macros[1].RepeatIntervalMs);
    }

    [Fact]
    public void CopyName_DoesNotCollideWithAnExistingMacro()
    {
        (ConfigDocument doc, _) = Migrate(V2(
            """
            { "button": "XButton1", "action": { "type": "macro", "macro": "M" } },
            { "button": "XButton2", "mode": "repeatWhileHeld", "action": { "type": "macro", "macro": "M" } }
            """,
            MacroM + """, { "name": "M (repetir)", "steps": [] }"""));

        Assert.Equal(["M", "M (repetir)", "M (repetir) (2)"], doc.Macros.Select(m => m.Name));
    }

    [Fact]
    public void RepeatingKeys_BecomeAOneStepMacro_SharedByEqualRules()
    {
        (ConfigDocument doc, IReadOnlyList<string> notes) = Migrate(V2(
            """
            { "button": "XButton1", "mode": "repeatWhileHeld", "action": { "type": "keys", "keys": "Ctrl+C" } },
            { "button": "XButton2", "mode": "repeatWhileHeld", "action": { "type": "keys", "keys": "ctrl+c" } },
            { "button": "Middle", "mode": "toggle", "repeatIntervalMs": 250, "action": { "type": "mouseClick", "button": "Left" } }
            """));

        Assert.Equal(2, doc.Macros.Count); // as duas regras iguais usam a mesma macro
        MacroDocument copy = doc.Macros[0];
        Assert.StartsWith("Repetir ", copy.Name);
        Assert.Equal(4, copy.Steps.Count); // Ctrl↓ C↓ C↑ Ctrl↑
        Assert.Equal(["keyDown", "keyDown", "keyUp", "keyUp"], copy.Steps.Select(StepType));
        MacroDocument click = doc.Macros[1];
        Assert.StartsWith("Ligar/desligar ", click.Name);
        Assert.Equal(250, click.RepeatIntervalMs);
        Assert.IsType<MouseDownStepDocument>(click.Steps[0]);
        Assert.Contains(notes, n => n.Contains(copy.Name, StringComparison.Ordinal));

        MappingTable table = Table(doc, out IReadOnlyList<string> errors);
        Assert.Empty(errors);
        Assert.Equal(TriggerMode.RepeatWhileHeld, table.GetDirect(MouseButton.XButton1)!.Mode);
        Assert.Same(
            Assert.IsType<MacroAction>(table.GetDirect(MouseButton.XButton1)!.Action).Macro,
            Assert.IsType<MacroAction>(table.GetDirect(MouseButton.XButton2)!.Action).Macro);
        Assert.Equal(TriggerMode.Toggle, table.GetDirect(MouseButton.Middle)!.Mode);
    }

    [Fact]
    public void RepeatingMedia_BecomesAMacroWithTheMediaKey()
    {
        (ConfigDocument doc, _) = Migrate(V2(
            """{ "button": "XButton1", "mode": "repeatWhileHeld", "action": { "type": "media", "command": "VolumeUp" } }"""));

        MacroDocument macro = Assert.Single(doc.Macros);
        Assert.Equal("Repetir Volume +", macro.Name);
        Assert.Equal(nameof(VirtualKey.VolumeUp), Assert.IsType<KeyDownStepDocument>(macro.Steps[0]).Key);
    }

    [Fact]
    public void RepeatingLaunch_OpensOnce_WithANote()
    {
        (ConfigDocument doc, IReadOnlyList<string> notes) = Migrate(V2(
            """{ "button": "XButton1", "mode": "toggle", "action": { "type": "launch", "target": "notepad.exe" } }"""));

        Assert.Empty(doc.Macros);
        Assert.Null(Rules(doc)[0].Mode);
        Assert.IsType<LaunchActionDocument>(Rules(doc)[0].Action);
        Assert.Contains(notes, n => n.Contains("Abrir programa", StringComparison.Ordinal));
    }

    [Fact]
    public void ChordWheelAndShortLong_AreLeftAsTheyWere()
    {
        (ConfigDocument doc, _) = Migrate(V2(
            """
            { "button": "WheelUp", "whileHeld": "XButton1", "mode": "toggle", "action": { "type": "macro", "macro": "M" } },
            { "button": "XButton2", "mode": "shortLong", "repeatIntervalMs": 70, "action": { "type": "macro", "macro": "M" },
              "longAction": { "type": "keys", "keys": "A" } }
            """,
            MacroM));

        Assert.Null(Rules(doc)[0].Mode);             // a combinação nunca repetiu: o modo só sai
        Assert.Equal("shortLong", Rules(doc)[1].Mode); // curto/longo continua no botão
        Assert.Null(Assert.Single(doc.Macros).Mode);   // nenhum desses usos muda a macro
        Assert.Equal("M", ((MacroActionDocument)Rules(doc)[0].Action!).Macro);
    }

    [Fact]
    public void Migration_KeepsTheFileValid_ForTheDefaultConfig()
    {
        // O padrão escrito no formato 2 (perfis direto na raiz, sem a lista de mouses).
        ConfigDocument expected = ConfigDocument.CreateDefault();
        var root = System.Text.Json.Nodes.JsonNode.Parse(ConfigSerializer.Serialize(expected))!.AsObject();
        var mice = root["mice"]!.AsArray();
        var profiles = mice[0]!["profiles"]!.DeepClone();
        root.Remove("mice");
        root.Remove("showMouseToast");
        root["profiles"] = profiles;
        root["formatVersion"] = 2;
        (ConfigDocument doc, IReadOnlyList<string> notes) = Migrate(root.ToJsonString());

        Assert.Empty(notes);
        Assert.Empty(ConfigMapper.BuildProfiles(doc).Errors);
        doc.Mice[0].Id = expected.Mice[0].Id; // o id do cartão é sorteado na conversão
        Assert.Equal(ConfigSerializer.Serialize(expected), ConfigSerializer.Serialize(doc));
    }

    [Fact]
    public void Store_ExplainsWhatTheConversionChanged()
    {
        string dir = Path.Combine(Path.GetTempPath(), "MouseNonwareTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var store = new ConfigStore(Path.Combine(dir, "config.json"));
            File.WriteAllText(store.FilePath, V2(
                """{ "button": "XButton1", "mode": "repeatWhileHeld", "action": { "type": "keys", "keys": "A" } }"""));

            ConfigLoadResult result = store.LoadOrCreateDefault();

            Assert.Null(result.Error);
            Assert.Contains($"do formato 2 para o {ConfigDocument.CurrentFormatVersion}", result.Notice, StringComparison.Ordinal);
            Assert.Contains("\"Repetir A\"", result.Notice, StringComparison.Ordinal);
            Assert.Single(Directory.GetFiles(store.BackupDirectory, "pre-migracao-v2-*.json"));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void OldProfileExport_IsConvertedOnImport()
    {
        const string export = """
            {
              "formatVersion": 2,
              "kind": "mouseNonwareProfile",
              "profile": { "name": "Jogo", "apps": ["jogo.exe"], "layers": [ { "name": "Base", "bindings": [
                  { "button": "XButton1", "mode": "repeatWhileHeld", "action": { "type": "macro", "macro": "Pular" } }
              ] } ] },
              "macros": [ { "name": "Pular", "steps": [ { "type": "delay", "ms": 1 } ] } ]
            }
            """;

        ProfileImportResult result = ProfileTransfer.ImportProfile(ConfigDocument.CreateDefault(), export);

        MacroDocument macro = Assert.Single(result.Document.Macros);
        Assert.Equal("repeatWhileHeld", macro.Mode);
        Assert.Null(result.Document.Profiles[^1].Layers[0].Bindings[0].Mode);
        Assert.DoesNotContain(ConfigMapper.BuildProfiles(result.Document).Errors, e => !e.Contains("jogo.exe", StringComparison.Ordinal));
    }

    [Fact]
    public void ImportedMacro_WithSameStepsButOtherMode_IsKeptApart()
    {
        ConfigDocument target = ConfigDocument.CreateDefault();
        target.Macros.Add(new MacroDocument { Name = "Pular", Steps = [new DelayStepDocument { Ms = 1 }] });
        const string export = """
            {
              "formatVersion": 3,
              "kind": "mouseNonwareProfile",
              "profile": { "name": "Jogo", "apps": ["jogo.exe"], "layers": [ { "name": "Base", "bindings": [
                  { "button": "XButton1", "action": { "type": "macro", "macro": "Pular" } }
              ] } ] },
              "macros": [ { "name": "Pular", "mode": "toggle", "steps": [ { "type": "delay", "ms": 1 } ] } ]
            }
            """;

        ProfileImportResult result = ProfileTransfer.ImportProfile(target, export);

        Assert.Equal(["Pular", "Pular (importada)"], result.Document.Macros.Select(m => m.Name));
    }

    // ---------- Formato 3 ----------

    private static ConfigDocument V3(string bindings, string macros) => ConfigSerializer.Deserialize($$"""
        {
          "formatVersion": 3,
          "profiles": [ { "name": "Padrão", "layers": [ { "name": "Base", "bindings": [ {{bindings}} ] } ] } ],
          "macros": [ {{macros}} ]
        }
        """);

    private const string Repeating = """{ "name": "R", "mode": "repeatWhileHeld", "repeatIntervalMs": 40, "steps": [ { "type": "delay", "ms": 1 } ] }""";

    [Fact]
    public void RepeatingMacro_OnTheWheelOrInACombination_RunsOnce()
    {
        ConfigDocument doc = V3(
            """
            { "button": "WheelUp", "action": { "type": "macro", "macro": "R" } },
            { "button": "WheelDown", "whileHeld": "XButton1", "action": { "type": "macro", "macro": "R" } },
            { "button": "XButton2", "mode": "shortLong", "action": { "type": "macro", "macro": "R" }, "longAction": { "type": "macro", "macro": "R" } }
            """,
            Repeating);

        MappingTable table = Table(doc, out IReadOnlyList<string> errors);

        Assert.Empty(errors); // não é erro: a roda não tem "segurar"
        Assert.Equal(TriggerMode.Once, table.GetDirect(MouseButton.WheelUp)!.Mode);
        Assert.Equal(TriggerMode.ShortLong, table.GetDirect(MouseButton.XButton2)!.Mode);
    }

    [Theory]
    [InlineData("repeatWhileHeld")]
    [InlineData("toggle")]
    public void ButtonWithRepeatMode_InFormat3_IsAnError(string mode)
    {
        ConfigDocument doc = V3($$"""{ "button": "XButton1", "mode": "{{mode}}", "action": { "type": "keys", "keys": "A" } }""", "");

        Table(doc, out IReadOnlyList<string> errors);

        Assert.Contains("escolhidos na macro", Assert.Single(errors), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{ "name": "X", "mode": "sequence", "steps": [] }""", "sequência está vazia")]
    [InlineData("""{ "name": "X", "mode": "voar", "steps": [] }""", "modo desconhecido")]
    [InlineData("""{ "name": "X", "mode": "toggle", "repeatIntervalMs": 2, "steps": [] }""", "intervalo")]
    public void InvalidMacroMode_IsReported(string macro, string expected)
    {
        ConfigDocument doc = V3("", macro);

        Table(doc, out IReadOnlyList<string> errors);

        Assert.Contains(expected, Assert.Single(errors), StringComparison.Ordinal);
    }

    [Fact]
    public void MacroMode_SurvivesSaveAndLoad()
    {
        ConfigDocument doc = V3("", Repeating);
        ConfigDocument again = ConfigSerializer.Deserialize(ConfigSerializer.Serialize(doc));

        Assert.Equal("repeatWhileHeld", again.Macros[0].Mode);
        Assert.Equal(40, again.Macros[0].RepeatIntervalMs);
        Assert.Null(again.Macros[0].OnPress); // partes da Sequência só aparecem quando usadas
    }

    [Fact]
    public void Macro_RejectsTooShortInterval() =>
        Assert.Throws<ArgumentException>(() => new Macro("X", [], MacroMode.RepeatWhileHeld, TimeSpan.FromMilliseconds(1)));

    private static string StepType(MacroStepDocument step) => step switch
    {
        KeyDownStepDocument => "keyDown",
        KeyUpStepDocument => "keyUp",
        _ => step.GetType().Name,
    };
}
