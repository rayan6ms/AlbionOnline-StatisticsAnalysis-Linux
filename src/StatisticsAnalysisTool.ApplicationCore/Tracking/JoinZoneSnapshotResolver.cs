using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

/// <summary>Resolves helper-retained Join parents at the unprivileged catalog boundary.</summary>
public static class JoinZoneSnapshotResolver
{
    public static TrackingZoneIdentity? ResolveZone(
        TrackingZoneIdentity? zone, WorldCatalog catalog)
    {
        if (zone?.JoinParentClusters is not { } parents)
        {
            return zone;
        }

        var isStatic = catalog.TryGet(zone.MapIndex, out var entry)
            && entry!.Index == zone.MapIndex
            && JoinClusterResolver.IsStaticDungeon(zone.MapIndex, entry.Type);
        var source = JoinClusterResolver.ResolveSourceClusterIndex(
            parents.Primary, parents.Secondary, isStatic);
        return source == zone.SourceClusterIndex
            ? zone : zone with { SourceClusterIndex = source };
    }

    public static TrackingPacketSnapshot Resolve(
        TrackingPacketSnapshot snapshot, WorldCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(catalog);
        if (catalog.Count == 0) return snapshot;
        var resolved = new Dictionary<TrackingZoneIdentity, TrackingZoneIdentity>();
        TrackingZoneIdentity? Zone(TrackingZoneIdentity? zone)
        {
            if (zone is null) return null;
            if (!resolved.TryGetValue(zone, out var value))
            {
                value = ResolveZone(zone, catalog)!;
                resolved.Add(zone, value);
            }
            return value;
        }

        return snapshot with
        {
            CurrentZone = Zone(snapshot.CurrentZone),
            LatestZoneTransition = snapshot.LatestZoneTransition is { } transition
                ? transition with { Zone = Zone(transition.Zone) } : null,
            SessionEvents = ResolveEvents(snapshot.SessionEvents, value => value.Zone,
                (value, zone) => value with { Zone = zone }, Zone),
            GatheringEvents = ResolveEvents(snapshot.GatheringEvents, value => value.Zone,
                (value, zone) => value with { Zone = zone }, Zone),
            CombatLifecycleEvents = ResolveEvents(snapshot.CombatLifecycleEvents, value => value.Zone,
                (value, zone) => value with { Zone = zone }, Zone),
            DungeonEvents = ResolveEvents(snapshot.DungeonEvents, value => value.Zone,
                (value, zone) => value with { Zone = zone }, Zone),
            LoggingEvents = ResolveEvents(snapshot.LoggingEvents, value => value.Zone,
                (value, zone) => value with { Zone = zone }, Zone),
            MarketEvents = ResolveEvents(snapshot.MarketEvents, value => value.Zone,
                (value, zone) => value with { Zone = zone, ClusterIndex = zone!.SourceClusterIndex }, Zone),
            BuildingTradeEvents = ResolveEvents(snapshot.BuildingTradeEvents, value => value.Zone,
                (value, zone) => value with { Zone = zone, ClusterIndex = zone!.SourceClusterIndex }, Zone),
            DamageMeterRecoveryCheckpoint = snapshot.DamageMeterRecoveryCheckpoint is { } checkpoint
                ? checkpoint with
                {
                    CurrentZone = Zone(checkpoint.CurrentZone),
                    AutomaticSnapshots = ResolveEvents(checkpoint.AutomaticSnapshots, value => value.Location,
                        (value, zone) => value with { Location = zone }, Zone)
                } : null
        };
    }

    private static IReadOnlyList<T> ResolveEvents<T>(IReadOnlyList<T> events,
        Func<T, TrackingZoneIdentity?> getZone,
        Func<T, TrackingZoneIdentity?, T> replaceZone,
        Func<TrackingZoneIdentity?, TrackingZoneIdentity?> resolve)
    {
        T[]? replacements = null;
        for (var index = 0; index < events.Count; index++)
        {
            var original = getZone(events[index]);
            var zone = resolve(original);
            if (!ReferenceEquals(zone, original))
            {
                replacements ??= events.ToArray();
                replacements[index] = replaceZone(events[index], zone);
            }
        }
        return replacements ?? events;
    }
}
