namespace StatisticsAnalysisTool.ApplicationCore.Dashboard;

// A known cache entry with missing MobData/name is distinct from an absent cache entry.
public sealed record DashboardKnownMob(bool IsKnown, string? UniqueName);

/// <summary>Current WPF kill state. Join/reset/Leave do not implicitly clear these tables.</summary>
public sealed class DashboardMobKillTracker
{
    private readonly object _sync = new();
    private readonly HashSet<long> _recorded = [];
    private readonly HashSet<long> _damaged = [];
    private readonly Dictionary<long, DateTime> _pending = [];

    public DashboardMobKillTracker Clone()
    {
        lock (_sync)
        {
            var result = new DashboardMobKillTracker(); result._recorded.UnionWith(_recorded); result._damaged.UnionWith(_damaged);
            foreach (var row in _pending) result._pending.Add(row.Key, row.Value);
            return result;
        }
    }
    public void TrackDamage(long id, bool isLocalCauser, double change, bool allowed)
    {
        if (!allowed || change >= 0 || !isLocalCauser) return;
        lock (_sync) _damaged.Add(id);
    }
    public string? TryKill(long id, DashboardKnownMob mob, double change, bool hasNewHealthValue, bool allowed, DateTime nowUtc)
        => TryKill(id, mob, change, hasNewHealthValue, allowed, nowUtc, out _);
    public string? TryKill(long id, DashboardKnownMob mob, double change, bool hasNewHealthValue, bool allowed, DateTime nowUtc,
        out bool pendingAdded)
    {
        pendingAdded = false;
        if (!allowed || change >= 0 || hasNewHealthValue) return null;
        lock (_sync)
        {
            if (!mob.IsKnown)
            {
                if (_damaged.Contains(id)) { Expire(nowUtc); _pending[id] = nowUtc; pendingAdded = true; }
                return null;
            }
            return Record(id, mob.UniqueName);
        }
    }
    public string? TryPending(long id, DashboardKnownMob mob, bool allowed, DateTime nowUtc)
    {
        if (!allowed || !mob.IsKnown) return null;
        lock (_sync)
        {
            Expire(nowUtc);
            if (!_pending.Remove(id)) return null;
            return Record(id, mob.UniqueName);
        }
    }
    public void ResetRecorded(long id)
    {
        lock (_sync) { _recorded.Remove(id); _damaged.Remove(id); }
    }
    // NewMob always resets on failed pending confirmation, even when main tracking is disabled.
    public string? Discover(long id, DashboardKnownMob mob, bool allowed, DateTime nowUtc)
    {
        var name = TryPending(id, mob, allowed, nowUtc);
        if (name is null) ResetRecorded(id);
        return name;
    }
    private string? Record(long id, string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || string.Equals(name, "UNKNOWN_MOB", StringComparison.OrdinalIgnoreCase)
            || !_damaged.Contains(id) || !_recorded.Add(id)) return null;
        _damaged.Remove(id); return name;
    }
    private void Expire(DateTime nowUtc)
    {
        foreach (var id in _pending.Where(x => nowUtc - x.Value > TimeSpan.FromSeconds(2)).Select(x => x.Key).ToArray()) _pending.Remove(id);
    }
}
