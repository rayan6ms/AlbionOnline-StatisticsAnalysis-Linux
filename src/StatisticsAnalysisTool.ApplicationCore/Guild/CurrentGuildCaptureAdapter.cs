using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Guild;

public sealed record CurrentGuildCaptureReplayResult(
    int ProcessedEventCount,
    int AddedEntryCount,
    bool HasSequenceGap,
    long? LastProcessedSequence);

public sealed class CurrentGuildCaptureAdapter
{
    private readonly CurrentGuildService _service;
    private readonly Func<string?> _resolveGuildName;
    private readonly Func<bool> _isTrackingActive;
    private DateTimeOffset? _lastCaptureStartedAt;
    private long _lastProcessedSequence;
    private bool _hasSequenceGap;

    public CurrentGuildCaptureAdapter(
        CurrentGuildService service,
        Func<string?> resolveGuildName,
        Func<bool>? isTrackingActive = null)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _resolveGuildName = resolveGuildName ?? throw new ArgumentNullException(nameof(resolveGuildName));
        _isTrackingActive = isTrackingActive ?? (() => true);
    }

    public long LastProcessedSequence => _lastProcessedSequence;
    public bool HasSequenceGap => _hasSequenceGap;

    public void Reset()
    {
        _lastCaptureStartedAt = null;
        _lastProcessedSequence = 0;
        _hasSequenceGap = false;
    }

    public CurrentGuildCaptureReplayResult Apply(TrackingPacketSnapshot? snapshot)
    {
        if (snapshot is null)
        {
            return new CurrentGuildCaptureReplayResult(0, 0, _hasSequenceGap, _lastProcessedSequence == 0 ? null : _lastProcessedSequence);
        }

        if (_lastCaptureStartedAt != snapshot.CaptureStartedAt)
        {
            _lastCaptureStartedAt = snapshot.CaptureStartedAt;
            _lastProcessedSequence = 0;
            _hasSequenceGap = false;
        }

        var events = snapshot.GuildLogEvents ?? [];
        var latestSequence = snapshot.LatestGuildLogEventSequence ?? 0;

        if (events.Count == 0)
        {
            if (latestSequence > _lastProcessedSequence)
            {
                _hasSequenceGap = true;
                _lastProcessedSequence = latestSequence;
            }

            return new CurrentGuildCaptureReplayResult(0, 0, _hasSequenceGap, _lastProcessedSequence == 0 ? null : _lastProcessedSequence);
        }

        var earliestAvailable = events[0].Sequence;
        if (earliestAvailable > _lastProcessedSequence + 1)
        {
            _hasSequenceGap = true;
        }

        var processed = 0;
        var added = 0;

        foreach (var ev in events)
        {
            if (ev.Sequence <= _lastProcessedSequence)
            {
                continue;
            }

            switch (ev.Kind)
            {
                case TrackingGuildLogEventKind.AccountLogsRequest:
                    _service.SetTabId(ev.TabId);
                    break;

                case TrackingGuildLogEventKind.AccountLogsResponse:
                    added += _service.AddSiphonedEnergyEntries(
                        _resolveGuildName(),
                        ev.Usernames,
                        ev.QuantitiesInternal,
                        ev.Timestamps,
                        _isTrackingActive(),
                        isManualEntry: false,
                        observedUtc: ev.ReceivedAtUtc.UtcDateTime);
                    break;
            }

            _lastProcessedSequence = ev.Sequence;
            processed++;
        }

        if (latestSequence > _lastProcessedSequence)
        {
            _hasSequenceGap = true;
            _lastProcessedSequence = latestSequence;
        }

        return new CurrentGuildCaptureReplayResult(
            processed,
            added,
            _hasSequenceGap,
            _lastProcessedSequence == 0 ? null : _lastProcessedSequence);
    }
}
