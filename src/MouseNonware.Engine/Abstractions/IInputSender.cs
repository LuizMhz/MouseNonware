namespace MouseNonware.Engine.Abstractions;

/// <summary>
/// Envia teclas e cliques simulados ao sistema.
/// </summary>
/// <remarks>
/// A versão real (camada Input) usa SendInput. Nos testes, uma versão falsa só grava a lista.
/// Uma chamada = um lote atômico: o Windows não intercala entrada de outros programas no meio dele.
/// </remarks>
public interface IInputSender
{
    void Send(ReadOnlySpan<SyntheticInput> inputs);
}
