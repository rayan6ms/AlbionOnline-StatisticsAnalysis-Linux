using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

/// <summary>
/// Adapts an in-process packet-handler host to the same sequenced Damage Meter
/// session contract used by capture IPC.
/// </summary>
public sealed class DamageMeterHostSession
{
    private readonly object _sync = new();
    private readonly DamageMeterSessionService _service;
    private readonly DamageMeterSnapshotFactory _snapshotFactory;
    private long _latestHealthSequence;
    private long _latestLifecycleSequence;

    public DamageMeterHostSession(
        DamageMeterMetadataResolver? metadataResolver = null)
    {
        _service = new DamageMeterSessionService(metadataResolver);
        _snapshotFactory = new DamageMeterSnapshotFactory(metadataResolver);
    }

    public DamageMeterSessionSnapshot Current
    {
        get
        {
            lock (_sync)
            {
                return _service.Current;
            }
        }
    }

    public void ApplyPolicy(TrackingDamageMeterPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);

        lock (_sync)
        {
            _service.IsTrackingActive = policy.IsTrackingActive;
            _service.OnlyDamageToPlayersCounts =
                policy.OnlyDamageToPlayersCounts;
            _service.IsDamageMeterResetByMapChangeActive =
                policy.IsDamageMeterResetByMapChangeActive;
            _service.IsDamageMeterResetBeforeCombatActive =
                policy.IsDamageMeterResetBeforeCombatActive;
            _service.IsSnapshotAfterMapChangeActive =
                policy.IsSnapshotAfterMapChangeActive;
        }
    }

    public DamageMeterSessionSnapshot SetLocalPlayer(
        Guid characterGuid,
        long objectId,
        string name)
    {
        lock (_sync)
        {
            return _service.SetLocalPlayer(
                characterGuid,
                objectId,
                name);
        }
    }

    public DamageMeterSessionSnapshot RecordHealth(
        DateTimeOffset occurredAt,
        TrackingCombatParticipant affected,
        TrackingCombatParticipant causer,
        double healthChange,
        double? newHealthValue,
        int effectType,
        int effectOrigin,
        int causingSpellIndex)
    {
        ArgumentNullException.ThrowIfNull(affected);
        ArgumentNullException.ThrowIfNull(causer);

        lock (_sync)
        {
            return _service.Record(new TrackingCombatHealthEvent(
                ++_latestHealthSequence,
                occurredAt,
                affected,
                causer,
                healthChange,
                newHealthValue,
                effectType,
                effectOrigin,
                causingSpellIndex));
        }
    }

    public DamageMeterSessionSnapshot RecordCombatState(
        DateTimeOffset occurredAt,
        TrackingCombatParticipant participant,
        bool inActiveCombat,
        bool inPassiveCombat)
    {
        ArgumentNullException.ThrowIfNull(participant);

        lock (_sync)
        {
            return _service.Record(new TrackingCombatLifecycleEvent(
                ++_latestLifecycleSequence,
                occurredAt,
                TrackingCombatLifecycleEventKind.CombatStateChanged,
                _latestHealthSequence)
            {
                Participant = participant,
                InActiveCombat = inActiveCombat,
                InPassiveCombat = inPassiveCombat
            });
        }
    }

    public DamageMeterSessionSnapshot RecordZoneChange(
        DateTimeOffset occurredAt,
        TrackingZoneIdentity zone,
        TrackingCombatParticipant? localPlayer = null)
    {
        ArgumentNullException.ThrowIfNull(zone);

        lock (_sync)
        {
            return _service.Record(new TrackingCombatLifecycleEvent(
                ++_latestLifecycleSequence,
                occurredAt,
                TrackingCombatLifecycleEventKind.ZoneChanged,
                _latestHealthSequence)
            {
                Participant = localPlayer,
                Zone = zone
            });
        }
    }

    public DamageMeterSessionSnapshot RecordEquipment(
        DateTimeOffset occurredAt,
        TrackingCombatParticipant participant,
        TrackingCombatEquipment equipment)
    {
        ArgumentNullException.ThrowIfNull(participant);
        ArgumentNullException.ThrowIfNull(equipment);

        lock (_sync)
        {
            return _service.Record(new TrackingCombatLifecycleEvent(
                ++_latestLifecycleSequence,
                occurredAt,
                TrackingCombatLifecycleEventKind.EquipmentChanged,
                _latestHealthSequence)
            {
                Participant = participant,
                Equipment = equipment
            });
        }
    }

    public DamageMeterSessionSnapshot Reset()
    {
        lock (_sync)
        {
            return _service.Reset();
        }
    }

    public DamageMeterStoredSnapshot? CreateSnapshot(
        DamageMeterSessionSnapshot session,
        DateTimeOffset timestamp,
        string? location,
        bool isAutoSave)
    {
        lock (_sync)
        {
            return _snapshotFactory.Create(
                session,
                timestamp,
                location,
                isAutoSave);
        }
    }
}
