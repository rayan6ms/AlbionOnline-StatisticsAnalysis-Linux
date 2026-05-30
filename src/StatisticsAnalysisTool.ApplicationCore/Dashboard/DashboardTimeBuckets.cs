using System.Globalization;
using StatisticsAnalysisTool.ApplicationCore.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Dashboard;

public enum DashboardChartRangeUnit { Minute, Hour, Day }
public sealed record DashboardChartRangeOption(int BucketCount, DashboardChartRangeUnit Unit);
public sealed record DashboardChartBucket(DateTime Start, string Label);
public sealed record DashboardMetric(double Value, double ValuePerHour, double ChangeAmount, double ChangePercentage, double Difference)
{
    public bool IsIncrease => Difference > 0;
    public bool IsDecrease => Difference < 0;
    public bool IsValueNegative => Value < 0;
    public string ChangeIndicator => IsIncrease ? "\u25B2" : IsDecrease ? "\u25BC" : "\u2014";
    public string PercentageText(CultureInfo culture) => ChangePercentage.ToString("+0.00;-0.00;0.00", culture) + "%";
}

public static class DashboardTimeBuckets
{
    public static IReadOnlyList<DashboardChartRangeOption> Defaults { get; } = Array.AsReadOnly(new[]
    {
        new DashboardChartRangeOption(10, DashboardChartRangeUnit.Minute), new(30, DashboardChartRangeUnit.Minute),
        new(1, DashboardChartRangeUnit.Hour), new(3, DashboardChartRangeUnit.Hour), new(12, DashboardChartRangeUnit.Hour),
        new(24, DashboardChartRangeUnit.Hour), new(3, DashboardChartRangeUnit.Day), new(7, DashboardChartRangeUnit.Day),
        new(30, DashboardChartRangeUnit.Day), new(365, DashboardChartRangeUnit.Day)
    });
    public static IReadOnlyList<DashboardChartRangeOption> DashboardDefaults { get; } = Array.AsReadOnly(
        Defaults.Take(2).Append(new(60, DashboardChartRangeUnit.Minute)).Concat(Defaults.Skip(2)).ToArray());
    public static DashboardChartRangeOption Default => DashboardDefaults[0];
    public static DashboardChartRangeOption ResolveSelection(int count, DashboardChartRangeUnit unit)
        => DashboardDefaults.FirstOrDefault(x => x.BucketCount == count && x.Unit == unit) ?? Default;
    public static DateTime Align(DateTime local, DashboardChartRangeUnit unit) => unit switch
    {
        DashboardChartRangeUnit.Minute => new(local.Year, local.Month, local.Day, local.Hour, local.Minute, 0),
        DashboardChartRangeUnit.Hour => new(local.Year, local.Month, local.Day, local.Hour, 0, 0), _ => local.Date
    };
    public static DateTime Add(DateTime start, int count, DashboardChartRangeUnit unit) => unit switch
    {
        DashboardChartRangeUnit.Minute => start.AddMinutes(count), DashboardChartRangeUnit.Hour => start.AddHours(count),
        _ => start.AddDays(count)
    };
    public static double RangeHours(int count, DashboardChartRangeUnit unit) => count <= 0 ? 0 : unit switch
    {
        DashboardChartRangeUnit.Minute => count / 60d, DashboardChartRangeUnit.Hour => count,
        DashboardChartRangeUnit.Day => count * 24d, _ => 0
    };
    public static IReadOnlyList<DashboardChartBucket> Create(DashboardChartRangeOption option, DateTime localNow, CultureInfo culture)
    {
        if (option.BucketCount is <= 0 or > 365) throw new ArgumentOutOfRangeException(nameof(option));
        var current = Align(localNow, option.Unit);
        return Enumerable.Range(0, option.BucketCount).Select(i => Add(current, i - option.BucketCount + 1, option.Unit))
            .Select(start => new DashboardChartBucket(start, start.ToString(option.Unit switch
            {
                DashboardChartRangeUnit.Minute => "HH:mm", DashboardChartRangeUnit.Hour => "dd.MM HH:mm", _ => "d"
            }, culture))).ToArray();
    }
    public static DashboardMetric Metric(double value, double current, double previous, double rangeHours = 0)
    {
        var difference = current - previous;
        var percentage = previous == 0 ? current switch { > 0 => 100, < 0 => -100, _ => 0 }
            : difference / Math.Abs(previous) * 100;
        return new(value, rangeHours > 0 ? value / rangeHours : 0, Math.Abs(difference), percentage, difference);
    }
    public static double SumDuration(IEnumerable<CharacterTrackingSession> sessions, DateTime startUtc, DateTime endUtc, DateTime nowUtc)
        => sessions.Sum(session =>
        {
            var start = session.StartedAtUtc > startUtc ? session.StartedAtUtc : startUtc;
            var end = (session.EndedAtUtc ?? nowUtc) < endUtc ? session.EndedAtUtc ?? nowUtc : endUtc;
            return end > start ? (end - start).TotalSeconds : 0;
        });
    // Like DateTime.ToUniversalTime on an unspecified local wall clock: standard offset
    // for repeated/invalid hours, without ConvertTimeToUtc's invalid-hour exception.
    public static DateTime ToUtc(DateTime local, TimeZoneInfo zone)
    {
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        return new(Math.Clamp(local.Ticks - zone.GetUtcOffset(local).Ticks, DateTime.MinValue.Ticks, DateTime.MaxValue.Ticks), DateTimeKind.Utc);
    }
    public static string SessionLabel(DateTime localStart, string character, bool active, string server, CultureInfo culture)
        => $"{(active ? "* " : "")}{localStart.ToString("g", culture)} | {(string.IsNullOrWhiteSpace(character) ? "?" : character)} | {server}";
}
