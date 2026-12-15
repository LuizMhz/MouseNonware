namespace MouseNonware.Engine.Abstractions;

/// <summary>Abre programas, arquivos e URLs. A versão real fica na camada Input (shell do Windows).</summary>
public interface IProcessLauncher
{
    void Launch(string target, string? arguments);
}
