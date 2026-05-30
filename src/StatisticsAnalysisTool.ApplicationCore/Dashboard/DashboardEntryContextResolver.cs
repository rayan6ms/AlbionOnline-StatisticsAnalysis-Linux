using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Dashboard;

public sealed record DashboardLocationEvidence(int MapType, int ClusterMode,
    int? ActiveRandomDungeonMode = null, int? DetectedRandomDungeonMode = null);

/// <summary>Caller supplies audited evidence frozen for this event, never latest snapshot context.</summary>
public sealed class DashboardEntryContextResolver(Func<TrackingSessionEvent, DashboardLocationEvidence?> location)
{
    private readonly Func<TrackingSessionEvent, DashboardLocationEvidence?> _location = location ?? throw new ArgumentNullException(nameof(location));
    public DashboardStatisticContext? Resolve(TrackingSessionEvent value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Kind != TrackingSessionEventKind.ValueGained || value.ReceivedAtUtc is null) return null;
        var evidence = _location(value);
        if (evidence is null || evidence.MapType is < 0 or > 12 || evidence.ClusterMode is < 0 or > 7) return null;
        if (evidence.MapType == 1 && evidence.ActiveRandomDungeonMode is not (1 or 2 or 3)
            && evidence.DetectedRandomDungeonMode is null) return null;
        if (value.ValueKind is TrackingSessionValueKind.FactionFame or TrackingSessionValueKind.FactionPoints
            && value.CityFaction is null or < 0 or > 6) return null;
        return new(evidence.MapType, ResolveDungeonMode(evidence.MapType,
            () => evidence.ActiveRandomDungeonMode ?? 0, () => evidence.DetectedRandomDungeonMode ?? 0),
            evidence.ClusterMode, value.ValueKind is TrackingSessionValueKind.FactionFame or TrackingSessionValueKind.FactionPoints
                ? value.CityFaction!.Value : 0);
    }

    public static int ResolveDungeonMode(int mapType, Func<int> activeRandomMode, Func<int> detectedRandomMode)
    {
        if (mapType != 1) return mapType switch { 2 => 4, 3 => 5, 6 => 6, 8 => 7, 9 => 8, 10 => 9, 11 => 10, _ => 0 };
        var active = activeRandomMode();
        if (active is 1 or 2 or 3) return active;
        var detected = detectedRandomMode();
        return detected is 1 or 2 or 3 ? detected : 0;
    }
}
