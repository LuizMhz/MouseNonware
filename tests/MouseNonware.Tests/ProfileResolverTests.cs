using MouseNonware.Engine.Mapping;
using MouseNonware.Engine.Profiles;

namespace MouseNonware.Tests;

/// <summary>Escolha de perfil. Prioridade: exclusão &gt; perfil escolhido no menu do ícone &gt; perfil do app &gt; padrão.</summary>
public class ProfileResolverTests
{
    private static readonly CompiledProfile Default = Profile("Padrão");
    private static readonly CompiledProfile Chrome = Profile("Chrome", "chrome.exe");
    private static readonly CompiledProfile Editor = Profile("Edição", "premiere", @"C:\Apps\Editor\editor.exe");
    private static readonly CompiledProfile ChromeAgain = Profile("Chrome 2", "CHROME.EXE");
    private static readonly CompiledProfile Valorant = Profile("Valorant", "VALORANT-Win64-Shipping.exe");

    private static readonly ProfileSet Set = new(
        Default,
        [Chrome, Editor, ChromeAgain, Valorant],
        [AppMatcher.Normalize("VALORANT-Win64-Shipping.exe"), AppMatcher.Normalize(@"D:\Jogos\anticheat.exe")]);

    private static CompiledProfile Profile(string name, params string[] apps) =>
        new(name, apps, [new CompiledLayer("Base", MappingTable.Empty)]);

    private static ForegroundApp App(string name, string? path = null) => new(1234, name, path ?? $@"C:\Programas\{name}");

    [Fact]
    public void UnknownProgram_UsesDefault()
    {
        ProfileResolution r = ProfileResolver.Resolve(Set, App("notepad.exe"));
        Assert.Equal(ProfileResolutionKind.Default, r.Kind);
        Assert.Same(Default, r.Profile);
    }

    [Fact]
    public void NoInformation_UsesDefault() =>
        Assert.Same(Default, ProfileResolver.Resolve(Set, ForegroundApp.Unknown).Profile);

    [Fact]
    public void AppProfile_BeatsDefault()
    {
        ProfileResolution r = ProfileResolver.Resolve(Set, App("chrome.exe"));
        Assert.Equal(ProfileResolutionKind.App, r.Kind);
        Assert.Same(Chrome, r.Profile);
    }

    [Fact]
    public void Exclusion_BeatsAppProfile()
    {
        // Existe um perfil para o Valorant, mas a exclusão (segurança) vence.
        ProfileResolution r = ProfileResolver.Resolve(Set, App("VALORANT-Win64-Shipping.exe"));
        Assert.Equal(ProfileResolutionKind.Excluded, r.Kind);
        Assert.Null(r.Profile);
    }

    [Fact]
    public void ManualProfile_BeatsAppProfile()
    {
        // Fase 4: o usuário fixou "Edição" pelo menu do ícone; vale até no Chrome.
        ProfileResolution r = ProfileResolver.Resolve(Set, App("chrome.exe"), forced: Editor);
        Assert.Equal(ProfileResolutionKind.Manual, r.Kind);
        Assert.Same(Editor, r.Profile);
    }

    [Fact]
    public void ManualProfile_AppliesWithoutForegroundInformation() =>
        Assert.Same(Chrome, ProfileResolver.Resolve(Set, ForegroundApp.Unknown, forced: Chrome).Profile);

    [Fact]
    public void Exclusion_BeatsManualProfile()
    {
        // A exclusão é de segurança: nem o perfil fixado a desliga.
        ProfileResolution r = ProfileResolver.Resolve(Set, App("VALORANT-Win64-Shipping.exe"), forced: Chrome);
        Assert.Equal(ProfileResolutionKind.Excluded, r.Kind);
    }

    [Fact]
    public void Exclusion_WorksWithNameOnly_WhenPathIsUnavailable()
    {
        // Processos protegidos não deixam ler o caminho: só o nome chega.
        ProfileResolution r = ProfileResolver.Resolve(Set, new ForegroundApp(99, "valorant-win64-shipping.exe", null));
        Assert.Equal(ProfileResolutionKind.Excluded, r.Kind);
    }

    [Fact]
    public void Exclusion_ByFullPath_OnlyMatchesThatPath()
    {
        Assert.Equal(ProfileResolutionKind.Excluded, ProfileResolver.Resolve(Set, App("anticheat.exe", @"d:\jogos\ANTICHEAT.exe")).Kind);
        Assert.Equal(ProfileResolutionKind.Default, ProfileResolver.Resolve(Set, App("anticheat.exe", @"C:\Outro\anticheat.exe")).Kind);
    }

    [Fact]
    public void Matching_IgnoresCase_AndAddsExe()
    {
        Assert.Same(Chrome, ProfileResolver.Resolve(Set, App("Chrome.EXE")).Profile);
        Assert.Same(Editor, ProfileResolver.Resolve(Set, App("premiere.exe")).Profile); // "premiere" na config
    }

    [Fact]
    public void ProfileByPath()
    {
        Assert.Same(Editor, ProfileResolver.Resolve(Set, App("editor.exe", @"C:\Apps\Editor\editor.exe")).Profile);
        Assert.Same(Default, ProfileResolver.Resolve(Set, App("editor.exe", @"C:\Outro\editor.exe")).Profile);
    }

    [Fact]
    public void SameAppInTwoProfiles_FirstWins() =>
        Assert.Same(Chrome, ProfileResolver.Resolve(Set, App("chrome.exe")).Profile);

    [Theory]
    [InlineData(" chrome ", "chrome.exe")]
    [InlineData("\"C:/Apps/x.exe\"", @"C:\Apps\x.exe")]
    [InlineData("game.bin", "game.bin")]
    public void Normalize(string entry, string expected) => Assert.Equal(expected, AppMatcher.Normalize(entry));
}
