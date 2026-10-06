using System.Text.Json;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class LootComparatorStateStoreTests
{
    private const string LootHeader =
        "timestamp_utc;looted_by__alliance;looted_by__guild;"
        + "looted_by__name;item_id;item_name;quantity;"
        + "looted_from__alliance;looted_from__guild;looted_from__name;"
        + "died;died_player_guild;killed_by;killed_by_guild;"
        + "average_est_market_value;cluster";

    [Test]
    public void SaveAndList_CreateExactWindowsStateFilesWithoutBom()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var service = CreateService();
            ImportState(service, "SavedPlayer");
            var store = new LootComparatorStateStore(directory);

            var saved = store.Save(
                "  Avalonian Roads  ",
                service.Current,
                At(30));

            saved.Name.Should().Be("Avalonian Roads");
            saved.DirectoryPath.Should().StartWith(directory);
            saved.ChestLogEntryCount.Should().Be(1);
            saved.LootLogEntryCount.Should().Be(1);
            File.ReadAllText(saved.ChestLogFilePath)
                .Should().Contain("SavedPlayer").And.Contain("Fixture Sword");
            File.ReadAllText(saved.LootLogFilePath)
                .Should().Contain("T4_SWORD").And.Contain("Victim")
                .And.Contain("Fixture Cluster");
            File.ReadAllBytes(saved.ChestLogFilePath).Take(3)
                .Should().NotEqual([0xEF, 0xBB, 0xBF]);
            if (OperatingSystem.IsLinux())
            {
                File.GetUnixFileMode(saved.DirectoryPath).Should().Be(
                    UnixFileMode.UserRead
                    | UnixFileMode.UserWrite
                    | UnixFileMode.UserExecute);
                File.GetUnixFileMode(saved.ChestLogFilePath).Should().Be(
                    UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            using var metadata = JsonDocument.Parse(File.ReadAllText(
                Path.Combine(saved.DirectoryPath, "meta.json")));
            metadata.RootElement.GetProperty("Name").GetString()
                .Should().Be("Avalonian Roads");
            metadata.RootElement.GetProperty("CreatedAt").GetDateTimeOffset()
                .Should().Be(At(30));
            store.GetAll().Should().ContainSingle()
                .Which.Should().Be(saved);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ReadAndLoad_ReplaceBothLogTypesAtomically()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var source = CreateService();
            ImportState(source, "SavedPlayer");
            var store = new LootComparatorStateStore(directory);
            var saved = store.Save("Guild Chest", source.Current, At(30));
            var target = CreateService();
            ImportState(target, "OldPlayer", seconds: 40);

            var result = target.LoadState(store.Read(saved).Sources, At(50));

            result.Succeeded.Should().BeTrue();
            result.Error.Should().BeNull();
            result.Snapshot.Players.Should().ContainSingle()
                .Which.PlayerName.Should().Be("SavedPlayer");
            result.Snapshot.ChestLogEntries.Should().ContainSingle()
                .Which.PlayerName.Should().Be("SavedPlayer");
            result.Snapshot.LootLogFileCount.Should().Be(1);
            result.Snapshot.ChestLogSourceCount.Should().Be(1);
            result.Snapshot.HasCompared.Should().BeFalse();
            result.Snapshot.Players.Single().Items.Single().ClusterName
                .Should().Be("Fixture Cluster");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void CorruptLoad_KeepsExistingComparatorState()
    {
        var service = CreateService();
        ImportState(service, "ExistingPlayer");
        var before = service.Current;
        var sources = new LootComparatorStateSources(
            "Date,Player,Item,Enchantment,Quality,Amount\n"
            + "08/02/2026 12:00:15,Saved,Fixture Sword,0,1,1",
            1,
            "invalid loot log",
            1);

        var result = service.LoadState(sources, At(50));

        result.Succeeded.Should().BeFalse();
        result.Error.Should().Be(
            LootComparatorStateLoadErrorKind.InvalidLootLog);
        result.Snapshot.Should().BeSameAs(before);
        service.Current.Players.Should().ContainSingle()
            .Which.PlayerName.Should().Be("ExistingPlayer");
    }

    [Test]
    public void Store_SkipsMalformedEntriesAndRejectsOutsideDelete()
    {
        var directory = CreateTemporaryDirectory();
        var outside = CreateTemporaryDirectory();
        try
        {
            var malformed = Path.Combine(directory, "malformed");
            Directory.CreateDirectory(malformed);
            File.WriteAllText(Path.Combine(malformed, "meta.json"), "{}");
            File.WriteAllText(Path.Combine(malformed, "chest-logs.csv"), "");
            File.WriteAllText(Path.Combine(malformed, "loot-logs.csv"), "");
            var store = new LootComparatorStateStore(directory);

            store.GetAll().Should().BeEmpty();
            var external = new LootComparatorStoredState(
                "Outside",
                At(1),
                outside,
                Path.Combine(outside, "chest-logs.csv"),
                Path.Combine(outside, "loot-logs.csv"),
                1,
                0);
            var action = () => store.Delete(external);

            action.Should().Throw<InvalidOperationException>();
            Directory.Exists(outside).Should().BeTrue();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
            Directory.Delete(outside, recursive: true);
        }
    }

    private static LootComparatorService CreateService()
    {
        var service = new LootComparatorService(At(0));
        service.SetItemCatalog(Catalog, At(0));
        service.SetCulture("en-US", At(0));
        return service;
    }

    private static void ImportState(
        LootComparatorService service,
        string player,
        int seconds = 10)
    {
        service.ImportLootLogSources(
        [
            new LootComparatorTextSource(
                "loot.csv",
                LootHeader + "\n"
                + $"{At(seconds):O};Alliance;Guild;{player};T4_SWORD;"
                + "Fixture Sword;1;;Looted Guild;Victim;;;;;0;"
                + "Fixture Cluster")
        ], At(seconds));
        service.ImportChestSources(
        [
            new LootComparatorTextSource(
                "chest.csv",
                "Date,Player,Item,Enchantment,Quality,Amount\n"
                + $"08/02/2026 12:00:{seconds + 5:00},{player},"
                + "Fixture Sword,0,1,1")
        ], At(seconds + 5));
    }

    private static ItemCatalog Catalog { get; } = new(
    [
        new ItemCatalogEntry(
            1,
            "T4_SWORD",
            new Dictionary<string, string>
            {
                ["en-US"] = "Fixture Sword"
            },
            4,
            0,
            string.Empty,
            string.Empty,
            string.Empty)
        {
            ItemType = ItemCatalogType.Weapon,
            ShopCategory = "weapons",
            ShopSubCategory1 = "sword"
        }
    ]);

    private static DateTimeOffset At(int seconds) =>
        new DateTimeOffset(
            2026,
            8,
            2,
            12,
            0,
            0,
            TimeSpan.Zero).AddSeconds(seconds);

    private static string CreateTemporaryDirectory()
    {
        var path = Path.Combine(
            Path.GetTempPath(),
            $"loot-comparator-state-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }
}
