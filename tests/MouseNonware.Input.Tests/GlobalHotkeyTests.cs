using MouseNonware.Engine;

namespace MouseNonware.Input.Tests;

public class GlobalHotkeyTests
{
    [Fact]
    public void ParsesDefault()
    {
        Assert.True(GlobalHotkey.TryParse("Ctrl+Alt+Pause", out GlobalHotkey? hotkey, out _));
        Assert.Equal(VirtualKey.Pause, hotkey!.Key);
    }

    [Theory]
    [InlineData("Pause")]          // sem modificador
    [InlineData("Ctrl+A+B")]       // duas teclas comuns
    [InlineData("Ctrl+Alt")]       // só modificadores
    public void RejectsInvalid(string text) =>
        Assert.False(GlobalHotkey.TryParse(text, out _, out _));
}
