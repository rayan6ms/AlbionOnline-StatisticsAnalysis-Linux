using System.Globalization;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Trade;

public static class TradeBuildingRules
{
    public static bool IsSilverOnlyPurchaseRequirement(
        string? silverText,
        string? timeText,
        int craftResourceCount)
    {
        return long.TryParse(
                   silverText,
                   NumberStyles.Integer,
                   CultureInfo.InvariantCulture,
                   out var silver)
               && silver > 0
               && double.TryParse(
                   timeText,
                   NumberStyles.Float,
                   CultureInfo.InvariantCulture,
                   out var duration)
               && duration == 0d
               && craftResourceCount == 0;
    }
}

public sealed record BuildingTradeCorrelationSnapshot(
    long RegisteredBuildingObjectId,
    int BuildingInfoCount,
    bool HasUpcomingTrade,
    bool HasLastCompletedTrade,
    long? LatestEventSequence,
    bool HasSequenceGap,
    DateTimeOffset? CaptureStartedAt,
    TradeSessionSnapshot TradeSession);

public sealed record BuildingTradeCorrelationResult(
    BuildingTradeCorrelationSnapshot Snapshot,
    IReadOnlyList<TradeRecord> GeneratedRecords,
    IReadOnlyList<TradeRecord> AcceptedRecords);

public sealed class BuildingTradeSessionService
{
    private const int BuyAndCraftingActionType = 1;
    private static readonly string[] CraftingBuildingNames =
    [
        "FORGE",
        "HUNTERSLODGE",
        "MAGICITEMS",
        "TOOLMAKER",
        "ALCHEMIST",
        "COOK"
    ];
    private const string FarmingMerchantName = "FARMING_MERCHANT";

    private readonly object _sync = new();
    private readonly TradeSessionService _tradeSession;
    private readonly HashSet<BuildingInfo> _buildingInfos = [];
    private long _registeredBuildingObjectId = -1;
    private PendingTrade? _upcomingTrade;
    private PendingTrade? _lastTrade;
    private DateTimeOffset? _captureStartedAt;
    private long? _latestEventSequence;
    private bool _hasSequenceGap;

    public BuildingTradeSessionService(TradeSessionService tradeSession)
    {
        ArgumentNullException.ThrowIfNull(tradeSession);
        _tradeSession = tradeSession;
        Current = CreateSnapshot();
    }

    public BuildingTradeCorrelationSnapshot Current { get; private set; }

    public BuildingTradeCorrelationSnapshot SetReplayBaseline(
        DateTimeOffset? captureStartedAt,
        long? latestEventSequence)
    {
        lock (_sync)
        {
            ResetCaptureState();
            _captureStartedAt = captureStartedAt;
            _latestEventSequence = latestEventSequence;
            return Current = CreateSnapshot();
        }
    }

    public BuildingTradeCorrelationResult Apply(TrackingPacketSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        lock (_sync)
        {
            var captureChanged =
                _captureStartedAt is { } previousCapture
                && snapshot.CaptureStartedAt is { } nextCapture
                && previousCapture != nextCapture;
            var sequenceRestarted =
                _latestEventSequence is { } previousSequence
                && snapshot.LatestBuildingTradeEventSequence is
                    { } restartLatest
                && restartLatest < previousSequence;
            if (captureChanged || sequenceRestarted)
            {
                ResetCaptureState();
            }

            _captureStartedAt = snapshot.CaptureStartedAt
                                ?? _captureStartedAt;
            if (snapshot.LatestBuildingTradeEventSequence is not
                { } latest)
            {
                return Unchanged();
            }

            var ordered = snapshot.BuildingTradeEvents
                .OrderBy(buildingEvent => buildingEvent.Sequence)
                .ToArray();
            var newEvents = _latestEventSequence is { } previous
                ? ordered.Where(buildingEvent =>
                    buildingEvent.Sequence > previous).ToArray()
                : ordered;
            DetectGap(latest, newEvents);

            var generated = new List<TradeRecord>();
            var accepted = new List<TradeRecord>();
            foreach (var buildingEvent in newEvents)
            {
                ApplyEvent(buildingEvent, generated, accepted);
            }

            _latestEventSequence = latest;
            return Publish(generated, accepted);
        }
    }

    public BuildingTradeCorrelationResult Record(
        TrackingBuildingTradeEvent buildingEvent)
    {
        ArgumentNullException.ThrowIfNull(buildingEvent);

        lock (_sync)
        {
            if (_latestEventSequence is { } previous)
            {
                if (buildingEvent.Sequence <= previous)
                {
                    return Unchanged();
                }

                if (buildingEvent.Sequence > previous + 1)
                {
                    _hasSequenceGap = true;
                }
            }
            else if (buildingEvent.Sequence > 1)
            {
                _hasSequenceGap = true;
            }

            var result = ApplyDirect(buildingEvent);
            _latestEventSequence = buildingEvent.Sequence;
            return Publish(
                result.GeneratedRecords,
                result.AcceptedRecords);
        }
    }

    public BuildingTradeCorrelationResult ProcessDirect(
        TrackingBuildingTradeEvent buildingEvent)
    {
        ArgumentNullException.ThrowIfNull(buildingEvent);

        lock (_sync)
        {
            var result = ApplyDirect(buildingEvent);
            return Publish(
                result.GeneratedRecords,
                result.AcceptedRecords);
        }
    }

    public BuildingTradeCorrelationSnapshot SetUpcomingTradeV10(
        long buildingObjectId,
        long dateTimeTicks,
        long internalTotalPrice,
        int quantity,
        int itemIndex,
        string? clusterIndex,
        bool isMerchantPurchase,
        bool isMerchantPurchaseByItem,
        bool isTradeMonitoringActive,
        bool isCraftingCostsMonitoringActive)
    {
        lock (_sync)
        {
            if (_registeredBuildingObjectId != buildingObjectId
                || quantity <= 0
                || internalTotalPrice <= 0)
            {
                return Current;
            }

            _upcomingTrade = null;
            var buildingInfo = _buildingInfos.LastOrDefault(info =>
                info.ObjectId == buildingObjectId
                || info.BuildingObjectId == buildingObjectId);
            var upperName = buildingInfo?.BuildingName?.ToUpperInvariant()
                            ?? string.Empty;
            var isMerchantBuilding = upperName.Contains(
                FarmingMerchantName,
                StringComparison.Ordinal);
            var isMerchantPurchaseConfirmed =
                isMerchantPurchaseByItem || isMerchantBuilding;

            if (!TryGetBuildingTradeType(
                    upperName,
                    isMerchantBuilding,
                    isMerchantPurchase,
                    out var tradeType))
            {
                return Current = CreateSnapshot();
            }

            if (!isTradeMonitoringActive
                || (tradeType == TradeRecordType.Crafting
                    && !isCraftingCostsMonitoringActive))
            {
                return Current = CreateSnapshot();
            }

            var unitPrice = internalTotalPrice / quantity;
            var record = new TradeRecord
            {
                Ticks = dateTimeTicks,
                Type = tradeType,
                Id = dateTimeTicks,
                ClusterIndex = clusterIndex,
                ItemIndex = itemIndex,
                InstantBuySellContent = new TradeInstantBuySellContent
                {
                    InternalUnitPrice = unitPrice,
                    Quantity = quantity,
                    TaxRate = 0
                }
            };
            var identity = new TradeLiveIdentity(
                record.Id,
                record.Ticks,
                record.Type,
                record.ItemIndex,
                Guid.NewGuid(),
                null,
                null);
            _upcomingTrade = new PendingTrade(
                record,
                identity,
                isMerchantPurchaseConfirmed);
            return Current = CreateSnapshot();
        }
    }

    public BuildingTradeCorrelationSnapshot ConfirmUpcomingCraftingTrade(
        long userObjectId,
        long localUserObjectId,
        long buildingObjectId,
        bool isCraftingCostsMonitoringActive)
    {
        lock (_sync)
        {
            if (_upcomingTrade is null
                || _registeredBuildingObjectId != buildingObjectId
                || _upcomingTrade.IsMerchantPurchaseConfirmed
                || localUserObjectId != userObjectId)
            {
                return Current;
            }

            if (!isCraftingCostsMonitoringActive)
            {
                _upcomingTrade = null;
                return Current = CreateSnapshot();
            }

            var updatedRecord = _upcomingTrade.Record with
            {
                Type = TradeRecordType.Crafting
            };
            var updatedIdentity = _upcomingTrade.Identity with
            {
                Type = TradeRecordType.Crafting
            };
            _upcomingTrade = new PendingTrade(
                updatedRecord,
                updatedIdentity,
                IsMerchantPurchaseConfirmed: false);
            return Current = CreateSnapshot();
        }
    }

    public BuildingTradeCorrelationResult FinishUpcomingTradeV10(
        long userObjectId,
        long localUserObjectId,
        long buildingObjectId)
    {
        lock (_sync)
        {
            if (localUserObjectId != userObjectId
                || _upcomingTrade is null
                || _registeredBuildingObjectId != buildingObjectId)
            {
                return Unchanged();
            }

            var pending = _upcomingTrade;
            _upcomingTrade = null;
            var generated = new List<TradeRecord> { pending.Record };
            var accepted = new List<TradeRecord>();
            if (_tradeSession.Add(pending.Record, pending.Identity).WasAccepted)
            {
                accepted.Add(pending.Record);
            }

            _lastTrade = pending;
            return Publish(generated.AsReadOnly(), accepted.AsReadOnly());
        }
    }

    private static bool TryGetBuildingTradeType(
        string upperBuildingName,
        bool isMerchantBuilding,
        bool isMerchantPurchase,
        out TradeRecordType tradeType)
    {
        if (isMerchantBuilding)
        {
            tradeType = TradeRecordType.InstantBuy;
            return true;
        }

        if (CraftingBuildingNames.Any(upperBuildingName.Contains))
        {
            tradeType = TradeRecordType.Crafting;
            return true;
        }

        if (isMerchantPurchase)
        {
            tradeType = TradeRecordType.InstantBuy;
            return true;
        }

        tradeType = default;
        return false;
    }

    private BuildingTradeCorrelationResult ApplyDirect(
        TrackingBuildingTradeEvent buildingEvent)
    {
        var generated = new List<TradeRecord>();
        var accepted = new List<TradeRecord>();
        ApplyEvent(buildingEvent, generated, accepted);
        return new BuildingTradeCorrelationResult(
            Current,
            generated.AsReadOnly(),
            accepted.AsReadOnly());
    }

    private void ApplyEvent(
        TrackingBuildingTradeEvent buildingEvent,
        List<TradeRecord> generated,
        List<TradeRecord> accepted)
    {
        switch (buildingEvent.Kind)
        {
            case TrackingBuildingTradeEventKind.Registered:
                _registeredBuildingObjectId =
                    buildingEvent.BuildingObjectId;
                break;
            case TrackingBuildingTradeEventKind.Unregistered:
                if (buildingEvent.BuildingObjectId
                    == _registeredBuildingObjectId)
                {
                    _registeredBuildingObjectId = -1;
                    _upcomingTrade = null;
                }

                break;
            case TrackingBuildingTradeEventKind.BuildingInfo:
                _buildingInfos.Add(new BuildingInfo(
                    buildingEvent.ObjectId,
                    buildingEvent.BuildingObjectId,
                    buildingEvent.BuildingName));
                break;
            case TrackingBuildingTradeEventKind.ActionStarted:
                SetUpcomingTrade(buildingEvent);
                break;
            case TrackingBuildingTradeEventKind.ActionFinished:
                FinishTrade(buildingEvent, generated, accepted);
                break;
            case TrackingBuildingTradeEventKind.BuildingInfosReset:
                _buildingInfos.Clear();
                break;
        }
    }

    private void SetUpcomingTrade(
        TrackingBuildingTradeEvent buildingEvent)
    {
        if (_registeredBuildingObjectId
            != buildingEvent.BuildingObjectId
            || buildingEvent.Quantity <= 0
            || buildingEvent.InternalTotalPrice <= 0)
        {
            return;
        }

        var buildingInfo = _buildingInfos.FirstOrDefault(info =>
            info.ObjectId == buildingEvent.BuildingObjectId);
        if (buildingInfo is null)
        {
            return;
        }

        var unitPrice = buildingEvent.InternalTotalPrice
                        / buildingEvent.Quantity;
        var upperName = buildingInfo.BuildingName?.ToUpper()
                        ?? string.Empty;
        if (CraftingBuildingNames.Any(upperName.Contains))
        {
            _upcomingTrade = CreatePendingTrade(
                buildingEvent,
                TradeRecordType.Crafting,
                unitPrice);
        }

        if (upperName.Contains(FarmingMerchantName))
        {
            _upcomingTrade = CreatePendingTrade(
                buildingEvent,
                TradeRecordType.InstantBuy,
                unitPrice);
        }
    }

    private static PendingTrade CreatePendingTrade(
        TrackingBuildingTradeEvent buildingEvent,
        TradeRecordType type,
        long unitPrice)
    {
        var record = new TradeRecord
        {
            Ticks = buildingEvent.RequestTicks,
            Type = type,
            Id = buildingEvent.RequestTicks,
            ClusterIndex = buildingEvent.ClusterIndex,
            ItemIndex = buildingEvent.ItemIndex,
            InstantBuySellContent = new TradeInstantBuySellContent
            {
                InternalUnitPrice = unitPrice,
                Quantity = buildingEvent.Quantity,
                TaxRate = 0
            }
        };
        var identity = new TradeLiveIdentity(
            record.Id,
            record.Ticks,
            record.Type,
            record.ItemIndex,
            Guid.NewGuid(),
            null,
            null);
        return new PendingTrade(record, identity);
    }

    private void FinishTrade(
        TrackingBuildingTradeEvent buildingEvent,
        List<TradeRecord> generated,
        List<TradeRecord> accepted)
    {
        if (buildingEvent.ActionType != BuyAndCraftingActionType
            || ReferenceEquals(_upcomingTrade, _lastTrade)
            || buildingEvent.UserObjectId is not { } userObjectId
            || buildingEvent.LocalUserObjectId is not
                { } localUserObjectId
            || userObjectId != localUserObjectId
            || _upcomingTrade is null
            || _registeredBuildingObjectId
            != buildingEvent.BuildingObjectId)
        {
            return;
        }

        generated.Add(_upcomingTrade.Record);
        if (_tradeSession.Add(
                _upcomingTrade.Record,
                _upcomingTrade.Identity).WasAccepted)
        {
            accepted.Add(_upcomingTrade.Record);
        }

        _lastTrade = _upcomingTrade;
    }

    private void DetectGap(
        long latest,
        IReadOnlyList<TrackingBuildingTradeEvent> newEvents)
    {
        if (_latestEventSequence is { } previous)
        {
            if (latest > previous
                && (newEvents.Count == 0
                    || newEvents[0].Sequence > previous + 1))
            {
                _hasSequenceGap = true;
            }
        }
        else if ((newEvents.Count == 0 && latest > 0)
                 || (newEvents.Count > 0
                     && newEvents[0].Sequence > 1))
        {
            _hasSequenceGap = true;
        }
    }

    private void ResetCaptureState()
    {
        _registeredBuildingObjectId = -1;
        _buildingInfos.Clear();
        _upcomingTrade = null;
        _lastTrade = null;
        _latestEventSequence = null;
        _hasSequenceGap = false;
    }

    private BuildingTradeCorrelationResult Publish(
        IReadOnlyList<TradeRecord> generated,
        IReadOnlyList<TradeRecord> accepted)
    {
        Current = CreateSnapshot();
        return new BuildingTradeCorrelationResult(
            Current,
            generated,
            accepted);
    }

    private BuildingTradeCorrelationResult Unchanged()
    {
        return new BuildingTradeCorrelationResult(Current, [], []);
    }

    private BuildingTradeCorrelationSnapshot CreateSnapshot()
    {
        return new BuildingTradeCorrelationSnapshot(
            _registeredBuildingObjectId,
            _buildingInfos.Count,
            _upcomingTrade is not null,
            _lastTrade is not null,
            _latestEventSequence,
            _hasSequenceGap,
            _captureStartedAt,
            _tradeSession.Current);
    }

    private sealed record BuildingInfo(
        long? ObjectId,
        long BuildingObjectId,
        string BuildingName);

    private sealed record PendingTrade(
        TradeRecord Record,
        TradeLiveIdentity Identity,
        bool IsMerchantPurchaseConfirmed = false);
}
