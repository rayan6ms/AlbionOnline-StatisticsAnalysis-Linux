using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

// Numeric values are pinned against the actual current Windows MapType enum.
public enum GatheringMapType { Unknown, RandomDungeon, HellGate, CorruptedDungeon, Island, Hideout,
    Expedition, Arena, Mists, MistsDungeon, AbyssalDepths, DragonArea, StaticDungeon }

public static class GatheringLocationClassifier
{
    private static readonly (string Token, GatheringMapType Type)[] SpecialMaps =
    [
        ("HELLCLUSTER", GatheringMapType.HellGate), ("RANDOMDUNGEON", GatheringMapType.RandomDungeon),
        ("CORRUPTEDDUNGEON", GatheringMapType.CorruptedDungeon), ("ISLAND", GatheringMapType.Island),
        ("HIDEOUT", GatheringMapType.Hideout), ("EXPEDITION", GatheringMapType.Expedition),
        ("ARENA", GatheringMapType.Arena), ("MISTSDUNGEON", GatheringMapType.MistsDungeon),
        ("MISTS", GatheringMapType.Mists), ("HELLDUNGEON", GatheringMapType.AbyssalDepths),
        ("DRAGONAREA", GatheringMapType.DragonArea)
    ];
    public static GatheringMapType ClassifyMap(string? index, string? catalogType)
        => ClassifyMap(index, catalogType, CultureInfo.CurrentCulture);

    public static GatheringMapType ClassifyMap(string? index, string? catalogType, CultureInfo culture)
    {
        if (string.IsNullOrWhiteSpace(index)) return GatheringMapType.Unknown;
        var upper = index.ToUpper(culture);
        foreach (var (token, type) in SpecialMaps) if (upper.Contains(token)) return type;
        return JoinClusterResolver.IsStaticDungeon(index, catalogType) ? GatheringMapType.StaticDungeon : GatheringMapType.Unknown;
    }

    public static GatheringMapType? Resolve(TrackingGatheringLocation? location, Func<string, string?> catalogType)
    {
        if (location?.JoinedMapIndexes is null) return null;
        var type = ClassifyMap(location.ChangeClusterMapIndex, location.ChangeClusterMapIndex is { } change ? catalogType(change) : null);
        var proven = !location.LostEarlierJoinContext;
        foreach (var index in location.JoinedMapIndexes)
        {
            var next = ClassifyMap(index, catalogType(index));
            if (next != GatheringMapType.Unknown) { type = next; proven = true; }
        }
        return proven ? type : null;
    }
}

/// <summary>Exact Windows GatheredDto fields; runtime grouping proof is stored separately.</summary>
public sealed record GatheringSessionRow
{
    public long Timestamp { get; init; }
    public Guid SessionId { get; init; }
    public string CharacterName { get; init; } = string.Empty;
    public long ObjectId { get; init; } // Windows mapper deliberately leaves this at zero.
    public string? UniqueItemName { get; init; }
    public int GainedStandardAmount { get; init; }
    public int GainedBonusAmount { get; init; }
    public int GainedPremiumBonusAmount { get; init; }
    public int GainedFame { get; init; }
    public int MiningProcesses { get; init; }
    public string? ClusterIndex { get; init; }
    public GatheringMapType MapType { get; init; }
    public string? InstanceName { get; init; }
    public bool HasBeenFished { get; init; }
    public long EstimatedMarketValueInternal { get; init; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? AdditionalProperties { get; init; }
}

public sealed record GatheringRowProof(Guid RowId, long? ObjectId, bool IsClosed,
    DateTimeOffset? CaptureStartedAt, long ResourceBoundarySequence);
public sealed record GatheringOwnedRow(GatheringSessionRow Row, GatheringRowProof Proof);
public sealed record GatheringItemContext(string UniqueName, int GainedFame);

public static class GatheringSessionRecordCodec
{
    public static JsonSerializerOptions JsonOptions { get; } = new()
    { NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals };
    public static string Serialize(IReadOnlyList<GatheringSessionRow> rows)
    {
        Validate(rows);
        return JsonSerializer.Serialize(rows, JsonOptions);
    }
    public static GatheringSessionRow[] Deserialize(string json)
    {
        var rows = JsonSerializer.Deserialize<GatheringSessionRow[]>(json, JsonOptions) ?? throw new JsonException("Missing Gathering rows.");
        Validate(rows); return rows;
    }
    public static void Validate(IReadOnlyList<GatheringSessionRow>? rows)
    {
        if (rows is null || rows.Any(x => x is null || x.Timestamp < 0 || x.Timestamp > DateTime.MaxValue.Ticks))
            throw new JsonException("Invalid Gathering row timestamp.");
    }
    public static GatheringSessionRow Clone(GatheringSessionRow row) => row with
    { AdditionalProperties = row.AdditionalProperties?.ToDictionary(x => x.Key, x => x.Value.Clone()) };
}
