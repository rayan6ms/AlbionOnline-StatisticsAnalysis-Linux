using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Threading;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Items;
using StatisticsAnalysisTool.LinuxDesktop;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;

namespace StatisticsAnalysisTool.Network.Tests.LinuxDesktop;

[TestFixture]
public sealed class ItemDetailsAndAlertsV10HeadlessTests
{
    private static readonly DateTimeOffset Now =
        new(2026, 11, 26, 12, 0, 0, TimeSpan.Zero);

    private static readonly ItemCatalog SampleCatalog = new(
    [
        new ItemCatalogEntry(
            1,
            "T6_MAIN_SWORD@2",
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["EN-US"] = "Master's Broadsword"
            },
            Tier: 6,
            EnchantmentLevel: 2,
            UiSprite: string.Empty,
            ShopSubCategory2: string.Empty,
            ResourceType: string.Empty)
        {
            ItemType = ItemCatalogType.Weapon,
            ShopCategory = "melee",
            ShopSubCategory1 = "sword",
            ItemWindowInformation = new ItemWindowInformationMetadata(
                ShopCategory: "melee",
                ShopSubCategory1: "sword",
                Weight: "2.4",
                Durability: 27000,
                CanBeOvercharged: true,
                ShowInMarketplace: true)
        },
        new ItemCatalogEntry(
            2,
            "T6_POTION_HEAL",
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["EN-US"] = "Major Healing Potion"
            },
            Tier: 6,
            EnchantmentLevel: 0,
            UiSprite: string.Empty,
            ShopSubCategory2: string.Empty,
            ResourceType: string.Empty)
        {
            ItemType = ItemCatalogType.Consumable,
            ShopCategory = "consumables",
            ShopSubCategory1 = "potion"
        }
    ]);

    private static readonly SpellCatalog SampleSpells = new(
    [
        new SpellCatalogEntry(
            1,
            "HEROIC_STRIKE",
            "enemy",
            "damage",
            "HEROIC_STRIKE_NAME",
            "[dmg]Deals 180 physical damage[-] and grants [buff]Heroic Charge[-]."),
        new SpellCatalogEntry(
            2,
            "PASSIVE_DEEP_CUTS",
            "self",
            "passive",
            "DEEP_CUTS_NAME",
            "Normal attacks inflict [debuff]bleed[-] over 3s.")
    ]);

    private static readonly CurrentItemDetailsMetadata[] SampleMetadata =
    [
        new(
            UniqueName: "T6_MAIN_SWORD",
            ItemType: ItemCatalogType.Weapon,
            ItemPower: "900",
            CraftSpells:
            [
                new CurrentItemCraftSpellRef("HEROIC_STRIKE"),
                new CurrentItemCraftSpellRef("PASSIVE_DEEP_CUTS", Slots: "passive")
            ],
            Enchantments:
            [
                new CurrentItemEnchantmentDetails(2, ItemPower: "1100")
            ],
            AttackType: "physical",
            AttackDamage: "84",
            AttackSpeed: "1.1",
            AttackRange: "3")
    ];

    [AvaloniaTest]
    public void ItemSearchControl_SelectsRow_RevealsEmbeddedItemDetails_WithPricesHistoryStatsAndSpells()
    {
        var translations = LoadTranslations();
        var panel = new ItemSearchPanelViewModel(
            translations,
            null!,
            "populated",
            Now,
            _ => Task.CompletedTask,
            clock: () => Now);
        panel.SetCatalog(SampleCatalog);
        panel.SetSpellCatalog(SampleSpells);
        panel.RegisterDetailsMetadata(SampleMetadata);

        var control = new ItemSearchControl { DataContext = panel };
        var window = new Window
        {
            Width = 1360,
            Height = 820,
            Content = control
        };
        window.Show();
        try
        {
            Pump(window);

            // Initially collapsed until an item is selected
            panel.IsItemDetailsSelected.Should().BeFalse();
            Required<ItemDetailsControl>(control, "EmbeddedItemDetailsControl").IsVisible.Should().BeFalse();

            // Select the Master's Broadsword row
            panel.SelectedRow = panel.Rows.First(r => r.Result.Metadata.UniqueName == "T6_MAIN_SWORD@2");
            panel.ItemDetails.ApplyMarketData(
                [
                    new ItemWindowMarketPrice(
                        "T6_MAIN_SWORD@2",
                        "Caerleon",
                        1,
                        180_000,
                        Now.UtcDateTime.AddMinutes(-2),
                        220_000,
                        Now.UtcDateTime.AddMinutes(-2),
                        160_000,
                        Now.UtcDateTime.AddMinutes(-2),
                        175_000,
                        Now.UtcDateTime.AddMinutes(-2)),
                    new ItemWindowMarketPrice(
                        "T6_MAIN_SWORD@2",
                        "Black Market",
                        1,
                        0,
                        DateTime.MinValue,
                        0,
                        DateTime.MinValue,
                        190_000,
                        Now.UtcDateTime.AddMinutes(-1),
                        215_000,
                        Now.UtcDateTime.AddMinutes(-1))
                ],
                [
                    new ItemWindowMarketHistory(
                        "Caerleon",
                        "T6_MAIN_SWORD@2",
                        1,
                        [
                            new ItemWindowMarketHistoryPoint(12, 175_000, Now.UtcDateTime.AddDays(-25)),
                            new ItemWindowMarketHistoryPoint(18, 185_000, Now.UtcDateTime.AddDays(-2))
                        ])
                ],
                Now.UtcDateTime);
            Pump(window);

            panel.IsItemDetailsSelected.Should().BeTrue();
            var detailsControl = Required<ItemDetailsControl>(control, "EmbeddedItemDetailsControl");
            detailsControl.IsVisible.Should().BeTrue();
            detailsControl.Bounds.Width.Should().BeGreaterThan(450);

            Required<TextBlock>(detailsControl, "ItemDetailsTitle").Text.Should().Be("Master's Broadsword");
            Required<TabControl>(detailsControl, "ItemDetailsTabs").Items.Count.Should().Be(5);
            panel.ItemDetails.MainPrices.Should().HaveCountGreaterThanOrEqualTo(2);
            panel.ItemDetails.QualityPrices.Should().NotBeEmpty();

            // History time-range filter: 30D includes 2 points, 7D filters down to 1 point
            panel.ItemDetails.HistorySeries.Should().ContainSingle();
            panel.ItemDetails.HistoryXAxes[0].Labels.Should().HaveCount(2);
            panel.ItemDetails.SelectedHistoryTimeRange = panel.ItemDetails.HistoryTimeRanges.First(r => r.Days == 7);
            Pump(window);
            panel.ItemDetails.HistoryXAxes[0].Labels.Should().ContainSingle();

            // Tab 5: Information -> Stats (Item Power 1100 for @2) + Active & Passive Spells parsed via CurrentItemSpellParser
            var tabs = Required<TabControl>(detailsControl, "ItemDetailsTabs");
            tabs.SelectedIndex = 4;
            Pump(window);

            panel.ItemDetails.HasItemStats.Should().BeTrue();
            panel.ItemDetails.ItemStats.Should().Contain(s => s.ValueText == "1100");
            panel.ItemDetails.HasActiveSpells.Should().BeTrue();
            panel.ItemDetails.ActiveSpells.Should().ContainSingle(s =>
                s.UniqueName == "HEROIC_STRIKE"
                && s.PlainDescription.Contains("Deals 180 physical damage")
                && s.TypeBadges.Any(b => b.Label == "Damage"));
            panel.ItemDetails.HasPassiveSpells.Should().BeTrue();
            panel.ItemDetails.PassiveSpells.Should().ContainSingle(s =>
                s.UniqueName == "PASSIVE_DEEP_CUTS"
                && s.TypeBadges.Any(b => b.Label == "Passive"));
        }
        finally
        {
            window.Close();
        }
    }

    [Test]
    public async Task ItemDetails_V10Alerts_RefreshCooldown_AndAtomicAlertStoreRoundTrip()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"item-alerts-v10-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var alertsPath = Path.Combine(directory, CurrentAlertStore.DefaultFileName);
            var currentTime = Now;
            var fetchCalls = 0;

            var vm = new ItemDetailsPanelViewModel(
                LoadTranslations(),
                activeAlertsStorePath: alertsPath,
                priceFetcher: (uniqueName, _, _) =>
                {
                    fetchCalls++;
                    return Task.FromResult<IReadOnlyList<ItemWindowMarketPrice>>(
                    [
                        new ItemWindowMarketPrice(
                            uniqueName,
                            "Caerleon",
                            1,
                            150_000,
                            currentTime.UtcDateTime.AddMinutes(-1),
                            180_000,
                            currentTime.UtcDateTime.AddMinutes(-1),
                            140_000,
                            currentTime.UtcDateTime.AddMinutes(-1),
                            145_000,
                            currentTime.UtcDateTime.AddMinutes(-1))
                    ]);
                },
                clock: () => currentTime);
            vm.SetCatalog(SampleCatalog, SampleSpells, SampleMetadata);
            vm.SelectItem(SampleCatalog.Entries[0]);

            // Refresh cooldown: first refresh succeeds, immediate second refresh blocked by 30s cooldown
            (await vm.TryRefreshAsync()).Should().BeTrue();
            fetchCalls.Should().Be(1);
            (await vm.TryRefreshAsync()).Should().BeFalse();
            fetchCalls.Should().Be(1);

            currentTime = currentTime.AddSeconds(31);
            (await vm.TryRefreshAsync()).Should().BeTrue();
            fetchCalls.Should().Be(2);

            // Validation error when threshold is 0
            vm.PriceAlertThresholdText = "0";
            vm.TogglePriceAlert().Should().Be(CurrentAlertActivationResult.InvalidPriceThreshold);
            vm.HasMonitoringError.Should().BeTrue();

            // Activate Price + Availability + Black Market Buy Order alerts on weapon
            vm.PriceAlertThresholdText = "170000";
            vm.PriceAlertMaximumPriceAgeMinutesText = "10";
            vm.TogglePriceAlert().Should().Be(CurrentAlertActivationResult.Success);
            vm.IsPriceAlertActive.Should().BeTrue();

            vm.AvailabilityAlertMaximumPriceAgeMinutesText = "10";
            vm.ToggleAvailabilityAlert().Should().Be(CurrentAlertActivationResult.Success);
            vm.IsAvailabilityAlertActive.Should().BeTrue();

            vm.IsBlackMarketEligible.Should().BeTrue();
            vm.BlackMarketBuyOrderAlertThresholdText = "200000";
            vm.BlackMarketAlertMaximumPriceAgeMinutesText = "10";
            vm.ToggleBlackMarketBuyOrderAlert().Should().Be(CurrentAlertActivationResult.Success);
            vm.IsBlackMarketBuyOrderAlertActive.Should().BeTrue();
            vm.ActiveAlertsCount.Should().Be(1);

            // Persist atomically and reload into a fresh ViewModel
            await vm.SaveAlertsAsync();
            File.Exists(alertsPath).Should().BeTrue();

            var reloaded = new ItemDetailsPanelViewModel(
                LoadTranslations(),
                activeAlertsStorePath: alertsPath,
                clock: () => currentTime);
            reloaded.SetCatalog(SampleCatalog, SampleSpells, SampleMetadata);
            await reloaded.LoadAlertsAsync();
            reloaded.SelectItem(SampleCatalog.Entries[0]);

            reloaded.IsPriceAlertActive.Should().BeTrue();
            reloaded.IsAvailabilityAlertActive.Should().BeTrue();
            reloaded.IsBlackMarketBuyOrderAlertActive.Should().BeTrue();

            // Evaluating matching quotes triggers alerts and auto-deactivates them
            var triggered = reloaded.EvaluateLiveQuotes(
                [
                    new CurrentAlertMarketQuote("Caerleon", false, 160_000, currentTime.UtcDateTime.AddMinutes(-1), 0, DateTime.MinValue),
                    new CurrentAlertMarketQuote("Black Market", true, 0, DateTime.MinValue, 225_000, currentTime.UtcDateTime.AddMinutes(-1))
                ],
                currentTime.UtcDateTime);
            triggered.Should().HaveCount(3);
            reloaded.IsPriceAlertActive.Should().BeFalse();
            reloaded.IsAvailabilityAlertActive.Should().BeFalse();
            reloaded.IsBlackMarketBuyOrderAlertActive.Should().BeFalse();
            reloaded.ActiveAlertsCount.Should().Be(0);

            // Consumable item is not Black Market eligible
            reloaded.SelectItem(SampleCatalog.Entries[1]);
            reloaded.IsBlackMarketEligible.Should().BeFalse();
            reloaded.BlackMarketBuyOrderAlertThresholdText = "5000";
            reloaded.ToggleBlackMarketBuyOrderAlert().Should().Be(CurrentAlertActivationResult.ItemNotBlackMarketEligible);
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
}
