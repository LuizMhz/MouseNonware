using Windows.Win32;

namespace MouseNonware.Input;

/// <summary>Controle da memória do processo (a interface chama; o Win32 fica aqui).</summary>
public static class ProcessMemory
{
    /// <summary>
    /// Devolve ao Windows as páginas de memória que o app não está usando agora.
    /// </summary>
    /// <remarks>
    /// <para>O "working set" é a parte da memória do processo que está na RAM neste momento. Depois
    /// de fechar a janela, ele continua cheio de páginas que só a janela usava (desenho, fontes,
    /// imagens). O Windows só as tiraria da RAM se faltasse memória.</para>
    /// <para>Passar -1 nos dois tamanhos pede ao Windows que tire da RAM tudo o que puder. Nada se
    /// perde: se o app precisar de uma página de novo, ela volta sozinha (um "soft fault", rápido,
    /// porque normalmente ela nem saiu da memória física, só da lista do processo).</para>
    /// <para>Só faz sentido logo depois de fechar uma janela; chamar sempre deixaria o app mais
    /// lento sem ganho real.</para>
    /// </remarks>
    public static bool TrimWorkingSet() =>
        PInvoke.SetProcessWorkingSetSize(PInvoke.GetCurrentProcess(), unchecked((nuint)(-1)), unchecked((nuint)(-1)));
}
