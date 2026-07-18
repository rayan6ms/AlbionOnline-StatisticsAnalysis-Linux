// Frozen v10.0.3 Run body; explicit clock, isolated reservation and renamed lock host.
namespace StatisticsAnalysisTool.WindowsContracts.TestsSupport;
public sealed class RateLimitedSaveReference
{
    private DateTime _nextAllowedRunUtc = DateTime.MinValue;
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(15);
    public DateTime ClockUtc { get; set; }
    public void Run(Action task, TimeSpan? intervalOverride = null)
    {
        var interval = intervalOverride ?? Interval;
        var now = ClockUtc;

        lock (typeof(RateLimitedSaveReference))
        {
            if (now < _nextAllowedRunUtc)
            {
                return;
            }

            _nextAllowedRunUtc = now.Add(interval);
        }

        task?.Invoke();
    }
}
