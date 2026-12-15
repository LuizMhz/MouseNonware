using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using MouseNonware.Storage.Updates;
using Serilog;

namespace MouseNonware.App.Services;

/// <summary>Resultado de uma procura por atualização.</summary>
public enum UpdateCheckKind
{
    /// <summary>Já está na última versão (ou ainda não há nenhuma publicada).</summary>
    UpToDate,

    /// <summary>Versão nova baixada, conferida e pronta em <see cref="UpdateCheckResult.DownloadedFile"/>.</summary>
    Ready,

    /// <summary>Não deu para procurar ou a versão baixada foi recusada (ver a mensagem).</summary>
    Failed,
}

public sealed record UpdateCheckResult(UpdateCheckKind Kind, string Message, ReleaseInfo? Release = null, string? DownloadedFile = null);

/// <summary>
/// Procura, baixa, confere e instala a versão nova do app (Fase 7).
/// </summary>
/// <remarks>
/// <para><b>Procurar:</b> pergunta ao GitHub qual é a última Release. Se a versão for maior que a
/// deste app, baixa o <c>MouseNonware.exe</c> e o <c>.sig</c>.</para>
/// <para><b>Conferir:</b> o .exe só é aceito se a assinatura for da chave do app (ver
/// <see cref="ReleaseSignature"/>). Um arquivo recusado nunca chega ao disco.</para>
/// <para><b>Instalar:</b> o Windows não deixa sobrescrever um .exe em uso, mas deixa RENOMEAR. Então:
/// o .exe atual vira <c>MouseNonware.exe.old</c>, o novo toma o lugar dele e o app reinicia. O
/// <c>.old</c> é apagado na abertura seguinte. Se algo falhar no meio, o original volta ao lugar.</para>
/// </remarks>
public sealed class UpdateService
{
    /// <summary>Maior .exe aceito (o app tem ~4 MB): evita baixar algo enorme por engano.</summary>
    public const long MaxDownloadBytes = 64L * 1024 * 1024;

    private readonly HttpClient _http;
    private readonly Uri _latestUrl;
    private readonly string _publicKey;
    private readonly bool _allowLocalhost;
    private readonly ILogger _log;

    /// <param name="exePath">Caminho do .exe em uso (o que será trocado).</param>
    /// <param name="allowLocalhost">Só nos testes: aceita um servidor http://localhost.</param>
    public UpdateService(HttpClient http, Uri latestUrl, string publicKey, Version current, string exePath, bool allowLocalhost, ILogger log)
    {
        _http = http;
        _latestUrl = latestUrl;
        _publicKey = publicKey;
        _allowLocalhost = allowLocalhost;
        _log = log.ForContext<UpdateService>();
        Current = new Version(current.Major, current.Minor, Math.Max(0, current.Build));
        ExePath = exePath;
    }

    public Version Current { get; }

    public string ExePath { get; }

    public static string OldPath(string exePath) => exePath + ".old";

    public static string NewPath(string exePath) => exePath + ".new";

    /// <summary>Cliente HTTP com a identificação que a API do GitHub exige (sem dados do usuário).</summary>
    public static HttpClient CreateHttpClient(Version current)
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("MouseNonware-Updater", current.ToString(3)));
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return http;
    }

    /// <summary>Apaga o .old de uma atualização anterior e um .new que tenha sobrado.</summary>
    public static void CleanupLeftovers(string exePath, ILogger? log = null)
    {
        foreach (string file in new[] { OldPath(exePath), NewPath(exePath) })
        {
            try
            {
                if (File.Exists(file))
                {
                    File.Delete(file);
                    log?.Information("Arquivo de atualização anterior apagado: {File}", Path.GetFileName(file));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log?.Warning(ex, "Não deu para apagar {File}", Path.GetFileName(file));
            }
        }
    }

    /// <summary>Procura a última versão; se for nova, baixa e confere. Nunca lança erro de rede.</summary>
    public async Task<UpdateCheckResult> CheckAndDownloadAsync(CancellationToken cancellationToken)
    {
        try
        {
            using HttpResponseMessage response = await _http.GetAsync(_latestUrl, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return new UpdateCheckResult(UpdateCheckKind.UpToDate, "Nenhuma versão publicada ainda.");
            }

            if (!response.IsSuccessStatusCode)
            {
                return Fail($"o GitHub respondeu {(int)response.StatusCode}");
            }

            string json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            ReleaseInfo? release = ReleaseInfo.Parse(json, _allowLocalhost);
            if (release is null)
            {
                return Fail("a última versão publicada está incompleta (falta o .exe ou o .sig)");
            }

            if (release.Version <= Current)
            {
                return new UpdateCheckResult(UpdateCheckKind.UpToDate, $"Você está na última versão ({Current.ToString(3)}).", release);
            }

            _log.Information("Versão nova encontrada: {Version}", release.Version.ToString(3));
            byte[]? exe = await DownloadAsync(release.ExeUrl, cancellationToken).ConfigureAwait(false);
            byte[]? sigBytes = await DownloadAsync(release.SignatureUrl, cancellationToken).ConfigureAwait(false);
            if (exe is null || sigBytes is null)
            {
                return Fail("o download não terminou");
            }

            SignatureDocument? signature = ReleaseSignature.Parse(System.Text.Encoding.UTF8.GetString(sigBytes));
            string version = release.Version.ToString(3);
            if (signature is null || !ReleaseSignature.Verify(exe, version, signature, _publicKey))
            {
                _log.Warning("Versão {Version} RECUSADA: a assinatura não confere", version);
                return Fail($"a versão {version} foi recusada: a assinatura não confere");
            }

            string target = NewPath(ExePath);
            await File.WriteAllBytesAsync(target, exe, cancellationToken).ConfigureAwait(false);
            _log.Information("Versão {Version} baixada e conferida ({Bytes} bytes)", version, exe.Length);
            return new UpdateCheckResult(UpdateCheckKind.Ready, $"Versão {version} pronta para instalar.", release, target);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Fail("o GitHub demorou demais para responder");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException)
        {
            return Fail(ex is HttpRequestException ? "sem conexão com o GitHub" : $"não deu para gravar a versão nova ({ex.Message})");
        }
    }

    /// <summary>
    /// Troca o .exe em uso pelo baixado. Devolve falso (e deixa tudo como estava) se não conseguir.
    /// </summary>
    public bool Install(UpdateCheckResult ready)
    {
        if (ready is not { Kind: UpdateCheckKind.Ready, DownloadedFile: { } downloaded } || !File.Exists(downloaded))
        {
            return false;
        }

        string old = OldPath(ExePath);
        try
        {
            if (File.Exists(old))
            {
                File.Delete(old);
            }

            File.Move(ExePath, old);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warning(ex, "Não deu para instalar a atualização (renomear o .exe atual)");
            return false;
        }

        try
        {
            File.Move(downloaded, ExePath);
            _log.Information("Atualização instalada: {Version}", ready.Release?.Version.ToString(3));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warning(ex, "Não deu para instalar a atualização; o .exe original volta ao lugar");
            try
            {
                File.Move(old, ExePath);
            }
            catch (Exception rollback) when (rollback is IOException or UnauthorizedAccessException)
            {
                _log.Error(rollback, "Não deu para devolver o .exe original ao lugar");
            }

            return false;
        }
    }

    private async Task<byte[]?> DownloadAsync(Uri uri, CancellationToken cancellationToken)
    {
        if (!ReleaseInfo.IsAllowed(uri, _allowLocalhost))
        {
            return null;
        }

        using HttpResponseMessage response = await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > MaxDownloadBytes)
        {
            return null;
        }

        await using Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        byte[] chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > MaxDownloadBytes)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    private UpdateCheckResult Fail(string why)
    {
        _log.Warning("Atualização: {Reason}", why);
        return new UpdateCheckResult(UpdateCheckKind.Failed, $"Não deu para atualizar: {why}.");
    }
}
