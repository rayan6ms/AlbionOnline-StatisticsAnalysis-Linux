using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network;

namespace StatisticsAnalysisTool.LinuxProbe;

internal sealed class CaptureServiceHost : IAsyncDisposable
{
    private readonly object _sync = new();
    private readonly ProbeOptions _options;
    private readonly CancellationToken _shutdownToken;
    private CancellationTokenSource? _captureCancellation;
    private Task? _captureTask;
    private Func<Task>? _publishCurrent;
    private PacketStats _stats = new();
    private PcapPhotonProbe? _probe;
    private TrackingSessionStatus _status = TrackingSessionStatus.Ready;
    private string _message = "Capture helper is ready.";

    public CaptureServiceHost(ProbeOptions options, CancellationToken shutdownToken)
    {
        _options = options;
        _shutdownToken = shutdownToken;
    }

    private long _statusVersion;

    public long GetChangeVersion()
    {
        lock (_sync)
        {
            return (_stats.Accumulator.LatestCaptureSequence * 397L)
                   ^ Volatile.Read(ref _statusVersion);
        }
    }

    public TrackingSessionUpdate GetCurrentUpdate()
    {
        lock (_sync)
        {
            return new TrackingSessionUpdate(
                DateTimeOffset.UtcNow,
                _status,
                _probe is null
                    ? _stats.CreateSnapshot()
                    : _stats.CreateSnapshot(_probe.CreateCaptureSnapshot()),
                _message)
            {
                SupportsLifecycleCommands = true,
                SupportsDamageMeterRecoveryCommands = true
            };
        }
    }

    public void SetPublisher(Func<Task> publishCurrent)
    {
        _publishCurrent = publishCurrent;
    }

    public Task<CaptureSessionCommandResult> HandleCommandAsync(
        CaptureSessionCommand command,
        CancellationToken cancellationToken)
    {
        return command.Kind switch
        {
            CaptureSessionCommandKind.StartCapture => StartAsync(command.CommandId),
            CaptureSessionCommandKind.StopCapture => StopAsync(command.CommandId, cancellationToken),
            CaptureSessionCommandKind.ConfigureDamageMeterRecovery =>
                Task.FromResult(ConfigureDamageMeterRecovery(command)),
            CaptureSessionCommandKind.ResetDamageMeter =>
                Task.FromResult(ResetDamageMeter(command)),
            _ => Task.FromResult(Rejected(command, "Unsupported capture command."))
        };
    }

    public Task<CaptureSessionCommandResult> StartAsync(Guid commandId)
    {
        var captureOptions = _options;
        if (_options.UseAlbionFilter)
        {
            var sockets = AlbionSocketDiscovery.GetActiveUdpSockets();
            captureOptions = _options.WithFilter(AlbionSocketDiscovery.CreateBpfFilter(sockets));
        }

        lock (_sync)
        {
            if (_captureTask is { IsCompleted: false })
            {
                return Task.FromResult(new CaptureSessionCommandResult(
                    commandId,
                    CaptureSessionCommandStatus.Rejected,
                    "Capture is already running."));
            }

            _captureCancellation?.Dispose();
            _stats = new PacketStats();
            var receiver = ReceiverBuilder
                .Create()
                .WithConsoleLogging(_stats, captureOptions)
                .Build();
            _captureCancellation = CancellationTokenSource.CreateLinkedTokenSource(_shutdownToken);
            if (_options.Duration is { } duration)
            {
                _captureCancellation.CancelAfter(duration);
            }

            _probe = new PcapPhotonProbe(
                receiver,
                captureOptions,
                ChangeStatus,
                _stats.SetCurrentPacketObservedAt,
                _stats.ObserveServer);
            _status = TrackingSessionStatus.Connecting;
            _message = "Capture is starting.";
            var stats = _stats;
            var probe = _probe;
            var captureCancellation = _captureCancellation;
            _captureTask = Task.Run(
                () => RunCaptureAsync(
                    stats,
                    probe,
                    captureCancellation,
                    captureCancellation.Token),
                CancellationToken.None);
        }

        NotifyChanged();
        return Task.FromResult(new CaptureSessionCommandResult(
            commandId,
            CaptureSessionCommandStatus.Completed,
            "Capture start accepted."));
    }

    public async Task<CaptureSessionCommandResult> StopAsync(
        Guid commandId,
        CancellationToken cancellationToken)
    {
        Task? captureTask;
        CancellationTokenSource? captureCancellation;
        lock (_sync)
        {
            captureTask = _captureTask;
            captureCancellation = _captureCancellation;
            _stats.SetCaptureActive(false);
        }

        if (captureTask is null || captureTask.IsCompleted || captureCancellation is null)
        {
            return new CaptureSessionCommandResult(
                commandId,
                CaptureSessionCommandStatus.Rejected,
                "Capture is not running.");
        }

        await captureCancellation.CancelAsync().ConfigureAwait(false);
        await captureTask.WaitAsync(cancellationToken).ConfigureAwait(false);
        return new CaptureSessionCommandResult(
            commandId,
            CaptureSessionCommandStatus.Completed,
            "Capture stopped.");
    }

    public Task WaitForCaptureAsync()
    {
        lock (_sync)
        {
            return _captureTask ?? Task.CompletedTask;
        }
    }

    public async ValueTask DisposeAsync()
    {
        CancellationTokenSource? captureCancellation;
        Task? captureTask;
        lock (_sync)
        {
            captureCancellation = _captureCancellation;
            captureTask = _captureTask;
            _stats.SetCaptureActive(false);
        }

        if (captureCancellation is not null)
        {
            await captureCancellation.CancelAsync().ConfigureAwait(false);
        }

        if (captureTask is not null)
        {
            try
            {
                await captureTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }

        captureCancellation?.Dispose();
    }

    private async Task RunCaptureAsync(
        PacketStats stats,
        PcapPhotonProbe probe,
        CancellationTokenSource captureCancellation,
        CancellationToken cancellationToken)
    {
        var snapshotWriter = StartPeriodicSnapshotWriter(stats, probe, cancellationToken);
        var lifecycleClock = stats.RunCharacterLifecycleClockAsync(cancellationToken);

        try
        {
            await probe.RunAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ChangeStatus(TrackingSessionStatus.Faulted, $"Capture failed: {ex.Message}");
        }
        finally
        {
            stats.SetCaptureActive(false);
            await captureCancellation.CancelAsync().ConfigureAwait(false);
            await lifecycleClock.ConfigureAwait(false);
            if (snapshotWriter is not null)
            {
                await snapshotWriter.ConfigureAwait(false);
            }

            var snapshot = stats.CreateSnapshot(probe.CreateCaptureSnapshot());
            stats.PrintSummary(snapshot);
            if (_options.SnapshotJsonPath is { } snapshotJsonPath)
            {
                await SnapshotJsonWriter.WriteAsync(snapshot, snapshotJsonPath).ConfigureAwait(false);
            }
        }
    }

    private Task? StartPeriodicSnapshotWriter(
        PacketStats stats,
        PcapPhotonProbe probe,
        CancellationToken cancellationToken)
    {
        if (_options.SnapshotJsonPath is not { } snapshotJsonPath
            || _options.SnapshotInterval is not { } interval)
        {
            return null;
        }

        return Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(interval);
            var lastWrittenSequence = long.MinValue;

            try
            {
                while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
                {
                    var currentSequence = stats.Accumulator.LatestCaptureSequence;
                    if (currentSequence == lastWrittenSequence)
                    {
                        continue;
                    }

                    lastWrittenSequence = currentSequence;
                    var snapshot = stats.CreateSnapshot(probe.CreateCaptureSnapshot());
                    await SnapshotJsonWriter
                        .WriteAsync(snapshot, snapshotJsonPath, announce: false, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
        }, CancellationToken.None);
    }

    private void ChangeStatus(TrackingSessionStatus status, string? message)
    {
        lock (_sync)
        {
            _status = status;
            Interlocked.Increment(ref _statusVersion);
            _stats.SetCaptureActive(status == TrackingSessionStatus.Capturing);
            _message = message ?? status.ToString();
        }

        NotifyChanged();
    }

    private void NotifyChanged()
    {
        if (_publishCurrent is { } publish)
        {
            _ = PublishSilentlyAsync(publish);
        }
    }

    private static async Task PublishSilentlyAsync(Func<Task> publish)
    {
        try
        {
            await publish().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException
                                       or ObjectDisposedException
                                       or OperationCanceledException)
        {
        }
    }

    private static CaptureSessionCommandResult Rejected(
        CaptureSessionCommand command,
        string message)
    {
        return new CaptureSessionCommandResult(
            command.CommandId,
            CaptureSessionCommandStatus.Rejected,
            message);
    }

    private CaptureSessionCommandResult ConfigureDamageMeterRecovery(
        CaptureSessionCommand command)
    {
        if (command.DamageMeterConfiguration is not { } configuration)
        {
            return Rejected(
                command,
                "Damage Meter recovery configuration is required.");
        }

        bool configured;
        string message;
        lock (_sync)
        {
            configured = _stats.ConfigureDamageMeterRecovery(
                configuration,
                out message);
        }
        if (configured)
        {
            NotifyChanged();
        }

        return new CaptureSessionCommandResult(
            command.CommandId,
            configured
                ? CaptureSessionCommandStatus.Completed
                : CaptureSessionCommandStatus.Rejected,
            message);
    }

    private CaptureSessionCommandResult ResetDamageMeter(
        CaptureSessionCommand command)
    {
        if (command.DamageMeterSynchronizationId is not
            { } synchronizationId)
        {
            return Rejected(
                command,
                "Damage Meter synchronization ID is required.");
        }

        bool reset;
        string message;
        lock (_sync)
        {
            reset = _stats.ResetDamageMeter(
                synchronizationId,
                out message);
        }
        if (reset)
        {
            NotifyChanged();
        }

        return new CaptureSessionCommandResult(
            command.CommandId,
            reset
                ? CaptureSessionCommandStatus.Completed
                : CaptureSessionCommandStatus.Rejected,
            message);
    }
}
