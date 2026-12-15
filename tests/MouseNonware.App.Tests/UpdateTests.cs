using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using MouseNonware.App.Services;
using MouseNonware.Storage.Updates;
using Serilog;

namespace MouseNonware.App.Tests;

/// <summary>Fase 7: assinatura das versões e atualização automática.</summary>
public sealed class UpdateTests : IDisposable
{
    private static readonly ILogger Log = new LoggerConfiguration().CreateLogger();
    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "mn-update-tests-" + Guid.NewGuid().ToString("N"));

    public UpdateTests() => Directory.CreateDirectory(_folder);

    private string PublicKey => Convert.ToBase64String(_key.ExportSubjectPublicKeyInfo());

    public void Dispose()
    {
        _key.Dispose();
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    // ---------- Assinatura ----------

    [Fact]
    public void Signature_AcceptsTheSignedFile()
    {
        byte[] file = Encoding.UTF8.GetBytes("um .exe de mentira");
        SignatureDocument sig = ReleaseSignature.Sign(file, "0.7.1", _key);

        Assert.True(ReleaseSignature.Verify(file, "0.7.1", ReleaseSignature.Parse(ReleaseSignature.Serialize(sig))!, PublicKey));
    }

    [Fact]
    public void Signature_RejectsAChangedFile()
    {
        byte[] file = Encoding.UTF8.GetBytes("um .exe de mentira");
        SignatureDocument sig = ReleaseSignature.Sign(file, "0.7.1", _key);
        file[0] ^= 1;

        Assert.False(ReleaseSignature.Verify(file, "0.7.1", sig, PublicKey));
    }

    [Fact]
    public void Signature_RejectsAnOldFileRelabeledAsNew()
    {
        byte[] file = Encoding.UTF8.GetBytes("versão antiga, assinada de verdade");
        SignatureDocument sig = ReleaseSignature.Sign(file, "0.7.0", _key);
        sig.Version = "0.9.0"; // alguém tenta republicar o .exe antigo como 0.9.0

        Assert.False(ReleaseSignature.Verify(file, "0.9.0", sig, PublicKey));
    }

    [Fact]
    public void Signature_RejectsAnotherKey()
    {
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        byte[] file = Encoding.UTF8.GetBytes("arquivo");
        SignatureDocument sig = ReleaseSignature.Sign(file, "0.7.1", other);

        Assert.False(ReleaseSignature.Verify(file, "0.7.1", sig, PublicKey));
    }

    [Theory]
    [InlineData("")]
    [InlineData("não é json")]
    [InlineData("{\"version\":\"0.7.1\"}")]
    public void Signature_ParseRejectsGarbage(string text) => Assert.Null(ReleaseSignature.Parse(text));

    [Theory]
    [InlineData("v0.7.1", "0.7.1")]
    [InlineData("0.7", "0.7.0")]
    [InlineData("V1.2.3", "1.2.3")]
    [InlineData("v0.7.1-beta", null)]
    [InlineData("latest", null)]
    public void ParseVersion(string tag, string? expected) => Assert.Equal(expected, ReleaseSignature.ParseVersion(tag)?.ToString(3));

    [Fact]
    public void TheAppPublicKey_IsAValidP256Key()
    {
        using var key = ECDsa.Create();
        key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(UpdateKeys.PublicKey), out _);
        Assert.Equal(256, key.KeySize);
    }

    // ---------- Resposta do GitHub ----------

    private static string ReleaseJson(string tag, string exeUrl = "https://github.com/LuizMhz/MouseNonware/releases/download/v0.7.1/MouseNonware.exe",
        string sigUrl = "https://github.com/LuizMhz/MouseNonware/releases/download/v0.7.1/MouseNonware.exe.sig", bool prerelease = false) => $$"""
        {
          "tag_name": "{{tag}}", "prerelease": {{(prerelease ? "true" : "false")}}, "draft": false,
          "body": "Corrige isto.\nE aquilo.", "html_url": "https://github.com/LuizMhz/MouseNonware/releases/tag/{{tag}}",
          "assets": [
            { "name": "MouseNonware.exe", "browser_download_url": "{{exeUrl}}" },
            { "name": "MouseNonware.exe.sig", "browser_download_url": "{{sigUrl}}" }
          ]
        }
        """;

    [Fact]
    public void ReleaseInfo_ReadsTheGitHubAnswer()
    {
        ReleaseInfo? info = ReleaseInfo.Parse(ReleaseJson("v0.7.1"));

        Assert.NotNull(info);
        Assert.Equal(new Version(0, 7, 1), info.Version);
        Assert.StartsWith("Corrige isto.", info.Notes, StringComparison.Ordinal);
    }

    [Fact]
    public void ReleaseInfo_RefusesOtherHostsAndPlainHttp()
    {
        Assert.Null(ReleaseInfo.Parse(ReleaseJson("v0.7.1", exeUrl: "https://example.com/MouseNonware.exe")));
        Assert.Null(ReleaseInfo.Parse(ReleaseJson("v0.7.1", exeUrl: "http://github.com/MouseNonware.exe")));
        Assert.Null(ReleaseInfo.Parse(ReleaseJson("v0.7.1", exeUrl: "http://localhost:5000/MouseNonware.exe")));
        Assert.NotNull(ReleaseInfo.Parse(ReleaseJson("v0.7.1", exeUrl: "http://localhost:5000/MouseNonware.exe", sigUrl: "http://localhost:5000/MouseNonware.exe.sig"), allowLocalhost: true));
    }

    [Fact]
    public void ReleaseInfo_IgnoresPrereleases() => Assert.Null(ReleaseInfo.Parse(ReleaseJson("v0.8.0", prerelease: true)));

    // ---------- Serviço (servidor falso) ----------

    private sealed class FakeGitHub(Dictionary<string, byte[]> files) : HttpMessageHandler
    {
        public int Requests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            string key = request.RequestUri!.AbsolutePath;
            return Task.FromResult(files.TryGetValue(key, out byte[]? body)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private (UpdateService Service, string Exe) Service(string tag, byte[] newExe, SignatureDocument? signature, Version current)
    {
        string exe = Path.Combine(_folder, "MouseNonware.exe");
        File.WriteAllText(exe, "versão atual");
        var files = new Dictionary<string, byte[]>
        {
            ["/latest"] = Encoding.UTF8.GetBytes(ReleaseJson(tag, "http://localhost/MouseNonware.exe", "http://localhost/MouseNonware.exe.sig")),
            ["/MouseNonware.exe"] = newExe,
        };
        if (signature is not null)
        {
            files["/MouseNonware.exe.sig"] = Encoding.UTF8.GetBytes(ReleaseSignature.Serialize(signature));
        }

        var http = new HttpClient(new FakeGitHub(files));
        return (new UpdateService(http, new Uri("http://localhost/latest"), PublicKey, current, exe, allowLocalhost: true, Log), exe);
    }

    [Fact]
    public async Task NewSignedVersion_IsDownloadedAndInstalled()
    {
        byte[] newExe = Encoding.UTF8.GetBytes("versão nova");
        (UpdateService service, string exe) = Service("v0.7.1", newExe, ReleaseSignature.Sign(newExe, "0.7.1", _key), new Version(0, 7, 0));

        UpdateCheckResult result = await service.CheckAndDownloadAsync(CancellationToken.None);
        Assert.Equal(UpdateCheckKind.Ready, result.Kind);
        Assert.True(File.Exists(UpdateService.NewPath(exe)));

        Assert.True(service.Install(result));
        Assert.Equal("versão nova", File.ReadAllText(exe));
        Assert.Equal("versão atual", File.ReadAllText(UpdateService.OldPath(exe)));
        Assert.False(File.Exists(UpdateService.NewPath(exe)));

        UpdateService.CleanupLeftovers(exe);
        Assert.False(File.Exists(UpdateService.OldPath(exe)));
        Assert.Equal("versão nova", File.ReadAllText(exe));
    }

    [Fact]
    public async Task SameOrOlderVersion_DoesNothing()
    {
        byte[] newExe = Encoding.UTF8.GetBytes("igual");
        (UpdateService service, string exe) = Service("v0.7.0", newExe, ReleaseSignature.Sign(newExe, "0.7.0", _key), new Version(0, 7, 0));

        UpdateCheckResult result = await service.CheckAndDownloadAsync(CancellationToken.None);

        Assert.Equal(UpdateCheckKind.UpToDate, result.Kind);
        Assert.False(File.Exists(UpdateService.NewPath(exe)));
    }

    [Fact]
    public async Task BadSignature_IsRefusedAndNothingIsWritten()
    {
        byte[] newExe = Encoding.UTF8.GetBytes("versão nova");
        SignatureDocument sig = ReleaseSignature.Sign(Encoding.UTF8.GetBytes("outro arquivo"), "0.7.1", _key);
        (UpdateService service, string exe) = Service("v0.7.1", newExe, sig, new Version(0, 7, 0));

        UpdateCheckResult result = await service.CheckAndDownloadAsync(CancellationToken.None);

        Assert.Equal(UpdateCheckKind.Failed, result.Kind);
        Assert.Contains("assinatura", result.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(UpdateService.NewPath(exe)));
        Assert.False(service.Install(result));
        Assert.Equal("versão atual", File.ReadAllText(exe));
    }

    [Fact]
    public async Task MissingSignature_IsRefused()
    {
        (UpdateService service, string exe) = Service("v0.7.1", Encoding.UTF8.GetBytes("versão nova"), signature: null, new Version(0, 7, 0));

        UpdateCheckResult result = await service.CheckAndDownloadAsync(CancellationToken.None);

        Assert.Equal(UpdateCheckKind.Failed, result.Kind);
        Assert.False(File.Exists(UpdateService.NewPath(exe)));
    }

    [Fact]
    public async Task NoReleaseYet_IsUpToDate()
    {
        string exe = Path.Combine(_folder, "MouseNonware.exe");
        var http = new HttpClient(new FakeGitHub([]));
        var service = new UpdateService(http, new Uri("http://localhost/latest"), PublicKey, new Version(0, 7, 0), exe, true, Log);

        Assert.Equal(UpdateCheckKind.UpToDate, (await service.CheckAndDownloadAsync(CancellationToken.None)).Kind);
    }
}
