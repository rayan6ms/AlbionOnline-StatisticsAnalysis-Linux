namespace StatisticsAnalysisTool.ApplicationCore.Dashboard;

// Only the fields used by cache/kill lookup are certified here. Combat instance
// GUIDs, damage statistics, localization and full metadata are separate boundaries.
public sealed record DashboardMobCacheEntry(long ObjectId, int MobIndex, string ClusterKey,
    string? MobDataUniqueName, double Health, double MaxHealth, DateTime FirstSeenUtc,
    DateTime LastUpdatedUtc, bool IsProvisional, bool IsRecentlyLeft = false);

/// <summary>Current WPF cache transitions, with explicit source UTC reads.</summary>
public sealed class DashboardMobCache
{
    private readonly Dictionary<long, DashboardMobCacheEntry> _known = [];
    private readonly Dictionary<long, DashboardMobCacheEntry> _left = [];
    public IReadOnlyList<DashboardMobCacheEntry> Snapshot()
        => Array.AsReadOnly(_known.Values.Concat(_left.Values).ToArray());
    public DashboardMobCacheEntry? Lookup(long id, Func<long, DateTime> predicateUtc)
    {
        if (_known.TryGetValue(id, out var known)) return known;
        if (_left.TryGetValue(id, out var left) && predicateUtc(id) - left.LastUpdatedUtc <= TimeSpan.FromSeconds(10)) return left;
        _left.Remove(id); return null;
    }
    public void Discover(long id, int index, double health, double maxHealth, string? name, string cluster, DateTime nowUtc)
    {
        _left.Remove(id); CheckCapacity(id);
        var first = _known.TryGetValue(id, out var old) && old.ClusterKey == cluster ? old.FirstSeenUtc : nowUtc;
        _known[id] = new(id, index, cluster, string.IsNullOrWhiteSpace(name) ? "UNKNOWN_MOB" : name,
            health, maxHealth, first, nowUtc, false);
    }
    public void CreateProvisional(long id, string cluster, DateTime nowUtc)
    {
        CheckCapacity(id);
        if (!_known.TryGetValue(id, out var old) || old.ClusterKey != cluster)
            _known[id] = new(id, 0, cluster, null, 0, 0, nowUtc, nowUtc, true);
    }
    public void Leave(long id, Func<DateTime> removedUtc, Func<long, DateTime> predicateUtc)
    {
        if (!_known.Remove(id, out var removed)) return;
        _left[id] = removed with { LastUpdatedUtc = removedUtc(), IsRecentlyLeft = true };
        foreach (var left in _left.ToArray())
            if (predicateUtc(left.Key) - left.Value.LastUpdatedUtc > TimeSpan.FromSeconds(10)) _left.Remove(left.Key);
    }
    // ClearCombatEvents deliberately preserves known mobs; cluster change clears both.
    public void ClearRecentlyLeft() => _left.Clear();
    public void ChangeCluster() { _known.Clear(); _left.Clear(); }
    private void CheckCapacity(long id)
    {
        if (!_known.ContainsKey(id) && _known.Count + _left.Count >= 8192)
            throw new DashboardMobCacheProofMissingException();
    }
}

internal sealed class DashboardMobCacheProofMissingException : Exception;
