using System.Globalization;
using StatisticsAnalysisTool.ApplicationCore.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Dashboard;

public sealed record DashboardQualityRerollSummary(int ItemQuality, int Count, int Successful, int Eligible, double Percentage);
public sealed record DashboardRepairCounters(long Today, long Last7Days, long Last30Days);
public sealed record DashboardEconomySnapshot(DashboardEconomyValues Values, IReadOnlyList<DashboardValueSummary> Summaries,
    int SessionCount, double AverageReSpecSilverCostPerSession, double AverageRepairCostPerSession,
    bool ShowSpentReSpec, int ReSpecDetailColumnCount, long TotalItemQualityRerollCount,
    IReadOnlyList<DashboardQualityRerollSummary> QualityRerolls, DashboardRepairCounters RepairCounters);

/// <summary>Pure projection of a committed host generation. Content/faction never filter Economy.</summary>
public static class DashboardEconomyProjection
{
    public static DashboardEconomySnapshot Create(DashboardSessionHostSnapshot host, DateTime nowUtc, TimeZoneInfo zone,
        CultureInfo culture, DashboardChartRangeOption? range = null)
    {
        ArgumentNullException.ThrowIfNull(host); ArgumentNullException.ThrowIfNull(zone); ArgumentNullException.ThrowIfNull(culture);
        if (nowUtc.Kind != DateTimeKind.Utc) throw new ArgumentException("Economy projection needs UTC.", nameof(nowUtc));
        range ??= DashboardTimeBuckets.Default;
        DateTime Local(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(utc.Kind == DateTimeKind.Local
            ? utc.ToUniversalTime() : DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone);
        var localNow = Local(nowUtc);
        var starts = DashboardTimeBuckets.Create(range, localNow, culture).Select(x => x.Start).ToArray();
        var previousStarts = starts.Select(x => DashboardTimeBuckets.Add(x, -range.BucketCount, range.Unit)).ToArray();
        var index = new DashboardEconomyIndex(Local);
        foreach (var file in host.Files) foreach (var entry in file.Entries) index.Add(entry);
        var current = index.Aggregate(starts, range.Unit, host.SelectedSessionId);
        var previous = index.Aggregate(previousStarts, range.Unit, host.SelectedSessionId);
        var startUtc = DashboardTimeBuckets.ToUtc(starts[0], zone);
        var count = host.Files.Count(x => (host.SelectedSessionId is null || x.Session.Id == host.SelectedSessionId)
            && x.Session.StartedAtUtc < nowUtc && (x.Session.EndedAtUtc ?? nowUtc) > startUtc);
        static DashboardQualityRerollSummary Quality(int quality, int total, int successful, int eligible)
            => new(quality, total, successful, eligible, eligible > 0 ? successful * 100d / eligible : 0);
        var summaries = new[] { (1, current.ReSpec, previous.ReSpec), (7, current.RepairCosts, previous.RepairCosts),
            (12, current.ItemQualityRerollCosts, previous.ItemQualityRerollCosts), (15, current.AwakenedWeaponCosts, previous.AwakenedWeaponCosts) }
            .Select(x => new DashboardValueSummary(x.Item1, DashboardTimeBuckets.Metric(x.Item2, x.Item2, x.Item3))).ToArray();
        var counters = RepairCounters(index, nowUtc, zone);
        return new(current, summaries, count, count > 0 ? current.ReSpecSilverCost / count : 0,
            count > 0 ? current.RepairCosts / count : 0, current.SpentReSpec > 0, current.SpentReSpec > 0 ? 3 : 2,
            (long)current.GoodItemCount + current.OutstandingItemCount + current.ExcellentItemCount + current.MasterpieceItemCount,
            [Quality(1, current.GoodItemCount, current.GoodItemSuccessfulRerollCount, current.GoodItemEligibleRerollCount),
                Quality(2, current.OutstandingItemCount, current.OutstandingItemSuccessfulRerollCount, current.OutstandingItemEligibleRerollCount),
                Quality(3, current.ExcellentItemCount, current.ExcellentItemSuccessfulRerollCount, current.ExcellentItemEligibleRerollCount),
                Quality(4, current.MasterpieceItemCount, current.MasterpieceItemSuccessfulRerollCount, current.MasterpieceItemEligibleRerollCount)], counters);
    }

    public static DashboardRepairCounters RepairCounters(DashboardSessionHostSnapshot host, DateTime nowUtc, TimeZoneInfo zone)
    {
        if (nowUtc.Kind != DateTimeKind.Utc) throw new ArgumentException("Dashboard repair counters need UTC.", nameof(nowUtc));
        var index = new DashboardEconomyIndex(utc => TimeZoneInfo.ConvertTimeFromUtc(utc.Kind == DateTimeKind.Local
            ? utc.ToUniversalTime() : DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone));
        foreach (var file in host.Files) foreach (var row in file.Entries) index.Add(row);
        return RepairCounters(index, nowUtc, zone);
    }
    private static DashboardRepairCounters RepairCounters(DashboardEconomyIndex index, DateTime nowUtc, TimeZoneInfo zone)
    {
        // WPF updates these counters immediately, independently of the rich
        // Economy timer, with now + one tick and fixed-point integer truncation.
        var localNow = TimeZoneInfo.ConvertTimeFromUtc(nowUtc, zone);
        var end = localNow.AddTicks(1); var endUtc = nowUtc.AddTicks(1);
        return new(FixedInteger(index.SumRepairCosts(localNow.Date, end, zone, endUtc)),
            FixedInteger(index.SumRepairCosts(localNow.AddDays(-7), end, zone, endUtc)),
            FixedInteger(index.SumRepairCosts(localNow.AddDays(-30), end, zone, endUtc)));
    }

    private static long FixedInteger(double value) => (long)Math.Round(Math.Min(Math.Max(value, double.MinValue), double.MaxValue) * 10_000L) / 10_000L;
}
