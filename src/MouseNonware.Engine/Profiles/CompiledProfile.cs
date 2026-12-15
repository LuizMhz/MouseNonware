using System.Collections.Immutable;
using MouseNonware.Engine.Actions;
using MouseNonware.Engine.Mapping;

namespace MouseNonware.Engine.Profiles;

/// <summary>Uma camada pronta: a tabela já inclui o que ela herda da camada base.</summary>
/// <param name="Hotkey">Atalho de teclado global que ativa esta camada (opcional).</param>
public sealed record CompiledLayer(string Name, MappingTable Table, KeyChord? Hotkey = null,
    LayerSwitchMode HotkeyMode = LayerSwitchMode.Toggle);

/// <summary>Atalho de camada já com o índice resolvido, para a camada Input registrar.</summary>
public sealed record LayerHotkey(int LayerIndex, string LayerName, KeyChord Chord, LayerSwitchMode Mode);

/// <summary>
/// Perfil PRONTO e IMUTÁVEL: nome, programas em que vale e camadas (índice 0 = base).
/// </summary>
/// <remarks>
/// Assim como a <see cref="MappingTable"/>, é criado ao carregar a configuração e trocado de uma
/// vez no roteador (troca de referência). O hook só lê arrays dele, sem alocar.
/// </remarks>
public sealed class CompiledProfile
{
    public CompiledProfile(string name, IEnumerable<string> apps, IEnumerable<CompiledLayer> layers)
    {
        Name = name;
        Apps = [.. apps.Select(AppMatcher.Normalize)];
        Layers = [.. layers];
        if (Layers.Length == 0)
        {
            throw new ArgumentException("Um perfil precisa de pelo menos uma camada (a base).", nameof(layers));
        }

        Hotkeys = [.. Layers
            .Select((layer, index) => (layer, index))
            .Where(x => x.layer.Hotkey is not null)
            .Select(x => new LayerHotkey(x.index, x.layer.Name, x.layer.Hotkey!, x.layer.HotkeyMode))];
    }

    /// <summary>Perfil sem nenhuma regra (tudo passa direto).</summary>
    public static CompiledProfile Empty { get; } = FromTable(MappingTable.Empty, "(vazio)");

    public string Name { get; }

    /// <summary>Entradas de programa já padronizadas (<see cref="AppMatcher.Normalize"/>).</summary>
    public ImmutableArray<string> Apps { get; }

    public ImmutableArray<CompiledLayer> Layers { get; }

    public ImmutableArray<LayerHotkey> Hotkeys { get; }

    /// <summary>Perfil de uma camada só, a partir de uma tabela (usado nos testes e na Fase 1/2).</summary>
    public static CompiledProfile FromTable(MappingTable table, string name = "Padrão") =>
        new(name, [], [new CompiledLayer("Base", table)]);

    public bool UsesButton(MouseButton button) => Layers.Any(l => l.Table.UsesButton(button));

    /// <summary>Cópia do perfil sem nenhuma regra que use o botão, em todas as camadas.</summary>
    public CompiledProfile WithoutButton(MouseButton button) =>
        new(Name, Apps, Layers.Select(l => l with { Table = l.Table.WithoutButton(button) }));
}

/// <summary>Todos os perfis da configuração, mais a lista de exclusão.</summary>
/// <param name="Default">Usado quando nenhum perfil de app combina.</param>
/// <param name="AppProfiles">Perfis por programa, na ordem do arquivo (o primeiro que combinar vence).</param>
/// <param name="ExcludedApps">Programas em que o app se desliga por completo (entradas padronizadas).</param>
public sealed record ProfileSet(CompiledProfile Default, ImmutableArray<CompiledProfile> AppProfiles, ImmutableArray<string> ExcludedApps)
{
    public static ProfileSet Empty { get; } = new(CompiledProfile.Empty, [], []);

    public IEnumerable<CompiledProfile> All => AppProfiles.Prepend(Default);

    public ProfileSet WithoutButton(MouseButton button) => this with
    {
        Default = Default.WithoutButton(button),
        AppProfiles = [.. AppProfiles.Select(p => p.WithoutButton(button))],
    };
}
