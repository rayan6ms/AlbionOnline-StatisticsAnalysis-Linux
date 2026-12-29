using StatisticsAnalysisTool.ApplicationCore.Dungeons;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.MapHistory;

public sealed record CurrentMapHistoryCaptureReplayResult(
    int ProcessedMapTransitionCount,
    bool HasSequenceGap,
    long? LastProcessedSequence);

public sealed class CurrentMapHistoryCaptureAdapter
{
    private readonly CurrentMapHistoryService _service;
    private readonly Func<string, CurrentWorldClusterMetadata?>? _resolveWorld;
    private readonly Func<TrackingZoneIdentity?, TrackingDashboardLocation?, CurrentDungeonMapType> _resolveMapType;
    private readonly Func<TrackingZoneIdentity?, Guid?>? _resolveMapGuid;
    private readonly Func<bool> _isTrackingAllowed;
    private readonly CurrentMapHistoryLocalization? _localization;
    private DateTimeOffset? _lastCaptureStartedAt;
    private long _lastProcessedSequence;
    private bool _hasSequenceGap;

    public CurrentMapHistoryCaptureAdapter(
        CurrentMapHistoryService service,
        Func<string, CurrentWorldClusterMetadata?>? resolveWorld = null,
        Func<TrackingZoneIdentity?, TrackingDashboardLocation?, CurrentDungeonMapType>? resolveMapType = null,
        Func<TrackingZoneIdentity?, Guid?>? resolveMapGuid = null,
        Func<bool>? isTrackingAllowed = null,
        CurrentMapHistoryLocalization? localization = null)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _resolveWorld = resolveWorld;
        _resolveMapType = resolveMapType ?? DefaultResolveMapType;
        _resolveMapGuid = resolveMapGuid;
        _isTrackingAllowed = isTrackingAllowed ?? (() => true);
        _localization = localization;
    }

    public long LastProcessedSequence => _lastProcessedSequence;
    public bool HasSequenceGap => _hasSequenceGap;

    public void Reset()
    {
        _lastCaptureStartedAt = null;
        _lastProcessedSequence = 0;
        _hasSequenceGap = false;
    }

    public CurrentMapHistoryCaptureReplayResult Apply(TrackingPacketSnapshot? snapshot)
    {
        if (snapshot is null)
        {
            return new CurrentMapHistoryCaptureReplayResult(
                0,
                _hasSequenceGap,
                _lastProcessedSequence == 0 ? null : _lastProcessedSequence);
        }

        if (_lastCaptureStartedAt != snapshot.CaptureStartedAt)
        {
            _lastCaptureStartedAt = snapshot.CaptureStartedAt;
            _lastProcessedSequence = 0;
            _hasSequenceGap = false;
        }

        var events = snapshot.SessionEvents ?? [];
        var latestSequence = snapshot.LatestSessionEventSequence ?? 0;

        if (events.Count == 0)
        {
            if (latestSequence > _lastProcessedSequence)
            {
                _hasSequenceGap = true;
                var processedLate = 0;
                if (snapshot.LatestZoneTransition is { } transition
                    && transition.Sequence > _lastProcessedSequence)
                {
                    ApplyTransition(transition.Zone, null, transition.ObservedAt.UtcDateTime);
                    processedLate = 1;
                }

                _lastProcessedSequence = latestSequence;
                return new CurrentMapHistoryCaptureReplayResult(
                    processedLate,
                    _hasSequenceGap,
                    _lastProcessedSequence == 0 ? null : _lastProcessedSequence);
            }

            return new CurrentMapHistoryCaptureReplayResult(
                0,
                _hasSequenceGap,
                _lastProcessedSequence == 0 ? null : _lastProcessedSequence);
        }

        if (events[0].Sequence > _lastProcessedSequence + 1)
        {
            _hasSequenceGap = true;
        }

        var processedTransitions = 0;
        foreach (var ev in events)
        {
            if (ev.Sequence <= _lastProcessedSequence)
            {
                continue;
            }

            if (ev.Kind == TrackingSessionEventKind.MapChanged && ev.Zone is not null)
            {
                var timestampUtc = (ev.ReceivedAtUtc ?? ev.ObservedAt).UtcDateTime;
                ApplyTransition(ev.Zone, ev.DashboardLocation, timestampUtc);
                processedTransitions++;
            }

            _lastProcessedSequence = ev.Sequence;
        }

        if (latestSequence > _lastProcessedSequence)
        {
            _hasSequenceGap = true;
            _lastProcessedSequence = latestSequence;
        }

        return new CurrentMapHistoryCaptureReplayResult(
            processedTransitions,
            _hasSequenceGap,
            _lastProcessedSequence == 0 ? null : _lastProcessedSequence);
    }

    private void ApplyTransition(
        TrackingZoneIdentity zone,
        TrackingDashboardLocation? location,
        DateTime observedUtc)
    {
        var mapType = _resolveMapType(zone, location);
        var mapGuid = _resolveMapGuid?.Invoke(zone) ?? TryExtractGuid(zone.MapIndex);

        if (location?.HasChangeCluster == true
            || !string.IsNullOrWhiteSpace(zone.InstanceName)
            || !string.IsNullOrWhiteSpace(zone.WorldMapDataType)
            || (!string.IsNullOrWhiteSpace(zone.MapIndex)
                && !string.Equals(zone.MapIndex, _service.CurrentCluster.Index, StringComparison.Ordinal)))
        {
            var changeIndex = location?.ChangeClusterMapIndex ?? zone.MapIndex;
            _service.ChangeClusterInformation(
                mapType,
                mapGuid,
                changeIndex,
                location?.InstanceName ?? zone.InstanceName,
                zone.WorldMapDataType,
                dungeonInformation: null,
                mainClusterIndex: zone.SourceClusterIndex,
                resolveWorld: _resolveWorld,
                localization: _localization,
                observedUtc: observedUtc);
        }

        _service.SetJoinClusterInformation(
            zone.MapIndex,
            zone.SourceClusterIndex,
            mapGuid,
            mapType,
            _isTrackingAllowed(),
            _resolveWorld,
            _localization,
            observedUtc);
    }

    private static CurrentDungeonMapType DefaultResolveMapType(
        TrackingZoneIdentity? zone,
        TrackingDashboardLocation? location)
    {
        var index = zone?.MapIndex ?? location?.Index ?? string.Empty;
        var mapTypeStr = zone?.WorldMapDataType ?? string.Empty;

        if (mapTypeStr.Contains("RANDOM_DUNGEON", StringComparison.OrdinalIgnoreCase)
            || index.Contains("RANDOMDUNGEON", StringComparison.OrdinalIgnoreCase))
        {
            return CurrentDungeonMapType.RandomDungeon;
        }

        if (mapTypeStr.Contains("CORRUPTED", StringComparison.OrdinalIgnoreCase))
        {
            return CurrentDungeonMapType.CorruptedDungeon;
        }

        if (mapTypeStr.Contains("MISTS", StringComparison.OrdinalIgnoreCase))
        {
            return CurrentDungeonMapType.Mists;
        }

        if (mapTypeStr.Contains("HELLGATE", StringComparison.OrdinalIgnoreCase))
        {
            return CurrentDungeonMapType.HellGate;
        }

        if (mapTypeStr.Contains("EXPEDITION", StringComparison.OrdinalIgnoreCase))
        {
            return CurrentDungeonMapType.Expedition;
        }

        if (mapTypeStr.Contains("ARENA", StringComparison.OrdinalIgnoreCase))
        {
            return CurrentDungeonMapType.Arena;
        }

        if (mapTypeStr.Contains("HIDEOUT", StringComparison.OrdinalIgnoreCase))
        {
            return CurrentDungeonMapType.Hideout;
        }

        if (mapTypeStr.Contains("ISLAND", StringComparison.OrdinalIgnoreCase))
        {
            return CurrentDungeonMapType.Island;
        }

        return CurrentDungeonMapType.Unknown;
    }

    private static Guid? TryExtractGuid(string? mapIndex)
    {
        if (string.IsNullOrWhiteSpace(mapIndex))
        {
            return null;
        }

        var parts = mapIndex.Split('@', StringSplitOptions.RemoveEmptyEntries);
        foreach (var part in parts)
        {
            if (Guid.TryParse(part, out var guid))
            {
                return guid;
            }
        }

        return null;
    }
}
