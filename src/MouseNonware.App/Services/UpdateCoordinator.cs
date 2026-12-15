using System.IO;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using Serilog;

namespace MouseNonware.App.Services;

/// <summary>A última atualização instalada (mostrada em Opções e no aviso depois de reiniciar).</summary>
public sealed class LastUpdateInfo
{
    public string Version { get; set; } = "";

    public string Notes { get; set; } = "";

    public DateTime InstalledAt { get; set; }
}

/// <summary>
/// Quando procurar atualização e o que fazer com ela (Fase 7). Decisão do usuário: o app se
/// atualiza <b>sozinho ao abrir</b> e avisa depois; dá para desligar em Opções.
/// </summary>
/// <remarks>
/// Só funciona no .exe publicado: rodando pelo Visual Studio (pasta bin) ou com
/// <c>MOUSENONWARE_NO_UPDATE=1</c>, não procura nada. Para o teste de ponta a ponta,
/// <c>MOUSENONWARE_UPDATE_URL</c> aponta para um servidor local (a assinatura continua obrigatória).
/// </remarks>
public sealed partial class UpdateCoordinator : ObservableObject
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly UpdateService? _service;
    private readonly PreferencesService _preferences;
    private readonly Func<bool> _isBusy;
    private readonly Action<UpdateCheckResult> _restart;
    private readonly ILogger _log;
    private readonly string _lastUpdateFile;
    private int _checking;

    public UpdateCoordinator(UpdateService? service, string? disabledReason, PreferencesService preferences, Func<bool> isBusy,
        Action<UpdateCheckResult> restart, string lastUpdateFile, ILogger log)
    {
        _service = service;
        _preferences = preferences;
        _isBusy = isBusy;
        _restart = restart;
        _lastUpdateFile = lastUpdateFile;
        _log = log;
        DisabledReason = disabledReason;
        StatusText = service is null ? disabledReason ?? "" : "";
        LastUpdate = ReadLastUpdate();
    }

    /// <summary>Por que este app não se atualiza (versão de desenvolvimento, desligado...). Nulo = pode.</summary>
    public string? DisabledReason { get; }

    public bool CanUpdate => _service is not null;

    public string CurrentVersion => (_service?.Current ?? typeof(App).Assembly.GetName().Version ?? new Version(0, 0, 0)).ToString(3);

    [ObservableProperty]
    public partial string StatusText { get; private set; }

    [ObservableProperty]
    public partial bool IsChecking { get; private set; }

    public LastUpdateInfo? LastUpdate { get; private set; }

    /// <summary>
    /// Monta o serviço se este .exe pode se atualizar; senão devolve nulo e o motivo.
    /// </summary>
    public static UpdateService? CreateService(ILogger log, out string? disabledReason)
    {
        string? exe = Environment.ProcessPath;
        Version current = typeof(App).Assembly.GetName().Version ?? new Version(0, 0, 0);
        string separator = Path.DirectorySeparatorChar.ToString();
        if (Environment.GetEnvironmentVariable("MOUSENONWARE_NO_UPDATE") == "1")
        {
            disabledReason = "Atualização automática desligada (MOUSENONWARE_NO_UPDATE).";
            return null;
        }

        if (exe is null || !string.Equals(Path.GetFileName(exe), "MouseNonware.exe", StringComparison.OrdinalIgnoreCase)
            || exe.Contains($"{separator}bin{separator}", StringComparison.OrdinalIgnoreCase))
        {
            disabledReason = "Versão de desenvolvimento: não procura atualizações.";
            return null;
        }

        Uri url = UpdateKeys.LatestReleaseApi;
        bool allowLocalhost = false;
        if (Environment.GetEnvironmentVariable("MOUSENONWARE_UPDATE_URL") is { Length: > 0 } custom
            && Uri.TryCreate(custom, UriKind.Absolute, out Uri? customUri) && customUri.IsLoopback)
        {
            url = customUri; // só servidor local, para o teste de ponta a ponta
            allowLocalhost = true;
            log.Warning("Atualização apontando para um servidor de teste: {Url}", url);
        }

        disabledReason = null;
        return new UpdateService(UpdateService.CreateHttpClient(current), url, UpdateKeys.PublicKey, current, exe, allowLocalhost, log);
    }

    /// <summary>Ao abrir o app: procura, se a opção estiver ligada.</summary>
    public Task CheckOnStartupAsync() => _preferences.AutoUpdate ? CheckAsync(userAsked: false) : Task.CompletedTask;

    /// <summary>Procura, baixa, espera o app ficar livre (ex.: não gravando macro), instala e reinicia.</summary>
    public async Task CheckAsync(bool userAsked)
    {
        if (_service is null)
        {
            StatusText = DisabledReason ?? "";
            return;
        }

        if (Interlocked.Exchange(ref _checking, 1) == 1)
        {
            return;
        }

        IsChecking = true;
        StatusText = "Procurando atualização…";
        try
        {
            UpdateCheckResult result = await _service.CheckAndDownloadAsync(CancellationToken.None);
            StatusText = result.Message;
            if (result.Kind != UpdateCheckKind.Ready)
            {
                return;
            }

            // Não reinicia no meio de uma gravação de macro: espera (no máximo 30 min).
            for (int i = 0; i < 360 && _isBusy(); i++)
            {
                StatusText = "Versão nova pronta: instala quando a gravação de macro terminar.";
                await Task.Delay(TimeSpan.FromSeconds(5));
            }

            if (!_service.Install(result))
            {
                StatusText = "Não deu para instalar a versão nova (a pasta do app pode estar protegida). Baixe pela página do projeto.";
                return;
            }

            SaveLastUpdate(result);
            _log.Information("Reiniciando para a versão {Version} ({Who})", result.Release?.Version.ToString(3), userAsked ? "pedido pelo usuário" : "ao abrir");
            _restart(result);
        }
        finally
        {
            IsChecking = false;
            Interlocked.Exchange(ref _checking, 0);
        }
    }

    private void SaveLastUpdate(UpdateCheckResult result)
    {
        try
        {
            var info = new LastUpdateInfo { Version = result.Release?.Version.ToString(3) ?? "", Notes = result.Release?.Notes ?? "", InstalledAt = DateTime.Now };
            File.WriteAllText(_lastUpdateFile, JsonSerializer.Serialize(info, Json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warning(ex, "Não deu para guardar as notas da atualização");
        }
    }

    private LastUpdateInfo? ReadLastUpdate()
    {
        try
        {
            return File.Exists(_lastUpdateFile) ? JsonSerializer.Deserialize<LastUpdateInfo>(File.ReadAllText(_lastUpdateFile)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }
}
