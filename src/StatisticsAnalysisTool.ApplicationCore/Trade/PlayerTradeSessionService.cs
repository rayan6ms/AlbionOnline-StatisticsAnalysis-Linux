using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Trade;

public enum PlayerTradeLocationKind
{
    Normal,
    Island,
    Hideout
}

public sealed record PlayerTradeCorrelationContext(
    bool IsTradeMonitoringActive,
    bool IsPlayerTradeMonitoringActive,
    string LocalPlayerName,
    string MainClusterIndex,
    PlayerTradeLocationKind LocationKind,
    string InstanceName,
    int PersistenceThreshold = 10)
{
    public bool IsActive =>
        IsTradeMonitoringActive && IsPlayerTradeMonitoringActive;

    public static PlayerTradeCorrelationContext Disabled { get; } = new(
        false,
        false,
        string.Empty,
        string.Empty,
        PlayerTradeLocationKind.Normal,
        string.Empty);
}

public sealed record PlayerTradeCorrelationSnapshot(
    int ActiveTradeCount,
    long? LatestEventSequence,
    bool HasSequenceGap,
    DateTimeOffset? CaptureStartedAt,
    TradeSessionSnapshot TradeSession);

public sealed record PlayerTradeCorrelationResult(
    PlayerTradeCorrelationSnapshot Snapshot,
    IReadOnlyList<TradeRecord> GeneratedRecords,
    IReadOnlyList<TradeRecord> AcceptedRecords,
    TradePersistenceRequest? PersistenceRequest)
{
    public bool GeneratedBatch => GeneratedRecords.Count > 0;
}

public sealed class PlayerTradeSessionService
{
    public const string EncodedIslandClusterIndexPrefix =
        "PLAYER_TRADE_ISLAND|";
    public const string EncodedHideoutClusterIndexPrefix =
        "PLAYER_TRADE_HIDEOUT|";

    private readonly object _sync = new();
    private readonly TradeSessionService _tradeSession;
    private readonly Func<Guid> _createGuid;
    private readonly Dictionary<long, PlayerTradeSession> _sessions = [];
    private DateTimeOffset? _captureStartedAt;
    private long? _latestEventSequence;
    private bool _hasSequenceGap;

    public PlayerTradeSessionService(
        TradeSessionService tradeSession,
        Func<Guid>? createGuid = null)
    {
        ArgumentNullException.ThrowIfNull(tradeSession);
        _tradeSession = tradeSession;
        _createGuid = createGuid ?? Guid.NewGuid;
        Current = CreateSnapshot();
    }

    public PlayerTradeCorrelationSnapshot Current { get; private set; }

    public PlayerTradeCorrelationSnapshot SetReplayBaseline(
        DateTimeOffset? captureStartedAt,
        long? latestEventSequence)
    {
        lock (_sync)
        {
            _sessions.Clear();
            _captureStartedAt = captureStartedAt;
            _latestEventSequence = latestEventSequence;
            _hasSequenceGap = false;
            return Current = CreateSnapshot();
        }
    }

    public PlayerTradeCorrelationResult Apply(
        TrackingPacketSnapshot snapshot,
        PlayerTradeCorrelationContext context)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(context);

        lock (_sync)
        {
            var captureChanged =
                _captureStartedAt is { } previousCapture
                && snapshot.CaptureStartedAt is { } nextCapture
                && previousCapture != nextCapture;
            var sequenceRestarted =
                _latestEventSequence is { } previousSequence
                && snapshot.LatestPlayerTradeEventSequence is { } restartLatest
                && restartLatest < previousSequence;
            if (captureChanged || sequenceRestarted)
            {
                _sessions.Clear();
                _latestEventSequence = null;
                _hasSequenceGap = false;
            }

            _captureStartedAt = snapshot.CaptureStartedAt
                                ?? _captureStartedAt;
            if (snapshot.LatestPlayerTradeEventSequence is not { } latest)
            {
                return Unchanged();
            }

            var ordered = snapshot.PlayerTradeEvents
                .OrderBy(tradeEvent => tradeEvent.Sequence)
                .ToArray();
            var newEvents = _latestEventSequence is { } previous
                ? ordered.Where(tradeEvent =>
                    tradeEvent.Sequence > previous).ToArray()
                : ordered;
            if (_latestEventSequence is { } prior)
            {
                if (latest > prior
                    && (newEvents.Length == 0
                        || newEvents[0].Sequence > prior + 1))
                {
                    _hasSequenceGap = true;
                }
            }
            else if ((newEvents.Length == 0 && latest > 0)
                     || (newEvents.Length > 0
                         && newEvents[0].Sequence > 1))
            {
                _hasSequenceGap = true;
            }

            var generated = new List<TradeRecord>();
            var accepted = new List<TradeRecord>();
            TradePersistenceRequest? persistenceRequest = null;
            foreach (var tradeEvent in newEvents)
            {
                ApplyEvent(
                    tradeEvent,
                    context,
                    generated,
                    accepted,
                    ref persistenceRequest);
            }

            _latestEventSequence = latest;
            return Publish(generated, accepted, persistenceRequest);
        }
    }

    public PlayerTradeCorrelationResult Record(
        TrackingPlayerTradeEvent tradeEvent,
        PlayerTradeCorrelationContext context)
    {
        ArgumentNullException.ThrowIfNull(tradeEvent);
        ArgumentNullException.ThrowIfNull(context);

        lock (_sync)
        {
            if (_latestEventSequence is { } previous)
            {
                if (tradeEvent.Sequence <= previous)
                {
                    return Unchanged();
                }

                if (tradeEvent.Sequence > previous + 1)
                {
                    _hasSequenceGap = true;
                }
            }
            else if (tradeEvent.Sequence > 1)
            {
                _hasSequenceGap = true;
            }

            var result = ApplyDirect(tradeEvent, context);
            _latestEventSequence = tradeEvent.Sequence;
            return Publish(
                result.GeneratedRecords,
                result.AcceptedRecords,
                result.PersistenceRequest);
        }
    }

    public PlayerTradeCorrelationResult ProcessDirect(
        TrackingPlayerTradeEvent tradeEvent,
        PlayerTradeCorrelationContext context)
    {
        ArgumentNullException.ThrowIfNull(tradeEvent);
        ArgumentNullException.ThrowIfNull(context);

        lock (_sync)
        {
            var result = ApplyDirect(tradeEvent, context);
            return Publish(
                result.GeneratedRecords,
                result.AcceptedRecords,
                result.PersistenceRequest);
        }
    }

    private PlayerTradeCorrelationResult ApplyDirect(
        TrackingPlayerTradeEvent tradeEvent,
        PlayerTradeCorrelationContext context)
    {
        var generated = new List<TradeRecord>();
        var accepted = new List<TradeRecord>();
        TradePersistenceRequest? persistenceRequest = null;
        ApplyEvent(
            tradeEvent,
            context,
            generated,
            accepted,
            ref persistenceRequest);
        return new PlayerTradeCorrelationResult(
            Current,
            generated.AsReadOnly(),
            accepted.AsReadOnly(),
            persistenceRequest);
    }

    private void ApplyEvent(
        TrackingPlayerTradeEvent tradeEvent,
        PlayerTradeCorrelationContext context,
        List<TradeRecord> generated,
        List<TradeRecord> accepted,
        ref TradePersistenceRequest? persistenceRequest)
    {
        if (tradeEvent.TradeId <= 0)
        {
            return;
        }

        switch (tradeEvent.Kind)
        {
            case TrackingPlayerTradeEventKind.Invitation:
                Register(tradeEvent, context);
                break;
            case TrackingPlayerTradeEventKind.Update:
                Update(tradeEvent, context);
                break;
            case TrackingPlayerTradeEventKind.Cancelled:
                _sessions.Remove(tradeEvent.TradeId);
                break;
            case TrackingPlayerTradeEventKind.Finished:
                Finish(
                    tradeEvent,
                    context,
                    generated,
                    accepted,
                    ref persistenceRequest);
                break;
        }
    }

    private void Register(
        TrackingPlayerTradeEvent tradeEvent,
        PlayerTradeCorrelationContext context)
    {
        if (!context.IsActive)
        {
            return;
        }

        var partnerName = NormalizePartnerName(
            tradeEvent.PartnerName,
            context.LocalPlayerName);
        if (_sessions.TryGetValue(tradeEvent.TradeId, out var existing))
        {
            existing.PartnerName = partnerName;
            return;
        }

        _sessions.Add(
            tradeEvent.TradeId,
            new PlayerTradeSession(tradeEvent.TradeId, partnerName));
    }

    private void Update(
        TrackingPlayerTradeEvent tradeEvent,
        PlayerTradeCorrelationContext context)
    {
        if (!context.IsActive)
        {
            return;
        }

        if (!_sessions.TryGetValue(tradeEvent.TradeId, out var session))
        {
            session = new PlayerTradeSession(
                tradeEvent.TradeId,
                string.Empty);
            _sessions.Add(tradeEvent.TradeId, session);
        }

        if (session.LastUpdate is null
            || tradeEvent.Revision >= session.LastUpdate.Revision)
        {
            session.LastUpdate = tradeEvent;
        }
    }

    private void Finish(
        TrackingPlayerTradeEvent tradeEvent,
        PlayerTradeCorrelationContext context,
        List<TradeRecord> generated,
        List<TradeRecord> accepted,
        ref TradePersistenceRequest? persistenceRequest)
    {
        if (!_sessions.Remove(tradeEvent.TradeId, out var session)
            || !context.IsActive
            || session.LastUpdate is null)
        {
            return;
        }

        var batch = CreateRecords(
            session,
            context,
            tradeEvent.ObservedAt.UtcDateTime.Ticks);
        generated.AddRange(batch);
        foreach (var record in batch)
        {
            var addResult = _tradeSession.Add(record);
            if (addResult.WasAccepted)
            {
                accepted.Add(record);
            }
        }

        if (batch.Count > 0)
        {
            persistenceRequest = _tradeSession.RecordPersistenceActivity(
                context.PersistenceThreshold);
        }
    }

    private IReadOnlyList<TradeRecord> CreateRecords(
        PlayerTradeSession session,
        PlayerTradeCorrelationContext context,
        long baseTicks)
    {
        var records = new List<TradeRecord>();
        var update = session.LastUpdate!;
        var clusterIndex = CreateLocationClusterIndex(context);
        var partnerName = NormalizePartnerName(
            session.PartnerName,
            context.LocalPlayerName);
        var index = 0;

        foreach (var item in update.PartnerItems)
        {
            records.Add(CreateItem(
                baseTicks,
                index++,
                clusterIndex,
                partnerName,
                TradePlayerDirection.Incoming,
                item));
        }

        foreach (var item in update.LocalItems)
        {
            records.Add(CreateItem(
                baseTicks,
                index++,
                clusterIndex,
                partnerName,
                TradePlayerDirection.Outgoing,
                item));
        }

        if (update.PartnerSilverInternal > 0)
        {
            records.Add(CreateSilver(
                baseTicks,
                index++,
                clusterIndex,
                partnerName,
                TradePlayerDirection.Incoming,
                update.PartnerSilverInternal));
        }

        if (update.LocalSilverInternal > 0)
        {
            records.Add(CreateSilver(
                baseTicks,
                index,
                clusterIndex,
                partnerName,
                TradePlayerDirection.Outgoing,
                update.LocalSilverInternal));
        }

        return records;
    }

    private TradeRecord CreateItem(
        long baseTicks,
        int index,
        string clusterIndex,
        string partnerName,
        TradePlayerDirection direction,
        TrackingPlayerTradeItem item)
    {
        return CreateBase(
            baseTicks,
            index,
            clusterIndex,
            direction,
            item.ItemIndex) with
        {
            PlayerTradeContent = new TradePlayerContent
            {
                PartnerName = partnerName,
                Direction = direction,
                Quantity = item.Quantity,
                IsSilver = false
            }
        };
    }

    private TradeRecord CreateSilver(
        long baseTicks,
        int index,
        string clusterIndex,
        string partnerName,
        TradePlayerDirection direction,
        long internalSilver)
    {
        return CreateBase(
            baseTicks,
            index,
            clusterIndex,
            direction,
            -1) with
        {
            PlayerTradeContent = new TradePlayerContent
            {
                PartnerName = partnerName,
                Direction = direction,
                Quantity = 1,
                InternalSilver = internalSilver,
                IsSilver = true
            }
        };
    }

    private TradeRecord CreateBase(
        long baseTicks,
        int index,
        string clusterIndex,
        TradePlayerDirection direction,
        int itemIndex)
    {
        return new TradeRecord
        {
            Id = checked(baseTicks + index),
            Ticks = checked(baseTicks + index),
            Type = direction == TradePlayerDirection.Incoming
                ? TradeRecordType.PlayerTradeIncoming
                : TradeRecordType.PlayerTradeOutgoing,
            ClusterIndex = clusterIndex,
            Guid = _createGuid(),
            ItemIndex = itemIndex
        };
    }

    public static string CreateLocationClusterIndex(
        PlayerTradeCorrelationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var prefix = context.LocationKind switch
        {
            PlayerTradeLocationKind.Hideout =>
                EncodedHideoutClusterIndexPrefix,
            PlayerTradeLocationKind.Island =>
                EncodedIslandClusterIndexPrefix,
            _ => string.Empty
        };
        if (string.IsNullOrEmpty(prefix)
            || string.IsNullOrWhiteSpace(context.InstanceName))
        {
            return context.MainClusterIndex ?? string.Empty;
        }

        return prefix
               + Uri.EscapeDataString(context.InstanceName.Trim())
               + "|"
               + Uri.EscapeDataString(
                   context.MainClusterIndex?.Trim() ?? string.Empty);
    }

    private static string NormalizePartnerName(
        string? partnerName,
        string? localPlayerName)
    {
        return string.Equals(
            partnerName,
            localPlayerName,
            StringComparison.OrdinalIgnoreCase)
            ? string.Empty
            : partnerName ?? string.Empty;
    }

    private PlayerTradeCorrelationResult Publish(
        IReadOnlyList<TradeRecord> generated,
        IReadOnlyList<TradeRecord> accepted,
        TradePersistenceRequest? persistenceRequest)
    {
        Current = CreateSnapshot();
        return new PlayerTradeCorrelationResult(
            Current,
            generated,
            accepted,
            persistenceRequest);
    }

    private PlayerTradeCorrelationResult Unchanged()
    {
        Current = CreateSnapshot();
        return new PlayerTradeCorrelationResult(
            Current,
            Array.AsReadOnly(Array.Empty<TradeRecord>()),
            Array.AsReadOnly(Array.Empty<TradeRecord>()),
            null);
    }

    private PlayerTradeCorrelationSnapshot CreateSnapshot()
    {
        return new PlayerTradeCorrelationSnapshot(
            _sessions.Count,
            _latestEventSequence,
            _hasSequenceGap,
            _captureStartedAt,
            _tradeSession.Current);
    }

    private sealed class PlayerTradeSession(long tradeId, string partnerName)
    {
        public long TradeId { get; } = tradeId;
        public string PartnerName { get; set; } = partnerName;
        public TrackingPlayerTradeEvent? LastUpdate { get; set; }
    }
}
