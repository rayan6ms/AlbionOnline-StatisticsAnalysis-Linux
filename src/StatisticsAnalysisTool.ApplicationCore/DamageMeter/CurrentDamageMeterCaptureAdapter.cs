using StatisticsAnalysisTool.ApplicationCore.Dashboard;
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
    private readonly Dictionary<long, CurrentCombatMobMetadata> _mobMetadataByObjectId = [];
    private readonly Dictionary<long, CurrentCombatMobDamageStats> _mobsByObjectId = [];
    private CurrentDamageMeterZoneContext _currentZone = new(string.Empty, string.Empty, DashboardContentType.Others, -1);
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

    public void Reset()
    {
        _statsTracker.Clear();
        _mainHandByPlayerGuid.Clear();
        _mobMetadataByObjectId.Clear();
        _mobsByObjectId.Clear();
        _currentZone = new(string.Empty, string.Empty, DashboardContentType.Others, -1);
        _mobVersion = 0;
        _lastCaptureStartedAt = null;
        _lastHealthSequence = 0;
        _lastLifecycleSequence = 0;
        _lastMobCacheSequence = 0;
        _hasSequenceGap = false;
    }

    public CurrentDamageMeterCaptureReplayResult Apply(
        TrackingPacketSnapshot? snapshot,
        bool onlyDamageToPlayersCounts = false)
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
            onlyDamageToPlayersCounts);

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
        bool onlyDamageToPlayersCounts)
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
                ApplyLifecycleEvent(lc);
                _lastLifecycleSequence = lc.Sequence;
                processedLifecycle++;
            }
            else
            {
                var he = unseenHealth[hIdx++];
                ApplyHealthEvent(he, onlyDamageToPlayersCounts);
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

    private void ApplyLifecycleEvent(TrackingCombatLifecycleEvent lc)
    {
        if (lc.Kind == TrackingCombatLifecycleEventKind.ZoneChanged)
        {
            _currentZone = _resolveZone(lc.Zone);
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

        if (he.Causer.Type != TrackingCombatParticipantType.Player
            || !he.Causer.IsInParty
            || he.Causer.CharacterGuid is not { } causerGuid
            || causerGuid == Guid.Empty)
        {
            return;
        }

        var timestampUtc = he.OccurredAt.UtcDateTime;

        if (he.HealthChange < 0)
        {
            var isMobTarget = he.Affected.Type == TrackingCombatParticipantType.Mob;
            if (onlyDamageToPlayersCounts && isMobTarget)
            {
                return;
            }

            if (he.Affected.ObjectId == he.Causer.ObjectId)
            {
                return;
            }

            var damage = (long)Math.Round(Math.Abs(he.HealthChange), MidpointRounding.AwayFromZero);
            if (damage <= 0)
            {
                return;
            }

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

            if (isMobTarget && he.Affected.ObjectId > 0)
            {
                var mobStats = GetOrCreateMobStats(he.Affected, timestampUtc);
                var weaponItemIndex = _mainHandByPlayerGuid.GetValueOrDefault(causerGuid);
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
        else if (he.HealthChange > 0 && he.Affected.Type == TrackingCombatParticipantType.Player)
        {
            var heal = (long)Math.Round(he.HealthChange, MidpointRounding.AwayFromZero);
            if (heal > 0)
            {
                _statsTracker.RecordHeal(causerGuid, he.Causer.Name, heal);
            }
        }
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
