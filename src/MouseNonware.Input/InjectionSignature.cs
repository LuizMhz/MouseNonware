namespace MouseNonware.Input;

/// <summary>
/// Assinatura que o MouseNonware coloca no campo dwExtraInfo de TODA entrada que simula.
/// </summary>
/// <remarks>
/// O hook lê o dwExtraInfo de cada evento: se for esta assinatura, o evento veio do
/// próprio app e passa direto, sem ser remapeado de novo. Sem isso, um mapeamento
/// "X1 → clique X1" ficaria num laço infinito.
/// O valor é arbitrário; só precisa ser improvável em outros programas.
/// Em hexadecimal: 'M' 'N' 'W' '!' = 0x4D4E5721.
/// </remarks>
public static class InjectionSignature
{
    public const nuint Value = 0x4D4E5721;
}
