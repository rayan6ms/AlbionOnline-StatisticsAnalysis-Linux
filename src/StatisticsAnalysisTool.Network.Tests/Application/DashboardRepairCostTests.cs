using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class DashboardRepairCostTests
{
    [Test]
    public void Apply_MatchesWindowsLocalDateWindowsAndPersistsOnce()
    {
        var directory = CreateTestDirectory();
        try
        {
            var timeZone = TimeZoneInfo.CreateCustomTimeZone(
                "Dashboard repair test",
                TimeSpan.FromHours(-3),
                "Dashboard repair test",
                "Dashboard repair test");
            var now = new DateTimeOffset(2026, 7, 29, 15, 0, 0, TimeSpan.Zero);
            var localToday = new DateTimeOffset(
                2026,
                7,
                29,
                9,
                0,
                0,
                TimeSpan.FromHours(-3));
            var characterGuid = Guid.NewGuid();
            var otherGuid = Guid.NewGuid();
            var store = new DashboardStatisticsStore(
                Path.Combine(directory, "dashboard-statistics.json"));
            var service = new DashboardRepairCostService(store, timeZone);
            var snapshot = CreateSnapshot(
                now.AddHours(-1),
                characterGuid,
                [
                    Repair(1, localToday, 100.75, characterGuid),
                    Repair(2, localToday.AddDays(-6), 200, characterGuid),
                    Repair(3, localToday.AddDays(-7), 300, characterGuid),
                    Repair(4, localToday.AddDays(-29), 400, characterGuid),
                    Repair(5, localToday, 500, otherGuid)
                ]);

            var first = service.Apply(snapshot, now);
            var repeated = service.Apply(snapshot, now);
            var restarted = new DashboardRepairCostService(store, timeZone)
                .Apply(snapshot, now);

            first.Should().Be(new DashboardRepairCostSnapshot(100, 300, 1_000));
            repeated.Should().Be(first);
            restarted.Should().Be(first);
            store.Load().Should().HaveCount(5);
            Directory.GetFiles(directory, "*.tmp").Should().BeEmpty();
            if (OperatingSystem.IsLinux())
            {
                File.GetUnixFileMode(store.Path).Should().Be(
                    UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static TrackingRepairCostEvent Repair(
        long sequence,
        DateTimeOffset paidAt,
        double cost,
        Guid characterGuid)
    {
        return new TrackingRepairCostEvent(
            sequence,
            paidAt,
            cost,
            characterGuid,
            AlbionServerLocation.Europe);
    }

    private static TrackingPacketSnapshot CreateSnapshot(
        DateTimeOffset captureStartedAt,
        Guid characterGuid,
        IReadOnlyList<TrackingRepairCostEvent> events)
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
            RepairCostEvents = events,
            LatestRepairCostEventSequence = events.Max(x => x.Sequence)
        };
    }

    private static string CreateTestDirectory()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            $"statistics-analysis-tool-repair-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        return directory;
    }
}
