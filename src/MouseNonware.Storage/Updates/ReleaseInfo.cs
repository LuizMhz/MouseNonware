using System.Text.Json;

namespace MouseNonware.Storage.Updates;

/// <summary>A última versão publicada, como o GitHub descreve (só o que o atualizador usa).</summary>
/// <param name="Version">Versão da etiqueta (ex.: "v0.7.1" → 0.7.1).</param>
/// <param name="Notes">O que mudou (texto da Release).</param>
/// <param name="ExeUrl">Endereço do <c>MouseNonware.exe</c>.</param>
/// <param name="SignatureUrl">Endereço do <c>MouseNonware.exe.sig</c>.</param>
public sealed record ReleaseInfo(Version Version, string Notes, Uri ExeUrl, Uri SignatureUrl, Uri? PageUrl)
{
    public const string ExeAssetName = "MouseNonware.exe";
    public const string SignatureAssetName = "MouseNonware.exe.sig";

    /// <summary>Só aceita downloads destes endereços (e HTTPS), além do servidor de teste local.</summary>
    private static readonly string[] AllowedHosts = ["github.com", "objects.githubusercontent.com", "release-assets.githubusercontent.com"];

    /// <summary>
    /// Lê a resposta de <c>GET /repos/{dono}/{repo}/releases/latest</c>. Nulo se faltar alguma parte,
    /// se a etiqueta não for uma versão ou se os arquivos vierem de um endereço não permitido.
    /// </summary>
    /// <param name="allowLocalhost">Só nos testes: aceita http://localhost.</param>
    public static ReleaseInfo? Parse(string json, bool allowLocalhost = false)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || root.TryGetProperty("draft", out JsonElement draft) && draft.ValueKind == JsonValueKind.True
                || root.TryGetProperty("prerelease", out JsonElement pre) && pre.ValueKind == JsonValueKind.True)
            {
                return null;
            }

            Version? version = ReleaseSignature.ParseVersion(root.TryGetProperty("tag_name", out JsonElement tag) ? tag.GetString() : null);
            if (version is null || !root.TryGetProperty("assets", out JsonElement assets) || assets.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            Uri? exe = null;
            Uri? sig = null;
            foreach (JsonElement asset in assets.EnumerateArray())
            {
                string? name = asset.TryGetProperty("name", out JsonElement n) ? n.GetString() : null;
                string? url = asset.TryGetProperty("browser_download_url", out JsonElement u) ? u.GetString() : null;
                if (url is null || !Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) || !IsAllowed(uri, allowLocalhost))
                {
                    continue;
                }

                if (string.Equals(name, ExeAssetName, StringComparison.OrdinalIgnoreCase))
                {
                    exe = uri;
                }
                else if (string.Equals(name, SignatureAssetName, StringComparison.OrdinalIgnoreCase))
                {
                    sig = uri;
                }
            }

            if (exe is null || sig is null)
            {
                return null;
            }

            string notes = root.TryGetProperty("body", out JsonElement body) && body.ValueKind == JsonValueKind.String ? body.GetString() ?? "" : "";
            Uri? page = root.TryGetProperty("html_url", out JsonElement html) && Uri.TryCreate(html.GetString(), UriKind.Absolute, out Uri? p) ? p : null;
            return new ReleaseInfo(version, notes.Trim(), exe, sig, page);
        }
        catch (JsonException)
        {
            return null;
        }
        catch (InvalidOperationException)
        {
            return null; // campo com tipo diferente do esperado
        }
    }

    public static bool IsAllowed(Uri uri, bool allowLocalhost) =>
        uri.Scheme == Uri.UriSchemeHttps && AllowedHosts.Contains(uri.Host, StringComparer.OrdinalIgnoreCase)
        || allowLocalhost && uri.IsLoopback && uri.Scheme == Uri.UriSchemeHttp;
}
