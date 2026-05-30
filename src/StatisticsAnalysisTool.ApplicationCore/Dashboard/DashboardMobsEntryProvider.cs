using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Dashboard;

/// <summary>The side-effect-free callback certifies complete current cache/local-entity/pending selection for this batch.</summary>
public sealed class DashboardMobsEntryProvider(Func<TrackingSessionEvent, IReadOnlyList<string>?> confirmedKills)
{
    // Null means missing proof; an empty list is a proven no-kill transition.
    public IReadOnlyList<string>? ResolveKills(TrackingSessionEvent value)
    {
        var batch = value.DashboardMobs;
        if (value.Kind != TrackingSessionEventKind.ValueGained || value.ReceivedAtUtc is null || value.ValueKind is not null || value.Value != 0 || value.DashboardLoot is not null
            || value.DashboardCombat is not null || value.DashboardEconomy is not null || batch is null || batch.HasIncompleteEvidence
            || batch.Observations is null || batch.Observations.Count == 0
            || batch.Observations.Count > TrackingDashboardMobs.MaximumObservations
            || batch.Observations.Any(x => x is null || x.ObjectId is null || !double.IsFinite(x.HealthChange) || !double.IsFinite(x.HitPointsMax))
            || batch.EventCode != (int)Network.EventCodes.HealthUpdate && batch.EventCode != (int)Network.EventCodes.HealthUpdates
                && batch.EventCode != (int)Network.EventCodes.NewMob) return null;
        if (batch.EventCode != (int)Network.EventCodes.HealthUpdates && batch.Observations.Count != 1) return null;
        if (batch.EventCode == (int)Network.EventCodes.NewMob
            ? batch.Observations.Any(x => x.HealthChange != 0 || x.CauserId != 0 || x.HasNewHealthValue)
            : batch.Observations.Any(x => x.HealthChange >= 0)) return null;
        var names = confirmedKills(value);
        return names is null || names.Count > batch.Observations.Count || names.Any(x => string.IsNullOrWhiteSpace(x)
            || string.Equals(x, "UNKNOWN_MOB", StringComparison.OrdinalIgnoreCase)) ? null : names.ToArray();
    }
    public static DashboardStatisticEntry Entry(string name, DateTime occurredAtUtc, DashboardStatisticContext context)
        => new() { OccurredAtUtc = occurredAtUtc, ValueType = 20, Value = 1, MapType = context.MapType,
            DungeonMode = context.DungeonMode, ClusterMode = context.ClusterMode, CityFaction = 0, MobUniqueName = name };
}
