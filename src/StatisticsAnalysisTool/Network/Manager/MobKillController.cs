using Serilog;
using StatisticsAnalysisTool.ApplicationCore.Dashboard;
using StatisticsAnalysisTool.DamageMeter;
using System;

namespace StatisticsAnalysisTool.Network.Manager;

// Windows keeps its current cache/entity/clock hosts; kill state is portable.
public class MobKillController(TrackingController trackingController)
{
    private readonly DashboardMobKillTracker _state = new();

    public void TrackLocalPlayerMobDamage(long mobObjectId, long causerId, double healthChange)
    {
        if (!trackingController.IsTrackingAllowedByMainCharacter() || healthChange >= 0) return;
        _state.TrackDamage(mobObjectId, IsLocalPlayer(causerId), healthChange, true);
    }

    public void TryAddMobKill(long mobObjectId, CombatMobCacheEntry mob, double healthChange, bool hasNewHealthValue)
    {
        var name = _state.TryKill(mobObjectId, Evidence(mob), healthChange, hasNewHealthValue,
            trackingController.IsTrackingAllowedByMainCharacter(), DateTime.UtcNow, out var pendingAdded);
        if (pendingAdded) Log.Debug("Mob kill pending until mob data is available | ObjectId={ObjectId}", mobObjectId);
        if (name is not null) trackingController.StatisticController.AddMobKill(name);
    }

    public bool TryAddPendingMobKill(long mobObjectId, CombatMobCacheEntry mob)
    {
        var name = _state.TryPending(mobObjectId, Evidence(mob),
            trackingController.IsTrackingAllowedByMainCharacter(), DateTime.UtcNow);
        if (name is null) return false;
        trackingController.StatisticController.AddMobKill(name); return true;
    }

    public void ResetRecordedMobKill(long mobObjectId) => _state.ResetRecorded(mobObjectId);
    private static DashboardKnownMob Evidence(CombatMobCacheEntry mob) => new(mob is not null, mob?.MobData?.UniqueName);
    private bool IsLocalPlayer(long objectId) => trackingController.EntityController.LocalUserData.UserObjectId == objectId
        || trackingController.EntityController.GetLocalEntity()?.Value?.ObjectId == objectId;
}
