using System.Net.Sockets;
using System.Runtime.InteropServices;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.LinuxProbe;
using StatisticsAnalysisTool.LinuxIpc;
using StatisticsAnalysisTool.Network;

var options = ProbeOptions.Parse(args);

if (options.PrintPermissionHelp)
{
    CapturePermissionHelp.Print();
    return;
}

if (options.PrintAlbionSockets)
{
    var sockets = AlbionSocketDiscovery.GetActiveUdpSockets();
    AlbionSocketDiscovery.Print(sockets);

    if (sockets.Count > 0)
    {
        Console.WriteLine();
        Console.WriteLine($"Suggested filter: {AlbionSocketDiscovery.CreateBpfFilter(sockets)}");
    }

    return;
}

if (options.UseAlbionFilter && !options.IpcService)
{
    var sockets = AlbionSocketDiscovery.GetActiveUdpSockets();
    options = options.WithFilter(AlbionSocketDiscovery.CreateBpfFilter(sockets));
}

if (!options.Capture)
{
    PcapPhotonProbe.PrintDevices();
    ProbeOptions.PrintUsage();
    return;
}

if (options.IpcService)
{
    await RunCaptureServiceAsync(options);
    return;
}

var packetStats = new PacketStats();
var receiver = ReceiverBuilder
    .Create()
    .WithConsoleLogging(packetStats, options)
    .Build();

using var cts = new CancellationTokenSource();
using var terminationSignal = RegisterTerminationSignal(cts);
PcapPhotonProbe? probe = null;
CaptureIpcServer? ipcServer = null;
var sessionUpdate = new TrackingSessionUpdate(
    DateTimeOffset.UtcNow,
    TrackingSessionStatus.Connecting,
    Message: "Capture helper is starting.");

void ChangeSessionStatus(TrackingSessionStatus status, string? message)
{
    packetStats.SetCaptureActive(status == TrackingSessionStatus.Capturing);
    sessionUpdate = new TrackingSessionUpdate(
        DateTimeOffset.UtcNow,
        status,
        probe is null ? packetStats.CreateSnapshot() : packetStats.CreateSnapshot(probe.CreateCaptureSnapshot()),
        message);
    _ = ipcServer?.PublishCurrentAsync(cts.Token);
}

Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};

if (options.Duration is { } duration)
{
    cts.CancelAfter(duration);
}

Task? ipcServerTask = null;

if (options.IpcSocketPath is { } ipcSocketPath)
{
    try
    {
        ipcServer = CaptureIpcServer.Start(
            ipcSocketPath,
            () => sessionUpdate with
            {
                ObservedAt = DateTimeOffset.UtcNow,
                Snapshot = probe is null
                    ? packetStats.CreateSnapshot()
                    : packetStats.CreateSnapshot(probe.CreateCaptureSnapshot())
            },
            options.IpcInterval);
        ipcServerTask = ipcServer.RunAsync(cts.Token);
        Console.WriteLine($"Capture IPC: {ipcServer.SocketPath} (protocol v{CaptureIpcProtocol.CurrentVersion})");
    }
    catch (Exception ex) when (ex is IOException or SocketException or UnauthorizedAccessException)
    {
        Console.Error.WriteLine($"Could not start capture IPC: {ex.Message}");
        Environment.ExitCode = 1;
        return;
    }
}

probe = new PcapPhotonProbe(
    receiver,
    options,
    ChangeSessionStatus,
    packetStats.SetCurrentPacketObservedAt,
    packetStats.ObserveServer);
var snapshotWriter = StartPeriodicSnapshotWriter(packetStats, probe, options, cts.Token);
var lifecycleClock = packetStats.RunCharacterLifecycleClockAsync(cts.Token);

try
{
    await probe.RunAsync(cts.Token);
}
finally
{
    packetStats.SetCaptureActive(false);
    await cts.CancelAsync();
    await lifecycleClock.ConfigureAwait(false);

    if (snapshotWriter is not null)
    {
        await snapshotWriter.ConfigureAwait(false);
    }

    if (ipcServerTask is not null)
    {
        await ipcServerTask.ConfigureAwait(false);
    }

    if (ipcServer is not null)
    {
        await ipcServer.DisposeAsync().ConfigureAwait(false);
    }
}

var snapshot = packetStats.CreateSnapshot(probe.CreateCaptureSnapshot());
packetStats.PrintSummary(snapshot);

if (options.SnapshotJsonPath is { } snapshotJsonPath)
{
    await SnapshotJsonWriter.WriteAsync(snapshot, snapshotJsonPath);
}

static Task? StartPeriodicSnapshotWriter(
    PacketStats packetStats,
    PcapPhotonProbe probe,
    ProbeOptions options,
    CancellationToken cancellationToken)
{
    if (options.SnapshotJsonPath is not { } snapshotJsonPath || options.SnapshotInterval is not { } interval)
    {
        return null;
    }

    return Task.Run(async () =>
    {
        using var timer = new PeriodicTimer(interval);

        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                var snapshot = packetStats.CreateSnapshot(probe.CreateCaptureSnapshot());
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

static async Task RunCaptureServiceAsync(ProbeOptions options)
{
    if (options.IpcSocketPath is not { } ipcSocketPath)
    {
        Console.Error.WriteLine("--ipc-service requires --ipc-socket.");
        Environment.ExitCode = 1;
        return;
    }

    using var shutdown = new CancellationTokenSource();
    using var terminationSignal = RegisterTerminationSignal(shutdown);
    Console.CancelKeyPress += (_, e) =>
    {
        e.Cancel = true;
        shutdown.Cancel();
    };

    await using var host = new CaptureServiceHost(options, shutdown.Token);
    CaptureIpcServer? server = null;

    try
    {
        server = CaptureIpcServer.Start(
            ipcSocketPath,
            host.GetCurrentUpdate,
            options.IpcInterval,
            host.HandleCommandAsync,
            getChangeVersion: host.GetChangeVersion);
        host.SetPublisher(() => server.PublishCurrentAsync(shutdown.Token));
        var serverTask = server.RunAsync(shutdown.Token);
        Console.WriteLine($"Capture IPC service: {server.SocketPath} (protocol v{CaptureIpcProtocol.CurrentVersion})");

        var initialStart = await host.StartAsync(Guid.NewGuid()).ConfigureAwait(false);
        Console.WriteLine(initialStart.Message);

        try
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, shutdown.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (shutdown.IsCancellationRequested)
        {
        }

        await serverTask.ConfigureAwait(false);
    }
    catch (Exception ex) when (ex is IOException or SocketException or UnauthorizedAccessException)
    {
        Console.Error.WriteLine($"Could not run capture IPC service: {ex.Message}");
        Environment.ExitCode = 1;
    }
    finally
    {
        if (server is not null)
        {
            await server.DisposeAsync().ConfigureAwait(false);
        }
    }
}

static IDisposable? RegisterTerminationSignal(CancellationTokenSource cancellation)
{
    if (!OperatingSystem.IsLinux())
    {
        return null;
    }

    return PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
    {
        context.Cancel = true;
        try
        {
            cancellation.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    });
}
