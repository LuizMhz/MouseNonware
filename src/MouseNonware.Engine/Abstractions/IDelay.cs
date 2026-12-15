namespace MouseNonware.Engine.Abstractions;

/// <summary>
/// Espera um tempo, podendo ser cancelada.
/// </summary>
/// <remarks>
/// Existe como interface para os testes das macros não precisarem esperar de verdade
/// (eles usam um relógio falso). A versão real é o HighResolutionDelay da camada Input,
/// que usa o timer de alta resolução do Windows.
/// </remarks>
public interface IDelay
{
    Task DelayAsync(TimeSpan duration, CancellationToken cancellationToken);
}
