// Frozen upstream v10.0.3 CombatEventTracker cache/contribution bodies. Neutral hosts only.
using System.Collections.Concurrent;
using Serilog;
using StatisticsAnalysisTool.DamageMeter;
using StatisticsAnalysisTool.Enumerations;
using StatisticsAnalysisTool.GameFileData.Models;
using StatisticsAnalysisTool.Models;
using StatisticsAnalysisTool.Models.NetworkModel;
using StatisticsAnalysisTool.Network.Events;
using DateTime = StatisticsAnalysisTool.WindowsContracts.TestsSupport.MobCacheReferenceDateTime;
namespace StatisticsAnalysisTool.WindowsContracts.TestsSupport;
public sealed partial class DashboardMobCacheReference
{
    public CombatMobCacheEntry GetKnownMobOrDefault(long objectId)
    {
        if (_knownMobs.TryGetValue(objectId, out var knownMob))
        {
            return knownMob;
        }

        if (_recentlyLeftMobs.TryGetValue(objectId, out var recentlyLeftMob) && IsRecentlyLeftMobValid(recentlyLeftMob))
        {
            return recentlyLeftMob;
        }

        _recentlyLeftMobs.TryRemove(objectId, out _);
        return null;
    }

    public void RemoveKnownMob(long objectId)
    {
        if (!_knownMobs.TryRemove(objectId, out var removedMob))
        {
            return;
        }

        removedMob.LastUpdated = DateTime.UtcNow;
        _recentlyLeftMobs[objectId] = removedMob;
        RemoveExpiredRecentlyLeftMobs();
    }

    public void TrackNewMob(NewMobEvent newMobEvent)
    {
        if (newMobEvent?.ObjectId is not { } mobObjectId)
        {
            return;
        }

        var now = DateTime.UtcNow;
        var clusterKey = GetCurrentClusterKey();
        var mobData = _mobDataResolver.Resolve(newMobEvent);
        var shouldLogUnknownMobData = false;

        _recentlyLeftMobs.TryRemove(mobObjectId, out _);
        var trackedMob = _knownMobs.AddOrUpdate(
            mobObjectId,
            _ =>
            {
                shouldLogUnknownMobData = true;
                return CreateMobCacheEntry(newMobEvent, mobObjectId, clusterKey, now, mobData);
            },
            (_, existingEntry) =>
            {
                if (!string.Equals(existingEntry.ClusterKey, clusterKey, StringComparison.Ordinal))
                {
                    shouldLogUnknownMobData = true;
                    return CreateMobCacheEntry(newMobEvent, mobObjectId, clusterKey, now, mobData);
                }

                shouldLogUnknownMobData = existingEntry.IsProvisional;
                existingEntry.MobIndex = newMobEvent.MobIndex;
                existingEntry.Health = newMobEvent.HitPoints;
                existingEntry.MaxHealth = newMobEvent.HitPointsMax;
                existingEntry.MapTier = GetCurrentMapTier();
                existingEntry.LastUpdated = now;
                existingEntry.MobData = mobData;
                existingEntry.UniqueName = mobData.UniqueName;
                existingEntry.TypeId = newMobEvent.MobIndex.ToString();
                existingEntry.IsProvisional = false;
                return existingEntry;
            });

        UpdateMobDamageStats(trackedMob);

        if (shouldLogUnknownMobData && string.Equals(mobData.UniqueName, "UNKNOWN_MOB", StringComparison.Ordinal))
        {
            Log.Debug("Unknown mob data for NewMob event | MobIndex={MobIndex} | ObjectId={ObjectId} | Cluster={Cluster}", newMobEvent.MobIndex, mobObjectId, clusterKey);
        }
    }

    public void AddHealthContribution(CombatEventValueType valueType, long sourceObjectId, long targetObjectId, long value, int causingSpellIndex, DashboardContentType contentType)
    {
        if (value <= 0)
        {
            return;
        }

        lock (_syncLock)
        {
            EnsureActiveCombatEvent(true, contentType);

            if (_activeCombatEvent == null)
            {
                return;
            }

            var sourcePlayer = GetPlayer(sourceObjectId);
            var targetPlayer = GetPlayer(targetObjectId);
            var sourceMob = sourcePlayer == null ? GetKnownMob(sourceObjectId) : null;
            var targetMob = targetPlayer == null ? GetKnownMob(targetObjectId) : null;

            if (valueType == CombatEventValueType.Damage
                && sourcePlayer != null
                && targetPlayer == null
                && targetMob == null)
            {
                targetMob = GetOrCreateProvisionalMob(targetObjectId);
            }

            AddKnownParticipant(sourceObjectId, sourcePlayer, sourceMob);
            AddKnownParticipant(targetObjectId, targetPlayer, targetMob);

            var participant = GetAggregationParticipant(valueType, sourceObjectId, targetObjectId, sourcePlayer, targetPlayer, sourceMob, targetMob);
            _activeCombatEvent.AddContribution(valueType, sourceObjectId, targetObjectId, targetMob?.MobInstanceId, value, causingSpellIndex, participant);

            if (valueType == CombatEventValueType.Damage && targetMob != null)
            {
                RecordMobDamage(targetMob, contentType, sourcePlayer, causingSpellIndex, value);
            }
        }
    }

    public void OnClusterChanged()
    {
        lock (_syncLock)
        {
            EndActiveCombatEvent();
            _partyPlayersInCombat.Clear();
            _knownMobs.Clear();
            _recentlyLeftMobs.Clear();
        }
    }

    public void ClearCombatEvents()
    {
        lock (_syncLock)
        {
            EndActiveCombatEvent();
            _combatEvents.Clear();
            _partyPlayersInCombat.Clear();
            _mobDamageStatsByInstance.Clear();
            _confirmedMobDamageByContent.Clear();
            _recentlyLeftMobs.Clear();
            _confirmedMobDamage = 0;
            _mobDamageStatsVersion++;
        }
    }

    private CombatMobCacheEntry CreateMobCacheEntry(NewMobEvent newMobEvent, long mobObjectId, string clusterKey, DateTime now, MobJsonObject mobData)
    {
        return new CombatMobCacheEntry
        {
            ClusterKey = clusterKey,
            ClusterName = GetCurrentClusterName(),
            MobObjectId = mobObjectId,
            MobIndex = newMobEvent.MobIndex,
            UniqueName = mobData.UniqueName,
            TypeId = newMobEvent.MobIndex.ToString(),
            Health = newMobEvent.HitPoints,
            MaxHealth = newMobEvent.HitPointsMax,
            MapTier = GetCurrentMapTier(),
            FirstSeen = now,
            LastUpdated = now,
            MobData = mobData,
            IsProvisional = false
        };
    }

    private CombatMobCacheEntry GetOrCreateProvisionalMob(long mobObjectId)
    {
        var now = DateTime.UtcNow;
        var clusterKey = GetCurrentClusterKey();

        CombatMobCacheEntry CreateEntry()
        {
            return new CombatMobCacheEntry
            {
                ClusterKey = clusterKey,
                ClusterName = GetCurrentClusterName(),
                MapTier = GetCurrentMapTier(),
                MobObjectId = mobObjectId,
                MobIndex = 0,
                UniqueName = "UNKNOWN_MOB",
                TypeId = "0",
                Health = 0,
                MaxHealth = 0,
                FirstSeen = now,
                LastUpdated = now,
                MobData = null,
                IsProvisional = true
            };
        }

        return _knownMobs.AddOrUpdate(
            mobObjectId,
            _ => CreateEntry(),
            (_, existingEntry) => string.Equals(existingEntry.ClusterKey, clusterKey, StringComparison.Ordinal) ? existingEntry : CreateEntry());
    }

    private PlayerGameObject GetPlayer(long objectId)
    {
        var entity = trackingController.EntityController.GetEntity(objectId);
        return entity?.Value is { ObjectType: GameObjectType.Player } player ? player : null;
    }

    private CombatMobCacheEntry GetKnownMob(long objectId)
    {
        return GetKnownMobOrDefault(objectId);
    }

    private static bool IsRecentlyLeftMobValid(CombatMobCacheEntry mob)
    {
        return DateTime.UtcNow - mob.LastUpdated <= RecentlyLeftMobRetention;
    }

    private void RemoveExpiredRecentlyLeftMobs()
    {
        foreach (var mob in _recentlyLeftMobs.ToArray())
        {
            if (!IsRecentlyLeftMobValid(mob.Value))
            {
                _recentlyLeftMobs.TryRemove(mob.Key, out _);
            }
        }
    }
}
