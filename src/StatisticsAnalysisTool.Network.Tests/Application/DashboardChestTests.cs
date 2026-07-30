using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class DashboardChestTests
{
    [TestCase("KEEPER_SOLO_BOOKCHEST_STANDARD", DashboardChestRarity.Common)]
    [TestCase("TREASURE_SOLO_UNCOMMON", DashboardChestRarity.Uncommon)]
    [TestCase("KEEPER_SOLO_CHEST_RARE", DashboardChestRarity.Rare)]
    [TestCase("STATIC_UNDEAD_BOSS", DashboardChestRarity.Legendary)]
    public void Classifier_MatchesWindowsRarityRules(
        string uniqueName,
        DashboardChestRarity expected)
    {
        DashboardChestClassifier.GetRarity(uniqueName).Should().Be(expected);
    }

    [TestCase("KEEPER_SOLO_BOOKCHEST_STANDARD", DashboardChestType.RandomSoloDungeon)]
    [TestCase("KEEPER_VETERAN_CHEST_STANDARD", DashboardChestType.RandomGroupDungeon)]
    [TestCase("TREASURE_SOLO_UNCOMMON", DashboardChestType.OpenWorld)]
    [TestCase("CHEST_AVALON_STANDARD", DashboardChestType.Avalon)]
    [TestCase("CHEST_HELL_STANDARD", DashboardChestType.HellGate)]
    [TestCase("CHEST_CORRUPTED_STANDARD", DashboardChestType.Corrupted)]
    [TestCase("CHEST_MISTS_STANDARD", DashboardChestType.Mist)]
    public void Classifier_MatchesWindowsTypeRules(
        string uniqueName,
        DashboardChestType expected)
    {
        DashboardChestClassifier.GetType(uniqueName).Should().Be(expected);
    }

    [Test]
    public void Apply_PersistsOnceAndCountsOnlyCurrentPlayerWithinStrictWindows()
    {
        var directory = CreateTestDirectory();
        try
        {
            var now = new DateTimeOffset(2026, 7, 29, 12, 0, 0, TimeSpan.Zero);
            var captureStartedAt = now.AddHours(-1);
            var playerGuid = Guid.NewGuid();
            var otherGuid = Guid.NewGuid();
            var store = new DashboardChestStore(
                Path.Combine(directory, "treasure-stats.json"));
            var service = new DashboardChestService(store);
            var events = new[]
            {
                Opened(1, now.AddDays(-1), playerGuid),
                Opened(2, now.AddDays(-7), playerGuid),
                Opened(3, now.AddDays(-29), playerGuid),
                Opened(4, now.AddDays(-364), playerGuid),
                Opened(5, now.AddDays(-1), otherGuid)
            };
            var snapshot = CreateSnapshot(
                captureStartedAt,
                playerGuid,
                events);

            var first = service.Apply(snapshot, now);
            var repeated = service.Apply(snapshot, now);
            var restarted = new DashboardChestService(store)
                .Apply(snapshot, now);
            var common = first
                .Get(DashboardChestType.RandomSoloDungeon)
                .Get(DashboardChestRarity.Common);

            common.Should().Be(new DashboardChestPeriodCounts(1, 3, 4));
            repeated.Should().BeEquivalentTo(first);
            restarted.Should().BeEquivalentTo(first);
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

    private static TrackingChestOpenedEvent Opened(
        long sequence,
        DateTimeOffset openedAt,
        Guid openedBy)
    {
        return new TrackingChestOpenedEvent(
            sequence,
            openedAt,
            checked((int) sequence),
            "KEEPER_SOLO_BOOKCHEST_STANDARD",
            new[] { openedBy });
    }

    private static TrackingPacketSnapshot CreateSnapshot(
        DateTimeOffset captureStartedAt,
        Guid characterGuid,
        IReadOnlyList<TrackingChestOpenedEvent> events)
    {
        return new TrackingPacketSnapshot(
            DateTimeOffset.UtcNow,
            0,
            0,
            0,
            [],
            [],
            [],
            [],
            [])
        {
            CaptureStartedAt = captureStartedAt,
            CurrentPlayer = new TrackingPlayerIdentity(
                "PlayerOne",
                AlbionServerLocation.Europe)
            {
                CharacterGuid = characterGuid
            },
            ChestEvents = events,
            LatestChestEventSequence = events.Count == 0
                ? null
                : events.Max(x => x.Sequence)
        };
    }

    private static string CreateTestDirectory()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            $"statistics-analysis-tool-chests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        return directory;
    }
}
