namespace StatisticsAnalysisTool.Network.Tracking;

public sealed record TrackingGatheringEvent(
    long Sequence,
    DateTimeOffset GatheredAt,
    long UserObjectId,
    long ObjectId,
    int ItemIndex,
    int StandardAmount,
    int CollectorBonusAmount,
    int PremiumBonusAmount,
    int CurrentPossibleDegradationProcesses,
    Guid? CharacterGuid,
    AlbionServerLocation Server,
    TrackingZoneIdentity Zone,
    bool HasBeenFished = false,
    long EstimatedMarketValueInternal = 0)
{
    public long? CaptureSequence { get; init; }
    public long? CharacterLifecycleSequence { get; init; }
    public long? LoginSequence { get; init; }
    public TrackingPlayerIdentity Player { get; init; }
    public TrackingZoneIdentity SessionZone { get; init; }
    public DateTimeOffset? CompletedAt { get; init; }
    public long? FishingStartedCaptureSequence { get; init; }
    public long? FishingStartedLoginSequence { get; init; }
    public DateTimeOffset? RowTimestampUtc { get; init; }
    public DateTimeOffset? CompletedAtUtc { get; init; }
    public TrackingGatheringLocation Location { get; init; }
    public long? FishingCompletionSequence { get; init; }
    public int? FishingItemOrdinal { get; init; }
    public int TotalAmount =>
        StandardAmount + CollectorBonusAmount + PremiumBonusAmount;
}

internal sealed class TrackingGatheringEventAccumulator
{
    private const int MaximumRetainedEvents = 8192;
    private readonly Queue<TrackingGatheringEvent> _gathered = new();
    private readonly Queue<TrackingFishingCompletion> _completions = new();
    private long _latestCompletion;
    private Guid? _characterGuid;
    private long _latestSequence;
    private long _localUserObjectId = -1;
    private AlbionServerLocation _server;
    private TrackingZoneIdentity _zone;
    private readonly TrackingEstimatedMarketValueAccumulator
        _estimatedMarketValues;
    private FishingState _activeFishing;
    private long _captureSequence;
    private long _lifecycleSequence;
    private long? _loginSequence;
    private TrackingPlayerIdentity _player;
    private TrackingZoneIdentity _sessionZone;
    private readonly TrackingGatheringLocationAccumulator _location = new();

    public void SetSessionContext(TrackingCharacterLifecycleEvent lifecycle, long captureSequence,
        AlbionServerLocation server, TrackingZoneIdentity zone)
    {
        _captureSequence = captureSequence;
        _lifecycleSequence = lifecycle?.Sequence ?? 0;
        _player = lifecycle is { Kind: TrackingCharacterLifecycleKind.Joined, Player: not null }
            && lifecycle.Player.Server == server ? lifecycle.Player : null;
        _loginSequence = _player is not null ? lifecycle?.LoginSequence : null;
        _sessionZone = zone;
    }

    public TrackingGatheringEventAccumulator(
        TrackingEstimatedMarketValueAccumulator estimatedMarketValues)
    {
        _estimatedMarketValues = estimatedMarketValues;
    }

    public long? LatestSequence => _latestSequence == 0 ? null : _latestSequence;
    public long? LatestCompletionSequence => _latestCompletion == 0 ? null : _latestCompletion;
    public IReadOnlyList<TrackingFishingCompletion> CompletionSnapshot() => _completions.ToArray();

    public void Add(EventPacket packet, DateTimeOffset observedAt, DateTimeOffset receivedAt)
    {
        var eventCode = (EventCodes) packet.EventCode;
        if (eventCode is EventCodes.NewSimpleItem
            or EventCodes.NewEquipmentItem
            or EventCodes.NewFurnitureItem)
        {
            AddDiscoveredFishingItem(packet.Parameters);
            return;
        }

        if (eventCode == EventCodes.RewardGranted)
        {
            ConfirmFishingItem(packet.Parameters);
            return;
        }

        if (eventCode != EventCodes.HarvestFinished)
        {
            return;
        }

        var userObjectId = TrackingPacketValueConverter.ToLong(
            Get(packet.Parameters, 0));
        var objectId = TrackingPacketValueConverter.ToLong(
            Get(packet.Parameters, 3));
        var itemIndex = TrackingPacketValueConverter.ToInt(
            Get(packet.Parameters, 4));
        var standardAmount = TrackingPacketValueConverter.ToInt(
            Get(packet.Parameters, 5));
        var collectorBonusAmount = TrackingPacketValueConverter.ToInt(
            Get(packet.Parameters, 6));
        var premiumBonusAmount = TrackingPacketValueConverter.ToInt(
            Get(packet.Parameters, 7));
        if (userObjectId != _localUserObjectId
            || objectId <= 0
            || itemIndex <= 0
            || standardAmount + collectorBonusAmount + premiumBonusAmount <= 0)
        {
            return;
        }

        _latestSequence++;
        _gathered.Enqueue(new TrackingGatheringEvent(
            _latestSequence,
            observedAt,
            userObjectId,
            objectId,
            itemIndex,
            standardAmount,
            collectorBonusAmount,
            premiumBonusAmount,
            TrackingPacketValueConverter.ToInt(Get(packet.Parameters, 8)),
            _characterGuid,
            _server,
            _zone,
            EstimatedMarketValueInternal:
                _estimatedMarketValues.GetNearestToAverageInternal(
                    itemIndex,
                    _server)) with
        {
            CaptureSequence = _captureSequence, CharacterLifecycleSequence = _lifecycleSequence,
            LoginSequence = _loginSequence, Player = _player, SessionZone = _sessionZone, CompletedAt = observedAt,
            RowTimestampUtc = receivedAt, CompletedAtUtc = receivedAt, Location = _location.Snapshot()
        });

        Trim();
    }

    public void Add(RequestPacket packet, DateTimeOffset observedAt, DateTimeOffset receivedAt)
    {
        switch ((OperationCodes) packet.OperationCode)
        {
            case OperationCodes.FishingStart:
                _activeFishing = new FishingState(
                    observedAt,
                    TrackingPacketValueConverter.ToLong(
                        Get(packet.Parameters, 0)),
                    TrackingPacketValueConverter.ToInt(
                        Get(packet.Parameters, 2)), _captureSequence, _loginSequence, receivedAt);
                break;
            case OperationCodes.FishingCatch when _activeFishing is not null:
                _activeFishing.HasFishBitten = true;
                _activeFishing.CatchActionId =
                    TrackingPacketValueConverter.ToLong(
                        Get(packet.Parameters, 0));
                _activeFishing.DiscoveredItems.Clear();
                _activeFishing.ConfirmedItems.Clear();
                break;
            case OperationCodes.FishingFinish when _activeFishing is not null:
                _activeFishing.Succeeded =
                    TrackingPacketValueConverter.ToBool(
                        Get(packet.Parameters, 1));
                break;
            case OperationCodes.FishingCancel:
                FinishFishing(observedAt, receivedAt);
                break;
        }
    }

    public void Add(ResponsePacket packet)
    {
        _location.Add(packet);
        if ((OperationCodes) packet.OperationCode != OperationCodes.Join)
        {
            return;
        }

        _localUserObjectId = TrackingPacketValueConverter.ToLong(
            Get(packet.Parameters, 0));
        _characterGuid = TrackingPacketValueConverter.ToGuid(
            Get(packet.Parameters, 1));
        _zone = CreateZone(packet.Parameters);
    }

    public void SetCurrentServer(AlbionServerLocation server)
    {
        _server = server;
    }

    public IReadOnlyList<TrackingGatheringEvent> Snapshot()
    {
        return _gathered.ToArray();
    }

    private void AddDiscoveredFishingItem(
        Dictionary<byte, object> parameters)
    {
        if (_activeFishing is not { HasFishBitten: true } fishing)
        {
            return;
        }

        var objectId = TrackingPacketValueConverter.ToLong(Get(parameters, 0));
        var itemIndex = TrackingPacketValueConverter.ToInt(Get(parameters, 1));
        if (objectId == 0
            || itemIndex <= 0
            || itemIndex == fishing.UsedFishingRod)
        {
            return;
        }

        fishing.DiscoveredItems.Add(new FishingItem(itemIndex, 0));
    }

    private void ConfirmFishingItem(
        Dictionary<byte, object> parameters)
    {
        if (_activeFishing is not { HasFishBitten: true } fishing)
        {
            return;
        }

        var itemIndex = TrackingPacketValueConverter.ToInt(Get(parameters, 1));
        var discovered = fishing.DiscoveredItems.FirstOrDefault(
            x => x.ItemIndex == itemIndex);
        if (discovered is null)
        {
            return;
        }

        fishing.DiscoveredItems.Remove(discovered);
        fishing.ConfirmedItems.Add(discovered with
        {
            Quantity = TrackingPacketValueConverter.ToInt(
                Get(parameters, 3))
        });
    }

    private void FinishFishing(DateTimeOffset completedAt, DateTimeOffset receivedAt)
    {
        if (_activeFishing is not { Succeeded: true } fishing)
        {
            _activeFishing = null;
            return;
        }

        var trackingEventId = fishing.CatchActionId > 0
            ? fishing.CatchActionId
            : fishing.EventId;
        var completion = ++_latestCompletion;
        var first = _latestSequence + 1;
        var context = new TrackingGatheringEvent(0, fishing.StartedAt, -1, trackingEventId, 0,
            0, 0, 0, 0, _characterGuid, _server, _zone, HasBeenFished: true)
        {
            CaptureSequence = _captureSequence, CharacterLifecycleSequence = _lifecycleSequence,
            LoginSequence = _loginSequence, Player = _player, SessionZone = _sessionZone, CompletedAt = completedAt,
            FishingStartedCaptureSequence = fishing.StartedCaptureSequence,
            FishingStartedLoginSequence = fishing.StartedLoginSequence,
            RowTimestampUtc = fishing.ReceivedAt, CompletedAtUtc = receivedAt, Location = _location.Snapshot(),
            FishingCompletionSequence = completion
        };
        _completions.Enqueue(new(completion, first, fishing.ConfirmedItems.Count, context));
        while (_completions.Count > MaximumRetainedEvents) _completions.Dequeue();
        for (var index = 0; index < fishing.ConfirmedItems.Count; index++)
        {
            var item = fishing.ConfirmedItems[index];
            _latestSequence++;
            _gathered.Enqueue(new TrackingGatheringEvent(
                _latestSequence,
                fishing.StartedAt,
                -1,
                trackingEventId + index,
                item.ItemIndex,
                item.Quantity,
                0,
                0,
                0,
                _characterGuid,
                _server,
                _zone,
                HasBeenFished: true,
                EstimatedMarketValueInternal:
                    _estimatedMarketValues.GetNearestToAverageInternal(
                        item.ItemIndex,
                        _server)) with
            {
                CaptureSequence = _captureSequence, CharacterLifecycleSequence = _lifecycleSequence,
                LoginSequence = _loginSequence, Player = _player, SessionZone = _sessionZone, CompletedAt = completedAt,
                FishingStartedCaptureSequence = fishing.StartedCaptureSequence,
                FishingStartedLoginSequence = fishing.StartedLoginSequence,
                RowTimestampUtc = fishing.ReceivedAt, CompletedAtUtc = receivedAt, Location = context.Location,
                FishingCompletionSequence = completion, FishingItemOrdinal = index
            });
        }

        _activeFishing = null;
        Trim();
    }

    private void Trim()
    {
        while (_gathered.Count > MaximumRetainedEvents)
        {
            _gathered.Dequeue();
        }
    }

    private static TrackingZoneIdentity CreateZone(
        Dictionary<byte, object> parameters)
    {
        return JoinClusterResolver.ExtractZone(parameters);
    }

    private static object Get(
        Dictionary<byte, object> parameters,
        byte key)
    {
        return parameters.TryGetValue(key, out var value) ? value : null;
    }

    private sealed class FishingState(
        DateTimeOffset startedAt,
        long eventId,
        int usedFishingRod, long startedCaptureSequence, long? startedLoginSequence, DateTimeOffset receivedAt)
    {
        public DateTimeOffset StartedAt { get; } = startedAt;
        public long EventId { get; } = eventId;
        public int UsedFishingRod { get; } = usedFishingRod;
        public long StartedCaptureSequence { get; } = startedCaptureSequence;
        public long? StartedLoginSequence { get; } = startedLoginSequence;
        public DateTimeOffset ReceivedAt { get; } = receivedAt;
        public long CatchActionId { get; set; }
        public bool HasFishBitten { get; set; }
        public bool Succeeded { get; set; }
        public List<FishingItem> DiscoveredItems { get; } = [];
        public List<FishingItem> ConfirmedItems { get; } = [];
    }

    private sealed record FishingItem(int ItemIndex, int Quantity);
}
