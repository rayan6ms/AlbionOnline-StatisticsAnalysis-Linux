namespace StatisticsAnalysisTool.LinuxProbe;

using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network;
using StatisticsAnalysisTool.Network.Tracking;

internal sealed class PacketStats
{
    private readonly DateTimeOffset _startedAt;
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly DamageMeterRecoveryCoordinator _damageMeterRecovery =
        new();
    private readonly AlbionServerDetectionStateMachine _serverDetection =
        new();
    private readonly object _lifecycleClock = new();
    private bool _captureActive;

    public TrackingPacketAccumulator Accumulator { get; } = new(
        mapIndex => DungeonSessionClassifier.IsDungeon(
            DungeonSessionClassifier.GetMapType(mapIndex)));
    public DateTimeOffset CurrentPacketObservedAt { get; private set; } = DateTimeOffset.UtcNow;

    public PacketStats(Func<DateTimeOffset>? utcNow = null)
    {
        _utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
        _startedAt = _utcNow();
        Accumulator.CombatHealthEventAdded +=
            _damageMeterRecovery.Record;
        Accumulator.CombatLifecycleEventAdded +=
            _damageMeterRecovery.Record;
    }

    public void SetCurrentPacketObservedAt(DateTimeOffset observedAt)
    {
        CurrentPacketObservedAt = observedAt;
    }

    public void ObserveServer(AlbionServerLocation serverLocation)
    {
        var now = _utcNow();
        if (AlbionServerDetectionStateMachine.IsKnown(serverLocation)) Accumulator.ObserveServerPacket(now);
        var transition = _serverDetection.Observe(
            serverLocation,
            now);
        if (transition is not null)
        {
            Accumulator.SetCurrentServer(transition.Current);
        }
    }

    public TrackingPacketSnapshot CreateSnapshot(TrackingCaptureSnapshot? capture = null)
    {
        lock (_lifecycleClock)
        {
            if (_captureActive) Accumulator.AdvanceCharacterLifecycle(_utcNow());
            return Accumulator.CreateSnapshot(_utcNow()) with
            {
                Capture = capture,
                CaptureStartedAt = _startedAt,
                DamageMeterRecoveryCheckpoint = _damageMeterRecovery.ExportCheckpoint()
            };
        }
    }

    public void SetCaptureActive(bool active)
    {
        lock (_lifecycleClock)
        {
            _captureActive = active;
            if (!active) Accumulator.CancelCharacterLogoutDetection();
        }
    }

    public async Task RunCharacterLifecycleClockAsync(CancellationToken cancellationToken, TimeSpan? pollInterval = null)
    {
        // Keep confirmation independent of IPC clients and diagnostic snapshot settings.
        using var timer = new PeriodicTimer(pollInterval ?? TimeSpan.FromSeconds(1));
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                lock (_lifecycleClock)
                {
                    if (_captureActive) Accumulator.AdvanceCharacterLifecycle(_utcNow());
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    public bool ConfigureDamageMeterRecovery(
        DamageMeterRecoveryConfiguration configuration,
        out string message)
    {
        var result = Accumulator.WithSnapshot(snapshot =>
        {
            var configured = _damageMeterRecovery.Configure(
                configuration,
                snapshot with
                {
                    CaptureStartedAt = _startedAt
                },
                out var configureMessage);
            return (Configured: configured, Message: configureMessage);
        });
        message = result.Message;
        return result.Configured;
    }

    public bool ResetDamageMeter(
        Guid synchronizationId,
        out string message)
    {
        return _damageMeterRecovery.Reset(synchronizationId, out message);
    }

    public void PrintSummary(TrackingPacketSnapshot? snapshot = null)
    {
        Console.WriteLine();
        Console.WriteLine("Decoded packet summary:");
        snapshot ??= CreateSnapshot();
        PrintGroup("requests", snapshot.RequestCount, snapshot.Requests, PacketCodeFormatter.FormatOperation);
        PrintGroup("responses", snapshot.ResponseCount, snapshot.Responses, PacketCodeFormatter.FormatOperation);
        PrintGroup("events", snapshot.EventCount, snapshot.Events, PacketCodeFormatter.FormatEvent);
        PrintObservations(snapshot);
        PrintFeatureSignals(snapshot);
    }

    private static void PrintGroup(
        string label,
        long total,
        IEnumerable<TrackingPacketCodeCount> values,
        Func<short, string> formatter)
    {
        Console.WriteLine($"  {label}: {total}");

        foreach (var item in values.Take(20))
        {
            Console.WriteLine($"    {formatter(item.Code)}: {item.Count}");
        }
    }

    private static void PrintFeatureSignals(TrackingPacketSnapshot snapshot)
    {
        Console.WriteLine("  feature signals:");
        foreach (var signal in snapshot.FeatureSignals)
        {
            PrintSignal(signal.Name, signal.Observed);
        }
    }

    private static void PrintSignal(string label, bool observed)
    {
        Console.WriteLine($"    {(observed ? "[x]" : "[ ]")} {label}");
    }

    private static void PrintObservations(TrackingPacketSnapshot snapshot)
    {
        Console.WriteLine("  observations:");

        foreach (var item in snapshot.Observations)
        {
            var total = Math.Abs(item.Total) > 0.0001d
                ? $" total={item.Total:N0}"
                : string.Empty;

            Console.WriteLine($"    {item.Kind}.{item.Name}: {item.Count}{total}");
        }
    }
}
