using System.Globalization;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Dashboard;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using Wpf = StatisticsAnalysisTool.Models;
using WpfEnums = StatisticsAnalysisTool.Enumerations;
using static StatisticsAnalysisTool.Network.Tests.Application.DashboardStorageFixtures;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class DashboardSessionProjectionTests
{
    private static readonly DateTime Now = new(2026, 10, 6, 12, 37, 45, DateTimeKind.Utc);
    private static DashboardStatisticEntry Entry(DateTime? at = null, int type = 0, double value = 10,
        int map = 0, int dungeon = 0, int cluster = 4, int faction = 0)
        => new() { OccurredAtUtc = at ?? Now, ValueType = type, Value = value, MapType = map,
            DungeonMode = dungeon, ClusterMode = cluster, CityFaction = faction };
    private static DashboardSessionRecordFile Record(DateTime start, DateTime? end, params DashboardStatisticEntry[] entries)
    {
        var session = new DashboardSessionRecord { Id = Guid.NewGuid(), StartedAtUtc = start, EndedAtUtc = end,
            CharacterName = "Alice", ServerLocation = StatisticsAnalysisTool.Network.Tracking.AlbionServerLocation.Europe };
        return new() { Session = session, Entries = entries.Select(x => x with { SessionId = session.Id }).ToArray() };
    }
    private static DashboardSessionHostSnapshot Host(params DashboardSessionRecordFile[] files)
        => new(files, new[] { new DashboardSessionChoice(null, null, false) }.Concat(files.OrderByDescending(x => x.Session.StartedAtUtc)
            .Select(x => new DashboardSessionChoice(x.Session.Id, x.Session.ToSession(), x.Session.EndedAtUtc.HasValue))).ToArray(),
            null, files.LastOrDefault(x => x.Session.EndedAtUtc is null)?.Session.ToSession(), [], false, false, false, null);
    private static DashboardSessionStatisticsSnapshot Project(DashboardSessionHostSnapshot host,
        DashboardChartRangeOption? range = null, DashboardContentType? content = null, int faction = 6,
        TimeZoneInfo? zone = null, DateTime? now = null, IReadOnlySet<int>? series = null)
        => DashboardSessionProjection.Create(host, now ?? Now, zone ?? TimeZoneInfo.Utc, CultureInfo.GetCultureInfo("en-US"), range, content, faction, series);
    private static Wpf.StatisticEntry Windows(DashboardStatisticEntry entry) => new()
    {
        SessionId = entry.SessionId, OccurredAtUtc = entry.OccurredAtUtc, ValueType = (WpfEnums.ValueType)entry.ValueType,
        Value = entry.Value, MapType = (StatisticsAnalysisTool.Cluster.MapType)entry.MapType,
        DungeonMode = (StatisticsAnalysisTool.Dungeon.DungeonMode)entry.DungeonMode,
        ClusterMode = (WpfEnums.ClusterMode)entry.ClusterMode, CityFaction = (WpfEnums.CityFaction)entry.CityFaction
    };

    [Test]
    public void ChoicesAndResourceKeys_MatchTheActualWindowsDeclarations()
    {
        Enum.GetNames<DashboardContentType>().Should().Equal(Enum.GetNames<Wpf.DashboardContentType>());
        Enum.GetValues<DashboardContentType>().Select(x => (int)x).Should().Equal(Enum.GetValues<Wpf.DashboardContentType>().Select(x => (int)x));
        Enum.GetNames<DashboardChartRangeUnit>().Should().Equal(Enum.GetNames<WpfEnums.DashboardChartRangeUnit>());
        DashboardTimeBuckets.Defaults.Select(x => (x.BucketCount, (int)x.Unit)).Should().Equal(
            Wpf.DashboardChartRangeOption.CreateDefault().Select(x => (x.BucketCount, (int)x.Unit)));
        DashboardTimeBuckets.DashboardDefaults.Select(x => (x.BucketCount, (int)x.Unit)).Should().Equal(
            Wpf.DashboardChartRangeOption.CreateDashboardDefault().Select(x => (x.BucketCount, (int)x.Unit)));
        DashboardTimeBuckets.DashboardDefaults[2].Should().Be(new DashboardChartRangeOption(60, DashboardChartRangeUnit.Minute));
        DashboardTimeBuckets.ResolveSelection(900, (DashboardChartRangeUnit)99).Should().Be(new DashboardChartRangeOption(10, DashboardChartRangeUnit.Minute));
        DashboardTimeBuckets.ResolveSelection(60, DashboardChartRangeUnit.Minute).BucketCount.Should().Be(60);
        DashboardContentClassifier.ContentTypes.Select(x => (int)x).Should().Equal(Wpf.DashboardContentTypeResolver.ContentTypes.Select(x => (int)x));
        foreach (var type in Enum.GetValues<DashboardContentType>().Append((DashboardContentType)99))
        {
            DashboardContentClassifier.TranslationKey(type).Should().Be(Wpf.DashboardContentTypeResolver.GetTranslationKey((Wpf.DashboardContentType)type));
            DashboardContentClassifier.BrushKey(type).Should().Be(Wpf.DashboardContentTypeResolver.GetBrushResourceKey((Wpf.DashboardContentType)type));
        }
        DashboardSessionProjection.ChartOrder.Should().Equal(0, 2, 1, 3, 4, 5, 6);
        DashboardSessionProjection.FactionOrder.Should().Equal(6, 3, 5, 2, 4, 1);
    }

    [Test]
    public void NumericContextFamilies_AreGuardedAgainstUpstreamReordering()
    {
        Enum.GetValues<StatisticsAnalysisTool.Cluster.MapType>().Select(x => ((int)x, x.ToString())).Should().Equal(
            (0, "Unknown"), (1, "RandomDungeon"), (2, "HellGate"), (3, "CorruptedDungeon"), (4, "Island"), (5, "Hideout"),
            (6, "Expedition"), (7, "Arena"), (8, "Mists"), (9, "MistsDungeon"), (10, "AbyssalDepths"), (11, "DragonArea"), (12, "StaticDungeon"));
        Enum.GetValues<StatisticsAnalysisTool.Dungeon.DungeonMode>().Select(x => ((int)x, x.ToString())).Should().Equal(
            (0, "Unknown"), (1, "Solo"), (2, "Standard"), (3, "Avalon"), (4, "HellGate"), (5, "Corrupted"), (6, "Expedition"),
            (7, "Mists"), (8, "MistsDungeon"), (9, "AbyssalDepths"), (10, "DragonArea"), (11, "StaticDungeon"));
        Enum.GetValues<WpfEnums.ClusterMode>().Select(x => ((int)x, x.ToString())).Should().Equal(
            (0, "Unknown"), (1, "SafeArea"), (2, "Yellow"), (3, "Red"), (4, "Black"), (5, "AvalonTunnel"), (6, "Island"), (7, "Mists"));
        Enum.GetValues<WpfEnums.CityFaction>().Select(x => ((int)x, x.ToString())).Should().Equal(
            (0, "Unknown"), (1, "Martlock"), (2, "Lymhurst"), (3, "FortSterling"), (4, "Bridgewatch"), (5, "Thetford"), (6, "Caerleon"));
    }

    [TestCase(10, DashboardChartRangeUnit.Minute, "2026-10-06T12:28:00", 1 / 6d)]
    [TestCase(30, DashboardChartRangeUnit.Minute, "2026-10-06T12:08:00", .5)]
    [TestCase(60, DashboardChartRangeUnit.Minute, "2026-10-06T11:38:00", 1)]
    [TestCase(1, DashboardChartRangeUnit.Hour, "2026-10-06T12:00:00", 1)]
    [TestCase(3, DashboardChartRangeUnit.Hour, "2026-10-06T10:00:00", 3)]
    [TestCase(12, DashboardChartRangeUnit.Hour, "2026-10-06T01:00:00", 12)]
    [TestCase(24, DashboardChartRangeUnit.Hour, "2026-10-05T13:00:00", 24)]
    [TestCase(3, DashboardChartRangeUnit.Day, "2026-10-04T00:00:00", 72)]
    [TestCase(7, DashboardChartRangeUnit.Day, "2026-09-30T00:00:00", 168)]
    [TestCase(30, DashboardChartRangeUnit.Day, "2026-09-07T00:00:00", 720)]
    [TestCase(365, DashboardChartRangeUnit.Day, "2025-10-07T00:00:00", 8760)]
    public void EveryDashboardRange_HasExactLocalStartAndNominalRateDenominator(int count, DashboardChartRangeUnit unit, string start, double hours)
    {
        var buckets = DashboardTimeBuckets.Create(new(count, unit), Now, CultureInfo.InvariantCulture);
        buckets.Should().HaveCount(count); buckets[0].Start.Should().Be(DateTime.Parse(start, CultureInfo.InvariantCulture));
        DashboardTimeBuckets.RangeHours(count, unit).Should().Be(hours);
        var result = Project(Host(Record(Now.AddSeconds(-1), null, Entry(value: 600))), new(count, unit));
        result.Summaries[0].Metric.ValuePerHour.Should().Be(600 / hours);
    }

    [TestCase(0, 0)] [TestCase(5, 0)] [TestCase(-5, 0)] [TestCase(5, -5)] [TestCase(-10, -5)]
    [TestCase(0, 5)] [TestCase(5, 10)] [TestCase(double.NaN, 0)] [TestCase(double.PositiveInfinity, 10)]
    public void Metric_ExecutesTheActualWindowsSummaryModel(double current, double previous)
    {
        var expected = new Wpf.DashboardSummaryMetric(); expected.Update(current, current, previous); expected.UpdateValuePerHour(current * 6);
        var metric = DashboardTimeBuckets.Metric(current, current, previous, 1 / 6d);
        metric.Value.Should().Be(expected.Value); metric.ChangeAmount.Should().Be(expected.ChangeAmount);
        metric.ChangePercentage.Should().Be(expected.ChangePercentage); metric.IsIncrease.Should().Be(expected.IsIncrease);
        metric.IsDecrease.Should().Be(expected.IsDecrease); metric.IsValueNegative.Should().Be(expected.IsValueNegative);
        metric.ChangeIndicator.Should().Be(expected.ChangeIndicator);
        if (double.IsFinite(expected.ValuePerHour)) metric.ValuePerHour.Should().BeApproximately(expected.ValuePerHour, 0.00001);
        else metric.ValuePerHour.Should().Be(expected.ValuePerHour);
    }

    [TestCase(DashboardChartRangeUnit.Minute)] [TestCase(DashboardChartRangeUnit.Hour)] [TestCase(DashboardChartRangeUnit.Day)]
    public void ValueIndex_MatchesActualUnmodifiedWindowsAggregatorAcrossAllScalarEnumsAndFilters(DashboardChartRangeUnit unit)
    {
        var random = new Random(9042); var ids = new[] { Guid.NewGuid(), Guid.NewGuid() };
        var entries = Enumerable.Range(0, 1200).Select(i => Entry(Now.AddMinutes(-random.Next(500)), i % 23,
            (i % 11 - 4) * 1.25, i % 13, i % 12, i % 8, i % 7) with { SessionId = ids[i % 2] }).ToArray();
        var actual = new DashboardValueIndex(x => x.ToLocalTime()); foreach (var entry in entries) actual.Add(entry, historical: true);
        var expected = new Wpf.DashboardStatisticsAggregator(new Wpf.DashboardStatistics { Entries = entries.Select(Windows).ToList() });
        var localNow = Now.ToLocalTime(); var option = new DashboardChartRangeOption(10, unit);
        var buckets = DashboardTimeBuckets.Create(option, localNow, CultureInfo.InvariantCulture).Select(x => x.Start).ToArray();
        var duplicateBuckets = buckets.Append(buckets[0]).ToArray();
        foreach (var session in new Guid?[] { null, ids[0], Guid.NewGuid() })
            foreach (var content in new DashboardContentType?[] { null, DashboardContentType.OpenWorld, DashboardContentType.SoloDungeon, DashboardContentType.Others })
                foreach (var faction in new int?[] { null, 3, 4, 6 })
                {
                    var windows = expected.AggregateChartValues(duplicateBuckets, (WpfEnums.DashboardChartRangeUnit)unit, session,
                        content.HasValue ? (Wpf.DashboardContentType)content : null, faction.HasValue ? (WpfEnums.CityFaction)faction : null);
                    actual.Aggregate(duplicateBuckets, unit, session, content, faction).Should().BeEquivalentTo(windows.ToDictionary(x => (int)x.Key, x => x.Value));
                    var contentValues = expected.AggregateContentValues(duplicateBuckets, (WpfEnums.DashboardChartRangeUnit)unit, session,
                        WpfEnums.ValueType.Fame, content.HasValue ? (Wpf.DashboardContentType)content : null);
                    actual.ContentValues(duplicateBuckets, unit, session, 0, content).Should().BeEquivalentTo(contentValues.ToDictionary(
                        x => new DashboardContentKey((int)x.Key.MapType, (int)x.Key.DungeonMode, (int)x.Key.ClusterMode), x => x.Value));
                }
    }

    [Test]
    public void HistoricalArenaNormalization_DoesNotChangeLiveAddSemanticsOrCallerRecords()
    {
        var entry = Entry(type: 18, map: 7); var historical = new DashboardValueIndex(x => x.ToLocalTime());
        historical.Add(entry, historical: true); var live = new DashboardValueIndex(x => x.ToLocalTime()); live.Add(entry);
        var buckets = new[] { DashboardTimeBuckets.Align(Now.ToLocalTime(), DashboardChartRangeUnit.Hour) };
        historical.Aggregate(buckets, DashboardChartRangeUnit.Hour).Keys.Should().Equal(21);
        live.Aggregate(buckets, DashboardChartRangeUnit.Hour).Keys.Should().Equal(18); entry.ValueType.Should().Be(18);
        live.Aggregate(null, DashboardChartRangeUnit.Hour).Should().BeEmpty();
    }

    [Test]
    public void Summary_UsesCurrentAndPreviousWholeBucketsAndNominalRangeHours()
    {
        var entries = new[] { Entry(Now.Date.AddHours(12).AddMinutes(27).AddSeconds(59), value: 5),
            Entry(Now.Date.AddHours(12).AddMinutes(28), value: 10),
            Entry(Now.Date.AddHours(12).AddMinutes(37).AddSeconds(59), value: 20),
            Entry(Now.Date.AddHours(12).AddMinutes(38), value: 900) };
        var host = Host(Record(Now.AddSeconds(-5), null, entries)); var result = Project(host);
        var metric = result.Summaries.Single(x => x.ValueType == 0).Metric;
        metric.Value.Should().Be(30); metric.ValuePerHour.Should().Be(180); metric.ChangeAmount.Should().Be(25); metric.ChangePercentage.Should().Be(500);
        result.SessionTime.Value.Should().Be(5); result.Buckets[0].Start.Should().Be(Now.Date.AddHours(12).AddMinutes(28));
        result.Series[0].Values.Sum().Should().Be(30); result.ComparisonKey.Should().Be("VS_PREVIOUS_MINUTES");
    }

    [Test]
    public void FactionAndContentFilters_KeepChartsAllFactionAndSessionTimeIndependentOfContent()
    {
        var record = Record(Now.AddHours(-1), null, Entry(type: 3, value: 20, faction: 3), Entry(type: 3, value: 50, faction: 4),
            Entry(type: 4, value: 7, faction: 3), Entry(value: 100, map: 1, dungeon: 1), Entry(value: 30));
        var host = Host(record); var result = Project(host, content: DashboardContentType.OpenWorld, faction: 3);
        result.Summaries.Single(x => x.ValueType == 0).Metric.Value.Should().Be(30);
        result.Summaries.Single(x => x.ValueType == 3).Metric.Value.Should().Be(20);
        result.Summaries.Single(x => x.ValueType == 4).Metric.Value.Should().Be(7);
        result.Series.Single(x => x.ValueType == 3).Values.Sum().Should().Be(70);
        result.SessionTime.Value.Should().Be(Project(host).SessionTime.Value);
        var selected = Project(host, faction: 4); selected.Summaries.Single(x => x.ValueType == 3).Metric.Value.Should().Be(50);
        selected.Summaries.Single(x => x.ValueType == 4).Metric.Value.Should().Be(0);
    }

    [Test]
    public void SessionTime_SumsClippedOverlapsForAllOrSelectedIncludingEmptySessions()
    {
        var first = Record(Now.AddMinutes(-30), Now.AddMinutes(-5)); var second = Record(Now.AddMinutes(-7), null);
        var future = Record(Now.AddMinutes(1), null); var host = Host(first, second, future);
        var result = Project(host); result.SessionTime.Value.Should().Be(285 + 420);
        result.SessionTime.ChangeAmount.Should().Be(105); // previous ten-minute overlap is 600 seconds
        var selected = Project(host with { SelectedSessionId = first.Session.Id }); selected.SessionTime.Value.Should().Be(285);
        selected.SessionTime.ChangePercentage.Should().Be(-52.5);
        result.Sessions[0].Label.Should().Be("All Sessions"); result.Sessions.Should().HaveCount(4);
        result.Sessions[1].Label.Should().StartWith("* ").And.EndWith(" | Alice | Europe");
    }

    [Test]
    public void Rankings_NormalizeContextBeforePositiveFilteringKeepTieOrderAndLimitEight()
    {
        var entries = new[] { Entry(value: 50, map: 1, dungeon: 2), Entry(value: 50, map: 1, dungeon: 1),
            Entry(value: 30, map: 2, dungeon: 4), Entry(value: -40, map: 2, dungeon: 0),
            Entry(value: 40, map: 3), Entry(value: 35, map: 6), Entry(value: 30, map: 8), Entry(value: 25, map: 9),
            Entry(value: 20, map: 10), Entry(value: 15, map: 11), Entry(value: 10, map: 12), Entry(value: 5, map: 0, cluster: 5) };
        var result = Project(Host(Record(Now.AddHours(-1), null, entries)));
        result.FameRanking.Should().HaveCount(8); result.FameRanking.Take(2).Select(x => x.Content)
            .Should().Equal(DashboardContentType.StandardDungeon, DashboardContentType.SoloDungeon);
        result.FameRanking.Should().NotContain(x => x.Content == DashboardContentType.HellGate);
        result.TotalFameByContent.Should().Be(280); result.FameRanking[0].SharePercentage.Should().BeApproximately(50d / 280 * 100, .0001);
        result.FameRanking[0].BarPercentage.Should().Be(100); result.SilverRanking.Should().BeEmpty();
    }

    [TestCase("2026-11-01T07:10:00Z", "2026-11-01T05:30:00Z", "2026-11-01T06:30:00Z", 3, "0,20,0")]
    [TestCase("2026-03-08T08:10:00Z", "2026-03-08T06:30:00Z", "2026-03-08T07:30:00Z", 4, "10,0,10,0")]
    public void Dst_UsesLocalBucketsAndUtcSessionOverlap(string clock, string first, string second, int count, string expected)
    {
        static DateTime Utc(string value) => DateTime.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
        var now = Utc(clock); var record = Record(Utc(first), now, Entry(Utc(first)), Entry(Utc(second)));
        var result = Project(Host(record), new(count, DashboardChartRangeUnit.Hour), zone: TimeZoneInfo.FindSystemTimeZoneById("America/New_York"), now: now);
        result.Series[0].Values.Should().Equal(expected.Split(',').Select(x => double.Parse(x, CultureInfo.InvariantCulture)));
        result.SessionTime.Value.Should().Be((now - Utc(first)).TotalSeconds);
        var zone = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        DashboardTimeBuckets.ToUtc(new(2026, 3, 8, 2, 0, 0), zone).Should().Be(Utc("2026-03-08T07:00:00Z"));
        DashboardTimeBuckets.ToUtc(new(2026, 11, 1, 1, 0, 0), zone).Should().Be(Utc("2026-11-01T06:00:00Z"));
    }

    [TestCase("en-US")] [TestCase("pt-BR")]
    public void LabelsAndChanges_UseExplicitCultureWithoutChangingIdentity(string cultureName)
    {
        var culture = CultureInfo.GetCultureInfo(cultureName);
        var buckets = DashboardTimeBuckets.Create(new(3, DashboardChartRangeUnit.Day), Now, culture);
        buckets[^1].Label.Should().Be(Now.Date.ToString("d", culture));
        DashboardTimeBuckets.SessionLabel(Now, " ", true, "Europe", culture).Should().Be($"* {Now.ToString("g", culture)} | ? | Europe");
        DashboardTimeBuckets.Metric(-5, -5, 0).PercentageText(culture).Should().Be((-100d).ToString("+0.00;-0.00;0.00", culture) + "%");
    }

    [Test]
    public void RepeatedProjectionAndChartSelection_DoNotMutateInputsOrEvidence()
    {
        var host = Host(Record(Now.AddHours(-1), null, Entry())) with { HasSequenceGap = true, HasIncompleteContext = true, Error = "fixture" };
        var result = Project(host); ((double[])result.Series[0].Values)[^1] = 999;
        var emptyChart = Project(host, series: new HashSet<int>()); emptyChart.Series.Should().BeEmpty(); emptyChart.Buckets.Should().HaveCount(10);
        emptyChart.Summaries[0].Metric.Value.Should().Be(10); emptyChart.Error.Should().Be("fixture"); emptyChart.HasSequenceGap.Should().BeTrue();
        Project(host).Series[0].Values.Sum().Should().Be(10); host.Files[0].Entries[0].Value.Should().Be(10);
        ((Action)(() => Project(host, now: DateTime.SpecifyKind(Now, DateTimeKind.Unspecified)))).Should().Throw<ArgumentException>();
    }
}
