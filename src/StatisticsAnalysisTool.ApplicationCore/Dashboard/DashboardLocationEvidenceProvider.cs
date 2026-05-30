using System.Globalization;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Dashboard;

/// <summary>Resolve only frozen raw context against one explicit current catalog/culture.</summary>
public sealed class DashboardLocationEvidenceProvider
{
    private readonly DashboardWorldCatalog _catalog;
    private readonly CultureInfo _culture;
    private readonly Func<string, string> _translate;
    private readonly Func<TrackingSessionEvent, int?>? _activeDungeonMode;

    // DashboardDungeonEvidenceProvider.ResolveMode supplies the isolated current
    // WPF run proof for the exact frozen input image. Other callbacks need the same provenance.
    // Null means unavailable. Explicit 0 proves Unknown/no active mode, including disabled tracking.
    public DashboardLocationEvidenceProvider(DashboardWorldCatalog catalog, CultureInfo culture,
        Func<string, string> translate, Func<TrackingSessionEvent, int?>? activeDungeonMode = null)
    {
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        ArgumentNullException.ThrowIfNull(culture);
        _culture = CultureInfo.ReadOnly((CultureInfo) culture.Clone());
        _translate = translate ?? throw new ArgumentNullException(nameof(translate));
        _activeDungeonMode = activeDungeonMode;
    }

    public DashboardLocationEvidence? Resolve(TrackingSessionEvent value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var location = value.DashboardLocation;
        if (location?.JoinedMapIndexes is null || location.JoinedMapIndexes.Count > 256
            || location.ClusterModeSource?.Parents is null) return null;
        int? map = location.HasChangeCluster && !location.LostEarlierJoinContext ? ChangeMapType(location.ChangeClusterMapIndex) : null;
        foreach (var index in location.JoinedMapIndexes)
        {
            var next = (int) _catalog.MapType(index, _culture);
            if (next != 0) map = next;
        }
        if (map is null) return null;
        var priorJoin = location.ClusterModeSource;
        var clusterSource = JoinSource(priorJoin);
        var cluster = DashboardWorldRules.ClusterMode(_catalog.WorldType(priorJoin.Index)
            ?? _catalog.WorldType(clusterSource) ?? string.Empty, _culture);
        if (map != 1) return new(map.Value, cluster);

        // A retained rich-event watermark supports exact replay; it is not proof that
        // the older Linux DungeonSessionService implements the current active-run rules.
        if (value.AfterDungeonEventSequence is null or < 0) return null;
        var active = _activeDungeonMode?.Invoke(value);
        if (active is null or < 0 or > 11) return null;
        if (active is 1 or 2 or 3) return new(map.Value, cluster, active);
        if (location.Index is null && !location.HasChangeCluster) return null;
        var source = location.SourceFromJoin ? clusterSource : ChangeSource(location.ChangeClusterMapIndex);
        var detected = DashboardWorldRules.DungeonMode(source, location.Index, _catalog.Find(location.Index)?.UniqueName,
            _catalog.UniqueNameOrDefault(location.Index, _culture, _translate) ?? location.InstanceName ?? string.Empty);
        return new(map.Value, cluster, active, detected);
    }

    private int ChangeMapType(string? raw)
        => raw?.Contains('@') == true && raw.Split('@', StringSplitOptions.RemoveEmptyEntries).Length > 1
            ? (int) _catalog.MapType(raw, _culture) : 0;

    public DashboardLootAreaEvidence? ResolveLootArea(TrackingSessionEvent value, DashboardStatisticContext context)
    {
        var location = value.DashboardLocation;
        if (location is null || location.LostEarlierJoinContext
            || location.SourceFromJoin && location.ClusterModeSource?.Parents is null) return null;
        var source = location.SourceFromJoin ? JoinSource(location.ClusterModeSource) : ChangeSource(location.ChangeClusterMapIndex);
        var index = DashboardLootRules.AreaIndex(context.MapType, context.DungeonMode, location.Index, source);
        return new(index, string.IsNullOrWhiteSpace(index) ? 0 : _catalog.ClusterType(index), location.EnteredAtUtc?.UtcDateTime);
    }

    private string? ChangeSource(string? raw)
    {
        if (ChangeMapType(raw) != (int) GatheringMapType.Hideout) return null;
        var parts = raw!.Split('@', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 3 ? parts[1] : null;
    }

    private string? JoinSource(TrackingDashboardClusterSource join)
    {
        var source = JoinClusterResolver.ResolveSourceClusterIndex(join.Parents.Primary, join.Parents.Secondary,
            _catalog.MapType(join.JoinMapIndex, _culture) == GatheringMapType.StaticDungeon);
        return string.IsNullOrWhiteSpace(source) ? join.Index : source;
    }
}
