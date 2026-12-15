using MouseNonware.Engine;
using MouseNonware.Engine.Macros;
using MouseNonware.Engine.Recording;

namespace MouseNonware.Tests;

public class MacroRecordingTests
{
    private const long Freq = 1000; // 1 tick = 1 ms, para facilitar

    private static RecordedInput Key(bool down, VirtualKey key, long ms) =>
        new(down ? RecordedInputKind.KeyDown : RecordedInputKind.KeyUp, (ushort)key, MouseButton.None, ms);

    private static RecordedInput Mouse(bool down, MouseButton button, long ms) =>
        new(down ? RecordedInputKind.MouseDown : RecordedInputKind.MouseUp, 0, button, ms);

    [Fact]
    public void ConvertsWithRealDelays()
    {
        RecordingResult result = MacroRecording.ToSteps(
            [Key(true, VirtualKey.A, 100), Key(false, VirtualKey.A, 180), Mouse(true, MouseButton.Right, 500), Mouse(false, MouseButton.Right, 560)],
            Freq, new RecordingOptions());

        Assert.Equal(
            [
                new KeyDownStep(VirtualKey.A), new DelayStep(80), new KeyUpStep(VirtualKey.A), new DelayStep(320),
                new MouseDownStep(MouseButton.Right), new DelayStep(60), new MouseUpStep(MouseButton.Right),
            ],
            result.Steps);
    }

    [Fact]
    public void DropsAutoRepeat_OrphanReleases_AndTheFinalStopClick()
    {
        RecordingResult result = MacroRecording.ToSteps(
            [
                Mouse(false, MouseButton.Left, 0),     // soltar do clique em "Gravar": sem par
                Key(true, VirtualKey.LShift, 10),
                Key(true, VirtualKey.LShift, 40),      // repetição automática
                Key(true, VirtualKey.LShift, 70),
                Key(false, VirtualKey.LShift, 90),
                Mouse(true, MouseButton.Left, 200),    // clique em "Parar": nunca soltou
            ],
            Freq, new RecordingOptions(RecordDelays: false));

        Assert.Equal([new KeyDownStep(VirtualKey.LShift), new KeyUpStep(VirtualKey.LShift)], result.Steps);
    }

    [Fact]
    public void WithoutMouse_OnlyKeys()
    {
        RecordingResult result = MacroRecording.ToSteps(
            [Mouse(true, MouseButton.Left, 0), Key(true, VirtualKey.B, 5), Mouse(false, MouseButton.Left, 8), Key(false, VirtualKey.B, 9)],
            Freq, new RecordingOptions(IncludeMouse: false, RecordDelays: false));

        Assert.Equal([new KeyDownStep(VirtualKey.B), new KeyUpStep(VirtualKey.B)], result.Steps);
    }

    [Fact]
    public void UnknownKeys_AreSkippedAndCounted()
    {
        RecordingResult result = MacroRecording.ToSteps(
            [new(RecordedInputKind.KeyDown, 0xFF, MouseButton.None, 0), new(RecordedInputKind.KeyUp, 0xFF, MouseButton.None, 5), Key(true, VirtualKey.C, 6), Key(false, VirtualKey.C, 7)],
            Freq, new RecordingOptions(RecordDelays: false));

        Assert.Equal(1, result.SkippedUnknownKeys);
        Assert.Equal(2, result.Steps.Count);
    }

    [Fact]
    public void TinyDelaysBelowMinimum_AreDropped_AndWheelIsKept()
    {
        RecordingResult result = MacroRecording.ToSteps(
            [new(RecordedInputKind.Wheel, 0, MouseButton.WheelUp, 0), new(RecordedInputKind.Wheel, 0, MouseButton.WheelUp, 3)],
            Freq, new RecordingOptions(MinDelayMilliseconds: 5));

        Assert.Equal([new WheelStep(MouseButton.WheelUp), new WheelStep(MouseButton.WheelUp)], result.Steps);
    }
}
