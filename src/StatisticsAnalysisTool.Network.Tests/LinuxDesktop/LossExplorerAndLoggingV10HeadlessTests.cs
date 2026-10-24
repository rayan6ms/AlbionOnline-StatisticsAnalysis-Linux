using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Threading;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.LossExplorer;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.LinuxDesktop;
using StatisticsAnalysisTool.LinuxDesktop.Services;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.LinuxDesktop;

[TestFixture]
public sealed class LossExplorerAndLoggingV10HeadlessTests
{
    private static readonly DateTimeOffset Now =
        new(2026, 11, 26, 12, 0, 0, TimeSpan.Zero);

    private static readonly ItemCatalog SampleCatalog = new(
    [
        new ItemCatalogEntry(
            1,
            "T8_MAIN_AXE@1",
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["EN-US"] = "Elder's Battleaxe"
            },
            Tier: 8,
            EnchantmentLevel: 1,
            UiSprite: string.Empty,
            ShopSubCategory2: string.Empty,
            ResourceType: string.Empty)
        {
            ItemType = ItemCatalogType.Weapon,
            ShopCategory = "melee",
            ShopSubCategory1 = "axe"
        },
        new ItemCatalogEntry(
            2,
            "T7_PLANKS",
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["EN-US"] = "Grandmaster's Ashenbark Planks"
            },
            Tier: 7,
            EnchantmentLevel: 0,
            UiSprite: string.Empty,
            ShopSubCategory2: string.Empty,
            ResourceType: string.Empty)
        {
            ItemType = ItemCatalogType.Simple,
            ShopCategory = "crafting",
            ShopSubCategory1 = "refinedresources"
        },
        new ItemCatalogEntry(
            3,
            "T8_ARTEFACT_MAIN_AXE",
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["EN-US"] = "Elder's Battleaxe Artefact"
            },
            Tier: 8,
            EnchantmentLevel: 0,
            UiSprite: string.Empty,
            ShopSubCategory2: string.Empty,
            ResourceType: string.Empty)
        {
            ItemType = ItemCatalogType.Simple,
            ShopCategory = "artefacts",
            ShopSubCategory1 = "melee"
        }
    ]);

    [AvaloniaTest]
    public void CraftingControl_Tab3_HostsLossExplorerControl_WithFiltersAndCards()
    {
        var translations = LoadTranslations();
        var craftingVm = new CraftingPanelViewModel(
            translations,
            activeServer: AlbionServerLocation.Europe,
            utcNowProvider: () => Now.UtcDateTime);
        craftingVm.SetGameData(
            SampleCatalog,
            WorldCatalog.Empty,
            CraftingModifierCatalog.Empty,
            HideoutPowerLevelCatalog.Empty);
        craftingVm.LossExplorer.ApplyCache(new CurrentLossExplorerCache
        {
            CreatedUtc = Now.UtcDateTime,
            LastSuccessfulSyncUtc = Now.UtcDateTime,
            ObservedDays = [new DateOnly(2026, 11, 26)],
            DailyEventCounts = [new CurrentLossExplorerDailyEventCount { Day = new DateOnly(2026, 11, 26), EventCount = 24 }],
            Items =
            [
                new CurrentLossExplorerCachedItem
                {
                    ItemUniqueName = "T8_MAIN_AXE@1",
                    QualityLevel = 4,
                    EquipmentQuantity = 5m,
                    InventoryQuantity = 1m,
                    UnitValue = 250_000,
                    HasPrice = true
                },
                new CurrentLossExplorerCachedItem
                {
                    ItemUniqueName = "T7_PLANKS",
                    QualityLevel = 1,
                    EquipmentQuantity = 0m,
                    InventoryQuantity = 40m,
                    UnitValue = 4_000,
                    HasPrice = true
                },
                new CurrentLossExplorerCachedItem
                {
                    ItemUniqueName = "T8_ARTEFACT_MAIN_AXE",
                    QualityLevel = 1,
                    EquipmentQuantity = 0m,
                    InventoryQuantity = 2m,
                    UnitValue = 180_000,
                    HasPrice = true
                }
            ]
        });

        var control = new CraftingControl { DataContext = craftingVm };
        var window = new Window
        {
            Width = 1280,
            Height = 820,
            Content = control
        };
        window.Show();
        try
        {
            craftingVm.SelectedInnerTabIndex = 2;
            Pump(window);

            var lossTab = Required<TabItem>(control, "CraftingLossExplorerTab");
            var lossControl = Required<LossExplorerControl>(control, "CraftingLossExplorerControl");
            lossTab.IsVisible.Should().BeTrue();
            lossControl.Bounds.Width.Should().BeGreaterThan(800);
            lossControl.Bounds.Height.Should().BeGreaterThan(400);

            Required<TextBox>(lossControl, "LossExplorerSearchBox").Bounds.Width.Should().BeGreaterThan(100);
            Required<Button>(lossControl, "LossExplorerResetButton").Bounds.Width.Should().Be(32);
            Required<TextBlock>(lossControl, "LossExplorerStoredEventCountText").Text.Should().Contain("24");
            Required<TabControl>(lossControl, "LossExplorerTabs").Items.Count.Should().Be(3);

            craftingVm.LossExplorer.EquipmentItems.Should().ContainSingle();
            craftingVm.LossExplorer.EquipmentItems[0].TierText.Should().Be("T8");
            craftingVm.LossExplorer.EquipmentItems[0].EnchantmentText.Should().Be(".1");
            craftingVm.LossExplorer.EquipmentItems[0].QualityName.Should().Be(translations.Excellent);
            craftingVm.LossExplorer.InventoryItems.Should().HaveCount(3);
            craftingVm.LossExplorer.CraftingItems.Should().HaveCount(2);

            // Filter by search + tier + enchantment + quality, then reset
            craftingVm.LossExplorer.SearchText = "Battleaxe";
            craftingVm.LossExplorer.SelectedTier = craftingVm.LossExplorer.ItemTiers.First(x => x.Key == 8);
            craftingVm.LossExplorer.SelectedLevel = craftingVm.LossExplorer.ItemLevels.First(x => x.Key == 1);
            craftingVm.LossExplorer.SelectedQuality = craftingVm.LossExplorer.ItemQualities.First(x => x.Key == 4);
            Pump(window);

            craftingVm.LossExplorer.EquipmentItems.Should().ContainSingle();
            craftingVm.LossExplorer.InventoryItems.Should().ContainSingle();
            craftingVm.LossExplorer.CraftingItems.Should().BeEmpty();
            Required<TextBlock>(lossControl, "LossExplorerCraftingEmpty").IsVisible.Should().BeTrue();

            craftingVm.LossExplorer.ResetFilters();
            Pump(window);
            craftingVm.LossExplorer.InventoryItems.Should().HaveCount(3);
            craftingVm.LossExplorer.CraftingItems.Should().HaveCount(2);
        }
        finally
        {
            window.Close();
        }
    }

    [Test]
    public async Task LossExplorerViewModel_RefreshesFromDataSource_PersistsAtomically_AndReloads()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"loss-explorer-vm-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var cachePath = Path.Combine(directory, CurrentLossExplorerService.CacheFileName);
            var source = new FakeLossExplorerDataSource(
                [
                    new CurrentLossExplorerEvent
                    {
                        EventId = 1001,
                        TimeStampUtc = Now.UtcDateTime.AddMinutes(-15),
                        EquipmentItems =
                        [
                            new CurrentLossExplorerEventItem
                            {
                                ItemUniqueName = "T8_MAIN_AXE@1",
                                Count = 3,
                                QualityLevel = 3
                            }
                        ],
                        InventoryItems =
                        [
                            new CurrentLossExplorerEventItem
                            {
                                ItemUniqueName = "T7_PLANKS",
                                Count = 20,
                                QualityLevel = 1
                            }
                        ]
                    }
                ],
                [
                    new CurrentLossExplorerMarketPrice("T8_MAIN_AXE@1", 3, SellPriceMin: 300_000, BuyPriceMax: 280_000),
                    new CurrentLossExplorerMarketPrice("T7_PLANKS", 1, SellPriceMin: 5_000, BuyPriceMax: 4_500)
                ]);

            var vm = new LossExplorerPanelViewModel(
                LoadTranslations(),
                AlbionServerLocation.Europe,
                cachePath,
                source,
                utcNowProvider: () => Now.UtcDateTime);
            vm.SetItemCatalog(SampleCatalog);

            await vm.RefreshAsync(force: true);

            File.Exists(cachePath).Should().BeTrue();
            vm.StoredEventCount.Should().Be(1);
            vm.EquipmentItems.Should().ContainSingle();
            vm.EquipmentItems[0].UnitValue.Should().Be(300_000);
            vm.CraftingItems.Should().ContainSingle();
            vm.CraftingItems[0].ItemUniqueName.Should().Be("T7_PLANKS");
            vm.IsBusy.Should().BeFalse();

            // Reload into a brand-new offline ViewModel from the persisted file
            var reloaded = new LossExplorerPanelViewModel(
                LoadTranslations(),
                AlbionServerLocation.Europe,
                cachePath,
                utcNowProvider: () => Now.UtcDateTime);
            reloaded.SetItemCatalog(SampleCatalog);
            await reloaded.LoadFromStoreAsync();

            reloaded.StoredEventCount.Should().Be(1);
            reloaded.EquipmentItems.Should().ContainSingle();
            reloaded.EquipmentItems[0].UnitValue.Should().Be(300_000);
            reloaded.CraftingItems.Should().ContainSingle();

            // Verify HTTP parser & endpoint resolver helpers
            var parsedPrices = AlbionLossExplorerHttpDataSource.ParsePricesJson(
                """[{"item_id":"T8_MAIN_AXE@1","quality":3,"sell_price_min":310000,"buy_price_max":290000}]""");
            parsedPrices.Should().ContainSingle();
            parsedPrices[0].SellPriceMin.Should().Be(310_000);

            var (gameInfo, dataApi) = AlbionLossExplorerHttpDataSource.ResolveServerEndpoints(AlbionServerLocation.Asia);
            gameInfo.Should().Contain("gameinfo-sgp");
            dataApi.Should().Contain("east.albion-online-data.com");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [AvaloniaTest]
    public async Task LoggingControl_V10Toggles_AffiliationFormatting_And18ColumnCombatCsv()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"logging-v10-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var exportPath = Path.Combine(directory, "v10-loot.csv");
            var picker = new FakeLoggingFilePicker { ExportPath = exportPath };
            var adapter = new LoggingFeatureAdapter(
                new LoggingHostServices(
                    picker,
                    new Utf8LoggingTextFileStore(),
                    new FakeConfirmation(),
                    new FakeClipboard(),
                    new LocalizedLoggingHostText(key => key)),
                Now);
            adapter.SetMetadata(SampleCatalog, WorldCatalog.Empty, "en-US", Now);
            adapter.SetTrackingOptions(new LoggingTrackingOptions(false, true, true, true, true, string.Empty), Now);
            adapter.SetLoggingFilters(new LoggingFilterOptions(true, true, true, true, true, true, true, true, true), string.Empty, Now);

            var panel = new LoggingPanelViewModel(
                adapter,
                LoadTranslations(),
                index => SampleCatalog.TryGet(index, out var item) ? item : null,
                _ => 125_000);

            // Feed a loot event with alliance + guild and a kill event
            adapter.Apply(new TrackingPacketSnapshot(
                Now,
                0,
                0,
                0,
                [],
                [],
                [],
                [],
                [])
            {
                CaptureStartedAt = Now.AddMinutes(-5),
                LoggingEvents =
                [
                    new TrackingLoggingEvent(1, Now.AddSeconds(-20), TrackingLoggingEventKind.Loot)
                    {
                        ItemIndex = 1,
                        Quantity = 2,
                        LootedByName = "Alice",
                        LootedByGuild = "Wolves",
                        LootedByAlliance = "PACK",
                        LootedFromName = "Victim",
                        LootedFromGuild = "Rivals",
                        LootedFromAlliance = "FOE",
                        LootedByParty = true,
                        Zone = new TrackingZoneIdentity("0001", null)
                    },
                    new TrackingLoggingEvent(2, Now.AddSeconds(-10), TrackingLoggingEventKind.Kill)
                    {
                        DiedName = "Victim",
                        DiedGuild = "Rivals",
                        KilledBy = "Alice",
                        KilledByGuild = "Wolves",
                        Zone = new TrackingZoneIdentity("0001", null)
                    }
                ],
                LatestLoggingEventSequence = 2
            }, Now);
            panel.Refresh();

            var control = new LoggingControl { DataContext = panel };
            var window = new Window
            {
                Width = 1280,
                Height = 800,
                Content = control
            };
            window.Show();
            try
            {
                Pump(window);

                var logToggle = Required<Button>(control, "LoggingActivationToggle");
                var resetBtn = Required<Button>(control, "LoggingResetButton");
                logToggle.Bounds.Width.Should().BeGreaterThan(40);
                logToggle.Bounds.Right.Should().BeLessThan(resetBtn.Bounds.Left);

                // Affiliation formatting: "Guild, Alliance"
                var lootRow = panel.Current.Notifications.Single(x => x.IsLoot);
                lootRow.Loot!.LootedByAffiliation.Should().Be("Wolves, PACK");
                lootRow.Loot.LootedFromAffiliation.Should().Be("Rivals, FOE");

                // Pausing Logging tracking prevents ingesting subsequent snapshots
                panel.Current.IsLoggingTrackingActive.Should().BeTrue();
                panel.ToggleLoggingTracking();
                panel.Current.IsLoggingTrackingActive.Should().BeFalse();

                adapter.Apply(new TrackingPacketSnapshot(
                    Now.AddSeconds(5),
                    0,
                    0,
                    0,
                    [],
                    [],
                    [],
                    [],
                    [])
                {
                    CaptureStartedAt = Now.AddMinutes(-5),
                    LoggingEvents =
                    [
                        new TrackingLoggingEvent(3, Now.AddSeconds(5), TrackingLoggingEventKind.Kill)
                        {
                            DiedName = "IgnoredVictim",
                            DiedGuild = "IgnoredGuild",
                            KilledBy = "Bob",
                            KilledByGuild = "Other"
                        }
                    ],
                    LatestLoggingEventSequence = 3
                }, Now.AddSeconds(5));
                panel.Refresh();
                panel.Current.Notifications.Should().HaveCount(2);

                // Comparator activation toggle in Tab 2
                var topTabs = Required<TabControl>(control, "LoggingTopTabs");
                topTabs.SelectedIndex = 1;
                Pump(window);

                var comparatorToggle = Required<Button>(control, "ComparatorActivationToggle");
                comparatorToggle.Bounds.Width.Should().BeGreaterThan(40);
                panel.Current.IsLootComparatorTrackingActive.Should().BeTrue();
                panel.ToggleLootComparatorTracking();
                panel.Current.IsLootComparatorTrackingActive.Should().BeFalse();

                // 18-column v10.0.6 CSV export with died_player_alliance;killed_by_alliance
                await panel.ExportCsvAsync();
                var csv = await File.ReadAllTextAsync(exportPath, Encoding.UTF8);
                csv.Should().Contain("average_est_market_value;cluster;died_player_alliance;killed_by_alliance");
                csv.Should().Contain(";PACK;Wolves;Alice;T8_MAIN_AXE@1;Elder's Battleaxe;2;FOE;Rivals;Victim;");
                csv.Should().Contain(";Victim;Rivals;Alice;Wolves;");

                var playerCsv = panel.ExportPlayerV10Csv("Alice");
                playerCsv.Should().Contain("died_player_alliance;killed_by_alliance");
                playerCsv.Should().Contain("Alice");
            }
            finally
            {
                window.Close();
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static T Required<T>(Control root, string name) where T : Control =>
        root.FindControl<T>(name)
        ?? throw new InvalidOperationException($"Missing required control '{name}'.");

    private static void Pump(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
    }

    private static DashboardTranslations LoadTranslations()
    {
        var path = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..", "..",
            "StatisticsAnalysisTool", "Localization", "localization.json"));
        using var stream = File.OpenRead(path);
        return DashboardTranslations.Load(stream, "en-US");
    }

    private sealed class FakeLossExplorerDataSource(
        IReadOnlyList<CurrentLossExplorerEvent> events,
        IReadOnlyList<CurrentLossExplorerMarketPrice> prices)
        : ICurrentLossExplorerDataSource
    {
        public Task<IReadOnlyList<CurrentLossExplorerEvent>?> GetEventsPageAsync(
            int limit, int offset, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<CurrentLossExplorerEvent>?>(offset == 0 ? events : []);

        public Task<IReadOnlyList<CurrentLossExplorerMarketPrice>?> GetPricesAsync(
            IReadOnlyCollection<string> itemUniqueNames, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<CurrentLossExplorerMarketPrice>?>(prices);
    }

    private sealed class FakeLoggingFilePicker : ILoggingFilePicker
    {
        public string? ExportPath { get; set; }

        public Task<IReadOnlyList<string>> PickImportFilesAsync(
            LoggingImportKind kind, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<string>>([]);

        public Task<string?> PickExportFileAsync(
            LoggingExportFormat format, string suggestedFileName, CancellationToken cancellationToken = default)
            => Task.FromResult(ExportPath);
    }

    private sealed class FakeClipboard : ILoggingClipboardHost
    {
        public Task SetTextAsync(string text, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }

    private sealed class FakeConfirmation : ILoggingConfirmationHost
    {
        public Task<bool> ConfirmAsync(LoggingConfirmationRequest request, CancellationToken cancellationToken = default)
            => Task.FromResult(true);
    }
}
