namespace MouseNonware.Engine.Profiles;

public enum ProfileResolutionKind
{
    /// <summary>O programa está na lista de exclusão: o app se desliga por completo.</summary>
    Excluded,

    /// <summary>Um perfil de aplicativo combinou com o programa.</summary>
    App,

    /// <summary>Nenhum perfil combinou: vale o perfil padrão.</summary>
    Default,

    /// <summary>O usuário fixou um perfil (menu do ícone perto do relógio). Só a exclusão tem prioridade maior.</summary>
    Manual,
}

/// <summary>Resultado da escolha de perfil.</summary>
/// <param name="Profile">Perfil a usar (nulo quando excluído).</param>
/// <param name="MatchedEntry">Entrada da configuração que combinou (para mostrar na tela).</param>
public sealed record ProfileResolution(ProfileResolutionKind Kind, CompiledProfile? Profile, string? MatchedEntry);

/// <summary>
/// Escolhe o perfil para o programa em foco. Prioridade: exclusão &gt; perfil do app &gt; padrão.
/// </summary>
/// <remarks>
/// A exclusão vem primeiro de propósito: ela existe por SEGURANÇA (jogos com anti-cheat).
/// Mesmo que alguém crie um perfil para o mesmo jogo, ou fixe um perfil pelo menu do ícone,
/// a exclusão continua valendo.
/// </remarks>
public static class ProfileResolver
{
    /// <param name="forced">Perfil fixado pelo usuário (nulo = automático).</param>
    public static ProfileResolution Resolve(ProfileSet set, ForegroundApp app, CompiledProfile? forced = null)
    {
        foreach (string entry in set.ExcludedApps)
        {
            if (AppMatcher.Matches(entry, app))
            {
                return new ProfileResolution(ProfileResolutionKind.Excluded, null, entry);
            }
        }

        if (forced is not null)
        {
            return new ProfileResolution(ProfileResolutionKind.Manual, forced, null);
        }

        if (app.ExecutableName is null && app.FullPath is null)
        {
            return new ProfileResolution(ProfileResolutionKind.Default, set.Default, null);
        }

        foreach (CompiledProfile profile in set.AppProfiles)
        {
            foreach (string entry in profile.Apps)
            {
                if (AppMatcher.Matches(entry, app))
                {
                    return new ProfileResolution(ProfileResolutionKind.App, profile, entry);
                }
            }
        }

        return new ProfileResolution(ProfileResolutionKind.Default, set.Default, null);
    }
}
