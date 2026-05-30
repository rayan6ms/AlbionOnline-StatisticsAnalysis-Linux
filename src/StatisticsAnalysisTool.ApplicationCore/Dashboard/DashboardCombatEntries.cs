using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Dashboard;

public sealed record DashboardPendingCombatKill(long VictimObjectId, string VictimName,
    DashboardCombatPlayerRecord Killer, DashboardCombatPlayerRecord Victim, DateTime OccurredAtUtc);

/// <summary>Pure pending-state transition. The caller freezes equipment/prices before Track.</summary>
public static class DashboardCombatEntries
{
    public static IReadOnlyList<DashboardPendingCombatKill> Track(IReadOnlyList<DashboardPendingCombatKill> pending, DashboardPendingCombatKill next)
        => pending.Where(x => !DashboardCombatRules.IsExpired(x.OccurredAtUtc, next.OccurredAtUtc)
            && !DashboardCombatRules.Matches(x.VictimObjectId, x.VictimName, next.VictimObjectId, next.VictimName)).Append(next).ToArray();
    public static (IReadOnlyList<DashboardPendingCombatKill> Remaining, DashboardPendingCombatKill? Taken) Take(
        IReadOnlyList<DashboardPendingCombatKill> pending, long victimId, string victimName, DateTime nowUtc)
    {
        var rows = pending.Where(x => !DashboardCombatRules.IsExpired(x.OccurredAtUtc, nowUtc)).ToList();
        var index = rows.FindLastIndex(x => DashboardCombatRules.Matches(x.VictimObjectId, x.VictimName, victimId, victimName));
        if (index < 0) return (rows, null);
        var result = rows[index]; rows.RemoveAt(index); return (rows, result);
    }
    // WPF sums long integer averages with checked Enumerable.Sum; missing items count as zero.
    public static DashboardCombatPlayerRecord Snapshot(string? name, IReadOnlyList<int>? equipment, Func<int, long> average)
    {
        var ids = equipment?.Where(x => x > 0).ToArray() ?? [];
        return new() { Name = name ?? string.Empty, EquipmentItemIndexes = Array.AsReadOnly(ids),
            EstimatedEquipmentValue = ids.Sum(x => Math.Max(average(x), 0L)) };
    }
    public static int LootTarget(IReadOnlyList<DashboardStatisticEntry> rows, Guid session, string name, double value, DateTime earliestUtc)
    {
        if (!DashboardCombatRules.CanAssociateLoot(session, name, value)) return -1;
        return rows.Select((row, index) => (row, index)).Where(x => DashboardCombatRules.IsLootTarget(x.row.SessionId, x.row.ValueType,
            x.row.OccurredAtUtc, x.row.CombatOpponentName, session, name, earliestUtc))
            .OrderByDescending(x => x.row.OccurredAtUtc).Select(x => x.index).DefaultIfEmpty(-1).First();
    }
    public static bool AddLoot(List<DashboardStatisticEntry> rows, Guid session, string name, double value, DateTime nowUtc)
    {
        var index = LootTarget(rows, session, name, value, nowUtc.AddMinutes(-30));
        if (index < 0) return false;
        rows[index] = rows[index] with { CombatLootValue = rows[index].CombatLootValue + value }; return true;
    }
}

// A side-effect-free provider must certify current WPF pending selection and
// last-known/local equipment plus integer prices for this exact event.
// Empty snapshots prove no known equipment. Null means missing evidence.
public sealed record DashboardCombatParticipantsEvidence(DashboardCombatPlayerRecord Killer, DashboardCombatPlayerRecord Victim);

public sealed class DashboardCombatEntryProvider(
    Func<TrackingSessionEvent, DashboardStatisticContext, DashboardLootAreaEvidence?> area,
    Func<TrackingSessionEvent, int, DashboardCombatParticipantsEvidence?> participants)
{
    public IReadOnlyList<DashboardStatisticEntry>? Resolve(TrackingSessionEvent value, DashboardStatisticContext context)
    {
        var raw = value.DashboardCombat;
        if (raw is null || value.ReceivedAtUtc is null || value.ValueKind is not null || value.Value != 0
            || value.DashboardLoot is not null || value.DashboardEconomy is not null || value.DashboardMobs is not null || value.Player is null) return null;
        // KilledPlayer is candidate evidence, never itself a statistic. Current
        // pending selection must be certified by the result's provider.
        if (raw.EventCode == (int)EventCodes.KilledPlayer) return [];
        if (raw.EventCode != (int)EventCodes.Died && raw.EventCode != (int)EventCodes.KnockedDown) return null;
        var type = DashboardCombatRules.ResultType(raw.VictimObjectId, raw.VictimName, raw.KillerObjectId, raw.KillerName,
            raw.IsLethal, value.Player.ObjectId, value.Player.CharacterName);
        if (type < 0) return [];
        var evidence = participants(value, type); var location = area(value, context);
        if (evidence?.Killer?.EquipmentItemIndexes is null || evidence.Victim?.EquipmentItemIndexes is null || location is null) return null;
        return [new DashboardStatisticEntry
        {
            OccurredAtUtc = value.ReceivedAtUtc.Value.UtcDateTime, ValueType = type, Value = 1,
            MapType = context.MapType, DungeonMode = context.DungeonMode, ClusterMode = context.ClusterMode, CityFaction = 0,
            CombatAreaIndex = location.Index, CombatAreaClusterType = context.MapType == 3 ? 8 : location.ClusterType,
            CombatOpponentName = type is 18 or 21 ? raw.VictimName : raw.KillerName,
            CombatKiller = evidence.Killer with { EquipmentItemIndexes = Array.AsReadOnly(evidence.Killer.EquipmentItemIndexes.ToArray()) },
            CombatVictim = evidence.Victim with { EquipmentItemIndexes = Array.AsReadOnly(evidence.Victim.EquipmentItemIndexes.ToArray()) }
        }];
    }
}
