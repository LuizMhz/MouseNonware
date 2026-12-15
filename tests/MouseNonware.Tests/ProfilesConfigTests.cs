using MouseNonware.Engine;
using MouseNonware.Engine.Actions;
using MouseNonware.Engine.Mapping;
using MouseNonware.Engine.Profiles;
using MouseNonware.Storage;

namespace MouseNonware.Tests;

/// <summary>Formato versão 2: perfis, camadas, exclusão, migração e backups.</summary>
public sealed class ProfilesConfigTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "MouseNonwareTests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private const string Full = """
        {
          "formatVersion": 2,
          "emergencyHotkey": "Ctrl+Alt+Pause",
          "excludedApps": ["VALORANT-Win64-Shipping", "%SystemRoot%\\anticheat.exe"],
          "profiles": [
            { "name": "Padrão", "layers": [
                { "name": "Base", "bindings": [
                    { "button": "XButton1", "action": { "type": "keys", "keys": "Ctrl+C" } },
                    { "button": "XButton2", "action": { "type": "layer", "layer": "edição" } },
                    { "button": "WheelLeft", "action": { "type": "layer", "layer": "Edição", "mode": "toggle" } }
                ] },
                { "name": "Edição", "hotkey": "Ctrl+Alt+1", "bindings": [
                    { "button": "XButton1", "action": { "type": "keys", "keys": "Ctrl+Z" } }
                ] },
                { "name": "Só esta", "inheritBase": false, "hotkey": "Ctrl+Alt+2", "hotkeyMode": "hold", "bindings": [
                    { "button": "Middle", "action": { "type": "media", "command": "Mute" } }
                ] }
            ] },
            { "name": "Chrome", "apps": ["chrome.exe"], "layers": [
                { "name": "Base", "bindings": [
                    { "button": "XButton1", "action": { "type": "keys", "keys": "Ctrl+T" } }
                ] }
            ] }
          ]
        }
        """;

    [Fact]
    public void BuildsProfilesLayersHotkeysAndExclusions()
    {
        ProfileBuildResult result = ConfigMapper.BuildProfiles(ConfigSerializer.Deserialize(Full));
        Assert.Empty(result.Errors);

        CompiledProfile main = result.Profiles.Default;
        Assert.Equal(["Base", "Edição", "Só esta"], main.Layers.Select(l => l.Name).ToArray());
        Assert.Equal(new LayerAction(1, "edição", LayerSwitchMode.Hold), main.Layers[0].Table.GetDirect(MouseButton.XButton2)!.Action);
        Assert.Equal(LayerSwitchMode.Toggle, ((LayerAction)main.Layers[0].Table.GetDirect(MouseButton.WheelLeft)!.Action).Mode);

        // "Edição" herda: X2 continua trocando de camada; X1 muda.
        Assert.Equal(new KeyChordAction(KeyChord.Parse("Ctrl+Z")), main.Layers[1].Table.GetDirect(MouseButton.XButton1)!.Action);
        Assert.IsType<LayerAction>(main.Layers[1].Table.GetDirect(MouseButton.XButton2)!.Action);

        // "Só esta" não herda X1, mas herda os botões de camada (caminho de volta).
        Assert.Null(main.Layers[2].Table.GetDirect(MouseButton.XButton1));
        Assert.IsType<LayerAction>(main.Layers[2].Table.GetDirect(MouseButton.WheelLeft)!.Action);

        Assert.Equal(
            [new LayerHotkey(1, "Edição", KeyChord.Parse("Ctrl+Alt+1"), LayerSwitchMode.Toggle),
             new LayerHotkey(2, "Só esta", KeyChord.Parse("Ctrl+Alt+2"), LayerSwitchMode.Hold)],
            main.Hotkeys.ToArray());

        CompiledProfile chrome = Assert.Single(result.Profiles.AppProfiles);
        Assert.Equal(["chrome.exe"], chrome.Apps.ToArray());
        Assert.Equal("VALORANT-Win64-Shipping.exe", result.Profiles.ExcludedApps[0]);
        Assert.Equal(Environment.ExpandEnvironmentVariables(@"%SystemRoot%\anticheat.exe"), result.Profiles.ExcludedApps[1]);
    }

    [Fact]
    public void ReportsProblems()
    {
        const string json = """
            {
              "formatVersion": 2,
              "excludedApps": ["jogo.exe"],
              "profiles": [
                { "name": "Padrão", "apps": ["x.exe"], "layers": [
                    { "name": "Base", "hotkey": "Ctrl+Alt+Pause", "bindings": [
                        { "button": "XButton1", "action": { "type": "layer", "layer": "Nenhuma" } },
                        { "button": "WheelUp", "action": { "type": "layer", "layer": "Base", "mode": "hold" } },
                        { "button": "WheelDown", "whileHeld": "XButton2", "action": { "type": "layer", "layer": "Base" } },
                        { "button": "Middle", "mode": "shortLong", "action": { "type": "keys", "keys": "A" }, "longAction": { "type": "layer", "layer": "Base" } }
                    ] },
                    { "name": "Dois", "hotkey": "F5", "bindings": [] },
                    { "name": "Três", "hotkey": "Ctrl+Alt+3", "hotkeyMode": "voar", "bindings": [] }
                ] },
                { "name": "Sem apps", "layers": [ { "name": "Base", "bindings": [] } ] },
                { "name": "Jogo", "apps": ["jogo.exe"], "layers": [] }
              ]
            }
            """;

        IReadOnlyList<string> errors = ConfigMapper.BuildProfiles(ConfigSerializer.Deserialize(json)).Errors;

        Assert.Contains(errors, e => e.Contains("PADRÃO") && e.Contains("apps"));          // apps no padrão
        Assert.Contains(errors, e => e.Contains("emergência"));                             // atalho repetido
        Assert.Contains(errors, e => e.Contains("\"Nenhuma\" não existe"));                 // camada inexistente
        Assert.Contains(errors, e => e.Contains("roda não tem"));                           // roda com hold
        Assert.Contains(errors, e => e.Contains("combinação não pode trocar"));             // camada em combinação
        Assert.Contains(errors, e => e.Contains("clique longo não pode trocar"));           // camada no clique longo
        Assert.Contains(errors, e => e.Contains("\"F5\" não serve como atalho"));           // sem modificador
        Assert.Contains(errors, e => e.Contains("hotkeyMode"));                             // modo inválido
        Assert.Contains(errors, e => e.Contains("\"Sem apps\"") && e.Contains("nunca"));   // perfil inútil
        Assert.Contains(errors, e => e.Contains("\"Jogo\" não tem camadas"));
        Assert.Contains(errors, e => e.Contains("jogo.exe está na lista de exclusão"));
        Assert.Equal(11, errors.Count);
    }

    [Fact]
    public void TooManyLayers_AreCut()
    {
        var doc = new ConfigDocument
        {
            Profiles = [new ProfileDocument
            {
                Name = "P",
                Layers = [.. Enumerable.Range(1, ConfigMapper.MaxLayers + 2).Select(i => new LayerDocument { Name = $"C{i}" })],
            }],
        };

        ProfileBuildResult result = ConfigMapper.BuildProfiles(doc);
        Assert.Equal(ConfigMapper.MaxLayers, result.Profiles.Default.Layers.Length);
        Assert.Single(result.Errors);
    }

    [Fact]
    public void NoProfiles_ReportsAndUsesEmpty()
    {
        ProfileBuildResult result = ConfigMapper.BuildProfiles(new ConfigDocument());
        Assert.Single(result.Errors);
        Assert.Same(CompiledProfile.Empty, result.Profiles.Default);
    }

    [Fact]
    public void Migration_V1ToV2_KeepsRulesInDefaultProfile_AndAddsDefaultExclusions()
    {
        const string v1 = """
            {
              // arquivo da Fase 1/2
              "FormatVersion": 1,
              "ignoreAllInjectedInput": true,
              "Bindings": [ { "button": "XButton1", "action": { "type": "keys", "keys": "Ctrl+C" } } ],
              "macros": [ { "name": "M", "steps": [ { "type": "delay", "ms": 5 } ] } ]
            }
            """;

        ConfigDocument doc = ConfigSerializer.Deserialize(v1, out int originalVersion);

        Assert.Equal(1, originalVersion);
        Assert.Equal(ConfigDocument.CurrentFormatVersion, doc.FormatVersion); // 1 → 2 → 3
        Assert.True(doc.IgnoreAllInjectedInput);
        ProfileDocument profile = Assert.Single(doc.Profiles);
        Assert.Equal("Padrão", profile.Name);
        LayerDocument layer = Assert.Single(profile.Layers);
        Assert.Equal("Base", layer.Name);
        Assert.Equal("XButton1", Assert.Single(layer.Bindings).Button);
        Assert.Equal(ConfigDocument.DefaultExcludedApps, doc.ExcludedApps);
        Assert.Single(doc.Macros);
    }

    [Fact]
    public void Migration_V1_WithoutBindings_GetsEmptyBaseLayer()
    {
        ConfigDocument doc = ConfigSerializer.Deserialize("""{ "formatVersion": 1, "excludedApps": [] }""");
        Assert.Empty(Assert.Single(Assert.Single(doc.Profiles).Layers).Bindings);
        Assert.Empty(doc.ExcludedApps); // o que o usuário já tinha é respeitado
    }

    [Fact]
    public void Store_MigratesOldFile_KeepsOriginalAndSavesNewFormat()
    {
        var store = new ConfigStore(Path.Combine(_dir, "config.json"));
        Directory.CreateDirectory(_dir);
        const string v1 = """{ "formatVersion": 1, "bindings": [ { "button": "Middle", "action": { "type": "disable" } } ] }""";
        File.WriteAllText(store.FilePath, v1);

        ConfigLoadResult result = store.LoadOrCreateDefault();

        Assert.Null(result.Error);
        Assert.NotNull(result.Notice);
        string original = Assert.Single(Directory.GetFiles(store.BackupDirectory, "pre-migracao-v1-*.json"));
        Assert.Equal(v1, File.ReadAllText(original));
        Assert.Contains($"\"formatVersion\": {ConfigDocument.CurrentFormatVersion}", File.ReadAllText(store.FilePath));

        // Na segunda vez já está no formato novo: nada de migrar de novo.
        Assert.Null(store.LoadOrCreateDefault().Notice);
    }

    [Fact]
    public void Store_KeepsOnlyTheNewestBackups()
    {
        var store = new ConfigStore(Path.Combine(_dir, "config.json"));
        for (int i = 0; i < ConfigStore.MaxBackups + 5; i++)
        {
            store.Save(new ConfigDocument { EmergencyHotkey = $"Ctrl+Alt+F{(i % 12) + 1}" });
        }

        IReadOnlyList<string> backups = store.ListBackups();
        Assert.Equal(ConfigStore.MaxBackups, backups.Count);
        // O mais novo é o penúltimo salvamento (o último é o arquivo atual).
        int last = ConfigStore.MaxBackups + 3;
        Assert.Equal($"Ctrl+Alt+F{(last % 12) + 1}", ConfigSerializer.Deserialize(File.ReadAllText(backups[0])).EmergencyHotkey);
    }

    [Fact]
    public void LayerComposer_ChordModifierCannotSwitchLayers()
    {
        var warnings = new List<string>();
        MappingTable table = LayerComposer.Compose(
            [new DirectRule(MouseButton.XButton1, new ButtonBinding(new LayerAction(0, "Base", LayerSwitchMode.Hold)))],
            [new ChordRule(MouseButton.XButton1, MouseButton.WheelUp, new MediaAction(MediaCommand.VolumeUp))],
            null, false, false, warnings, "teste");

        Assert.Single(warnings);
        Assert.Null(table.GetDirect(MouseButton.XButton1));
    }
}
