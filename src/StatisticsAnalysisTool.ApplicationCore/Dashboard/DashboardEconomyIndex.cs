using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Dashboard;

public sealed class DashboardEconomyValues
{
    // All fields are scalars. Preserve internal-set values when publishing an
    // owned lifecycle image; normal JSON deserialization cannot set them.
    internal DashboardEconomyValues Clone() => (DashboardEconomyValues)MemberwiseClone();
    public double ReSpec { get; internal set; }
    public double ReSpecSilverCost { get; internal set; }
    public double SpentReSpec { get; internal set; }
    public double RepairCosts { get; internal set; }
    public double HighestRepairCost { get; internal set; }
    public double ItemQualityRerollCosts { get; internal set; }
    public double AwakenedWeaponCosts { get; internal set; }
    public int AwakenedWeaponTraitUpgradeCount { get; internal set; }
    public int AwakenedWeaponTraitUpgradeProcCount { get; internal set; }
    public int GoodItemCount { get; internal set; }
    public int OutstandingItemCount { get; internal set; }
    public int ExcellentItemCount { get; internal set; }
    public int MasterpieceItemCount { get; internal set; }
    public int GoodItemSuccessfulRerollCount { get; internal set; }
    public int OutstandingItemSuccessfulRerollCount { get; internal set; }
    public int ExcellentItemSuccessfulRerollCount { get; internal set; }
    public int MasterpieceItemSuccessfulRerollCount { get; internal set; }
    public int GoodItemEligibleRerollCount { get; internal set; }
    public int OutstandingItemEligibleRerollCount { get; internal set; }
    public int ExcellentItemEligibleRerollCount { get; internal set; }
    public int MasterpieceItemEligibleRerollCount { get; internal set; }
}

/// <summary>Rich WPF Economy index; session-only filtering and raw historical arithmetic.</summary>
public sealed class DashboardEconomyIndex(Func<DateTime, DateTime> toLocal)
{
    private readonly Dictionary<(DashboardChartRangeUnit Unit, DateTime Start), List<DashboardStatisticEntry>> _buckets = [];
    public void Add(DashboardStatisticEntry entry)
    {
        if (entry.OccurredAtUtc == default || !TrackingDashboardEconomy.IsValueType(entry.ValueType)) return;
        var local = toLocal(entry.OccurredAtUtc);
        foreach (var unit in Enum.GetValues<DashboardChartRangeUnit>())
        {
            var key = (unit, DashboardTimeBuckets.Align(local, unit));
            if (!_buckets.TryGetValue(key, out var entries)) _buckets[key] = entries = [];
            entries.Add(entry);
        }
    }

    public DashboardEconomyValues Aggregate(IReadOnlyCollection<DateTime>? starts, DashboardChartRangeUnit unit, Guid? sessionId = null)
    {
        var result = new DashboardEconomyValues();
        foreach (var start in starts?.Distinct() ?? [])
            foreach (var entry in _buckets.GetValueOrDefault((unit, start)) ?? [])
                if (sessionId is null || entry.SessionId == sessionId) AddEntry(result, entry);
        return result;
    }

    public double SumRepairCosts(DateTime localStart, DateTime localEnd, TimeZoneInfo zone, DateTime? knownEndUtc = null)
    {
        if (localEnd <= localStart) return 0;
        DateTime Utc(DateTime local) => local.Kind == DateTimeKind.Local && zone.Equals(TimeZoneInfo.Local)
            ? local.ToUniversalTime() : DashboardTimeBuckets.ToUtc(local, zone);
        var startUtc = Utc(localStart); var endUtc = knownEndUtc ?? Utc(localEnd);
        var result = 0d;
        for (var day = localStart.Date; day < localEnd; day = day.AddDays(1))
            result += (_buckets.GetValueOrDefault((DashboardChartRangeUnit.Day, day)) ?? [])
                .Where(x => x.ValueType == 7 && x.OccurredAtUtc >= startUtc && x.OccurredAtUtc < endUtc).Sum(x => x.Value);
        return result;
    }

    private static void AddEntry(DashboardEconomyValues result, DashboardStatisticEntry entry)
    {
        var absolute = Math.Abs(entry.Value);
        switch (entry.ValueType)
        {
            case 1:
                result.ReSpec += entry.Value;
                if (entry.Value < 0) result.SpentReSpec += absolute;
                break;
            case 8: result.ReSpecSilverCost += absolute; break;
            case 7:
                result.RepairCosts += absolute; result.HighestRepairCost = Math.Max(result.HighestRepairCost, absolute); break;
            case 12: result.ItemQualityRerollCosts += absolute; AddQuality(result, entry.ItemQuality, entry.ItemQuantity, false); break;
            case 13: AddQuality(result, entry.ItemQuality, entry.ItemQuantity, true); break;
            case 14:
                if (entry.ItemQuality is < 0 or >= 4 || entry.ItemQuantity <= 0) break;
                if (entry.ItemQuality < 1) result.GoodItemEligibleRerollCount += entry.ItemQuantity;
                if (entry.ItemQuality < 2) result.OutstandingItemEligibleRerollCount += entry.ItemQuantity;
                if (entry.ItemQuality < 3) result.ExcellentItemEligibleRerollCount += entry.ItemQuantity;
                if (entry.ItemQuality < 4) result.MasterpieceItemEligibleRerollCount += entry.ItemQuantity;
                break;
            case 15: result.AwakenedWeaponCosts += absolute; break;
            case 16: result.AwakenedWeaponTraitUpgradeCount += entry.ItemQuantity; break;
            case 17: result.AwakenedWeaponTraitUpgradeProcCount += entry.ItemQuantity; break;
        }
    }

    private static void AddQuality(DashboardEconomyValues result, int quality, int quantity, bool successful)
    {
        var total = quantity > 0 ? quantity : 1; var success = successful && quantity > 0 ? quantity : 0;
        switch (quality)
        {
            case 1: result.GoodItemCount += total; result.GoodItemSuccessfulRerollCount += success; break;
            case 2: result.OutstandingItemCount += total; result.OutstandingItemSuccessfulRerollCount += success; break;
            case 3: result.ExcellentItemCount += total; result.ExcellentItemSuccessfulRerollCount += success; break;
            case 4: result.MasterpieceItemCount += total; result.MasterpieceItemSuccessfulRerollCount += success; break;
        }
    }
}
