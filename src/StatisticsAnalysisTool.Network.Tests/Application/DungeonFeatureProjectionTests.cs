using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class DungeonFeatureProjectionTests
{
    private static readonly DateTimeOffset Now =
        new(2026, 7, 30, 12, 0, 0, TimeSpan.Zero);

    [Test]
    public void Projection_PreservesExactTimeModeTierAndLevelFilters()
    {
        var recentSolo = Run(
            1,
            Now.AddDays(-6),
            DungeonSessionMapType.RandomDungeon,
            DungeonSessionMode.Solo,
            tier: 6,
            level: 2);
        var boundarySolo = Run(
            2,
            Now.AddDays(-7),
            DungeonSessionMapType.RandomDungeon,
            DungeonSessionMode.Solo,
            tier: 6,
            level: 2);
        var recentStandard = Run(
            3,
            Now.AddHours(-1),
            DungeonSessionMapType.RandomDungeon,
            DungeonSessionMode.Standard,
            tier: 6,
            level: 2);
        var wrongTier = Run(
            4,
            Now.AddMinutes(-1),
            DungeonSessionMapType.RandomDungeon,
            DungeonSessionMode.Solo,
            tier: 7,
            level: 2);
        var wrongLevel = Run(
            5,
            Now.AddMinutes(-2),
            DungeonSessionMapType.RandomDungeon,
            DungeonSessionMode.Solo,
            tier: 6,
            level: 3);

        var projection = DungeonFeatureProjection.Create(
            Snapshot(
                recentSolo,
                boundarySolo,
                recentStandard,
                wrongTier,
                wrongLevel),
            new DungeonFeatureFilter(
                DungeonStatisticsTimeRange.Last7Days,
                DungeonSessionMode.Solo,
                new HashSet<int> { 6 },
                new HashSet<int> { 2 }),
            null,
            Now);

        projection.FilteredRuns.Should().Equal(recentSolo);
        projection.Statistics.Entered.Should().Be(1);
    }

    [Test]
    public void Projection_TodayTimeRange_IncludesRolling24HourRunsAcrossUtcMidnight()
    {
        var afterUtcMidnight = new DateTimeOffset(
            2026, 12, 10, 1, 17, 23, TimeSpan.Zero);
        var eveningBeforeUtcMidnight = Run(
            1,
            new DateTimeOffset(2026, 12, 9, 23, 33, 55, TimeSpan.Zero),
            DungeonSessionMapType.RandomDungeon,
            DungeonSessionMode.Standard,
            tier: 8,
            level: 0);
        var afternoonBeforeUtcMidnight = Run(
            2,
            new DateTimeOffset(2026, 12, 9, 17, 55, 19, TimeSpan.Zero),
            DungeonSessionMapType.RandomDungeon,
            DungeonSessionMode.Standard,
            tier: 6,
            level: 4);
        var afterMidnightRun = Run(
            3,
            new DateTimeOffset(2026, 12, 10, 0, 30, 0, TimeSpan.Zero),
            DungeonSessionMapType.RandomDungeon,
            DungeonSessionMode.Standard,
            tier: 7,
            level: 4);
        var olderThan24Hours = Run(
            4,
            new DateTimeOffset(2026, 12, 9, 1, 17, 22, TimeSpan.Zero),
            DungeonSessionMapType.RandomDungeon,
            DungeonSessionMode.Standard,
            tier: 6,
            level: 0);

        var projection = DungeonFeatureProjection.Create(
            Snapshot(
                eveningBeforeUtcMidnight,
                afternoonBeforeUtcMidnight,
                afterMidnightRun,
                olderThan24Hours),
            new DungeonFeatureFilter(
                DungeonStatisticsTimeRange.Today,
                DungeonSessionMode.Standard,
                new HashSet<int> { -1, 1, 2, 3, 4, 5, 6, 7, 8 },
                new HashSet<int> { -1, 0, 1, 2, 3, 4 }),
            null,
            afterUtcMidnight);

        projection.FilteredRuns.Should().Equal(
            afterMidnightRun,
            eveningBeforeUtcMidnight,
            afternoonBeforeUtcMidnight);
        projection.Statistics.Entered.Should().Be(3);
    }

    [Test]
    public void Projection_TreatsNoTierOrLevelSelectionsAsNoFilter()
    {
        var unknown = Run(
            1,
            Now,
            DungeonSessionMapType.RandomDungeon,
            DungeonSessionMode.Solo,
            tier: -1,
            level: -1);
        var known = Run(
            2,
            Now.AddSeconds(1),
            DungeonSessionMapType.RandomDungeon,
            DungeonSessionMode.Solo,
            tier: 8,
            level: 4);

        var projection = DungeonFeatureProjection.Create(
            Snapshot(unknown, known),
            new DungeonFeatureFilter(
                DungeonStatisticsTimeRange.Total,
                DungeonSessionMode.Solo,
                new HashSet<int>(),
                new HashSet<int>()),
            null,
            Now);

        projection.FilteredRuns.Should().Equal(known, unknown);
    }

    [Test]
    public void Projection_RepresentsEmptyAndActiveStatesWithoutInventedValues()
    {
        var empty = DungeonFeatureProjection.Create(
            Snapshot(),
            null,
            null,
            Now);
        empty.FilteredRuns.Should().BeEmpty();
        empty.Statistics.Entered.Should().Be(0);
        empty.Statistics.Values.Should().Be(
            new DungeonSessionValues(0, 0, 0, 0, 0));

        var active = Run(
            1,
            Now,
            DungeonSessionMapType.RandomDungeon,
            DungeonSessionMode.Solo) with
        {
            Status = DungeonSessionRunStatus.Active,
            RunningIntervals =
            [
                new DungeonSessionInterval(Now, null)
            ]
        };
        var projected = DungeonFeatureProjection.Create(
            Snapshot(active),
            null,
            null,
            Now.AddSeconds(10));
        projected.FilteredRuns.Should().ContainSingle();
        projected.FilteredRuns[0].Status.Should().Be(
            DungeonSessionRunStatus.Active);
    }

    [Test]
    public void Projection_CalculatesWindowsSoloStatisticsAndUnitLootValue()
    {
        var openedCommon = Point(
            1,
            DungeonSessionPointOfInterestType.Chest,
            DungeonSessionTreasureRarity.Common);
        var openedRareBook = Point(
            2,
            DungeonSessionPointOfInterestType.BookChest,
            DungeonSessionTreasureRarity.Rare);
        var closedLegendary = Point(
            3,
            DungeonSessionPointOfInterestType.Chest,
            DungeonSessionTreasureRarity.Legendary,
            DungeonSessionPointOfInterestStatus.Closed);
        var run = Run(
            1,
            Now,
            DungeonSessionMapType.RandomDungeon,
            DungeonSessionMode.Solo,
            tier: 6,
            level: 2,
            seconds: 1800,
            values: new DungeonSessionValues(100, 10, 20, 30, 40),
            events: [openedCommon, openedRareBook, closedLegendary])
            with
            {
                Loot =
                [
                    new DungeonSessionLootItem(
                        1,
                        10,
                        "T6_ITEM",
                        3,
                        Now,
                        20_000),
                    new DungeonSessionLootItem(
                        2,
                        11,
                        "T7_ITEM",
                        1,
                        Now,
                        50_000)
                ]
            };

        var stats = DungeonFeatureProjection.Create(
                Snapshot(run),
                new DungeonFeatureFilter(
                    DungeonStatisticsTimeRange.Total,
                    DungeonSessionMode.Solo,
                    new HashSet<int>(),
                    new HashSet<int>()),
                null,
                Now)
            .Statistics;

        stats.Entered.Should().Be(1);
        stats.EnteredRare.Should().Be(1);
        stats.RunTimeTotalInSeconds.Should().Be(1800);
        stats.Values.Should().Be(new DungeonSessionValues(
            100,
            10,
            20,
            30,
            40));
        stats.FamePerHour.Should().Be(200);
        stats.LootInSilver.Should().Be(7);
        stats.MostValuableLoot!.UniqueName.Should().Be("T7_ITEM");
        stats.OpenedStandardChests.Should().Be(1);
        stats.OpenedRareBookChests.Should().Be(1);
        stats.OpenedLegendaryChests.Should().Be(0);
    }

    [Test]
    public void Projection_CalculatesMistsRarityAndFightStatsBySubtype()
    {
        var mists = Run(
            1,
            Now,
            DungeonSessionMapType.Mists,
            DungeonSessionMode.Mists) with
        {
            MistsRarity = DungeonSessionMistsRarity.Epic
        };
        var hellGateKill = Run(
            2,
            Now,
            DungeonSessionMapType.HellGate,
            DungeonSessionMode.HellGate) with
        {
            KillStatus = DungeonSessionKillStatus.OpponentDead
        };
        var hellGateDeath = Run(
            3,
            Now,
            DungeonSessionMapType.HellGate,
            DungeonSessionMode.HellGate) with
        {
            KillStatus = DungeonSessionKillStatus.LocalPlayerDead
        };

        var mistsStats = ProjectMode(
            DungeonSessionMode.Mists,
            mists,
            hellGateKill,
            hellGateDeath);
        mistsStats.Entered.Should().Be(1);
        mistsStats.EnteredEpic.Should().Be(1);
        mistsStats.Fights.Should().Be(0);

        var hellGateStats = ProjectMode(
            DungeonSessionMode.HellGate,
            mists,
            hellGateKill,
            hellGateDeath);
        hellGateStats.Entered.Should().Be(2);
        hellGateStats.Fights.Should().Be(2);
        hellGateStats.Kills.Should().Be(1);
        hellGateStats.Deaths.Should().Be(1);
    }

    [Test]
    public void DeleteRuns_PreservesSequenceBaselineAndDoesNotReplay()
    {
        var service = new DungeonSessionService(Now);
        var mapGuid = GuidFrom(1);
        service.Record(MapEvent(1, Now, mapGuid));

        var deleted = service.DeleteRuns(
            DungeonRunDeleteScope.All,
            observedAt: Now.AddSeconds(1));

        deleted.Runs.Should().BeEmpty();
        deleted.LastSessionEventSequence.Should().Be(1);

        var repeated = service.Record(MapEvent(1, Now, mapGuid));
        repeated.Runs.Should().BeEmpty();
        repeated.LastSessionEventSequence.Should().Be(1);
    }

    [Test]
    public void DeleteRuns_PreservesWindowsSelectedZeroFameAndTodayScopes()
    {
        var oldZero = Run(
            1,
            Now.AddDays(-2),
            DungeonSessionMapType.RandomDungeon,
            DungeonSessionMode.Solo,
            values: new DungeonSessionValues(0, 0, 0, 0, 0));
        var todayZero = Run(
            2,
            Now.AddHours(-1),
            DungeonSessionMapType.RandomDungeon,
            DungeonSessionMode.Solo,
            values: new DungeonSessionValues(0, 0, 0, 0, 0));
        var todayFame = Run(
            3,
            Now.AddMinutes(-1),
            DungeonSessionMapType.RandomDungeon,
            DungeonSessionMode.Solo,
            values: new DungeonSessionValues(10, 0, 0, 0, 0));
        var service = new DungeonSessionService(Now);
        service.RestoreCompletedRuns([oldZero, todayZero, todayFame], Now);

        var afterSelected = service.DeleteRuns(
            DungeonRunDeleteScope.Selected,
            new HashSet<DungeonRunIdentity>
            {
                DungeonRunIdentity.From(todayFame)
            },
            Now);
        afterSelected.Runs.Should().HaveCount(2);

        var afterZero = service.DeleteRuns(
            DungeonRunDeleteScope.CompletedWithZeroFame,
            observedAt: Now);
        afterZero.Runs.Should().BeEmpty();

        service.RestoreCompletedRuns([oldZero, todayZero, todayFame], Now);
        var afterToday = service.DeleteRuns(
            DungeonRunDeleteScope.Today,
            observedAt: Now);
        afterToday.Runs.Should().ContainSingle();
        DungeonRunIdentity.From(afterToday.Runs[0])
            .Should().Be(DungeonRunIdentity.From(oldZero));
    }

    [Test]
    public void CloseTimer_PreservesVisibilityResetExpiryAndOneShotSound()
    {
        var timer = new DungeonCloseTimerService();

        timer.SetVisible(true, Now).TimerText.Should().Be("00:01:30");
        timer.Tick(Now.AddSeconds(89), true)
            .ShouldPlayClosedSound.Should().BeFalse();
        var expired = timer.Tick(Now.AddSeconds(90), true);
        expired.State.IsDungeonClosed.Should().BeTrue();
        expired.State.IsRunning.Should().BeFalse();
        expired.ShouldPlayClosedSound.Should().BeTrue();
        timer.Tick(Now.AddSeconds(91), true)
            .ShouldPlayClosedSound.Should().BeFalse();

        timer.Reset(Now.AddSeconds(100)).IsDungeonClosed
            .Should().BeFalse();
        timer.SetVisible(false, Now.AddSeconds(101)).IsRunning
            .Should().BeFalse();
        timer.SetVisible(true, Now.AddSeconds(102)).EndsAt
            .Should().Be(Now.AddSeconds(192));
    }

    private static DungeonStatisticsSnapshot ProjectMode(
        DungeonSessionMode mode,
        params DungeonSessionRunSnapshot[] runs)
    {
        return DungeonFeatureProjection.Create(
                Snapshot(runs),
                new DungeonFeatureFilter(
                    DungeonStatisticsTimeRange.Total,
                    mode,
                    new HashSet<int>(),
                    new HashSet<int>()),
                null,
                Now)
            .Statistics;
    }

    private static DungeonSessionSnapshot Snapshot(
        params DungeonSessionRunSnapshot[] runs)
    {
        return new DungeonSessionSnapshot(
            runs,
            null,
            false,
            null,
            Now);
    }

    private static DungeonSessionRunSnapshot Run(
        int id,
        DateTimeOffset enteredAt,
        DungeonSessionMapType mapType,
        DungeonSessionMode mode,
        int tier = 6,
        int level = 0,
        int seconds = 60,
        DungeonSessionValues? values = null,
        IReadOnlyList<DungeonSessionPointOfInterest>? events = null)
    {
        return new DungeonSessionRunSnapshot(
            [GuidFrom(id)],
            mapType,
            mode,
            $"MAP_{id}",
            enteredAt,
            DungeonSessionRunStatus.Done,
            [
                new DungeonSessionInterval(
                    enteredAt,
                    enteredAt.AddSeconds(seconds))
            ],
            seconds,
            values ?? new DungeonSessionValues(1, 2, 3, 4, 5),
            tier,
            level,
            false,
            DungeonSessionFaction.Unknown,
            events ?? []);
    }

    private static DungeonSessionPointOfInterest Point(
        long id,
        DungeonSessionPointOfInterestType type,
        DungeonSessionTreasureRarity rarity,
        DungeonSessionPointOfInterestStatus status =
            DungeonSessionPointOfInterestStatus.Open)
    {
        return new DungeonSessionPointOfInterest(
            id,
            $"POINT_{id}",
            type,
            rarity,
            DungeonSessionShrineType.Unknown,
            DungeonSessionShrineBuff.Unknown,
            false,
            status,
            status == DungeonSessionPointOfInterestStatus.Open
                ? Now
                : null);
    }

    private static Guid GuidFrom(int value)
    {
        var bytes = new byte[16];
        BitConverter.GetBytes(value).CopyTo(bytes, 0);
        return new Guid(bytes);
    }

    private static TrackingSessionEvent MapEvent(
        long sequence,
        DateTimeOffset observedAt,
        Guid guid)
    {
        return new TrackingSessionEvent(
            sequence,
            observedAt,
            TrackingSessionEventKind.MapChanged)
        {
            Zone = new TrackingZoneIdentity(
                $"@RANDOMDUNGEON@{guid}",
                "T6_SOLO_BLACK")
        };
    }
}
