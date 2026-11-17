using System.Xml;
using System.Xml.Linq;

namespace StatisticsAnalysisTool.ApplicationCore.GameData;

public sealed record SpellCatalogEntry(
    int Index,
    string UniqueName,
    string Target,
    string Category,
    string NameLocatag,
    string DescriptionLocatag);

public sealed class SpellCatalog
{
    private const int FileBufferSize = 65_536;
    private readonly IReadOnlyList<SpellCatalogEntry> _entries;
    private readonly IReadOnlyDictionary<string, SpellCatalogEntry>
        _entriesByUniqueName;

    public SpellCatalog(IEnumerable<SpellCatalogEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        _entries = entries.ToArray();
        var indexed = new Dictionary<string, SpellCatalogEntry>(
            StringComparer.Ordinal);
        foreach (var entry in _entries)
        {
            if (!string.IsNullOrWhiteSpace(entry.UniqueName))
            {
                indexed.TryAdd(entry.UniqueName, entry);
            }
        }

        _entriesByUniqueName = indexed;
    }

    public static SpellCatalog Empty { get; } = new([]);
    public int Count => _entries.Count;
    public IReadOnlyList<SpellCatalogEntry> Entries => _entries;

    public SpellCatalogEntry? GetByIndexOrDefault(int index)
    {
        return index >= 0 && index < _entries.Count
            ? _entries[index]
            : null;
    }

    public SpellCatalogEntry? GetByUniqueNameOrDefault(
        string? uniqueName)
    {
        return !string.IsNullOrWhiteSpace(uniqueName)
               && _entriesByUniqueName.TryGetValue(
                   uniqueName,
                   out var entry)
            ? entry
            : null;
    }

    public string ResolveLocalizedName(
        string? uniqueName,
        Func<string, string> translate)
    {
        return ResolveLocalization(
            uniqueName,
            translate,
            entry => entry.NameLocatag);
    }

    public string ResolveLocalizedDescription(
        string? uniqueName,
        Func<string, string> translate)
    {
        return ResolveLocalization(
            uniqueName,
            translate,
            entry => entry.DescriptionLocatag);
    }

    public static async Task<SpellCatalog> LoadAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            FileBufferSize,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        return await LoadAsync(stream, cancellationToken)
            .ConfigureAwait(false);
    }

    public static async Task<SpellCatalog> LoadAsync(
        Stream stream,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var settings = new XmlReaderSettings
        {
            Async = true,
            IgnoreComments = true,
            IgnoreWhitespace = true,
            DtdProcessing = DtdProcessing.Prohibit
        };
        using var reader = XmlReader.Create(stream, settings);
        if (await reader.MoveToContentAsync().ConfigureAwait(false) != XmlNodeType.Element)
        {
            throw new InvalidDataException("The spell catalog has no root element.");
        }

        var spells = new List<SpellCatalogEntry>(10_000);
        var stringPool = new Dictionary<string, string>(StringComparer.Ordinal);
        string Pool(string? value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            if (stringPool.TryGetValue(value, out var existing))
            {
                return existing;
            }

            stringPool[value] = value;
            return value;
        }

        var rootDepth = reader.Depth;
        var index = 0;
        var activeHasChanneling = false;
        SpellCatalogEntry? pendingActive = null;

        while (await reader.ReadAsync().ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (reader.NodeType == XmlNodeType.Element && reader.Depth == rootDepth + 1)
            {
                var name = reader.LocalName;
                if (name == "colortag")
                {
                    if (!reader.IsEmptyElement)
                    {
                        await reader.SkipAsync().ConfigureAwait(false);
                    }

                    continue;
                }

                if (name is "passivespell" or "togglespell")
                {
                    AddSpellFromReader(spells, index++, reader, Pool);
                    continue;
                }

                if (name == "activespell")
                {
                    var uniqueName = reader.GetAttribute("uniquename") ?? string.Empty;
                    var target = Pool(reader.GetAttribute("target"));
                    var category = Pool(reader.GetAttribute("category"));
                    var nameLocatag = reader.GetAttribute("namelocatag") ?? string.Empty;
                    var descriptionLocatag = reader.GetAttribute("descriptionlocatag") ?? string.Empty;

                    if (!string.IsNullOrEmpty(uniqueName))
                    {
                        pendingActive = new SpellCatalogEntry(
                            index,
                            uniqueName,
                            target,
                            category,
                            nameLocatag,
                            descriptionLocatag);
                        spells.Add(pendingActive);
                    }
                    else
                    {
                        pendingActive = null;
                    }

                    index++;
                    activeHasChanneling = false;
                    continue;
                }

                throw new FormatException($"Unsupported spell element '{name}'.");
            }

            if (reader.NodeType == XmlNodeType.Element
                && reader.Depth == rootDepth + 2
                && !activeHasChanneling
                && reader.LocalName == "channelingspell")
            {
                activeHasChanneling = true;
                if (pendingActive is not null)
                {
                    spells.Add(pendingActive with { Index = index });
                }

                index++;
            }
        }

        if (spells.Count == 0)
        {
            throw new InvalidDataException(
                "The spell catalog contains no usable entries.");
        }

        return new SpellCatalog(spells);
    }

    private static void AddSpellFromReader(
        ICollection<SpellCatalogEntry> spells,
        int index,
        XmlReader reader,
        Func<string?, string> pool)
    {
        var uniqueName = reader.GetAttribute("uniquename") ?? string.Empty;
        if (string.IsNullOrEmpty(uniqueName))
        {
            return;
        }

        spells.Add(new SpellCatalogEntry(
            index,
            uniqueName,
            pool(reader.GetAttribute("target")),
            pool(reader.GetAttribute("category")),
            reader.GetAttribute("namelocatag") ?? string.Empty,
            reader.GetAttribute("descriptionlocatag") ?? string.Empty));
    }

    public static SpellCatalog FromElements(
        IEnumerable<XElement> elements)
    {
        ArgumentNullException.ThrowIfNull(elements);
        var spells = new List<SpellCatalogEntry>();
        var index = 0;

        foreach (var element in elements)
        {
            if (element.Name == "colortag")
            {
                continue;
            }

            if (element.Name == "passivespell")
            {
                AddSpell(spells, index++, element);
                continue;
            }

            if (element.Name == "activespell")
            {
                AddSpell(spells, index++, element);
                if (element.Element("channelingspell") is not null)
                {
                    AddSpell(spells, index++, element);
                }

                continue;
            }

            if (element.Name == "togglespell")
            {
                AddSpell(spells, index++, element);
                continue;
            }

            throw new FormatException(
                $"Unsupported spell element '{element.Name}'.");
        }

        return new SpellCatalog(spells);
    }

    private static void AddSpell(
        ICollection<SpellCatalogEntry> spells,
        int index,
        XElement element)
    {
        var uniqueName =
            element.Attribute("uniquename")?.Value ?? string.Empty;
        if (string.IsNullOrEmpty(uniqueName))
        {
            return;
        }

        spells.Add(new SpellCatalogEntry(
            index,
            uniqueName,
            element.Attribute("target")?.Value ?? string.Empty,
            element.Attribute("category")?.Value ?? string.Empty,
            element.Attribute("namelocatag")?.Value ?? string.Empty,
            element.Attribute("descriptionlocatag")?.Value
            ?? string.Empty));
    }

    private string ResolveLocalization(
        string? uniqueName,
        Func<string, string> translate,
        Func<SpellCatalogEntry, string> selectKey)
    {
        ArgumentNullException.ThrowIfNull(translate);
        if (string.IsNullOrEmpty(uniqueName))
        {
            return uniqueName ?? string.Empty;
        }

        var entry = GetByUniqueNameOrDefault(uniqueName);
        if (entry is null)
        {
            return uniqueName;
        }

        var key = selectKey(entry);
        return string.IsNullOrEmpty(key)
            ? uniqueName
            : translate(key);
    }
}
