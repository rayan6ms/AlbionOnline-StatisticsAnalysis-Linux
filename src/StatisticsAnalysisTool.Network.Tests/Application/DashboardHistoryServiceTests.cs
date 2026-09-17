using System.Globalization;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class DashboardHistoryServiceTests
{
    [Test]
    public void Apply_PersistsOnceAndBuildsWindowsHourlyAndDailyBuckets()
    {
        var directory = CreateTestDirectory();
        try
        {
            var timeZone = TimeZoneInfo.CreateCustomTimeZone(
                "Dashboard history test",
                TimeSpan.FromHours(-3),
                "Dashboard history test",
                "Dashboard history test");
            var now = new DateTimeOffset(
                2026,
                7,
                29,
                15,
                30,
                0,
                TimeSpan.Zero);
            var characterGuid = Guid.NewGuid();
            var store = new DashboardStatisticsStore(
                Path.Combine(directory, "dashboard-statistics.json"));
            var repository = new DashboardStatisticsRepository(store);
            var service = new DashboardHistoryService(repository, timeZone);
            var snapshot = CreateSnapshot(
                now.AddHours(-2),
                characterGuid,
                [
                    Value(1, now.AddMinutes(-15), TrackingSessionValueKind.Fame, 100, characterGuid),
                    Value(2, now.AddHours(-1).AddMinutes(-30), TrackingSessionValueKind.Silver, 25, characterGuid),
                    Value(3, now.AddDays(-6), TrackingSessionValueKind.FactionFame, 15, characterGuid),
                    Value(4, now.AddMinutes(-10), TrackingSessionValueKind.Fame, 10, characterGuid)
                ]);

            service.Apply(snapshot, now);
            service.Apply(snapshot, now);
            var restarted = new DashboardHistoryService(store, timeZone);
            restarted.Apply(snapshot, now);

            var hourly = restarted.CreateChart(
                snapshot.CurrentPlayer,
                DashboardHistoryRange.Hours12,
                [
                    DashboardStatisticValueType.Fame,
                    DashboardStatisticValueType.Silver
                ],
                now,
                CultureInfo.InvariantCulture);
            var daily = restarted.CreateChart(
                snapshot.CurrentPlayer,
                DashboardHistoryRange.Days7,
                [DashboardStatisticValueType.FactionFame],
                now,
                CultureInfo.InvariantCulture);

            store.Load().Should().HaveCount(3);
            hourly.Labels.Should().HaveCount(12);
            hourly.Labels[^1].Should().Be("29.07 12:00");
            hourly.Series.Should().HaveCount(2);
            hourly.Series[0].Values[^1].Should().Be(110);
            hourly.Series[1].Values[^2].Should().Be(25);
            daily.Labels.Should().HaveCount(7);
            daily.Series.Single().Values[0].Should().Be(15);
            Directory.GetFiles(directory, "*.tmp").Should().BeEmpty();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void Apply_PrunesAfterNinetyDaysAndSharesRepairRepository()
    {
        var directory = CreateTestDirectory();
        try
        {
            var now = new DateTimeOffset(
                2026,
                7,
                29,
                12,
                0,
                0,
                TimeSpan.Zero);
            var characterGuid = Guid.NewGuid();
            var store = new DashboardStatisticsStore(
                Path.Combine(directory, "dashboard-statistics.json"));
            var repository = new DashboardStatisticsRepository(store);
            var repairService = new DashboardRepairCostService(
                repository,
                TimeZoneInfo.Utc);
            var historyService = new DashboardHistoryService(
                repository,
                TimeZoneInfo.Utc);
            var snapshot = CreateSnapshot(
                now.AddDays(-100),
                characterGuid,
                [
                    Value(1, now.AddDays(-91), TrackingSessionValueKind.Fame, 1, characterGuid),
                    Value(2, now, TrackingSessionValueKind.Favor, 2, characterGuid)
                ]) with
            {
                RepairCostEvents =
                [
                    new TrackingRepairCostEvent(
                        1,
                        now,
                        50,
                        characterGuid,
                        AlbionServerLocation.Europe)
                ]
            };

            repairService.Apply(snapshot, now);
            historyService.Apply(snapshot, now);
            var emptyFilterChart = historyService.CreateChart(
                snapshot.CurrentPlayer,
                DashboardHistoryRange.Days30,
                [],
                now,
                CultureInfo.InvariantCulture);

            store.Load().Should().BeEquivalentTo(
                [
                    new
                    {
                        ValueType = DashboardStatisticValueType.RepairCosts,
                        Value = 50d
                    },
                    new
                    {
                        ValueType = DashboardStatisticValueType.Favor,
                        Value = 2d
                    }
                ],
                options => options.ExcludingMissingMembers());
            emptyFilterChart.Labels.Should().HaveCount(30);
            emptyFilterChart.Series.Should().BeEmpty();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static TrackingSessionEvent Value(
        long sequence,
        DateTimeOffset observedAt,
        TrackingSessionValueKind valueKind,
        double value,
        Guid characterGuid)
    {
        return new TrackingSessionEvent(
            sequence,
            observedAt,
            TrackingSessionEventKind.ValueGained,
            valueKind,
            value)
        {
            CharacterGuid = characterGuid,
            Server = AlbionServerLocation.Europe
        };
    }

    private static TrackingPacketSnapshot CreateSnapshot(
        DateTimeOffset captureStartedAt,
        Guid characterGuid,
        IReadOnlyList<TrackingSessionEvent> events)
    {
        var snapshot = new TrackingPacketAccumulator().CreateSnapshot();
        return snapshot with
        {
            CaptureStartedAt = captureStartedAt,
            CurrentPlayer = new TrackingPlayerIdentity(
                "PlayerOne",
                AlbionServerLocation.Europe)
            {
                CharacterGuid = characterGuid
            },
            SessionEvents = events,
            LatestSessionEventSequence = events.Max(x => x.Sequence)
        };
    }

    private static string CreateTestDirectory()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            $"statistics-analysis-tool-history-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        return directory;
    }
}
