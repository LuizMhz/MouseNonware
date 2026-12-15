using MouseNonware.Engine;

namespace MouseNonware.Tests;

public class KeyChordTests
{
    [Fact]
    public void Parse_CtrlC_UsesLeftControlThenC()
    {
        KeyChord chord = KeyChord.Parse("Ctrl+C");
        Assert.Equal([VirtualKey.LControl, VirtualKey.C], chord.Keys.ToArray());
    }

    [Theory]
    [InlineData("ctrl+shift+esc", new[] { VirtualKey.LControl, VirtualKey.LShift, VirtualKey.Escape })]
    [InlineData(" Alt + F4 ", new[] { VirtualKey.LAlt, VirtualKey.F4 })]
    [InlineData("Win+D", new[] { VirtualKey.LWin, VirtualKey.D })]
    [InlineData("VolumeUp", new[] { VirtualKey.VolumeUp })]
    [InlineData("PlayPause", new[] { VirtualKey.MediaPlayPause })]
    [InlineData("Ctrl+1", new[] { VirtualKey.LControl, VirtualKey.D1 })]
    [InlineData("RControl+PgDn", new[] { VirtualKey.RControl, VirtualKey.PageDown })]
    public void Parse_AcceptsAliasesAndIgnoresCase(string text, VirtualKey[] expected)
    {
        Assert.Equal(expected, KeyChord.Parse(text).Keys.ToArray());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Ctrl+Banana")]
    [InlineData("Ctrl+")]
    [InlineData("65")]
    [InlineData("Ctrl+Ctrl")]
    [InlineData("None")]
    public void TryParse_RejectsInvalidText(string text)
    {
        Assert.False(KeyChord.TryParse(text, out _, out string? error));
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void ToString_RoundTrips()
    {
        KeyChord chord = KeyChord.Parse("ctrl+shift+t");
        Assert.Equal("Ctrl+Shift+T", chord.ToString());
        Assert.Equal(chord, KeyChord.Parse(chord.ToString()));
    }

    [Fact]
    public void Tap_PressesInOrderAndReleasesInReverse()
    {
        Span<SyntheticInput> buffer = stackalloc SyntheticInput[InputSequences.MaxTapLength];
        int count = InputSequences.Tap(KeyChord.Parse("Ctrl+Shift+T"), buffer);

        Assert.Equal(
            [
                SyntheticInput.KeyDown(VirtualKey.LControl),
                SyntheticInput.KeyDown(VirtualKey.LShift),
                SyntheticInput.KeyDown(VirtualKey.T),
                SyntheticInput.KeyUp(VirtualKey.T),
                SyntheticInput.KeyUp(VirtualKey.LShift),
                SyntheticInput.KeyUp(VirtualKey.LControl),
            ],
            buffer[..count].ToArray());
    }
}
