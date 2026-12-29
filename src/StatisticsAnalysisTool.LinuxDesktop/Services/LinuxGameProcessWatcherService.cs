namespace StatisticsAnalysisTool.LinuxDesktop.Services;

internal sealed record LinuxGameProcessWatcherOptions(
    bool OpenWithGame,
    bool HideWithGame,
    bool StartTrackingWithGame,
    bool StopTrackingWithGame)
{
    public bool AnyEnabled =>
        OpenWithGame || HideWithGame || StartTrackingWithGame || StopTrackingWithGame;
}

/// <summary>
/// Polls Linux <c>/proc</c> (without spawning child processes) to detect when the
/// Albion Online game client (native Linux or Steam Proton/Wine) starts or exits,
/// driving the Settings game-linked window and tracking toggles.
/// </summary>
internal sealed class LinuxGameProcessWatcherService : IDisposable
{
    public static readonly TimeSpan DefaultPollInterval = TimeSpan.FromSeconds(3);

    private readonly Func<LinuxGameProcessWatcherOptions> _optionsProvider;
    private readonly Func<bool> _isGameRunningProbe;
    private readonly TimeSpan _pollInterval;
    private readonly CancellationTokenSource _cts = new();
    private Task? _loopTask;
    private bool? _lastRunningState;
    private bool _started;
    private bool _disposed;

    public LinuxGameProcessWatcherService(
        Func<LinuxGameProcessWatcherOptions> optionsProvider,
        Func<bool>? isGameRunningProbe = null,
        TimeSpan? pollInterval = null)
    {
        _optionsProvider = optionsProvider ?? throw new ArgumentNullException(nameof(optionsProvider));
        _isGameRunningProbe = isGameRunningProbe ?? IsAlbionOnlineRunningInProc;
        _pollInterval = pollInterval ?? DefaultPollInterval;
    }

    public event EventHandler? ShowWindowRequested;
    public event EventHandler? HideWindowRequested;
    public event EventHandler? StartTrackingRequested;
    public event EventHandler? StopTrackingRequested;

    public bool IsRunning => _started && !_disposed;
    public bool? LastObservedGameRunning => _lastRunningState;

    public void Start()
    {
        if (_started || _disposed)
        {
            return;
        }

        _started = true;
        _loopTask = RunLoopAsync(_cts.Token);
    }

    internal void EvaluateTick()
    {
        if (_disposed)
        {
            return;
        }

        var options = _optionsProvider();
        if (!options.AnyEnabled)
        {
            _lastRunningState = null;
            return;
        }

        var isRunning = _isGameRunningProbe();
        var previous = _lastRunningState;
        _lastRunningState = isRunning;

        if (isRunning && previous != true)
        {
            if (options.OpenWithGame)
            {
                ShowWindowRequested?.Invoke(this, EventArgs.Empty);
            }

            if (options.StartTrackingWithGame)
            {
                StartTrackingRequested?.Invoke(this, EventArgs.Empty);
            }
        }
        else if (!isRunning && previous == true)
        {
            if (options.HideWithGame)
            {
                HideWindowRequested?.Invoke(this, EventArgs.Empty);
            }

            if (options.StopTrackingWithGame)
            {
                StopTrackingRequested?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    internal static bool IsAlbionProcessMatch(string? comm, string? cmdline)
    {
        if (!string.IsNullOrWhiteSpace(cmdline)
            && cmdline.Contains("launcher", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (MatchesProcessToken(comm))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(cmdline))
        {
            return false;
        }

        // /proc/<pid>/cmdline separates argv elements with NUL bytes.
        var parts = cmdline.Split('\0', StringSplitOptions.RemoveEmptyEntries);
        foreach (var part in parts)
        {
            var trimmed = part.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('-'))
            {
                continue;
            }

            var fileName = ExtractFileName(trimmed);
            if (MatchesProcessToken(fileName))
            {
                return true;
            }
        }

        return false;
    }

    private static bool MatchesProcessToken(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        var trimmed = name.Trim();
        // Exclude the launcher binary; match only the game client executable.
        if (trimmed.Contains("launcher", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return string.Equals(trimmed, "Albion-Online", StringComparison.OrdinalIgnoreCase)
               || string.Equals(trimmed, "Albion-Online.bin", StringComparison.OrdinalIgnoreCase)
               || string.Equals(trimmed, "Albion-Online.exe", StringComparison.OrdinalIgnoreCase)
               || string.Equals(trimmed, "Albion-Online.e", StringComparison.OrdinalIgnoreCase)
               || string.Equals(trimmed, "Albion-Online.b", StringComparison.OrdinalIgnoreCase)
               || string.Equals(trimmed, "AlbionOnline", StringComparison.OrdinalIgnoreCase)
               || string.Equals(trimmed, "AlbionOnline.exe", StringComparison.OrdinalIgnoreCase);
    }

    private static string ExtractFileName(string path)
    {
        var lastSlash = path.LastIndexOfAny(['/', '\\']);
        return lastSlash >= 0 && lastSlash < path.Length - 1
            ? path[(lastSlash + 1)..]
            : path;
    }

    private static bool IsAlbionOnlineRunningInProc()
    {
        if (!OperatingSystem.IsLinux() || !Directory.Exists("/proc"))
        {
            return false;
        }

        try
        {
            foreach (var dir in Directory.EnumerateDirectories("/proc"))
            {
                var name = Path.GetFileName(dir);
                if (string.IsNullOrEmpty(name) || !char.IsAsciiDigit(name[0]))
                {
                    continue;
                }

                string? comm = null;
                string? cmdline = null;
                try
                {
                    comm = File.ReadAllText(Path.Combine(dir, "comm"));
                    if (MatchesProcessToken(comm))
                    {
                        return true;
                    }

                    cmdline = File.ReadAllText(Path.Combine(dir, "cmdline"));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    continue;
                }

                if (IsAlbionProcessMatch(comm, cmdline))
                {
                    return true;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return false;
    }

    private async Task RunLoopAsync(CancellationToken cancellationToken)
    {
        if (_pollInterval <= TimeSpan.Zero)
        {
            return;
        }

        using var timer = new PeriodicTimer(_pollInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                try
                {
                    EvaluateTick();
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    System.Diagnostics.Debug.WriteLine($"Game process watcher tick failed: {ex}");
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _cts.Cancel();
        try
        {
            _loopTask?.Wait(TimeSpan.FromSeconds(1));
        }
        catch
        {
        }

        _cts.Dispose();
    }
}
