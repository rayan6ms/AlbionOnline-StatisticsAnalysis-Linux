namespace StatisticsAnalysisTool.Network.Tracking;

public enum TrackingDungeonEventKind
{
    RandomDungeonExitDiscovered,
    MobDiscovered,
    PointOfInterestDiscovered,
    PointOfInterestOpened,
    LocalPlayerLootedItem,
    PlayerDied,
    ExpeditionCheckPointUpdated,
    BrecilienStandingGained
}

public enum TrackingDungeonCheckPointStatus
{
    Unknown,
    Active,
    Done
}

public sealed record TrackingWorldPosition(float X, float Y);

public sealed record TrackingDungeonEvent(
    long Sequence,
    DateTimeOffset ObservedAt,
    TrackingDungeonEventKind Kind,
    long AfterSessionEventSequence)
{
    public TrackingZoneIdentity Zone { get; init; }
    public Guid? CharacterGuid { get; init; }
    public AlbionServerLocation Server { get; init; }
    public long ObjectId { get; init; }
    public int MobIndex { get; init; }
    public double HitPointsMax { get; init; }
    public string UniqueName { get; init; } = string.Empty;
    public string DungeonType { get; init; } = string.Empty;
    public long? CaptureSequence { get; init; }
    public IReadOnlyList<Guid> AllowedToOpen { get; init; } = [];
    public bool OpenedByParty { get; init; }
    public bool IsChestOpened { get; init; } = true;
    public double LootFactor { get; init; }
    public int ChestRarity { get; init; }
    public TrackingWorldPosition SourceExitPosition { get; init; }
    public int Level { get; init; } = -1;
    public bool IsAlreadyEntered { get; init; }
    public long ContainerObjectId { get; init; }
    public Guid? ContainerGuid { get; init; }
    public int ItemIndex { get; init; }
    public int Quantity { get; init; }
    public long EstimatedMarketValueInternal { get; init; }
    public DateTimeOffset? ItemDiscoveredAt { get; init; }
    public string LocalPlayerName { get; init; } = string.Empty;
    public string DiedName { get; init; } = string.Empty;
    public string KilledBy { get; init; } = string.Empty;
    public string KilledByGuild { get; init; } = string.Empty;
    public TrackingDungeonCheckPointStatus CheckPointStatus { get; init; }
    public long StandingPointsInternal { get; init; }
}

internal sealed class TrackingDungeonEventAccumulator
{
    private const int MaximumRetainedEvents = 8192;
    private readonly Queue<TrackingDungeonEvent> _events = new();
    private readonly Func<IReadOnlyList<Guid>, bool> _isAnyPartyMember;
    private readonly Func<string, bool> _isDungeonMap;
    private readonly Dictionary<long, DiscoveredDungeonItem>
        _discoveredItems = [];
    private TrackingZoneIdentity _currentZone;
    private string _characterName = string.Empty;
    private Guid? _characterGuid;
    private Guid? _characterInteractGuid;
    private AlbionServerLocation _server;
    private DungeonItemContainer _currentItemContainer;
    private long _latestSequence;

    public TrackingDungeonEventAccumulator(
        Func<IReadOnlyList<Guid>, bool> isAnyPartyMember,
        Func<string, bool> isDungeonMap)
    {
        ArgumentNullException.ThrowIfNull(isAnyPartyMember);
        ArgumentNullException.ThrowIfNull(isDungeonMap);
        _isAnyPartyMember = isAnyPartyMember;
        _isDungeonMap = isDungeonMap;
    }

    public long? LatestSequence =>
        _latestSequence == 0 ? null : _latestSequence;

    public void Add(
        EventPacket packet,
        DateTimeOffset observedAt,
        long afterSessionEventSequence,
        long? captureSequence = null)
    {
        var dungeonEvent = (EventCodes) packet.EventCode switch
        {
            EventCodes.NewSimpleItem
                or EventCodes.NewEquipmentItem
                or EventCodes.NewFurnitureItem
                or EventCodes.NewJournalItem
                or EventCodes.NewKillTrophyItem
                or EventCodes.NewLaborerItem =>
                RememberDiscoveredItem(packet.Parameters, observedAt),
            EventCodes.AttachItemContainer =>
                SetCurrentItemContainer(packet.Parameters),
            EventCodes.NewRandomDungeonExit =>
                CreateRandomDungeonExit(
                    packet.Parameters,
                    observedAt,
                    afterSessionEventSequence),
            EventCodes.NewMob =>
                CreateMob(
                    packet.Parameters,
                    observedAt,
                    afterSessionEventSequence),
            EventCodes.NewLootChest =>
                CreatePointOfInterest(
                    packet.Parameters,
                    observedAt,
                    afterSessionEventSequence,
                    3),
            EventCodes.NewShrine =>
                CreatePointOfInterest(
                    packet.Parameters,
                    observedAt,
                    afterSessionEventSequence,
                    3),
            EventCodes.NewHellDungeonRoomShrineObject =>
                CreatePointOfInterest(
                    packet.Parameters,
                    observedAt,
                    afterSessionEventSequence,
                    4),
            EventCodes.UpdateLootChest =>
                CreatePointOfInterestOpened(
                    packet.Parameters,
                    observedAt,
                    afterSessionEventSequence),
            EventCodes.Died =>
                CreatePlayerDied(
                    packet.Parameters,
                    observedAt,
                    afterSessionEventSequence),
            EventCodes.NewExpeditionCheckPoint =>
                CreateExpeditionCheckPoint(
                    packet.Parameters,
                    observedAt,
                    afterSessionEventSequence),
            EventCodes.UpdateStanding =>
                CreateBrecilienStanding(
                    packet.Parameters,
                    observedAt,
                    afterSessionEventSequence),
            _ => null
        };

        Enqueue(dungeonEvent is null || captureSequence is null
            ? dungeonEvent
            : dungeonEvent with { CaptureSequence = captureSequence });
    }

    public void Add(
        RequestPacket packet,
        DateTimeOffset observedAt,
        long afterSessionEventSequence,
        long? captureSequence = null)
    {
        IReadOnlyList<TrackingDungeonEvent> dungeonEvents =
            (OperationCodes) packet.OperationCode switch
            {
                OperationCodes.InventoryMoveItem =>
                    CreateMovedItem(
                        packet.Parameters,
                        observedAt,
                        afterSessionEventSequence),
                OperationCodes.InventoryMoveGivenItems =>
                    CreateMovedItems(
                        packet.Parameters,
                        observedAt,
                        afterSessionEventSequence),
                _ => []
            };

        foreach (var dungeonEvent in dungeonEvents)
        {
            Enqueue(captureSequence is null
                ? dungeonEvent
                : dungeonEvent with { CaptureSequence = captureSequence });
        }
    }

    public void SetCurrentContext(
        TrackingZoneIdentity currentZone,
        string characterName,
        Guid? characterGuid,
        Guid? characterInteractGuid,
        AlbionServerLocation server)
    {
        if (_currentZone != currentZone
            || _characterGuid != characterGuid
            || _characterInteractGuid != characterInteractGuid)
        {
            _discoveredItems.Clear();
            _currentItemContainer = null;
        }

        _currentZone = currentZone;
        _characterName = characterName?.Trim() ?? string.Empty;
        _characterGuid = characterGuid;
        _characterInteractGuid = characterInteractGuid;
        _server = server;
    }

    public void OnMapChanged()
    {
        _discoveredItems.Clear();
        _currentItemContainer = null;
    }

    public IReadOnlyList<TrackingDungeonEvent> Snapshot()
    {
        return _events.ToArray();
    }

    private TrackingDungeonEvent RememberDiscoveredItem(
        Dictionary<byte, object> parameters,
        DateTimeOffset observedAt)
    {
        var objectId =
            TrackingPacketValueConverter.ToLong(Get(parameters, 0));
        var itemIndex =
            TrackingPacketValueConverter.ToInt(Get(parameters, 1));
        if (objectId <= 0
            || itemIndex <= 0
            || _currentZone is null
            || !_isDungeonMap(_currentZone.MapIndex)
            || _discoveredItems.ContainsKey(objectId))
        {
            return null;
        }

        _discoveredItems[objectId] = new DiscoveredDungeonItem(
            objectId,
            itemIndex,
            TrackingPacketValueConverter.ToInt(Get(parameters, 2)),
            TrackingPacketValueConverter.ToLong(Get(parameters, 4)),
            observedAt);
        return null;
    }

    private TrackingDungeonEvent SetCurrentItemContainer(
        Dictionary<byte, object> parameters)
    {
        _currentItemContainer = new DungeonItemContainer(
            TrackingPacketValueConverter.ToLong(Get(parameters, 0)),
            TrackingPacketValueConverter.ToGuid(Get(parameters, 1)),
            ToLongs(Get(parameters, 3)));
        return null;
    }

    private IReadOnlyList<TrackingDungeonEvent> CreateMovedItem(
        Dictionary<byte, object> parameters,
        DateTimeOffset observedAt,
        long afterSessionEventSequence)
    {
        if (!IsCurrentLocalContainer(
                TrackingPacketValueConverter.ToGuid(Get(parameters, 1)),
                TrackingPacketValueConverter.ToGuid(Get(parameters, 4))))
        {
            return [];
        }

        var containerSlot =
            TrackingPacketValueConverter.ToInt(Get(parameters, 0));
        if (containerSlot < 0
            || containerSlot >= _currentItemContainer.ItemObjectIds.Count)
        {
            return [];
        }

        var dungeonEvent = CreateLootedItem(
            _currentItemContainer.ItemObjectIds[containerSlot],
            observedAt,
            afterSessionEventSequence);
        return dungeonEvent is null ? [] : [dungeonEvent];
    }

    private IReadOnlyList<TrackingDungeonEvent> CreateMovedItems(
        Dictionary<byte, object> parameters,
        DateTimeOffset observedAt,
        long afterSessionEventSequence)
    {
        if (!IsCurrentLocalContainer(
                TrackingPacketValueConverter.ToGuid(Get(parameters, 0)),
                TrackingPacketValueConverter.ToGuid(Get(parameters, 2))))
        {
            return [];
        }

        var containerItems =
            _currentItemContainer.ItemObjectIds.ToHashSet();
        return ToLongs(Get(parameters, 4))
            .Distinct()
            .Where(containerItems.Contains)
            .Select(itemObjectId => CreateLootedItem(
                itemObjectId,
                observedAt,
                afterSessionEventSequence))
            .Where(dungeonEvent => dungeonEvent is not null)
            .ToArray();
    }

    private bool IsCurrentLocalContainer(
        Guid? containerGuid,
        Guid? interactGuid)
    {
        return _currentZone is not null
               && _isDungeonMap(_currentZone.MapIndex)
               && _currentItemContainer is not null
               && containerGuid is not null
               && interactGuid is not null
               && _characterInteractGuid == interactGuid
               && _currentItemContainer.ContainerGuid == containerGuid;
    }

    private TrackingDungeonEvent CreateLootedItem(
        long itemObjectId,
        DateTimeOffset observedAt,
        long afterSessionEventSequence)
    {
        if (!_discoveredItems.TryGetValue(
                itemObjectId,
                out var discoveredItem))
        {
            return null;
        }

        return Create(
            observedAt,
            TrackingDungeonEventKind.LocalPlayerLootedItem,
            afterSessionEventSequence) with
        {
            ObjectId = discoveredItem.ObjectId,
            ContainerObjectId = _currentItemContainer.ObjectId,
            ContainerGuid = _currentItemContainer.ContainerGuid,
            ItemIndex = discoveredItem.ItemIndex,
            Quantity = discoveredItem.Quantity,
            EstimatedMarketValueInternal =
                discoveredItem.EstimatedMarketValueInternal,
            ItemDiscoveredAt = discoveredItem.DiscoveredAt
        };
    }

    private TrackingDungeonEvent CreateRandomDungeonExit(
        Dictionary<byte, object> parameters,
        DateTimeOffset observedAt,
        long afterSessionEventSequence)
    {
        var objectId =
            TrackingPacketValueConverter.ToLong(Get(parameters, 0));
        var position = ToWorldPosition(Get(parameters, 1));
        if (objectId <= 0 || position is null || _currentZone is null)
        {
            return null;
        }

        return Create(
            observedAt,
            TrackingDungeonEventKind.RandomDungeonExitDiscovered,
            afterSessionEventSequence) with
        {
            ObjectId = objectId,
            SourceExitPosition = position,
            UniqueName = Get(parameters, 3)?.ToString()?.Trim()
                         ?? string.Empty,
            DungeonType = Get(parameters, 4)?.ToString()?.Trim()
                          ?? string.Empty,
            Level = parameters.TryGetValue(9, out var rawLevel)
                ? TrackingPacketValueConverter.ToInt(rawLevel)
                : -1,
            IsAlreadyEntered =
                TrackingPacketValueConverter.ToBool(Get(parameters, 10))
        };
    }

    private TrackingDungeonEvent CreateMob(
        Dictionary<byte, object> parameters,
        DateTimeOffset observedAt,
        long afterSessionEventSequence)
    {
        var objectId =
            TrackingPacketValueConverter.ToLong(Get(parameters, 0));
        var mobIndex =
            TrackingPacketValueConverter.ToInt(Get(parameters, 1));
        if (objectId <= 0 || mobIndex <= 0 || _currentZone is null)
        {
            return null;
        }

        return Create(
            observedAt,
            TrackingDungeonEventKind.MobDiscovered,
            afterSessionEventSequence) with
        {
            ObjectId = objectId,
            MobIndex = mobIndex,
            HitPointsMax =
                TrackingPacketValueConverter.ToDouble(Get(parameters, 14))
        };
    }

    private TrackingDungeonEvent CreatePointOfInterest(
        Dictionary<byte, object> parameters,
        DateTimeOffset observedAt,
        long afterSessionEventSequence,
        byte uniqueNameKey)
    {
        var objectId =
            TrackingPacketValueConverter.ToLong(Get(parameters, 0));
        var uniqueName =
            Get(parameters, uniqueNameKey)?.ToString()?.Trim();
        if (uniqueNameKey == 3
            && !string.IsNullOrWhiteSpace(uniqueName)
            && uniqueName.StartsWith("HD_DEMON_", StringComparison.Ordinal))
        {
            var uniqueNameWithLocation =
                Get(parameters, 4)?.ToString()?.Trim();
            if (!string.IsNullOrWhiteSpace(uniqueNameWithLocation))
            {
                uniqueName = uniqueNameWithLocation;
            }
        }

        if (objectId <= 0
            || string.IsNullOrWhiteSpace(uniqueName)
            || _currentZone is null)
        {
            return null;
        }

        var chestRarity = uniqueNameKey == 3
            ? ParseChestRarity(parameters, 21)
            : 0;
        if (chestRarity == 0
            && uniqueNameKey == 3
            && uniqueName.StartsWith("STATIC_", StringComparison.Ordinal))
        {
            chestRarity = ParseChestRarity(parameters, 23);
        }

        return Create(
            observedAt,
            TrackingDungeonEventKind.PointOfInterestDiscovered,
            afterSessionEventSequence) with
        {
            ObjectId = objectId,
            UniqueName = uniqueName,
            ChestRarity = chestRarity
        };
    }

    private TrackingDungeonEvent CreatePointOfInterestOpened(
        Dictionary<byte, object> parameters,
        DateTimeOffset observedAt,
        long afterSessionEventSequence)
    {
        var objectId =
            TrackingPacketValueConverter.ToLong(Get(parameters, 0));
        var allowedToOpen =
            TrackingPacketValueConverter.ToGuids(Get(parameters, 3));
        var lootFactor =
            TrackingPacketValueConverter.ToDouble(Get(parameters, 10));
        var isOpened = parameters.TryGetValue(1, out var stateValue)
            ? TrackingPacketValueConverter.ToInt(stateValue) == 7
            : allowedToOpen.Count > 0;
        var chestRarity = ParseChestRarity(parameters, 13);
        if (objectId <= 0
            || (allowedToOpen.Count == 0 && lootFactor <= 0)
            || _currentZone is null)
        {
            return null;
        }

        return Create(
            observedAt,
            TrackingDungeonEventKind.PointOfInterestOpened,
            afterSessionEventSequence) with
        {
            ObjectId = objectId,
            AllowedToOpen = allowedToOpen,
            OpenedByParty = _isAnyPartyMember(allowedToOpen),
            IsChestOpened = isOpened,
            LootFactor = lootFactor,
            ChestRarity = chestRarity
        };
    }

    private static int ParseChestRarity(
        Dictionary<byte, object> parameters,
        byte key)
    {
        if (!parameters.TryGetValue(key, out var raw)
            || raw is null
            || !int.TryParse(raw.ToString(), out var rarity))
        {
            return 0;
        }

        return rarity switch
        {
            0 => 1,
            1 => 2,
            2 => 3,
            3 => 4,
            _ => 0
        };
    }

    private TrackingDungeonEvent CreatePlayerDied(
        Dictionary<byte, object> parameters,
        DateTimeOffset observedAt,
        long afterSessionEventSequence)
    {
        if (!CanCreateCurrentDungeonEvent()
            || string.IsNullOrWhiteSpace(_characterName))
        {
            return null;
        }

        return Create(
            observedAt,
            TrackingDungeonEventKind.PlayerDied,
            afterSessionEventSequence) with
        {
            LocalPlayerName = _characterName,
            DiedName = Get(parameters, 2)?.ToString()?.Trim()
                       ?? string.Empty,
            KilledBy = Get(parameters, 10)?.ToString()?.Trim()
                       ?? string.Empty,
            KilledByGuild = Get(parameters, 11)?.ToString()?.Trim()
                            ?? string.Empty
        };
    }

    private TrackingDungeonEvent CreateExpeditionCheckPoint(
        Dictionary<byte, object> parameters,
        DateTimeOffset observedAt,
        long afterSessionEventSequence)
    {
        var objectId =
            TrackingPacketValueConverter.ToLong(Get(parameters, 0));
        if (objectId <= 0 || !CanCreateCurrentDungeonEvent())
        {
            return null;
        }

        return Create(
            observedAt,
            TrackingDungeonEventKind.ExpeditionCheckPointUpdated,
            afterSessionEventSequence) with
        {
            ObjectId = objectId,
            CheckPointStatus =
                TrackingPacketValueConverter.ToInt(Get(parameters, 2))
                switch
                {
                    1 => TrackingDungeonCheckPointStatus.Active,
                    2 => TrackingDungeonCheckPointStatus.Done,
                    _ => TrackingDungeonCheckPointStatus.Unknown
                }
        };
    }

    private TrackingDungeonEvent CreateBrecilienStanding(
        Dictionary<byte, object> parameters,
        DateTimeOffset observedAt,
        long afterSessionEventSequence)
    {
        if (!CanCreateCurrentDungeonEvent())
        {
            return null;
        }

        return Create(
            observedAt,
            TrackingDungeonEventKind.BrecilienStandingGained,
            afterSessionEventSequence) with
        {
            StandingPointsInternal =
                TrackingPacketValueConverter.ToLong(Get(parameters, 0))
        };
    }

    private bool CanCreateCurrentDungeonEvent()
    {
        return _currentZone is not null
               && _isDungeonMap(_currentZone.MapIndex);
    }

    private TrackingDungeonEvent Create(
        DateTimeOffset observedAt,
        TrackingDungeonEventKind kind,
        long afterSessionEventSequence)
    {
        return new TrackingDungeonEvent(
            ++_latestSequence,
            observedAt,
            kind,
            afterSessionEventSequence)
        {
            Zone = _currentZone,
            CharacterGuid = _characterGuid,
            Server = _server
        };
    }

    private void Enqueue(TrackingDungeonEvent dungeonEvent)
    {
        if (dungeonEvent is null)
        {
            return;
        }

        _events.Enqueue(dungeonEvent);
        while (_events.Count > MaximumRetainedEvents)
        {
            _events.Dequeue();
        }
    }

    private static TrackingWorldPosition ToWorldPosition(object value)
    {
        try
        {
            return value switch
            {
                float[] { Length: >= 2 } values =>
                    new TrackingWorldPosition(values[0], values[1]),
                double[] { Length: >= 2 } values =>
                    new TrackingWorldPosition(
                        (float) values[0],
                        (float) values[1]),
                object[] { Length: >= 2 } values =>
                    new TrackingWorldPosition(
                        Convert.ToSingle(values[0]),
                        Convert.ToSingle(values[1])),
                _ => null
            };
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static object Get(
        Dictionary<byte, object> parameters,
        byte key)
    {
        return parameters.TryGetValue(key, out var value)
            ? value
            : null;
    }

    private static IReadOnlyList<long> ToLongs(object value)
    {
        if (value is string
            || value is not System.Collections.IEnumerable values)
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

    private sealed record DiscoveredDungeonItem(
        long ObjectId,
        int ItemIndex,
        int Quantity,
        long EstimatedMarketValueInternal,
        DateTimeOffset DiscoveredAt);

    private sealed record DungeonItemContainer(
        long ObjectId,
        Guid? ContainerGuid,
        IReadOnlyList<long> ItemObjectIds);
}
