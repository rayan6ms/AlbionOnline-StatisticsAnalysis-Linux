using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Crafting;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Items;
using StatisticsAnalysisTool.LinuxDesktop;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.LinuxDesktop;

[TestFixture]
public sealed class CraftingControlHeadlessTests
{
    [AvaloniaTest]
    public void CraftingTab_RendersItemCraftingAndBlackMarketTabsWithDefaults()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var viewModel = new MainWindowViewModel(
                CreateIsolatedFixtureArgs(directory, "crafting"));
            var window = new MainWindow { DataContext = viewModel };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            try
            {
                var tabControl = window.GetVisualDescendants()
                    .OfType<TabControl>()
                    .First(x => x.Classes.Contains("MainTabs"));
                tabControl.SelectedIndex.Should().Be(7);

                var craftingControl = window.GetVisualDescendants()
                    .OfType<CraftingControl>()
                    .Single();

                var innerTabs = craftingControl.FindControl<TabControl>("CraftingInnerTabControl");
                innerTabs.Should().NotBeNull();
                innerTabs!.ItemCount.Should().Be(3);

                craftingControl.FindControl<TextBox>("CraftingRunsTextBox")!.Text.Should().Be("1");
                craftingControl.FindControl<TextBox>("SalesTaxPercentTextBox")!.Text.Should().Be("4");
                craftingControl.FindControl<TextBox>("SetupFeePercentTextBox")!.Text.Should().Be("2.5");

                innerTabs.SelectedIndex = 1;
                Dispatcher.UIThread.RunJobs();

                craftingControl.FindControl<TextBlock>("BlackMarketItemCounterText")!.Text.Should().Be("0/0");
            }
            finally
            {
                window.Close();
                Dispatcher.UIThread.RunJobs();
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [AvaloniaTest]
    public async Task CraftingTab_CalculatesRecipeJournalBonusesPricesAndPersistsSavedCraftings()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var storePath = Path.Combine(directory, "Craftings.json");
            var fixedNow = new DateTime(2026, 11, 26, 17, 0, 0, DateTimeKind.Utc);
            var translations = DashboardTranslations.Load("en-US");

            var items = new ItemCatalog(
            [
                new ItemCatalogEntry(101, "T4_MAIN_SWORD", new Dictionary<string, string> { ["en-US"] = "Adept's Broadsword" }, 4, 0, "", "sword", "")
                {
                    ShopCategory = "melee",
                    ShopSubCategory1 = "sword",
                    SlotType = "mainhand",
                    ItemType = ItemCatalogType.Weapon
                },
                new ItemCatalogEntry(102, "T4_METALBAR", new Dictionary<string, string> { ["en-US"] = "Steel Bar" }, 4, 0, "", "ore", "")
                {
                    ShopCategory = "resources",
                    ShopSubCategory1 = "metalbar",
                    ItemType = ItemCatalogType.Simple
                },
                new ItemCatalogEntry(103, "T4_JOURNAL_WARRIOR_EMPTY", new Dictionary<string, string> { ["en-US"] = "Adept's Blacksmith's Journal (Empty)" }, 4, 0, "", "", "")
                {
                    ItemType = ItemCatalogType.Journal
                },
                new ItemCatalogEntry(104, "T4_JOURNAL_WARRIOR_FULL", new Dictionary<string, string> { ["en-US"] = "Adept's Blacksmith's Journal (Full)" }, 4, 0, "", "", "")
                {
                    ItemType = ItemCatalogType.Journal
                }
            ]);

            var worlds = new WorldCatalog(
            [
                new WorldCatalogEntry("3003", "Caerleon", "PLAYERCITY_SAFEAREA", "3003_CITY", "true", "", []),
                new WorldCatalogEntry("4201", "Sunfang Wasteland", "OPENPVP_BLACK", "4201_ST_OUT_Q6", "true", "", [])
            ]);

            var modifiers = new CraftingModifierCatalog(
            [
                new CraftingModifierLocation("3003", "ROYAL", "", "", new CraftingModifierBonus("0.18", "0"), null,
                    [new CraftingModifier("sword", "0.15")]),
                new CraftingModifierLocation("", "OUTLANDS", "STEPPE", "Q6", new CraftingModifierBonus("0.25", "0"), null,
                    [new CraftingModifier("sword", "0.10")])
            ]);

            var hideouts = new HideoutPowerLevelCatalog(
            [
                new HideoutPowerLevel("5", "0.10", "0.15")
            ]);

            var recipes = new Dictionary<string, CurrentCraftingItemMetadata>(StringComparer.OrdinalIgnoreCase)
            {
                ["T4_MAIN_SWORD"] = new CurrentCraftingItemMetadata(
                    "T4_MAIN_SWORD",
                    4,
                    0,
                    ItemCatalogType.Weapon,
                    CraftingCategory: "sword",
                    Weight: 3.5,
                    ItemValue: 100d,
                    CraftingRequirements:
                    [
                        new CurrentCraftingRequirements("1", [new CurrentCraftResourceRequirement("T4_METALBAR", 16)])
                    ]),
                ["T4_METALBAR"] = new CurrentCraftingItemMetadata("T4_METALBAR", 4, 0, ItemCatalogType.Simple, Weight: 0.5),
                ["T4_JOURNAL_WARRIOR_EMPTY"] = new CurrentCraftingItemMetadata("T4_JOURNAL_WARRIOR_EMPTY", 4, 0, ItemCatalogType.Journal, Weight: 0.1),
                ["T4_JOURNAL_WARRIOR_FULL"] = new CurrentCraftingItemMetadata("T4_JOURNAL_WARRIOR_FULL", 4, 0, ItemCatalogType.Journal, Weight: 0.1)
            };

            Task<IReadOnlyList<ItemWindowMarketPrice>> FakePriceFetcher(
                string uniqueName,
                IReadOnlyList<string> _,
                CancellationToken __)
            {
                IReadOnlyList<ItemWindowMarketPrice> result = uniqueName switch
                {
                    "T4_MAIN_SWORD" =>
                    [
                        new ItemWindowMarketPrice(uniqueName, "Caerleon", 1, 5000, fixedNow.AddMinutes(-15), 5200, fixedNow.AddMinutes(-15), 4800, fixedNow, 4900, fixedNow),
                        new ItemWindowMarketPrice(uniqueName, "Martlock", 1, 4500, fixedNow.AddMinutes(-15), 4600, fixedNow.AddMinutes(-15), 4000, fixedNow, 4100, fixedNow)
                    ],
                    "T4_METALBAR" =>
                    [
                        new ItemWindowMarketPrice(uniqueName, "Caerleon", 1, 200, fixedNow.AddMinutes(-10), 210, fixedNow, 180, fixedNow, 190, fixedNow)
                    ],
                    "T4_JOURNAL_WARRIOR_EMPTY" =>
                    [
                        new ItemWindowMarketPrice(uniqueName, "Caerleon", 1, 1000, fixedNow.AddMinutes(-10), 1000, fixedNow, 900, fixedNow, 950, fixedNow)
                    ],
                    "T4_JOURNAL_WARRIOR_FULL" =>
                    [
                        new ItemWindowMarketPrice(uniqueName, "Caerleon", 1, 3500, fixedNow.AddMinutes(-10), 3500, fixedNow, 3000, fixedNow, 3200, fixedNow)
                    ],
                    _ => []
                };
                return Task.FromResult(result);
            }

            var panel = new CraftingPanelViewModel(
                translations,
                savedCraftingStorePath: storePath,
                priceFetcher: FakePriceFetcher,
                utcNowProvider: () => fixedNow);
            panel.SetGameData(items, worlds, modifiers, hideouts, recipes);

            panel.ItemSearchText = "Broadsword";
            panel.ItemSearchResults.Should().ContainSingle(x => x.UniqueName == "T4_MAIN_SWORD");
            panel.SelectItemSearchResult(panel.ItemSearchResults[0]);

            panel.Resources.Should().ContainSingle(x => x.UniqueName == "T4_METALBAR");
            panel.HasJournal.Should().BeTrue();
            panel.CraftingLocations.Should().HaveCount(2);

            // Selecting Outlands Q6 + Hideout L5 + Daily 10% + Focus updates ReturnRatePercent via CurrentCraftingRules
            var outlands = panel.CraftingLocations.Single(x => x.ClusterId == "4201");
            panel.SelectCraftingLocation(outlands);
            panel.SelectedDailyBonus = panel.DailyBonusOptions[1]; // 10%
            panel.SelectedHideoutBonus = panel.HideoutBonusOptions.Single(x => x.Level == 5);
            panel.UsesFocus = true;
            // Base 25 + Matching 10 + Daily 10 + Hideout(10+15) = 70% bonus; +59% focus = 129% -> 129/229 = 56.33%
            panel.EffectiveCraftingBonusPercent.Should().Be(70m);
            panel.ReturnRatePercent.Should().Be(56.33m);

            panel.CraftingRuns = 10;
            panel.StationFee = 400m;
            panel.Notes = "Caerleon batch";
            await panel.LoadPricesAsync();

            panel.OutputUnitPrice.Should().Be(5000m);
            panel.Resources[0].UnitPrice.Should().Be(200m);
            panel.Journal!.EmptyJournalPrice.Should().Be(1000m);
            panel.Journal.FullJournalPrice.Should().Be(3500m);
            panel.SellPriceOptions.First(x => x.LocationParameterName == "Caerleon").PriceRankIndicator.Should().Be("<<<");
            panel.Calculation.OutputQuantity.Should().Be(10);
            panel.Calculation.Profit.Should().BeGreaterThan(0m);

            await panel.SaveCurrentAsync();
            panel.SavedCraftings.Should().ContainSingle();
            File.Exists(storePath).Should().BeTrue();

            // Reload into a fresh panel and verify persisted state + delete + new
            var reloaded = new CraftingPanelViewModel(
                translations,
                savedCraftingStorePath: storePath,
                utcNowProvider: () => fixedNow);
            reloaded.SetGameData(items, worlds, modifiers, hideouts, recipes);
            await reloaded.LoadFromStoreAsync();

            reloaded.SavedCraftings.Should().ContainSingle();
            reloaded.LoadSavedCrafting(reloaded.SavedCraftings[0]);
            reloaded.CraftingRuns.Should().Be(10);
            reloaded.UsesFocus.Should().BeTrue();
            reloaded.Notes.Should().Be("Caerleon batch");
            reloaded.OutputUnitPrice.Should().Be(5000m);

            await reloaded.DeleteSelectedAsync();
            reloaded.SavedCraftings.Should().BeEmpty();

            reloaded.NewCrafting();
            reloaded.SelectedItem.Should().BeNull();
            reloaded.CraftingRuns.Should().Be(1);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [AvaloniaTest]
    public async Task BlackMarketTab_FiltersEligibleItemsReplaysIpcCaptureUpdatesChartAndPersists()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var bmPath = Path.Combine(directory, "BlackMarketHistory.json");
            var fixedNow = new DateTime(2026, 11, 26, 17, 0, 0, DateTimeKind.Utc);
            var translations = DashboardTranslations.Load("en-US");

            var items = new ItemCatalog(
            [
                new ItemCatalogEntry(201, "T6_MAIN_SWORD", new Dictionary<string, string> { ["en-US"] = "Master's Broadsword" }, 6, 0, "", "sword", "")
                {
                    ShopCategory = "melee",
                    ShopSubCategory1 = "sword",
                    SlotType = "mainhand",
                    ItemType = ItemCatalogType.Weapon
                },
                new ItemCatalogEntry(202, "T6_METALBAR", new Dictionary<string, string> { ["en-US"] = "Runite Steel Bar" }, 6, 0, "", "ore", "")
                {
                    ShopCategory = "resources",
                    ShopSubCategory1 = "metalbar",
                    ItemType = ItemCatalogType.Simple
                }
            ]);

            var panel = new CraftingPanelViewModel(
                translations,
                blackMarketStorePath: bmPath,
                utcNowProvider: () => fixedNow);
            panel.SetGameData(items, WorldCatalog.Empty, CraftingModifierCatalog.Empty, HideoutPowerLevelCatalog.Empty);

            // Only eligible weapon produces 5 quality rows; resource is excluded
            panel.BlackMarket.FilteredItems.Should().HaveCount(5);
            panel.BlackMarket.ItemCounterText.Should().Be("5/5");

            panel.BlackMarket.SelectedQuality = panel.BlackMarket.ItemQualities.Single(x => x.Key == 2); // Good
            panel.BlackMarket.FilteredItems.Should().ContainSingle(x => x.QualityLevel == 2);
            panel.BlackMarket.ItemCounterText.Should().Be("1/5");

            // Replay live Black Market stats + buy order snapshot
            var captureStart = new DateTimeOffset(2026, 11, 26, 16, 50, 0, TimeSpan.Zero);
            var t1 = new DateTimeOffset(fixedNow);
            var dayTicks = fixedNow.Date.Ticks;
            var snapshot = new TrackingPacketSnapshot(t1, 3, 3, 0, [], [], [], [], [])
            {
                CaptureStartedAt = captureStart,
                LatestBlackMarketStatsEventSequence = 2,
                BlackMarketStatsEvents =
                [
                    new TrackingBlackMarketStatsEvent(1, 1, t1, t1, TrackingBlackMarketStatsEventKind.AverageStatsRequest)
                    {
                        RequestId = 77,
                        ItemIndex = 201,
                        QualityLevel = 2,
                        TimeRange = CurrentBlackMarketHistoryService.SevenDaysTimeRange,
                        Zone = new TrackingZoneIdentity("3003", "3003")
                    },
                    new TrackingBlackMarketStatsEvent(2, 2, t1, t1, TrackingBlackMarketStatsEventKind.AverageStatsResponse)
                    {
                        RequestId = 77,
                        Counts = [12],
                        SilverTotalsInternal = [12L * 45_000L * 10_000L],
                        TimestampTicks = [dayTicks],
                        Zone = new TrackingZoneIdentity("3003", "3003")
                    }
                ],
                LatestMarketEventSequence = 1,
                MarketEvents =
                [
                    new TrackingMarketEvent(1, t1, TrackingMarketEventKind.BuyOrdersSnapshot)
                    {
                        Zone = new TrackingZoneIdentity("3003", "3003"),
                        AuctionEntriesJson =
                        [
                            "{\"ItemTypeId\":\"T6_MAIN_SWORD\",\"QualityLevel\":2,\"UnitPriceSilver\":480000000}"
                        ]
                    }
                ]
            };

            var replay = panel.ApplyCaptureSnapshot(snapshot);
            replay.ProcessedStatsEventCount.Should().Be(2);
            replay.ProcessedMarketEventCount.Should().Be(1);
            replay.UpdatedEntryCount.Should().Be(2);

            var goodRow = panel.BlackMarket.FilteredItems.Single();
            goodRow.CurrentBuyPrice.Should().Be(48_000UL);
            goodRow.LatestAveragePrice.Should().Be(45_000L);
            goodRow.SoldLast30Days.Should().Be(12);

            panel.BlackMarket.SelectedItem = goodRow;
            panel.BlackMarket.SelectedItemTitle.Should().Contain("Master's Broadsword");
            panel.BlackMarket.ChartSeries.Should().HaveCount(2);
            panel.BlackMarket.SelectedItemAverageItemsPerDay.Should().BeApproximately(12d / 30d, 0.001);

            await panel.SaveToStoreAsync();
            File.Exists(bmPath).Should().BeTrue();

            var reloaded = new CraftingPanelViewModel(
                translations,
                blackMarketStorePath: bmPath,
                utcNowProvider: () => fixedNow);
            reloaded.SetGameData(items, WorldCatalog.Empty, CraftingModifierCatalog.Empty, HideoutPowerLevelCatalog.Empty);
            await reloaded.LoadFromStoreAsync();

            var reloadedGood = reloaded.BlackMarket.FilteredItems.Single(x => x.QualityLevel == 2);
            reloadedGood.CurrentBuyPrice.Should().Be(48_000UL);
            reloadedGood.LatestAveragePrice.Should().Be(45_000L);
            reloadedGood.SoldLast30Days.Should().Be(12);

            panel.BlackMarket.ResetFilters();
            panel.BlackMarket.FilteredItems.Should().HaveCount(5);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static string[] CreateIsolatedFixtureArgs(
        string directory,
        string selectedTab)
    {
        return
        [
            "--dashboard-fixture", "empty",
            "--culture", "en-US",
            "--selected-tab", selectedTab,
            "--settings", Path.Combine(directory, "settings.json"),
            "--dashboard-statistics", Path.Combine(directory, "dashboard-statistics.json"),
            "--gathering-history", Path.Combine(directory, "gathering.json"),
            "--estimated-market-values", Path.Combine(directory, "EstimatedMarketValues.json"),
            "--chest-history", Path.Combine(directory, "chest-history.json"),
            "--player-kill-death-cache", Path.Combine(directory, "player-kill-death.json"),
            "--guild-history", Path.Combine(directory, "Guild.json"),
            "--map-history", Path.Combine(directory, "Maphistory.json"),
            "--storage-history", Path.Combine(directory, "Vaults.json"),
            "--crafting-store", Path.Combine(directory, "Craftings.json"),
            "--black-market-history", Path.Combine(directory, "BlackMarketHistory.json")
        ];
    }

    private static string CreateTemporaryDirectory()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            $"sat-crafting-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        return directory;
    }
}
