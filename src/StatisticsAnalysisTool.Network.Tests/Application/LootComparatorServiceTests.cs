using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class LootComparatorServiceTests
{
    private const string Header =
        "timestamp_utc;looted_by__alliance;looted_by__guild;"
        + "looted_by__name;item_id;item_name;quantity;"
        + "looted_from__alliance;looted_from__guild;looted_from__name";
    private const string FullHeader = Header
        + ";died;died_player_guild;killed_by;killed_by_guild;"
        + "average_est_market_value;cluster";

    [Test]
    public void LootImport_ParsesWindowsCsvAndPreservesAtomicSourceErrors()
    {
        var service = CreateService();
        var result = service.ImportLootLogSources(
        [
            Source(
                "valid.csv",
                "\uFEFF" + Header.ToUpperInvariant(),
                Row(At(10), "Alliance", "", "Alice", "1", "Sword", 1),
                $"{At(11):O};;;;;;;;;Victim",
                Row(
                    At(12),
                    "Alliance",
                    "Guild A",
                    "Alice",
                    "T4_POTION@3",
                    "Fixture; Potion",
                    2,
                    itemNameIsQuoted: true),
                Row(
                    At(13),
                    "Alliance",
                    "Guild A",
                    "Alice",
                    "MISSING@2",
                    "Grand Cape",
                    1)),
            Source(
                "invalid.csv",
                Header,
                Row(At(20), "", "Guild C", "Bob", "1", "Sword", 1),
                "not-a-valid-row")
        ], At(30));

        result.AddedItems.Should().Be(3);
        result.AddedSources.Should().Be(1);
        result.Errors.Should().ContainSingle()
            .Which.SourceName.Should().Be("invalid.csv");
        service.Current.LootLogFileCount.Should().Be(1);
        service.Current.LootLogItemCount.Should().Be(3);
        var alice = service.Current.Players.Should().ContainSingle()
            .Subject;
        alice.PlayerGuild.Should().Be("Guild A");
        alice.PlayerAlliance.Should().Be("Alliance");
        alice.Items.Select(item => item.ItemIndex).Should().Equal(1, 2, 5);
        alice.Items[1].Quantity.Should().Be(2);
        alice.Items[1].ItemType.Should().Be(LootComparatorItemType.Potion);
    }

    [Test]
    public void LootImport_DeduplicatesWithinTwoSecondsAcrossSources()
    {
        var service = CreateService();
        var first = service.ImportLootLogSources(
        [
            Source(
                "first.csv",
                Header,
                Row(At(10), "", "Guild", "Alice", "1", "Sword", 1))
        ]);
        var second = service.ImportLootLogSources(
        [
            Source(
                "duplicate.csv",
                Header,
                Row(At(12), "", "Other", "alice", "1", "Sword", 1)),
            Source(
                "new.csv",
                Header,
                Row(
                    At(13),
                    "",
                    "Other",
                    "ALICE",
                    "1",
                    "Sword",
                    1,
                    fromName: "Different source"))
        ]);

        first.AddedItems.Should().Be(1);
        second.AddedItems.Should().Be(1);
        second.AddedSources.Should().Be(1);
        service.Current.LootLogFileCount.Should().Be(2);
        service.Current.LootLogItemCount.Should().Be(2);
    }

    [Test]
    public void LootImport_NormalizesClockOffsetAndIgnoresDuplicate()
    {
        var service = CreateService();
        service.ImportLootLogSources(
        [
            Source(
                "first.csv",
                FullHeader,
                FullRow(
                    At(10),
                    "Player",
                    "T4_SWORD",
                    "Fixture Sword",
                    "Victim",
                    "Drownfield Course"))
        ]);

        var duplicate = service.ImportLootLogSources(
        [
            Source(
                "localized-clock-offset.csv",
                FullHeader,
                FullRow(
                    At(13),
                    "player",
                    "T4_SWORD",
                    "Localized Sword",
                    "victim",
                    "drownfield course"))
        ]);

        duplicate.AddedItems.Should().Be(0);
        duplicate.AddedSources.Should().Be(0);
        service.Current.LootLogItemCount.Should().Be(1);
    }

    [Test]
    public void LootImport_PreservesDifferentSourceClusterAndRawEnchantment()
    {
        var service = CreateService();
        var result = service.ImportLootLogSources(
        [
            Source(
                "base.csv",
                FullHeader,
                FullRow(
                    At(10),
                    "Player",
                    "T5_ARMOR@2",
                    "Fixture Armor",
                    "Victim",
                    "First Cluster")),
            Source(
                "source.csv",
                FullHeader,
                FullRow(
                    At(13),
                    "Player",
                    "T5_ARMOR@2",
                    "Fixture Armor",
                    "Other Victim",
                    "First Cluster")),
            Source(
                "cluster.csv",
                FullHeader,
                FullRow(
                    At(13),
                    "Player",
                    "T5_ARMOR@2",
                    "Fixture Armor",
                    "Victim",
                    "Second Cluster")),
            Source(
                "enchantment.csv",
                FullHeader,
                FullRow(
                    At(10),
                    "Player",
                    "T5_ARMOR@3",
                    "Fixture Armor",
                    "Victim",
                    "First Cluster"))
        ]);

        result.AddedItems.Should().Be(4);
        service.Current.Players.Single().Items
            .Select(item => item.ItemIdentifier)
            .Should().Contain(["T5_ARMOR@2", "T5_ARMOR@3"]);
        service.Current.Players.Single().Items
            .Select(item => item.ClusterName)
            .Should().Contain(["First Cluster", "Second Cluster"]);
    }

    [Test]
    public void LootImport_ConsumesAnExistingDuplicateOnlyOnce()
    {
        var service = CreateService();
        service.ImportLootLogSources(
        [
            Source(
                "first.csv",
                FullHeader,
                FullRow(
                    At(10),
                    "Player",
                    "T4_SWORD",
                    "Fixture Sword",
                    "Victim",
                    "Cluster"))
        ]);

        var result = service.ImportLootLogSources(
        [
            Source(
                "two-rows.csv",
                FullHeader,
                FullRow(
                    At(13),
                    "Player",
                    "T4_SWORD",
                    "Fixture Sword",
                    "Victim",
                    "Cluster"),
                FullRow(
                    At(15),
                    "Player",
                    "T4_SWORD",
                    "Fixture Sword",
                    "Victim",
                    "Cluster"))
        ]);

        result.AddedItems.Should().Be(1);
        service.Current.Players.Single().Items.Should().HaveCount(2);
        service.Current.Players.Single().Items.Max(item => item.PickupTime)
            .Should().Be(At(12));
    }

    [Test]
    public void ChestImport_ParsesWindowsFormatsQuotesAndDedupRules()
    {
        var service = CreateService();
        var result = service.ImportChestSources(
        [
            new LootComparatorTextSource(
                "english.csv",
                "Date,Player,Item,Enchantment,Quality,Amount\n"
                + "08/01/2026 12:00:00,Alice,Fixture Sword,0,1,1\n"
                + "2026-08-01 12:01:00,Bob,\"Fine, Bag\",0,2,3"),
            new LootComparatorTextSource(
                "german.tsv",
                "Datum\tSpieler\tGegenstand\tVerzauberung\tQualität\tAnzahl\n"
                + "01.08.2026 12:02:00\tCarol\tGrand Cape\t2\t3\t2"),
            new LootComparatorTextSource(
                "duplicate.csv",
                "08/01/2026 12:00:00,alice,fixture sword,0,1,1"),
            new LootComparatorTextSource(
                "zero.csv",
                "08/01/2026 12:03:00,Zero,Fixture Sword,0,1,0"),
            new LootComparatorTextSource(
                "invalid.csv",
                "08/01/2026 12:04:00,Valid,Fixture Sword,0,1,1\n"
                + "bad,row")
        ]);

        result.AddedItems.Should().Be(3);
        result.AddedSources.Should().Be(2);
        result.Errors.Should().ContainSingle()
            .Which.SourceName.Should().Be("invalid.csv");
        service.Current.ChestLogSourceCount.Should().Be(2);
        service.Current.ChestLogEntries.Should().HaveCount(3);
        service.Current.ChestLogEntries[1].LocalizedName
            .Should().Be("Fine, Bag");
    }

    [Test]
    public void Compare_ReproducesResolvedLostDonatedAndIgnoredStatuses()
    {
        var service = CreateService();
        service.ImportLootLogSources(
        [
            Source(
                "loot.csv",
                Header,
                Row(At(10), "", "Guild A", "Alice", "1", "Sword", 1),
                Row(
                    At(20),
                    "",
                    "Guild B",
                    "Bob",
                    "1",
                    "Sword",
                    1,
                    fromName: "Alice"),
                Row(At(30), "", "Guild C", "Charlie", "2", "Potion", 2),
                Row(At(35), "", "Guild D", "Dave", "1", "Sword", 1),
                Row(
                    At(36),
                    "",
                    "Guild E",
                    "Eve",
                    "1",
                    "Sword",
                    1,
                    fromName: "Dave"))
        ]);
        service.ImportChestSources(
        [
            new LootComparatorTextSource(
                "chest.csv",
                "Date,Player,Item,Enchantment,Quality,Amount\n"
                + "08/01/2026 00:00:15,Alice,Fixture Sword,0,1,1\n"
                + "08/01/2026 00:00:25,Bob,Fixture Sword,0,1,1\n"
                + "08/01/2026 00:00:05,Ghost,Grand Cape,2,1,1\n"
                + "08/01/2026 00:00:40,Donor,Fixture Potion,0,1,2\n"
                + "08/01/2026 00:00:41,Unknown,Missing,0,1,1")
        ]);

        var result = service.Compare(At(50));

        result.HasCompared.Should().BeTrue();
        Status(result, "Alice").Should().Be(LootComparatorItemStatus.Resolved);
        Status(result, "Bob").Should().Be(LootComparatorItemStatus.Resolved);
        Status(result, "Charlie").Should().Be(LootComparatorItemStatus.Unknown);
        Status(result, "Dave").Should().Be(LootComparatorItemStatus.Lost);
        Status(result, "Eve").Should().Be(LootComparatorItemStatus.Unknown);
        var ghost = result.Players.Single(player =>
            player.PlayerName == "Ghost").Items.Should().ContainSingle().Subject;
        ghost.Status.Should().Be(LootComparatorItemStatus.Ignored);
        ghost.IsFromChestLog.Should().BeTrue();
        var donor = result.Players.Single(player =>
            player.PlayerName == "Donor").Items.Should().ContainSingle().Subject;
        donor.Status.Should().Be(LootComparatorItemStatus.Donated);
        result.Players.Should().NotContain(player =>
            player.PlayerName == "Unknown");
    }

    [Test]
    public void Compare_UsesNewestStrictlyEarlierMatchingLoot()
    {
        var service = CreateService();
        service.ImportLootLogSources(
        [
            Source(
                "loot.csv",
                Header,
                Row(At(10), "", "Guild", "Alice", "1", "Sword", 1),
                Row(At(13), "", "Guild", "Alice", "1", "Sword", 1),
                Row(At(20), "", "Guild", "Bob", "1", "Sword", 1))
        ]);
        service.ImportChestSources(
        [
            new LootComparatorTextSource(
                "chest.csv",
                "08/01/2026 00:00:15,Alice,Fixture Sword,0,1,1\n"
                + "08/01/2026 00:00:20,Bob,Fixture Sword,0,1,1")
        ]);

        var result = service.Compare();

        result.Players.Single(player => player.PlayerName == "Alice").Items
            .Select(item => item.Status)
            .Should().Equal(
                LootComparatorItemStatus.Unknown,
                LootComparatorItemStatus.Resolved);
        var bob = result.Players.Single(player => player.PlayerName == "Bob");
        bob.Items.Should().HaveCount(2);
        bob.Items.Should().ContainSingle(item =>
            !item.IsFromChestLog
            && item.Status == LootComparatorItemStatus.Unknown);
        bob.Items.Should().ContainSingle(item =>
            item.IsFromChestLog
            && item.Status == LootComparatorItemStatus.Ignored);
    }

    [Test]
    public void Filters_MatchWindowsStatusTierTypeTrashAndGuildRules()
    {
        var service = CreateService();
        service.ImportLootLogSources(
        [
            Source(
                "loot.csv",
                Header,
                Row(At(10), "", "Guild A", "Alice", "1", "Sword", 1),
                Row(At(11), "", "Guild B", "Bob", "2", "Potion", 1),
                Row(At(12), "", "", "NoGuild", "3", "Trash", 1),
                Row(At(13), "", "Guild A", "Alice", "4", "Bag", 1))
        ]);
        service.ImportChestSources(
        [
            new LootComparatorTextSource(
                "chest.csv",
                "08/01/2026 00:00:15,Alice,Fixture Sword,0,1,1")
        ]);
        service.Compare();

        service.SetFilters(
            LootComparatorFilterOptions.WindowsDefaults with
            {
                ShowResolved = false,
                ShowPotion = false,
                ShowTrash = false,
                ShowTier5 = false
            });

        service.Current.VisiblePlayers.Should().BeEmpty();

        service.SetFilters(LootComparatorFilterOptions.WindowsDefaults);
        service.SetGuildSelected("Guild B", false);
        service.Current.VisiblePlayers.Select(player => player.PlayerName)
            .Should().BeEquivalentTo("Alice");
        service.SetAllGuildsSelected(true);
        service.Current.VisiblePlayers.Select(player => player.PlayerName)
            .Should().BeEquivalentTo("Alice", "Bob", "NoGuild");
    }

    [Test]
    public void ClearAndRemoveCommands_PreserveWindowsCounterBoundaries()
    {
        var service = CreateService();
        service.ImportLootLogSources(
        [
            Source(
                "loot.csv",
                Header,
                Row(At(10), "", "Guild", "Alice", "1", "Sword", 1),
                Row(At(20), "", "Guild", "Bob", "1", "Sword", 1))
        ]);
        service.ImportChestSources(
        [
            new LootComparatorTextSource(
                "chest.csv",
                "08/01/2026 00:00:15,Alice,Fixture Sword,0,1,1\n"
                + "08/01/2026 00:00:25,Bob,Fixture Sword,0,1,1")
        ]);
        service.Compare();

        service.RemovePlayer("alice");
        service.Current.Players.Should().ContainSingle()
            .Which.PlayerName.Should().Be("Bob");
        service.Current.LootLogFileCount.Should().Be(1);
        service.Current.ChestLogSourceCount.Should().Be(1);

        service.ClearChestLogs();
        Status(service.Current, "Bob")
            .Should().Be(LootComparatorItemStatus.Unknown);
        service.Current.ChestLogSourceCount.Should().Be(0);
        service.Current.ChestLogEntries.Should().BeEmpty();

        service.ImportChestText(
            "08/01/2026 00:00:30,Bob,Fixture Sword,0,1,1");
        service.ClearLootLogs();
        service.Current.Players.Should().BeEmpty();
        service.Current.LootLogFileCount.Should().Be(0);
        service.Current.ChestLogSourceCount.Should().Be(1);
        service.Current.ChestLogEntries.Should().ContainSingle();
    }

    private static LootComparatorItemStatus Status(
        LootComparatorSnapshot snapshot,
        string playerName)
    {
        return snapshot.Players.Single(player =>
            player.PlayerName == playerName).Items.Single().Status;
    }

    private static LootComparatorService CreateService()
    {
        var service = new LootComparatorService(At(0));
        service.SetItemCatalog(Catalog, At(0));
        service.SetCulture("en-US", At(0));
        return service;
    }

    private static LootComparatorTextSource Source(
        string name,
        params string[] lines)
    {
        return new LootComparatorTextSource(name, string.Join('\n', lines));
    }

    private static string Row(
        DateTimeOffset timestamp,
        string alliance,
        string guild,
        string player,
        string itemId,
        string itemName,
        int quantity,
        string fromName = "Mob",
        bool itemNameIsQuoted = false)
    {
        var exportedName = itemNameIsQuoted
            ? $"\"{itemName}\""
            : itemName;
        return $"{timestamp:O};{alliance};{guild};{player};{itemId};"
               + $"{exportedName};{quantity};;;{fromName}";
    }

    private static string FullRow(
        DateTimeOffset timestamp,
        string player,
        string itemId,
        string itemName,
        string fromName,
        string cluster) =>
        $"{timestamp:O};;;{player};{itemId};{itemName};1;;;{fromName}"
        + $";;;;;0;{cluster}";

    private static DateTimeOffset At(int seconds)
    {
        return new DateTimeOffset(2026, 8, 1, 0, 0, 0, TimeSpan.Zero)
            .AddSeconds(seconds);
    }

    private static ItemCatalog Catalog { get; } = new(
    [
        Item(1, "T4_SWORD", "Fixture Sword", 4, 0, "weapons", "sword"),
        Item(
            2,
            "T4_POTION",
            "Fixture Potion",
            4,
            0,
            "consumables",
            "potions"),
        Item(3, "T4_TRASH", "Trash", 4, 0, "other", "trash"),
        Item(4, "T5_BAG", "Fine, Bag", 5, 0, "accessoires", "bag"),
        Item(5, "T6_CAPE@2", "Grand Cape", 6, 2, "accessoires", "cape"),
        Item(6, "T5_ARMOR", "Fixture Armor", 5, 0, "armors", "cloth_armor")
    ]);

    private static ItemCatalogEntry Item(
        int index,
        string uniqueName,
        string name,
        int tier,
        int enchantment,
        string category,
        string subCategory)
    {
        return new ItemCatalogEntry(
            index,
            uniqueName,
            new Dictionary<string, string> { ["en-US"] = name },
            tier,
            enchantment,
            string.Empty,
            string.Empty,
            string.Empty)
        {
            ShopCategory = category,
            ShopSubCategory1 = subCategory
        };
    }
}
