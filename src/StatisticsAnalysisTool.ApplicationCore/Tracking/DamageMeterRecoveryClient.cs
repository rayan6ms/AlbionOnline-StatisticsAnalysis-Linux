using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public sealed class DamageMeterRecoveryClient(
    ICaptureSessionCommandClient commandClient,
    DamageMeterSessionService service,
    Guid? synchronizationId = null)
{
    private readonly ICaptureSessionCommandClient _commandClient =
        commandClient ?? throw new ArgumentNullException(nameof(commandClient));
    private readonly DamageMeterSessionService _service =
        service ?? throw new ArgumentNullException(nameof(service));

    public Guid SynchronizationId { get; } =
        synchronizationId is { } requested && requested != Guid.Empty
            ? requested
            : Guid.NewGuid();

    public bool IsSynchronized { get; private set; }

    public void MarkDisconnected()
    {
        IsSynchronized = false;
    }

    public async Task<CaptureSessionCommandResult> ConfigureAsync(
        TrackingDamageMeterPolicy policy,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(policy);
        var command = new CaptureSessionCommand(
            Guid.NewGuid(),
            CaptureSessionCommandKind.ConfigureDamageMeterRecovery)
        {
            DamageMeterConfiguration = new DamageMeterRecoveryConfiguration(
                SynchronizationId,
                policy)
        };
        var result = await _commandClient
            .SendAsync(command, cancellationToken)
            .ConfigureAwait(false);
        if (!result.Succeeded)
        {
            IsSynchronized = false;
            return result;
        }

        ApplyPolicy(_service, policy);
        _service.SetRecoverySynchronization(SynchronizationId);
        IsSynchronized = true;
        return result;
    }

    public async Task<CaptureSessionCommandResult> ResetAsync(
        CancellationToken cancellationToken = default)
    {
        var command = new CaptureSessionCommand(
            Guid.NewGuid(),
            CaptureSessionCommandKind.ResetDamageMeter)
        {
            DamageMeterSynchronizationId = SynchronizationId
        };
        if (!IsSynchronized)
        {
            return new CaptureSessionCommandResult(
                command.CommandId,
                CaptureSessionCommandStatus.Rejected,
                "Damage Meter recovery is not synchronized.");
        }

        var result = await _commandClient
            .SendAsync(command, cancellationToken)
            .ConfigureAwait(false);
        if (result.Succeeded)
        {
            _service.Reset();
        }
        else if (result.Status is
                 CaptureSessionCommandStatus.Disconnected
                 or CaptureSessionCommandStatus.TimedOut)
        {
            IsSynchronized = false;
        }

        return result;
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
