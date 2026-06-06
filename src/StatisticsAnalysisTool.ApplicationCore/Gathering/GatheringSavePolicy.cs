namespace StatisticsAnalysisTool.ApplicationCore.Gathering;

public static class GatheringSavePolicy
{
    public const int CallLimit = 10;
    public static TimeSpan MapSaveInterval => TimeSpan.FromMinutes(15);
    public static int NextCall(int pendingCalls) => unchecked(pendingCalls + 1);
    public static bool IsDue(int pendingCalls, int limit = CallLimit) => pendingCalls >= limit;
}

public sealed class GatheringMapSaveGate
{
    private DateTime _nextAllowedUtc = DateTime.MinValue;
    private readonly object _sync = new();
    public bool Reserve(DateTime nowUtc)
    {
        if (nowUtc.Kind != DateTimeKind.Utc) throw new ArgumentException("Map save needs UTC.", nameof(nowUtc));
        lock (_sync)
        {
            if (nowUtc < _nextAllowedUtc) return false;
            _nextAllowedUtc = nowUtc.Add(GatheringSavePolicy.MapSaveInterval);
            return true;
        }
    }
}
