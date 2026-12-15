using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MouseNonware.Storage.Catalog;

/// <summary>Formato do mouse; cada família tem uma imagem (decisão de 15/12/2026).</summary>
public enum MouseFamily
{
    /// <summary>Simétrico, botões laterais só à esquerda (a maioria).</summary>
    Symmetric,

    /// <summary>Ergonômico para a mão direita.</summary>
    ErgonomicRight,

    /// <summary>Ergonômico para a mão esquerda (a imagem do destro, espelhada).</summary>
    ErgonomicLeft,

    /// <summary>Simétrico com botões laterais dos dois lados.</summary>
    Ambidextrous,

    /// <summary>Curto, para a ponta dos dedos (sem traseira).</summary>
    Compact,
}

/// <summary>Um modelo do catálogo. Tamanhos e edições do mesmo mouse são <see cref="Variants"/> (mesmos botões).</summary>
public sealed record CatalogModel(string Id, string Brand, string Name, MouseFamily Family, ImmutableArray<string> Variants, string? Extra)
{
    /// <summary>"Finalmouse ULX" (ou só o nome, no genérico).</summary>
    public string FullName => Brand.Length > 0 ? $"{Brand} {Name}" : Name;

    public bool IsGeneric => Id == MouseCatalogIds.Generic;
}

/// <summary>
/// Lista de mouses suportados (Fase 6), lida de um arquivo de dados embutido no app
/// (Catalog/catalog.json). Para incluir um modelo, basta acrescentar uma linha lá.
/// </summary>
public sealed class MouseCatalog
{
    private readonly Dictionary<string, CatalogModel> _byId;
    private readonly Dictionary<ushort, string> _vendors;

    private MouseCatalog(IReadOnlyList<CatalogModel> models, Dictionary<ushort, string> vendors)
    {
        Models = models;
        _byId = models.ToDictionary(m => m.Id, StringComparer.OrdinalIgnoreCase);
        _vendors = vendors;
        Generic = _byId.TryGetValue(MouseCatalogIds.Generic, out CatalogModel? generic)
            ? generic
            : new CatalogModel(MouseCatalogIds.Generic, "", MouseDocument.GenericName, MouseFamily.Symmetric, [], null);
    }

    /// <summary>O catálogo que vem com o app.</summary>
    public static MouseCatalog Default { get; } = LoadEmbedded();

    /// <summary>Todos os modelos; o primeiro é o genérico.</summary>
    public IReadOnlyList<CatalogModel> Models { get; }

    public CatalogModel Generic { get; }

    /// <summary>O modelo com esse id, ou o genérico se não existir (catálogo antigo, arquivo editado à mão).</summary>
    public CatalogModel Find(string? id) =>
        id is not null && _byId.TryGetValue(id.Trim(), out CatalogModel? model) ? model : Generic;

    public bool Contains(string? id) => id is not null && _byId.ContainsKey(id.Trim());

    /// <summary>Marca conhecida pelo número do fabricante (VID), ex.: 046D → "Logitech".</summary>
    public string? VendorName(ushort vendorId) => _vendors.GetValueOrDefault(vendorId);

    /// <summary>
    /// Busca por marca, nome ou variante (todas as palavras precisam aparecer). Com
    /// <paramref name="vendorId"/>, os modelos daquela marca vêm primeiro.
    /// </summary>
    public IReadOnlyList<CatalogModel> Search(string? text, ushort? vendorId = null)
    {
        string[] words = (text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        string? brand = vendorId is ushort vid ? VendorName(vid) : null;
        return [.. Models
            .Where(m => words.All(w => Matches(m, w)))
            .OrderBy(m => m.IsGeneric ? 0 : brand is not null && string.Equals(m.Brand, brand, StringComparison.OrdinalIgnoreCase) ? 1 : 2)
            .ThenBy(m => m.Brand, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>
    /// Palpite do modelo pelo nome que o próprio mouse informa (ex.: "Razer Viper V3 Pro" →
    /// Razer Viper V3 PRO). Só aceita se o nome do modelo aparecer inteiro; com o VID, só modelos
    /// daquela marca. Nulo quando não há certeza (ex.: "ZOWIE Gaming mouse").
    /// </summary>
    public CatalogModel? Guess(string? deviceName, ushort vendorId)
    {
        if (string.IsNullOrWhiteSpace(deviceName))
        {
            return null;
        }

        string name = Normalize(deviceName);
        string? brand = VendorName(vendorId);
        return Models
            .Where(m => !m.IsGeneric && (brand is null || string.Equals(m.Brand, brand, StringComparison.OrdinalIgnoreCase)))
            .Where(m => Normalize(m.Name).Length >= 2 && name.Contains(Normalize(m.Name), StringComparison.Ordinal))
            .OrderByDescending(m => Normalize(m.Name).Length)
            .FirstOrDefault();
    }

    /// <summary>Minúsculas, sem acento e só letras/números separados por um espaço.</summary>
    private static string Normalize(string text)
    {
        var builder = new System.Text.StringBuilder();
        foreach (char c in text.Normalize(System.Text.NormalizationForm.FormD))
        {
            if (char.IsLetterOrDigit(c))
            {
                builder.Append(char.ToLowerInvariant(c));
            }
            else if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && builder.Length > 0 && builder[^1] != ' ')
            {
                builder.Append(' ');
            }
        }

        return " " + builder.ToString().Trim() + " ";
    }

    private static bool Matches(CatalogModel model, string word)
    {
        CompareInfo compare = CultureInfo.InvariantCulture.CompareInfo;
        const CompareOptions options = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
        return compare.IndexOf(model.FullName, word, options) >= 0
            || model.Variants.Any(v => compare.IndexOf(v, word, options) >= 0);
    }

    /// <summary>Lê um catálogo em JSON (usado pelos testes e pelo catálogo embutido).</summary>
    public static MouseCatalog Parse(string json)
    {
        CatalogFile file = JsonSerializer.Deserialize<CatalogFile>(json, ConfigSerializer.Options)
            ?? throw new ConfigFormatException("Catálogo vazio.");
        var models = new List<CatalogModel>();
        foreach (CatalogEntry entry in file.Models)
        {
            if (string.IsNullOrWhiteSpace(entry.Id) || string.IsNullOrWhiteSpace(entry.Name))
            {
                continue;
            }

            models.Add(new CatalogModel(entry.Id.Trim(), entry.Brand?.Trim() ?? "", entry.Name.Trim(),
                ParseFamily(entry.Family), [.. entry.Variants ?? []], string.IsNullOrWhiteSpace(entry.Extra) ? null : entry.Extra.Trim()));
        }

        var vendors = new Dictionary<ushort, string>();
        foreach ((string hex, string name) in file.Vendors ?? [])
        {
            if (ushort.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort vid))
            {
                vendors[vid] = name;
            }
        }

        return new MouseCatalog(models, vendors);
    }

    private static MouseFamily ParseFamily(string? family) => family?.Trim().ToLowerInvariant() switch
    {
        "ergonomic-right" => MouseFamily.ErgonomicRight,
        "ergonomic-left" => MouseFamily.ErgonomicLeft,
        "ambidextrous" => MouseFamily.Ambidextrous,
        "compact" => MouseFamily.Compact,
        _ => MouseFamily.Symmetric,
    };

    private static MouseCatalog LoadEmbedded()
    {
        using Stream stream = typeof(MouseCatalog).Assembly.GetManifestResourceStream("MouseNonware.Storage.Catalog.catalog.json")
            ?? throw new InvalidOperationException("Catálogo de mouses não encontrado dentro do app.");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd());
    }

    private sealed class CatalogFile
    {
        public Dictionary<string, string>? Vendors { get; set; }

        public List<CatalogEntry> Models { get; set; } = [];
    }

    private sealed class CatalogEntry
    {
        public string? Id { get; set; }

        public string? Brand { get; set; }

        public string? Name { get; set; }

        public string? Family { get; set; }

        public List<string>? Variants { get; set; }

        public string? Extra { get; set; }
    }
}
