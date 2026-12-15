using MouseNonware.Engine.Mapping;

namespace MouseNonware.Engine.Execution;

/// <summary>O que aconteceu com um gatilho, do ponto de vista da execução.</summary>
public enum TriggerSignal : byte
{
    /// <summary>Botão mapeado foi apertado (o modo decide o que fazer).</summary>
    Pressed,

    /// <summary>Botão mapeado foi solto.</summary>
    Released,

    /// <summary>Botão solto com o app pausado: parar o que estiver rodando, sem disparar nada.</summary>
    Aborted,

    /// <summary>Disparo único e imediato: roda, combinação ou clique de um botão modificador.</summary>
    Fired,
}

/// <summary>
/// Mensagem que o hook coloca na fila. É um struct pequeno com uma referência para o
/// <see cref="ButtonBinding"/> (que já existe na tabela), então enfileirar não aloca nada.
/// </summary>
public readonly record struct TriggerEvent(TriggerSignal Signal, MouseButton Button, ButtonBinding Binding);

/// <summary>Destino dos eventos decididos pelo roteador (normalmente a fila do ActionExecutor).</summary>
public interface ITriggerSink
{
    /// <summary>
    /// Coloca o evento na fila e retorna NA HORA. É chamado de dentro do callback do hook,
    /// então nunca pode bloquear, esperar ou fazer I/O.
    /// </summary>
    bool TryEnqueue(in TriggerEvent triggerEvent);
}
