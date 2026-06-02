namespace StatisticsAnalysisTool.ApplicationCore.Trade;

public enum TradeRecordAddStatus
{
    Accepted,
    PersistentDuplicate,
    RecentDuplicate
}

public sealed record TradeSessionSnapshot(
    IReadOnlyList<TradeRecord> Records,
    long Revision,
    long PersistenceActivitySequence,
    long PersistedThroughActivitySequence)
{
    public long PendingPersistenceActivityCount =>
        PersistenceActivitySequence - PersistedThroughActivitySequence;

    public static TradeSessionSnapshot Empty { get; } = new(
        Array.AsReadOnly(Array.Empty<TradeRecord>()),
        0,
        0,
        0);
}

public sealed record TradeRecordAddResult(
    TradeRecordAddStatus Status,
    TradeSessionSnapshot Snapshot)
{
    public bool WasAccepted => Status == TradeRecordAddStatus.Accepted;
}

public sealed record TradeLiveIdentity(
    long Id,
    long Ticks,
    TradeRecordType Type,
    int ItemIndex,
    Guid Guid,
    TradePlayerDirection? PlayerDirection,
    bool? IsSilver)
{
    public static TradeLiveIdentity FromRecord(TradeRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        return new TradeLiveIdentity(
            record.Id,
            record.Ticks,
            record.Type,
            record.ItemIndex,
            record.Guid,
            record.PlayerTradeContent?.Direction,
            record.PlayerTradeContent?.IsSilver);
    }
}

public sealed record TradeSessionMutationResult(
    TradeSessionSnapshot Snapshot,
    IReadOnlyList<TradeRecord> RemovedRecords)
{
    public bool Changed => RemovedRecords.Count > 0;
}

public sealed record TradePersistenceRequest(
    bool ShouldSave,
    int Threshold,
    long ThroughActivitySequence,
    TradeSessionSnapshot Snapshot);

public sealed class TradeSessionService
{
    public const long RecentDuplicateWindowTicks =
        500 * TimeSpan.TicksPerMillisecond;

    private readonly object _sync = new();
    private readonly List<SessionEntry> _entries = [];
    private TradeLiveIdentity? _lastComparedLiveIdentity;
    private long _revision;
    private long _persistenceActivitySequence;
    private long _persistedThroughActivitySequence;

    public TradeSessionSnapshot Current { get; private set; } =
        TradeSessionSnapshot.Empty;

    public TradeSessionSnapshot Seed(TradeRecordStoreLoadResult loadResult)
    {
        ArgumentNullException.ThrowIfNull(loadResult);

        lock (_sync)
        {
            _entries.Clear();
            _entries.AddRange(loadResult.Records.Select(record =>
                new SessionEntry(record, TradeLiveIdentity.FromRecord(record))));
            return Publish();
        }
    }

    public TradeRecordAddResult Add(TradeRecord record)
    {
        return Add(record, TradeLiveIdentity.FromRecord(record));
    }

    public TradeRecordAddResult Add(
        TradeRecord record,
        TradeLiveIdentity liveIdentity)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(liveIdentity);
        ThrowIfUnsupported(record);
        ValidateIdentity(record, liveIdentity);

        lock (_sync)
        {
            if (_entries.Any(existing =>
                    AreEquivalentLiveRecords(
                        existing.LiveIdentity,
                        liveIdentity)))
            {
                return new TradeRecordAddResult(
                    TradeRecordAddStatus.PersistentDuplicate,
                    Current);
            }

            if (IsRecentDuplicate(liveIdentity))
            {
                return new TradeRecordAddResult(
                    TradeRecordAddStatus.RecentDuplicate,
                    Current);
            }

            _entries.Add(new SessionEntry(record, liveIdentity));
            return new TradeRecordAddResult(
                TradeRecordAddStatus.Accepted,
                Publish());
        }
    }

    public TradeSessionMutationResult RemoveByIds(
        IEnumerable<long> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var idSet = ids.ToHashSet();

        lock (_sync)
        {
            return RemoveWhere(entry => idSet.Contains(entry.Record.Id));
        }
    }

    public TradeSessionMutationResult RemoveOlderThan(
        int deleteAfterDays,
        DateTime utcNow)
    {
        lock (_sync)
        {
            if (deleteAfterDays <= 0)
            {
                return UnchangedMutation();
            }

            return RemoveWhere(entry =>
                new DateTime(entry.Record.Ticks)
                    .AddDays(deleteAfterDays) < utcNow);
        }
    }

    public TradeSessionMutationResult Clear()
    {
        lock (_sync)
        {
            return RemoveWhere(_ => true);
        }
    }

    public TradePersistenceRequest RecordPersistenceActivity(
        int threshold)
    {
        lock (_sync)
        {
            _persistenceActivitySequence = checked(
                _persistenceActivitySequence + 1);
            var snapshot = Publish();
            return new TradePersistenceRequest(
                snapshot.PendingPersistenceActivityCount >= threshold,
                threshold,
                _persistenceActivitySequence,
                snapshot);
        }
    }

    public TradeSessionSnapshot AcknowledgePersistence(
        long throughActivitySequence)
    {
        lock (_sync)
        {
            if (throughActivitySequence < 0
                || throughActivitySequence
                > _persistenceActivitySequence)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(throughActivitySequence));
            }

            if (throughActivitySequence
                <= _persistedThroughActivitySequence)
            {
                return Current;
            }

            _persistedThroughActivitySequence =
                throughActivitySequence;
            return Publish();
        }
    }

    private TradeSessionMutationResult RemoveWhere(
        Func<SessionEntry, bool> predicate)
    {
        var removed = _entries
            .Where(predicate)
            .Select(entry => entry.Record)
            .ToArray();
        if (removed.Length == 0)
        {
            return UnchangedMutation();
        }

        _entries.RemoveAll(entry => predicate(entry));
        return new TradeSessionMutationResult(
            Publish(),
            Array.AsReadOnly(removed));
    }

    private TradeSessionMutationResult UnchangedMutation()
    {
        return new TradeSessionMutationResult(
            Current,
            Array.AsReadOnly(Array.Empty<TradeRecord>()));
    }

    private bool IsRecentDuplicate(TradeLiveIdentity identity)
    {
        if (_lastComparedLiveIdentity is null)
        {
            _lastComparedLiveIdentity = identity;
            return false;
        }

        var ticksDifference = Math.Abs(
            identity.Ticks - _lastComparedLiveIdentity.Ticks);
        if (ticksDifference > RecentDuplicateWindowTicks)
        {
            _lastComparedLiveIdentity = identity;
            return false;
        }

        var isDuplicate =
            identity.Id == _lastComparedLiveIdentity.Id
            && identity.Guid == _lastComparedLiveIdentity.Guid
            && identity.Type == _lastComparedLiveIdentity.Type
            && identity.ItemIndex == _lastComparedLiveIdentity.ItemIndex;
        _lastComparedLiveIdentity = identity;
        return isDuplicate;
    }

    private static bool AreEquivalentLiveRecords(
        TradeLiveIdentity existing,
        TradeLiveIdentity candidate)
    {
        if (existing.Type != candidate.Type
            || existing.Id != candidate.Id)
        {
            return false;
        }

        return candidate.Type switch
        {
            TradeRecordType.Mail => existing.Id > 0,
            TradeRecordType.PlayerTradeIncoming
                or TradeRecordType.PlayerTradeOutgoing =>
                existing.ItemIndex == candidate.ItemIndex
                && existing.PlayerDirection == candidate.PlayerDirection
                && existing.IsSilver == candidate.IsSilver,
            _ => existing.ItemIndex == candidate.ItemIndex
                 && existing.Ticks == candidate.Ticks
        };
    }

    private TradeSessionSnapshot Publish()
    {
        _revision = checked(_revision + 1);
        Current = new TradeSessionSnapshot(
            Array.AsReadOnly(
                _entries.Select(entry => entry.Record).ToArray()),
            _revision,
            _persistenceActivitySequence,
            _persistedThroughActivitySequence);
        return Current;
    }

    private static void ThrowIfUnsupported(TradeRecord record)
    {
        if (record.Type is < TradeRecordType.Mail
            or > TradeRecordType.PlayerTradeOutgoing)
        {
            throw new ArgumentOutOfRangeException(
                nameof(record),
                record.Type,
                "Only persisted trade record types can enter a live session.");
        }
    }

    private static void ValidateIdentity(
        TradeRecord record,
        TradeLiveIdentity identity)
    {
        if (record.Id != identity.Id
            || record.Ticks != identity.Ticks
            || record.Type != identity.Type)
        {
            throw new ArgumentException(
                "The live identity must describe the supplied trade record.",
                nameof(identity));
        }
    }

    private sealed record SessionEntry(
        TradeRecord Record,
        TradeLiveIdentity LiveIdentity);
}
