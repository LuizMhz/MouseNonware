namespace MouseNonware.App.Services;

/// <summary>De onde vêm as atualizações e com que chave elas são conferidas (Fase 7).</summary>
public static class UpdateKeys
{
    public const string Owner = "LuizMhz";

    public const string Repository = "MouseNonware";

    /// <summary>
    /// Chave PÚBLICA de assinatura das versões (ECDSA P-256, SubjectPublicKeyInfo em Base64).
    /// A privada correspondente fica só no PC de quem publica (fora do repositório). Trocar esta
    /// chave quebra a atualização automática de quem tem uma versão antiga: só em último caso.
    /// </summary>
    public const string PublicKey = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEcicqf4SbDcVp8rKhajyMzFgL0zWsNwJSFRj9mbpsxVVS8wAxRKsvcDCgrLkx5LWsoViPheLlFWd8NW33nHTPcg==";

    public static Uri LatestReleaseApi { get; } = new($"https://api.github.com/repos/{Owner}/{Repository}/releases/latest");

    public static Uri RepositoryPage { get; } = new($"https://github.com/{Owner}/{Repository}");
}
