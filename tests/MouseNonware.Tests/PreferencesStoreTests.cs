using MouseNonware.Storage;

namespace MouseNonware.Tests;

/// <summary>Preferências da interface (preferences.json): o que o X da janela faz.</summary>
public sealed class PreferencesStoreTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "mnw-prefs-" + Guid.NewGuid().ToString("N"));

    private string FilePath => Path.Combine(_folder, "preferences.json");

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    [Fact]
    public void MissingFile_AsksOnClose() =>
        Assert.Equal(CloseAction.Ask, new PreferencesStore(FilePath).Load().CloseAction);

    [Theory]
    [InlineData(CloseAction.RunInBackground)]
    [InlineData(CloseAction.Exit)]
    public void Choice_IsRemembered(CloseAction choice)
    {
        var store = new PreferencesStore(FilePath);
        store.Save(new Preferences { CloseAction = choice });
        Assert.Equal(choice, new PreferencesStore(FilePath).Load().CloseAction);
        Assert.False(File.Exists(FilePath + ".tmp"));
    }

    [Fact]
    public void File_IsReadable()
    {
        new PreferencesStore(FilePath).Save(new Preferences { CloseAction = CloseAction.RunInBackground });
        string json = File.ReadAllText(FilePath);
        Assert.Contains("\"closeAction\": \"runInBackground\"", json, StringComparison.Ordinal);
        Assert.Contains("\"formatVersion\": 1", json, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("isto não é json")]
    [InlineData("{ \"closeAction\": \"voar\" }")]
    [InlineData("{ \"formatVersion\": 99, \"closeAction\": \"exit\" }")]
    [InlineData("null")]
    public void BrokenOrNewerFile_FallsBackToAsking(string content)
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(FilePath, content);
        Assert.Equal(CloseAction.Ask, new PreferencesStore(FilePath).Load().CloseAction);
    }
}
