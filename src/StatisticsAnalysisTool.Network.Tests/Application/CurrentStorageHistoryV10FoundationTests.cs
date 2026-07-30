using System.Text.Json;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Dungeons;
using StatisticsAnalysisTool.ApplicationCore.StorageHistory;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using WpfCluster = StatisticsAnalysisTool.Cluster;
using WpfStorage = StatisticsAnalysisTool.StorageHistory;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class CurrentStorageHistoryV10FoundationTests
{
    [Test]
    public void VaultDtos_WireFormat_InteroperateWithWpfModelsAndShortItemKeys()
    {
        var containerGuid = Guid.NewGuid();
        var updatedAt = new DateTime(2026, 11, 26, 13, 0, 0, DateTimeKind.Utc);
        var wpfVault = new WpfStorage.VaultDto
        {
            Location = "Bridgewatch",
            MainLocationIndex = "2004",
            MapType = WpfCluster.MapType.Hideout,
            VaultContainer =
            [
                new WpfStorage.VaultContainerDto
                {
                    Guid = containerGuid,
                    Name = "Loot Tab",
                    Icon = "CHEST",
                    LastUpdate = updatedAt,
                    Items =
                    [
                        new WpfStorage.ContainerItemDto { ItemIndex = 4201, Quantity = 3 },
                        new WpfStorage.ContainerItemDto { ItemIndex = 0, Quantity = 0 }
                    ]
                }
            ]
        };

        var json = JsonSerializer.Serialize(wpfVault);
        json.Should().Contain("\"I\":4201").And.Contain("\"Q\":3");

        var portable = JsonSerializer.Deserialize<CurrentVaultDto>(json);
        portable.Should().NotBeNull();
        portable!.Location.Should().Be("Bridgewatch");
        portable.MapType.Should().Be(CurrentDungeonMapType.Hideout);
        portable.VaultContainer.Should().ContainSingle();
        portable.VaultContainer[0].Guid.Should().Be(containerGuid);
        portable.VaultContainer[0].Items.Should().HaveCount(2);
        portable.VaultContainer[0].Items[0].ItemIndex.Should().Be(4201);
        portable.VaultContainer[0].Items[0].Quantity.Should().Be(3);

        var roundTrippedWpf = JsonSerializer.Deserialize<WpfStorage.VaultDto>(
            JsonSerializer.Serialize(portable));
        roundTrippedWpf.Should().NotBeNull();
        roundTrippedWpf!.VaultContainer[0].Items[0].ItemIndex.Should().Be(4201);
    }

    [Test]
    public void VaultInfoParser_ParsesByteAndObjectGuids_Strings_Ints_AndLocationTails()
    {
        var g1 = Guid.NewGuid();
        var g2 = Guid.NewGuid();
        var combined = new byte[32];
        g1.ToByteArray().CopyTo(combined, 0);
        g2.ToByteArray().CopyTo(combined, 16);

        var bank = CurrentVaultInfoParser.ParseBankVaultInfo(new Dictionary<byte, object>
        {
            [0] = 9001L,
            [1] = "BANK@1@2@3@4",
            [2] = combined,
            [3] = new[] { "@BUILDINGS_T1_BANK", "Crafting" },
            [4] = new object[] { "ICON_A", "ICON_B" },
            [5] = new[] { 1, 2 }
        });

        bank.ObjectId.Should().Be(9001L);
        bank.IsGuildVault.Should().BeFalse();
        bank.VaultGuidList.Should().Equal(g1, g2);
        bank.VaultNames.Should().Equal("@BUILDINGS_T1_BANK", "Crafting");
        bank.IconTags.Should().Equal("ICON_A", "ICON_B");
        bank.VaultColors.Should().Equal(1, 2);

        var guild = CurrentVaultInfoParser.ParseGuildVaultInfo(new Dictionary<byte, object>
        {
            [0] = 9002,
            [1] = "GUILD@1@2@3@4",
            [2] = new object[] { g1.ToByteArray(), g2.ToString() },
            [3] = "Guild Tab 1",
            [4] = new[] { "GUILD_ICON" }
        });

        guild.IsGuildVault.Should().BeTrue();
        guild.VaultGuidList.Should().Equal(g1, g2);
        guild.VaultNames.Should().Equal("Guild Tab 1");

        CurrentVaultInfoParser.CompareLocationGuidStringTails("BANK@1@2@3@4", "GUILD@1@2@3@4")
            .Should().BeTrue();
        CurrentVaultInfoParser.CompareLocationGuidStringTails("BANK@1@2@3@4", "GUILD@1@2@3@5")
            .Should().BeFalse();
    }

    [Test]
    public void StorageHistoryService_MergesBankAndGuild_CalculatesRepairAndTotals_AndSearches()
    {
        var service = new CurrentStorageHistoryService();
        var bankGuid = Guid.NewGuid();
        var guildGuid = Guid.NewGuid();
        var untouchedGuid = Guid.NewGuid();
        var now = new DateTime(2026, 11, 26, 14, 0, 0, DateTimeKind.Utc);

        service.SetOrAddCurrentVault(
            new CurrentVaultInfoEvent(
                100, "BANK@A@B@C@D", [bankGuid, untouchedGuid],
                ["@BUILDINGS_T1_BANK", "Empty Tab"], ["I1", "I2"], [1, 2], IsGuildVault: false),
            uniqueClusterName: "Lymhurst",
            mainLocationIndex: "1002",
            mapType: CurrentDungeonMapType.Unknown);

        // Same tail -> merges guild vault into active internal vault
        service.SetOrAddCurrentVault(
            new CurrentVaultInfoEvent(
                101, "GUILD@A@B@C@D", [guildGuid],
                ["Officer Chest"], ["IG"], [], IsGuildVault: true),
            uniqueClusterName: "Lymhurst",
            mainLocationIndex: "1002",
            mapType: CurrentDungeonMapType.Unknown);

        // Item 1: 50% durability lost -> repair cost = ceiling(1000 / 6.0606 * 50) = ceiling(8250.008...) = 8251 * 2 = 16502
        service.AddDiscoveredItem(new CurrentDiscoveredVaultItem(1, ItemIndex: 10, Quantity: 2, CurrentDurabilityIntegerValue: 50));
        // Item 2: undamaged -> 0 repair cost
        service.AddDiscoveredItem(new CurrentDiscoveredVaultItem(2, ItemIndex: 20, Quantity: 5, CurrentDurabilityIntegerValue: 100));

        CurrentVaultItemMetadata? Meta(int idx) => idx switch
        {
            10 => new("Elder's Battleaxe", Tier: 8, Level: 2, ItemValue: 1_000, FullDurability: 100, Weight: 3.5, EstimatedMarketValue: 250_000),
            20 => new("Bloodoak Planks", Tier: 6, Level: 1, ItemValue: 100, FullDurability: 100, Weight: 1.0, EstimatedMarketValue: 2_000),
            _ => null
        };

        service.AddContainer(
            new CurrentItemContainerSnapshot(bankGuid, now, [1, 999]), // slot 999 missing -> empty (0,0)
            resolveItemMetadata: Meta);
        service.AddContainer(
            new CurrentItemContainerSnapshot(guildGuid, now.AddMinutes(1), [2]),
            resolveItemMetadata: Meta);

        service.Vaults.Should().ContainSingle(x => x.Location == "Lymhurst");
        var displayContainers = service.GetDisplayContainers("Lymhurst");
        // Untouched tab (LastUpdate == default) excluded; remaining sorted alphabetically: Bank, Officer Chest
        displayContainers.Select(x => x.Name).Should().Equal("Bank", "Officer Chest");
        displayContainers[0].Items.Should().HaveCount(2);
        displayContainers[0].Items[1].ItemIndex.Should().Be(0);
        displayContainers[0].RepairCosts.Should().Be(16_502d);

        var (containerValue, vaultValue, containerWeight) = service.ComputeTotals("Lymhurst", bankGuid, Meta);
        containerValue.Should().Be(500_000d);
        vaultValue.Should().Be(510_000d);
        containerWeight.Should().Be(7.0d);

        // Search: < 2 chars returns all positive-quantity items; >= 2 chars filters by tier.level / name / location
        service.Search("a", Meta, _ => "Lymhurst City").Should().HaveCount(2);
        service.Search("T8.2", Meta, _ => "Lymhurst City")
            .Should().ContainSingle(x => x.ItemIndex == 10 && x.VaultContainerName == "Bank");
        service.Search("plank", Meta, _ => "Lymhurst City")
            .Should().ContainSingle(x => x.ItemIndex == 20 && x.VaultContainerName == "Officer Chest");

        service.RemoveVault("Lymhurst").Should().BeTrue();
        service.Vaults.Should().BeEmpty();
    }

    [Test]
    public async Task StorageHistoryStoreAndHost_PersistAtomically_Quiesce_AndIntegrateWithGlobalSave()
    {
        var root = Path.Combine(Path.GetTempPath(), "sat-storage-v10-" + Guid.NewGuid().ToString("N"));
        try
        {
            var filePath = Path.Combine(root, CurrentStorageHistoryStore.DefaultFileName);
            var host = new CurrentStorageHistorySessionHost(new CurrentStorageHistoryStore(filePath));
            var containerGuid = Guid.NewGuid();
            var now = new DateTime(2026, 11, 26, 15, 0, 0, DateTimeKind.Utc);

            await host.LoadAsync();
            await host.SetCurrentVaultAsync(
                new CurrentVaultInfoEvent(1, "BANK@1@2@3@4", [containerGuid], ["Main"], ["I"], [0], false),
                "Caerleon",
                "3005",
                CurrentDungeonMapType.Unknown);
            await host.AddDiscoveredItemAsync(new CurrentDiscoveredVaultItem(55, 777, 4));
            await host.AddContainerAsync(new CurrentItemContainerSnapshot(containerGuid, now, [55]));

            var participant = SessionGlobalSaveParticipants.StorageHistory(host);
            await participant.Save(now, CancellationToken.None);

            File.Exists(filePath).Should().BeTrue();
            if (OperatingSystem.IsLinux())
            {
                File.GetUnixFileMode(filePath).Should().Be(UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            await participant.Quiesce(CancellationToken.None);
            (await host.RemoveVaultAsync("Caerleon")).Should().BeFalse(); // blocked after quiesce
            await participant.Stop(now.AddMinutes(1), CancellationToken.None);

            var reloadedHost = new CurrentStorageHistorySessionHost(new CurrentStorageHistoryStore(filePath));
            var vaults = await reloadedHost.LoadAsync();
            vaults.Should().ContainSingle(x => x.Location == "Caerleon");
            vaults[0].Containers.Should().ContainSingle(c =>
                c.Guid == containerGuid
                && c.Items.Count == 1
                && c.Items[0].ItemIndex == 777
                && c.Items[0].Quantity == 4);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }
}
