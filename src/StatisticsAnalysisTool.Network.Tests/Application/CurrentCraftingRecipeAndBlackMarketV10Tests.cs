using System.Text.Json;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Crafting;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using WpfBlackMarketHistoryEntry = StatisticsAnalysisTool.Crafting.BlackMarketHistoryEntry;
using WpfBlackMarketHistoryPoint = StatisticsAnalysisTool.Crafting.BlackMarketHistoryPoint;
using WpfCraftingHideoutBonusOption = StatisticsAnalysisTool.Crafting.CraftingHideoutBonusOption;
using WpfCraftingJournalFame = StatisticsAnalysisTool.Enumerations.CraftingJournalFame;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class CurrentCraftingRecipeAndBlackMarketV10Tests
{
    [Test]
    public void WpfOracle_JournalFame_HideoutOption_AndBlackMarketJsonWire_MatchExactly()
    {
        CurrentCraftingRecipeResolver.GetMaxJournalFame(2).Should().Be((decimal)WpfCraftingJournalFame.T2);
        CurrentCraftingRecipeResolver.GetMaxJournalFame(3).Should().Be((decimal)WpfCraftingJournalFame.T3);
        CurrentCraftingRecipeResolver.GetMaxJournalFame(4).Should().Be((decimal)WpfCraftingJournalFame.T4);
        CurrentCraftingRecipeResolver.GetMaxJournalFame(5).Should().Be((decimal)WpfCraftingJournalFame.T5);
        CurrentCraftingRecipeResolver.GetMaxJournalFame(6).Should().Be((decimal)WpfCraftingJournalFame.T6);
        CurrentCraftingRecipeResolver.GetMaxJournalFame(7).Should().Be((decimal)WpfCraftingJournalFame.T7);
        CurrentCraftingRecipeResolver.GetMaxJournalFame(8).Should().Be((decimal)WpfCraftingJournalFame.T8);
        CurrentCraftingRecipeResolver.GetMaxJournalFame(9).Should().Be(0m);

        var wpfHideout = new WpfCraftingHideoutBonusOption
        {
            Name = "Level 5",
            Level = 5,
            GeneralistBonusPercent = 10m,
            SpecialistBonusPercent = 25m
        };
        var portableLevel = new HideoutPowerLevel("5", "0.10", "0.25");
        var specialistLocation = new CraftingLocationResult("4001", "Astolat", "OPENPVP_BLACK_4", 0m, 15m);
        var generalistLocation = new CraftingLocationResult("4002", "Sunfang", "OPENPVP_BLACK_4", 0m, 0m);

        CurrentCraftingRules.ComputeEffectiveCraftingBonusPercent(specialistLocation, 0m, portableLevel)
            .Should().Be(specialistLocation.TotalProductionBonusPercent + wpfHideout.GetBonusPercent(includeSpecialistBonus: true));
        CurrentCraftingRules.ComputeEffectiveCraftingBonusPercent(generalistLocation, 0m, portableLevel)
            .Should().Be(generalistLocation.TotalProductionBonusPercent + wpfHideout.GetBonusPercent(includeSpecialistBonus: false));

        var observed = new DateTime(2026, 11, 25, 12, 0, 0, DateTimeKind.Utc);
        var wpfEntry = new WpfBlackMarketHistoryEntry
        {
            ItemUniqueName = "T8_MAIN_AXE@1",
            ItemIndex = 1234,
            Tier = 8,
            EnchantmentLevel = 1,
            QualityLevel = 3,
            CurrentBuyPrice = 420_000,
            CurrentBuyPriceDateUtc = observed,
            LastUpdatedUtc = observed,
            Points =
            [
                new WpfBlackMarketHistoryPoint
                {
                    Date = observed.Date,
                    ItemCount = 7,
                    AveragePrice = 415_000,
                    IsEstimatedPrice = false,
                    LastUpdatedUtc = observed
                }
            ]
        };

        var json = JsonSerializer.Serialize(wpfEntry);
        var portable = JsonSerializer.Deserialize<CurrentBlackMarketHistoryEntry>(json);
        portable.Should().NotBeNull();
        portable!.ItemUniqueName.Should().Be(wpfEntry.ItemUniqueName);
        portable.ItemIndex.Should().Be(wpfEntry.ItemIndex);
        portable.Tier.Should().Be(wpfEntry.Tier);
        portable.EnchantmentLevel.Should().Be(wpfEntry.EnchantmentLevel);
        portable.QualityLevel.Should().Be(wpfEntry.QualityLevel);
        portable.CurrentBuyPrice.Should().Be(wpfEntry.CurrentBuyPrice);
        portable.LatestAveragePrice.Should().Be(wpfEntry.LatestAveragePrice);
        portable.Points.Should().HaveCount(1);
        portable.Points[0].ItemCount.Should().Be(7);

        var roundTrippedWpf = JsonSerializer.Deserialize<WpfBlackMarketHistoryEntry>(JsonSerializer.Serialize(portable));
        roundTrippedWpf.Should().NotBeNull();
        roundTrippedWpf!.CurrentBuyPrice.Should().Be(420_000);
        roundTrippedWpf.Points.Should().ContainSingle(p => p.AveragePrice == 415_000 && p.ItemCount == 7);
    }

    [Test]
    public void CraftingRecipeResolver_ResolvesEnchantedRecipes_ReturnPolicies_ResourceKinds_AndJournals()
    {
        var items = new Dictionary<string, CurrentCraftingItemMetadata>(StringComparer.Ordinal)
        {
            ["T8_METALBAR_LEVEL2@2"] = new("T8_METALBAR_LEVEL2@2", 8, 2, ItemCatalogType.Simple, Weight: 2.0),
            ["T8_PLANKS_LEVEL2@2"] = new("T8_PLANKS_LEVEL2@2", 8, 2, ItemCatalogType.Simple, Weight: 1.5),
            ["T8_ARTEFACT_MAIN_AXE_KEEPER"] = new("T8_ARTEFACT_MAIN_AXE_KEEPER", 8, 0, ItemCatalogType.Simple, Weight: 0.5),
            ["T8_ESSENCE_POTION"] = new("T8_ESSENCE_POTION", 8, 0, ItemCatalogType.Simple, ResourceType: "ESSENCE", Weight: 0.2),
            ["T8_JOURNAL_WARRIOR_EMPTY"] = new("T8_JOURNAL_WARRIOR_EMPTY", 8, 0, ItemCatalogType.Journal, Weight: 0.1),
            ["T8_JOURNAL_WARRIOR"] = new("T8_JOURNAL_WARRIOR", 8, 0, ItemCatalogType.Journal, Weight: 0.3)
        };

        var craftedAxe = new CurrentCraftingItemMetadata(
            UniqueName: "T8_MAIN_AXE_KEEPER@2",
            Tier: 8,
            EnchantmentLevel: 2,
            ItemType: ItemCatalogType.Weapon,
            CraftingCategory: "axe",
            CraftingRequirements:
            [
                new CurrentCraftingRequirements("1", [new CurrentCraftResourceRequirement("T8_METALBAR", 16)])
            ],
            Enchantments:
            [
                new CurrentCraftingEnchantmentRequirements(
                    2,
                    [
                        new CurrentCraftingRequirements(
                            "2",
                            [
                                new CurrentCraftResourceRequirement("T8_METALBAR", 12, EnchantmentLevel: "2"),
                                new CurrentCraftResourceRequirement("T8_METALBAR", 4, EnchantmentLevel: "2"),
                                new CurrentCraftResourceRequirement("T8_PLANKS", 8, EnchantmentLevel: "2", MaxReturnAmount: "3"),
                                new CurrentCraftResourceRequirement("T8_ARTEFACT_MAIN_AXE_KEEPER", 1, MaxReturnAmount: "0"),
                                new CurrentCraftResourceRequirement("T8_ESSENCE_POTION", 2, MaxReturnAmount: "0")
                            ])
                    ])
            ]);

        var resolver = new CurrentCraftingRecipeResolver();
        resolver.IsCraftable(craftedAxe).Should().BeTrue();
        resolver.GetAmountCrafted(craftedAxe).Should().Be(2);

        var resources = resolver.GetResources(craftedAxe, name => items.GetValueOrDefault(name));
        resources.Should().HaveCount(4);

        var metal = resources.Single(x => x.UniqueName == "T8_METALBAR_LEVEL2@2");
        metal.QuantityPerRun.Should().Be(16);
        metal.IsReturnable.Should().BeTrue();
        metal.MaxReturnQuantityPerRun.Should().BeNull();
        metal.ResourceKind.Should().Be(CurrentCraftingResourceKind.Standard);

        var planks = resources.Single(x => x.UniqueName == "T8_PLANKS_LEVEL2@2");
        planks.QuantityPerRun.Should().Be(8);
        planks.IsReturnable.Should().BeTrue();
        planks.MaxReturnQuantityPerRun.Should().Be(3m);

        var artefact = resources.Single(x => x.UniqueName == "T8_ARTEFACT_MAIN_AXE_KEEPER");
        artefact.IsReturnable.Should().BeFalse();
        artefact.ResourceKind.Should().Be(CurrentCraftingResourceKind.Artefact);

        var essence = resources.Single(x => x.UniqueName == "T8_ESSENCE_POTION");
        essence.ResourceKind.Should().Be(CurrentCraftingResourceKind.Essence);

        CurrentCraftingRecipeResolver.GetResourceKind(new("T6_TOKEN_FAVOR_1", 6, 0, ItemCatalogType.Simple))
            .Should().Be(CurrentCraftingResourceKind.Favor);
        CurrentCraftingRecipeResolver.GetResourceKind(new("T6_ALCHEMY_EXTRACT", 6, 0, ItemCatalogType.Simple))
            .Should().Be(CurrentCraftingResourceKind.Alchemy);
        CurrentCraftingRecipeResolver.GetResourceKind(new("QUESTITEM_TOKEN_AVALON", 4, 0, ItemCatalogType.Simple))
            .Should().Be(CurrentCraftingResourceKind.AvalonianEnergy);
        CurrentCraftingRecipeResolver.GetResourceKind(new("T4_SKILLBOOK_STANDARD", 4, 0, ItemCatalogType.Simple))
            .Should().Be(CurrentCraftingResourceKind.TomeOfInsight);

        var journal = resolver.GetJournal(craftedAxe, name => items.GetValueOrDefault(name));
        journal.Should().NotBeNull();
        journal!.EmptyJournalUniqueName.Should().Be("T8_JOURNAL_WARRIOR_EMPTY");
        journal.FullJournalUniqueName.Should().Be("T8_JOURNAL_WARRIOR_FULL");
        journal.MaxFamePerJournal.Should().Be(58590m);
        journal.UnitWeight.Should().Be(0.3); // uses general journal weight
        // Materials excluding _ARTEFACT_ = 12 + 4 + 8 + 2 = 26; T8.2 base fame = 5580 per material
        journal.FamePerRun.Should().Be(26m * 5580m);
    }

    [Test]
    public void BlackMarketParserAndHistoryService_MergeWindow_PreserveEstimates_AndProjectCharts()
    {
        var now = new DateTime(2026, 11, 26, 15, 0, 0, DateTimeKind.Utc);

        var req = CurrentBlackMarketAverageStatsParser.ParseRequest(new Dictionary<byte, object>
        {
            [1] = 5001,
            [2] = (byte)2,
            [3] = (byte)1, // 7-day range
            [255] = 77
        });
        req.Should().Be((77, 5001, 2, 1));

        var dayMinus2 = now.Date.AddDays(-2);
        var dayMinus1 = now.Date.AddDays(-1);
        var dayMinus10 = now.Date.AddDays(-10);

        var resp = CurrentBlackMarketAverageStatsParser.ParseResponse(
            new Dictionary<byte, object>
            {
                [255] = 77,
                [0] = new byte[] { 2, 3, 0 },
                [1] = new long[] { 200_000L * 10_000L, 600_000L * 10_000L, 0L },
                [2] = new long[] { dayMinus2.AddHours(1).Ticks, dayMinus2.AddHours(6).Ticks, dayMinus1.Ticks }
            },
            now);
        resp.RequestId.Should().Be(77);
        resp.Points.Should().HaveCount(3);
        resp.Points[0].AveragePrice.Should().Be(100_000L);
        resp.Points[1].AveragePrice.Should().Be(200_000L);
        resp.Points[2].AveragePrice.Should().Be(0L);

        var service = new CurrentBlackMarketHistoryService();

        // Seed an older point outside the 7-day window + an estimated point on dayMinus1
        service.LoadEntries(
        [
            new CurrentBlackMarketHistoryEntry
            {
                ItemUniqueName = "T6_MAIN_SWORD",
                ItemIndex = 5001,
                Tier = 6,
                EnchantmentLevel = 0,
                QualityLevel = 2,
                Points =
                [
                    new CurrentBlackMarketHistoryPoint { Date = dayMinus10, ItemCount = 4, AveragePrice = 95_000, LastUpdatedUtc = dayMinus10 },
                    new CurrentBlackMarketHistoryPoint { Date = now.Date.AddDays(-400), ItemCount = 99, AveragePrice = 50_000, LastUpdatedUtc = now.Date.AddDays(-400) }
                ]
            }
        ], now);

        service.RecordEstimatedDailyPrice("T6_MAIN_SWORD", 5001, 6, 0, 2, 145_000L * 10_000L, dayMinus1.AddHours(8), isEligible: true)
            .Should().NotBeNull();

        service.RecordCurrentBuyOrders(
            [
                new CurrentBlackMarketBuyOrderObservation("T6_MAIN_SWORD", 2, 120_000L * 10_000L),
                new CurrentBlackMarketBuyOrderObservation("T6_MAIN_SWORD", 2, 155_000L * 10_000L)
            ],
            isBlackMarketLocation: true,
            _ => (5001, 6, 0),
            now).Should().ContainSingle(x => x.CurrentBuyPrice == 155_000UL);

        service.CacheAverageStatsRequest(new CurrentBlackMarketAverageStatsRequestContext(
            77, "T6_MAIN_SWORD", 5001, 2, 1, IsBlackMarketOrUnknown: true, now))
            .Should().BeTrue();

        var updated = service.RecordAverageStatsResponse(resp.RequestId, resp.Points, _ => (6, 0), now);
        updated.Should().NotBeNull();
        updated!.Points.Should().HaveCount(3); // dayMinus10 preserved, dayMinus2 merged, dayMinus1 estimated fallback kept; -400d trimmed
        updated.Points.Single(x => x.Date == dayMinus10).ItemCount.Should().Be(4);

        var mergedDay2 = updated.Points.Single(x => x.Date == dayMinus2);
        mergedDay2.ItemCount.Should().Be(5);
        mergedDay2.AveragePrice.Should().Be(160_000L); // (2*100k + 3*200k) / 5
        mergedDay2.IsEstimatedPrice.Should().BeFalse();

        var fallbackDay1 = updated.Points.Single(x => x.Date == dayMinus1);
        fallbackDay1.AveragePrice.Should().Be(145_000L);
        fallbackDay1.IsEstimatedPrice.Should().BeTrue();

        // Estimated price must NOT overwrite a real non-estimated price on dayMinus2
        service.RecordEstimatedDailyPrice("T6_MAIN_SWORD", 5001, 6, 0, 2, 999_000L * 10_000L, dayMinus2.AddHours(12), isEligible: true)
            .Should().BeNull();

        var chart = CurrentBlackMarketHistoryService.ProjectChart(updated, selectedChartDays: 30, now);
        chart.ChartDays.Should().Be(30);
        chart.ItemCounts.Sum().Should().Be(9); // 4 + 5
        chart.AverageItemsPerDay.Should().BeApproximately(9d / 30d, 1e-9);
        chart.AveragePricePoints.Should().HaveCount(3);

        var row = new CurrentBlackMarketItemRowDescriptor(
            "T6_MAIN_SWORD", "Master's Broadsword", "melee", "sword", "", "", 6, 0, 2);
        CurrentBlackMarketHistoryService.MatchesFilter(row, new CurrentBlackMarketFilterCriteria(
            SearchText: "broadsword", ShopCategory: "melee", Tier: 6, EnchantmentLevel: 0, QualityLevel: 2))
            .Should().BeTrue();
        CurrentBlackMarketHistoryService.MatchesFilter(row, new CurrentBlackMarketFilterCriteria(QualityLevel: 5))
            .Should().BeFalse();
    }

    [Test]
    public async Task BlackMarketStoreAndHost_FilterEligible_PersistAtomically_AndIntegrateWithGlobalSave()
    {
        var root = Path.Combine(Path.GetTempPath(), "sat-bm-v10-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            var filePath = Path.Combine(root, CurrentBlackMarketHistoryStore.DefaultFileName);
            var now = new DateTime(2026, 11, 26, 15, 0, 0, DateTimeKind.Utc);

            var service = new CurrentBlackMarketHistoryService();
            service.RecordCurrentBuyOrders(
                [
                    new CurrentBlackMarketBuyOrderObservation("T8_MAIN_AXE", 1, 300_000L * 10_000L),
                    new CurrentBlackMarketBuyOrderObservation("T4_CARROT", 1, 500L * 10_000L)
                ],
                isBlackMarketLocation: true,
                name => name == "T8_MAIN_AXE" ? (100, 8, 0) : (200, 4, 0),
                now);

            var store = new CurrentBlackMarketHistoryStore(filePath);
            var host = new CurrentBlackMarketHistorySessionHost(
                store,
                service,
                isItemEligible: name => name == "T8_MAIN_AXE");

            var participant = SessionGlobalSaveParticipants.BlackMarket(host);
            await participant.Save(now, CancellationToken.None);

            File.Exists(filePath).Should().BeTrue();
            if (OperatingSystem.IsLinux())
            {
                File.GetUnixFileMode(filePath).Should().Be(UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            var reloadedService = new CurrentBlackMarketHistoryService();
            var reloadedHost = new CurrentBlackMarketHistorySessionHost(
                store,
                reloadedService,
                isItemEligible: _ => true);
            await reloadedHost.LoadAsync(now);

            reloadedService.GetEntry("T8_MAIN_AXE", 1, now)!.CurrentBuyPrice.Should().Be(300_000UL);
            reloadedService.GetEntry("T4_CARROT", 1, now).Should().BeNull(); // filtered out as ineligible

            await participant.Quiesce(CancellationToken.None);
            await participant.Stop(now.AddMinutes(1), CancellationToken.None);
            (await host.SaveAsync(now.AddMinutes(2))).Should().BeFalse(); // stopped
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
