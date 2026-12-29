namespace StatisticsAnalysisTool.Network.Tracking;

public sealed class TrackingPacketAccumulator
{
    private readonly object _sync = new();
    private readonly Dictionary<short, long> _events = [];
    private readonly Dictionary<short, long> _requests = [];
    private readonly Dictionary<short, long> _responses = [];
    private readonly TrackingObservationAccumulator _observationAccumulator = new();
    private readonly TrackingSessionEventAccumulator _sessionEventAccumulator;
    private readonly TrackingDashboardLocationAccumulator _dashboardLocation = new();
    private readonly TrackingDashboardDungeonAccumulator _dashboardDungeon = new();
    private readonly TrackingDashboardCombatEntityAccumulator _dashboardCombatEntities = new();
    private readonly TrackingDashboardMobCacheAccumulator _dashboardMobCache = new();
    private readonly SilverTaxContext _silverTaxContext = new();
    private readonly TrackingChestEventAccumulator _chestEventAccumulator = new();
    private readonly TrackingRepairCostEventAccumulator _repairCostEventAccumulator = new();
    private readonly TrackingDashboardEconomyAccumulator _dashboardEconomy = new();
    private readonly TrackingDashboardLootAccumulator _dashboardLoot = new();
    private readonly TrackingEstimatedMarketValueAccumulator
        _estimatedMarketValueAccumulator = new();
    private readonly TrackingCurrentEstimatedPriceAccumulator _currentEstimatedPrices;
    private readonly TrackingGatheringEventAccumulator
        _gatheringEventAccumulator;
    private readonly TrackingCombatHealthEventAccumulator
        _combatHealthEventAccumulator;
    private readonly TrackingDungeonEventAccumulator
        _dungeonEventAccumulator;
    private readonly TrackingLoggingEventAccumulator
        _loggingEventAccumulator;
    private readonly TrackingPlayerTradeEventAccumulator
        _playerTradeEventAccumulator;
    private readonly TrackingTradeMailEventAccumulator
        _tradeMailEventAccumulator;
    private readonly TrackingMarketEventAccumulator
        _marketEventAccumulator;
    private readonly TrackingBuildingTradeEventAccumulator
        _buildingTradeEventAccumulator;
    private readonly TrackingGuildLogEventAccumulator
        _guildLogEventAccumulator = new();
    private readonly TrackingBlackMarketStatsEventAccumulator
        _blackMarketStatsEventAccumulator = new();
    private readonly TrackingStorageVaultEventAccumulator
        _storageVaultEventAccumulator = new();
    private readonly TrackingGoldMarketTradeEventAccumulator
        _goldMarketTradeEventAccumulator = new();
    private static readonly Dictionary<short, string> EventCodeNames = CreateCodeNameMap<EventCodes>();
    private static readonly Dictionary<short, string> OperationCodeNames = CreateCodeNameMap<OperationCodes>();
    private readonly Func<TrackingDashboardLocation> _dashboardLocationSnapshot;
    private long _totalRequests;
    private long _totalResponses;
    private long _totalEvents;
    private string _characterName;
    private Guid? _characterGuid;
    private Guid? _characterInteractGuid;
    private long? _characterObjectId;
    private AlbionServerLocation _serverLocation;
    private long _captureSequence;
    private readonly TrackingCharacterLifecycleAccumulator _characterLifecycle;

    public TrackingPacketAccumulator(
        Func<string, bool> isDungeonMap = null,
        int maximumRetainedPlayerTradeEvents =
            TrackingPlayerTradeEventAccumulator
                .DefaultMaximumRetainedEvents,
        int maximumRetainedTradeMailEvents =
            TrackingTradeMailEventAccumulator
                .DefaultMaximumRetainedEvents,
        int maximumRetainedMarketEvents =
            TrackingMarketEventAccumulator
                .DefaultMaximumRetainedEvents,
        int maximumRetainedBuildingTradeEvents =
            TrackingBuildingTradeEventAccumulator
                .DefaultMaximumRetainedEvents,
        int maximumRetainedCharacterLifecycleEvents = 8192,
        int maximumRetainedSessionEvents = 65_536,
        int maximumRetainedCurrentPriceEvents = CurrentEstimatedPriceIngress.MaximumRetainedEvents)
    {
        _dashboardLocationSnapshot = _dashboardLocation.Snapshot;
        if (maximumRetainedCurrentPriceEvents < 1 || maximumRetainedCurrentPriceEvents > CurrentEstimatedPriceIngress.MaximumRetainedEvents)
            throw new ArgumentOutOfRangeException(nameof(maximumRetainedCurrentPriceEvents));
        _currentEstimatedPrices = new(maximumRetainedCurrentPriceEvents);
        if (maximumRetainedCharacterLifecycleEvents < 1) throw new ArgumentOutOfRangeException(nameof(maximumRetainedCharacterLifecycleEvents));
        _characterLifecycle = new(maximumRetainedCharacterLifecycleEvents);
        if (maximumRetainedSessionEvents < 1) throw new ArgumentOutOfRangeException(nameof(maximumRetainedSessionEvents));
        _sessionEventAccumulator = new(maximumRetainedSessionEvents);
        _playerTradeEventAccumulator =
            new TrackingPlayerTradeEventAccumulator(
                maximumRetainedPlayerTradeEvents);
        _tradeMailEventAccumulator =
            new TrackingTradeMailEventAccumulator(
                maximumRetainedTradeMailEvents);
        _marketEventAccumulator =
            new TrackingMarketEventAccumulator(
                maximumRetainedMarketEvents);
        _buildingTradeEventAccumulator =
            new TrackingBuildingTradeEventAccumulator(
                maximumRetainedBuildingTradeEvents);
        _gatheringEventAccumulator = new TrackingGatheringEventAccumulator(
            _estimatedMarketValueAccumulator);
        _combatHealthEventAccumulator =
            new TrackingCombatHealthEventAccumulator(
                combatEvent => CombatHealthEventAdded?.Invoke(combatEvent),
                lifecycleEvent =>
                    CombatLifecycleEventAdded?.Invoke(lifecycleEvent));
        _dungeonEventAccumulator = new TrackingDungeonEventAccumulator(
            characterGuids =>
                _combatHealthEventAccumulator.IsAnyPartyMember(
                    characterGuids),
            isDungeonMap ?? (_ => true));
        _loggingEventAccumulator = new TrackingLoggingEventAccumulator(
            name => _combatHealthEventAccumulator.IsPartyMember(name),
            objectId =>
                _combatHealthEventAccumulator.IsPartyMember(objectId),
            (itemIndex, server) =>
                _estimatedMarketValueAccumulator
                    .GetNearestToAverageInternal(itemIndex, server));
    }

    public long LatestCaptureSequence => Volatile.Read(ref _captureSequence);

    public event Action<TrackingCombatHealthEvent> CombatHealthEventAdded;
    public event Action<TrackingCombatLifecycleEvent>
        CombatLifecycleEventAdded;

    public long EventCount
    {
        get
        {
            lock (_sync)
            {
                return _events.Values.Sum();
            }
        }
    }

    public long RequestCount
    {
        get
        {
            lock (_sync)
            {
                return _requests.Values.Sum();
            }
        }
    }

    public long ResponseCount
    {
        get
        {
            lock (_sync)
            {
                return _responses.Values.Sum();
            }
        }
    }

    public IReadOnlyList<TrackingPacketCodeCount> Events
    {
        get
        {
            lock (_sync)
            {
                return ToCounts(_events, FormatEventCode);
            }
        }
    }

    public IReadOnlyList<TrackingPacketCodeCount> Requests
    {
        get
        {
            lock (_sync)
            {
                return ToCounts(_requests, FormatOperationCode);
            }
        }
    }

    public IReadOnlyList<TrackingPacketCodeCount> Responses
    {
        get
        {
            lock (_sync)
            {
                return ToCounts(_responses, FormatOperationCode);
            }
        }
    }

    public IReadOnlyList<TrackingObservationSummary> Observations
    {
        get
        {
            lock (_sync)
            {
                return _observationAccumulator.Observations;
            }
        }
    }

    public IReadOnlyList<TrackingFeatureSignal> FeatureSignals
    {
        get
        {
            lock (_sync)
            {
                return _observationAccumulator.FeatureSignals;
            }
        }
    }

    public void Add(EventPacket packet, DateTimeOffset? observedAt = null, DateTimeOffset? receivedAt = null,
        CurrentPriceHandlerEvidence currentPriceHandlerEvidence = null)
    {
        lock (_sync)
        {
            var timestamp = observedAt ?? DateTimeOffset.UtcNow;
            _captureSequence++;
            // Preserve current attempts before unrelated legacy parsing can throw. Receipt is never Add-clock proof.
            _currentEstimatedPrices.Add(packet, _captureSequence, timestamp,
                receivedAt ?? (observedAt is null ? timestamp : (DateTimeOffset?)null), _serverLocation, currentPriceHandlerEvidence);
            SetGatheringSessionContext();
            _dashboardCombatEntities.Add(packet, _captureSequence,
                receivedAt ?? (observedAt is null ? timestamp : (DateTimeOffset?)null));
            _dashboardMobCache.Add(packet, _captureSequence,
                receivedAt ?? (observedAt is null ? timestamp : (DateTimeOffset?)null));
            _dashboardDungeon.Add(packet, _captureSequence, _dashboardLocation.Snapshot(), receivedAt ?? timestamp);
            var isTakeSilver = (EventCodes)packet.EventCode == EventCodes.TakeSilver;
            var silverTaxes = isTakeSilver ? ResolveSilverTaxes(packet.Parameters) : null;
            var observations = isTakeSilver && silverTaxes is null
                ? [] : PacketObservationExtractor.Extract(packet, silverTaxes);
            Increment(_events, packet.EventCode);
            _totalEvents++;
            _observationAccumulator.Add(observations);
            _sessionEventAccumulator.Add(observations, timestamp, captureSequence: _captureSequence,
                receivedAt: receivedAt ?? (observedAt is null ? timestamp : (DateTimeOffset?)null),
                dashboardLocation: _dashboardLocationSnapshot,
                afterDungeonEventSequence: _dungeonEventAccumulator.LatestSequence ?? 0);
            _chestEventAccumulator.Add(packet, timestamp);
            _repairCostEventAccumulator.Add(packet, timestamp);
            if (_dashboardEconomy.Add(packet) is { } economy)
                _sessionEventAccumulator.AddEconomy(economy, timestamp,
                    receivedAt ?? (observedAt is null ? timestamp : (DateTimeOffset?)null), _captureSequence,
                    _dashboardLocation.Snapshot(), _dungeonEventAccumulator.LatestSequence ?? 0);
            _estimatedMarketValueAccumulator.Add(
                packet,
                timestamp,
                _serverLocation, _captureSequence);
            _gatheringEventAccumulator.Add(packet, timestamp, receivedAt ?? timestamp);
            var mobs = TrackingDashboardMobs.Parse(packet);
            _sessionEventAccumulator.AddMobs(mobs is null ? null : mobs with
                { BeforeCombatLifecycleEventSequence = _combatHealthEventAccumulator.LatestLifecycleSequence ?? 0,
                    AfterDashboardMobCacheEventSequence = _dashboardMobCache.LatestSequence }, timestamp,
                receivedAt ?? (observedAt is null ? timestamp : (DateTimeOffset?)null), _captureSequence,
                _dashboardLocation.Snapshot(), _dungeonEventAccumulator.LatestSequence ?? 0);
            _dungeonEventAccumulator.Add(
                packet,
                timestamp,
                _sessionEventAccumulator.LatestSequence,
                _captureSequence);
            _sessionEventAccumulator.AddLoot(_dashboardLoot.Add(packet), timestamp,
                receivedAt ?? (observedAt is null ? timestamp : (DateTimeOffset?)null), _captureSequence,
                _dashboardLocation.Snapshot(), _dungeonEventAccumulator.LatestSequence ?? 0);
            _combatHealthEventAccumulator.Add(packet, timestamp);
            var combat = DashboardCombatRules.Parse(packet);
            _sessionEventAccumulator.AddCombat(combat is null ? null : combat with
                { AfterCombatLifecycleEventSequence = _combatHealthEventAccumulator.LatestLifecycleSequence ?? 0,
                    AfterDashboardCombatEntityEventSequence = _dashboardCombatEntities.LatestSequence }, timestamp,
                receivedAt ?? (observedAt is null ? timestamp : (DateTimeOffset?)null), _captureSequence,
                _dashboardLocation.Snapshot(), _dungeonEventAccumulator.LatestSequence ?? 0);
            _loggingEventAccumulator.Add(packet, timestamp, silverTaxes);
            _playerTradeEventAccumulator.Add(packet, timestamp);
            _buildingTradeEventAccumulator.Add(
                packet,
                timestamp,
                _sessionEventAccumulator.CurrentZone,
                _characterObjectId);
            _storageVaultEventAccumulator.Add(
                packet,
                _captureSequence,
                timestamp,
                receivedAt ?? timestamp,
                _serverLocation,
                _sessionEventAccumulator.CurrentZone);
        }
    }

    public void Add(RequestPacket packet, DateTimeOffset? observedAt = null, DateTimeOffset? receivedAt = null)
    {
        lock (_sync)
        {
            var timestamp = observedAt ?? DateTimeOffset.UtcNow;
            _captureSequence++;
            switch ((OperationCodes) packet.OperationCode)
            {
                case OperationCodes.LogoutStart: _characterLifecycle.BeginLogout(receivedAt ?? timestamp); break;
                case OperationCodes.LogoutCancel: _characterLifecycle.CancelLogout(); break;
            }
            SetGatheringSessionContext();
            var observations = PacketObservationExtractor.Extract(packet);
            _dashboardDungeon.Add(packet, _captureSequence, _dashboardLocation.Snapshot(), receivedAt ?? timestamp);
            Increment(_requests, packet.OperationCode);
            _totalRequests++;
            _observationAccumulator.Add(observations);
            _sessionEventAccumulator.Add(observations, timestamp, captureSequence: _captureSequence,
                receivedAt: receivedAt ?? (observedAt is null ? timestamp : (DateTimeOffset?)null),
                dashboardLocation: _dashboardLocationSnapshot,
                afterDungeonEventSequence: _dungeonEventAccumulator.LatestSequence ?? 0);
            _repairCostEventAccumulator.Add(packet);
            _dashboardEconomy.Add(packet);
            _gatheringEventAccumulator.Add(packet, timestamp, receivedAt ?? timestamp);
            _dungeonEventAccumulator.Add(
                packet,
                timestamp,
                _sessionEventAccumulator.LatestSequence,
                _captureSequence);
            _sessionEventAccumulator.AddLoot(_dashboardLoot.Add(packet), timestamp,
                receivedAt ?? (observedAt is null ? timestamp : (DateTimeOffset?)null), _captureSequence,
                _dashboardLocation.Snapshot(), _dungeonEventAccumulator.LatestSequence ?? 0);
            _loggingEventAccumulator.Add(packet, timestamp);
            _marketEventAccumulator.Add(
                packet,
                timestamp,
                _sessionEventAccumulator.CurrentZone);
            _buildingTradeEventAccumulator.Add(
                packet,
                timestamp,
                _sessionEventAccumulator.CurrentZone,
                _characterObjectId);
            _guildLogEventAccumulator.Add(
                packet,
                _captureSequence,
                timestamp,
                receivedAt ?? timestamp,
                _serverLocation,
                CreateCurrentPlayer());
            _blackMarketStatsEventAccumulator.Add(
                packet,
                _captureSequence,
                timestamp,
                receivedAt ?? timestamp,
                _serverLocation,
                _sessionEventAccumulator.CurrentZone);
        }
    }

    public void Add(ResponsePacket packet, DateTimeOffset? observedAt = null, DateTimeOffset? receivedAt = null)
    {
        lock (_sync)
        {
            _captureSequence++;
            var timestamp = observedAt ?? DateTimeOffset.UtcNow;
            _dashboardLocation.Add(packet, receivedAt ?? (observedAt is null ? timestamp : (DateTimeOffset?)null));
            _dashboardCombatEntities.Add(packet, _captureSequence,
                receivedAt ?? (observedAt is null ? timestamp : (DateTimeOffset?)null));
            _dashboardMobCache.Add(packet, _captureSequence,
                receivedAt ?? (observedAt is null ? timestamp : (DateTimeOffset?)null));
            _dashboardDungeon.Add(packet, _captureSequence, _dashboardLocation.Snapshot(), receivedAt ?? timestamp);
            var observations = PacketObservationExtractor.Extract(packet);
            Increment(_responses, packet.OperationCode);
            _totalResponses++;
            _observationAccumulator.Add(observations);
            UpdateCharacterIdentity(observations);
            _sessionEventAccumulator.SetCurrentPlayer(
                CreateCurrentPlayer(),
                _characterGuid,
                _serverLocation);
            _repairCostEventAccumulator.Add(packet);
            _dashboardEconomy.Add(packet);
            _dashboardLoot.Add(packet);
            _gatheringEventAccumulator.Add(packet);
            var isMapChange = observations.Any(x =>
                x.Kind == TrackingObservationKind.Cluster
                && x.Name == "join_response");
            var mapBaseline = isMapChange
                ? TrackingSessionSummary.FromObservations(_observationAccumulator.Observations)
                : null;
            if (isMapChange)
            {
                _chestEventAccumulator.OnMapChanged();
                _dungeonEventAccumulator.OnMapChanged();
                _loggingEventAccumulator.OnMapChanged();
                _storageVaultEventAccumulator.OnZoneReset(
                    _captureSequence,
                    timestamp,
                    receivedAt ?? timestamp,
                    _serverLocation,
                    _sessionEventAccumulator.CurrentZone);
            }

            _sessionEventAccumulator.Add(
                observations,
                timestamp,
                mapBaseline,
                _captureSequence, receivedAt ?? (observedAt is null ? timestamp : (DateTimeOffset?)null),
                _dashboardLocationSnapshot, _dungeonEventAccumulator.LatestSequence ?? 0);
            if (isMapChange)
            {
                var rawPlayer = new TrackingPlayerIdentity(_characterName, _serverLocation)
                { CharacterGuid = _characterGuid, ObjectId = _characterObjectId };
                _characterLifecycle.Join(CreateCurrentPlayer(), rawPlayer, _sessionEventAccumulator.CurrentZone,
                    _captureSequence, timestamp, receivedAt ?? timestamp);
            }
            SetGatheringSessionContext();
            _combatHealthEventAccumulator.Add(packet, timestamp);
            _loggingEventAccumulator.Add(packet);
            _playerTradeEventAccumulator.Add(packet, timestamp);
            _tradeMailEventAccumulator.Add(packet, timestamp);
            _marketEventAccumulator.Add(
                packet,
                timestamp,
                _sessionEventAccumulator.CurrentZone);
            _buildingTradeEventAccumulator.Add(
                packet,
                timestamp,
                _sessionEventAccumulator.CurrentZone,
                _characterObjectId);
            _guildLogEventAccumulator.Add(
                packet,
                _captureSequence,
                timestamp,
                receivedAt ?? timestamp,
                _serverLocation,
                CreateCurrentPlayer());
            _blackMarketStatsEventAccumulator.Add(
                packet,
                _captureSequence,
                timestamp,
                receivedAt ?? timestamp,
                _serverLocation,
                _sessionEventAccumulator.CurrentZone);
            _goldMarketTradeEventAccumulator.Add(
                packet,
                _captureSequence,
                timestamp,
                receivedAt ?? timestamp,
                _serverLocation,
                _sessionEventAccumulator.CurrentZone);
            _loggingEventAccumulator.SetCurrentZone(
                _sessionEventAccumulator.CurrentZone);
            _dungeonEventAccumulator.SetCurrentContext(
                _sessionEventAccumulator.CurrentZone,
                _characterName,
                _characterGuid,
                _characterInteractGuid,
                _serverLocation);
        }
    }

    public void SetCurrentServer(AlbionServerLocation serverLocation)
    {
        lock (_sync)
        {
            _serverLocation = serverLocation;
            _sessionEventAccumulator.SetCurrentPlayer(
                CreateCurrentPlayer(),
                _characterGuid,
                serverLocation);
            _chestEventAccumulator.SetCurrentServer(serverLocation);
            _repairCostEventAccumulator.SetCurrentServer(serverLocation);
            _gatheringEventAccumulator.SetCurrentServer(serverLocation);
            _loggingEventAccumulator.SetCurrentServer(serverLocation);
            _dungeonEventAccumulator.SetCurrentContext(
                _sessionEventAccumulator.CurrentZone,
                _characterName,
                _characterGuid,
                _characterInteractGuid,
                serverLocation);
        }
    }

    public TrackingPacketSnapshot CreateSnapshot(DateTimeOffset? createdAt = null)
    {
        lock (_sync)
        {
            return CreateSnapshotCore(createdAt ?? DateTimeOffset.UtcNow);
        }
    }

    public void ObserveServerPacket(DateTimeOffset receivedAt)
    {
        lock (_sync) _characterLifecycle.ObserveServerPacket(receivedAt);
    }

    public void AdvanceCharacterLifecycle(DateTimeOffset now)
    {
        lock (_sync)
        {
            if (_characterLifecycle.CanConfirm(now))
            {
                _characterLifecycle.Confirm(++_captureSequence, now);
                SetGatheringSessionContext();
            }
        }
    }

    public void CancelCharacterLogoutDetection()
    {
        lock (_sync) _characterLifecycle.CancelLogout();
    }

    private void SetGatheringSessionContext() => _gatheringEventAccumulator.SetSessionContext(
        _characterLifecycle.Latest, _captureSequence, _serverLocation, _sessionEventAccumulator.CurrentZone);

    public TResult WithSnapshot<TResult>(
        Func<TrackingPacketSnapshot, TResult> operation,
        DateTimeOffset? createdAt = null)
    {
        ArgumentNullException.ThrowIfNull(operation);

        lock (_sync)
        {
            return operation(
                CreateSnapshotCore(createdAt ?? DateTimeOffset.UtcNow));
        }
    }

    private TrackingPacketSnapshot CreateSnapshotCore(
        DateTimeOffset snapshotCreatedAt)
    {
        var observations = _observationAccumulator.Observations;

        return new TrackingPacketSnapshot(
            snapshotCreatedAt,
            _totalRequests,
            _totalResponses,
            _totalEvents,
            ToCounts(_requests, FormatOperationCode),
            ToCounts(_responses, FormatOperationCode),
            ToCounts(_events, FormatEventCode),
            observations,
            _observationAccumulator.FeatureSignals)
        {
            LatestCaptureSequence = _captureSequence,
            CharacterLifecycleEvents = _characterLifecycle.Snapshot(),
            LatestCharacterLifecycleSequence = _characterLifecycle.LatestSequence,
            LatestCharacterLifecycleEvent = _characterLifecycle.Latest,
            SessionEvents = _sessionEventAccumulator.Snapshot(snapshotCreatedAt),
            LatestSessionEventSequence = _sessionEventAccumulator.LatestSequence,
            ChestEvents = _chestEventAccumulator.Snapshot(),
            LatestChestEventSequence = _chestEventAccumulator.LatestSequence,
            RepairCostEvents = _repairCostEventAccumulator.Snapshot(),
            LatestRepairCostEventSequence = _repairCostEventAccumulator.LatestSequence,
            GatheringEvents = _gatheringEventAccumulator.Snapshot(),
            LatestGatheringEventSequence = _gatheringEventAccumulator.LatestSequence,
            FishingCompletions = _gatheringEventAccumulator.CompletionSnapshot(),
            LatestFishingCompletionSequence = _gatheringEventAccumulator.LatestCompletionSequence,
            EstimatedMarketValueEvents =
                _estimatedMarketValueAccumulator.Snapshot(),
            LatestEstimatedMarketValueEventSequence =
                _estimatedMarketValueAccumulator.LatestSequence,
            CurrentEstimatedPriceContractVersion = CurrentEstimatedPriceIngress.ContractVersion,
            CurrentEstimatedPriceEvents = _currentEstimatedPrices.Snapshot(),
            LatestCurrentEstimatedPriceSequence = _currentEstimatedPrices.LatestSequence,
            CombatHealthEvents = _combatHealthEventAccumulator.Snapshot(),
            LatestCombatHealthEventSequence =
                _combatHealthEventAccumulator.LatestSequence,
            CombatLifecycleEvents =
                _combatHealthEventAccumulator.LifecycleSnapshot(),
            LatestCombatLifecycleEventSequence =
                _combatHealthEventAccumulator.LatestLifecycleSequence,
            DashboardCombatEntityEvents = _dashboardCombatEntities.Snapshot(),
            LatestDashboardCombatEntityEventSequence = _dashboardCombatEntities.LatestSequence,
            DashboardMobCacheEvents = _dashboardMobCache.Snapshot(),
            LatestDashboardMobCacheEventSequence = _dashboardMobCache.LatestSequence,
            DungeonEvents = _dungeonEventAccumulator.Snapshot(),
            DashboardDungeonEvents = _dashboardDungeon.Snapshot(),
            LatestDashboardDungeonEventSequence = _dashboardDungeon.LatestSequence,
            LatestDungeonEventSequence =
                _dungeonEventAccumulator.LatestSequence,
            LoggingEvents = _loggingEventAccumulator.Snapshot(),
            LatestLoggingEventSequence =
                _loggingEventAccumulator.LatestSequence,
            PlayerTradeEvents = _playerTradeEventAccumulator.Snapshot(),
            LatestPlayerTradeEventSequence =
                _playerTradeEventAccumulator.LatestSequence,
            TradeMailEvents = _tradeMailEventAccumulator.Snapshot(),
            LatestTradeMailEventSequence =
                _tradeMailEventAccumulator.LatestSequence,
            MarketEvents = _marketEventAccumulator.Snapshot(),
            LatestMarketEventSequence =
                _marketEventAccumulator.LatestSequence,
            BuildingTradeEvents =
                _buildingTradeEventAccumulator.Snapshot(),
            LatestBuildingTradeEventSequence =
                _buildingTradeEventAccumulator.LatestSequence,
            GuildLogEvents = _guildLogEventAccumulator.Snapshot(),
            LatestGuildLogEventSequence = _guildLogEventAccumulator.LatestSequence,
            BlackMarketStatsEvents = _blackMarketStatsEventAccumulator.Snapshot(),
            LatestBlackMarketStatsEventSequence = _blackMarketStatsEventAccumulator.LatestSequence,
            StorageVaultEvents = _storageVaultEventAccumulator.Snapshot(),
            LatestStorageVaultEventSequence = _storageVaultEventAccumulator.LatestSequence,
            GoldMarketTradeEvents = _goldMarketTradeEventAccumulator.Snapshot(),
            LatestGoldMarketTradeEventSequence = _goldMarketTradeEventAccumulator.LatestSequence,
            DetectedServer = _serverLocation,
            CurrentPlayer = CreateCurrentPlayer(),
            CurrentZone = _sessionEventAccumulator.CurrentZone,
            LatestZoneTransition = _sessionEventAccumulator.LatestZoneTransition,
            Session = TrackingSessionSummary.FromObservations(observations)
        };
    }

    private TrackingPlayerIdentity CreateCurrentPlayer()
    {
        return string.IsNullOrWhiteSpace(_characterName)
               || _serverLocation == AlbionServerLocation.Unknown
            ? null
            : new TrackingPlayerIdentity(_characterName, _serverLocation)
            {
                CharacterGuid = _characterGuid,
                ObjectId = _characterObjectId
            };
    }

    private SilverTaxAmounts ResolveSilverTaxes(Dictionary<byte, object> parameters)
    {
        long Value(byte index) => TrackingPacketValueConverter.ToLong(
            parameters.GetValueOrDefault(index));
        var objectId = Value(0);
        return _silverTaxContext.Resolve(
            Value(3),
            new SilverTaxAmounts(Value(4), Value(5), Value(6)),
            objectId > 0 && _characterObjectId == objectId,
            objectId > 0 && _combatHealthEventAccumulator.IsPartyMember(objectId),
            objectId == Value(2));
    }

    private void UpdateCharacterIdentity(IEnumerable<TrackingObservation> observations)
    {
        var join = observations.FirstOrDefault(x =>
            x.Kind == TrackingObservationKind.Cluster
            && x.Name == "join_response");
        if (join?.Properties is null)
        {
            return;
        }

        if (join.Properties.TryGetValue(
                "character_name",
                out var characterName))
        {
            // Join overwrites LocalUserData.Username verbatim, even when blank.
            // Never let a new invalid login borrow the previous character name.
            _characterName = characterName?.ToString();
        }

        if (join.Properties.TryGetValue("character_guid", out var characterGuid))
        {
            _characterGuid = TrackingPacketValueConverter.ToGuid(characterGuid);
        }

        if (join.Properties.TryGetValue("user_object_id", out var objectId))
        {
            var valueObjectId =
                TrackingPacketValueConverter.ToLong(objectId);
            _characterObjectId = valueObjectId > 0 ? valueObjectId : null;
        }

        if (join.Properties.TryGetValue(
                "interact_guid",
                out var interactGuid))
        {
            _characterInteractGuid =
                TrackingPacketValueConverter.ToGuid(interactGuid);
        }
    }

    private static void Increment(Dictionary<short, long> values, short code)
    {
        values[code] = values.GetValueOrDefault(code) + 1;
    }

    private static IReadOnlyList<TrackingPacketCodeCount> ToCounts(
        Dictionary<short, long> values,
        Func<short, string> nameFormatter)
    {
        return values
            .OrderByDescending(x => x.Value)
            .ThenBy(x => x.Key)
            .Select(x => new TrackingPacketCodeCount(x.Key, x.Value, nameFormatter(x.Key)))
            .ToArray();
    }

    private static Dictionary<short, string> CreateCodeNameMap<TEnum>()
        where TEnum : struct, Enum
    {
        var map = new Dictionary<short, string>();
        foreach (var value in Enum.GetValues<TEnum>())
        {
            var code = Convert.ToInt16(value);
            map.TryAdd(code, value.ToString());
        }

        return map;
    }

    private static string FormatEventCode(short code)
    {
        return EventCodeNames.GetValueOrDefault(code);
    }

    private static string FormatOperationCode(short code)
    {
        return OperationCodeNames.GetValueOrDefault(code);
    }
}
