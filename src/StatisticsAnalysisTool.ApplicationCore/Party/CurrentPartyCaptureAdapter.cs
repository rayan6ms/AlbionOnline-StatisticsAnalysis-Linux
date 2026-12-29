using StatisticsAnalysisTool.Network;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Party;

public sealed record CurrentPartyCaptureReplayResult(
    int ProcessedEntityEventCount,
    int ProcessedCombatEventCount,
    IReadOnlyList<string> TriggeredDeathAlertPlayers,
    bool HasSequenceGap,
    long? LastEntitySequence,
    long? LastSessionSequence);

public sealed class CurrentPartyCaptureAdapter
{
    private const int MaxCachedNonPartyPlayers = 2048;
    private readonly CurrentPartyService _service;
    private readonly Func<int, CurrentPartyItemSlot?> _resolveItemSlot;
    private readonly Dictionary<Guid, string> _partyMembers = [];
    private readonly Dictionary<long, Guid> _objectIdToGuid = [];
    private readonly Dictionary<Guid, CurrentPartyEquipment> _equipmentByGuid = [];
    private readonly Dictionary<Guid, double> _itemPowerByGuid = [];
    private Guid? _localPlayerGuid;
    private string _localPlayerName = string.Empty;
    private DateTimeOffset? _lastCaptureStartedAt;
    private long _lastEntitySequence;
    private long _lastSessionSequence;
    private bool _hasSequenceGap;

    public CurrentPartyCaptureAdapter(
        CurrentPartyService service,
        Func<int, CurrentPartyItemSlot?> resolveItemSlot)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _resolveItemSlot = resolveItemSlot ?? throw new ArgumentNullException(nameof(resolveItemSlot));
    }

    public long LastEntitySequence => _lastEntitySequence;
    public long LastSessionSequence => _lastSessionSequence;
    public bool HasSequenceGap => _hasSequenceGap;

    public void Reset()
    {
        _partyMembers.Clear();
        _objectIdToGuid.Clear();
        _equipmentByGuid.Clear();
        _itemPowerByGuid.Clear();
        _localPlayerGuid = null;
        _localPlayerName = string.Empty;
        _lastCaptureStartedAt = null;
        _lastEntitySequence = 0;
        _lastSessionSequence = 0;
        _hasSequenceGap = false;
    }

    public CurrentPartyCaptureReplayResult Apply(TrackingPacketSnapshot? snapshot)
    {
        if (snapshot is null)
        {
            return new CurrentPartyCaptureReplayResult(
                0,
                0,
                [],
                _hasSequenceGap,
                _lastEntitySequence == 0 ? null : _lastEntitySequence,
                _lastSessionSequence == 0 ? null : _lastSessionSequence);
        }

        if (_lastCaptureStartedAt != snapshot.CaptureStartedAt)
        {
            _lastCaptureStartedAt = snapshot.CaptureStartedAt;
            _lastEntitySequence = 0;
            _lastSessionSequence = 0;
            _hasSequenceGap = false;
        }

        var processedEntities = 0;
        var processedCombat = 0;
        var deathAlerts = new List<string>();

        // 1) Replay DashboardCombatEntityEvents for party membership, equipment, inspections, and cluster resets
        var entityEvents = snapshot.DashboardCombatEntityEvents ?? [];
        var latestEntitySeq = snapshot.LatestDashboardCombatEntityEventSequence ?? 0;

        if (entityEvents.Count == 0)
        {
            if (latestEntitySeq > _lastEntitySequence)
            {
                _hasSequenceGap = true;
                _lastEntitySequence = latestEntitySeq;
            }
        }
        else
        {
            if (entityEvents[0].Sequence > _lastEntitySequence + 1)
            {
                _hasSequenceGap = true;
            }

            foreach (var ev in entityEvents)
            {
                if (ev.Sequence <= _lastEntitySequence)
                {
                    continue;
                }

                ApplyEntityEvent(ev);
                _lastEntitySequence = ev.Sequence;
                processedEntities++;
            }

            if (latestEntitySeq > _lastEntitySequence)
            {
                _hasSequenceGap = true;
                _lastEntitySequence = latestEntitySeq;
            }
        }

        // 2) Replay SessionEvents DashboardCombat death events for Party death-alert matching
        var sessionEvents = snapshot.SessionEvents ?? [];
        var latestSessionSeq = snapshot.LatestSessionEventSequence ?? 0;

        if (sessionEvents.Count == 0)
        {
            if (latestSessionSeq > _lastSessionSequence)
            {
                _hasSequenceGap = true;
                _lastSessionSequence = latestSessionSeq;
            }
        }
        else
        {
            if (sessionEvents[0].Sequence > _lastSessionSequence + 1)
            {
                _hasSequenceGap = true;
            }

            foreach (var ev in sessionEvents)
            {
                if (ev.Sequence <= _lastSessionSequence)
                {
                    continue;
                }

                if (ev.DashboardCombat is { } combat
                    && combat.EventCode == (int)EventCodes.Died)
                {
                    processedCombat++;
                    if (_service.ShouldTriggerDeathAlert(combat.VictimName))
                    {
                        deathAlerts.Add(combat.VictimName!);
                    }
                }

                _lastSessionSequence = ev.Sequence;
            }

            if (latestSessionSeq > _lastSessionSequence)
            {
                _hasSequenceGap = true;
                _lastSessionSequence = latestSessionSeq;
            }
        }

        return new CurrentPartyCaptureReplayResult(
            processedEntities,
            processedCombat,
            deathAlerts,
            _hasSequenceGap,
            _lastEntitySequence == 0 ? null : _lastEntitySequence,
            _lastSessionSequence == 0 ? null : _lastSessionSequence);
    }

    private void ApplyEntityEvent(TrackingDashboardCombatEntityEvent ev)
    {
        var observedUtc = ev.ReceivedAtUtc?.UtcDateTime ?? DateTime.UtcNow;

        if (ev.Kind == TrackingDashboardCombatEntityEventKind.Join)
        {
            if (ev.CharacterGuid.HasValue && ev.CharacterGuid.Value != Guid.Empty)
            {
                var previousLocalGuid = _localPlayerGuid;
                _localPlayerGuid = ev.CharacterGuid.Value;
                _localPlayerName = ev.Name ?? string.Empty;
                if (ev.ObjectId.HasValue)
                {
                    _objectIdToGuid[ev.ObjectId.Value] = ev.CharacterGuid.Value;
                }

                if (!string.IsNullOrWhiteSpace(_localPlayerName))
                {
                    var isSoloOldCharacter = _partyMembers.Count == 1
                        && previousLocalGuid.HasValue
                        && previousLocalGuid.Value != _localPlayerGuid.Value
                        && _partyMembers.ContainsKey(previousLocalGuid.Value);
                    if (_partyMembers.Count == 0 || isSoloOldCharacter)
                    {
                        _partyMembers.Clear();
                        _partyMembers[_localPlayerGuid.Value] = _localPlayerName;
                        SyncToService(observedUtc);
                    }
                }
            }

            return;
        }

        if (ev.Kind == TrackingDashboardCombatEntityEventKind.NewCharacter)
        {
            if (ev.CharacterGuid.HasValue && ev.CharacterGuid.Value != Guid.Empty)
            {
                var guid = ev.CharacterGuid.Value;
                if (ev.ObjectId.HasValue)
                {
                    _objectIdToGuid[ev.ObjectId.Value] = guid;
                }

                if (ev.EquipmentSlots is { Count: > 0 })
                {
                    _equipmentByGuid[guid] = BuildEquipment(ev.EquipmentSlots);
                    if (_partyMembers.ContainsKey(guid))
                    {
                        SyncToService(observedUtc);
                    }
                }

                PruneNonPartyCachesIfNeeded();
            }

            return;
        }

        if (ev.Kind == TrackingDashboardCombatEntityEventKind.EquipmentChanged)
        {
            if (ev.ObjectId.HasValue
                && _objectIdToGuid.TryGetValue(ev.ObjectId.Value, out var guid)
                && ev.EquipmentSlots is { Count: > 0 })
            {
                _equipmentByGuid[guid] = BuildEquipment(ev.EquipmentSlots);
                if (_partyMembers.ContainsKey(guid))
                {
                    SyncToService(observedUtc);
                }
            }

            return;
        }

        if (ev.Kind == TrackingDashboardCombatEntityEventKind.Inspection)
        {
            Guid? targetGuid = ev.CharacterGuid is { } cg && cg != Guid.Empty
                ? cg
                : ev.ObjectId.HasValue && _objectIdToGuid.TryGetValue(ev.ObjectId.Value, out var mapped)
                    ? mapped
                    : null;
            if (targetGuid.HasValue)
            {
                var equip = ev.EquipmentSlots is { Count: > 0 }
                    ? BuildEquipment(ev.EquipmentSlots)
                    : _equipmentByGuid.GetValueOrDefault(targetGuid.Value) ?? new CurrentPartyEquipment();
                _equipmentByGuid[targetGuid.Value] = equip;
                var ip = _itemPowerByGuid.GetValueOrDefault(targetGuid.Value);
                _service.UpdateInspectedPlayer(targetGuid.Value, equip, ip, observedUtc);
            }

            return;
        }

        if (ev.SourceOperationCode == (int)OperationCodes.ChangeCluster)
        {
            _objectIdToGuid.Clear();
            PruneNonPartyCaches();
            _service.ResetInspectedPlayers();
            return;
        }

        if (ev.SourceEventCode == (int)EventCodes.PartyJoined)
        {
            var members = ev.PartyMembers ?? [];
            if (members.Count == 0)
            {
                return;
            }

            _partyMembers.Clear();
            foreach (var member in members)
            {
                if (member.CharacterGuid != Guid.Empty)
                {
                    _partyMembers[member.CharacterGuid] = member.Name ?? string.Empty;
                }
            }

            SyncToService(observedUtc);
            return;
        }

        if (ev.SourceEventCode == (int)EventCodes.PartyPlayerJoined)
        {
            if (ev.CharacterGuid.HasValue && ev.CharacterGuid.Value != Guid.Empty)
            {
                _partyMembers[ev.CharacterGuid.Value] = ev.Name ?? string.Empty;
                SyncToService(observedUtc);
            }

            return;
        }

        if (ev.SourceEventCode == (int)EventCodes.PartyPlayerLeft)
        {
            if (ev.CharacterGuid.HasValue)
            {
                if (_localPlayerGuid.HasValue && ev.CharacterGuid.Value == _localPlayerGuid.Value)
                {
                    _partyMembers.Clear();
                    if (!string.IsNullOrWhiteSpace(_localPlayerName))
                    {
                        _partyMembers[_localPlayerGuid.Value] = _localPlayerName;
                    }

                    SyncToService(observedUtc);
                }
                else if (_partyMembers.Remove(ev.CharacterGuid.Value))
                {
                    SyncToService(observedUtc);
                }
            }

            return;
        }

        if (ev.SourceEventCode == (int)EventCodes.PartyDisbanded)
        {
            _partyMembers.Clear();
            if (_localPlayerGuid.HasValue && !string.IsNullOrWhiteSpace(_localPlayerName))
            {
                _partyMembers[_localPlayerGuid.Value] = _localPlayerName;
            }

            SyncToService(observedUtc);
        }
    }

    private void PruneNonPartyCachesIfNeeded()
    {
        if (_objectIdToGuid.Count > MaxCachedNonPartyPlayers
            || _equipmentByGuid.Count > MaxCachedNonPartyPlayers
            || _itemPowerByGuid.Count > MaxCachedNonPartyPlayers)
        {
            PruneNonPartyCaches();
        }
    }

    private void PruneNonPartyCaches()
    {
        PruneDictionary(_equipmentByGuid);
        PruneDictionary(_itemPowerByGuid);

        if (_objectIdToGuid.Count > MaxCachedNonPartyPlayers)
        {
            var staleObjectIds = _objectIdToGuid
                .Where(kvp => !IsTrackedGuid(kvp.Value))
                .Select(kvp => kvp.Key)
                .ToArray();
            foreach (var objectId in staleObjectIds)
            {
                _objectIdToGuid.Remove(objectId);
            }
        }
    }

    private void PruneDictionary<TValue>(Dictionary<Guid, TValue> map)
    {
        if (map.Count == 0)
        {
            return;
        }

        var stale = map.Keys.Where(guid => !IsTrackedGuid(guid)).ToArray();
        foreach (var guid in stale)
        {
            map.Remove(guid);
        }
    }

    private bool IsTrackedGuid(Guid guid) =>
        _partyMembers.ContainsKey(guid)
        || (_localPlayerGuid.HasValue && _localPlayerGuid.Value == guid);

    private void SyncToService(DateTime observedUtc)
    {
        var inputs = _partyMembers
            .Select(kvp => new CurrentPartyMemberInput(
                kvp.Key,
                kvp.Value,
                _itemPowerByGuid.GetValueOrDefault(kvp.Key),
                _equipmentByGuid.GetValueOrDefault(kvp.Key)))
            .ToArray();

        _service.SyncParty(inputs, _localPlayerGuid, observedUtc);
    }

    private CurrentPartyEquipment BuildEquipment(IReadOnlyList<int> slots)
    {
        CurrentPartyItemSlot? Slot(int index) =>
            index < slots.Count && slots[index] > 0 ? _resolveItemSlot(slots[index]) : null;

        return new CurrentPartyEquipment(
            MainHand: Slot(0),
            OffHand: Slot(1),
            Head: Slot(2),
            Chest: Slot(3),
            Shoes: Slot(4),
            Bag: Slot(5),
            Cape: Slot(6),
            Mount: Slot(7),
            Potion: Slot(8),
            BuffFood: Slot(9));
    }
}
