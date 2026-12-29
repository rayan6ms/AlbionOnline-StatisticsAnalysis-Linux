using System.Collections;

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
            case EventCodes.PartyDisbanded:
                DisbandParty();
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
        var operationCode = (OperationCodes) packet.OperationCode;
        if (operationCode == OperationCodes.ChangeCluster)
        {
            ClearClusterPlayerObjectIds();
            ClearClusterTransientState();
            return;
        }

        if (operationCode != OperationCodes.Join)
        {
            return;
        }

        // Match Windows JoinResponseHandler/ChangeClusterResponseHandler:
        // ChangeCluster clears prior-cluster player ObjectIds; Join preserves
        // any NewCharacter mappings already received for the new cluster and
        // relies on guarded ObjectId reassignment in AddOrUpdatePlayer.
        ClearClusterTransientState();

        var objectId = TrackingPacketValueConverter.ToLong(
            Get(packet.Parameters, 0));
        var characterGuid = TrackingPacketValueConverter.ToGuid(
            Get(packet.Parameters, 1));
        var characterName = Get(packet.Parameters, 2)?.ToString()?.Trim();
        if (objectId > 0 && characterGuid is not null && characterGuid.Value != Guid.Empty)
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
            Participant = objectId > 0 && characterGuid is not null && characterGuid.Value != Guid.Empty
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

    private void ClearClusterPlayerObjectIds()
    {
        _playerGuidsByObjectId.Clear();
        foreach (var player in _players.Values)
        {
            player.ObjectId = null;
        }
    }

    private void ClearClusterTransientState()
    {
        _mobs.Clear();
        _recentlyLeftMobs.Clear();
        _pendingEquipment.Clear();
        _equipmentItems.Clear();

        if (_players.Count > 256)
        {
            List<Guid> toRemove = null;
            foreach (var entry in _players)
            {
                if (!entry.Value.IsInParty && entry.Key != _localPlayerGuid)
                {
                    toRemove ??= [];
                    toRemove.Add(entry.Key);
                }
            }

            if (toRemove is not null)
            {
                for (var i = 0; i < toRemove.Count; i++)
                {
                    var guid = toRemove[i];
                    if (_players.Remove(guid, out var removed)
                        && removed.ObjectId is > 0
                        && _playerGuidsByObjectId.TryGetValue(removed.ObjectId.Value, out var owner)
                        && owner == guid)
                    {
                        _playerGuidsByObjectId.Remove(removed.ObjectId.Value);
                    }
                }
            }
        }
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
        for (var i = 0; i < characterGuids.Count; i++)
        {
            if (_players.TryGetValue(characterGuids[i], out var player) && player.IsInParty)
            {
                return true;
            }
        }

        return false;
    }

    public bool IsPartyMember(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        foreach (var player in _players.Values)
        {
            if (player.IsInParty && string.Equals(player.Name, name, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    public bool IsPartyMember(long objectId)
    {
        if (objectId <= 0)
        {
            return false;
        }

        if (_playerGuidsByObjectId.TryGetValue(objectId, out var guid)
            && _players.TryGetValue(guid, out var mappedPlayer))
        {
            return mappedPlayer.IsInParty;
        }

        foreach (var player in _players.Values)
        {
            if (player.IsInParty && player.ObjectId == objectId)
            {
                return true;
            }
        }

        return false;
    }

    private void AddPlayer(
        Dictionary<byte, object> parameters,
        DateTimeOffset observedAt)
    {
        var objectId = TrackingPacketValueConverter.ToLong(Get(parameters, 0));
        var characterGuid =
            TrackingPacketValueConverter.ToGuid(Get(parameters, 7));
        if (objectId <= 0 || characterGuid is null || characterGuid.Value == Guid.Empty)
        {
            return;
        }

        AddOrUpdatePlayer(
            characterGuid.Value,
            objectId,
            Get(parameters, 1)?.ToString()?.Trim(),
            (_players.TryGetValue(characterGuid.Value, out var existing)
             && existing.IsInParty)
            || characterGuid.Value == _localPlayerGuid);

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
        var usesShiftedItemParameters =
            parameters.TryGetValue(6, out var parameterSix)
            && parameterSix is string;
        var spellsParameterKey = usesShiftedItemParameters ? (byte) 9 : (byte) 8;
        var spells = ToObjects(Get(parameters, spellsParameterKey))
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
        if (_pendingEquipment.Count > 0)
        {
            List<long> expired = null;
            foreach (var pair in _pendingEquipment)
            {
                if (observedAt - pair.Value.ObservedAt > PendingEquipmentRetention)
                {
                    expired ??= [];
                    expired.Add(pair.Key);
                }
            }

            if (expired is not null)
            {
                for (var i = 0; i < expired.Count; i++)
                {
                    _pendingEquipment.Remove(expired[i]);
                }
            }
        }

        if (_equipmentItems.Count > 0)
        {
            _equipmentItems.RemoveAll(x =>
                observedAt - x.ObservedAt > EquipmentItemRetention);
        }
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
            if (_recentlyLeftMobs.Count > 512)
            {
                List<long> expired = null;
                foreach (var pair in _recentlyLeftMobs)
                {
                    if (observedAt - pair.Value.LeftAt > RecentlyLeftMobRetention)
                    {
                        expired ??= [];
                        expired.Add(pair.Key);
                    }
                }

                if (expired is not null)
                {
                    for (var i = 0; i < expired.Count; i++)
                    {
                        _recentlyLeftMobs.Remove(expired[i]);
                    }
                }
            }
        }
    }

    private void SetParty(
        Dictionary<byte, object> parameters,
        DateTimeOffset observedAt)
    {
        var guids = TrackingPacketValueConverter.ToGuids(Get(parameters, 8));
        var names = ToStrings(Get(parameters, 9));
        var validCount = 0;
        for (var index = 0; index < guids.Count; index++)
        {
            if (guids[index] != Guid.Empty)
            {
                validCount++;
            }
        }

        if (validCount == 0)
        {
            return;
        }

        foreach (var player in _players.Values)
        {
            player.IsInParty = false;
        }

        for (var index = 0; index < guids.Count; index++)
        {
            if (guids[index] == Guid.Empty)
            {
                continue;
            }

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

    private void DisbandParty()
    {
        foreach (var player in _players.Values)
        {
            player.IsInParty = _localPlayerGuid.HasValue
                               && player.CharacterGuid == _localPlayerGuid.Value;
        }
    }

    private void AddPartyPlayer(
        Dictionary<byte, object> parameters,
        DateTimeOffset observedAt)
    {
        var characterGuid =
            TrackingPacketValueConverter.ToGuid(Get(parameters, 1));
        if (characterGuid is null || characterGuid.Value == Guid.Empty)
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
        if (characterGuid is null || characterGuid.Value == Guid.Empty)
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
        var healthChangesRaw = Get(parameters, 2);
        var newHealthValuesRaw = Get(parameters, 3);
        var effectTypesRaw = Get(parameters, 4);
        var effectOriginsRaw = Get(parameters, 5);
        var causerIdsRaw = Get(parameters, 6);
        var causingSpellIndicesRaw = Get(parameters, 7);

        var healthChangesLen = GetSequenceLength(healthChangesRaw);
        var newHealthValuesLen = GetSequenceLength(newHealthValuesRaw);
        var effectTypesLen = GetSequenceLength(effectTypesRaw);
        var effectOriginsLen = GetSequenceLength(effectOriginsRaw);
        var causerIdsLen = GetSequenceLength(causerIdsRaw);
        var causingSpellIndicesLen = GetSequenceLength(causingSpellIndicesRaw);

        var count = Math.Max(
            Math.Max(Math.Max(healthChangesLen, newHealthValuesLen), effectTypesLen),
            Math.Max(Math.Max(effectOriginsLen, causerIdsLen), causingSpellIndicesLen));

        if (count == 0)
        {
            return;
        }

        var affectedInParty = IsPartyMember(affectedObjectId);
        for (var index = 0; index < count; index++)
        {
            var causerObjectId = ReadLongAt(causerIdsRaw, index);
            if (!affectedInParty && !IsPartyMember(causerObjectId))
            {
                continue;
            }

            AddHealthUpdate(
                affectedObjectId,
                ReadDoubleAt(healthChangesRaw, index),
                index < newHealthValuesLen ? ReadNullableDoubleAt(newHealthValuesRaw, index) : null,
                ReadIntAt(effectTypesRaw, index),
                index < effectOriginsLen ? ReadIntAt(effectOriginsRaw, index) : 9,
                causerObjectId,
                ReadIntAt(causingSpellIndicesRaw, index),
                observedAt);
        }
    }

    private static int GetSequenceLength(object value) => value switch
    {
        null => 0,
        Array arr => arr.Length,
        IReadOnlyList<object> list => list.Count,
        IList list => list.Count,
        _ => 0
    };

    private static double? ReadNullableDoubleAt(object sequence, int index)
    {
        return sequence switch
        {
            float[] a when index < a.Length => a[index],
            double[] a when index < a.Length => a[index],
            int[] a when index < a.Length => a[index],
            long[] a when index < a.Length => a[index],
            short[] a when index < a.Length => a[index],
            byte[] a when index < a.Length => a[index],
            Array a when index < a.Length => a.GetValue(index) is { } val
                ? TrackingPacketValueConverter.ToDouble(val)
                : null,
            IReadOnlyList<object> l when index < l.Count => l[index] is { } val
                ? TrackingPacketValueConverter.ToDouble(val)
                : null,
            IList l when index < l.Count => l[index] is { } val
                ? TrackingPacketValueConverter.ToDouble(val)
                : null,
            _ => null
        };
    }

    private static double ReadDoubleAt(object sequence, int index)
    {
        return sequence switch
        {
            float[] a when index < a.Length => a[index],
            double[] a when index < a.Length => a[index],
            int[] a when index < a.Length => a[index],
            long[] a when index < a.Length => a[index],
            short[] a when index < a.Length => a[index],
            byte[] a when index < a.Length => a[index],
            Array a when index < a.Length => TrackingPacketValueConverter.ToDouble(a.GetValue(index)),
            IReadOnlyList<object> l when index < l.Count => TrackingPacketValueConverter.ToDouble(l[index]),
            IList l when index < l.Count => TrackingPacketValueConverter.ToDouble(l[index]),
            _ => 0
        };
    }

    private static long ReadLongAt(object sequence, int index)
    {
        return sequence switch
        {
            long[] a when index < a.Length => a[index],
            int[] a when index < a.Length => a[index],
            short[] a when index < a.Length => a[index],
            byte[] a when index < a.Length => a[index],
            Array a when index < a.Length => TrackingPacketValueConverter.ToLong(a.GetValue(index)),
            IReadOnlyList<object> l when index < l.Count => TrackingPacketValueConverter.ToLong(l[index]),
            IList l when index < l.Count => TrackingPacketValueConverter.ToLong(l[index]),
            _ => 0
        };
    }

    private static int ReadIntAt(object sequence, int index)
    {
        return sequence switch
        {
            int[] a when index < a.Length => a[index],
            short[] a when index < a.Length => a[index],
            byte[] a when index < a.Length => a[index],
            long[] a when index < a.Length => (int) a[index],
            Array a when index < a.Length => TrackingPacketValueConverter.ToInt(a.GetValue(index)),
            IReadOnlyList<object> l when index < l.Count => TrackingPacketValueConverter.ToInt(l[index]),
            IList l when index < l.Count => TrackingPacketValueConverter.ToInt(l[index]),
            _ => 0
        };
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
        if (!IsPartyMember(affectedObjectId) && !IsPartyMember(causerObjectId))
        {
            return;
        }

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

        if (!string.IsNullOrWhiteSpace(name)
            && !(string.Equals(name, "PA", StringComparison.Ordinal)
                 && !string.IsNullOrWhiteSpace(player.Name)))
        {
            player.Name = name;
        }

        player.IsInParty = isInParty;
        if (objectId is not > 0)
        {
            return;
        }

        if (player.ObjectId is > 0
            && player.ObjectId.Value != objectId.Value
            && _playerGuidsByObjectId.TryGetValue(player.ObjectId.Value, out var previousMappedGuid)
            && previousMappedGuid == characterGuid)
        {
            _playerGuidsByObjectId.Remove(player.ObjectId.Value);
        }

        if (_playerGuidsByObjectId.TryGetValue(objectId.Value, out var displacedGuid)
            && displacedGuid != characterGuid
            && _players.TryGetValue(displacedGuid, out var displacedPlayer)
            && displacedPlayer.ObjectId == objectId.Value)
        {
            displacedPlayer.ObjectId = null;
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
