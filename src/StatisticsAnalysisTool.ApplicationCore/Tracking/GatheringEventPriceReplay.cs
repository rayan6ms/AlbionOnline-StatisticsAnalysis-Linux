using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

/// <summary>Explicit witnessed event-time price provider for current Gathering materialization and backfill.</summary>
public interface IGatheringEventPriceProvider
{
    AlbionServerLocation Server { get; }
    bool IsIncompleteFor(DateTimeOffset captureStartedAt, long captureSequence);
    long? ResolveForNewItem(DateTimeOffset captureStartedAt, long captureSequence, int itemIndex);
    long? ResolveForBackfill(DateTimeOffset captureStartedAt, long captureSequence, string uniqueItemName);
}

public sealed record GatheringPriceObservation(string UniqueName, TrackingItemQuality Quality,
    long MarketValueInternal, DateTimeOffset ObservedAt);
public sealed record GatheringPriceBaseline(AlbionServerLocation Server, DateTimeOffset CaptureStartedAt,
    IReadOnlyList<GatheringPriceObservation> Values);
public sealed record GatheringPriceCheckpoint
{
    public DateTimeOffset? CaptureStartedAt { get; init; }
    public long LastSequence { get; init; }
    public long LastCaptureSequence { get; init; }
    public bool IsIncomplete { get; init; }
    public IReadOnlyList<GatheringPriceObservation> Values { get; init; } = [];
    public DateTimeOffset? BaselineCaptureStartedAt { get; init; }
}

/// <summary>Candidate replay owned by the host transaction; never reads the desktop's latest price store.</summary>
internal sealed class GatheringEventPriceReplay
{
    private readonly Func<int, GatheringItemContext?> _item;
    private readonly AlbionServerLocation _server;
    private readonly TrackingEstimatedMarketValueEvent[] _events;
    private readonly long _latest;
    private readonly long _latestCapture;
    private readonly Dictionary<string, Dictionary<TrackingItemQuality, GatheringPriceObservation>> _values = new(StringComparer.Ordinal);
    private GatheringPriceCheckpoint _checkpoint;
    private int _position;

    internal GatheringEventPriceReplay(GatheringPriceCheckpoint checkpoint, GatheringSessionReplayCheckpoint prior,
        TrackingPacketSnapshot snapshot, AlbionServerLocation server, Func<int, GatheringItemContext?> item)
    {
        _checkpoint = checkpoint; _item = item; _server = server;
        foreach (var value in checkpoint.Values) Bucket(value.UniqueName).Add(value.Quality, value);
        if (snapshot.CaptureStartedAt is not { } capture || snapshot.LatestCaptureSequence is not { } order
            || prior.CaptureStartedAt > capture || prior.CaptureStartedAt == capture && prior.LastCaptureSequence > order)
        { _events = []; _latest = checkpoint.LastSequence; _latestCapture = checkpoint.LastCaptureSequence; return; }
        if (checkpoint.CaptureStartedAt != capture)
            _checkpoint = checkpoint with { CaptureStartedAt = capture, LastSequence = 0, LastCaptureSequence = 0,
                IsIncomplete = checkpoint.IsIncomplete || checkpoint.CaptureStartedAt is null
                    && (checkpoint.BaselineCaptureStartedAt is { } baseline ? baseline != capture : prior.LastCaptureSequence > 0) };
        _latest = snapshot.LatestEstimatedMarketValueEventSequence ?? 0;
        _latestCapture = order;
        if (_latest < _checkpoint.LastSequence)
        { _checkpoint = _checkpoint with { IsIncomplete = true }; _latest = _checkpoint.LastSequence; _events = []; return; }
        _events = snapshot.EstimatedMarketValueEvents.Where(x => x.Sequence > _checkpoint.LastSequence && x.Sequence <= _latest)
            .OrderBy(x => x.Sequence).ToArray();
    }

    internal void Advance(long captureOrder)
    {
        while (_position < _events.Length)
        {
            var value = _events[_position];
            if (value.CaptureSequence > captureOrder) break;
            _position++;
            var valid = value.Sequence == _checkpoint.LastSequence + 1 && value.CaptureSequence is > 0
                && value.CaptureSequence > _checkpoint.LastCaptureSequence && value.CaptureSequence <= _latestCapture
                && value.ItemIndex > 0 && value.MarketValueInternal > 0 && Enum.IsDefined(value.Quality)
                && AlbionServerDetectionStateMachine.IsKnown(value.Server);
            _checkpoint = _checkpoint with { LastSequence = value.Sequence,
                LastCaptureSequence = Math.Max(_checkpoint.LastCaptureSequence, Math.Clamp(value.CaptureSequence ?? 0, 0, _latestCapture)),
                IsIncomplete = _checkpoint.IsIncomplete || !valid };
            if (!valid || value.Server != _server) continue;
            var name = _item(value.ItemIndex)?.UniqueName;
            if (string.IsNullOrWhiteSpace(name)) { _checkpoint = _checkpoint with { IsIncomplete = true }; continue; }
            Bucket(name)[value.Quality] = new(name, value.Quality, value.MarketValueInternal, value.ObservedAt);
        }
        // A missing observation may belong before this row. Incomplete retained streams
        // cannot authorize a nearest-average calculation from only the surviving qualities.
        if (_position < _events.Length && _events[_position].Sequence != _checkpoint.LastSequence + 1
            || _position == _events.Length && _latest > _checkpoint.LastSequence)
            _checkpoint = _checkpoint with { IsIncomplete = true };
    }

    internal long? Resolve(string name)
    {
        if (_checkpoint.IsIncomplete) return null;
        if (!_values.TryGetValue(name, out var qualities)) return 0;
        return EstimatedMarketValueService.CalculateNearestToAverage(
            qualities.Values.Select(x => new EstimatedMarketValuePoint(
                x.ObservedAt.UtcDateTime, x.MarketValueInternal, x.Quality)))?.MarketValueInternal ?? 0;
    }

    internal GatheringPriceCheckpoint Finish()
    {
        Advance(long.MaxValue);
        return _checkpoint with { LastSequence = Math.Max(_checkpoint.LastSequence, _latest),
            Values = _values.Values.SelectMany(x => x.Values).ToArray() };
    }

    private Dictionary<TrackingItemQuality, GatheringPriceObservation> Bucket(string name)
    {
        if (!_values.TryGetValue(name, out var result)) _values.Add(name, result = []);
        return result;
    }
}
