namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public sealed record DungeonCloseTimerState(
    bool IsVisible,
    bool IsRunning,
    bool IsDungeonClosed,
    DateTimeOffset? EndsAt,
    TimeSpan Remaining)
{
    public string TimerText =>
        $"{(int) Remaining.TotalHours:00}:"
        + $"{Remaining.Minutes:00}:"
        + $"{Remaining.Seconds:00}";

    public static DungeonCloseTimerState Hidden { get; } = new(
        false,
        false,
        false,
        null,
        TimeSpan.Zero);
}

public sealed record DungeonCloseTimerTickResult(
    DungeonCloseTimerState State,
    bool ShouldPlayClosedSound);

public sealed class DungeonCloseTimerService
{
    public static readonly TimeSpan CloseDelay =
        TimeSpan.FromSeconds(90);
    private bool _isVisible;
    private bool _isRunning;
    private bool _isClosed;
    private DateTimeOffset? _endsAt;
    private TimeSpan _remaining;

    public DungeonCloseTimerState Current => Snapshot();

    public DungeonCloseTimerState SetVisible(
        bool isVisible,
        DateTimeOffset now)
    {
        if (isVisible && !_isVisible)
        {
            Start(now);
        }
        else if (!isVisible && _isRunning)
        {
            _isRunning = false;
        }

        _isVisible = isVisible;
        return Snapshot();
    }

    public DungeonCloseTimerState Reset(DateTimeOffset now)
    {
        Start(now);
        return Snapshot();
    }

    public DungeonCloseTimerTickResult Tick(
        DateTimeOffset now,
        bool isClosedSoundActive)
    {
        if (!_isRunning || _endsAt is not { } endsAt)
        {
            return new DungeonCloseTimerTickResult(
                Snapshot(),
                false);
        }

        _remaining = endsAt - now;
        if (_remaining.TotalSeconds > 0)
        {
            return new DungeonCloseTimerTickResult(
                Snapshot(),
                false);
        }

        _remaining = TimeSpan.Zero;
        _isClosed = true;
        _isRunning = false;
        return new DungeonCloseTimerTickResult(
            Snapshot(),
            isClosedSoundActive);
    }

    private void Start(DateTimeOffset now)
    {
        _endsAt = now + CloseDelay;
        _remaining = CloseDelay;
        _isClosed = false;
        _isRunning = true;
    }

    private DungeonCloseTimerState Snapshot()
    {
        return new DungeonCloseTimerState(
            _isVisible,
            _isRunning,
            _isClosed,
            _endsAt,
            _remaining);
    }
}
