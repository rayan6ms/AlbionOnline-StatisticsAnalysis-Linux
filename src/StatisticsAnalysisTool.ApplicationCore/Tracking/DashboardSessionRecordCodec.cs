using System.Text.Json;
using System.Text.Json.Serialization;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public sealed record DashboardSessionRecord
{
    public Guid Id { get; init; }
    public DateTime StartedAtUtc { get; init; }
    public DateTime? EndedAtUtc { get; init; }
    public string CharacterName { get; init; } = string.Empty;
    public AlbionServerLocation ServerLocation { get; init; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? AdditionalProperties { get; init; }

    public CharacterTrackingSession ToSession() => new(Id, StartedAtUtc, CharacterName, ServerLocation, EndedAtUtc);
    public static DashboardSessionRecord FromSession(CharacterTrackingSession session) => new()
    {
        Id = session.Id, StartedAtUtc = session.StartedAtUtc, EndedAtUtc = session.EndedAtUtc,
        CharacterName = session.CharacterName, ServerLocation = session.Server
    };
}

public sealed record DashboardCombatPlayerRecord
{
    public string Name { get; init; } = string.Empty;
    public IReadOnlyList<int> EquipmentItemIndexes { get; init; } = [];
    public double EstimatedEquipmentValue { get; init; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? AdditionalProperties { get; init; }
}

// Windows serializes these enums as numbers. Keep wire numbers verbatim here;
// loading historical entries does not reinterpret current game classifications.
public sealed record DashboardStatisticEntry
{
    public Guid SessionId { get; init; }
    public DateTime OccurredAtUtc { get; init; }
    public int ValueType { get; init; }
    public double Value { get; init; }
    public int MapType { get; init; }
    public int DungeonMode { get; init; }
    public int ClusterMode { get; init; }
    public int CityFaction { get; init; }
    public int ItemIndex { get; init; }
    public int ItemQuantity { get; init; }
    public string LootAreaIndex { get; init; } = string.Empty;
    public int LootAreaClusterType { get; init; }
    public DateTime LootAreaEnteredAtUtc { get; init; }
    public int TreasureRarity { get; init; }
    public int ItemQuality { get; init; } = -1;
    public string CombatAreaIndex { get; init; } = string.Empty;
    public int CombatAreaClusterType { get; init; }
    public string CombatOpponentName { get; init; } = string.Empty;
    public double CombatLootValue { get; init; }
    public DashboardCombatPlayerRecord? CombatKiller { get; init; }
    public DashboardCombatPlayerRecord? CombatVictim { get; init; }
    public string MobUniqueName { get; init; } = string.Empty;
    [JsonExtensionData] public Dictionary<string, JsonElement>? AdditionalProperties { get; init; }
}

public sealed record DashboardSessionRecordFile
{
    public DashboardSessionRecord Session { get; init; } = new();
    public IReadOnlyList<DashboardStatisticEntry> Entries { get; init; } = [];
    [JsonExtensionData] public Dictionary<string, JsonElement>? AdditionalProperties { get; init; }
}

public static class DashboardSessionRecordCodec
{
    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
    };

    public static bool IsValidIdentity(Guid id, DateTime start, AlbionServerLocation server)
        => id != Guid.Empty && start != default
           && server is AlbionServerLocation.America or AlbionServerLocation.Asia or AlbionServerLocation.Europe;

    public static bool IsValid(DashboardSessionRecordFile? file)
        => file?.Session is { } session && IsValidIdentity(session.Id, session.StartedAtUtc, session.ServerLocation)
           && file.Entries is not null && file.Entries.All(x => x is not null && x.SessionId == session.Id);

    public static string GetFileName(Guid id, DateTime start) => $"statistics-{id:N}-{start:yyyyMMdd-HHmmss}.json";

    public static DashboardSessionRecordFile Deserialize(string json)
    {
        var file = JsonSerializer.Deserialize<DashboardSessionRecordFile>(json, JsonOptions);
        if (!IsValid(file)) throw new JsonException("Invalid Dashboard session or entry ownership.");
        return file!;
    }

    public static string Serialize(DashboardSessionRecordFile file)
    {
        if (!IsValid(file)) throw new JsonException("Invalid Dashboard session or entry ownership.");
        return JsonSerializer.Serialize(file with { Entries = file.Entries.OrderBy(x => x.OccurredAtUtc).ToArray() }, JsonOptions);
    }

    public static DashboardSessionRecordFile Clone(DashboardSessionRecordFile file) => Deserialize(Serialize(file));
    // Cloning an in-memory index must preserve insertion order. File encoding
    // sorts timestamps separately; late entries must not move across lineage.
    internal static DashboardSessionRecordFile CloneInMemory(DashboardSessionRecordFile file)
    {
        var entries = new DashboardStatisticEntry[file.Entries.Count];
        for (var i = 0; i < entries.Length; i++)
        {
            var e = file.Entries[i];
            entries[i] = e.AdditionalProperties is null
                         && e.CombatKiller is null
                         && e.CombatVictim is null
                ? e
                : e with
                {
                    CombatKiller = ClonePlayer(e.CombatKiller),
                    CombatVictim = ClonePlayer(e.CombatVictim),
                    AdditionalProperties = CloneExtensionData(e.AdditionalProperties)
                };
        }

        return file with
        {
            Session = file.Session.AdditionalProperties is null
                ? file.Session
                : file.Session with { AdditionalProperties = CloneExtensionData(file.Session.AdditionalProperties) },
            Entries = entries,
            AdditionalProperties = CloneExtensionData(file.AdditionalProperties)
        };
    }

    private static DashboardCombatPlayerRecord? ClonePlayer(DashboardCombatPlayerRecord? player)
    {
        if (player is null)
        {
            return null;
        }

        return player with
        {
            EquipmentItemIndexes = player.EquipmentItemIndexes.Count == 0
                ? []
                : player.EquipmentItemIndexes.ToArray(),
            AdditionalProperties = CloneExtensionData(player.AdditionalProperties)
        };
    }

    private static Dictionary<string, JsonElement>? CloneExtensionData(Dictionary<string, JsonElement>? data)
    {
        if (data is null)
        {
            return null;
        }

        var copy = new Dictionary<string, JsonElement>(data.Count, data.Comparer);
        foreach (var pair in data)
        {
            copy[pair.Key] = pair.Value.Clone();
        }

        return copy;
    }

    public static int ValueTypeFor(TrackingSessionValueKind kind) => kind switch
    {
        TrackingSessionValueKind.Fame => 0,
        TrackingSessionValueKind.ReSpec => 1,
        TrackingSessionValueKind.Silver => 2,
        TrackingSessionValueKind.FactionFame => 3,
        TrackingSessionValueKind.FactionPoints => 4,
        TrackingSessionValueKind.Might => 5,
        TrackingSessionValueKind.Favor => 6,
        TrackingSessionValueKind.PaidSilverForReSpec => 8,
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
}
