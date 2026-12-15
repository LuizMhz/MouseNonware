using MouseNonware.Engine;
using MouseNonware.Engine.Actions;
using MouseNonware.Engine.Mapping;

namespace MouseNonware.Tests;

public class MappingTableTests
{
    private static readonly KeyChordAction CtrlC = new(KeyChord.Parse("Ctrl+C"));

    [Fact]
    public void DuplicateDirectTrigger_Throws() =>
        Assert.Throws<ArgumentException>(() => new MappingTable(
            [new DirectRule(MouseButton.XButton1, new ButtonBinding(CtrlC)), new DirectRule(MouseButton.XButton1, new ButtonBinding(CtrlC))], []));

    [Fact]
    public void WheelCannotBeHeldModifier() =>
        Assert.Throws<ArgumentException>(() => new MappingTable(
            [], [new ChordRule(MouseButton.WheelUp, MouseButton.XButton1, CtrlC)]));

    [Fact]
    public void WheelOnlyAcceptsOnceMode() =>
        Assert.Throws<ArgumentException>(() => new MappingTable(
            [new DirectRule(MouseButton.WheelUp, new ButtonBinding(CtrlC, TriggerMode.RepeatWhileHeld))], []));

    [Fact]
    public void ShortLongRequiresLongAction() =>
        Assert.Throws<ArgumentException>(() => new ButtonBinding(CtrlC, TriggerMode.ShortLong));

    [Fact]
    public void RepeatIntervalHasMinimum() =>
        Assert.Throws<ArgumentException>(() => new ButtonBinding(CtrlC, TriggerMode.RepeatWhileHeld, TimeSpan.FromMilliseconds(1)));

    [Fact]
    public void WithoutButton_RemovesEveryRuleThatUsesIt()
    {
        var table = new MappingTable(
            [new DirectRule(MouseButton.Left, new ButtonBinding(CtrlC)), new DirectRule(MouseButton.XButton1, new ButtonBinding(CtrlC))],
            [new ChordRule(MouseButton.Left, MouseButton.WheelUp, CtrlC)]);

        Assert.True(table.UsesButton(MouseButton.Left));
        MappingTable filtered = table.WithoutButton(MouseButton.Left);
        Assert.False(filtered.UsesButton(MouseButton.Left));
        Assert.True(filtered.UsesButton(MouseButton.XButton1));
        Assert.Empty(filtered.ChordRules);
    }
}
