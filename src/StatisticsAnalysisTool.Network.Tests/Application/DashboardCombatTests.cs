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
public class DashboardCombatTests
{
    private static readonly DateTime Now = new(2026, 10, 6, 12, 37, 15, DateTimeKind.Utc);
    private static DashboardStatisticEntry Entry(int type = 18, double loot = 10, string name = "Opponent", DateTime? time = null)
        => new() { ValueType = type, Value = 99, OccurredAtUtc = time ?? Now.AddSeconds(-1), MapType = 0, ClusterMode = 4,
            CombatAreaIndex = "A", CombatAreaClusterType = 7, CombatOpponentName = name, CombatLootValue = loot };
    private static DashboardSessionRecordFile File(params DashboardStatisticEntry[] entries)
    {
        var id = Guid.NewGuid(); return new() { Session = new() { Id = id, StartedAtUtc = Now.AddDays(-400), CharacterName = "Alice",
            ServerLocation = AlbionServerLocation.Europe }, Entries = entries.Select(x => x with { SessionId = id }).ToArray() };
    }
    private static DashboardSessionHostSnapshot Host(params DashboardSessionRecordFile[] files) => new(files, [], null, null, [], false, false, false, null);
    private static DashboardCombatSnapshot Project(DashboardSessionHostSnapshot host, DashboardChartRangeOption? range = null,
        DashboardContentType? content = null, CultureInfo? culture = null, DateTime? now = null, TimeZoneInfo? zone = null)
        => DashboardCombatProjection.Create(host, now ?? Now, zone ?? TimeZoneInfo.Utc, culture ?? CultureInfo.InvariantCulture,
            i => i == 9 ? null : new(i, $"Item{i}", 4, 0), x => x, x => x == "A" ? "Forest" : x == "B" ? "Berlin" : " ",
            (key, _) => key, range, content, "Current");
    private static Wpf.StatisticEntry Windows(DashboardStatisticEntry x) => new()
    {
        SessionId = x.SessionId, OccurredAtUtc = x.OccurredAtUtc, ValueType = (WpfEnums.ValueType)x.ValueType, Value = x.Value,
        MapType = (StatisticsAnalysisTool.Cluster.MapType)x.MapType, DungeonMode = (StatisticsAnalysisTool.Dungeon.DungeonMode)x.DungeonMode,
        ClusterMode = (WpfEnums.ClusterMode)x.ClusterMode, CombatAreaIndex = x.CombatAreaIndex,
        CombatAreaClusterType = (StatisticsAnalysisTool.Cluster.ClusterType)x.CombatAreaClusterType,
        CombatOpponentName = x.CombatOpponentName, CombatLootValue = x.CombatLootValue
    };

    [TestCase("Alice", "Bob", 100, 200, true, 19)] [TestCase("Alice", "Bob", 100, 200, false, 22)]
    [TestCase("Bob", "Alice", 200, 100, true, 18)] [TestCase("Bob", "Alice", 200, 100, false, 21)]
    [TestCase("Alice", "Bob", 200, 300, true, -1)] [TestCase("alice", "Bob", 0, 200, true, 19)]
    [TestCase("Bob", "ALICE", 200, 0, false, 21)] [TestCase("@mob_BOAR", "Alice", 200, 100, true, -1)]
    [TestCase("Alice", "@MOB_BOAR", 100, 200, false, -1)] [TestCase("", "Alice", 200, 100, true, -1)]
    [TestCase("Alice", " ", 100, 200, true, -1)] [TestCase(" Bob ", "Alice", 200, 100, true, 18)]
    [TestCase("Alice", "Alice", 100, 100, true, 19)]
    public void ResultRules_MatchActualUnmodifiedWindowsResolver(string victim, string killer, long victimId, long killerId, bool lethal, int expected)
    {
        DashboardCombatRules.ResultType(victimId, victim, killerId, killer, lethal, 100, "Alice").Should().Be(expected);
        var oracle = StatisticsAnalysisTool.Combat.PlayerCombatResultResolver.Resolve(victimId, victim, killerId, killer, lethal, 100, "Alice");
        var value = oracle switch { StatisticsAnalysisTool.Combat.PlayerCombatResult.Kill => 18, StatisticsAnalysisTool.Combat.PlayerCombatResult.Death => 19,
            StatisticsAnalysisTool.Combat.PlayerCombatResult.Knockout => 21, StatisticsAnalysisTool.Combat.PlayerCombatResult.KnockedOut => 22, _ => -1 };
        expected.Should().Be(value);
    }

    [TestCase(1, 2, "Bob", "BOB", false)] [TestCase(1, 1, "Bob", "Other", true)]
    [TestCase(0, 2, "Bob", "BOB", true)] [TestCase(1, 0, "Bob", " Bob ", false)] [TestCase(0, 0, " ", " ", false)]
    public void PendingMatching_MatchesActualWindowsCandidate(long first, long second, string name, string other, bool expected)
    {
        var oracle = new StatisticsAnalysisTool.Combat.PendingPlayerKill(first, name, new(), new(), Now);
        DashboardCombatRules.Matches(first, name, second, other).Should().Be(oracle.Matches(second, other)).And.Be(expected);
    }

    [TestCase(29.999, true)] [TestCase(30, true)] [TestCase(30.001, false)] [TestCase(-1, true)]
    public void PendingState_ReplacesMatchesExpiresStrictlyAndConsumesBeforeResolution(double seconds, bool present)
    {
        var killer = DashboardCombatEntries.Snapshot("Alice", [1, 9], i => i == 1 ? 20 : 0);
        var victim = DashboardCombatEntries.Snapshot("Bob", [2], _ => 50);
        var first = new DashboardPendingCombatKill(200, "Bob", killer, victim, Now);
        var pending = DashboardCombatEntries.Track([], first);
        pending = DashboardCombatEntries.Track(pending, first with { VictimName = "BOB", Victim = victim with { EstimatedEquipmentValue = 70 } });
        pending.Should().HaveCount(1);
        var (left, taken) = DashboardCombatEntries.Take(pending, 200, "wrong", Now.AddSeconds(seconds));
        left.Should().BeEmpty(); (taken is not null).Should().Be(present);
        if (taken is not null) taken.Victim.EstimatedEquipmentValue.Should().Be(70);
    }

    [Test]
    public void Snapshot_KeepsSlotOrderDuplicatesPositiveIdsIntegerPricesAndCheckedOverflow()
    {
        var input = new[] { 4, 0, -1, 4, 2, 9 }; var snapshot = DashboardCombatEntries.Snapshot(null, input, i => i == 4 ? 12 : -10);
        snapshot.EquipmentItemIndexes.Should().Equal(4, 4, 2, 9); snapshot.EstimatedEquipmentValue.Should().Be(24); snapshot.Name.Should().BeEmpty();
        input[0] = 99; snapshot.EquipmentItemIndexes[0].Should().Be(4);
        ((IList<int>)snapshot.EquipmentItemIndexes).IsReadOnly.Should().BeTrue();
        Action overflow = () => DashboardCombatEntries.Snapshot("Bob", [1, 2], _ => long.MaxValue); overflow.Should().Throw<OverflowException>();
        DashboardCombatEntries.Snapshot("Bob", null, _ => 999).EstimatedEquipmentValue.Should().Be(0);
    }

    [TestCase(false)] [TestCase(true)]
    public void RollingIndex_MatchesUnmodifiedWindowsAggregatorAcrossUtcBoundariesOrderFiltersAndArena(bool historical)
    {
        var random = new Random(10032); var ids = new[] { Guid.NewGuid(), Guid.NewGuid() };
        var rows = Enumerable.Range(0, 1400).Select(i => Entry(i % 23, i, time: Now.AddMinutes(-random.Next(5000))) with
            { SessionId = ids[i % 2], MapType = i % 13, DungeonMode = i % 12, ClusterMode = i % 8 }).ToList();
        rows.Add(Entry() with { OccurredAtUtc = default }); rows.Add(Entry(time: Now)); rows.Add(Entry(time: Now.AddMinutes(-1000)));
        var actual = new DashboardCombatIndex(x => x.ToLocalTime()); foreach (var row in rows) actual.Add(row, historical);
        var oracle = new Wpf.DashboardStatisticsAggregator(new Wpf.DashboardStatistics { Entries = historical ? rows.Select(Windows).ToList() : [] });
        if (!historical) foreach (var row in rows) oracle.Add(Windows(row));
        foreach (var session in new Guid?[] { null, ids[0], Guid.NewGuid() })
        foreach (var content in new DashboardContentType?[] { null }.Concat(Enum.GetValues<DashboardContentType>().Select(x => (DashboardContentType?)x)))
        {
            var expected = oracle.GetCombatEntries(Now.AddMinutes(-1000), Now, session, (Wpf.DashboardContentType?)content);
            actual.Get(Now.AddMinutes(-1000), Now, session, content).Select(x => (x.Value, x.ValueType, x.OccurredAtUtc))
                .Should().Equal(expected.Select(x => (x.Value, (int)x.ValueType, x.OccurredAtUtc)));
        }
        actual.Get(Now, Now).Should().BeEmpty(); actual.Get(Now.AddTicks(1), Now).Should().BeEmpty();
    }

    [TestCaseSource(nameof(Ranges))]
    public void EveryRange_UsesExactRollingUtcWindowAndSessionContentOnly(DashboardChartRangeOption range)
    {
        var start = DashboardTimeBuckets.Add(Now, -range.BucketCount, range.Unit);
        var first = File(Entry(time: start), Entry(time: start.AddTicks(-1)), Entry(time: Now), Entry(19) with
            { CombatVictim = new() { EstimatedEquipmentValue = 50 } }, Entry(21), Entry(22), Entry() with { MapType = 2 });
        var other = File(Entry()); var host = Host(first, other) with { SelectedSessionId = first.Session.Id };
        var result = Project(host, range, DashboardContentType.OpenWorld);
        (result.KillCount, result.DeathCount, result.KnockoutCount, result.KnockedOutCount).Should().Be((1, 1, 1, 1));
        result.KillDeathRatio.Should().Be(1); result.TotalKillLootValue.Should().Be(10); result.TotalDeathLootValue.Should().Be(50);
        result.RecentEvents.Should().HaveCount(4); result.RecentEvents.Last().OccurredAtUtc.Should().Be(start);
    }
    private static IEnumerable<DashboardChartRangeOption> Ranges() => DashboardTimeBuckets.DashboardDefaults;

    [Test]
    public void RecentRows_ShowAllStableUtcEventsAndHistoricalFallbacksWithCurrentCatalogEquipment()
    {
        var killer = new DashboardCombatPlayerRecord { Name = " Snapshot ", EquipmentItemIndexes = [1, 9, 1], EstimatedEquipmentValue = 80 };
        var victim = new DashboardCombatPlayerRecord { Name = " ", EquipmentItemIndexes = [2], EstimatedEquipmentValue = -10 };
        var rows = new[] { Entry(18, 50) with { CombatKiller = killer, CombatVictim = victim }, Entry(19, 100),
            Entry(21, 0, " "), Entry(22, double.NaN) }.Concat(Enumerable.Range(0, 14).Select(i => Entry(time: Now.AddSeconds(-i - 2)))).ToArray();
        var actual = Project(Host(File(rows)));
        actual.RecentEvents.Should().HaveCount(18);
        actual.RecentEvents.Take(4).Select(x => x.Result).Should().Equal("Kill", "Death", "Knockout", "Knocked out");
        actual.RecentEvents[0].Killer.Name.Should().Be(" Snapshot "); actual.RecentEvents[0].Killer.Equipment.Select(x => x.Index).Should().Equal(1, 1);
        actual.RecentEvents[0].Victim.Name.Should().Be("Opponent"); actual.RecentEvents[0].EstimatedValue.Should().Be(0);
        actual.RecentEvents[1].Victim.Name.Should().Be("Alice"); actual.RecentEvents[1].EstimatedValue.Should().Be(100);
        actual.TotalDeathLootValue.Should().Be(0); // missing victim is zero in totals, loot is only a display fallback
        actual.RecentEvents[2].OpponentName.Should().Be("—"); actual.RecentEvents[2].Killer.Name.Should().Be("Alice");
        actual.RecentEvents[3].EstimatedValue.Should().Be(0);
    }

    [Test]
    public void Locations_KeepMapDungeonZoneAndOrdinalAreaGroupsNoTopLimitAndClampedValues()
    {
        var rows = new[] { Entry(loot: -10), Entry(loot: 30), Entry(loot: double.PositiveInfinity) with { CombatAreaClusterType = 6 },
            Entry(loot: 40) with { CombatAreaIndex = "B" }, Entry(loot: 50) with { CombatAreaIndex = "a" },
            Entry(loot: 60) with { MapType = 2, DungeonMode = 4 }, Entry(loot: 70) with { MapType = 3, DungeonMode = 5, CombatAreaClusterType = 8 },
            Entry(loot: 80) with { CombatAreaIndex = "" }, Entry(loot: 90) with { CombatAreaIndex = "C" },
            Entry(19, loot: 999) with { CombatVictim = new() { EstimatedEquipmentValue = 5 } } };
        var actual = Project(Host(File(rows)));
        actual.TopKillLocations.Should().HaveCount(8); actual.TopKillLocations[0].Count.Should().Be(2);
        actual.TopKillLocations[0].EstimatedLootValue.Should().Be(30); actual.TopKillLocations[0].SharePercentage.Should().Be(2 * 100d / 9);
        actual.TopKillLocations[0].BarPercentage.Should().Be(100); actual.TopKillLocations.Skip(1).Should().OnlyContain(x => x.BarPercentage == 50);
        actual.TopKillLocations.Should().Contain(x => x.Name == "UNKNOWN").And.Contain(x => x.Name == "CORRUPTED");
        actual.TopDeathLocations.Single().EstimatedLootValue.Should().Be(5);
        foreach (var row in actual.TopKillLocations)
        {
            var oracle = new Wpf.DashboardCombatLocationItem(row.Name, row.Count, row.SharePercentage, row.BarPercentage,
                row.EstimatedLootValue, (StatisticsAnalysisTool.Cluster.ClusterType)row.ClusterType);
            row.IconSource.Should().Be(oracle.IconSource);
        }
        actual.TotalKillLootValue.Should().Be(double.PositiveInfinity); // summary deliberately sums raw loot values
    }

    [TestCase(double.NaN)] [TestCase(double.PositiveInfinity)] [TestCase(double.NegativeInfinity)] [TestCase(-10)] [TestCase(50)]
    public void DeathAndPlayerValues_SanitizeNonfiniteAndNegativeHistory(double value)
    {
        var actual = Project(Host(File(Entry(19) with { CombatVictim = new() { Name = "Alice", EstimatedEquipmentValue = value } })));
        var expected = double.IsFinite(value) ? Math.Max(0, value) : 0;
        actual.TotalDeathLootValue.Should().Be(expected); actual.RecentEvents[0].Victim.EstimatedValue.Should().Be(expected);
    }

    [Test]
    public void LootAssociation_PreservesWindowSessionCaseTiesFutureEntriesAndRepeatedSums()
    {
        var id = Guid.NewGuid(); var rows = new List<DashboardStatisticEntry>
        { Entry(time: Now.AddMinutes(-30)) with { SessionId = id }, Entry(time: Now.AddMinutes(-31)) with { SessionId = id },
            Entry(21, time: Now) with { SessionId = id }, Entry(time: Now.AddSeconds(1)) with { SessionId = id },
            Entry(time: Now.AddSeconds(1)) with { SessionId = id } };
        var oracle = new Wpf.DashboardStatistics { Entries = rows.Select(Windows).ToList() };
        foreach (var value in new[] { 15d, 20d })
        {
            DashboardCombatEntries.AddLoot(rows, id, "oPPONENT", value, Now).Should().Be(oracle.TryAddCombatLootValue(id, "oPPONENT", value, Now.AddMinutes(-30)));
            rows.Select(x => x.CombatLootValue).Should().Equal(oracle.Entries.Select(x => x.CombatLootValue));
        }
        rows[3].CombatLootValue.Should().Be(45); rows[4].CombatLootValue.Should().Be(10);
        DashboardCombatEntries.AddLoot(rows, Guid.NewGuid(), "Opponent", 10, Now).Should().BeFalse();
        DashboardCombatEntries.AddLoot(rows, id, " Opponent ", 10, Now).Should().BeFalse();
        DashboardCombatEntries.AddLoot(rows, id, "Opponent", double.NaN, Now).Should().BeFalse();
        var boundary = new List<DashboardStatisticEntry> { rows[0] };
        DashboardCombatEntries.AddLoot(boundary, id, "Opponent", 10, Now).Should().BeTrue();
        DashboardCombatEntries.AddLoot(boundary, id, "Opponent", 10, Now.AddTicks(1)).Should().BeFalse();
    }

    [TestCase(-10, "Just now")] [TestCase(59.9, "Just now")] [TestCase(60, "1 min ago")] [TestCase(3599, "59 min ago")]
    [TestCase(3600, "1 h ago")] [TestCase(86399, "23 h ago")] [TestCase(86400, "1 d ago")]
    public void RelativeTime_UsesExactBoundariesAndEnglishFallback(double seconds, string expected)
        => DashboardCombatText.Relative(Now.AddSeconds(-seconds), Now, CultureInfo.GetCultureInfo("fr-FR"), x => x, (x, _) => x).Should().Be(expected);

    [Test]
    public void Text_UsesGermanFallbackTokenTranslationAndUnmodifiedTemplateFallback()
    {
        var de = CultureInfo.GetCultureInfo("de-DE");
        DashboardCombatText.Result(18, de, x => x).Should().Be("Tötung"); DashboardCombatText.Result(22, de, x => x).Should().Be("Ausgeknockt");
        DashboardCombatText.Relative(Now.AddHours(-2), Now, de, x => x, (x, _) => x).Should().Be("vor 2 Std.");
        DashboardCombatText.Relative(Now.AddMinutes(-5), Now, de, x => "template {value}", (x, v) => $"token {v}").Should().Be("token 5");
        DashboardCombatText.Relative(Now.AddMinutes(-5), Now, de, x => "template {value}", (x, _) => x).Should().Be("template 5");
        DashboardCombatText.Result(18, de, _ => "Custom kill").Should().Be("Custom kill");
    }

    [Test]
    public void RepeatedHour_UsesRollingUtcRatherThanBucketMembership()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("America/New_York"); var now = new DateTime(2026, 11, 1, 6, 20, 0, DateTimeKind.Utc);
        var rows = File(Entry(time: now.AddMinutes(-59)), Entry(time: now.AddMinutes(-61)), Entry(time: now.AddMinutes(-1)));
        var actual = Project(Host(rows), new(1, DashboardChartRangeUnit.Hour), now: now, zone: zone);
        actual.KillCount.Should().Be(2); actual.RecentEvents.Select(x => x.OccurredAtUtc).Should().Equal(now.AddMinutes(-1), now.AddMinutes(-59));
    }

    [Test]
    public void ExplicitLineage_PreservesCurrentArenaResultsWhileNormalizingLoadedHistory()
    {
        var history = File(Entry() with { MapType = 7 }, Entry(19) with { MapType = 7 });
        var live = File(Entry() with { MapType = 7 }, Entry(19) with { MapType = 7 });
        var host = Host(history, live);
        var oracle = new Wpf.DashboardStatisticsAggregator(new Wpf.DashboardStatistics { Entries = history.Entries.Select(Windows).ToList() });
        foreach (var row in live.Entries) oracle.Add(Windows(row));
        var result = DashboardSessionProjection.Create(host, Now, TimeZoneInfo.Utc, CultureInfo.InvariantCulture,
            lootItem: _ => null, translate: x => x, areaName: x => x, translateValue: (x, _) => x,
            historicalCombatEntry: x => x.SessionId == history.Session.Id).Combat!;
        var rows = oracle.GetCombatEntries(Now.AddDays(-1), Now, null, null);
        (result.KillCount, result.DeathCount, result.KnockoutCount, result.KnockedOutCount)
            .Should().Be((rows.LongCount(x => (int)x.ValueType == 18), rows.LongCount(x => (int)x.ValueType == 19),
                rows.LongCount(x => (int)x.ValueType == 21), rows.LongCount(x => (int)x.ValueType == 22)));
        result.RecentEvents.Select(x => x.Result).Should().Equal("Knockout", "Knocked out", "Kill", "Death");
    }

    [Test]
    public void HistoricalArenaAndEmptyHistory_StayExplicit()
    {
        var arena = Project(Host(File(Entry() with { MapType = 7 }, Entry(19) with { MapType = 7 })));
        (arena.KillCount, arena.DeathCount, arena.KnockoutCount, arena.KnockedOutCount).Should().Be((0, 0, 1, 1));
        var empty = Project(Host()); empty.KillDeathRatio.Should().Be(0); empty.RecentEvents.Should().BeEmpty(); empty.TopKillLocations.Should().BeEmpty();
        Project(Host(File(Entry(), Entry()))).KillDeathRatio.Should().Be(2);
        DashboardSessionProjection.Create(Host(), Now, TimeZoneInfo.Utc, CultureInfo.InvariantCulture).Combat.Should().BeNull();
    }
}
