using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class DashboardSessionServiceTests
{
    [Test]
    public void Apply_UsesCumulativeDeltasAndWindowsCompatibleWithWindowsTracker()
    {
        var startedAt = At(second: 0);
        var service = new DashboardSessionService(startedAt);

        service.Apply(
            Snapshot(startedAt, startedAt, fame: 100, silver: 25, reSpec: 5, might: 10, favor: 15),
            startedAt);
        var current = service.Apply(
            Snapshot(startedAt.AddSeconds(10), startedAt, fame: 150, silver: 30, reSpec: 7, might: 14, favor: 20),
            startedAt.AddSeconds(10));

        current.Elapsed.Should().Be(TimeSpan.FromSeconds(10));
        current.Fame.Total.Should().Be(150);
        current.Fame.PerHour.Should().Be(54_000);
        current.Silver.Total.Should().Be(30);
        current.ReSpec.Total.Should().Be(7);
        current.Might.Total.Should().Be(14);
        current.Favor.Total.Should().Be(20);
    }

    [Test]
    public void RecordValue_AndTimestampedSnapshotFeedsProduceTheSameSession()
    {
        var startedAt = At(second: 0);
        var observedAt = startedAt.AddSeconds(30);
        var direct = new DashboardSessionService(startedAt);

        direct.RecordValue(DashboardSessionMetric.Fame, 100, startedAt);
        direct.RecordValue(DashboardSessionMetric.Silver, 25, startedAt.AddSeconds(2));
        direct.RecordValue(DashboardSessionMetric.ReSpec, 5, startedAt.AddSeconds(4));
        direct.RecordValue(DashboardSessionMetric.Might, 10, startedAt.AddSeconds(6));
        direct.RecordValue(DashboardSessionMetric.Favor, 15, startedAt.AddSeconds(8));
        direct.RecordValue(
            DashboardSessionMetric.PaidSilverForReSpec,
            12,
            startedAt.AddSeconds(10));
        var directCurrent = direct.Refresh(observedAt);

        var snapshot = Snapshot(
            observedAt,
            startedAt,
            fame: 100,
            silver: 25,
            reSpec: 5,
            might: 10,
            favor: 15,
            paidSilverForReSpec: 12) with
        {
            LatestSessionEventSequence = 6,
            SessionEvents =
            [
                ValueEvent(1, startedAt, TrackingSessionValueKind.Fame, 100),
                ValueEvent(2, startedAt.AddSeconds(2), TrackingSessionValueKind.Silver, 25),
                ValueEvent(3, startedAt.AddSeconds(4), TrackingSessionValueKind.ReSpec, 5),
                ValueEvent(4, startedAt.AddSeconds(6), TrackingSessionValueKind.Might, 10),
                ValueEvent(5, startedAt.AddSeconds(8), TrackingSessionValueKind.Favor, 15),
                ValueEvent(
                    6,
                    startedAt.AddSeconds(10),
                    TrackingSessionValueKind.PaidSilverForReSpec,
                    12)
            ]
        };
        var fromSnapshot = new DashboardSessionService(startedAt).Apply(snapshot, observedAt);

        directCurrent.Should().BeEquivalentTo(fromSnapshot);
        directCurrent.PaidSilverForReSpec.Total.Should().Be(12);
        directCurrent.PaidSilverForReSpec.PerHour.Should().Be(2_160);
    }

    [Test]
    public void RecordValue_AfterResetStartsANewDirectFeedSession()
    {
        var startedAt = At(second: 0);
        var service = new DashboardSessionService(startedAt);
        service.RecordValue(DashboardSessionMetric.Fame, 100, startedAt);
        service.RecordValue(
            DashboardSessionMetric.PaidSilverForReSpec,
            50,
            startedAt.AddSeconds(1));

        service.Reset(startedAt.AddSeconds(10));
        service.RecordValue(
            DashboardSessionMetric.Fame,
            25,
            startedAt.AddSeconds(15));
        var current = service.Refresh(startedAt.AddSeconds(20));

        current.StartedAt.Should().Be(startedAt.AddSeconds(10));
        current.Elapsed.Should().Be(TimeSpan.FromSeconds(10));
        current.Fame.Total.Should().Be(25);
        current.Fame.PerHour.Should().Be(18_000);
        current.PaidSilverForReSpec.Should().Be(new DashboardSessionValue(0, 0));
    }

    [Test]
    public void Reset_KeepsCumulativeBaselineAndCountsOnlyNewValues()
    {
        var startedAt = At(second: 0);
        var service = new DashboardSessionService(startedAt);
        service.Apply(Snapshot(startedAt, startedAt, fame: 100), startedAt);

        var reset = service.Reset(startedAt.AddSeconds(20));
        var unchanged = service.Apply(
            Snapshot(startedAt.AddSeconds(21), startedAt, fame: 100),
            startedAt.AddSeconds(21));
        service.Apply(
            Snapshot(startedAt.AddSeconds(30), startedAt, fame: 125),
            startedAt.AddSeconds(30));
        var current = service.Refresh(startedAt.AddSeconds(40));

        reset.Fame.Total.Should().Be(0);
        unchanged.Fame.Total.Should().Be(0);
        current.StartedAt.Should().Be(startedAt.AddSeconds(20));
        current.Elapsed.Should().Be(TimeSpan.FromSeconds(20));
        current.Fame.Total.Should().Be(25);
        current.Fame.PerHour.Should().Be(9_000);
    }

    [Test]
    public void Apply_WithNewCaptureIdentity_StartsANewCaptureSession()
    {
        var firstStart = At(second: 0);
        var secondStart = firstStart.AddMinutes(2);
        var service = new DashboardSessionService(firstStart);
        service.Apply(Snapshot(firstStart.AddSeconds(30), firstStart, fame: 100), firstStart.AddSeconds(30));

        var current = service.Apply(
            Snapshot(secondStart.AddSeconds(5), secondStart, fame: 10),
            secondStart.AddSeconds(5));

        current.StartedAt.Should().Be(secondStart);
        current.Fame.Total.Should().Be(10);
    }

    [Test]
    public void Refresh_ExpiresRateWindowWithoutDiscardingSessionTotal()
    {
        var startedAt = At(second: 0);
        var service = new DashboardSessionService(startedAt);
        service.Apply(Snapshot(startedAt, startedAt, fame: 100), startedAt);

        var current = service.Refresh(startedAt.AddHours(1).AddSeconds(1));

        current.Fame.Total.Should().Be(100);
        current.Fame.PerHour.Should().Be(0);
    }

    [Test]
    public void Apply_WithTimestampedEvents_UsesCaptureTimesInsteadOfSnapshotTimes()
    {
        var startedAt = At(second: 0);
        var service = new DashboardSessionService(startedAt);
        service.Apply(
            TimestampedSnapshot(
                startedAt.AddSeconds(5),
                startedAt,
                fame: 100,
                latestSequence: 1,
                new TrackingSessionEvent(
                    1,
                    startedAt,
                    TrackingSessionEventKind.ValueGained,
                    TrackingSessionValueKind.Fame,
                    100)),
            startedAt.AddSeconds(5));

        var current = service.Apply(
            TimestampedSnapshot(
                startedAt.AddSeconds(30),
                startedAt,
                fame: 150,
                latestSequence: 2,
                new TrackingSessionEvent(
                    1,
                    startedAt,
                    TrackingSessionEventKind.ValueGained,
                    TrackingSessionValueKind.Fame,
                    100),
                new TrackingSessionEvent(
                    2,
                    startedAt.AddSeconds(10),
                    TrackingSessionEventKind.ValueGained,
                    TrackingSessionValueKind.Fame,
                    50)),
            startedAt.AddSeconds(30));

        current.Fame.Total.Should().Be(150);
        current.Fame.PerHour.Should().Be(18_000);
    }

    [Test]
    public void Apply_WithOrderedMapChange_ResetsBeforeLaterValues()
    {
        var startedAt = At(second: 0);
        var service = new DashboardSessionService(startedAt)
        {
            ResetOnMapChange = true
        };
        var firstEvent = new TrackingSessionEvent(
            1,
            startedAt,
            TrackingSessionEventKind.ValueGained,
            TrackingSessionValueKind.Fame,
            100);
        service.Apply(
            TimestampedSnapshot(startedAt, startedAt, fame: 100, latestSequence: 1, firstEvent),
            startedAt);

        var current = service.Apply(
            TimestampedSnapshot(
                startedAt.AddSeconds(20),
                startedAt,
                fame: 125,
                latestSequence: 4,
                firstEvent,
                new TrackingSessionEvent(
                    2,
                    startedAt.AddSeconds(10),
                    TrackingSessionEventKind.ValueGained,
                    TrackingSessionValueKind.Fame,
                    20),
                new TrackingSessionEvent(
                    3,
                    startedAt.AddSeconds(12),
                    TrackingSessionEventKind.MapChanged),
                new TrackingSessionEvent(
                    4,
                    startedAt.AddSeconds(13),
                    TrackingSessionEventKind.ValueGained,
                    TrackingSessionValueKind.Fame,
                    5)),
            startedAt.AddSeconds(20));

        current.StartedAt.Should().Be(startedAt.AddSeconds(12));
        current.Fame.Total.Should().Be(5);
        current.Fame.PerHour.Should().BeApproximately(2_571.4286, 0.001);
    }

    [Test]
    public void Apply_WhenFirstSnapshotContainsMapChange_SeedsOnlyPostMapValues()
    {
        var startedAt = At(second: 0);
        var mapChangedAt = startedAt.AddSeconds(10);
        var service = new DashboardSessionService(startedAt)
        {
            ResetOnMapChange = true
        };

        var current = service.Apply(
            TimestampedSnapshot(
                startedAt.AddSeconds(20),
                startedAt,
                fame: 125,
                latestSequence: 3,
                new TrackingSessionEvent(
                    1,
                    startedAt,
                    TrackingSessionEventKind.ValueGained,
                    TrackingSessionValueKind.Fame,
                    100),
                new TrackingSessionEvent(
                    2,
                    mapChangedAt,
                    TrackingSessionEventKind.MapChanged),
                new TrackingSessionEvent(
                    3,
                    startedAt.AddSeconds(15),
                    TrackingSessionEventKind.ValueGained,
                    TrackingSessionValueKind.Fame,
                    25)),
            startedAt.AddSeconds(20));

        current.StartedAt.Should().Be(mapChangedAt);
        current.Fame.Total.Should().Be(25);
        current.Fame.PerHour.Should().Be(18_000);
    }

    [Test]
    public void Apply_AfterTransitionEventExpires_UsesHelperBaseline()
    {
        var startedAt = At(second: 0);
        var transitionAt = startedAt.AddMinutes(10);
        var observedAt = startedAt.AddHours(2);
        var zone = new TrackingZoneIdentity("T5_FOREST_RED", "1001");
        var baseline = Snapshot(transitionAt, startedAt, fame: 100).Session;
        var snapshot = Snapshot(observedAt, startedAt, fame: 150) with
        {
            CurrentZone = zone,
            LatestSessionEventSequence = 2,
            LatestZoneTransition = new TrackingZoneTransition(
                2,
                transitionAt,
                zone,
                baseline),
            SessionEvents = []
        };
        var service = new DashboardSessionService(startedAt)
        {
            ResetOnMapChange = true
        };

        var current = service.Apply(snapshot, observedAt);

        current.StartedAt.Should().Be(transitionAt);
        current.Elapsed.Should().Be(observedAt - transitionAt);
        current.CurrentZone.Should().Be(zone);
        current.Fame.Total.Should().Be(50);
        current.Fame.PerHour.Should().Be(0);
    }

    [Test]
    public void Apply_WithSequenceGapAndNewTransition_UsesHelperBaseline()
    {
        var startedAt = At(second: 0);
        var transitionAt = startedAt.AddSeconds(10);
        var zone = new TrackingZoneIdentity("T6_STEPPE_RED", "2001");
        var service = new DashboardSessionService(startedAt)
        {
            ResetOnMapChange = true
        };
        service.Apply(
            TimestampedSnapshot(
                startedAt,
                startedAt,
                fame: 100,
                latestSequence: 1,
                ValueEvent(1, startedAt, TrackingSessionValueKind.Fame, 100)),
            startedAt);
        var baseline = Snapshot(transitionAt, startedAt, fame: 100).Session;
        var afterTransition = Snapshot(
            startedAt.AddSeconds(20),
            startedAt,
            fame: 150) with
        {
            CurrentZone = zone,
            LatestSessionEventSequence = 3,
            LatestZoneTransition = new TrackingZoneTransition(
                2,
                transitionAt,
                zone,
                baseline),
            SessionEvents =
            [
                ValueEvent(
                    3,
                    startedAt.AddSeconds(15),
                    TrackingSessionValueKind.Fame,
                    50)
            ]
        };

        var current = service.Apply(afterTransition, startedAt.AddSeconds(20));

        current.StartedAt.Should().Be(transitionAt);
        current.CurrentZone.Should().Be(zone);
        current.Fame.Total.Should().Be(50);
        current.Fame.PerHour.Should().Be(36_000);
    }

    private static TrackingPacketSnapshot Snapshot(
        DateTimeOffset createdAt,
        DateTimeOffset captureStartedAt,
        double fame = 0,
        double silver = 0,
        double reSpec = 0,
        double might = 0,
        double favor = 0,
        double paidSilverForReSpec = 0)
    {
        var empty = new TrackingPacketAccumulator().CreateSnapshot(createdAt);
        return empty with
        {
            CaptureStartedAt = captureStartedAt,
            SessionEvents = [],
            LatestSessionEventSequence = null,
            Session = empty.Session with
            {
                FameGained = fame,
                SilverGained = silver,
                ReSpecGained = reSpec,
                MightGained = might,
                FavorGained = favor,
                PaidSilverForReSpec = paidSilverForReSpec
            }
        };
    }

    private static TrackingPacketSnapshot TimestampedSnapshot(
        DateTimeOffset createdAt,
        DateTimeOffset captureStartedAt,
        double fame,
        long latestSequence,
        params TrackingSessionEvent[] sessionEvents)
    {
        return Snapshot(createdAt, captureStartedAt, fame) with
        {
            SessionEvents = sessionEvents,
            LatestSessionEventSequence = latestSequence
        };
    }

    private static TrackingSessionEvent ValueEvent(
        long sequence,
        DateTimeOffset observedAt,
        TrackingSessionValueKind kind,
        double value)
    {
        return new TrackingSessionEvent(
            sequence,
            observedAt,
            TrackingSessionEventKind.ValueGained,
            kind,
            value);
    }

    private static DateTimeOffset At(int second)
    {
        return new DateTimeOffset(2026, 7, 29, 12, 0, second, TimeSpan.Zero);
    }
}
