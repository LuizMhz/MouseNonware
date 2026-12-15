using MouseNonware.Engine;
using MouseNonware.Input;

namespace MouseNonware.App.ViewModels;

/// <summary>Uma linha da lista de eventos ao vivo, já formatada para exibição.</summary>
public sealed class EventRow
{
    public EventRow(MouseEventRecord record)
    {
        Time = new DateTime(record.UtcTicks, DateTimeKind.Utc).ToLocalTime().ToString("HH:mm:ss.fff");
        Button = record.Button.DisplayName();
        Action = record.Transition switch
        {
            MouseTransition.Down => "Apertou",
            MouseTransition.Up => "Soltou",
            _ => $"Roda {record.WheelDelta:+0;-0}",
        };
        IsBlocked = record.Decision == HookDecision.Block;
        Decision = IsBlocked ? "Bloqueado" : "Repassado";
        Origin = record.IsOwnInjection
            ? "Injetado (MouseNonware)"
            : record.IsInjected ? "Injetado (outro programa)" : "Físico";
    }

    public string Time { get; }

    public string Button { get; }

    public string Action { get; }

    public string Decision { get; }

    public bool IsBlocked { get; }

    public string Origin { get; }
}
