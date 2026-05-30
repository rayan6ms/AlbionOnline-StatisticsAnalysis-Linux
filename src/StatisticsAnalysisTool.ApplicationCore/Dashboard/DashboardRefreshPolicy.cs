namespace StatisticsAnalysisTool.ApplicationCore.Dashboard;

[Flags]
public enum DashboardUpdateScope
{
    None = 0, Chart = 1, Summary = 2, Combat = 4, Mobs = 8, Loot = 16,
    LootedChests = 32, ContentRankings = 64, Economy = 128, All = 255
}

public static class DashboardRefreshPolicy
{
    public static TimeSpan Delay => TimeSpan.FromMilliseconds(500);
    public static TimeSpan SessionTimeInterval => TimeSpan.FromSeconds(2);
    public static TimeSpan MapSaveInterval => TimeSpan.FromMinutes(15);
    public static DashboardUpdateScope Scope(int valueType) => valueType switch
    {
        0 or 2 => DashboardUpdateScope.Chart | DashboardUpdateScope.Summary | DashboardUpdateScope.ContentRankings,
        1 => DashboardUpdateScope.Chart | DashboardUpdateScope.Summary | DashboardUpdateScope.Economy,
        3 or 4 or 5 or 6 => DashboardUpdateScope.Chart | DashboardUpdateScope.Summary,
        7 or 8 or 12 or 13 or 14 or 15 or 16 or 17 => DashboardUpdateScope.Economy,
        10 => DashboardUpdateScope.Loot,
        18 or 19 or 21 or 22 => DashboardUpdateScope.Combat,
        20 => DashboardUpdateScope.Mobs,
        11 => DashboardUpdateScope.LootedChests,
        _ => DashboardUpdateScope.None
    };
}

/// <summary>Serialized explicit-clock equivalent of the WPF dispatcher timer.</summary>
public sealed class DashboardRefreshSchedule
{
    public DashboardUpdateScope Pending { get; private set; } = DashboardUpdateScope.All;
    public DateTime? DueAtUtc { get; private set; }
    public void Mark(DashboardUpdateScope scopes) => Pending |= scopes;
    public void Schedule(DateTime nowUtc)
    {
        RequireUtc(nowUtc);
        DueAtUtc ??= nowUtc.Add(DashboardRefreshPolicy.Delay);
    }
    public bool IsDue(DateTime nowUtc) { RequireUtc(nowUtc); return DueAtUtc.HasValue && nowUtc >= DueAtUtc.Value; }
    public DashboardUpdateScope Take(bool hasSelectedRange)
    {
        DueAtUtc = null;
        if (!hasSelectedRange) return DashboardUpdateScope.None;
        var scopes = Pending; Pending = DashboardUpdateScope.None; return scopes;
    }
    public void Cancel() => DueAtUtc = null;
    private static void RequireUtc(DateTime utc)
    { if (utc.Kind != DateTimeKind.Utc) throw new ArgumentException("Dashboard refresh needs UTC."); }
}

/// <summary>May be shared by isolated feature callbacks; production uses a global limiter.</summary>
public sealed class DashboardMapSaveGate
{
    private readonly object _sync = new();
    private DateTime _nextUtc;
    public bool Reserve(DateTime nowUtc)
    {
        if (nowUtc.Kind != DateTimeKind.Utc) throw new ArgumentException("Dashboard map save needs UTC.");
        lock (_sync)
        {
            if (nowUtc < _nextUtc) return false;
            _nextUtc = nowUtc.Add(DashboardRefreshPolicy.MapSaveInterval); return true;
        }
    }
}
