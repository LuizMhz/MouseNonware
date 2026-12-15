using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MouseNonware.Storage.Updates;

/// <summary>
/// Conteúdo do arquivo <c>MouseNonware.exe.sig</c> publicado junto com cada versão (Fase 7).
/// </summary>
public sealed class SignatureDocument
{
    /// <summary>Versão assinada (ex.: "0.7.1"). Entra na assinatura: um .exe antigo não passa por novo.</summary>
    public string Version { get; set; } = "";

    /// <summary>SHA-256 do .exe, em hexadecimal minúsculo.</summary>
    public string Sha256 { get; set; } = "";

    /// <summary>Assinatura ECDSA P-256 (formato IEEE P1363), em Base64.</summary>
    public string Signature { get; set; } = "";
}

/// <summary>
/// Assina e confere as versões publicadas (Fase 7).
/// </summary>
/// <remarks>
/// <para>Um app que se atualiza sozinho executa o que baixar. Se alguém invadisse a conta do
/// GitHub, poderia publicar um vírus e ele chegaria ao PC de todo mundo. Por isso cada versão é
/// assinada com uma <b>chave privada</b> que fica só no PC de quem publica (nunca no GitHub), e o
/// app traz a <b>chave pública</b> correspondente: só aceita um .exe cuja assinatura confere.</para>
/// <para>A mensagem assinada é <c>MouseNonware|versão|sha256</c>: ela amarra o arquivo à versão, então
/// um .exe antigo (assinado de verdade) não pode ser republicado como se fosse uma versão nova.</para>
/// <para>ECDSA com a curva P-256 já vem no .NET: nenhum pacote novo.</para>
/// </remarks>
public static class ReleaseSignature
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    /// <summary>Texto exato que é assinado.</summary>
    public static byte[] Message(string version, string sha256Hex) =>
        Encoding.UTF8.GetBytes($"MouseNonware|{version.Trim()}|{sha256Hex.Trim().ToLowerInvariant()}");

    public static string Sha256Hex(Stream content) => Convert.ToHexStringLower(SHA256.HashData(content));

    public static string Sha256Hex(byte[] content) => Convert.ToHexStringLower(SHA256.HashData(content));

    /// <summary>Assina o arquivo (só na ferramenta de publicar, com a chave privada).</summary>
    public static SignatureDocument Sign(byte[] file, string version, ECDsa privateKey)
    {
        string hash = Sha256Hex(file);
        byte[] signature = privateKey.SignData(Message(version, hash), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return new SignatureDocument { Version = version.Trim(), Sha256 = hash, Signature = Convert.ToBase64String(signature) };
    }

    /// <summary>
    /// Confere o arquivo baixado: o hash bate, a versão é a esperada e a assinatura é da chave pública do app.
    /// </summary>
    /// <param name="expectedVersion">A versão anunciada na Release (a etiqueta, sem o "v").</param>
    /// <param name="publicKeyBase64">Chave pública (SubjectPublicKeyInfo em Base64) embutida no app.</param>
    public static bool Verify(byte[] file, string expectedVersion, SignatureDocument document, string publicKeyBase64)
    {
        try
        {
            if (!string.Equals(document.Version.Trim(), expectedVersion.Trim(), StringComparison.Ordinal))
            {
                return false;
            }

            string hash = Sha256Hex(file);
            if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(hash), Encoding.ASCII.GetBytes(document.Sha256.Trim().ToLowerInvariant())))
            {
                return false;
            }

            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKeyBase64), out _);
            if (key.KeySize != 256)
            {
                return false;
            }

            return key.VerifyData(Message(expectedVersion, hash), Convert.FromBase64String(document.Signature),
                HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException or ArgumentException)
        {
            return false;
        }
    }

    public static string Serialize(SignatureDocument document) => JsonSerializer.Serialize(document, Json);

    /// <summary>Lê o .sig; nulo se não for um JSON válido com os três campos.</summary>
    public static SignatureDocument? Parse(string json)
    {
        try
        {
            SignatureDocument? document = JsonSerializer.Deserialize<SignatureDocument>(json, Json);
            return document is { Version.Length: > 0, Sha256.Length: 64, Signature.Length: > 0 } ? document : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>"v0.7.1" ou "0.7.1" → 0.7.1 (três números). Nulo se não for uma versão.</summary>
    public static Version? ParseVersion(string? tag)
    {
        string text = (tag ?? "").Trim().TrimStart('v', 'V');
        string[] parts = text.Split('.');
        if (parts.Length is < 2 or > 3)
        {
            return null;
        }

        int[] numbers = new int[3];
        for (int i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out numbers[i]))
            {
                return null;
            }
        }

        return new Version(numbers[0], numbers[1], numbers[2]);
    }
}
