namespace StatisticsAnalysisTool.Network.Tracking;

public enum TrackingLoggingEventKind
{
    Fame,
    Silver,
    FactionStanding,
    FactionPoints,
    Loot,
    Kill
}

public sealed record TrackingLoggingEvent(
    long Sequence,
    DateTimeOffset ObservedAt,
    TrackingLoggingEventKind Kind)
{
    public TrackingZoneIdentity Zone { get; init; }
    public Guid? CharacterGuid { get; init; }
    public string CharacterName { get; init; } = string.Empty;
    public AlbionServerLocation Server { get; init; }

    public long ObjectId { get; init; }
    public long TargetObjectId { get; init; }
    public long TotalValueInternal { get; init; }
    public long GainedValueInternal { get; init; }
    public long ZoneValueInternal { get; init; }
    public long PremiumValueInternal { get; init; }
    public long SatchelValueInternal { get; init; }
    public long GuildTaxInternal { get; init; }
    // Legacy diagnostic slot 6. Keep its wire meaning; v10 calculations use
    // SilverPacketTaxes, where slot 4 is cluster tax and slot 6 is alliance penalty.
    public long ClusterTaxInternal { get; init; }
    public int? SilverContractVersion { get; init; }
    public SilverTaxAmounts SilverPacketTaxes { get; init; }
    public SilverTaxAmounts AppliedSilverTaxes { get; init; }
    public long MultiplierInternal { get; init; }
    public long RankValueInternal { get; init; }
    public long PopulationBonusInternal { get; init; }
    public long RankPremiumValueInternal { get; init; }
    public bool IsPremium { get; init; }
    public bool IsLocalPlayerAction { get; init; }
    public bool IsPartyPlayerAction { get; init; }
    public bool IsBonusFactorActive { get; init; }
    public double BonusFactorPercent { get; init; }
    public int CityFaction { get; init; }

    public int ItemIndex { get; init; }
    public int Quantity { get; init; }
    public long EstimatedMarketValueInternal { get; init; }
    public bool IsSilverLoot { get; init; }
    public bool IsLootedFromMob { get; init; }
    public bool LootedByParty { get; init; }
    public bool LootedFromParty { get; init; }
    public string LootedByName { get; init; } = string.Empty;
    public string LootedByGuild { get; init; } = string.Empty;
    public string LootedByAlliance { get; init; } = string.Empty;
    public string LootedFromName { get; init; } = string.Empty;
    public string LootedFromGuild { get; init; } = string.Empty;
    public string LootedFromAlliance { get; init; } = string.Empty;

    public string DiedName { get; init; } = string.Empty;
    public string DiedGuild { get; init; } = string.Empty;
    public string KilledBy { get; init; } = string.Empty;
    public string KilledByGuild { get; init; } = string.Empty;
}

internal sealed class TrackingLoggingEventAccumulator
{
    private const int MaximumRetainedEvents = 8_192;
    private const int MaxTrackedPlayers = 4_096;
    private readonly Queue<TrackingLoggingEvent> _events = new();
    private readonly Func<string, bool> _isPartyMember;
    private readonly Func<long, bool> _isPartyMemberObject;
    private readonly Func<int, AlbionServerLocation, long>
        _getEstimatedMarketValueInternal;
    private readonly Dictionary<string, PlayerAffiliation> _players =
        new(StringComparer.Ordinal);
    private readonly Dictionary<long, DiscoveredLoggingItem>
        _discoveredItems = [];
    private readonly Dictionary<long, string> _identifiedBodies = [];
    private TrackingZoneIdentity _zone;
    private Guid? _characterGuid;
    private Guid? _characterInteractGuid;
    private long? _characterObjectId;
    private string _characterName = string.Empty;
    private AlbionServerLocation _server;
    private LoggingItemContainer _currentItemContainer;
    private long _latestSequence;

    public TrackingLoggingEventAccumulator(
        Func<string, bool> isPartyMember,
        Func<long, bool> isPartyMemberObject,
        Func<int, AlbionServerLocation, long>
            getEstimatedMarketValueInternal)
    {
        ArgumentNullException.ThrowIfNull(isPartyMember);
        ArgumentNullException.ThrowIfNull(isPartyMemberObject);
        ArgumentNullException.ThrowIfNull(getEstimatedMarketValueInternal);
        _isPartyMember = isPartyMember;
        _isPartyMemberObject = isPartyMemberObject;
        _getEstimatedMarketValueInternal =
            getEstimatedMarketValueInternal;
    }

    public long? LatestSequence =>
        _latestSequence == 0 ? null : _latestSequence;

    public IReadOnlyList<TrackingLoggingEvent> Snapshot()
    {
        return _events.ToArray();
    }

    public void SetCurrentServer(AlbionServerLocation server)
    {
        _server = server;
    }

    public void Add(EventPacket packet, DateTimeOffset observedAt,
        SilverTaxAmounts appliedSilverTaxes = null)
    {
        if ((EventCodes) packet.EventCode == EventCodes.NewCharacter)
        {
            RememberPlayer(packet.Parameters);
            return;
        }

        var loggingEvent = (EventCodes) packet.EventCode switch
        {
            EventCodes.NewSimpleItem
                or EventCodes.NewEquipmentItem
                or EventCodes.NewFurnitureItem
                or EventCodes.NewJournalItem
                or EventCodes.NewKillTrophyItem
                or EventCodes.NewLaborerItem =>
                RememberDiscoveredItem(packet.Parameters),
            EventCodes.NewLoot => RememberIdentifiedBody(packet.Parameters),
            EventCodes.AttachItemContainer =>
                SetCurrentItemContainer(packet.Parameters),
            EventCodes.UpdateFame => CreateFame(packet.Parameters, observedAt),
            EventCodes.TakeSilver => CreateSilver(packet.Parameters, observedAt) with
            {
                AppliedSilverTaxes = appliedSilverTaxes
            },
            EventCodes.UpdateFactionStanding =>
                CreateFactionStanding(packet.Parameters, observedAt),
            EventCodes.UpdateCurrency =>
                CreateFactionPoints(packet.Parameters, observedAt),
            EventCodes.OtherGrabbedLoot =>
                CreateLoot(packet.Parameters, observedAt),
            EventCodes.Died => CreateKill(packet.Parameters, observedAt),
            _ => null
        };

        Enqueue(loggingEvent);
    }

    public void Add(RequestPacket packet, DateTimeOffset observedAt)
    {
        IReadOnlyList<TrackingLoggingEvent> loggingEvents =
            (OperationCodes) packet.OperationCode switch
            {
                OperationCodes.InventoryMoveItem =>
                    CreateMovedItem(packet.Parameters, observedAt),
                OperationCodes.InventoryMoveGivenItems =>
                    CreateMovedItems(packet.Parameters, observedAt),
                _ => []
            };

        foreach (var loggingEvent in loggingEvents)
        {
            Enqueue(loggingEvent);
        }
    }

    public void Add(ResponsePacket packet)
    {
        if ((OperationCodes) packet.OperationCode != OperationCodes.Join)
        {
            return;
        }

        _players.Clear();
        ClearLocalLootCorrelation();
        _characterGuid = TrackingPacketValueConverter.ToGuid(
            Get(packet.Parameters, 1));
        var objectId = Long(packet.Parameters, 0);
        _characterObjectId = objectId > 0 ? objectId : null;
        _characterInteractGuid = TrackingPacketValueConverter.ToGuid(
            Get(packet.Parameters, 54));
        var name = Text(Get(packet.Parameters, 2));
        _characterName = name;
        var guild = Text(Get(packet.Parameters, 58));
        var alliance = Text(Get(packet.Parameters, 79));
        if (!string.IsNullOrWhiteSpace(name))
        {
            _players[name] = new PlayerAffiliation(guild, alliance);
        }
    }

    public void SetCurrentZone(TrackingZoneIdentity zone)
    {
        _zone = zone;
    }

    public void OnMapChanged()
    {
        ClearLocalLootCorrelation();
    }

    private TrackingLoggingEvent RememberDiscoveredItem(
        Dictionary<byte, object> parameters)
    {
        var objectId = Long(parameters, 0);
        var itemIndex = Int(parameters, 1);
        if (objectId <= 0 || itemIndex <= 0
            || _discoveredItems.ContainsKey(objectId))
        {
            return null;
        }

        _discoveredItems[objectId] = new DiscoveredLoggingItem(
            objectId,
            itemIndex,
            Int(parameters, 2));
        return null;
    }

    private TrackingLoggingEvent RememberIdentifiedBody(
        Dictionary<byte, object> parameters)
    {
        var objectId = Long(parameters, 0);
        var bodyName = Text(Get(parameters, 3));
        if (objectId > 0 && !_identifiedBodies.ContainsKey(objectId))
        {
            _identifiedBodies[objectId] = bodyName;
        }

        return null;
    }

    private TrackingLoggingEvent SetCurrentItemContainer(
        Dictionary<byte, object> parameters)
    {
        _currentItemContainer = new LoggingItemContainer(
            Long(parameters, 0),
            TrackingPacketValueConverter.ToGuid(Get(parameters, 1)),
            ToLongs(Get(parameters, 3)));
        return null;
    }

    private IReadOnlyList<TrackingLoggingEvent> CreateMovedItem(
        Dictionary<byte, object> parameters,
        DateTimeOffset observedAt)
    {
        if (!TryGetCurrentBody(
                TrackingPacketValueConverter.ToGuid(Get(parameters, 1)),
                TrackingPacketValueConverter.ToGuid(Get(parameters, 4)),
                out var bodyName))
        {
            return [];
        }

        var slot = Int(parameters, 0);
        if (slot < 0 || slot >= _currentItemContainer.ItemObjectIds.Count)
        {
            return [];
        }

        var loggingEvent = CreateLocalLoot(
            _currentItemContainer.ItemObjectIds[slot],
            bodyName,
            observedAt);
        return loggingEvent is null ? [] : [loggingEvent];
    }

    private IReadOnlyList<TrackingLoggingEvent> CreateMovedItems(
        Dictionary<byte, object> parameters,
        DateTimeOffset observedAt)
    {
        if (!TryGetCurrentBody(
                TrackingPacketValueConverter.ToGuid(Get(parameters, 0)),
                TrackingPacketValueConverter.ToGuid(Get(parameters, 2)),
                out var bodyName))
        {
            return [];
        }

        var containerItems = _currentItemContainer.ItemObjectIds.ToHashSet();
        return ToLongs(Get(parameters, 4))
            .Distinct()
            .Where(containerItems.Contains)
            .Select(itemObjectId =>
                CreateLocalLoot(itemObjectId, bodyName, observedAt))
            .Where(loggingEvent => loggingEvent is not null)
            .ToArray();
    }

    private bool TryGetCurrentBody(
        Guid? containerGuid,
        Guid? interactGuid,
        out string bodyName)
    {
        bodyName = string.Empty;
        return _currentItemContainer is not null
               && containerGuid is not null
               && interactGuid is not null
               && _characterInteractGuid == interactGuid
               && _currentItemContainer.ContainerGuid == containerGuid
               && _identifiedBodies.TryGetValue(
                   _currentItemContainer.ObjectId,
                   out bodyName)
               && !string.IsNullOrWhiteSpace(_characterName)
               && !string.IsNullOrWhiteSpace(bodyName);
    }

    private TrackingLoggingEvent CreateLocalLoot(
        long itemObjectId,
        string bodyName,
        DateTimeOffset observedAt)
    {
        if (!_discoveredItems.TryGetValue(itemObjectId, out var item))
        {
            return null;
        }

        var lootedFromMob = bodyName.Contains("@MOB", StringComparison.Ordinal);
        var lootedBy = GetAffiliation(_characterName);
        var lootedFrom = GetAffiliation(bodyName);
        return Create(observedAt, TrackingLoggingEventKind.Loot) with
        {
            ObjectId = item.ObjectId,
            ItemIndex = item.ItemIndex,
            Quantity = item.Quantity,
            EstimatedMarketValueInternal =
                _getEstimatedMarketValueInternal(item.ItemIndex, _server),
            IsLootedFromMob = lootedFromMob,
            LootedByParty = _isPartyMember(_characterName),
            LootedFromParty = _isPartyMember(bodyName),
            LootedByName = _characterName,
            LootedByGuild = lootedBy.Guild,
            LootedByAlliance = lootedBy.Alliance,
            LootedFromName = lootedFromMob ? "MOB" : bodyName,
            LootedFromGuild = lootedFrom.Guild,
            LootedFromAlliance = lootedFrom.Alliance
        };
    }

    private void ClearLocalLootCorrelation()
    {
        _discoveredItems.Clear();
        _identifiedBodies.Clear();
        _currentItemContainer = null;
    }

    private TrackingLoggingEvent CreateFame(
        Dictionary<byte, object> parameters,
        DateTimeOffset observedAt)
    {
        var bonusFactor = TrackingPacketValueConverter.ToDouble(
            Get(parameters, 17));
        return Create(observedAt, TrackingLoggingEventKind.Fame) with
        {
            TotalValueInternal = Long(parameters, 1),
            GainedValueInternal = Long(parameters, 2),
            ZoneValueInternal = Long(parameters, 3),
            PremiumValueInternal = Bool(parameters, 5)
                ? Long(parameters, 2) / 2
                : 0,
            SatchelValueInternal = Long(parameters, 10),
            IsPremium = Bool(parameters, 5),
            IsBonusFactorActive = bonusFactor > 0,
            BonusFactorPercent = bonusFactor * 100d
        };
    }

    private TrackingLoggingEvent CreateSilver(
        Dictionary<byte, object> parameters,
        DateTimeOffset observedAt)
    {
        var objectId = Long(parameters, 0);
        return Create(observedAt, TrackingLoggingEventKind.Silver) with
        {
            ObjectId = objectId,
            TargetObjectId = Long(parameters, 2),
            GainedValueInternal = Long(parameters, 3),
            GuildTaxInternal = Long(parameters, 5),
            ClusterTaxInternal = Long(parameters, 6),
            SilverPacketTaxes = new SilverTaxAmounts(
                Long(parameters, 4), Long(parameters, 5), Long(parameters, 6)),
            SilverContractVersion = SilverYieldCalculator.ContractVersion,
            IsPremium = Bool(parameters, 7),
            // Retain the legacy raw missing-field value. The shared calculator
            // clamps zero to an effective multiplier of one, exactly as Windows.
            MultiplierInternal = Long(parameters, 8),
            IsLocalPlayerAction = _characterObjectId == objectId,
            IsPartyPlayerAction = _isPartyMemberObject(objectId)
        };
    }

    private TrackingLoggingEvent CreateFactionStanding(
        Dictionary<byte, object> parameters,
        DateTimeOffset observedAt)
    {
        return Create(observedAt, TrackingLoggingEventKind.FactionStanding)
            with
            {
                CityFaction = Int(parameters, 0),
                GainedValueInternal = Long(parameters, 1),
                PremiumValueInternal = Long(parameters, 2),
                TotalValueInternal = Long(parameters, 3)
            };
    }

    private TrackingLoggingEvent CreateFactionPoints(
        Dictionary<byte, object> parameters,
        DateTimeOffset observedAt)
    {
        return Create(observedAt, TrackingLoggingEventKind.FactionPoints)
            with
            {
                CityFaction = Int(parameters, 2),
                GainedValueInternal = Long(parameters, 3),
                RankValueInternal = Long(parameters, 4),
                PopulationBonusInternal = Long(parameters, 6),
                RankPremiumValueInternal = Long(parameters, 8),
                TotalValueInternal = Long(parameters, 9)
            };
    }

    private TrackingLoggingEvent CreateLoot(
        Dictionary<byte, object> parameters,
        DateTimeOffset observedAt)
    {
        var lootedFromName = Text(Get(parameters, 1));
        var lootedByName = Text(Get(parameters, 2));
        var lootedFromMob = lootedFromName.Contains(
            "@MOB",
            StringComparison.Ordinal);
        var lootedBy = GetAffiliation(lootedByName);
        var lootedFrom = GetAffiliation(lootedFromName);

        return Create(observedAt, TrackingLoggingEventKind.Loot) with
        {
            ItemIndex = Int(parameters, 4),
            Quantity = Int(parameters, 5),
            EstimatedMarketValueInternal =
                _getEstimatedMarketValueInternal(
                    Int(parameters, 4),
                    _server),
            IsSilverLoot = Bool(parameters, 3),
            IsLootedFromMob = lootedFromMob,
            LootedByParty = _isPartyMember(lootedByName),
            LootedFromParty = _isPartyMember(lootedFromName),
            LootedByName = lootedByName,
            LootedByGuild = lootedBy.Guild,
            LootedByAlliance = lootedBy.Alliance,
            LootedFromName = lootedFromMob ? "MOB" : lootedFromName,
            LootedFromGuild = lootedFrom.Guild,
            LootedFromAlliance = lootedFrom.Alliance
        };
    }

    private TrackingLoggingEvent CreateKill(
        Dictionary<byte, object> parameters,
        DateTimeOffset observedAt)
    {
        return Create(observedAt, TrackingLoggingEventKind.Kill) with
        {
            DiedName = Text(Get(parameters, 2)),
            DiedGuild = Text(Get(parameters, 3)),
            KilledBy = Text(Get(parameters, 10)),
            KilledByGuild = Text(Get(parameters, 11))
        };
    }

    private TrackingLoggingEvent Create(
        DateTimeOffset observedAt,
        TrackingLoggingEventKind kind)
    {
        return new TrackingLoggingEvent(++_latestSequence, observedAt, kind)
        {
            Zone = _zone,
            CharacterGuid = _characterGuid,
            CharacterName = _characterName,
            Server = _server
        };
    }

    private void Enqueue(TrackingLoggingEvent loggingEvent)
    {
        if (loggingEvent is null)
        {
            return;
        }

        _events.Enqueue(loggingEvent);
        while (_events.Count > MaximumRetainedEvents)
        {
            _events.Dequeue();
        }
    }

    private void RememberPlayer(Dictionary<byte, object> parameters)
    {
        var name = Text(Get(parameters, 1));
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        var guild = Text(Get(parameters, 8));
        var alliance = Text(Get(parameters, 51));
        var previous = GetAffiliation(name);
        if (_players.Count >= MaxTrackedPlayers && !_players.ContainsKey(name))
        {
            var localAffiliation = GetAffiliation(_characterName);
            _players.Clear();
            if (!string.IsNullOrWhiteSpace(_characterName))
            {
                _players[_characterName] = localAffiliation;
            }
        }

        _players[name] = new PlayerAffiliation(
            string.IsNullOrWhiteSpace(guild) ? previous.Guild : guild,
            string.IsNullOrWhiteSpace(alliance) ? previous.Alliance : alliance);
    }

    private PlayerAffiliation GetAffiliation(string name)
    {
        return !string.IsNullOrWhiteSpace(name)
               && _players.TryGetValue(name, out var affiliation)
            ? affiliation
            : PlayerAffiliation.Empty;
    }

    private static int Int(Dictionary<byte, object> parameters, byte key)
    {
        return TrackingPacketValueConverter.ToInt(Get(parameters, key));
    }

    private static long Long(Dictionary<byte, object> parameters, byte key)
    {
        return TrackingPacketValueConverter.ToLong(Get(parameters, key));
    }

    private static bool Bool(Dictionary<byte, object> parameters, byte key)
    {
        return TrackingPacketValueConverter.ToBool(Get(parameters, key));
    }

    private static string Text(object value)
    {
        return value?.ToString()?.Trim() ?? string.Empty;
    }

    private static object Get(Dictionary<byte, object> parameters, byte key)
    {
        return parameters.TryGetValue(key, out var value) ? value : null;
    }

    private static IReadOnlyList<long> ToLongs(object value)
    {
        if (value is not System.Collections.IEnumerable values
            || value is string)
        {
            return [];
        }

        var result = new List<long>();
        foreach (var item in values)
        {
            result.Add(TrackingPacketValueConverter.ToLong(item));
        }

        return result;
    }

    private sealed record PlayerAffiliation(string Guild, string Alliance)
    {
        public static PlayerAffiliation Empty { get; } = new(
            string.Empty,
            string.Empty);
    }

    private sealed record DiscoveredLoggingItem(
        long ObjectId,
        int ItemIndex,
        int Quantity);

    private sealed record LoggingItemContainer(
        long ObjectId,
        Guid? ContainerGuid,
        IReadOnlyList<long> ItemObjectIds);
}
