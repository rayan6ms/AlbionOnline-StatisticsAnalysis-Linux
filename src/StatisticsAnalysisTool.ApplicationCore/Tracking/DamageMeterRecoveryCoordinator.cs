using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public sealed class DamageMeterRecoveryCoordinator
{
    private readonly object _sync = new();
    private DamageMeterSessionService _service = new();
    private Guid? _synchronizationId;

    public void Record(TrackingCombatHealthEvent combatEvent)
    {
        lock (_sync)
        {
            _service.Record(combatEvent);
        }
    }

    public void Record(TrackingCombatLifecycleEvent lifecycleEvent)
    {
        lock (_sync)
        {
            _service.Record(lifecycleEvent);
        }
    }

    public bool Configure(
        DamageMeterRecoveryConfiguration configuration,
        TrackingPacketSnapshot replaySnapshot,
        out string message)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(replaySnapshot);
        if (configuration.SynchronizationId == Guid.Empty)
        {
            message = "The Damage Meter synchronization ID cannot be empty.";
            return false;
        }

        if (configuration.Policy is not { } policy)
        {
            message = "The Damage Meter recovery policy is required.";
            return false;
        }

        lock (_sync)
        {
            if (_synchronizationId != configuration.SynchronizationId)
            {
                var replacement = new DamageMeterSessionService();
                ApplyPolicy(replacement, policy);
                replacement.SetRecoverySynchronization(
                    configuration.SynchronizationId);
                replacement.Apply(replaySnapshot with
                {
                    DamageMeterRecoveryCheckpoint = null
                });
                _service = replacement;
                _synchronizationId = configuration.SynchronizationId;
                message = _service.Current.HasSequenceGap
                    ? "Damage Meter recovery configured, but retained events are already incomplete."
                    : "Damage Meter recovery configured from retained events.";
                return !_service.Current.HasSequenceGap;
            }

            ApplyPolicy(_service, policy);
            _service.SetRecoverySynchronization(
                configuration.SynchronizationId);
            message = _service.Current.HasSequenceGap
                ? "Damage Meter recovery remains unavailable because retained events are incomplete."
                : "Damage Meter recovery configuration updated.";
            return !_service.Current.HasSequenceGap;
        }
    }

    public bool Reset(Guid synchronizationId, out string message)
    {
        lock (_sync)
        {
            if (synchronizationId == Guid.Empty
                || _synchronizationId != synchronizationId)
            {
                message =
                    "The Damage Meter recovery synchronization ID is stale.";
                return false;
            }

            _service.Reset();
            message = "Damage Meter reset synchronized.";
            return true;
        }
    }

    public TrackingDamageMeterRecoveryCheckpoint? ExportCheckpoint()
    {
        lock (_sync)
        {
            if (_synchronizationId is not { } synchronizationId
                || _service.Current.HasSequenceGap)
            {
                return null;
            }

            return _service.ExportRecoveryCheckpoint(synchronizationId);
        }
    }

    private static void ApplyPolicy(
        DamageMeterSessionService service,
        TrackingDamageMeterPolicy policy)
    {
        service.IsTrackingActive = policy.IsTrackingActive;
        service.OnlyDamageToPlayersCounts =
            policy.OnlyDamageToPlayersCounts;
        service.IsDamageMeterResetByMapChangeActive =
            policy.IsDamageMeterResetByMapChangeActive;
        service.IsDamageMeterResetBeforeCombatActive =
            policy.IsDamageMeterResetBeforeCombatActive;
        service.IsSnapshotAfterMapChangeActive =
            policy.IsSnapshotAfterMapChangeActive;
    }
}
