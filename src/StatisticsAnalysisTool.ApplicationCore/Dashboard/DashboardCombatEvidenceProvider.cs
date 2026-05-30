using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Dashboard;

// Attests empty entity/index/remembered/provisional/pending state at this exact
// capture start, no debug synthesis or uncaptured mutations, and completed serial handlers.
public sealed record DashboardCombatBaseline(DateTimeOffset CaptureStartedAt);

public sealed record DashboardCombatPruneParticipant(Guid CharacterGuid, long? ObjectId, string? Name,
    bool IsLocalPlayer, bool IsInParty);
// Attested exact pre-prune source fields and the UTC clock read for each eligible
// predicate. These cannot be derived from packet receipt or the legacy Damage Meter.
public sealed record DashboardCombatPruneFact(Guid CharacterGuid, long LastUpdateTicks, long Damage,
    long? PredicateUtcTicks);
public sealed record DashboardCombatPruningEvidence(DateTimeOffset CaptureStartedAt, long CaptureSequence,
    IReadOnlyList<DashboardCombatPruneFact> Entities);

/// <summary>Frozen current-WPF participant/equipment/pending proof for one complete input image.
/// No subscriptions, latest-state fallback, production binding or mutable host consumption.</summary>
public sealed class DashboardCombatEvidenceProvider
{
    private readonly Dictionary<TrackingSessionEvent, (int Type, DashboardCombatParticipantsEvidence Evidence)> _evidence
        = new(ReferenceEqualityComparer.Instance);

    public DashboardCombatEvidenceProvider(TrackingPacketSnapshot snapshot, DashboardCombatBaseline? baseline,
        Func<TrackingSessionEvent, bool?> mainCharacterAllowed,
        Func<TrackingSessionEvent, IReadOnlyDictionary<int, long>?> prices,
        Func<TrackingDashboardCombatEntityEvent, IReadOnlyList<DashboardCombatPruneParticipant>, DashboardCombatPruningEvidence?>? pruning = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot); ArgumentNullException.ThrowIfNull(mainCharacterAllowed);
        ArgumentNullException.ThrowIfNull(prices);
        var inputs = snapshot.DashboardCombatEntityEvents; var rows = snapshot.SessionEvents;
        if (baseline is null || baseline.CaptureStartedAt != snapshot.CaptureStartedAt
            || snapshot.LatestCaptureSequence is null or < 0 || inputs is null || rows is null
            || inputs.Count > 8192 || rows.Count > 65_536 || inputs.Any(x => x is null) || rows.Any(x => x is null)
            || inputs.Sum(x => (long)(x.PartyMembers?.Count ?? 0)) > 8192
            || snapshot.LatestDashboardCombatEntityEventSequence != inputs.Count
            || snapshot.LatestSessionEventSequence != rows.Count
            || !inputs.Select(x => x.Sequence).SequenceEqual(Enumerable.Range(1, inputs.Count).Select(x => (long)x))
            || !rows.Select(x => x.Sequence).SequenceEqual(Enumerable.Range(1, rows.Count).Select(x => (long)x))
            || inputs.Any(x => x.CaptureSequence <= 0 || x.CaptureSequence > snapshot.LatestCaptureSequence)
            || rows.Any(x => x.CaptureSequence is null or <= 0 || x.CaptureSequence > snapshot.LatestCaptureSequence)
            || inputs.Zip(inputs.Skip(1)).Any(x => x.First.CaptureSequence >= x.Second.CaptureSequence)
            || rows.Zip(rows.Skip(1)).Any(x => x.First.CaptureSequence > x.Second.CaptureSequence)
            || rows.Where(x => x.DashboardCombat is not null).GroupBy(x => x.CaptureSequence).Any(x => x.Count() != 1)) return;

        var state = new EntityState(baseline.CaptureStartedAt); var index = 0;
        IReadOnlyList<DashboardPendingCombatKill> pending = [];
        var complete = true;
        foreach (var value in rows)
        {
            while (index < inputs.Count && inputs[index].CaptureSequence <= value.CaptureSequence)
            {
                var input = inputs[index++];
                if (complete) complete = state.Apply(input, pruning);
            }
            var raw = value.DashboardCombat;
            if (raw is null) continue;
            if (!complete) continue;
            if (raw.AfterDashboardCombatEntityEventSequence != index || value.ReceivedAtUtc is null
                || value.Player is null || value.Player.ObjectId != state.LocalId
                || value.Player.CharacterGuid != state.LocalGuid || value.Player.CharacterName != state.LocalName
                || value.ValueKind is not null || value.Value != 0 || value.DashboardLoot is not null
                || value.DashboardEconomy is not null || value.DashboardMobs is not null)
            { complete = false; continue; }
            var now = value.ReceivedAtUtc.Value.UtcDateTime;
            if (raw.EventCode == (int)EventCodes.KilledPlayer)
            {
                if (!state.LocalId.HasValue || state.LocalId != raw.KillerObjectId || string.IsNullOrWhiteSpace(raw.VictimName)) continue;
                var allowed = mainCharacterAllowed(value);
                if (allowed is null) { complete = false; continue; }
                if (!allowed.Value) continue;
                var proof = Freeze(state.LocalName, state.LocalEquipment(), raw.VictimName, state.Equipment(raw.VictimObjectId), value);
                if (proof is null) { complete = false; continue; }
                pending = DashboardCombatEntries.Track(pending, new(raw.VictimObjectId, raw.VictimName, proof.Killer, proof.Victim, now));
                if (pending.Count > 8192) complete = false;
                continue;
            }
            if (raw.EventCode != (int)EventCodes.Died && raw.EventCode != (int)EventCodes.KnockedDown)
            { complete = false; continue; }
            // WPF consumes before result validity and before AddPlayerCombatEvent's character gate.
            var take = DashboardCombatEntries.Take(pending, raw.VictimObjectId, raw.VictimName, now);
            pending = take.Remaining;
            var type = DashboardCombatRules.ResultType(raw.VictimObjectId, raw.VictimName, raw.KillerObjectId,
                raw.KillerName, raw.IsLethal, state.LocalId, state.LocalName);
            if (type < 0) continue;
            DashboardCombatParticipantsEvidence? evidence;
            if (type is 18 or 21)
                evidence = take.Taken is { } candidate ? new(candidate.Killer, candidate.Victim)
                    : Freeze(state.LocalName, state.LocalEquipment(), raw.VictimName, state.Equipment(raw.VictimObjectId), value);
            else
                evidence = Freeze(raw.KillerName, raw.KillerObjectId > 0 ? state.Equipment(raw.KillerObjectId) : state.Equipment(raw.KillerName),
                    state.LocalName, state.LocalEquipment(), value);
            if (evidence is not null) _evidence.Add(value, (type, evidence));
        }

        DashboardCombatParticipantsEvidence? Freeze(string? killer, IReadOnlyList<int>? killerIds,
            string? victim, IReadOnlyList<int>? victimIds, TrackingSessionEvent value)
        {
            // Null here is ambiguity/unavailable; [] is attested no remembered equipment.
            if (killerIds is null || victimIds is null) return null;
            var catalog = prices(value);
            if (catalog is null || catalog.Count > 65_536) return null;
            // Freeze only the at-most-twenty relevant indexes, not a full catalog per result.
            var frozen = killerIds.Concat(victimIds).Where(id => id > 0).Distinct()
                .ToDictionary(id => id, id => catalog.GetValueOrDefault(id));
            long Average(int id) => frozen.GetValueOrDefault(id);
            return new(DashboardCombatEntries.Snapshot(killer, killerIds, Average), DashboardCombatEntries.Snapshot(victim, victimIds, Average));
        }
    }

    public DashboardCombatParticipantsEvidence? Resolve(TrackingSessionEvent value, int type)
        => _evidence.TryGetValue(value, out var evidence) && evidence.Type == type ? evidence.Evidence : null;

    private sealed class EntityState(DateTimeOffset captureStartedAt)
    {
        private readonly Dictionary<Guid, Entity> _entities = [];
        private readonly Dictionary<long, Guid> _index = [];
        private readonly Dictionary<Guid, IReadOnlyList<int>> _remembered = [];
        private readonly Dictionary<long, (IReadOnlyList<int> Slots, DateTimeOffset At)> _provisional = [];
        public long? LocalId { get; private set; }
        public Guid? LocalGuid { get; private set; }
        public string? LocalName { get; private set; }

        public bool Apply(TrackingDashboardCombatEntityEvent input,
            Func<TrackingDashboardCombatEntityEvent, IReadOnlyList<DashboardCombatPruneParticipant>, DashboardCombatPruningEvidence?>? pruning)
        {
            if (input.HasIncompleteEvidence || input.ReceivedAtUtc is null || !Enum.IsDefined(input.Kind)) return false;
            if (input.Kind == TrackingDashboardCombatEntityEventKind.UnsupportedMutation)
            {
                if (input.SourceEventCode is not null && input.SourceOperationCode is not null) return false;
                // These stage item/spell inference only. The audited upstream has
                // no DetectUsedWeapon callers; baseline excludes uncaptured invocation.
                if (input.SourceEventCode is (int)EventCodes.NewEquipmentItem or (int)EventCodes.ActiveSpellEffectsUpdate) return true;
                if (input.SourceOperationCode == (int)OperationCodes.ChangeCluster) return Prune(input, pruning);
                if (input.SourceEventCode == (int)EventCodes.PartyPlayerJoined)
                {
                    if (!input.CharacterGuid.HasValue || input.Name is null) return false;
                    if (!Add(input.CharacterGuid.Value, null, input.Name, false, null, input.ReceivedAtUtc.Value)) return false;
                    _entities[input.CharacterGuid.Value].Party = true;
                    return true;
                }
                if (input.SourceEventCode == (int)EventCodes.PartyJoined)
                {
                    if (input.PartyMembers is null || input.PartyMembers.Count > 8192
                        || input.PartyMembers.Any(x => x is null || x.CharacterGuid == Guid.Empty || string.IsNullOrWhiteSpace(x.Name))
                        || input.PartyMembers.Select(x => x.CharacterGuid).Distinct().Count() != input.PartyMembers.Count
                        || _entities.Values.Count(x => x.Local) > 1) return false;
                    ResetParty();
                    foreach (var member in input.PartyMembers)
                    {
                        if (!_entities.ContainsKey(member.CharacterGuid)
                            && !Add(member.CharacterGuid, null, member.Name, false, null, input.ReceivedAtUtc.Value)) return false;
                        _entities[member.CharacterGuid].Party = true;
                    }
                    return true;
                }
                if (input.SourceEventCode == (int)EventCodes.PartyPlayerLeft)
                {
                    if (!input.CharacterGuid.HasValue) return true;
                    var locals = _entities.Values.Where(x => x.Local).Take(2).ToArray();
                    if (locals.Length > 1) return false;
                    // GetLocalEntity returns a nullable default pair even when no local exists.
                    if (input.CharacterGuid == (locals.SingleOrDefault()?.Guid ?? Guid.Empty))
                    { ResetParty(); if (locals.Length == 1) locals[0].Party = true; }
                    else if (_entities.TryGetValue(input.CharacterGuid.Value, out var left)) left.Party = false;
                    return true;
                }
                if (input.SourceEventCode == (int)EventCodes.PartyDisbanded)
                {
                    var locals = _entities.Values.Where(x => x.Local).Take(2).ToArray();
                    if (locals.Length > 1) return false;
                    ResetParty(); if (locals.Length == 1) locals[0].Party = true;
                    return true;
                }
                return false;
            }
            if (input.Kind is TrackingDashboardCombatEntityEventKind.Inspection or TrackingDashboardCombatEntityEventKind.Leave) return true;
            if (input.Kind == TrackingDashboardCombatEntityEventKind.Join)
            {
                LocalId = input.ObjectId; LocalGuid = input.CharacterGuid; LocalName = input.Name;
                // Join always sets LocalUserData; adding its entity separately requires InteractGuid and ID.
                if (input.InteractGuid.HasValue && input.ObjectId.HasValue)
                {
                    var guid = input.CharacterGuid ?? Guid.Empty;
                    if (!Add(guid, input.ObjectId, input.Name, true, null, input.ReceivedAtUtc.Value)) return false;
                    _entities[guid].Party = true;
                }
                return true;
            }
            if (input.EquipmentSlots is null || input.EquipmentSlots.Count != 10) return false;
            var slots = Array.AsReadOnly(input.EquipmentSlots.ToArray());
            if (input.Kind == TrackingDashboardCombatEntityEventKind.NewCharacter)
            {
                if (input.CharacterGuid.HasValue && input.ObjectId.HasValue)
                    return Add(input.CharacterGuid.Value, input.ObjectId, input.Name, false, slots, input.ReceivedAtUtc.Value);
            }
            else if (input.ObjectId.HasValue)
            {
                var entity = Find(input.ObjectId.Value);
                if (entity is not null) { entity.Slots = slots; Remember(entity); }
                else _provisional.TryAdd(input.ObjectId.Value, (slots, input.ReceivedAtUtc.Value));
            }
            return true;
        }

        private void ResetParty() { foreach (var entity in _entities.Values) entity.Party = false; }

        private bool Prune(TrackingDashboardCombatEntityEvent input,
            Func<TrackingDashboardCombatEntityEvent, IReadOnlyList<DashboardCombatPruneParticipant>, DashboardCombatPruningEvidence?>? pruning)
        {
            var roster = Array.AsReadOnly(_entities.Values.Select(x => new DashboardCombatPruneParticipant(x.Guid, x.Id, x.Name, x.Local, x.Party)).ToArray());
            var evidence = pruning?.Invoke(input, roster);
            if (evidence is null || evidence.CaptureStartedAt != captureStartedAt
                || evidence.CaptureSequence != input.CaptureSequence || evidence.Entities is null
                || evidence.Entities.Count != roster.Count || evidence.Entities.Any(x => x is null)
                || evidence.Entities.Select(x => x.CharacterGuid).Distinct().Count() != roster.Count) return false;
            var facts = evidence.Entities.ToDictionary(x => x.CharacterGuid);
            var remove = new List<Entity>();
            foreach (var entity in _entities.Values)
            {
                if (!facts.TryGetValue(entity.Guid, out var fact) || fact.LastUpdateTicks < DateTime.MinValue.Ticks
                    || fact.LastUpdateTicks > DateTime.MaxValue.Ticks
                    || fact.PredicateUtcTicks is < 0 || fact.PredicateUtcTicks > DateTime.MaxValue.Ticks) return false;
                if (entity.Local || fact.Damage > 0 || entity.Party) continue;
                if (fact.PredicateUtcTicks is null || fact.LastUpdateTicks > DateTime.MaxValue.Ticks - TimeSpan.FromMinutes(2).Ticks) return false;
                if (fact.LastUpdateTicks + TimeSpan.FromMinutes(2).Ticks < fact.PredicateUtcTicks) remove.Add(entity);
            }
            foreach (var entity in remove) { RemoveIndex(entity); _entities.Remove(entity.Guid); }
            foreach (var entity in _entities.Values.Where(x => !x.Local)) { RemoveIndex(entity); entity.Id = null; }
            return true;
        }

        private bool Add(Guid guid, long? id, string? name, bool local, IReadOnlyList<int>? slots, DateTimeOffset at)
        {
            if (!_entities.ContainsKey(guid) && _entities.Count >= 8192) return false;
            var incomingId = id;
            var party = false;
            if (_entities.Remove(guid, out var old))
            {
                RemoveIndex(old); id ??= old.Id; slots ??= old.Slots;
                party = old.Party;
                if (name == "PA" && old.Name is not null) name = old.Name;
            }
            else if (local)
            {
                foreach (var stale in _entities.Values.Where(x => x.Local && x.Guid != guid).ToArray())
                { RemoveIndex(stale); _entities.Remove(stale.Guid); }
            }
            // Selection precedes cleanup; cleanup uses TimeSpan.Seconds, not TotalSeconds.
            if (incomingId.HasValue && _provisional.TryGetValue(incomingId.Value, out var provisional))
            {
                foreach (var expired in _provisional.Where(x => (at - x.Value.At).Seconds >= 30).Select(x => x.Key).ToArray())
                    _provisional.Remove(expired);
                slots = provisional.Slots; _provisional.Remove(incomingId.Value);
            }
            var next = new Entity(guid, id, name, local, slots);
            next.Party = party;
            Remember(next); _entities.Add(guid, next);
            if (id.HasValue) _index[id.Value] = guid;
            return true;
        }
        private void RemoveIndex(Entity entity)
        { if (entity.Id.HasValue && _index.GetValueOrDefault(entity.Id.Value) == entity.Guid) _index.Remove(entity.Id.Value); }
        private void Remember(Entity entity)
        { if (entity.Guid != Guid.Empty && entity.Slots?.Any(x => x > 0) == true) _remembered[entity.Guid] = entity.Slots; }
        private Entity? Find(long id) => _index.TryGetValue(id, out var guid) && _entities.TryGetValue(guid, out var entity) && entity.Id == id ? entity : null;
        public IReadOnlyList<int>? Equipment(long id) => Equipment(Find(id));
        public IReadOnlyList<int>? Equipment(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return [];
            var matches = _entities.Values.Where(x => string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
            // WPF's concurrent-dictionary first match is not certified when names collide.
            return matches.Length > 1 ? null : Equipment(matches.SingleOrDefault());
        }
        public IReadOnlyList<int>? LocalEquipment()
        {
            var matches = _entities.Values.Where(x => x.Local).Take(2).ToArray();
            if (matches.Length > 1) return null;
            if (matches.Length == 1) return Equipment(matches[0]);
            return LocalGuid.HasValue ? _remembered.GetValueOrDefault(LocalGuid.Value) ?? [] : [];
        }
        private IReadOnlyList<int> Equipment(Entity? entity)
        {
            if (entity is null) return [];
            if (entity.Slots?.Any(x => x > 0) == true) { Remember(entity); return entity.Slots; }
            return _remembered.GetValueOrDefault(entity.Guid) ?? [];
        }
        private sealed class Entity(Guid guid, long? id, string? name, bool local, IReadOnlyList<int>? slots)
        {
            public Guid Guid { get; } = guid;
            public long? Id { get; set; } = id;
            public string? Name { get; } = name;
            public bool Local { get; } = local;
            public bool Party { get; set; }
            public IReadOnlyList<int>? Slots { get; set; } = slots;
        }
    }
}
