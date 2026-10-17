using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.LinuxDesktop.Services;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.LinuxDesktop;

[TestFixture]
public class LinuxDesktopPathsTests
{
    [TestCase(AlbionServerLocation.America, "america")]
    [TestCase(AlbionServerLocation.Asia, "asia")]
    [TestCase(AlbionServerLocation.Europe, "europe")]
    public void DashboardSessions_UseIndependentServerDataDirectory(AlbionServerLocation server, string name)
    {
        var root = Path.Combine(Path.GetTempPath(), $"albion-dashboard-paths-{Guid.NewGuid():N}");
        LinuxDesktopPaths.GetDashboardSessionDirectory(root, server).Should()
            .Be(Path.Combine(root, "server-data", name, "Data"));
        Directory.Exists(root).Should().BeFalse();
    }

    [Test]
    public void ItemSearchUserState_IsScopedByAlbionServer()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            $"albion-item-state-paths-{Guid.NewGuid():N}");

        LinuxDesktopPaths.GetFavoriteItemsPath(
                directory,
                AlbionServerLocation.America)
            .Should().Be(Path.Combine(
                directory,
                "server-data",
                "america",
                "FavoriteItems.json"));
        LinuxDesktopPaths.GetActiveAlertsPath(
                directory,
                AlbionServerLocation.Asia)
            .Should().Be(Path.Combine(
                directory,
                "server-data",
                "asia",
                "ActiveAlerts.json"));
        LinuxDesktopPaths.GetFavoriteItemsPath(
                directory,
                AlbionServerLocation.Europe)
            .Should().Be(Path.Combine(
                directory,
                "server-data",
                "europe",
                "FavoriteItems.json"));
    }

    [Test]
    public void EstimatedMarketValueMigration_CopiesLegacyDataOnlyOnce()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            $"albion-server-paths-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var legacy = Path.Combine(
                directory,
                "EstimatedMarketValues.json");
            File.WriteAllText(legacy, "[{\"Name\":\"T4_WOOD\"}]");

            LinuxDesktopPaths.TryMigrateEstimatedMarketValues(
                directory,
                AlbionServerLocation.Asia);
            LinuxDesktopPaths.TryMigrateEstimatedMarketValues(
                directory,
                AlbionServerLocation.Europe);

            var asia = LinuxDesktopPaths.GetEstimatedMarketValuesPath(
                directory,
                AlbionServerLocation.Asia);
            var europe = LinuxDesktopPaths.GetEstimatedMarketValuesPath(
                directory,
                AlbionServerLocation.Europe);
            File.ReadAllText(asia).Should()
                .Be("[{\"Name\":\"T4_WOOD\"}]");
            File.Exists(europe).Should().BeFalse();
            File.ReadAllText(Path.Combine(
                    directory,
                    "EstimatedMarketValues.server-migration-v1"))
                .Should().Be(nameof(AlbionServerLocation.Asia));
            File.Exists(legacy).Should().BeTrue();
            if (OperatingSystem.IsLinux())
            {
                File.GetUnixFileMode(asia).Should().Be(
                    UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void DamageMeterSnapshots_AreScopedByAlbionServer()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            $"albion-damage-meter-paths-{Guid.NewGuid():N}");

        LinuxDesktopPaths.GetDamageMeterSnapshotsPath(
                directory,
                AlbionServerLocation.America)
            .Should().Be(Path.Combine(
                directory,
                "server-data",
                "america",
                "DamageMeterSnapshots.json"));
        LinuxDesktopPaths.GetDamageMeterSnapshotsPath(
                directory,
                AlbionServerLocation.Asia)
            .Should().Be(Path.Combine(
                directory,
                "server-data",
                "asia",
                "DamageMeterSnapshots.json"));
        LinuxDesktopPaths.GetDamageMeterSnapshotsPath(
                directory,
                AlbionServerLocation.Europe)
            .Should().Be(Path.Combine(
                directory,
                "server-data",
                "europe",
                "DamageMeterSnapshots.json"));
    }

    [Test]
    public void DungeonHistory_IsScopedByAlbionServer()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            $"albion-dungeon-paths-{Guid.NewGuid():N}");

        LinuxDesktopPaths.GetDungeonHistoryPath(
                directory,
                AlbionServerLocation.America)
            .Should().Be(Path.Combine(
                directory,
                "server-data",
                "america",
                "DungeonRuns.json"));
        LinuxDesktopPaths.GetDungeonHistoryPath(
                directory,
                AlbionServerLocation.Asia)
            .Should().Be(Path.Combine(
                directory,
                "server-data",
                "asia",
                "DungeonRuns.json"));
        LinuxDesktopPaths.GetDungeonHistoryPath(
                directory,
                AlbionServerLocation.Europe)
            .Should().Be(Path.Combine(
                directory,
                "server-data",
                "europe",
                "DungeonRuns.json"));
    }

    [Test]
    public void TradeRecords_AreScopedByAlbionServer()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            $"albion-trade-paths-{Guid.NewGuid():N}");

        LinuxDesktopPaths.GetTradeRecordsPath(
                directory,
                AlbionServerLocation.America)
            .Should().Be(Path.Combine(
                directory,
                "server-data",
                "america",
                "Trades.json"));
        LinuxDesktopPaths.GetTradeRecordsPath(
                directory,
                AlbionServerLocation.Asia)
            .Should().Be(Path.Combine(
                directory,
                "server-data",
                "asia",
                "Trades.json"));
        LinuxDesktopPaths.GetTradeRecordsPath(
                directory,
                AlbionServerLocation.Europe)
            .Should().Be(Path.Combine(
                directory,
                "server-data",
                "europe",
                "Trades.json"));
    }

    [Test]
    public void LootComparatorStates_AreScopedByAlbionServer()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            $"albion-loot-comparator-paths-{Guid.NewGuid():N}");

        LinuxDesktopPaths.GetLootComparatorStatesPath(
                directory,
                AlbionServerLocation.America)
            .Should().Be(Path.Combine(
                directory,
                "server-data",
                "america",
                "LootComparator"));
        LinuxDesktopPaths.GetLootComparatorStatesPath(
                directory,
                AlbionServerLocation.Asia)
            .Should().Be(Path.Combine(
                directory,
                "server-data",
                "asia",
                "LootComparator"));
        LinuxDesktopPaths.GetLootComparatorStatesPath(
                directory,
                AlbionServerLocation.Europe)
            .Should().Be(Path.Combine(
                directory,
                "server-data",
                "europe",
                "LootComparator"));
    }
}
