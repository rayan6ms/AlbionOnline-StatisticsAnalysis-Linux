namespace StatisticsAnalysisTool.Network.Tracking;

// Current WPF ValueType and ItemQuality numbers. These are numeric record
// fields, not new string-enum members in the IPC-v2 envelope.
public sealed record TrackingDashboardEconomyEntry(int ValueType, double Value = 0, int ItemQuality = -1, int ItemQuantity = 0);
public sealed record TrackingDashboardEconomyBatch(IReadOnlyList<TrackingDashboardEconomyEntry> Entries)
{
    public bool HasIncompleteEvidence { get; init; }
}

/// <summary>Current Windows entry decisions, before session/time/location stamping.</summary>
public static class TrackingDashboardEconomy
{
    public static IReadOnlyList<TrackingDashboardEconomyEntry> QualityReroll(double costs,
        IReadOnlyDictionary<int, int> improved, IReadOnlyDictionary<int, int> attempted)
    {
        if (!double.IsFinite(costs) || costs < 0) return [];
        var entries = new List<TrackingDashboardEconomyEntry> { new(12, costs) };
        entries.AddRange(improved.Where(x => x.Key != -1 && x.Value > 0).Select(x => new TrackingDashboardEconomyEntry(13, 0, x.Key, x.Value)));
        entries.AddRange(attempted.Where(x => x.Key is >= 0 and < 4 && x.Value > 0).Select(x => new TrackingDashboardEconomyEntry(14, 0, x.Key, x.Value)));
        return entries;
    }

    public static IReadOnlyList<TrackingDashboardEconomyEntry> AwakenedWeapon(double costs, bool upgraded, bool procced)
    {
        if (!double.IsFinite(costs) || costs <= 0) return [];
        var entries = new List<TrackingDashboardEconomyEntry> { new(15, costs) };
        if (upgraded) entries.Add(new(16, ItemQuantity: 1));
        if (procced) entries.Add(new(17, ItemQuantity: 1));
        return entries;
    }

    public static bool IsValueType(int type) => type is 1 or 7 or 8 or >= 12 and <= 17;
}
