using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;

namespace MouseNonware.App.Services;

/// <summary>Como o app inicia junto com o Windows.</summary>
public enum StartupMode
{
    /// <summary>Não inicia sozinho.</summary>
    Off,

    /// <summary>Chave "Run" do registro do usuário: simples, sem pedir administrador.</summary>
    Registry,

    /// <summary>Tarefa Agendada "ao fazer logon", com privilégios mais altos (administrador sem UAC a cada logon).</summary>
    ScheduledTask,
}

/// <summary>O que está registrado no Windows agora.</summary>
/// <param name="RegistryCommand">Comando gravado na chave Run (nulo = não existe).</param>
/// <param name="RegistryDisabledByUser">A entrada existe, mas foi desativada no Gerenciador de Tarefas (aba Inicializar).</param>
/// <param name="TaskExists">A Tarefa Agendada "MouseNonware" existe.</param>
public sealed record StartupStatus(string? RegistryCommand, bool RegistryDisabledByUser, bool TaskExists)
{
    public StartupMode Mode => TaskExists ? StartupMode.ScheduledTask : RegistryCommand is not null ? StartupMode.Registry : StartupMode.Off;
}

/// <summary>
/// Liga e desliga o "iniciar com o Windows" de dois jeitos (veja o README, seção Iniciar com o Windows).
/// </summary>
/// <remarks>
/// <para><b>Chave Run</b> (HKCU\...\CurrentVersion\Run): o Explorer abre o programa depois do logon,
/// com os direitos normais do usuário. Não pede administrador. Por causa do UIPI, o app não
/// consegue remapear dentro de janelas abertas como administrador.</para>
/// <para><b>Tarefa Agendada</b> com "privilégios mais altos": o Agendador de Tarefas abre o app já
/// como administrador, sem a janela do UAC a cada logon. Assim ele alcança também os programas de
/// administrador. Criar ou apagar a tarefa exige administrador UMA vez (aparece o UAC).</para>
/// <para>Detalhes que pegam muita gente: por padrão uma tarefa é encerrada depois de 72 horas e roda
/// com prioridade "abaixo do normal"; o XML abaixo desliga o limite (PT0S) e usa prioridade normal (4).</para>
/// </remarks>
public sealed class StartupRegistration
{
    public const string TrayArgument = "--tray";
    public const string TaskName = "MouseNonware";
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string ValueName = "MouseNonware";
    private const int ErrorCancelled = 1223; // o usuário clicou "Não" no UAC

    private readonly string _executablePath;

    public StartupRegistration(string executablePath) => _executablePath = executablePath;

    /// <summary>Comando gravado na chave Run: caminho entre aspas + "--tray" (abre em segundo plano, sem a janela).</summary>
    public string RunCommand => BuildRunCommand(_executablePath);

    public static string BuildRunCommand(string executablePath) => $"\"{executablePath}\" {TrayArgument}";

    /// <summary>Lê o estado atual (registro e Agendador). Leva alguns milissegundos; chame fora da thread da interface.</summary>
    public StartupStatus GetStatus()
    {
        string? command;
        using (RegistryKey? run = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKeyPath))
        {
            command = run?.GetValue(ValueName) as string;
        }

        bool disabled = false;
        using (RegistryKey? approved = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(ApprovedKeyPath))
        {
            // O Gerenciador de Tarefas guarda 12 bytes; o primeiro par (bit 0 ligado) = desativado.
            if (approved?.GetValue(ValueName) is byte[] { Length: > 0 } data)
            {
                disabled = (data[0] & 1) == 1;
            }
        }

        return new StartupStatus(command, disabled, TaskExists());
    }

    /// <summary>Troca o modo. Pode mostrar o UAC (tarefa agendada).</summary>
    /// <exception cref="OperationCanceledException">O usuário recusou o UAC.</exception>
    /// <exception cref="InvalidOperationException">O schtasks falhou.</exception>
    public void SetMode(StartupMode mode, StartupStatus current)
    {
        // Primeiro cria o novo; só então apaga o antigo (se a criação falhar, nada se perde).
        switch (mode)
        {
            case StartupMode.Registry:
                WriteRunValue();
                if (current.TaskExists)
                {
                    DeleteTask();
                }

                break;
            case StartupMode.ScheduledTask:
                CreateTask();
                DeleteRunValue();
                break;
            default:
                DeleteRunValue();
                if (current.TaskExists)
                {
                    DeleteTask();
                }

                break;
        }
    }

    /// <summary>XML da tarefa (formato do Agendador de Tarefas, versão 1.2).</summary>
    public static string BuildTaskXml(string executablePath, string userId)
    {
        string user = SecurityElement.Escape(userId);
        return $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo>
                <Description>Inicia o MouseNonware (em segundo plano) ao entrar no Windows, com privilégios de administrador.</Description>
              </RegistrationInfo>
              <Triggers>
                <LogonTrigger>
                  <Enabled>true</Enabled>
                  <UserId>{user}</UserId>
                </LogonTrigger>
              </Triggers>
              <Principals>
                <Principal id="Author">
                  <UserId>{user}</UserId>
                  <LogonType>InteractiveToken</LogonType>
                  <RunLevel>HighestAvailable</RunLevel>
                </Principal>
              </Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <AllowHardTerminate>true</AllowHardTerminate>
                <StartWhenAvailable>false</StartWhenAvailable>
                <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
                <IdleSettings>
                  <StopOnIdleEnd>false</StopOnIdleEnd>
                  <RestartOnIdle>false</RestartOnIdle>
                </IdleSettings>
                <AllowStartOnDemand>true</AllowStartOnDemand>
                <Enabled>true</Enabled>
                <Hidden>false</Hidden>
                <RunOnlyIfIdle>false</RunOnlyIfIdle>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Priority>4</Priority>
              </Settings>
              <Actions Context="Author">
                <Exec>
                  <Command>{SecurityElement.Escape(executablePath)}</Command>
                  <Arguments>{TrayArgument}</Arguments>
                </Exec>
              </Actions>
            </Task>
            """;
    }

    private void WriteRunValue()
    {
        using RegistryKey run = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKeyPath);
        run.SetValue(ValueName, RunCommand, RegistryValueKind.String);

        // Você pediu para ligar AQUI: se estava desativado no Gerenciador de Tarefas, reativa.
        using RegistryKey? approved = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(ApprovedKeyPath, writable: true);
        approved?.DeleteValue(ValueName, throwOnMissingValue: false);
    }

    private static void DeleteRunValue()
    {
        using RegistryKey? run = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
        run?.DeleteValue(ValueName, throwOnMissingValue: false);
    }

    private static bool TaskExists()
    {
        // Consultar não exige administrador. Código de saída 0 = a tarefa existe.
        using Process? process = Process.Start(new ProcessStartInfo("schtasks.exe", ["/Query", "/TN", TaskName])
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        });
        if (process is null)
        {
            return false;
        }

        process.StandardOutput.ReadToEnd();
        process.StandardError.ReadToEnd();
        process.WaitForExit();
        return process.ExitCode == 0;
    }

    private void CreateTask()
    {
        string xmlPath = Path.Combine(Path.GetTempPath(), $"MouseNonware-task-{Environment.ProcessId}.xml");
        try
        {
            // O schtasks exige o XML em UTF-16 (o "Unicode" do .NET), como diz o cabeçalho.
            File.WriteAllText(xmlPath, BuildTaskXml(_executablePath, WindowsIdentity.GetCurrent().Name), Encoding.Unicode);
            RunElevated($"/Create /F /TN \"{TaskName}\" /XML \"{xmlPath}\"");
        }
        finally
        {
            File.Delete(xmlPath);
        }
    }

    private static void DeleteTask() => RunElevated($"/Delete /F /TN \"{TaskName}\"");

    /// <summary>
    /// Roda o schtasks como administrador. "runas" é o verbo do Windows que mostra o UAC; com
    /// ele não dá para ler a saída do programa, só o código de saída.
    /// </summary>
    private static void RunElevated(string arguments)
    {
        try
        {
            using Process process = Process.Start(new ProcessStartInfo("schtasks.exe", arguments)
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            }) ?? throw new InvalidOperationException("O schtasks não iniciou.");
            process.WaitForExit();
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException($"O Agendador de Tarefas recusou a operação (código {process.ExitCode}).");
            }
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            throw new OperationCanceledException("Permissão de administrador recusada.", ex);
        }
    }
}
