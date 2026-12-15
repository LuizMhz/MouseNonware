using MouseNonware.Engine;
using MouseNonware.Engine.Actions;
using MouseNonware.Engine.Macros;
using MouseNonware.Engine.Mapping;
using MouseNonware.Storage;

namespace MouseNonware.Tests;

/// <summary>
/// Testes do formato do arquivo. Vários usam JSON da versão 1 de propósito: eles também
/// conferem que a migração para a versão 2 mantém o comportamento.
/// </summary>
public class ConfigTests
{
    /// <summary>Tabela da camada base do perfil padrão + mensagens.</summary>
    internal static (MappingTable Table, IReadOnlyList<string> Errors) Build(ConfigDocument document)
    {
        ProfileBuildResult result = ConfigMapper.BuildProfiles(document);
        return (result.Profiles.Default.Layers[0].Table, result.Errors);
    }

    [Fact]
    public void Default_RoundTrips_AndBuildsTestMapping()
    {
        string json = ConfigSerializer.Serialize(ConfigDocument.CreateDefault());
        ConfigDocument doc = ConfigSerializer.Deserialize(json);
        var result = Build(doc);

        Assert.Empty(result.Errors);
        Assert.Equal(new KeyChordAction(KeyChord.Parse("Ctrl+C")), result.Table.GetDirect(MouseButton.XButton1)!.Action);
        Assert.Equal(new KeyChordAction(KeyChord.Parse("Ctrl+V")), result.Table.GetDirect(MouseButton.XButton2)!.Action);
        ChordRule chord = Assert.Single(result.Table.GetChords(MouseButton.WheelUp));
        Assert.Equal(MouseButton.XButton1, chord.HeldButton);
        Assert.Equal(new MediaAction(MediaCommand.VolumeUp), chord.Action);
    }

    [Fact]
    public void AcceptsCommentsTrailingCommasAndTypeAnywhere()
    {
        const string json = """
            {
              // comentário do usuário
              "formatVersion": 1,
              "bindings": [
                { "button": "middle", "action": { "button": "XButton1", "type": "mouseClick" }, },
              ],
            }
            """;

        var result = Build(ConfigSerializer.Deserialize(json));
        Assert.Empty(result.Errors);
        Assert.Equal(new MouseClickAction(MouseButton.XButton1), result.Table.GetDirect(MouseButton.Middle)!.Action);
    }

    [Fact]
    public void InvalidRules_AreSkippedWithMessages_OthersStillWork()
    {
        const string json = """
            {
              "formatVersion": 1,
              "bindings": [
                { "button": "Banana", "action": { "type": "keys", "keys": "A" } },
                { "button": "XButton1", "action": { "type": "keys", "keys": "Ctrl+Nada" } },
                { "button": "WheelUp", "whileHeld": "WheelDown", "action": { "type": "keys", "keys": "A" } },
                { "button": "XButton2", "action": { "type": "keys", "keys": "Ctrl+V" } },
                { "button": "XButton2", "action": { "type": "keys", "keys": "Ctrl+X" } }
              ]
            }
            """;

        var result = Build(ConfigSerializer.Deserialize(json));
        Assert.Equal(4, result.Errors.Count);
        Assert.Equal(new KeyChordAction(KeyChord.Parse("Ctrl+V")), result.Table.GetDirect(MouseButton.XButton2)!.Action);
        Assert.Null(result.Table.GetDirect(MouseButton.XButton1));
    }

    [Theory]
    [InlineData("""{ "formatVersion": 99, "bindings": [] }""")]
    [InlineData("""{ "bindings": [] }""")]
    [InlineData("""[1, 2, 3]""")]
    [InlineData("""{ isto não é json""")]
    public void InvalidFiles_ThrowConfigFormatException(string json) =>
        Assert.Throws<ConfigFormatException>(() => ConfigSerializer.Deserialize(json));

    [Fact]
    public void Store_CreatesDefaultFile_ThenReadsIt()
    {
        string dir = Path.Combine(Path.GetTempPath(), "MouseNonwareTests", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new ConfigStore(Path.Combine(dir, "config.json"));

            ConfigLoadResult first = store.LoadOrCreateDefault();
            Assert.True(first.CreatedDefault);
            Assert.True(File.Exists(store.FilePath));

            ConfigLoadResult second = store.LoadOrCreateDefault();
            Assert.False(second.CreatedDefault);
            Assert.Null(second.Error);
            // Fase 6: a primeira configuração não tem mouse (a tela inicial mostra "Adicionar mouse").
            Assert.Empty(second.Document!.Mice);
            Assert.Equal(ConfigDocument.DefaultExcludedApps, second.Document.ExcludedApps);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Phase2_AllActionTypes_ModesAndMacros()
    {
        const string json = """
            {
              "formatVersion": 1,
              "macros": [
                { "name": "Assinatura", "steps": [
                    { "type": "keyDown", "key": "LShift" },
                    { "type": "delay", "ms": 30 },
                    { "type": "keyUp", "key": "LShift" },
                    { "type": "randomDelay", "minMs": 20, "maxMs": 60 },
                    { "type": "click", "button": "Left" },
                    { "type": "wheel", "button": "WheelDown" }
                ] }
              ],
              "bindings": [
                { "button": "XButton1", "mode": "repeatWhileHeld", "repeatIntervalMs": 50, "action": { "type": "mouseClick", "button": "Left" } },
                { "button": "XButton2", "mode": "shortLong", "longPressMs": 500,
                  "action": { "type": "media", "command": "PlayPause" }, "longAction": { "type": "macro", "macro": "assinatura" } },
                { "button": "Middle", "mode": "toggle", "action": { "type": "keySequence", "sequence": ["Ctrl+A", "Ctrl+C"], "delayMs": 10 } },
                { "button": "Right", "action": { "type": "disable" } },
                { "button": "WheelLeft", "action": { "type": "launch", "target": "%WINDIR%\\notepad.exe" } }
              ]
            }
            """;

        var result = Build(ConfigSerializer.Deserialize(json));
        Assert.Empty(result.Errors);

        ButtonBinding x1 = result.Table.GetDirect(MouseButton.XButton1)!;
        Assert.Equal(TriggerMode.RepeatWhileHeld, x1.Mode);
        Assert.Equal(TimeSpan.FromMilliseconds(50), x1.RepeatInterval);

        ButtonBinding x2 = result.Table.GetDirect(MouseButton.XButton2)!;
        Assert.Equal(TriggerMode.ShortLong, x2.Mode);
        Assert.Equal(new MediaAction(MediaCommand.PlayPause), x2.Action);
        MacroAction macro = Assert.IsType<MacroAction>(x2.LongAction);
        Assert.Equal(6, macro.Macro.Steps.Length); // nome encontrado sem diferenciar maiúsculas
        Assert.Equal(new RandomDelayStep(20, 60), macro.Macro.Steps[3]);

        // Formato 3: a sequência que alternava virou uma macro com o modo "ligar/desligar".
        ButtonBinding middle = result.Table.GetDirect(MouseButton.Middle)!;
        Assert.Equal(TriggerMode.Toggle, middle.Mode);
        Assert.Equal(ButtonBinding.DefaultRepeatInterval, middle.RepeatInterval);
        Macro toggled = Assert.IsType<MacroAction>(middle.Action).Macro;
        Assert.Equal(MacroMode.Toggle, toggled.Mode);
        Assert.Equal(9, toggled.Steps.Length); // Ctrl↓ A↓ A↑ Ctrl↑, espera 10 ms, Ctrl↓ C↓ C↑ Ctrl↑
        Assert.Equal(new DelayStep(10), toggled.Steps[4]);

        Assert.Same(DisableAction.Instance, result.Table.GetDirect(MouseButton.Right)!.Action);
        Assert.IsType<LaunchAction>(result.Table.GetDirect(MouseButton.WheelLeft)!.Action);
    }

    [Fact]
    public void Phase2_InvalidMacrosAndModes_AreReported()
    {
        const string json = """
            {
              "formatVersion": 1,
              "macros": [
                { "name": "Ruim", "steps": [ { "type": "keyDown", "key": "Banana" } ] },
                { "name": "Ok", "steps": [ { "type": "delay", "ms": 10 } ] },
                { "name": "ok", "steps": [] },
                { "name": "Espera", "steps": [ { "type": "randomDelay", "minMs": 50, "maxMs": 10 } ] }
              ],
              "bindings": [
                { "button": "XButton1", "action": { "type": "macro", "macro": "Ruim" } },
                { "button": "XButton2", "mode": "voar", "action": { "type": "macro", "macro": "Ok" } },
                { "button": "Middle", "mode": "shortLong", "action": { "type": "macro", "macro": "Ok" } },
                { "button": "WheelUp", "mode": "toggle", "action": { "type": "macro", "macro": "Ok" } },
                { "button": "Right", "mode": "repeatWhileHeld", "repeatIntervalMs": 1, "action": { "type": "disable" } }
              ]
            }
            """;

        var result = Build(ConfigSerializer.Deserialize(json));

        // 3 macros com problema + 4 regras com problema. A 5ª ("desativar" com repetição e
        // intervalo inválido) deixou de ser erro: no formato 3 o botão não repete, e "desativar"
        // nunca dependeu do modo; a conversão só tirou o modo do arquivo.
        Assert.Equal(7, result.Errors.Count);
        Assert.Same(DisableAction.Instance, Assert.Single(result.Table.DirectRules).Binding.Action);
    }

    [Fact]
    public void ChordModifierWithRepeatMode_IsDowngradedToOnce()
    {
        const string json = """
            {
              "formatVersion": 1,
              "bindings": [
                { "button": "XButton1", "mode": "repeatWhileHeld", "action": { "type": "keys", "keys": "A" } },
                { "button": "WheelUp", "whileHeld": "XButton1", "action": { "type": "media", "command": "VolumeUp" } }
              ]
            }
            """;

        var result = Build(ConfigSerializer.Deserialize(json));
        Assert.Single(result.Errors);
        Assert.Equal(TriggerMode.Once, result.Table.GetDirect(MouseButton.XButton1)!.Mode);
    }

    [Fact]
    public void MacroSteps_RoundTripThroughDocuments()
    {
        MacroStep[] steps =
        [
            new KeyDownStep(VirtualKey.LControl), new KeyUpStep(VirtualKey.LControl), new MouseDownStep(MouseButton.XButton2),
            new MouseUpStep(MouseButton.XButton2), new ClickStep(MouseButton.Middle), new WheelStep(MouseButton.WheelRight),
            new DelayStep(15), new RandomDelayStep(1, 2),
        ];

        foreach (MacroStep step in steps)
        {
            Assert.True(ConfigMapper.TryBuildStep(ConfigMapper.ToDocument(step), out MacroStep back, out _));
            Assert.Equal(step, back);
        }
    }

    [Fact]
    public void Store_Save_KeepsBackupOfPreviousFile()
    {
        string dir = Path.Combine(Path.GetTempPath(), "MouseNonwareTests", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new ConfigStore(Path.Combine(dir, "config.json"));
            store.Save(ConfigDocument.CreateDefault());
            store.Save(new ConfigDocument());

            string backup = Assert.Single(store.ListBackups());
            Assert.Single(ConfigSerializer.Deserialize(File.ReadAllText(backup)).Profiles);
            Assert.Empty(ConfigSerializer.Deserialize(File.ReadAllText(store.FilePath)).Profiles);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
