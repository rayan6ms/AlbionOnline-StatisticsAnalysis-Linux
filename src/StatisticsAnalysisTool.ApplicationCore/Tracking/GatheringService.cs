using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public sealed record GatheringEntry(
    IReadOnlyList<GatheringRecordId> RecordIds,
    DateTimeOffset GatheredAt,
    long ObjectId,
    int ItemIndex,
    int StandardAmount,
    int CollectorBonusAmount,
    int PremiumBonusAmount,
    int MiningProcesses,
    int CurrentPossibleDegradationProcesses,
    string MapIndex,
    string SourceClusterIndex,
    bool HasBeenFished = false,
    long EstimatedMarketValueInternal = 0)
{
    public int TotalAmount =>
        StandardAmount + CollectorBonusAmount + PremiumBonusAmount;
    public long EstimatedMarketValue =>
        EstimatedMarketValueInternal / 10_000;
    public long TotalMarketValue =>
        TotalAmount * EstimatedMarketValue;
}

public sealed record GatheringSnapshot(IReadOnlyList<GatheringEntry> Entries)
{
    public static GatheringSnapshot Empty { get; } = new([]);

    public int StandardAmount => Entries.Sum(x => x.StandardAmount);
    public int CollectorBonusAmount => Entries.Sum(x => x.CollectorBonusAmount);
    public int PremiumBonusAmount => Entries.Sum(x => x.PremiumBonusAmount);
    public int TotalAmount => Entries.Sum(x => x.TotalAmount);
    public int MiningProcesses => Entries.Sum(x => x.MiningProcesses);
    public long TotalMarketValue => Entries.Sum(x => x.TotalMarketValue);
}

public sealed class GatheringService
{
    private readonly GatheringStore _store;
    private List<GatheringRecord> _records;
    private HashSet<GatheringRecordId> _recordIds;
    private readonly HashSet<GatheringRecordId> _seenEventIds;

    public GatheringService(GatheringStore store)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _records = _store.Load().ToList();
        _recordIds = _records.Select(x => x.Id).ToHashSet();
        _seenEventIds = _recordIds.ToHashSet();
    }

    private GatheringSnapshot? _cachedSnapshot;
    private (Guid? CharacterGuid, AlbionServerLocation Server)? _cachedSnapshotKey;

    public GatheringSnapshot Apply(
        TrackingPacketSnapshot snapshot,
        DateTimeOffset? now = null,
        bool acceptNewEvents = true,
        Func<int, long>? estimatedMarketValueResolver = null,
        GatheringAutoDelete autoDelete = GatheringAutoDelete.NeverDelete)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var captureStartedAt = snapshot.CaptureStartedAt;
        var player = snapshot.CurrentPlayer;
        var currentTime = now ?? DateTimeOffset.UtcNow;

        var hasNewCandidate = false;
        if (captureStartedAt is not null && snapshot.GatheringEvents is { Count: > 0 } gatheringEvents)
        {
            for (var i = 0; i < gatheringEvents.Count; i++)
            {
                var ge = gatheringEvents[i];
                var id = new GatheringRecordId(captureStartedAt.Value, ge.Sequence);
                if (!_seenEventIds.Contains(id))
                {
                    hasNewCandidate = true;
                    break;
                }
            }
        }

        if (!hasNewCandidate)
        {
            var cacheKey = (player?.CharacterGuid, player?.Server ?? AlbionServerLocation.Unknown);
            if (_cachedSnapshot is not null && _cachedSnapshotKey == cacheKey)
            {
                return _cachedSnapshot;
            }

            _cachedSnapshot = CreateSnapshot(player);
            _cachedSnapshotKey = cacheKey;
            return _cachedSnapshot;
        }

        var next = _records.ToList();
        var nextIds = _recordIds.ToHashSet();
        var pendingEventIds = new HashSet<GatheringRecordId>();
        var changed = false;
        var createdNewResourceObject = false;

        if (captureStartedAt is not null)
        {
            foreach (var gatheringEvent in snapshot.GatheringEvents ?? [])
            {
                var characterGuid =
                    gatheringEvent.CharacterGuid
                    ?? player?.CharacterGuid;
                var server = gatheringEvent.Server == AlbionServerLocation.Unknown
                    ? player?.Server ?? AlbionServerLocation.Unknown
                    : gatheringEvent.Server;
                var id = new GatheringRecordId(
                    captureStartedAt.Value,
                    gatheringEvent.Sequence);
                if (characterGuid is null
                    || server == AlbionServerLocation.Unknown
                    || _seenEventIds.Contains(id)
                    || !pendingEventIds.Add(id))
                {
                    continue;
                }

                if (!acceptNewEvents)
                {
                    _seenEventIds.Add(id);
                    continue;
                }

                createdNewResourceObject |= !ContainsResourceObject(
                    next,
                    captureStartedAt.Value,
                    gatheringEvent);
                nextIds.Add(id);
                var estimatedMarketValueInternal =
                    gatheringEvent.EstimatedMarketValueInternal > 0
                        ? gatheringEvent.EstimatedMarketValueInternal
                        : estimatedMarketValueResolver?.Invoke(
                            gatheringEvent.ItemIndex) ?? 0;
                next.Add(new GatheringRecord(
                    id,
                    gatheringEvent.GatheredAt,
                    characterGuid.Value,
                    server,
                    gatheringEvent.ObjectId,
                    gatheringEvent.ItemIndex,
                    gatheringEvent.StandardAmount,
                    gatheringEvent.CollectorBonusAmount,
                    gatheringEvent.PremiumBonusAmount,
                    gatheringEvent.CurrentPossibleDegradationProcesses,
                    gatheringEvent.Zone?.MapIndex ?? string.Empty,
                    gatheringEvent.Zone?.SourceClusterIndex ?? string.Empty,
                    gatheringEvent.HasBeenFished,
                    estimatedMarketValueInternal));
                changed = true;
            }
        }

        if (createdNewResourceObject
            && GetRetentionDays(autoDelete) is { } retentionDays)
        {
            var retentionBoundary = currentTime.AddDays(-retentionDays);
            changed |= next.RemoveAll(
                x => x.GatheredAt < retentionBoundary) > 0;
        }

        if (changed && _store.Save(next))
        {
            _records = next;
            _recordIds = nextIds.Intersect(next.Select(x => x.Id)).ToHashSet();
            _seenEventIds.UnionWith(pendingEventIds);
            _cachedSnapshot = null;
        }

        var result = CreateSnapshot(player);
        _cachedSnapshot = result;
        _cachedSnapshotKey = (player?.CharacterGuid, player?.Server ?? AlbionServerLocation.Unknown);
        return result;
    }

    private static bool ContainsResourceObject(
        IEnumerable<GatheringRecord> records,
        DateTimeOffset captureStartedAt,
        TrackingGatheringEvent gatheringEvent)
    {
        var mapIndex = gatheringEvent.Zone?.MapIndex ?? string.Empty;
        var sourceClusterIndex =
            gatheringEvent.Zone?.SourceClusterIndex ?? string.Empty;
        return records.Any(x =>
            x.Id.CaptureStartedAt == captureStartedAt
            && x.ObjectId == gatheringEvent.ObjectId
            && x.ItemIndex == gatheringEvent.ItemIndex
            && x.MapIndex == mapIndex
            && x.SourceClusterIndex == sourceClusterIndex
            && x.HasBeenFished == gatheringEvent.HasBeenFished);
    }

    private static int? GetRetentionDays(GatheringAutoDelete autoDelete)
    {
        return autoDelete switch
        {
            GatheringAutoDelete.DeleteAfter7Days => 7,
            GatheringAutoDelete.DeleteAfter14Days => 14,
            GatheringAutoDelete.DeleteAfter30Days => 30,
            GatheringAutoDelete.DeleteAfter365Days => 365,
            _ => null
        };
    }

    public GatheringSnapshot CreateSnapshot(TrackingPlayerIdentity? player)
    {
        if (player?.CharacterGuid is not { } characterGuid
            || player.Server == AlbionServerLocation.Unknown)
        {
            return GatheringSnapshot.Empty;
        }

        var entries = _records
            .Where(x => x.CharacterGuid == characterGuid
                        && x.Server == player.Server)
            .GroupBy(x => new
            {
                x.Id.CaptureStartedAt,
                x.ObjectId,
                x.ItemIndex,
                x.MapIndex,
                x.SourceClusterIndex,
                x.HasBeenFished
            })
            .Select(group =>
            {
                var ordered = group.OrderBy(x => x.Id.Sequence).ToArray();
                var estimatedMarketValueInternal = ordered
                    .FirstOrDefault(x =>
                        x.EstimatedMarketValueInternal > 0)
                    ?.EstimatedMarketValueInternal ?? 0;
                return new GatheringEntry(
                    ordered.Select(x => x.Id).ToArray(),
                    ordered.Min(x => x.GatheredAt),
                    group.Key.ObjectId,
                    group.Key.ItemIndex,
                    ordered.Sum(x => x.StandardAmount),
                    ordered.Sum(x => x.CollectorBonusAmount),
                    ordered.Sum(x => x.PremiumBonusAmount),
                    group.Key.HasBeenFished ? 0 : ordered.Length,
                    ordered[^1].CurrentPossibleDegradationProcesses,
                    group.Key.MapIndex,
                    group.Key.SourceClusterIndex,
                    group.Key.HasBeenFished,
                    estimatedMarketValueInternal);
            })
            .OrderByDescending(x => x.GatheredAt)
            .ToArray();

        return new GatheringSnapshot(entries);
    }

    public bool Delete(
        IEnumerable<GatheringRecordId> recordIds,
        TrackingPlayerIdentity? player)
    {
        ArgumentNullException.ThrowIfNull(recordIds);
        if (player?.CharacterGuid is not { } characterGuid)
        {
            return false;
        }

        var ids = recordIds.ToHashSet();
        if (ids.Count == 0)
        {
            return true;
        }

        var next = _records
            .Where(x => !(x.CharacterGuid == characterGuid
                          && x.Server == player.Server
                          && ids.Contains(x.Id)))
            .ToList();
        if (next.Count == _records.Count)
        {
            return true;
        }

        if (!_store.Save(next))
        {
            return false;
        }

        _records = next;
        _recordIds = next.Select(x => x.Id).ToHashSet();
        _cachedSnapshot = null;
        return true;
    }
}
