namespace StatisticsAnalysisTool.LinuxProbe;

internal sealed class ProbeOptions
{
    public bool Capture { get; private init; }
    public string? Device { get; private init; }
    public string Filter { get; private init; } = "udp";
    public TimeSpan? Duration { get; private init; }
    public bool PrintAlbionSockets { get; private init; }
    public bool UseAlbionFilter { get; private init; }
    public bool PrintPermissionHelp { get; private init; }
    public bool SummaryOnly { get; private init; }
    public string? SnapshotJsonPath { get; private init; }
    public TimeSpan? SnapshotInterval { get; private init; }
    public string? IpcSocketPath { get; private init; }
    public TimeSpan? IpcInterval { get; private init; }
    public bool IpcService { get; private init; }

    public static ProbeOptions Parse(string[] args)
    {
        var options = new ProbeOptions
        {
            Capture = args.Contains("--capture", StringComparer.OrdinalIgnoreCase)
                      || args.Contains("--albion-filter", StringComparer.OrdinalIgnoreCase)
                      || args.Contains("--ipc-service", StringComparer.OrdinalIgnoreCase),
            PrintAlbionSockets = args.Contains("--albion-sockets", StringComparer.OrdinalIgnoreCase),
            UseAlbionFilter = args.Contains("--albion-filter", StringComparer.OrdinalIgnoreCase),
            PrintPermissionHelp = args.Contains("--permission-help", StringComparer.OrdinalIgnoreCase),
            SummaryOnly = args.Contains("--summary-only", StringComparer.OrdinalIgnoreCase),
            IpcService = args.Contains("--ipc-service", StringComparer.OrdinalIgnoreCase)
        };

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i].ToLowerInvariant())
            {
                case "--device" when i + 1 < args.Length:
                    options = options.WithDevice(args[++i]);
                    break;

                case "--filter" when i + 1 < args.Length:
                    options = options.WithFilter(args[++i]);
                    break;

                case "--duration" when i + 1 < args.Length:
                    if (int.TryParse(args[++i], out var durationSeconds) && durationSeconds > 0)
                    {
                        options = options.WithDuration(TimeSpan.FromSeconds(durationSeconds));
                    }
                    break;

                case "--snapshot-json" when i + 1 < args.Length:
                    options = options.WithSnapshotJsonPath(args[++i]);
                    break;

                case "--snapshot-interval" when i + 1 < args.Length:
                    if (int.TryParse(args[++i], out var snapshotSeconds) && snapshotSeconds > 0)
                    {
                        options = options.WithSnapshotInterval(TimeSpan.FromSeconds(snapshotSeconds));
                    }
                    break;

                case "--ipc-socket" when i + 1 < args.Length:
                    options = options.WithIpcSocketPath(args[++i]);
                    break;

                case "--ipc-interval" when i + 1 < args.Length:
                    if (int.TryParse(args[++i], out var ipcSeconds) && ipcSeconds > 0)
                    {
                        options = options.WithIpcInterval(TimeSpan.FromSeconds(ipcSeconds));
                    }
                    break;
            }
        }

        return options;
    }

    public static void PrintUsage()
    {
        Console.WriteLine();
        Console.WriteLine("Usage:");
        Console.WriteLine("  scripts/linux-probe.sh --list");
        Console.WriteLine("  scripts/linux-probe.sh --albion-sockets");
        Console.WriteLine("  scripts/linux-probe.sh --permission-help");
        Console.WriteLine("  scripts/linux-probe.sh --capture [--device <index|name>] [--filter <bpf>] [--duration <seconds>]");
        Console.WriteLine("  scripts/linux-probe.sh --albion-filter [--device <index|name>] [--duration <seconds>] [--summary-only] [--snapshot-json <path>] [--snapshot-interval <seconds>] [--ipc-socket <path>] [--ipc-interval <seconds>]");
        Console.WriteLine("  scripts/linux-probe.sh --ipc-service --albion-filter [--device <index|name>] [--summary-only] [--snapshot-json <path>] [--ipc-socket <path>]");
        Console.WriteLine();
        Console.WriteLine("Linux capture usually needs root, CAP_NET_RAW/CAP_NET_ADMIN, or matching libpcap permissions.");
    }

    public ProbeOptions WithFilter(string filter)
    {
        return new ProbeOptions
        {
            Capture = Capture,
            Device = Device,
            Filter = string.IsNullOrWhiteSpace(filter) ? "udp" : filter,
            Duration = Duration,
            PrintAlbionSockets = PrintAlbionSockets,
            UseAlbionFilter = UseAlbionFilter,
            PrintPermissionHelp = PrintPermissionHelp,
            SummaryOnly = SummaryOnly,
            SnapshotJsonPath = SnapshotJsonPath,
            SnapshotInterval = SnapshotInterval,
            IpcSocketPath = IpcSocketPath,
            IpcInterval = IpcInterval,
            IpcService = IpcService
        };
    }

    private ProbeOptions WithDevice(string device)
    {
        return new ProbeOptions
        {
            Capture = Capture,
            Device = device,
            Filter = Filter,
            Duration = Duration,
            PrintAlbionSockets = PrintAlbionSockets,
            UseAlbionFilter = UseAlbionFilter,
            PrintPermissionHelp = PrintPermissionHelp,
            SummaryOnly = SummaryOnly,
            SnapshotJsonPath = SnapshotJsonPath,
            SnapshotInterval = SnapshotInterval,
            IpcSocketPath = IpcSocketPath,
            IpcInterval = IpcInterval,
            IpcService = IpcService
        };
    }

    private ProbeOptions WithDuration(TimeSpan duration)
    {
        return new ProbeOptions
        {
            Capture = Capture,
            Device = Device,
            Filter = Filter,
            Duration = duration > TimeSpan.Zero ? duration : Duration,
            PrintAlbionSockets = PrintAlbionSockets,
            UseAlbionFilter = UseAlbionFilter,
            PrintPermissionHelp = PrintPermissionHelp,
            SummaryOnly = SummaryOnly,
            SnapshotJsonPath = SnapshotJsonPath,
            SnapshotInterval = SnapshotInterval,
            IpcSocketPath = IpcSocketPath,
            IpcInterval = IpcInterval,
            IpcService = IpcService
        };
    }

    private ProbeOptions WithSnapshotJsonPath(string snapshotJsonPath)
    {
        return new ProbeOptions
        {
            Capture = Capture,
            Device = Device,
            Filter = Filter,
            Duration = Duration,
            PrintAlbionSockets = PrintAlbionSockets,
            UseAlbionFilter = UseAlbionFilter,
            PrintPermissionHelp = PrintPermissionHelp,
            SummaryOnly = SummaryOnly,
            SnapshotJsonPath = string.IsNullOrWhiteSpace(snapshotJsonPath) ? null : snapshotJsonPath,
            SnapshotInterval = SnapshotInterval,
            IpcSocketPath = IpcSocketPath,
            IpcInterval = IpcInterval,
            IpcService = IpcService
        };
    }

    private ProbeOptions WithSnapshotInterval(TimeSpan snapshotInterval)
    {
        return new ProbeOptions
        {
            Capture = Capture,
            Device = Device,
            Filter = Filter,
            Duration = Duration,
            PrintAlbionSockets = PrintAlbionSockets,
            UseAlbionFilter = UseAlbionFilter,
            PrintPermissionHelp = PrintPermissionHelp,
            SummaryOnly = SummaryOnly,
            SnapshotJsonPath = SnapshotJsonPath,
            SnapshotInterval = snapshotInterval > TimeSpan.Zero ? snapshotInterval : null,
            IpcSocketPath = IpcSocketPath,
            IpcInterval = IpcInterval,
            IpcService = IpcService
        };
    }

    private ProbeOptions WithIpcSocketPath(string ipcSocketPath)
    {
        return new ProbeOptions
        {
            Capture = Capture,
            Device = Device,
            Filter = Filter,
            Duration = Duration,
            PrintAlbionSockets = PrintAlbionSockets,
            UseAlbionFilter = UseAlbionFilter,
            PrintPermissionHelp = PrintPermissionHelp,
            SummaryOnly = SummaryOnly,
            SnapshotJsonPath = SnapshotJsonPath,
            SnapshotInterval = SnapshotInterval,
            IpcSocketPath = string.IsNullOrWhiteSpace(ipcSocketPath) ? null : ipcSocketPath,
            IpcInterval = IpcInterval,
            IpcService = IpcService
        };
    }

    private ProbeOptions WithIpcInterval(TimeSpan ipcInterval)
    {
        return new ProbeOptions
        {
            Capture = Capture,
            Device = Device,
            Filter = Filter,
            Duration = Duration,
            PrintAlbionSockets = PrintAlbionSockets,
            UseAlbionFilter = UseAlbionFilter,
            PrintPermissionHelp = PrintPermissionHelp,
            SummaryOnly = SummaryOnly,
            SnapshotJsonPath = SnapshotJsonPath,
            SnapshotInterval = SnapshotInterval,
            IpcSocketPath = IpcSocketPath,
            IpcInterval = ipcInterval > TimeSpan.Zero ? ipcInterval : null,
            IpcService = IpcService
        };
    }
}
