using StatisticsAnalysisTool.ApplicationCore.Tracking;

namespace StatisticsAnalysisTool.LinuxDesktop.Services;

/// <summary>
/// Manages cancellable background runtime loops for the Linux desktop shell:
/// periodic GlobalSaveCoordinator saves, Loss Explorer 10-minute auto-refresh,
/// and Item Alerts background polling.
/// </summary>
internal sealed class LinuxBackgroundRuntimeService : IDisposable
{
    public static readonly TimeSpan DefaultGlobalSaveInterval = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan DefaultLossExplorerInterval = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan DefaultAlertPollInterval = TimeSpan.FromSeconds(60);

    private readonly Func<DateTime, CancellationToken, Task<GlobalSaveOutcome>> _globalSave;
    private readonly Func<CancellationToken, Task> _lossExplorerRefresh;
    private readonly Func<CancellationToken, Task<int>> _alertPoll;
    private readonly Func<DateTime> _utcNow;
    private readonly TimeSpan _globalSaveInterval;
    private readonly TimeSpan _lossExplorerInterval;
    private readonly TimeSpan _alertPollInterval;
    private readonly CancellationTokenSource _cts = new();
    private readonly List<Task> _loops = [];
    private bool _started;
    private bool _disposed;

    public LinuxBackgroundRuntimeService(
        Func<DateTime, CancellationToken, Task<GlobalSaveOutcome>> globalSave,
        Func<CancellationToken, Task> lossExplorerRefresh,
        Func<CancellationToken, Task<int>> alertPoll,
        Func<DateTime>? utcNow = null,
        TimeSpan? globalSaveInterval = null,
        TimeSpan? lossExplorerInterval = null,
        TimeSpan? alertPollInterval = null)
    {
        _globalSave = globalSave ?? throw new ArgumentNullException(nameof(globalSave));
        _lossExplorerRefresh = lossExplorerRefresh ?? throw new ArgumentNullException(nameof(lossExplorerRefresh));
        _alertPoll = alertPoll ?? throw new ArgumentNullException(nameof(alertPoll));
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
        _globalSaveInterval = globalSaveInterval ?? DefaultGlobalSaveInterval;
        _lossExplorerInterval = lossExplorerInterval ?? DefaultLossExplorerInterval;
        _alertPollInterval = alertPollInterval ?? DefaultAlertPollInterval;
    }

    public int CompletedGlobalSaveTicks { get; private set; }
    public int CompletedLossExplorerTicks { get; private set; }
    public int CompletedAlertPollTicks { get; private set; }
    public int TotalTriggeredAlerts { get; private set; }
    public bool IsRunning => _started && !_disposed;

    public void Start()
    {
        if (_started || _disposed)
        {
            return;
        }

        _started = true;
        _loops.Add(RunLoopAsync(_globalSaveInterval, RunGlobalSaveTickAsync, _cts.Token));
        _loops.Add(RunLoopAsync(_lossExplorerInterval, RunLossExplorerTickAsync, _cts.Token));
        _loops.Add(RunLoopAsync(_alertPollInterval, RunAlertPollTickAsync, _cts.Token));
    }

    internal async Task<GlobalSaveOutcome> RunGlobalSaveTickAsync(CancellationToken cancellationToken = default)
    {
        var outcome = await _globalSave(_utcNow(), cancellationToken).ConfigureAwait(false);
        CompletedGlobalSaveTicks++;
        return outcome;
    }

    internal async Task RunLossExplorerTickAsync(CancellationToken cancellationToken = default)
    {
        await _lossExplorerRefresh(cancellationToken).ConfigureAwait(false);
        CompletedLossExplorerTicks++;
    }

    internal async Task<int> RunAlertPollTickAsync(CancellationToken cancellationToken = default)
    {
        var triggered = await _alertPoll(cancellationToken).ConfigureAwait(false);
        CompletedAlertPollTicks++;
        TotalTriggeredAlerts += triggered;
        return triggered;
    }

    private static async Task RunLoopAsync(
        TimeSpan interval,
        Func<CancellationToken, Task> tick,
        CancellationToken cancellationToken)
    {
        if (interval <= TimeSpan.Zero)
        {
            return;
        }

        using var timer = new PeriodicTimer(interval);
        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                try
                {
                    await tick(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Background runtime tick failed: {ex}");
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
            Task.WhenAll(_loops).Wait(TimeSpan.FromSeconds(2));
        }
        catch
        {
            // Best-effort bounded wait on shutdown.
        }

        _cts.Dispose();
    }
}
