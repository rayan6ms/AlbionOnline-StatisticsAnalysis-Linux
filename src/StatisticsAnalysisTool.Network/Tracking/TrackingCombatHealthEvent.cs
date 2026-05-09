namespace StatisticsAnalysisTool.Network.Tracking;

public enum TrackingCombatParticipantType
{
    Unknown,
    Player,
    Mob
}

public sealed record TrackingCombatParticipant(
    long ObjectId,
    TrackingCombatParticipantType Type)
{
    public Guid? CharacterGuid { get; init; }
    public string Name { get; init; } = string.Empty;
    public bool IsInParty { get; init; }
    public bool IsLocalPlayer { get; init; }
    public int MobIndex { get; init; }
}

public sealed record TrackingCombatHealthEvent(
    long Sequence,
    DateTimeOffset OccurredAt,
    TrackingCombatParticipant Affected,
    TrackingCombatParticipant Causer,
    double HealthChange,
    double? NewHealthValue,
    int EffectType,
    int EffectOrigin,
    int CausingSpellIndex);

public enum TrackingCombatLifecycleEventKind
{
    CombatStateChanged,
    ZoneChanged,
    EquipmentChanged
}

public enum TrackingCombatEquipmentSlot
{
    Unknown,
    MainHand,
    OffHand,
    Head,
    Armor,
    Shoes,
    Bag,
    Cape,
    Mount,
    Potion,
    Food
}

public sealed record TrackingCombatSlotSpell(
    TrackingCombatEquipmentSlot Slot,
    int SpellIndex,
    int ItemIndex);

public sealed record TrackingCombatEquipment(
    int MainHand,
    int OffHand,
    int Head,
    int Armor,
    int Shoes,
    int Bag,
    int Cape,
    int Mount,
    int Potion,
    int Food)
{
    public IReadOnlyList<TrackingCombatSlotSpell> ActiveSpells
    {
        get;
        init;
    } = [];
}

public sealed record TrackingCombatLifecycleEvent(
    long Sequence,
    DateTimeOffset OccurredAt,
    TrackingCombatLifecycleEventKind Kind,
    long AfterCombatHealthEventSequence)
{
    public TrackingCombatParticipant Participant { get; init; }
    public bool InActiveCombat { get; init; }
    public bool InPassiveCombat { get; init; }
    public TrackingZoneIdentity Zone { get; init; }
    public TrackingCombatEquipment Equipment { get; init; }
}

internal sealed class TrackingCombatHealthEventAccumulator
{
    private const int MaximumRetainedEvents = 32768;
    private const int MaximumRetainedLifecycleEvents = 8192;
    private static readonly TimeSpan RecentlyLeftMobRetention =
        TimeSpan.FromSeconds(10);
    private static readonly TimeSpan PendingEquipmentRetention =
        TimeSpan.FromSeconds(30);
    private static readonly TimeSpan EquipmentItemRetention =
        TimeSpan.FromSeconds(20);
    private readonly Queue<TrackingCombatHealthEvent> _events = new();
    private readonly Queue<TrackingCombatLifecycleEvent> _lifecycleEvents =
        new();
    private readonly Action<TrackingCombatHealthEvent> _onHealthEventAdded;
    private readonly Action<TrackingCombatLifecycleEvent>
        _onLifecycleEventAdded;
    private readonly Dictionary<Guid, PlayerState> _players = [];
    private readonly Dictionary<long, Guid> _playerGuidsByObjectId = [];
    private readonly Dictionary<long, MobState> _mobs = [];
    private readonly Dictionary<long, RecentlyLeftMobState>
        _recentlyLeftMobs = [];
    private readonly Dictionary<long, PendingEquipmentState>
        _pendingEquipment = [];
    private readonly List<EquipmentItemState> _equipmentItems = [];
    private Guid? _localPlayerGuid;
    private long _latestSequence;
    private long _latestLifecycleSequence;

    public TrackingCombatHealthEventAccumulator(
        Action<TrackingCombatHealthEvent> onHealthEventAdded,
        Action<TrackingCombatLifecycleEvent> onLifecycleEventAdded)
    {
        _onHealthEventAdded = onHealthEventAdded;
        _onLifecycleEventAdded = onLifecycleEventAdded;
    }

    public long? LatestSequence => _latestSequence == 0 ? null : _latestSequence;
    public long? LatestLifecycleSequence => _latestLifecycleSequence == 0
        ? null
        : _latestLifecycleSequence;

    public void Add(EventPacket packet, DateTimeOffset observedAt)
    {
        switch ((EventCodes) packet.EventCode)
        {
            case EventCodes.NewCharacter:
                AddPlayer(packet.Parameters, observedAt);
                break;
            case EventCodes.NewMob:
                AddMob(packet.Parameters);
                break;
            case EventCodes.Leave:
                RemoveMob(packet.Parameters, observedAt);
                break;
            case EventCodes.PartyJoined:
                SetParty(packet.Parameters, observedAt);
                break;
            case EventCodes.PartyPlayerJoined:
                AddPartyPlayer(packet.Parameters, observedAt);
                break;
            case EventCodes.PartyPlayerLeft:
                RemovePartyPlayer(packet.Parameters);
                break;
            case EventCodes.InCombatStateUpdate:
                AddCombatState(packet.Parameters, observedAt);
                break;
            case EventCodes.CharacterEquipmentChanged:
                AddEquipmentChanged(packet.Parameters, observedAt);
                break;
            case EventCodes.NewEquipmentItem:
                AddEquipmentItem(packet.Parameters, observedAt);
                break;
            case EventCodes.ActiveSpellEffectsUpdate:
                AddActiveSpellEffect(packet.Parameters, observedAt);
                break;
            case EventCodes.HealthUpdate:
                AddHealthUpdate(packet.Parameters, observedAt);
                break;
            case EventCodes.HealthUpdates:
                AddHealthUpdates(packet.Parameters, observedAt);
                break;
        }
    }

    public void Add(ResponsePacket packet, DateTimeOffset observedAt)
    {
        if ((OperationCodes) packet.OperationCode != OperationCodes.Join)
        {
            return;
        }

        _playerGuidsByObjectId.Clear();
        _mobs.Clear();
        _recentlyLeftMobs.Clear();
        _pendingEquipment.Clear();
        _equipmentItems.Clear();

        var objectId = TrackingPacketValueConverter.ToLong(
            Get(packet.Parameters, 0));
        var characterGuid = TrackingPacketValueConverter.ToGuid(
            Get(packet.Parameters, 1));
        var characterName = Get(packet.Parameters, 2)?.ToString()?.Trim();
        if (objectId > 0 && characterGuid is not null)
        {
            _localPlayerGuid = characterGuid;
            AddOrUpdatePlayer(
                characterGuid.Value,
                objectId,
                characterName,
                isInParty: true);
        }

        AddLifecycleEvent(new TrackingCombatLifecycleEvent(
            ++_latestLifecycleSequence,
            observedAt,
            TrackingCombatLifecycleEventKind.ZoneChanged,
            _latestSequence)
        {
            Participant = objectId > 0 && characterGuid is not null
                ? new TrackingCombatParticipant(
                    objectId,
                    TrackingCombatParticipantType.Player)
                {
                    CharacterGuid = characterGuid,
                    Name = characterName ?? string.Empty,
                    IsInParty = true,
                    IsLocalPlayer = true
                }
                : null,
            Zone = JoinClusterResolver.ExtractZone(packet.Parameters)
        });
    }

    public IReadOnlyList<TrackingCombatHealthEvent> Snapshot()
    {
        return _events.ToArray();
    }

    public IReadOnlyList<TrackingCombatLifecycleEvent> LifecycleSnapshot()
    {
        return _lifecycleEvents.ToArray();
    }

    public bool IsAnyPartyMember(IReadOnlyList<Guid> characterGuids)
    {
        return characterGuids.Any(characterGuid =>
            _players.TryGetValue(characterGuid, out var player)
            && player.IsInParty);
    }

    public bool IsPartyMember(string name)
    {
        return !string.IsNullOrWhiteSpace(name)
               && _players.Values.Any(player =>
                   player.IsInParty
                   && string.Equals(
                       player.Name,
                       name,
                       StringComparison.Ordinal));
    }

    public bool IsPartyMember(long objectId)
    {
        return objectId > 0
               && _players.Values.Any(player =>
                   player.IsInParty && player.ObjectId == objectId);
    }

    private void AddPlayer(
        Dictionary<byte, object> parameters,
        DateTimeOffset observedAt)
    {
        var objectId = TrackingPacketValueConverter.ToLong(Get(parameters, 0));
        var characterGuid =
            TrackingPacketValueConverter.ToGuid(Get(parameters, 7));
        if (objectId <= 0 || characterGuid is null)
        {
            return;
        }

        AddOrUpdatePlayer(
            characterGuid.Value,
            objectId,
            Get(parameters, 1)?.ToString()?.Trim(),
            _players.TryGetValue(characterGuid.Value, out var existing)
            && existing.IsInParty);

        if (_players.TryGetValue(characterGuid.Value, out var player))
        {
            if (_pendingEquipment.Remove(objectId, out var pending)
                && observedAt - pending.ObservedAt
                <= PendingEquipmentRetention)
            {
                SetEquipment(player, pending.Equipment, observedAt);
            }
            else if (TryReadEquipment(
                         Get(parameters, 40),
                         out var equipment))
            {
                SetEquipment(player, equipment, observedAt);
            }
        }
    }

    private void AddEquipmentChanged(
        Dictionary<byte, object> parameters,
        DateTimeOffset observedAt)
    {
        var objectId = TrackingPacketValueConverter.ToLong(
            Get(parameters, 0));
        if (objectId <= 0
            || !TryReadEquipment(Get(parameters, 2), out var equipment))
        {
            return;
        }

        equipment = equipment with
        {
            ActiveSpells = ReadActiveSpells(parameters, equipment)
        };
        if (_playerGuidsByObjectId.TryGetValue(objectId, out var guid)
            && _players.TryGetValue(guid, out var player))
        {
            SetEquipment(player, equipment, observedAt);
            return;
        }

        _pendingEquipment[objectId] =
            new PendingEquipmentState(equipment, observedAt);
        RemoveExpiredEquipmentState(observedAt);
    }

    private void AddEquipmentItem(
        Dictionary<byte, object> parameters,
        DateTimeOffset observedAt)
    {
        var itemIndex = TrackingPacketValueConverter.ToInt(
            Get(parameters, 1));
        var spells = ToObjects(Get(parameters, 8))
            .Select(TrackingPacketValueConverter.ToInt)
            .Where(x => x >= 0)
            .ToHashSet();
        if (itemIndex <= 0 || spells.Count == 0)
        {
            return;
        }

        _equipmentItems.Add(
            new EquipmentItemState(itemIndex, spells, observedAt));
        RemoveExpiredEquipmentState(observedAt);
    }

    private void AddActiveSpellEffect(
        Dictionary<byte, object> parameters,
        DateTimeOffset observedAt)
    {
        var objectId = TrackingPacketValueConverter.ToLong(
            Get(parameters, 0));
        var spells = ToObjects(Get(parameters, 1));
        var spellIndex = spells.Count > 0
            ? TrackingPacketValueConverter.ToInt(spells[0])
            : 0;
        if (objectId <= 0
            || spellIndex <= 0
            || !_playerGuidsByObjectId.TryGetValue(objectId, out var guid)
            || !_players.TryGetValue(guid, out var player)
            || !player.IsInParty
            || player.Equipment is not null)
        {
            return;
        }

        RemoveExpiredEquipmentState(observedAt);
        var item = _equipmentItems.FirstOrDefault(x =>
            x.SpellIndices.Contains(spellIndex));
        if (item is null)
        {
            return;
        }

        SetEquipment(
            player,
            new TrackingCombatEquipment(
                item.ItemIndex,
                0,
                0,
                0,
                0,
                0,
                0,
                0,
                0,
                0),
            observedAt);
    }

    private void SetEquipment(
        PlayerState player,
        TrackingCombatEquipment equipment,
        DateTimeOffset observedAt)
    {
        player.Equipment = equipment;
        if (!player.IsInParty || player.ObjectId is not > 0)
        {
            return;
        }

        EmitEquipment(player, observedAt);
    }

    private void EmitEquipment(
        PlayerState player,
        DateTimeOffset observedAt)
    {
        AddLifecycleEvent(new TrackingCombatLifecycleEvent(
            ++_latestLifecycleSequence,
            observedAt,
            TrackingCombatLifecycleEventKind.EquipmentChanged,
            _latestSequence)
        {
            Participant = ResolveParticipant(
                player.ObjectId.GetValueOrDefault(),
                observedAt),
            Equipment = player.Equipment
        });
    }

    private static bool TryReadEquipment(
        object value,
        out TrackingCombatEquipment equipment)
    {
        var values = ToObjects(value);
        if (values.Count < 10)
        {
            equipment = null;
            return false;
        }

        equipment = new TrackingCombatEquipment(
            TrackingPacketValueConverter.ToInt(values[0]),
            TrackingPacketValueConverter.ToInt(values[1]),
            TrackingPacketValueConverter.ToInt(values[2]),
            TrackingPacketValueConverter.ToInt(values[3]),
            TrackingPacketValueConverter.ToInt(values[4]),
            TrackingPacketValueConverter.ToInt(values[5]),
            TrackingPacketValueConverter.ToInt(values[6]),
            TrackingPacketValueConverter.ToInt(values[7]),
            TrackingPacketValueConverter.ToInt(values[8]),
            TrackingPacketValueConverter.ToInt(values[9]));
        return true;
    }

    private static IReadOnlyList<TrackingCombatSlotSpell> ReadActiveSpells(
        Dictionary<byte, object> parameters,
        TrackingCombatEquipment equipment)
    {
        var result = new List<TrackingCombatSlotSpell>();
        var equipmentSpells = ToObjects(Get(parameters, 7));
        AddSlotSpell(result, equipmentSpells, 0,
            TrackingCombatEquipmentSlot.MainHand, equipment.MainHand);
        AddSlotSpell(result, equipmentSpells, 1,
            TrackingCombatEquipmentSlot.MainHand, equipment.MainHand);
        AddSlotSpell(result, equipmentSpells, 2,
            TrackingCombatEquipmentSlot.MainHand, equipment.MainHand);
        AddSlotSpell(result, equipmentSpells, 3,
            TrackingCombatEquipmentSlot.Armor, equipment.Armor);
        AddSlotSpell(result, equipmentSpells, 4,
            TrackingCombatEquipmentSlot.Head, equipment.Head);
        AddSlotSpell(result, equipmentSpells, 5,
            TrackingCombatEquipmentSlot.Shoes, equipment.Shoes);
        AddSlotSpell(result, equipmentSpells, 12,
            TrackingCombatEquipmentSlot.Potion, equipment.Potion);
        AddSlotSpell(result, equipmentSpells, 13,
            TrackingCombatEquipmentSlot.Food, equipment.Food);
        AddSlotSpell(result, ToObjects(Get(parameters, 5)), 13,
            TrackingCombatEquipmentSlot.Cape, equipment.Cape);
        return result;
    }

    private static void AddSlotSpell(
        ICollection<TrackingCombatSlotSpell> result,
        IReadOnlyList<object> spells,
        int index,
        TrackingCombatEquipmentSlot slot,
        int itemIndex)
    {
        if (index >= spells.Count)
        {
            return;
        }

        var spellIndex = TrackingPacketValueConverter.ToInt(spells[index]);
        if (spellIndex != -1)
        {
            result.Add(new TrackingCombatSlotSpell(
                slot,
                spellIndex,
                itemIndex));
        }
    }

    private void RemoveExpiredEquipmentState(DateTimeOffset observedAt)
    {
        foreach (var objectId in _pendingEquipment
                     .Where(x =>
                         observedAt - x.Value.ObservedAt
                         > PendingEquipmentRetention)
                     .Select(x => x.Key)
                     .ToArray())
        {
            _pendingEquipment.Remove(objectId);
        }

        _equipmentItems.RemoveAll(x =>
            observedAt - x.ObservedAt > EquipmentItemRetention);
    }

    private void AddMob(Dictionary<byte, object> parameters)
    {
        var objectId = TrackingPacketValueConverter.ToLong(Get(parameters, 0));
        var mobIndex = TrackingPacketValueConverter.ToInt(Get(parameters, 1));
        if (objectId <= 0)
        {
            return;
        }

        _mobs[objectId] = new MobState(objectId, mobIndex);
        _recentlyLeftMobs.Remove(objectId);
    }

    private void RemoveMob(
        Dictionary<byte, object> parameters,
        DateTimeOffset observedAt)
    {
        var objectId = TrackingPacketValueConverter.ToLong(Get(parameters, 0));
        if (objectId > 0 && _mobs.Remove(objectId, out var mob))
        {
            _recentlyLeftMobs[objectId] =
                new RecentlyLeftMobState(mob, observedAt);
        }
    }

    private void SetParty(
        Dictionary<byte, object> parameters,
        DateTimeOffset observedAt)
    {
        foreach (var player in _players.Values)
        {
            player.IsInParty = false;
        }

        var guids = TrackingPacketValueConverter.ToGuids(Get(parameters, 8));
        var names = ToStrings(Get(parameters, 9));
        for (var index = 0; index < guids.Count; index++)
        {
            AddOrUpdatePlayer(
                guids[index],
                null,
                index < names.Count ? names[index] : null,
                isInParty: true);
            if (_players.TryGetValue(guids[index], out var player)
                && player.Equipment is not null
                && player.ObjectId is > 0)
            {
                EmitEquipment(player, observedAt);
            }
        }
    }

    private void AddPartyPlayer(
        Dictionary<byte, object> parameters,
        DateTimeOffset observedAt)
    {
        var characterGuid =
            TrackingPacketValueConverter.ToGuid(Get(parameters, 1));
        if (characterGuid is null)
        {
            return;
        }

        AddOrUpdatePlayer(
            characterGuid.Value,
            null,
            Get(parameters, 2)?.ToString()?.Trim(),
            isInParty: true);
        if (_players.TryGetValue(characterGuid.Value, out var player)
            && player.Equipment is not null
            && player.ObjectId is > 0)
        {
            EmitEquipment(player, observedAt);
        }
    }

    private void RemovePartyPlayer(Dictionary<byte, object> parameters)
    {
        var characterGuid =
            TrackingPacketValueConverter.ToGuid(Get(parameters, 1));
        if (characterGuid is null)
        {
            return;
        }

        if (characterGuid == _localPlayerGuid)
        {
            foreach (var player in _players.Values)
            {
                player.IsInParty = player.CharacterGuid == _localPlayerGuid;
            }

            return;
        }

        if (_players.TryGetValue(characterGuid.Value, out var existing))
        {
            existing.IsInParty = false;
        }
    }

    private void AddCombatState(
        Dictionary<byte, object> parameters,
        DateTimeOffset observedAt)
    {
        var participant = ResolveParticipant(
            TrackingPacketValueConverter.ToLong(Get(parameters, 0)),
            observedAt);
        if (participant is not
            {
                Type: TrackingCombatParticipantType.Player,
                IsInParty: true,
                CharacterGuid: not null
            })
        {
            return;
        }

        AddLifecycleEvent(new TrackingCombatLifecycleEvent(
            ++_latestLifecycleSequence,
            observedAt,
            TrackingCombatLifecycleEventKind.CombatStateChanged,
            _latestSequence)
        {
            Participant = participant,
            InActiveCombat =
                TrackingPacketValueConverter.ToBool(Get(parameters, 1)),
            InPassiveCombat =
                TrackingPacketValueConverter.ToBool(Get(parameters, 2))
        });
    }

    private void AddLifecycleEvent(TrackingCombatLifecycleEvent lifecycleEvent)
    {
        _lifecycleEvents.Enqueue(lifecycleEvent);
        _onLifecycleEventAdded?.Invoke(lifecycleEvent);
        while (_lifecycleEvents.Count > MaximumRetainedLifecycleEvents)
        {
            _lifecycleEvents.Dequeue();
        }
    }

    private void AddHealthUpdate(
        Dictionary<byte, object> parameters,
        DateTimeOffset observedAt)
    {
        AddHealthUpdate(
            TrackingPacketValueConverter.ToLong(Get(parameters, 0)),
            TrackingPacketValueConverter.ToDouble(Get(parameters, 2)),
            parameters.ContainsKey(3)
                ? TrackingPacketValueConverter.ToDouble(Get(parameters, 3))
                : null,
            TrackingPacketValueConverter.ToInt(Get(parameters, 4)),
            parameters.ContainsKey(5)
                ? TrackingPacketValueConverter.ToInt(Get(parameters, 5))
                : 9,
            TrackingPacketValueConverter.ToLong(Get(parameters, 6)),
            TrackingPacketValueConverter.ToInt(Get(parameters, 7)),
            observedAt);
    }

    private void AddHealthUpdates(
        Dictionary<byte, object> parameters,
        DateTimeOffset observedAt)
    {
        var affectedObjectId =
            TrackingPacketValueConverter.ToLong(Get(parameters, 0));
        var healthChanges = ToObjects(Get(parameters, 2));
        var newHealthValues = ToObjects(Get(parameters, 3));
        var effectTypes = ToObjects(Get(parameters, 4));
        var effectOrigins = ToObjects(Get(parameters, 5));
        var causerIds = ToObjects(Get(parameters, 6));
        var causingSpellIndices = ToObjects(Get(parameters, 7));
        var count = new[]
        {
            healthChanges.Count,
            newHealthValues.Count,
            effectTypes.Count,
            effectOrigins.Count,
            causerIds.Count,
            causingSpellIndices.Count
        }.Max();

        for (var index = 0; index < count; index++)
        {
            AddHealthUpdate(
                affectedObjectId,
                ValueAt(healthChanges, index, TrackingPacketValueConverter.ToDouble),
                index < newHealthValues.Count
                    ? TrackingPacketValueConverter.ToDouble(
                        newHealthValues[index])
                    : null,
                ValueAt(effectTypes, index, TrackingPacketValueConverter.ToInt),
                index < effectOrigins.Count
                    ? TrackingPacketValueConverter.ToInt(effectOrigins[index])
                    : 9,
                ValueAt(causerIds, index, TrackingPacketValueConverter.ToLong),
                ValueAt(
                    causingSpellIndices,
                    index,
                    TrackingPacketValueConverter.ToInt),
                observedAt);
        }
    }

    private void AddHealthUpdate(
        long affectedObjectId,
        double healthChange,
        double? newHealthValue,
        int effectType,
        int effectOrigin,
        long causerObjectId,
        int causingSpellIndex,
        DateTimeOffset observedAt)
    {
        var affected = ResolveParticipant(affectedObjectId, observedAt);
        var causer = ResolveParticipant(causerObjectId, observedAt);
        if (!affected.IsInParty && !causer.IsInParty)
        {
            return;
        }

        _latestSequence++;
        var combatEvent = new TrackingCombatHealthEvent(
            _latestSequence,
            observedAt,
            affected,
            causer,
            healthChange,
            newHealthValue,
            effectType,
            effectOrigin,
            causingSpellIndex);
        _events.Enqueue(combatEvent);
        _onHealthEventAdded?.Invoke(combatEvent);

        while (_events.Count > MaximumRetainedEvents)
        {
            _events.Dequeue();
        }
    }

    private TrackingCombatParticipant ResolveParticipant(
        long objectId,
        DateTimeOffset observedAt)
    {
        if (_playerGuidsByObjectId.TryGetValue(objectId, out var characterGuid)
            && _players.TryGetValue(characterGuid, out var player))
        {
            return new TrackingCombatParticipant(
                objectId,
                TrackingCombatParticipantType.Player)
            {
                CharacterGuid = characterGuid,
                Name = player.Name,
                IsInParty = player.IsInParty,
                IsLocalPlayer = characterGuid == _localPlayerGuid
            };
        }

        if (_mobs.TryGetValue(objectId, out var mob))
        {
            return new TrackingCombatParticipant(
                objectId,
                TrackingCombatParticipantType.Mob)
            {
                MobIndex = mob.MobIndex
            };
        }

        if (_recentlyLeftMobs.TryGetValue(objectId, out var recentlyLeft))
        {
            var timeSinceLeave = observedAt - recentlyLeft.LeftAt;
            if (timeSinceLeave >= TimeSpan.Zero
                && timeSinceLeave <= RecentlyLeftMobRetention)
            {
                return new TrackingCombatParticipant(
                    objectId,
                    TrackingCombatParticipantType.Mob)
                {
                    MobIndex = recentlyLeft.Mob.MobIndex
                };
            }

            _recentlyLeftMobs.Remove(objectId);
        }

        return new TrackingCombatParticipant(
            objectId,
            TrackingCombatParticipantType.Unknown);
    }

    private void AddOrUpdatePlayer(
        Guid characterGuid,
        long? objectId,
        string name,
        bool isInParty)
    {
        if (!_players.TryGetValue(characterGuid, out var player))
        {
            player = new PlayerState(characterGuid);
            _players.Add(characterGuid, player);
        }

        if (!string.IsNullOrWhiteSpace(name))
        {
            player.Name = name;
        }

        player.IsInParty = isInParty;
        if (objectId is not > 0)
        {
            return;
        }

        if (player.ObjectId is > 0)
        {
            _playerGuidsByObjectId.Remove(player.ObjectId.Value);
        }

        player.ObjectId = objectId;
        _playerGuidsByObjectId[objectId.Value] = characterGuid;
    }

    private static IReadOnlyList<object> ToObjects(object value)
    {
        if (value is not Array array)
        {
            return value is null ? [] : [value];
        }

        var result = new object[array.Length];
        for (var index = 0; index < array.Length; index++)
        {
            result[index] = array.GetValue(index);
        }

        return result;
    }

    private static IReadOnlyList<string> ToStrings(object value)
    {
        return ToObjects(value)
            .Select(x => x?.ToString()?.Trim() ?? string.Empty)
            .ToArray();
    }

    private static TResult ValueAt<TResult>(
        IReadOnlyList<object> values,
        int index,
        Func<object, TResult> converter)
    {
        return index < values.Count ? converter(values[index]) : default;
    }

    private static object Get(Dictionary<byte, object> parameters, byte key)
    {
        return parameters.TryGetValue(key, out var value) ? value : null;
    }

    private sealed class PlayerState(Guid characterGuid)
    {
        public Guid CharacterGuid { get; } = characterGuid;
        public long? ObjectId { get; set; }
        public string Name { get; set; } = string.Empty;
        public bool IsInParty { get; set; }
        public TrackingCombatEquipment Equipment { get; set; }
    }

    private sealed record MobState(long ObjectId, int MobIndex);
    private sealed record RecentlyLeftMobState(
        MobState Mob,
        DateTimeOffset LeftAt);
    private sealed record PendingEquipmentState(
        TrackingCombatEquipment Equipment,
        DateTimeOffset ObservedAt);
    private sealed record EquipmentItemState(
        int ItemIndex,
        IReadOnlySet<int> SpellIndices,
        DateTimeOffset ObservedAt);
}
