using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StatisticsAnalysisTool.ApplicationCore.GameData;

public sealed record MobCatalogEntry(
    string UniqueName,
    short Tier,
    double HitPointsMax,
    string NameLocatag,
    string Avatar,
    string Faction);

public sealed class MobCatalog
{
    public const int InGameIndexOffset = 16;

    private const int FileBufferSize = 65_536;
    private const double LevelZeroUpperHpPercent = 93;
    private const double LevelOneUpperHpPercent = 109;
    private const double LevelTwoUpperHpPercent = 125;
    private const double LevelThreeUpperHpPercent = 146;
    private const double LevelFourUpperHpPercent = 220;
    private const double RandomDungeonLevelZeroUpperHpFactor = 1.08;
    private const double RandomDungeonLevelOneUpperHpFactor = 1.26;
    private const double RandomDungeonLevelTwoUpperHpFactor = 1.47;
    private const double RandomDungeonLevelThreeUpperHpFactor = 1.71;
    private const double RandomDungeonLevelFourUpperHpFactor = 2.0;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly IReadOnlyList<MobCatalogEntry> _entries;
    private readonly IReadOnlyDictionary<string, MobCatalogEntry>
        _entriesByUniqueName;
    private readonly IReadOnlyDictionary<MobVisualIdentity, string>
        _nameLocatagByVisualIdentity;

    public MobCatalog(IEnumerable<MobCatalogEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);

        _entries = EnrichMissingNameLocatags(entries).ToArray();
        var indexed = new Dictionary<string, MobCatalogEntry>(
            StringComparer.OrdinalIgnoreCase);
        foreach (var entry in _entries)
        {
            if (!string.IsNullOrWhiteSpace(entry.UniqueName))
            {
                indexed.TryAdd(entry.UniqueName, entry);
            }
        }

        _entriesByUniqueName = indexed;
        _nameLocatagByVisualIdentity =
            BuildNameLocatagByVisualIdentity(_entries);
    }

    public static MobCatalog Empty { get; } = new([]);
    public int Count => _entries.Count;
    public IReadOnlyList<MobCatalogEntry> Entries => _entries;

    public MobCatalogEntry? GetByInGameIndexOrDefault(int index)
    {
        var catalogIndex = index - InGameIndexOffset;
        return catalogIndex >= 0 && catalogIndex < _entries.Count
            ? _entries[catalogIndex]
            : null;
    }

    public MobCatalogEntry? GetByUniqueNameOrDefault(string? uniqueName)
    {
        return !string.IsNullOrWhiteSpace(uniqueName)
               && _entriesByUniqueName.TryGetValue(
                   uniqueName,
                   out var entry)
            ? entry
            : null;
    }

    public MobCatalogEntry? GetByHitPointsMaxOrDefault(
        double hitPointsMax)
    {
        return hitPointsMax > 0
            ? _entries.FirstOrDefault(
                entry => Math.Abs(entry.HitPointsMax - hitPointsMax)
                         < 0.01)
            : null;
    }

    public IReadOnlyList<string> GetFactions()
    {
        return _entries
            .Select(entry => entry.Faction)
            .Where(faction => !string.IsNullOrWhiteSpace(faction))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(faction => faction, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public int GetTierByInGameIndex(int index)
    {
        return GetByInGameIndexOrDefault(index)?.Tier ?? 0;
    }

    public int GetRandomDungeonTierByInGameIndex(int index)
    {
        var mob = GetByInGameIndexOrDefault(index);
        return IsReliableRandomDungeonTierMob(mob)
            ? mob!.Tier
            : -1;
    }

    public int GetLevelByInGameIndex(
        int index,
        double inGameHitPointsMax)
    {
        return GetLevel(
            GetByInGameIndexOrDefault(index),
            inGameHitPointsMax);
    }

    public int GetRandomDungeonLevelByInGameIndex(
        int index,
        double inGameHitPointsMax,
        double zoneHitPointsFactor = 1d)
    {
        var mob = GetByInGameIndexOrDefault(index);
        if (!IsReliableRandomDungeonTierMob(mob)
            || mob!.HitPointsMax <= 0d
            || inGameHitPointsMax <= 0d
            || zoneHitPointsFactor <= 0d)
        {
            return -1;
        }

        var dungeonHitPointsFactor =
            inGameHitPointsMax / zoneHitPointsFactor / mob.HitPointsMax;
        return dungeonHitPointsFactor switch
        {
            < RandomDungeonLevelZeroUpperHpFactor => 0,
            < RandomDungeonLevelOneUpperHpFactor => 1,
            < RandomDungeonLevelTwoUpperHpFactor => 2,
            < RandomDungeonLevelThreeUpperHpFactor => 3,
            <= RandomDungeonLevelFourUpperHpFactor => 4,
            _ => -1
        };
    }

    public string ResolveLocalizedName(
        MobCatalogEntry? mob,
        Func<string, string> translate)
    {
        ArgumentNullException.ThrowIfNull(translate);
        if (mob is null)
        {
            return string.Empty;
        }

        if (TryTranslate(mob.NameLocatag, translate, out var localizedName))
        {
            return localizedName;
        }

        var directNameLocatag = string.IsNullOrWhiteSpace(mob.UniqueName)
            ? string.Empty
            : $"@MOB_{mob.UniqueName}";
        if (TryTranslate(
                directNameLocatag,
                translate,
                out localizedName))
        {
            return localizedName;
        }

        if (_nameLocatagByVisualIdentity.TryGetValue(
                GetVisualIdentity(mob),
                out var visualIdentityNameLocatag)
            && TryTranslate(
                visualIdentityNameLocatag,
                translate,
                out localizedName))
        {
            return localizedName;
        }

        return mob.UniqueName;
    }

    public static string NormalizeAvatarFileName(string? avatar)
    {
        if (string.IsNullOrWhiteSpace(avatar))
        {
            return string.Empty;
        }

        return avatar.EndsWith(
            ".png",
            StringComparison.OrdinalIgnoreCase)
            ? avatar
            : $"{avatar}.png";
    }

    public static IReadOnlyList<MobCatalogEntry>
        EnrichMissingNameLocatags(IEnumerable<MobCatalogEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var source = entries.ToArray();
        var names = BuildNameLocatagByVisualIdentity(source);
        return source
            .Select(entry =>
            {
                if (!string.IsNullOrWhiteSpace(entry.NameLocatag)
                    || !names.TryGetValue(
                        GetVisualIdentity(entry),
                        out var nameLocatag))
                {
                    return entry;
                }

                return entry with
                {
                    NameLocatag = nameLocatag
                };
            })
            .ToArray();
    }

    public static async Task<MobCatalog> LoadAsync(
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

    public static async Task<MobCatalog> LoadAsync(
        Stream stream,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var document = await JsonDocument.ParseAsync(
                stream,
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        var entries = document.RootElement.ValueKind switch
        {
            JsonValueKind.Array =>
                ReadEntries(document.RootElement),
            JsonValueKind.Object =>
                ReadWindowsRawEntries(document.RootElement),
            _ => []
        };
        if (entries.Count == 0)
        {
            throw new InvalidDataException(
                "The mob catalog contains no usable entries.");
        }

        return new MobCatalog(entries);
    }

    public async Task SaveWindowsCacheAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var sources = _entries.Select(entry => new MobCacheSource
        {
            UniqueName = entry.UniqueName,
            Tier = entry.Tier,
            HitPointsMax = entry.HitPointsMax,
            NameLocatag = entry.NameLocatag,
            Avatar = entry.Avatar,
            Faction = entry.Faction
        });

        await using var stream = new FileStream(
            path,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            FileBufferSize,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        if (OperatingSystem.IsLinux())
        {
            File.SetUnixFileMode(
                path,
                UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        await JsonSerializer.SerializeAsync(
                stream,
                sources,
                JsonOptions,
                cancellationToken)
            .ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        stream.Flush(flushToDisk: true);
    }

    private static List<MobCatalogEntry> ReadWindowsRawEntries(
        JsonElement root)
    {
        if (!TryGetProperty(root, "Mobs", out var mobs)
            || !TryGetProperty(mobs, "Mob", out var entries))
        {
            return [];
        }

        return ReadEntries(entries);
    }

    private static List<MobCatalogEntry> ReadEntries(JsonElement entries)
    {
        return entries.ValueKind switch
        {
            JsonValueKind.Array => entries.EnumerateArray()
                .Select(ReadEntry)
                .Where(entry => entry is not null)
                .Cast<MobCatalogEntry>()
                .ToList(),
            JsonValueKind.Object =>
                ReadEntry(entries) is { } entry ? [entry] : [],
            _ => []
        };
    }

    private static MobCatalogEntry? ReadEntry(JsonElement source)
    {
        var uniqueName = ReadString(source, "@uniquename");
        if (string.IsNullOrWhiteSpace(uniqueName))
        {
            return null;
        }

        return new MobCatalogEntry(
            uniqueName,
            ReadInt16(source, "@tier"),
            ReadDouble(source, "@hitpointsmax"),
            ReadString(source, "@namelocatag"),
            ReadString(source, "@avatar"),
            ReadString(source, "@faction"));
    }

    private static short ReadInt16(
        JsonElement source,
        string propertyName)
    {
        if (!TryGetProperty(source, propertyName, out var value))
        {
            return 0;
        }

        return value.ValueKind switch
        {
            JsonValueKind.Number when value.TryGetInt16(out var number) =>
                number,
            JsonValueKind.String when short.TryParse(
                value.GetString(),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var number) => number,
            _ => 0
        };
    }

    private static double ReadDouble(
        JsonElement source,
        string propertyName)
    {
        if (!TryGetProperty(source, propertyName, out var value))
        {
            return 0;
        }

        return value.ValueKind switch
        {
            JsonValueKind.Number when value.TryGetDouble(out var number) =>
                number,
            JsonValueKind.String when double.TryParse(
                value.GetString(),
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var number) => number,
            _ => 0
        };
    }

    private static string ReadString(
        JsonElement source,
        string propertyName)
    {
        return TryGetProperty(source, propertyName, out var value)
               && value.ValueKind == JsonValueKind.String
            ? value.GetString()?.Trim() ?? string.Empty
            : string.Empty;
    }

    private static bool TryGetProperty(
        JsonElement source,
        string propertyName,
        out JsonElement value)
    {
        if (source.ValueKind == JsonValueKind.Object)
        {
            if (source.TryGetProperty(propertyName, out value))
            {
                return true;
            }

            foreach (var property in source.EnumerateObject())
            {
                if (string.Equals(
                        property.Name,
                        propertyName,
                        StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    return true;
                }
            }
        }

        value = default;
        return false;
    }

    private static int GetLevel(
        MobCatalogEntry? mob,
        double inGameHitPointsMax)
    {
        if (mob is null
            || mob.HitPointsMax <= 0
            || inGameHitPointsMax <= 0)
        {
            return -1;
        }

        var hitPointsPercent =
            100 / mob.HitPointsMax * inGameHitPointsMax;
        return hitPointsPercent switch
        {
            < LevelZeroUpperHpPercent => 0,
            < LevelOneUpperHpPercent => 1,
            < LevelTwoUpperHpPercent => 2,
            < LevelThreeUpperHpPercent => 3,
            <= LevelFourUpperHpPercent => 4,
            _ => -1
        };
    }

    private static bool IsReliableRandomDungeonTierMob(
        MobCatalogEntry? mob)
    {
        if (mob is null
            || mob.Tier is < 1 or > 8
            || string.IsNullOrWhiteSpace(mob.UniqueName))
        {
            return false;
        }

        var uniqueName = mob.UniqueName.ToUpperInvariant();
        return uniqueName.Contains("_MOB_RD_")
               && !uniqueName.Contains("_BOSS")
               && !uniqueName.Contains("_MINIBOSS")
               && !uniqueName.Contains("_SUMMON")
               && !uniqueName.Contains("_UNATTACKABLE")
               && !uniqueName.Contains("_TRAP");
    }

    private static bool TryTranslate(
        string key,
        Func<string, string> translate,
        out string localizedName)
    {
        localizedName = string.Empty;
        if (string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        var translatedName = translate(key);
        if (string.Equals(
                translatedName,
                key,
                StringComparison.Ordinal))
        {
            return false;
        }

        localizedName = translatedName;
        return true;
    }

    private static IReadOnlyDictionary<MobVisualIdentity, string>
        BuildNameLocatagByVisualIdentity(
            IEnumerable<MobCatalogEntry> entries)
    {
        return entries
            .Where(entry =>
                !string.IsNullOrWhiteSpace(entry.NameLocatag))
            .GroupBy(GetVisualIdentity)
            .Select(group => new
            {
                VisualIdentity = group.Key,
                NameLocatags = group
                    .Select(entry => entry.NameLocatag)
                    .Where(name => !string.IsNullOrWhiteSpace(name))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray()
            })
            .Where(group =>
                !group.VisualIdentity.IsEmpty
                && group.NameLocatags.Length == 1)
            .ToDictionary(
                group => group.VisualIdentity,
                group => group.NameLocatags[0]);
    }

    private static MobVisualIdentity GetVisualIdentity(
        MobCatalogEntry entry)
    {
        return new MobVisualIdentity(
            NormalizeVisualIdentityValue(entry.Faction),
            NormalizeVisualIdentityValue(entry.Avatar));
    }

    private static string NormalizeVisualIdentityValue(string? value)
    {
        return string.IsNullOrWhiteSpace(value)
            ? string.Empty
            : value.ToUpperInvariant();
    }

    private readonly record struct MobVisualIdentity(
        string Faction,
        string Avatar)
    {
        public bool IsEmpty =>
            string.IsNullOrWhiteSpace(Faction)
            || string.IsNullOrWhiteSpace(Avatar);
    }

    private sealed record MobCacheSource
    {
        [JsonPropertyName("@uniquename")]
        public string UniqueName { get; init; } = string.Empty;

        [JsonPropertyName("@tier")]
        public short Tier { get; init; }

        [JsonPropertyName("@hitpointsmax")]
        public double HitPointsMax { get; init; }

        [JsonPropertyName("@namelocatag")]
        public string NameLocatag { get; init; } = string.Empty;

        [JsonPropertyName("@avatar")]
        public string Avatar { get; init; } = string.Empty;

        [JsonPropertyName("@faction")]
        public string Faction { get; init; } = string.Empty;
    }
}
