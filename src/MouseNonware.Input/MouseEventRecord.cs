using MouseNonware.Engine;

namespace MouseNonware.Input;

/// <summary>
/// Registro de um evento para a janela de diagnóstico. É um struct pequeno, gravado pelo
/// hook numa fila circular sem lock (<see cref="Engine.Concurrency.SpscRingBuffer{T}"/>).
/// </summary>
/// <param name="UtcTicks">Hora do evento (DateTime.UtcNow.Ticks), barato de ler no hook.</param>
public readonly record struct MouseEventRecord(
    long UtcTicks,
    MouseButton Button,
    MouseTransition Transition,
    short WheelDelta,
    HookDecision Decision,
    bool IsInjected,
    bool IsOwnInjection);

/// <summary>Contadores acumulados do hook (lidos pela interface).</summary>
public readonly record struct HookStatistics(
    long TotalEvents,
    long MoveEvents,
    long BlockedEvents,
    long CallbackErrors,
    int ReinstallCount,
    bool IsInstalled);
