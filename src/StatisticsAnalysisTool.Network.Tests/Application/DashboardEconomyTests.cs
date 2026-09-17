using System.Globalization;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Dashboard;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;
using Wpf = StatisticsAnalysisTool.Models;
using WpfEnums = StatisticsAnalysisTool.Enumerations;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class DashboardEconomyTests
{
    private static readonly DateTime Now = new(2026, 10, 6, 12, 37, 15, DateTimeKind.Utc);
    private static DashboardStatisticEntry Entry(int type, double value = 0, int quality = -1, int quantity = 0, DateTime? time = null)
        => new() { ValueType = type, Value = value, ItemQuality = quality, ItemQuantity = quantity,
            OccurredAtUtc = time ?? Now.AddSeconds(-1), MapType = 1, DungeonMode = 3, ClusterMode = 4 };
    private static DashboardSessionRecordFile File(DateTime start, DateTime? end = null, params DashboardStatisticEntry[] entries)
    {
        var id = Guid.NewGuid();
        return new() { Session = new() { Id = id, StartedAtUtc = start, EndedAtUtc = end,
            CharacterName = "Alice", ServerLocation = AlbionServerLocation.Europe }, Entries = entries.Select(x => x with { SessionId = id }).ToArray() };
    }
    private static DashboardSessionHostSnapshot Host(params DashboardSessionRecordFile[] files) => new(files, [], null, null, [], false, false, false, null);
    private static DashboardEconomySnapshot Project(DashboardSessionHostSnapshot host, DashboardChartRangeOption? range = null,
        TimeZoneInfo? zone = null, DateTime? now = null) => DashboardEconomyProjection.Create(host, now ?? Now, zone ?? TimeZoneInfo.Utc, CultureInfo.InvariantCulture, range);
    private static Wpf.StatisticEntry Windows(DashboardStatisticEntry x) => new()
    {
        SessionId = x.SessionId, OccurredAtUtc = x.OccurredAtUtc, ValueType = (WpfEnums.ValueType)x.ValueType,
        Value = x.Value, ItemQuality = (StatisticsAnalysisTool.Common.ItemQuality)x.ItemQuality, ItemQuantity = x.ItemQuantity,
        MapType = (StatisticsAnalysisTool.Cluster.MapType)x.MapType, DungeonMode = (StatisticsAnalysisTool.Dungeon.DungeonMode)x.DungeonMode,
        ClusterMode = (WpfEnums.ClusterMode)x.ClusterMode
    };

    [Test]
    public void NumericContract_UsesActualWindowsEnums()
    {
        new[] { WpfEnums.ValueType.ReSpec, WpfEnums.ValueType.RepairCosts, WpfEnums.ValueType.PaidSilverForReSpec,
            WpfEnums.ValueType.ItemQualityRerollCosts, WpfEnums.ValueType.ItemQualityRerollResult, WpfEnums.ValueType.ItemQualityRerollAttempt,
            WpfEnums.ValueType.AwakenedWeaponCosts, WpfEnums.ValueType.AwakenedWeaponTraitUpgrade, WpfEnums.ValueType.AwakenedWeaponTraitUpgradeProc }
            .Select(x => (int)x).Should().Equal(1, 7, 8, 12, 13, 14, 15, 16, 17);
        Enum.GetValues<StatisticsAnalysisTool.Common.ItemQuality>().Select(x => (int)x).Order().Should().Equal(-1, 0, 1, 2, 3, 4);
    }

    [TestCase(DashboardChartRangeUnit.Minute, false)] [TestCase(DashboardChartRangeUnit.Hour, false)] [TestCase(DashboardChartRangeUnit.Day, false)]
    [TestCase(DashboardChartRangeUnit.Minute, true)] [TestCase(DashboardChartRangeUnit.Hour, true)] [TestCase(DashboardChartRangeUnit.Day, true)]
    public void RichIndex_MatchesUnmodifiedWindowsAggregator(DashboardChartRangeUnit unit, bool nonfinite)
    {
        var ids = new[] { Guid.NewGuid(), Guid.NewGuid() }; var random = new Random(4152);
        var entries = Enumerable.Range(0, 1300).Select(i => Entry(i % 23, (i % 15 - 7) * 1.25, i % 8 - 2,
            i % 10 - 3, Now.AddMinutes(-random.Next(450))) with { SessionId = ids[i % 2] }).ToList();
        if (nonfinite)
            foreach (var type in new[] { 1, 7, 8, 12, 15 })
                entries.AddRange(new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity }
                    .Select(x => Entry(type, x) with { SessionId = ids[0] }));
        entries.Add(Entry(7, 900) with { OccurredAtUtc = default });
        var index = new DashboardEconomyIndex(x => x.ToLocalTime()); foreach (var entry in entries) index.Add(entry);
        var expected = new Wpf.DashboardStatisticsAggregator(new Wpf.DashboardStatistics { Entries = entries.Select(Windows).ToList() });
        var buckets = DashboardTimeBuckets.Create(new(10, unit), Now.ToLocalTime(), CultureInfo.InvariantCulture).Select(x => x.Start).ToArray();
        foreach (var session in new Guid?[] { null, ids[0], Guid.NewGuid() })
            index.Aggregate(buckets.Append(buckets[0]).ToArray(), unit, session).Should().BeEquivalentTo(
                expected.AggregateEconomyValues(buckets, (WpfEnums.DashboardChartRangeUnit)unit, session));
        index.Aggregate(null, unit).Should().BeEquivalentTo(new Wpf.DashboardEconomyStatistics());
    }

    [TestCase(double.NaN)] [TestCase(double.PositiveInfinity)] [TestCase(double.NegativeInfinity)] [TestCase(-1)]
    public void EntryBuilders_RejectInvalidCost(double costs)
    {
        TrackingDashboardEconomy.QualityReroll(costs, new Dictionary<int,int>(), new Dictionary<int,int>()).Should().BeEmpty();
        TrackingDashboardEconomy.AwakenedWeapon(costs, true, true).Should().BeEmpty();
    }

    [Test]
    public void EntryBuilders_PreserveZeroQualityCostsUnusualResultsAndIndependentProcFlag()
    {
        var entries = TrackingDashboardEconomy.QualityReroll(0, new Dictionary<int,int> { [-1] = 5, [99] = 2, [1] = 0, [4] = 3 },
            new Dictionary<int,int> { [-1] = 3, [0] = 2, [3] = 4, [4] = 8, [1] = -1 });
        entries.Should().Equal(new TrackingDashboardEconomyEntry(12), new(13, 0, 99, 2), new(13, 0, 4, 3), new(14, 0, 0, 2), new(14, 0, 3, 4));
        TrackingDashboardEconomy.AwakenedWeapon(0, true, true).Should().BeEmpty();
        TrackingDashboardEconomy.AwakenedWeapon(2, false, true).Select(x => x.ValueType).Should().Equal(15, 17);
    }

    [TestCase(0, 4, 4, 4, 4)] [TestCase(1, 0, 4, 4, 4)] [TestCase(2, 0, 0, 4, 4)] [TestCase(3, 0, 0, 0, 4)]
    [TestCase(4, 0, 0, 0, 0)] [TestCase(-1, 0, 0, 0, 0)]
    public void Attempts_AreEligibleOnlyForHigherTargets(int source, int good, int outstanding, int excellent, int masterpiece)
    {
        var index = new DashboardEconomyIndex(x => x); index.Add(Entry(14, quality: source, quantity: 4));
        var result = index.Aggregate([Now.Date], DashboardChartRangeUnit.Day);
        new[] { result.GoodItemEligibleRerollCount, result.OutstandingItemEligibleRerollCount,
            result.ExcellentItemEligibleRerollCount, result.MasterpieceItemEligibleRerollCount }.Should().Equal(good, outstanding, excellent, masterpiece);
    }

    [Test]
    public void Projection_KeepsSessionOnlyEconomyWholeBucketsAndStrictEmptySessionOverlap()
    {
        var start = Now.Date.AddHours(12).AddMinutes(28);
        var first = File(Now.AddMinutes(-30), null, Entry(1, 50), Entry(1, -10), Entry(8, -120), Entry(7, -60),
            Entry(7, 30), Entry(7, 9, time: start.AddTicks(-1)), Entry(7, 999, time: start.AddMinutes(10)),
            Entry(13, quality: 1, quantity: 3), Entry(14, quality: 0, quantity: 2));
        var host = Host(first, File(start, Now.AddSeconds(-1)), File(start.AddMinutes(-1), start), File(Now, null));
        var result = Project(host);
        result.SessionCount.Should().Be(2); result.Values.ReSpec.Should().Be(40); result.Values.SpentReSpec.Should().Be(10);
        result.AverageReSpecSilverCostPerSession.Should().Be(60); result.AverageRepairCostPerSession.Should().Be(45);
        result.Values.HighestRepairCost.Should().Be(60); result.ShowSpentReSpec.Should().BeTrue(); result.ReSpecDetailColumnCount.Should().Be(3);
        result.Summaries.Single(x => x.ValueType == 7).Metric.ChangeAmount.Should().Be(81);
        result.QualityRerolls[0].Percentage.Should().Be(150); result.TotalItemQualityRerollCount.Should().Be(3);
        var selected = Project(host with { SelectedSessionId = first.Session.Id }); selected.SessionCount.Should().Be(1);
        selected.AverageRepairCostPerSession.Should().Be(90); selected.RepairCounters.Should().Be(result.RepairCounters);
        var empty = Project(host with { SelectedSessionId = host.Files[1].Session.Id }); empty.SessionCount.Should().Be(1);
        empty.Values.RepairCosts.Should().Be(0); empty.ShowSpentReSpec.Should().BeFalse(); empty.ReSpecDetailColumnCount.Should().Be(2);
        DashboardSessionProjection.Create(host, Now, TimeZoneInfo.Utc, CultureInfo.InvariantCulture,
            content: DashboardContentType.OpenWorld, faction: 3).Economy.Should().BeEquivalentTo(result);
    }

    [Test]
    public void TotalRerollCount_CastsBeforeAdditionAndLegacyResultsKeepOneFallback()
    {
        var result = Project(Host(File(Now.AddHours(-1), null, Entry(12, -20, 1, 0), Entry(13, quality: 2, quantity: -1),
            Entry(13, quality: 3, quantity: int.MaxValue), Entry(13, quality: 4, quantity: int.MaxValue), Entry(16, quantity: -5), Entry(17, quantity: 2))));
        result.TotalItemQualityRerollCount.Should().Be(2L * int.MaxValue + 2);
        result.QualityRerolls[0].Successful.Should().Be(0); result.QualityRerolls[1].Successful.Should().Be(0);
        result.QualityRerolls.Should().OnlyContain(x => x.Percentage == 0);
        result.Values.AwakenedWeaponTraitUpgradeCount.Should().Be(-5);
    }

    public static IEnumerable<TestCaseData> Ranges => DashboardTimeBuckets.DashboardDefaults.Select(x => new TestCaseData(x));

    [TestCaseSource(nameof(Ranges))]
    public void EveryRange_UsesEqualPreviousPeriodWithoutContentOrFactionFilters(DashboardChartRangeOption range)
    {
        var currentStart = DashboardTimeBuckets.Create(range, Now, CultureInfo.InvariantCulture)[0].Start;
        var previousStart = DashboardTimeBuckets.Add(currentStart, -range.BucketCount, range.Unit);
        var result = Project(Host(File(previousStart, null,
            Entry(7, -20, time: currentStart), Entry(7, -5, time: previousStart), Entry(15, -30, time: currentStart))), range);
        var metric = result.Summaries.Single(x => x.ValueType == 7).Metric;
        metric.Value.Should().Be(20); metric.ChangeAmount.Should().Be(15); metric.ChangePercentage.Should().Be(300);
        result.Summaries.Single(x => x.ValueType == 15).Metric.Value.Should().Be(30);
    }

    [TestCase("UTC")] [TestCase("America/Sao_Paulo")] [TestCase("America/New_York")]
    public void RepairCounters_MatchActualWindowsSignedLocalIntervalsAndFixedPoint(string zoneName)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(zoneName);
        var localNow = TimeZoneInfo.ConvertTimeFromUtc(Now, zone);
        var first = File(Now.AddDays(-40), Now.AddHours(-1), Entry(7, 20.99996, time: Now), Entry(7, 1000, time: Now.AddTicks(1)),
            Entry(7, -1.5, time: Now.AddMinutes(-1)), Entry(7, 2, time: DashboardTimeBuckets.ToUtc(localNow.AddDays(-7), zone)),
            Entry(7, 100, time: DashboardTimeBuckets.ToUtc(localNow.AddDays(-7), zone).AddTicks(-1)),
            Entry(7, 3, time: DashboardTimeBuckets.ToUtc(localNow.AddDays(-30), zone)),
            Entry(7, 999, time: DashboardTimeBuckets.ToUtc(localNow.AddDays(-30), zone).AddTicks(-1)));
        var counters = Project(Host(first) with { SelectedSessionId = Guid.NewGuid() }, zone: zone).RepairCounters;
        static long Integer(double value) => StatisticsAnalysisTool.Common.FixPoint.FromFloatingPointValue(value).IntegerValue;
        counters.Today.Should().Be(Integer(20.99996 - 1.5)); counters.Last7Days.Should().Be(Integer(20.99996 - 1.5 + 2));
        counters.Last30Days.Should().Be(Integer(20.99996 - 1.5 + 2 + 100 + 3));
        // Native local zone is the differential oracle for SumRepairCosts itself.
        var expected = new Wpf.DashboardStatisticsAggregator(new Wpf.DashboardStatistics { Entries = first.Entries.Select(Windows).ToList() });
        var index = new DashboardEconomyIndex(x => x.ToLocalTime()); foreach (var entry in first.Entries) index.Add(entry);
        foreach (var days in new[] { 0, 7, 30 })
        {
            var end = Now.ToLocalTime().AddTicks(1); var start = days == 0 ? end.Date : Now.ToLocalTime().AddDays(-days);
            index.SumRepairCosts(start, end, TimeZoneInfo.Local).Should().Be(expected.SumRepairCosts(start, end));
        }
    }

    [TestCase("2026-11-01T07:10:00Z", "2026-11-01T05:30:00Z", "2026-11-01T06:30:00Z")]
    [TestCase("2026-03-08T08:10:00Z", "2026-03-08T06:30:00Z", "2026-03-08T07:30:00Z")]
    public void Dst_UsesLocalBucketsAndUtcOverlap(string nowText, string firstText, string secondText)
    {
        static DateTime Utc(string text) => DateTime.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
        var first = Utc(firstText); var second = Utc(secondText);
        var result = Project(Host(File(first, null, Entry(7, 10, time: first), Entry(7, 20, time: second))),
            new(4, DashboardChartRangeUnit.Hour), TimeZoneInfo.FindSystemTimeZoneById("America/New_York"), Utc(nowText));
        result.Values.RepairCosts.Should().Be(30); result.SessionCount.Should().Be(1);
    }

    [Test]
    public void RepairCounters_FirstRepeatedHourKeepsTheObservedUtcEnd()
    {
        var now = new DateTime(2026, 11, 1, 5, 45, 0, DateTimeKind.Utc);
        var record = File(now.AddHours(-1), null, Entry(7, 10, time: now), Entry(7, 20, time: now.AddTicks(1)),
            Entry(7, 999, time: now.AddMinutes(25)));
        var result = Project(Host(record), zone: TimeZoneInfo.FindSystemTimeZoneById("America/New_York"), now: now);
        result.RepairCounters.Should().Be(new DashboardRepairCounters(10, 10, 10));
        // Native WPF uses DateTime.Now's retained ambiguous-local-time flag.
        var expected = new Wpf.DashboardStatisticsAggregator(new Wpf.DashboardStatistics { Entries = record.Entries.Select(Windows).ToList() });
        var local = now.ToLocalTime(); var index = new DashboardEconomyIndex(x => x.ToLocalTime());
        foreach (var entry in record.Entries) index.Add(entry);
        index.SumRepairCosts(local.Date, local.AddTicks(1), TimeZoneInfo.Local).Should().Be(expected.SumRepairCosts(local.Date, local.AddTicks(1)));
    }
}
