using StatisticsAnalysisTool.ApplicationCore.Dashboard;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.DamageMeter;

public sealed record CurrentDamageMeterZoneContext(
    string ClusterKey,
    string ClusterName,
    DashboardContentType ContentType,
    int MapTier);

public sealed record CurrentDamageMeterSpellMetadata(
    bool? IgnoresArmorAgainstPlayers,
    bool? IgnoresArmorAgainstMobs);

public sealed record CurrentDamageMeterCaptureReplayResult(
    int ProcessedHealthEventCount,
    int ProcessedLifecycleEventCount,
    int ProcessedMobCacheEventCount,
    bool HasSequenceGap,
    long? LastHealthSequence,
    long? LastLifecycleSequence,
    long? LastMobCacheSequence);

public sealed class CurrentDamageMeterCaptureAdapter
{
    private const int MaxTrackedMobs = 512;
    private const int MaxCachedPlayerWeapons = 2048;
    private readonly CurrentDamageStatsTracker _statsTracker;
    private readonly Func<TrackingZoneIdentity?, CurrentDamageMeterZoneContext> _resolveZone;
    private readonly Func<int, CurrentDamageMeterSpellMetadata?>? _resolveSpellMetadata;
    private readonly Func<int, double, int, CurrentCombatMobMetadata?>? _resolveMobMetadata;
    private readonly Dictionary<Guid, int> _mainHandByPlayerGuid = [];
    private readonly Dictionary<Guid, double> _lastPlayerHealthByGuid = [];
    private readonly HashSet<Guid> _inCombatPartyMembers = [];
    private readonly Dictionary<DashboardContentType, CurrentDamageStatsTracker> _statsTrackersByContent = [];
    private readonly Dictionary<DashboardContentType, Dictionary<Guid, ContentPlayerState>> _playersByContent = [];
    private readonly Dictionary<long, CurrentCombatMobMetadata> _mobMetadataByObjectId = [];
    private readonly Dictionary<long, CurrentCombatMobDamageStats> _mobsByObjectId = [];
    private CurrentDamageMeterZoneContext _currentZone = new(string.Empty, string.Empty, DashboardContentType.Others, -1);
    private bool _combatModeWasCombatOver;
    private long _mobVersion;
    private DateTimeOffset? _lastCaptureStartedAt;
    private long _lastHealthSequence;
    private long _lastLifecycleSequence;
    private long _lastMobCacheSequence;
    private bool _hasSequenceGap;

    public CurrentDamageMeterCaptureAdapter(
        CurrentDamageStatsTracker statsTracker,
        Func<TrackingZoneIdentity?, CurrentDamageMeterZoneContext>? resolveZone = null,
        Func<int, CurrentDamageMeterSpellMetadata?>? resolveSpellMetadata = null,
        Func<int, double, int, CurrentCombatMobMetadata?>? resolveMobMetadata = null)
    {
        _statsTracker = statsTracker ?? throw new ArgumentNullException(nameof(statsTracker));
        _resolveZone = resolveZone ?? DefaultResolveZone;
        _resolveSpellMetadata = resolveSpellMetadata;
        _resolveMobMetadata = resolveMobMetadata;
    }

    public CurrentDamageStatsTracker StatsTracker => _statsTracker;
    public long LastHealthSequence => _lastHealthSequence;
    public long LastLifecycleSequence => _lastLifecycleSequence;
    public long LastMobCacheSequence => _lastMobCacheSequence;
    public bool HasSequenceGap => _hasSequenceGap;

    public IReadOnlyList<CurrentCombatMobDamageStats> SnapshotMobs() =>
        _mobsByObjectId.Values.Select(m => m.Clone()).ToArray();

    public CurrentDamageStatsSnapshotDto CreateStatsSnapshot(
        DashboardContentType? contentType = null,
        IEnumerable<Guid>? activePlayerGuids = null,
        IEnumerable<Guid>? healingPlayerGuids = null,
        Func<int, int>? resolvePresentationSpellIndex = null,
        Func<int, string?>? resolveSpellUniqueName = null)
    {
        var tracker = contentType.HasValue
            ? _statsTrackersByContent.GetValueOrDefault(contentType.Value)
            : _statsTracker;
        if (tracker is null)
        {
            return new CurrentDamageStatsSnapshotDto();
        }

        return tracker.CreateSnapshot(
            activePlayerGuids,
            healingPlayerGuids,
            resolvePresentationSpellIndex,
            resolveSpellUniqueName);
    }

    public IReadOnlyList<DamageMeterPlayerSnapshot> SnapshotContentPlayers(
        DashboardContentType contentType)
    {
        if (!_playersByContent.TryGetValue(contentType, out var players)
            || players.Count == 0)
        {
            return [];
        }

        return players.Values
            .Where(x => x.Damage > 0 || x.Heal > 0 || x.Overheal > 0 || x.TakenDamage > 0)
            .Select(x => x.ToSnapshot(_mainHandByPlayerGuid.GetValueOrDefault(x.CharacterGuid)))
            .OrderByDescending(x => x.Damage)
            .ThenBy(x => x.Name, StringComparer.Ordinal)
            .ToArray();
    }

    public void ClearSessionStats()
    {
        _statsTracker.Clear();
        foreach (var tracker in _statsTrackersByContent.Values)
        {
            tracker.Clear();
        }

        _statsTrackersByContent.Clear();
        _playersByContent.Clear();
        _lastPlayerHealthByGuid.Clear();
        _mobsByObjectId.Clear();
        _mobVersion = 0;
    }

    public void Reset()
    {
        ClearSessionStats();
        _mainHandByPlayerGuid.Clear();
        _mobMetadataByObjectId.Clear();
        _currentZone = new(string.Empty, string.Empty, DashboardContentType.Others, -1);
        _combatModeWasCombatOver = false;
        _lastCaptureStartedAt = null;
        _lastHealthSequence = 0;
        _lastLifecycleSequence = 0;
        _lastMobCacheSequence = 0;
        _hasSequenceGap = false;
    }

    public CurrentDamageMeterCaptureReplayResult Apply(
        TrackingPacketSnapshot? snapshot,
        bool onlyDamageToPlayersCounts = false,
        bool isTrackingActive = true,
        bool resetByMapChange = false,
        bool resetBeforeCombat = false)
    {
        if (snapshot is null)
        {
            return new CurrentDamageMeterCaptureReplayResult(
                0,
                0,
                0,
                _hasSequenceGap,
                _lastHealthSequence == 0 ? null : _lastHealthSequence,
                _lastLifecycleSequence == 0 ? null : _lastLifecycleSequence,
                _lastMobCacheSequence == 0 ? null : _lastMobCacheSequence);
        }

        if (_lastCaptureStartedAt != snapshot.CaptureStartedAt)
        {
            _lastCaptureStartedAt = snapshot.CaptureStartedAt;
            _lastHealthSequence = 0;
            _lastLifecycleSequence = 0;
            _lastMobCacheSequence = 0;
            _hasSequenceGap = false;
        }

        var processedMobCache = ApplyMobCacheEvents(snapshot);
        var (processedHealth, processedLifecycle) = ApplyInterleavedCombatEvents(
            snapshot,
            onlyDamageToPlayersCounts,
            isTrackingActive,
            resetByMapChange,
            resetBeforeCombat);

        return new CurrentDamageMeterCaptureReplayResult(
            processedHealth,
            processedLifecycle,
            processedMobCache,
            _hasSequenceGap,
            _lastHealthSequence == 0 ? null : _lastHealthSequence,
            _lastLifecycleSequence == 0 ? null : _lastLifecycleSequence,
            _lastMobCacheSequence == 0 ? null : _lastMobCacheSequence);
    }

    private int ApplyMobCacheEvents(TrackingPacketSnapshot snapshot)
    {
        var events = snapshot.DashboardMobCacheEvents ?? [];
        var latestSeq = snapshot.LatestDashboardMobCacheEventSequence ?? 0;

        if (events.Count == 0)
        {
            if (latestSeq > _lastMobCacheSequence)
            {
                _hasSequenceGap = true;
                _lastMobCacheSequence = latestSeq;
            }

            return 0;
        }

        if (events[0].Sequence > _lastMobCacheSequence + 1)
        {
            _hasSequenceGap = true;
        }

        var processed = 0;
        foreach (var ev in events)
        {
            if (ev.Sequence <= _lastMobCacheSequence)
            {
                continue;
            }

            if (ev.EventCode == (int)EventCodes.NewMob
                && ev.ObjectId is > 0
                && ev.Batch?.Observations is { Count: > 0 })
            {
                var obs = ev.Batch.Observations[0];
                var meta = _resolveMobMetadata?.Invoke(obs.MobIndex, obs.HitPointsMax, _currentZone.MapTier)
                           ?? new CurrentCombatMobMetadata(
                               obs.MobIndex,
                               $"MOB_{obs.MobIndex}",
                               string.Empty,
                               obs.HitPointsMax,
                               _currentZone.MapTier,
                               IsProvisional: false);
                _mobMetadataByObjectId[ev.ObjectId.Value] = meta;
                if (_mobsByObjectId.TryGetValue(ev.ObjectId.Value, out var existingMob))
                {
                    existingMob.UpdateMob(meta);
                    existingMob.MarkUpdated(++_mobVersion);
                }
            }
            else if (ev.OperationCode is (int)OperationCodes.Join or (int)OperationCodes.ChangeCluster)
            {
                _mobMetadataByObjectId.Clear();
            }

            _lastMobCacheSequence = ev.Sequence;
            processed++;
        }

        if (latestSeq > _lastMobCacheSequence)
        {
            _hasSequenceGap = true;
            _lastMobCacheSequence = latestSeq;
        }

        return processed;
    }

    private (int ProcessedHealth, int ProcessedLifecycle) ApplyInterleavedCombatEvents(
        TrackingPacketSnapshot snapshot,
        bool onlyDamageToPlayersCounts,
        bool isTrackingActive,
        bool resetByMapChange,
        bool resetBeforeCombat)
    {
        var healthEvents = snapshot.CombatHealthEvents ?? [];
        var latestHealthSeq = snapshot.LatestCombatHealthEventSequence ?? 0;
        var lifecycleEvents = snapshot.CombatLifecycleEvents ?? [];
        var latestLifecycleSeq = snapshot.LatestCombatLifecycleEventSequence ?? 0;

        if (healthEvents.Count == 0)
        {
            if (latestHealthSeq > _lastHealthSequence)
            {
                _hasSequenceGap = true;
                _lastHealthSequence = latestHealthSeq;
            }
        }
        else if (healthEvents[0].Sequence > _lastHealthSequence + 1)
        {
            _hasSequenceGap = true;
        }

        if (lifecycleEvents.Count == 0)
        {
            if (latestLifecycleSeq > _lastLifecycleSequence)
            {
                _hasSequenceGap = true;
                _lastLifecycleSequence = latestLifecycleSeq;
            }
        }
        else if (lifecycleEvents[0].Sequence > _lastLifecycleSequence + 1)
        {
            _hasSequenceGap = true;
        }

        var unseenHealth = healthEvents.Where(e => e.Sequence > _lastHealthSequence).ToList();
        var unseenLifecycle = lifecycleEvents.Where(e => e.Sequence > _lastLifecycleSequence).ToList();

        var hIdx = 0;
        var lIdx = 0;
        var processedHealth = 0;
        var processedLifecycle = 0;

        while (hIdx < unseenHealth.Count || lIdx < unseenLifecycle.Count)
        {
            var canTakeLifecycle = lIdx < unseenLifecycle.Count
                                   && (hIdx >= unseenHealth.Count
                                       || unseenLifecycle[lIdx].AfterCombatHealthEventSequence < unseenHealth[hIdx].Sequence);
            if (canTakeLifecycle)
            {
                var lc = unseenLifecycle[lIdx++];
                ApplyLifecycleEvent(lc, resetByMapChange, resetBeforeCombat);
                _lastLifecycleSequence = lc.Sequence;
                processedLifecycle++;
            }
            else
            {
                var he = unseenHealth[hIdx++];
                if (isTrackingActive)
                {
                    ApplyHealthEvent(he, onlyDamageToPlayersCounts);
                }

                _lastHealthSequence = he.Sequence;
                processedHealth++;
            }
        }

        if (latestHealthSeq > _lastHealthSequence)
        {
            _hasSequenceGap = true;
            _lastHealthSequence = latestHealthSeq;
        }

        if (latestLifecycleSeq > _lastLifecycleSequence)
        {
            _hasSequenceGap = true;
            _lastLifecycleSequence = latestLifecycleSeq;
        }

        return (processedHealth, processedLifecycle);
    }

    private void ApplyLifecycleEvent(
        TrackingCombatLifecycleEvent lc,
        bool resetByMapChange,
        bool resetBeforeCombat)
    {
        if (lc.Kind == TrackingCombatLifecycleEventKind.ZoneChanged)
        {
            foreach (var contentMap in _playersByContent.Values)
            {
                foreach (var player in contentMap.Values)
                {
                    player.CloseActiveCombatInterval(lc.OccurredAt);
                }
            }

            _inCombatPartyMembers.Clear();
            _currentZone = _resolveZone(lc.Zone);
            if (resetByMapChange)
            {
                ClearSessionStats();
            }

            return;
        }

        if (lc.Kind == TrackingCombatLifecycleEventKind.CombatStateChanged
            && lc.Participant is
            {
                Type: TrackingCombatParticipantType.Player,
                IsInParty: true,
                CharacterGuid: { } combatGuid
            }
            && combatGuid != Guid.Empty)
        {
            var isInCombat = lc.InActiveCombat || lc.InPassiveCombat;
            if (_combatModeWasCombatOver && isInCombat && resetBeforeCombat)
            {
                ClearSessionStats();
                _combatModeWasCombatOver = false;
            }

            if (isInCombat)
            {
                _inCombatPartyMembers.Add(combatGuid);
                var contentPlayer = GetOrAddContentPlayer(_currentZone.ContentType, combatGuid, lc.Participant.Name);
                contentPlayer.UpdateCombatTime(true, lc.OccurredAt);
            }
            else
            {
                _inCombatPartyMembers.Remove(combatGuid);
                foreach (var contentMap in _playersByContent.Values)
                {
                    if (contentMap.TryGetValue(combatGuid, out var existing))
                    {
                        existing.UpdateCombatTime(false, lc.OccurredAt);
                    }
                }

                if (_inCombatPartyMembers.Count == 0)
                {
                    _combatModeWasCombatOver = true;
                }
            }

            return;
        }

        if (lc.Kind == TrackingCombatLifecycleEventKind.EquipmentChanged
            && lc.Participant?.CharacterGuid is { } guid
            && guid != Guid.Empty
            && lc.Equipment is not null)
        {
            if (_mainHandByPlayerGuid.Count >= MaxCachedPlayerWeapons
                && !_mainHandByPlayerGuid.ContainsKey(guid))
            {
                _mainHandByPlayerGuid.Clear();
            }

            _mainHandByPlayerGuid[guid] = lc.Equipment.MainHand;
        }
    }

    private void ApplyHealthEvent(TrackingCombatHealthEvent he, bool onlyDamageToPlayersCounts)
    {
        if (he.Causer is null || he.Affected is null)
        {
            return;
        }

        var timestampUtc = he.OccurredAt.UtcDateTime;
        var contentType = _currentZone.ContentType;

        if (he.Causer is
            {
                Type: TrackingCombatParticipantType.Player,
                IsInParty: true,
                CharacterGuid: { } causerGuid
            }
            && causerGuid != Guid.Empty)
        {
            var contentTracker = GetOrAddContentTracker(contentType);

            if (he.HealthChange < 0)
            {
                var isMobTarget = he.Affected.Type != TrackingCombatParticipantType.Player;
                if (onlyDamageToPlayersCounts && isMobTarget)
                {
                    return;
                }

                if (he.Affected.ObjectId == he.Causer.ObjectId)
                {
                    return;
                }

                var damage = (long)Math.Round(Math.Abs(he.HealthChange), MidpointRounding.AwayFromZero);
                if (damage > 0)
                {
                    var effectType = he.EffectType switch
                    {
                        1 => CurrentDamageEffectType.Physical,
                        2 => CurrentDamageEffectType.Magic,
                        _ => CurrentDamageEffectType.Unknown
                    };
                    var spellMeta = _resolveSpellMetadata?.Invoke(he.CausingSpellIndex);
                    var damageType = CurrentDamageMeterRules.ResolveDamageType(
                        effectType,
                        spellMeta?.IgnoresArmorAgainstPlayers,
                        spellMeta?.IgnoresArmorAgainstMobs,
                        isMobTarget);

                    _statsTracker.RecordDamage(
                        causerGuid,
                        he.Causer.Name,
                        he.Affected.ObjectId,
                        damage,
                        he.NewHealthValue ?? 1d,
                        isMobTarget,
                        he.CausingSpellIndex,
                        damageType,
                        timestampUtc);
                    contentTracker.RecordDamage(
                        causerGuid,
                        he.Causer.Name,
                        he.Affected.ObjectId,
                        damage,
                        he.NewHealthValue ?? 1d,
                        isMobTarget,
                        he.CausingSpellIndex,
                        damageType,
                        timestampUtc);

                    var weaponItemIndex = _mainHandByPlayerGuid.GetValueOrDefault(causerGuid);
                    var contentPlayer = GetOrAddContentPlayer(contentType, causerGuid, he.Causer.Name);
                    contentPlayer.RecordContributionWeapon(weaponItemIndex);
                    contentPlayer.Damage += damage;
                    contentPlayer.CombatStart ??= he.OccurredAt;
                    contentPlayer.AddSpell(he.CausingSpellIndex, DamageMeterContributionType.Damage, damage, weaponItemIndex);

                    if (he.Affected.Type == TrackingCombatParticipantType.Mob && he.Affected.ObjectId > 0)
                    {
                        var mobStats = GetOrCreateMobStats(he.Affected, timestampUtc);
                        mobStats.RecordDamage(
                            causerGuid,
                            he.Causer.Name,
                            he.CausingSpellIndex,
                            weaponItemIndex,
                            damage,
                            timestampUtc);
                        mobStats.MarkUpdated(++_mobVersion);
                    }
                }
            }
            else if (he.HealthChange > 0)
            {
                if (onlyDamageToPlayersCounts && he.Affected.Type != TrackingCombatParticipantType.Player)
                {
                    return;
                }

                var heal = (long)Math.Round(he.HealthChange, MidpointRounding.AwayFromZero);
                if (heal > 0)
                {
                    var weaponItemIndex = _mainHandByPlayerGuid.GetValueOrDefault(causerGuid);
                    var contentPlayer = GetOrAddContentPlayer(contentType, causerGuid, he.Causer.Name);
                    contentPlayer.RecordContributionWeapon(weaponItemIndex);
                    contentPlayer.CombatStart ??= he.OccurredAt;

                    if (IsMaxHealthReached(he))
                    {
                        _statsTracker.RecordOverheal(causerGuid, he.Causer.Name, heal);
                        contentTracker.RecordOverheal(causerGuid, he.Causer.Name, heal);
                        contentPlayer.Overheal += heal;
                    }
                    else
                    {
                        _statsTracker.RecordHeal(causerGuid, he.Causer.Name, heal);
                        contentTracker.RecordHeal(causerGuid, he.Causer.Name, heal);
                        contentPlayer.Heal += heal;
                        contentPlayer.AddSpell(he.CausingSpellIndex, DamageMeterContributionType.Heal, heal, weaponItemIndex);
                    }
                }
            }
        }

        if (he.HealthChange < 0
            && he.Affected.Type == TrackingCombatParticipantType.Player
            && he.Affected.CharacterGuid is { } damagedPlayerGuid
            && damagedPlayerGuid != Guid.Empty
            && he.NewHealthValue is { } damagedNewHealth)
        {
            _lastPlayerHealthByGuid[damagedPlayerGuid] = damagedNewHealth;
        }

        if (he.HealthChange < 0
            && he.Affected.ObjectId != he.Causer.ObjectId
            && he.Affected is
            {
                Type: TrackingCombatParticipantType.Player,
                IsInParty: true,
                CharacterGuid: { } affectedGuid
            }
            && affectedGuid != Guid.Empty)
        {
            var taken = (long)Math.Round(Math.Abs(he.HealthChange), MidpointRounding.AwayFromZero);
            if (taken > 0)
            {
                GetOrAddContentPlayer(contentType, affectedGuid, he.Affected.Name).TakenDamage += taken;
            }
        }
    }

    private bool IsMaxHealthReached(TrackingCombatHealthEvent combatEvent)
    {
        if (combatEvent.Affected.CharacterGuid is not { } affectedGuid
            || combatEvent.NewHealthValue is not { } newHealth)
        {
            return false;
        }

        if (_lastPlayerHealthByGuid.TryGetValue(affectedGuid, out var previousHealth)
            && previousHealth.CompareTo(newHealth) == 0)
        {
            return true;
        }

        _lastPlayerHealthByGuid[affectedGuid] = newHealth;
        return false;
    }

    private CurrentDamageStatsTracker GetOrAddContentTracker(DashboardContentType contentType)
    {
        if (!_statsTrackersByContent.TryGetValue(contentType, out var tracker))
        {
            tracker = new CurrentDamageStatsTracker();
            _statsTrackersByContent[contentType] = tracker;
        }

        return tracker;
    }

    private ContentPlayerState GetOrAddContentPlayer(
        DashboardContentType contentType,
        Guid characterGuid,
        string name)
    {
        if (!_playersByContent.TryGetValue(contentType, out var byGuid))
        {
            byGuid = [];
            _playersByContent[contentType] = byGuid;
        }

        if (!byGuid.TryGetValue(characterGuid, out var player))
        {
            player = new ContentPlayerState(characterGuid, name);
            byGuid[characterGuid] = player;
        }
        else if (!string.IsNullOrWhiteSpace(name))
        {
            player.Name = name;
        }

        return player;
    }

    private sealed class ContentPlayerState(Guid characterGuid, string name)
    {
        private readonly Dictionary<(int SpellIndex, DamageMeterContributionType Type), ContentSpellState> _spells = [];
        public Guid CharacterGuid { get; } = characterGuid;
        public string Name { get; set; } = name ?? string.Empty;
        public long Damage { get; set; }
        public long Heal { get; set; }
        public long Overheal { get; set; }
        public long TakenDamage { get; set; }
        public DateTimeOffset? CombatStart { get; set; }
        public TimeSpan CombatTime { get; private set; }
        public List<DamageMeterCombatInterval> CombatIntervals { get; } = [];
        public int LastContributionWeaponItemIndex { get; private set; }

        public void RecordContributionWeapon(int weaponItemIndex)
        {
            if (weaponItemIndex > 0)
            {
                LastContributionWeaponItemIndex = weaponItemIndex;
            }
        }

        public void AddSpell(int spellIndex, DamageMeterContributionType type, long value, int itemIndex)
        {
            var normalized = Math.Max(0, spellIndex);
            var key = (normalized, type);
            if (!_spells.TryGetValue(key, out var spell))
            {
                spell = new ContentSpellState(normalized, type);
                _spells[key] = spell;
            }

            if (itemIndex > 0)
            {
                spell.ItemIndex = itemIndex;
            }

            spell.Value += value;
            spell.Ticks++;
        }

        public void UpdateCombatTime(bool isInCombat, DateTimeOffset occurredAt)
        {
            if (isInCombat && CombatIntervals.Any(x => x.EndTime is null))
            {
                return;
            }

            if (isInCombat)
            {
                FoldCompleted();
                CombatIntervals.Add(new DamageMeterCombatInterval(occurredAt, null));
                return;
            }

            CloseActiveCombatInterval(occurredAt);
        }

        public void CloseActiveCombatInterval(DateTimeOffset endTime)
        {
            var active = CombatIntervals.FirstOrDefault(x => x.EndTime is null);
            if (active is not null)
            {
                var idx = CombatIntervals.IndexOf(active);
                CombatIntervals[idx] = active with
                {
                    EndTime = endTime >= active.StartTime ? endTime : active.StartTime
                };
            }

            FoldCompleted();
        }

        private void FoldCompleted()
        {
            for (var i = CombatIntervals.Count - 1; i >= 0; i--)
            {
                var interval = CombatIntervals[i];
                if (interval.EndTime is not { } endTime)
                {
                    continue;
                }

                if (endTime > interval.StartTime)
                {
                    CombatTime += endTime - interval.StartTime;
                }

                CombatIntervals.RemoveAt(i);
            }
        }

        public DamageMeterPlayerSnapshot ToSnapshot(int fallbackMainHand)
        {
            var weapon = LastContributionWeaponItemIndex > 0
                ? LastContributionWeaponItemIndex
                : fallbackMainHand;
            return new DamageMeterPlayerSnapshot(
                CharacterGuid,
                Name,
                Damage,
                Heal,
                Overheal,
                TakenDamage,
                CombatStart,
                CombatTime,
                CombatIntervals.ToArray(),
                _spells.Values
                    .OrderByDescending(x => x.Value)
                    .ThenBy(x => x.SpellIndex)
                    .ThenBy(x => x.Type)
                    .Select(x => new DamageMeterSpellSnapshot(x.SpellIndex, x.Type, x.Value, x.Ticks)
                    {
                        ItemIndex = x.ItemIndex
                    })
                    .ToArray())
            {
                LastContributionWeaponItemIndex = weapon,
                Equipment = weapon > 0 ? new TrackingCombatEquipment(weapon, 0, 0, 0, 0, 0, 0, 0, 0, 0) : null
            };
        }
    }

    private sealed class ContentSpellState(int spellIndex, DamageMeterContributionType type)
    {
        public int SpellIndex { get; } = spellIndex;
        public DamageMeterContributionType Type { get; } = type;
        public long Value { get; set; }
        public long Ticks { get; set; }
        public int ItemIndex { get; set; }
    }

    private CurrentCombatMobDamageStats GetOrCreateMobStats(
        TrackingCombatParticipant mobParticipant,
        DateTime timestampUtc)
    {
        if (!_mobsByObjectId.TryGetValue(mobParticipant.ObjectId, out var stats))
        {
            stats = new CurrentCombatMobDamageStats
            {
                MobInstanceId = Guid.NewGuid(),
                MobObjectId = mobParticipant.ObjectId,
                ClusterKey = _currentZone.ClusterKey,
                ClusterName = _currentZone.ClusterName,
                ContentType = _currentZone.ContentType,
                FirstSeenUtc = timestampUtc
            };

            if (_mobMetadataByObjectId.TryGetValue(mobParticipant.ObjectId, out var cachedMeta))
            {
                stats.UpdateMob(cachedMeta);
            }
            else if (mobParticipant.MobIndex > 0)
            {
                var resolvedMeta = _resolveMobMetadata?.Invoke(mobParticipant.MobIndex, 0d, _currentZone.MapTier)
                                   ?? new CurrentCombatMobMetadata(
                                       mobParticipant.MobIndex,
                                       $"MOB_{mobParticipant.MobIndex}",
                                       string.Empty,
                                       0d,
                                       _currentZone.MapTier,
                                       IsProvisional: true);
                stats.UpdateMob(resolvedMeta);
            }

            if (_mobsByObjectId.Count >= MaxTrackedMobs)
            {
                var evictCount = (_mobsByObjectId.Count - MaxTrackedMobs) + Math.Max(1, MaxTrackedMobs / 8);
                var oldestIds = _mobsByObjectId
                    .OrderBy(kvp => kvp.Value.Version)
                    .ThenBy(kvp => kvp.Value.FirstSeenUtc)
                    .Take(evictCount)
                    .Select(kvp => kvp.Key)
                    .ToArray();
                foreach (var oldId in oldestIds)
                {
                    _mobsByObjectId.Remove(oldId);
                }
            }

            _mobsByObjectId[mobParticipant.ObjectId] = stats;
        }

        return stats;
    }

    private static CurrentDamageMeterZoneContext DefaultResolveZone(TrackingZoneIdentity? zone)
    {
        var key = zone?.MapIndex ?? string.Empty;
        var name = !string.IsNullOrWhiteSpace(zone?.InstanceName) ? zone!.InstanceName : key;
        return new CurrentDamageMeterZoneContext(key, name, DashboardContentType.Others, -1);
    }
}
