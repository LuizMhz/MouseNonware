using MouseNonware.Engine.Profiles;

namespace MouseNonware.Engine.Abstractions;

/// <summary>
/// Informa qual programa está em primeiro plano (em foco).
/// </summary>
/// <remarks>
/// A implementação real (camada Input) usa SetWinEventHook(EVENT_SYSTEM_FOREGROUND), que o
/// Windows chama a cada troca de janela em foco, e QueryFullProcessImageName para o caminho.
/// </remarks>
public interface IForegroundAppProvider
{
    /// <summary>Programa em foco agora (<see cref="ForegroundApp.Unknown"/> se não deu para saber).</summary>
    ForegroundApp Current { get; }

    /// <summary>Outro programa ganhou o foco. Chamado na thread do vigia de foco: trate rápido.</summary>
    event Action<ForegroundApp>? ForegroundAppChanged;
}
