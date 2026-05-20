using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public enum DashboardSessionMetric
{
    Fame,
    Silver,
    ReSpec,
    Might,
    Favor,
    PaidSilverForReSpec
}

public sealed class DashboardSessionService
{
    private readonly object _sync = new();
    private readonly SessionCounter _fame = new();
    private readonly SessionCounter _silver = new();
    private readonly SessionCounter _reSpec = new();
    private readonly SessionCounter _might = new();
    private readonly SessionCounter _favor = new();
    private readonly SessionCounter _paidSilverForReSpec = new();
    private TrackingSessionSummary? _previous;
    private DateTimeOffset _startedAt;
    private DateTimeOffset? _captureStartedAt;
    private TrackingZoneIdentity? _currentZone;
    private long? _lastSessionEventSequence;
    private bool _wasReset;

    public DashboardSessionService(DateTimeOffset? startedAt = null)
    {
        _startedAt = startedAt ?? DateTimeOffset.UtcNow;
        Current = DashboardSessionSnapshot.Empty(_startedAt);
    }

    public DashboardSessionSnapshot Current { get; private set; }
    public bool ResetOnMapChange { get; set; }

    public DashboardSessionSnapshot RecordValue(
        DashboardSessionMetric metric,
        double value,
        DateTimeOffset? observedAt = null)
    {
        var now = observedAt ?? DateTimeOffset.UtcNow;

        lock (_sync)
        {
            CounterFor(metric).Add(value, now);
            return UpdateCurrent(now);
        }
    }

    public DashboardSessionSnapshot Apply(TrackingPacketSnapshot snapshot, DateTimeOffset? observedAt = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(snapshot.Session);

        var now = observedAt ?? DateTimeOffset.UtcNow;

        lock (_sync)
        {
            if (_captureStartedAt is { } previousCaptureStartedAt
                && snapshot.CaptureStartedAt is { } currentCaptureStartedAt
                && currentCaptureStartedAt != previousCaptureStartedAt)
            {
                ClearCounters();
                _previous = null;
                _lastSessionEventSequence = null;
                _currentZone = null;
                _startedAt = currentCaptureStartedAt <= now ? currentCaptureStartedAt : now;
                _wasReset = false;
            }

            if (_previous is null && !_wasReset && snapshot.CaptureStartedAt is { } captureStartedAt)
            {
                _startedAt = captureStartedAt <= now ? captureStartedAt : now;
            }

            _captureStartedAt = snapshot.CaptureStartedAt ?? _captureStartedAt;
            _currentZone = snapshot.CurrentZone
                           ?? snapshot.LatestZoneTransition?.Zone
                           ?? _currentZone;
            var summary = snapshot.Session;
            if (snapshot.LatestSessionEventSequence is { } latestSequence)
            {
                ApplyTimestampedEvents(snapshot, summary, latestSequence);
            }
            else
            {
                ApplyAggregateFallback(summary, snapshot.CreatedAt);
            }

            _previous = summary;

            return UpdateCurrent(now);
        }
    }

    public DashboardSessionSnapshot Refresh(DateTimeOffset? observedAt = null)
    {
        lock (_sync)
        {
            return UpdateCurrent(observedAt ?? DateTimeOffset.UtcNow);
        }
    }

    public DashboardSessionSnapshot Reset(DateTimeOffset? observedAt = null)
    {
        var now = observedAt ?? DateTimeOffset.UtcNow;

        lock (_sync)
        {
            ClearCounters();
            _startedAt = now;
            _wasReset = true;
            return UpdateCurrent(now);
        }
    }

    private void ClearCounters()
    {
        _fame.Clear();
        _silver.Clear();
        _reSpec.Clear();
        _might.Clear();
        _favor.Clear();
        _paidSilverForReSpec.Clear();
    }

    private void ApplyTimestampedEvents(
        TrackingPacketSnapshot snapshot,
        TrackingSessionSummary summary,
        long latestSequence)
    {
        if (_lastSessionEventSequence is null)
        {
            if (TryApplyLatestZoneTransition(snapshot, summary))
            {
                _lastSessionEventSequence = latestSequence;
                return;
            }

            var lastRetainedMapChange = ResetOnMapChange
                ? snapshot.SessionEvents.LastOrDefault(x =>
                    x.Kind == TrackingSessionEventKind.MapChanged)
                : null;
            if (lastRetainedMapChange is not null)
            {
                ClearCounters();
                _startedAt = lastRetainedMapChange.ObservedAt;
                _wasReset = true;
                _currentZone = snapshot.CurrentZone
                               ?? lastRetainedMapChange.Zone
                               ?? _currentZone;
                foreach (var sessionEvent in snapshot.SessionEvents.Where(x =>
                             x.Sequence > lastRetainedMapChange.Sequence))
                {
                    ApplyEvent(sessionEvent);
                }

                _lastSessionEventSequence = latestSequence;
                return;
            }

            SeedTotals(summary);
            foreach (var sessionEvent in snapshot.SessionEvents)
            {
                AddEventToWindow(sessionEvent);
            }

            _lastSessionEventSequence = latestSequence;
            return;
        }

        var newEvents = snapshot.SessionEvents
            .Where(x => x.Sequence > _lastSessionEventSequence.Value)
            .OrderBy(x => x.Sequence)
            .ToArray();
        var hasSequenceGap = latestSequence > _lastSessionEventSequence.Value
                             && (newEvents.Length == 0
                                 || newEvents[0].Sequence > _lastSessionEventSequence.Value + 1);

        if (hasSequenceGap)
        {
            if (TryApplyLatestZoneTransition(
                    snapshot,
                    summary,
                    _lastSessionEventSequence.Value))
            {
                _lastSessionEventSequence = latestSequence;
                return;
            }

            var lastRetainedMapChange = ResetOnMapChange
                ? snapshot.SessionEvents.LastOrDefault(x =>
                    x.Sequence > _lastSessionEventSequence.Value
                    && x.Kind == TrackingSessionEventKind.MapChanged)
                : null;
            if (lastRetainedMapChange is not null)
            {
                ClearCounters();
                _startedAt = lastRetainedMapChange.ObservedAt;
                _wasReset = true;
                _currentZone = snapshot.CurrentZone
                               ?? lastRetainedMapChange.Zone
                               ?? _currentZone;
                foreach (var sessionEvent in snapshot.SessionEvents.Where(
                             x => x.Sequence > lastRetainedMapChange.Sequence))
                {
                    ApplyEvent(sessionEvent);
                }
            }
            else
            {
                ReconcileTotals(summary);
                ClearRateWindows();
                foreach (var sessionEvent in snapshot.SessionEvents)
                {
                    AddEventToWindow(sessionEvent);
                }
            }
        }
        else
        {
            foreach (var sessionEvent in newEvents)
            {
                ApplyEvent(sessionEvent);
            }
        }

        _lastSessionEventSequence = latestSequence;
    }

    private void ApplyAggregateFallback(TrackingSessionSummary summary, DateTimeOffset observedAt)
    {
        _fame.Add(Delta(summary.FameGained, _previous?.FameGained), observedAt);
        _silver.Add(Delta(summary.SilverGained, _previous?.SilverGained), observedAt);
        _reSpec.Add(Delta(summary.ReSpecGained, _previous?.ReSpecGained), observedAt);
        _might.Add(Delta(summary.MightGained, _previous?.MightGained), observedAt);
        _favor.Add(Delta(summary.FavorGained, _previous?.FavorGained), observedAt);
        _paidSilverForReSpec.Add(
            Delta(
                summary.PaidSilverForReSpec,
                _previous?.PaidSilverForReSpec),
            observedAt);
    }

    private void ApplyEvent(TrackingSessionEvent sessionEvent)
    {
        if (sessionEvent.Kind == TrackingSessionEventKind.MapChanged)
        {
            if (ResetOnMapChange)
            {
                ClearCounters();
                _startedAt = sessionEvent.ObservedAt;
                _wasReset = true;
            }

            _currentZone = sessionEvent.Zone ?? _currentZone;
            return;
        }

        CounterFor(sessionEvent.ValueKind)?.Add(sessionEvent.Value, sessionEvent.ObservedAt);
    }

    private void AddEventToWindow(TrackingSessionEvent sessionEvent)
    {
        if (sessionEvent.Kind == TrackingSessionEventKind.ValueGained)
        {
            CounterFor(sessionEvent.ValueKind)?.AddToWindow(sessionEvent.Value, sessionEvent.ObservedAt);
        }
    }

    private SessionCounter? CounterFor(TrackingSessionValueKind? kind)
    {
        return kind switch
        {
            TrackingSessionValueKind.Fame => _fame,
            TrackingSessionValueKind.Silver => _silver,
            TrackingSessionValueKind.ReSpec => _reSpec,
            TrackingSessionValueKind.Might => _might,
            TrackingSessionValueKind.Favor => _favor,
            TrackingSessionValueKind.PaidSilverForReSpec => _paidSilverForReSpec,
            _ => null
        };
    }

    private SessionCounter CounterFor(DashboardSessionMetric metric)
    {
        return metric switch
        {
            DashboardSessionMetric.Fame => _fame,
            DashboardSessionMetric.Silver => _silver,
            DashboardSessionMetric.ReSpec => _reSpec,
            DashboardSessionMetric.Might => _might,
            DashboardSessionMetric.Favor => _favor,
            DashboardSessionMetric.PaidSilverForReSpec => _paidSilverForReSpec,
            _ => throw new ArgumentOutOfRangeException(nameof(metric), metric, null)
        };
    }

    private void SeedTotals(TrackingSessionSummary summary)
    {
        _fame.SetTotal(summary.FameGained);
        _silver.SetTotal(summary.SilverGained);
        _reSpec.SetTotal(summary.ReSpecGained);
        _might.SetTotal(summary.MightGained);
        _favor.SetTotal(summary.FavorGained);
        _paidSilverForReSpec.SetTotal(summary.PaidSilverForReSpec);
    }

    private bool TryApplyLatestZoneTransition(
        TrackingPacketSnapshot snapshot,
        TrackingSessionSummary summary,
        long? afterSequence = null)
    {
        var transition = snapshot.LatestZoneTransition;
        if (!ResetOnMapChange
            || transition?.Baseline is null
            || afterSequence is not null && transition.Sequence <= afterSequence)
        {
            return false;
        }

        ClearCounters();
        SeedTotalsAfterBaseline(summary, transition.Baseline);
        foreach (var sessionEvent in snapshot.SessionEvents.Where(x =>
                     x.Sequence > transition.Sequence))
        {
            AddEventToWindow(sessionEvent);
        }

        _startedAt = transition.ObservedAt;
        _wasReset = true;
        _currentZone = snapshot.CurrentZone
                       ?? transition.Zone
                       ?? _currentZone;
        return true;
    }

    private void SeedTotalsAfterBaseline(
        TrackingSessionSummary summary,
        TrackingSessionSummary baseline)
    {
        _fame.SetTotal(SinceBaseline(summary.FameGained, baseline.FameGained));
        _silver.SetTotal(SinceBaseline(summary.SilverGained, baseline.SilverGained));
        _reSpec.SetTotal(SinceBaseline(summary.ReSpecGained, baseline.ReSpecGained));
        _might.SetTotal(SinceBaseline(summary.MightGained, baseline.MightGained));
        _favor.SetTotal(SinceBaseline(summary.FavorGained, baseline.FavorGained));
        _paidSilverForReSpec.SetTotal(SinceBaseline(
            summary.PaidSilverForReSpec,
            baseline.PaidSilverForReSpec));
    }

    private void ReconcileTotals(TrackingSessionSummary summary)
    {
        _fame.AddToTotal(Delta(summary.FameGained, _previous?.FameGained));
        _silver.AddToTotal(Delta(summary.SilverGained, _previous?.SilverGained));
        _reSpec.AddToTotal(Delta(summary.ReSpecGained, _previous?.ReSpecGained));
        _might.AddToTotal(Delta(summary.MightGained, _previous?.MightGained));
        _favor.AddToTotal(Delta(summary.FavorGained, _previous?.FavorGained));
        _paidSilverForReSpec.AddToTotal(Delta(
            summary.PaidSilverForReSpec,
            _previous?.PaidSilverForReSpec));
    }

    private void ClearRateWindows()
    {
        _fame.ClearWindow();
        _silver.ClearWindow();
        _reSpec.ClearWindow();
        _might.ClearWindow();
        _favor.ClearWindow();
        _paidSilverForReSpec.ClearWindow();
    }

    private DashboardSessionSnapshot UpdateCurrent(DateTimeOffset now)
    {
        if (now < _startedAt)
        {
            now = _startedAt;
        }

        Current = new DashboardSessionSnapshot(
            _startedAt,
            now - _startedAt,
            _fame.Snapshot(now),
            _silver.Snapshot(now),
            _reSpec.Snapshot(now),
            _might.Snapshot(now),
            _favor.Snapshot(now),
            _paidSilverForReSpec.Snapshot(now))
        {
            CurrentZone = _currentZone
        };
        return Current;
    }

    private static double SinceBaseline(double current, double baseline)
    {
        return Math.Max(0, current - baseline);
    }

    private static double Delta(double current, double? previous)
    {
        if (previous is null)
        {
            return current;
        }

        // A lower cumulative value means the capture helper restarted. Treat the
        // new helper's value as a new contribution so the desktop session continues.
        return current >= previous.Value
            ? current - previous.Value
            : current;
    }

    private sealed class SessionCounter
    {
        private static readonly TimeSpan Window = TimeSpan.FromHours(1);
        private readonly Queue<Entry> _entries = new();
        private double _windowTotal;

        public double Total { get; private set; }

        public void Add(double value, DateTimeOffset observedAt)
        {
            AddToTotal(value);
            AddToWindow(value, observedAt);
        }

        public void AddToTotal(double value)
        {
            Total += value;
        }

        public void SetTotal(double value)
        {
            Total = value;
        }

        public void AddToWindow(double value, DateTimeOffset observedAt)
        {
            if (value == 0)
            {
                return;
            }

            _windowTotal += value;
            _entries.Enqueue(new Entry(observedAt, value));
            Purge(observedAt);
        }

        public void Clear()
        {
            _entries.Clear();
            _windowTotal = 0;
            Total = 0;
        }

        public void ClearWindow()
        {
            _entries.Clear();
            _windowTotal = 0;
        }

        public DashboardSessionValue Snapshot(DateTimeOffset now)
        {
            Purge(now);
            if (_entries.Count == 0)
            {
                return new DashboardSessionValue(Total, 0);
            }

            var seconds = Math.Clamp(
                (now - _entries.Peek().ObservedAt).TotalSeconds,
                1,
                Window.TotalSeconds);
            return new DashboardSessionValue(Total, _windowTotal * 3600d / seconds);
        }

        private void Purge(DateTimeOffset now)
        {
            var cutoff = now - Window;
            while (_entries.Count > 0 && _entries.Peek().ObservedAt < cutoff)
            {
                _windowTotal -= _entries.Dequeue().Value;
            }
        }

        private readonly record struct Entry(DateTimeOffset ObservedAt, double Value);
    }
}
