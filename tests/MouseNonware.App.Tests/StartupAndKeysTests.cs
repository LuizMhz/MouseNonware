using System.Xml.Linq;
using MouseNonware.App.Services;

namespace MouseNonware.App.Tests;

/// <summary>Iniciar com o Windows (formato do comando e da tarefa) e captura de atalhos.</summary>
public class StartupAndKeysTests
{
    private static readonly XNamespace Ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    [Fact]
    public void RunCommand_QuotesThePath_AndStartsInTray() =>
        Assert.Equal("\"C:\\Program Files\\Mouse Nonware\\MouseNonware.exe\" --tray",
            StartupRegistration.BuildRunCommand(@"C:\Program Files\Mouse Nonware\MouseNonware.exe"));

    [Fact]
    public void TaskXml_RunsElevated_WithoutTimeLimit_AtNormalPriority()
    {
        XDocument xml = XDocument.Parse(StartupRegistration.BuildTaskXml(@"C:\Apps\MouseNonware.exe", @"PC\usuario"));
        XElement task = xml.Root!;

        Assert.Equal("HighestAvailable", task.Descendants(Ns + "RunLevel").Single().Value);
        // Padrões do Agendador que atrapalhariam: encerrar depois de 72 h e prioridade "abaixo do normal".
        Assert.Equal("PT0S", task.Descendants(Ns + "ExecutionTimeLimit").Single().Value);
        Assert.Equal("4", task.Descendants(Ns + "Priority").Single().Value);
        Assert.Equal("false", task.Descendants(Ns + "StopIfGoingOnBatteries").Single().Value);
        Assert.Equal("false", task.Descendants(Ns + "DisallowStartIfOnBatteries").Single().Value);
        Assert.Equal(@"PC\usuario", task.Descendants(Ns + "LogonTrigger").Single().Element(Ns + "UserId")!.Value);
        Assert.Equal(@"C:\Apps\MouseNonware.exe", task.Descendants(Ns + "Command").Single().Value);
        Assert.Equal("--tray", task.Descendants(Ns + "Arguments").Single().Value);
    }

    [Fact]
    public void TaskXml_EscapesSpecialCharacters()
    {
        XDocument xml = XDocument.Parse(StartupRegistration.BuildTaskXml(@"C:\R&D <teste>\MouseNonware.exe", "PC\\ana&bia"));
        Assert.Equal(@"C:\R&D <teste>\MouseNonware.exe", xml.Descendants(Ns + "Command").Single().Value);
    }

    [Fact]
    public void Status_ModeFollowsWhatExists()
    {
        Assert.Equal(StartupMode.Off, new StartupStatus(null, false, false).Mode);
        Assert.Equal(StartupMode.Registry, new StartupStatus("x", false, false).Mode);
        Assert.Equal(StartupMode.ScheduledTask, new StartupStatus("x", false, true).Mode);
    }

    [Theory]
    [InlineData(true, false, false, false, 0x43, "Ctrl+C")]
    [InlineData(true, true, true, false, 0x4B, "Ctrl+Alt+Shift+K")]
    [InlineData(false, false, false, true, 0x44, "Win+D")]
    [InlineData(true, true, false, false, 0x31, "Ctrl+Alt+1")]
    [InlineData(false, false, false, false, 0x74, "F5")]
    [InlineData(true, true, false, false, 0x03, "Ctrl+Alt+Pause")] // Ctrl+Pause chega como "Break"
    public void Formatter_BuildsChordText(bool ctrl, bool alt, bool shift, bool win, int vk, string expected) =>
        Assert.Equal(expected, KeyChordFormatter.Format(ctrl, alt, shift, win, vk));

    [Theory]
    [InlineData(0xA2)] // Ctrl sozinho (ainda esperando a tecla principal)
    [InlineData(0)]
    [InlineData(0xFF)] // tecla sem nome
    public void Formatter_RejectsModifierOnlyOrUnknown(int vk) =>
        Assert.Null(KeyChordFormatter.Format(true, false, false, false, vk));

    [Fact]
    public void FormattedChord_IsAcceptedAsGlobalHotkey()
    {
        string text = KeyChordFormatter.Format(true, true, false, false, 0x4C)!;
        Assert.True(Engine.KeyChord.TryParse(text, out Engine.KeyChord? chord, out _));
        Assert.True(chord!.TryGetHotkeyKey(out _, out _));
    }
}
