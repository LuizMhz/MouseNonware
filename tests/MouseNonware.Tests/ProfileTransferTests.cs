using MouseNonware.Storage;

namespace MouseNonware.Tests;

public class ProfileTransferTests
{
    private static ConfigDocument Config() => ConfigSerializer.Deserialize("""
        {
          "formatVersion": 2,
          "excludedApps": ["jogo.exe"],
          "profiles": [
            { "name": "Padrão", "layers": [ { "name": "Base", "bindings": [] } ] },
            { "name": "Chrome", "apps": ["chrome.exe"], "layers": [
                { "name": "Base", "bindings": [
                    { "button": "XButton1", "action": { "type": "macro", "macro": "Abas" } },
                    { "button": "XButton2", "mode": "shortLong", "action": { "type": "keys", "keys": "A" },
                      "longAction": { "type": "macro", "macro": "Fechar" } }
                ] }
            ] }
          ],
          "macros": [
            { "name": "Abas", "steps": [ { "type": "delay", "ms": 1 } ] },
            { "name": "Fechar", "steps": [ { "type": "delay", "ms": 2 } ] },
            { "name": "Outra", "steps": [ { "type": "delay", "ms": 3 } ] }
          ]
        }
        """);

    [Fact]
    public void Export_IncludesOnlyUsedMacros()
    {
        string json = ProfileTransfer.ExportProfile(Config(), "chrome");
        Assert.Contains("\"kind\": \"mouseNonwareProfile\"", json);
        Assert.Contains("\"Abas\"", json);
        Assert.Contains("\"Fechar\"", json);
        Assert.DoesNotContain("\"Outra\"", json);
    }

    [Fact]
    public void Export_UnknownProfile_Throws() =>
        Assert.Throws<ArgumentException>(() => ProfileTransfer.ExportProfile(Config(), "Nada"));

    [Fact]
    public void Import_IntoSameConfig_RenamesProfile_AndReusesIdenticalMacros()
    {
        ConfigDocument original = Config();
        string json = ProfileTransfer.ExportProfile(original, "Chrome");

        ProfileImportResult result = ProfileTransfer.ImportProfile(original, json);

        Assert.Equal("Chrome (2)", result.ProfileName);
        Assert.Equal(3, result.Document.Profiles.Count);
        Assert.Equal(3, result.Document.Macros.Count);                       // macros iguais reaproveitadas
        Assert.Contains(result.Messages, m => m.Contains("chrome.exe já pertence"));
        Assert.Equal(2, original.Profiles.Count);                            // o original não muda
        Assert.DoesNotContain(ConfigMapper.BuildProfiles(result.Document).Errors, e => !e.Contains("chrome.exe aparece"));
    }

    [Fact]
    public void Import_MacroWithSameNameButDifferentSteps_IsRenamed_AndReferencesFollow()
    {
        string json = ProfileTransfer.ExportProfile(Config(), "Chrome");
        ConfigDocument target = ConfigSerializer.Deserialize("""
            {
              "formatVersion": 2,
              "profiles": [ { "name": "Padrão", "layers": [ { "name": "Base", "bindings": [] } ] } ],
              "macros": [ { "name": "abas", "steps": [ { "type": "delay", "ms": 999 } ] } ]
            }
            """);

        ProfileImportResult result = ProfileTransfer.ImportProfile(target, json);

        Assert.Equal("Chrome", result.ProfileName);
        Assert.Equal(["abas", "Abas (importada)", "Fechar"], result.Document.Macros.Select(m => m.Name));
        var action = (MacroActionDocument)result.Document.Profiles[1].Layers[0].Bindings[0].Action!;
        Assert.Equal("Abas (importada)", action.Macro);
        Assert.Empty(ConfigMapper.BuildProfiles(result.Document).Errors);
    }

    [Fact]
    public void Import_WarnsAboutExcludedApps()
    {
        ConfigDocument source = Config();
        source.Profiles[1].Apps.Add("jogo.exe");
        ProfileImportResult result = ProfileTransfer.ImportProfile(Config(), ProfileTransfer.ExportProfile(source, "Chrome"));
        Assert.Contains(result.Messages, m => m.Contains("jogo.exe está na lista de exclusão"));
    }

    [Fact]
    public void Import_FullConfigFile_IsRejectedWithHint()
    {
        string config = ConfigSerializer.Serialize(Config());
        var ex = Assert.Throws<ConfigFormatException>(() => ProfileTransfer.ImportProfile(Config(), config));
        Assert.Contains("Importar configuração", ex.Message);
    }

    [Theory]
    [InlineData("""{ "kind": "mouseNonwareProfile", "formatVersion": 99, "profile": {} }""")]
    [InlineData("""{ "kind": "outra coisa", "formatVersion": 2 }""")]
    [InlineData("""não é json""")]
    public void Import_InvalidFiles_Throw(string json) =>
        Assert.Throws<ConfigFormatException>(() => ProfileTransfer.ImportProfile(Config(), json));
}
