using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace StatisticsAnalysisTool.ApplicationCore.GameData;

public sealed record SpellCatalogEntry(
    int Index,
    string UniqueName,
    string Target,
    string Category,
    string NameLocatag,
    string DescriptionLocatag)
{
    public bool HasIcon { get; init; }
    public bool? IgnoresArmorAgainstPlayers { get; init; }
    public bool? IgnoresArmorAgainstMobs { get; init; }
}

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
            entry => entry.NameLocatag,
            name => $"@SPELLS_{name}");
    }

    public string ResolveLocalizedDescription(
        string? uniqueName,
        Func<string, string> translate)
    {
        return ResolveLocalization(
            uniqueName,
            translate,
            entry => entry.DescriptionLocatag,
            fallbackKeyFactory: null);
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
        int? currentSpellListIndex = null;
        int? currentChannelingListIndex = null;
        var currentDamageTracker = new DamageIgnoreArmorTracker();

        void FinalizePendingDamageMetadata()
        {
            if (currentSpellListIndex is null)
            {
                return;
            }

            if (currentDamageTracker.HasAny)
            {
                var ignoresPlayers = currentDamageTracker.GetIgnoresArmor(isPlayerTarget: true);
                var ignoresMobs = currentDamageTracker.GetIgnoresArmor(isPlayerTarget: false);
                var updated = spells[currentSpellListIndex.Value] with
                {
                    IgnoresArmorAgainstPlayers = ignoresPlayers,
                    IgnoresArmorAgainstMobs = ignoresMobs
                };
                spells[currentSpellListIndex.Value] = updated;
                if (currentChannelingListIndex is { } chIdx)
                {
                    spells[chIdx] = spells[chIdx] with
                    {
                        IgnoresArmorAgainstPlayers = ignoresPlayers,
                        IgnoresArmorAgainstMobs = ignoresMobs
                    };
                }
            }

            currentSpellListIndex = null;
            currentChannelingListIndex = null;
            currentDamageTracker.Reset();
        }

        while (await reader.ReadAsync().ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (reader.NodeType == XmlNodeType.Element && reader.Depth == rootDepth + 1)
            {
                FinalizePendingDamageMetadata();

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
                    var addedIndex = AddSpellFromReader(spells, index++, reader, Pool);
                    currentSpellListIndex = addedIndex;
                    continue;
                }

                if (name == "activespell")
                {
                    var uniqueName = reader.GetAttribute("uniquename") ?? string.Empty;
                    var target = Pool(reader.GetAttribute("target"));
                    var category = Pool(reader.GetAttribute("category"));
                    var nameLocatag = reader.GetAttribute("namelocatag") ?? string.Empty;
                    var descriptionLocatag = reader.GetAttribute("descriptionlocatag") ?? string.Empty;
                    var hasIcon = !string.IsNullOrWhiteSpace(reader.GetAttribute("uisprite"));

                    if (!string.IsNullOrEmpty(uniqueName))
                    {
                        pendingActive = new SpellCatalogEntry(
                            index,
                            uniqueName,
                            target,
                            category,
                            nameLocatag,
                            descriptionLocatag)
                        {
                            HasIcon = hasIcon
                        };
                        currentSpellListIndex = spells.Count;
                        spells.Add(pendingActive);
                    }
                    else
                    {
                        pendingActive = null;
                        currentSpellListIndex = null;
                    }

                    index++;
                    activeHasChanneling = false;
                    continue;
                }

                throw new FormatException($"Unsupported spell element '{name}'.");
            }

            if (reader.NodeType == XmlNodeType.Element && reader.Depth > rootDepth + 1)
            {
                if (reader.Depth == rootDepth + 2
                    && !activeHasChanneling
                    && reader.LocalName == "channelingspell")
                {
                    activeHasChanneling = true;
                    if (pendingActive is not null)
                    {
                        currentChannelingListIndex = spells.Count;
                        spells.Add(pendingActive with { Index = index });
                    }

                    index++;
                }

                if (currentSpellListIndex is not null
                    && (reader.LocalName == "directattributechange"
                        || reader.LocalName == "attributechangeovertime")
                    && string.Equals(reader.GetAttribute("attribute"), "health", StringComparison.Ordinal)
                    && IsNegativeValue(reader.GetAttribute("change")))
                {
                    currentDamageTracker.Add(
                        reader.GetAttribute("target"),
                        string.Equals(reader.GetAttribute("ignorearmor"), "true", StringComparison.OrdinalIgnoreCase));
                }
            }
        }

        FinalizePendingDamageMetadata();

        if (spells.Count == 0)
        {
            throw new InvalidDataException(
                "The spell catalog contains no usable entries.");
        }

        return new SpellCatalog(spells);
    }

    private static int? AddSpellFromReader(
        IList<SpellCatalogEntry> spells,
        int index,
        XmlReader reader,
        Func<string?, string> pool)
    {
        var uniqueName = reader.GetAttribute("uniquename") ?? string.Empty;
        if (string.IsNullOrEmpty(uniqueName))
        {
            return null;
        }

        var listIndex = spells.Count;
        spells.Add(new SpellCatalogEntry(
            index,
            uniqueName,
            pool(reader.GetAttribute("target")),
            pool(reader.GetAttribute("category")),
            reader.GetAttribute("namelocatag") ?? string.Empty,
            reader.GetAttribute("descriptionlocatag") ?? string.Empty)
        {
            HasIcon = !string.IsNullOrWhiteSpace(reader.GetAttribute("uisprite"))
        });
        return listIndex;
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

        var tracker = new DamageIgnoreArmorTracker();
        foreach (var descendant in element.Descendants())
        {
            if ((descendant.Name.LocalName == "directattributechange"
                 || descendant.Name.LocalName == "attributechangeovertime")
                && string.Equals(descendant.Attribute("attribute")?.Value, "health", StringComparison.Ordinal)
                && IsNegativeValue(descendant.Attribute("change")?.Value))
            {
                tracker.Add(
                    descendant.Attribute("target")?.Value,
                    string.Equals(descendant.Attribute("ignorearmor")?.Value, "true", StringComparison.OrdinalIgnoreCase));
            }
        }

        spells.Add(new SpellCatalogEntry(
            index,
            uniqueName,
            element.Attribute("target")?.Value ?? string.Empty,
            element.Attribute("category")?.Value ?? string.Empty,
            element.Attribute("namelocatag")?.Value ?? string.Empty,
            element.Attribute("descriptionlocatag")?.Value
            ?? string.Empty)
        {
            HasIcon = !string.IsNullOrWhiteSpace(element.Attribute("uisprite")?.Value),
            IgnoresArmorAgainstPlayers = tracker.GetIgnoresArmor(isPlayerTarget: true),
            IgnoresArmorAgainstMobs = tracker.GetIgnoresArmor(isPlayerTarget: false)
        });
    }

    private static bool IsNegativeValue(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
            ? parsed < 0
            : value.StartsWith("-", StringComparison.Ordinal);
    }

    private struct DamageIgnoreArmorTracker
    {
        private byte _playerMask;
        private byte _mobMask;
        private byte _genericMask;

        public readonly bool HasAny => (_playerMask | _mobMask | _genericMask) != 0;

        public void Add(string? target, bool ignoreArmor)
        {
            var bit = (byte)(ignoreArmor ? 2 : 1);
            var isPlayer = !string.IsNullOrEmpty(target)
                           && target.Contains("player", StringComparison.OrdinalIgnoreCase);
            var isMob = !string.IsNullOrEmpty(target)
                        && target.Contains("mob", StringComparison.OrdinalIgnoreCase);
            if (isPlayer)
            {
                _playerMask |= bit;
            }

            if (isMob)
            {
                _mobMask |= bit;
            }

            if (!isPlayer && !isMob)
            {
                _genericMask |= bit;
            }
        }

        public readonly bool? GetIgnoresArmor(bool isPlayerTarget)
        {
            var specific = isPlayerTarget ? _playerMask : _mobMask;
            var mask = specific != 0 ? specific : _genericMask;
            return mask switch
            {
                1 => false,
                2 => true,
                _ => null
            };
        }

        public void Reset()
        {
            _playerMask = 0;
            _mobMask = 0;
            _genericMask = 0;
        }
    }

    private string ResolveLocalization(
        string? uniqueName,
        Func<string, string> translate,
        Func<SpellCatalogEntry, string> selectKey,
        Func<string, string>? fallbackKeyFactory)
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
        if (string.IsNullOrEmpty(key))
        {
            if (fallbackKeyFactory is null)
            {
                return uniqueName;
            }

            var fallbackKey = fallbackKeyFactory(uniqueName);
            var fallbackTranslated = translate(fallbackKey);
            return !string.IsNullOrWhiteSpace(fallbackTranslated)
                   && !string.Equals(fallbackTranslated, fallbackKey, StringComparison.Ordinal)
                ? fallbackTranslated
                : uniqueName;
        }

        var translated = translate(key);
        if (string.IsNullOrWhiteSpace(translated)
            || (key.StartsWith('@') && string.Equals(translated, key, StringComparison.Ordinal)))
        {
            return uniqueName;
        }

        return translated;
    }
}
