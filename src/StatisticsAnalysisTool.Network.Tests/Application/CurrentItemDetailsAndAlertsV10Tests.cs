using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Items;
using WpfAlertActivationResult = StatisticsAnalysisTool.Alert.AlertActivationResult;
using WpfAlertOptions = StatisticsAnalysisTool.Alert.AlertOptions;
using WpfHistoryTimeRange = StatisticsAnalysisTool.Models.ItemDetailsModel.HistoryTimeRange;
using WpfItemAlertType = StatisticsAnalysisTool.Alert.ItemAlertType;
using WpfItemRefreshCooldownTracker = StatisticsAnalysisTool.Common.ItemRefreshCooldownTracker;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class CurrentItemDetailsAndAlertsV10Tests
{
    [Test]
    public void WpfOracle_Enums_AlertOptions_AndCooldownContract_MatchExactly()
    {
        Enum.GetNames<CurrentAlertActivationResult>()
            .Should().Equal(Enum.GetNames<WpfAlertActivationResult>());
        Enum.GetValues<CurrentAlertActivationResult>().Select(x => (int)x)
            .Should().Equal(Enum.GetValues<WpfAlertActivationResult>().Select(x => (int)x));

        Enum.GetNames<CurrentItemAlertType>()
            .Should().Equal(Enum.GetNames<WpfItemAlertType>());
        Enum.GetValues<CurrentItemAlertType>().Select(x => (int)x)
            .Should().Equal(Enum.GetValues<WpfItemAlertType>().Select(x => (int)x));

        ItemUserDataRules.DefaultMaximumPriceAgeMinutes
            .Should().Be(WpfAlertOptions.DefaultMaximumPriceAgeMinutes);

        var wpfTracker = new WpfItemRefreshCooldownTracker();
        wpfTracker.TryStart("T8_MAIN_AXE", out var wpfFirst).Should().BeTrue();
        wpfFirst.Should().Be(CurrentItemRefreshCooldownTracker.RefreshCooldown);
        wpfTracker.TryStart("T8_MAIN_AXE", out var wpfSecond).Should().BeFalse();
        wpfSecond.Should().BeGreaterThan(TimeSpan.Zero);

        var wpfRange = new WpfHistoryTimeRange("30D", 30);
        var defaultRanges = CurrentHistoryTimeRange.CreateDefaultRanges("ALL");
        defaultRanges[1].Name.Should().Be(wpfRange.Name);
        defaultRanges[1].Days.Should().Be(wpfRange.Days);
        defaultRanges.Select(r => r.Days).Should().Equal(7, 30, 90, 180, 365, 0);
    }

    [Test]
    public void AlertEvaluator_SelectsExactQuotes_AndEnforcesLocationAndAgeRules()
    {
        var now = new DateTime(2026, 11, 26, 15, 0, 0, DateTimeKind.Utc);
        var quotes = new[]
        {
            new CurrentAlertMarketQuote("Black Market", true, 50_000, now.AddMinutes(-2), 180_000, now.AddMinutes(-1)),
            new CurrentAlertMarketQuote("Black Market", true, 40_000, now.AddMinutes(-2), 210_000, now.AddMinutes(-5)),
            new CurrentAlertMarketQuote("Black Market", true, 40_000, now.AddMinutes(-2), 500_000, now.AddMinutes(-90)), // stale
            new CurrentAlertMarketQuote("Caerleon", false, 95_000, now.AddMinutes(-10), 90_000, now.AddMinutes(-10)),
            new CurrentAlertMarketQuote("Martlock", false, 80_000, now.AddMinutes(-20), 70_000, now.AddMinutes(-20)),
            new CurrentAlertMarketQuote("Lymhurst", false, 60_000, now.AddMinutes(-90), 50_000, now.AddMinutes(-90)) // stale
        };

        // PriceThreshold: ignores Black Market and stale Lymhurst, picks lowest SellPriceMin <= 100k (Martlock 80k)
        var priceMatch = CurrentAlertEvaluator.FindPriceThresholdResponse(quotes, 100_000, 30, now);
        priceMatch.Should().NotBeNull();
        priceMatch!.City.Should().Be("Martlock");
        priceMatch.SellPriceMin.Should().Be(80_000UL);

        // Availability: ignores Black Market and stale Lymhurst, picks newest SellPriceMinDateUtc (Caerleon -10m)
        var availMatch = CurrentAlertEvaluator.FindAvailabilityResponse(quotes, 30, now);
        availMatch.Should().NotBeNull();
        availMatch!.City.Should().Be("Caerleon");

        // BlackMarketBuyOrder: Black Market only, ignores stale 500k, picks highest BuyPriceMax >= 150k (210k)
        var bmMatch = CurrentAlertEvaluator.FindBlackMarketBuyOrderResponse(quotes, 150_000, 30, now);
        bmMatch.Should().NotBeNull();
        bmMatch!.BuyPriceMax.Should().Be(210_000UL);

        Action zeroAge = () => CurrentAlertEvaluator.GetOldestAcceptedPriceDate(0, now);
        zeroAge.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Test]
    public async Task AlertControllerAndStore_EnforceValidationCapacityTriggers_AndPersistAtomically()
    {
        var root = Path.Combine(Path.GetTempPath(), "sat-alerts-v10-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            var storePath = Path.Combine(root, CurrentAlertStore.DefaultFileName);
            var store = new CurrentAlertStore(storePath);

            static CurrentItemUserDataItem MakeItem(int index, string uniqueName) =>
                new(new ItemCatalogEntry(index, uniqueName, new Dictionary<string, string>(), 8, 0, string.Empty, string.Empty, string.Empty));

            var items = Enumerable.Range(1, 11)
                .ToDictionary(
                    i => $"T8_MAIN_AXE_{i}",
                    i => MakeItem(i, $"T8_MAIN_AXE_{i}"),
                    StringComparer.Ordinal);
            items["T4_CARROT"] = MakeItem(100, "T4_CARROT");

            var triggered = new List<CurrentTriggeredAlertEvent<CurrentItemUserDataItem>>();
            var controller = new CurrentItemAlertController<CurrentItemUserDataItem>(
                resolveItem: name => name is not null && items.TryGetValue(name, out var item) ? item : null,
                getUniqueName: item => item.Metadata.UniqueName,
                isBlackMarketEligible: item => item.Metadata.UniqueName.StartsWith("T8_MAIN_AXE", StringComparison.Ordinal),
                onTriggered: ev => triggered.Add(ev));

            controller.SetPriceAlert("MISSING", true, 1000, 30, true)
                .Should().Be(CurrentAlertActivationResult.ItemNotFound);
            controller.SetPriceAlert("T8_MAIN_AXE_1", true, 0, 30, true)
                .Should().Be(CurrentAlertActivationResult.InvalidPriceThreshold);
            controller.SetPriceAlert("T8_MAIN_AXE_1", true, 1000, 0, true)
                .Should().Be(CurrentAlertActivationResult.InvalidMaximumPriceAge);
            controller.SetBlackMarketBuyOrderAlert("T4_CARROT", true, 1000, 30, true)
                .Should().Be(CurrentAlertActivationResult.ItemNotBlackMarketEligible);

            // Activate all 3 alert types on T8_MAIN_AXE_1
            controller.SetPriceAlert("T8_MAIN_AXE_1", true, 100_000, 30, true)
                .Should().Be(CurrentAlertActivationResult.Success);
            controller.SetAvailabilityAlert("T8_MAIN_AXE_1", true, 45, true)
                .Should().Be(CurrentAlertActivationResult.Success);
            controller.SetBlackMarketBuyOrderAlert("T8_MAIN_AXE_1", true, 150_000, 60, true)
                .Should().Be(CurrentAlertActivationResult.Success);
            controller.UpdateSoundPreference("T8_MAIN_AXE_1", false);
            items["T8_MAIN_AXE_1"].IsAlertSoundEnabled.Should().BeFalse();

            // Fill remaining 9 slots to hit 10 simultaneous cap
            for (var i = 2; i <= 10; i++)
            {
                controller.SetAvailabilityAlert($"T8_MAIN_AXE_{i}", true, 30, true)
                    .Should().Be(CurrentAlertActivationResult.Success);
            }

            controller.SetAvailabilityAlert("T8_MAIN_AXE_11", true, 30, true)
                .Should().Be(CurrentAlertActivationResult.MaximumActiveAlertsReached);

            // Save & verify 0600 permissions + reload round-trip into a fresh controller
            await store.SaveAsync(controller.ExportSaveObjects());
            if (OperatingSystem.IsLinux())
            {
                File.GetUnixFileMode(storePath).Should().Be(UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            var reloadedItems = items.Keys
                .Select((k, idx) => (Key: k, Item: MakeItem(idx + 1, k)))
                .ToDictionary(x => x.Key, x => x.Item, StringComparer.Ordinal);
            var reloadedController = new CurrentItemAlertController<CurrentItemUserDataItem>(
                resolveItem: name => name is not null && reloadedItems.TryGetValue(name, out var item) ? item : null,
                getUniqueName: item => item.Metadata.UniqueName,
                isBlackMarketEligible: item => item.Metadata.UniqueName.StartsWith("T8_MAIN_AXE", StringComparison.Ordinal));
            await reloadedController.LoadAsync(() => store.LoadAsync());
            reloadedController.ActiveAlertCount.Should().Be(10);
            reloadedController.IsPriceAlertActive("T8_MAIN_AXE_1").Should().BeTrue();
            reloadedController.IsAvailabilityAlertActive("T8_MAIN_AXE_1").Should().BeTrue();
            reloadedController.IsBlackMarketBuyOrderAlertActive("T8_MAIN_AXE_1").Should().BeTrue();
            reloadedItems["T8_MAIN_AXE_1"].IsAlertSoundEnabled.Should().BeFalse();

            // Trigger only BlackMarketBuyOrder on original controller; Price & Availability remain active
            var now = new DateTime(2026, 11, 26, 15, 0, 0, DateTimeKind.Utc);
            var events = controller.EvaluateMarketQuotes(
                "T8_MAIN_AXE_1",
                [new CurrentAlertMarketQuote("Black Market", true, 0, DateTime.MinValue, 175_000, now.AddMinutes(-5))],
                now);
            events.Should().ContainSingle(e => e.AlertType == CurrentItemAlertType.BlackMarketBuyOrder && !e.PlaySound);
            controller.IsBlackMarketBuyOrderAlertActive("T8_MAIN_AXE_1").Should().BeFalse();
            controller.IsPriceAlertActive("T8_MAIN_AXE_1").Should().BeTrue();
            controller.IsAvailabilityAlertActive("T8_MAIN_AXE_1").Should().BeTrue();
            items["T8_MAIN_AXE_1"].IsAlertActive.Should().BeTrue();

            controller.StopAllAlerts();
            controller.ActiveAlertCount.Should().Be(0);
            items["T8_MAIN_AXE_1"].IsAlertActive.Should().BeFalse();
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Test]
    public void ItemDetailsV10_Cooldown_HistoryFilter_SpellParser_AndInfoResolver_WorkDeterministically()
    {
        var clock = new DateTimeOffset(2026, 11, 26, 15, 0, 0, TimeSpan.Zero);
        var cooldown = new CurrentItemRefreshCooldownTracker(() => clock);
        cooldown.TryStart("T8_MAIN_AXE", out var rem1).Should().BeTrue();
        rem1.Should().Be(TimeSpan.FromSeconds(30));

        clock = clock.AddSeconds(12);
        cooldown.TryStart("T8_MAIN_AXE", out var rem2).Should().BeFalse();
        rem2.Should().Be(TimeSpan.FromSeconds(18));

        clock = clock.AddSeconds(18);
        cooldown.TryStart("T8_MAIN_AXE", out _).Should().BeTrue();

        var now = clock.UtcDateTime;
        var historyPoints = new[]
        {
            new ItemWindowMarketHistoryPoint(10, 1000, now.AddDays(-2)),
            new ItemWindowMarketHistoryPoint(5, 1100, now.AddDays(-20)),
            new ItemWindowMarketHistoryPoint(2, 1200, now.AddDays(-120))
        };
        CurrentHistoryTimeRange.FilterPoints(historyPoints, 7, now).Should().HaveCount(1);
        CurrentHistoryTimeRange.FilterPoints(historyPoints, 30, now).Should().HaveCount(2);
        CurrentHistoryTimeRange.FilterPoints(historyPoints, 0, now).Should().HaveCount(3);

        // Spell description parser & type extraction
        var rawDesc = "Deals [dmg][ff0000]{0} damage[-]\r\nand applies [cc]stun[/cc] [other]note[/other].";
        CurrentItemSpellParser.ParsePlainDescription(rawDesc)
            .Should().Be("Deals - damage\nand applies stun note.");

        var segments = CurrentItemSpellParser.ParseDescriptionSegments(rawDesc);
        segments.Should().Contain(s => s.Text == "- damage" && s.TypeKey == "damage" && s.IsBold && s.ColorHex == "ff0000");
        segments.Should().Contain(s => s.Text == "stun" && s.TypeKey == "crowdcontrol" && s.IsBold);

        CurrentItemSpellParser.ExtractSpellTypeKeys("healing", null, "activespell", rawDesc)
            .Should().Equal("heal", "damage", "crowdcontrol");
        CurrentItemSpellParser.ExtractSpellTypeKeys(null, null, "passivespell", "Plain passive")
            .Should().Equal("passive");

        var statBlock = "[b]Energy Cost:[/b]\u00A7$energyusage$\nCooldown:\u00A7$recastdelay$";
        CurrentItemSpellParser.ParseStatBlockLabel(statBlock, "energyusage", "Fallback").Should().Be("Energy Cost");
        CurrentItemSpellParser.ParseStatBlockLabel(statBlock, "recastdelay", "Fallback").Should().Be("Cooldown");
        CurrentItemSpellParser.ParseStatBlockLabel(statBlock, "missing", "Fallback").Should().Be("Fallback");

        // ItemInformationResolver with cyclic spell-list reference & enchanted item power
        var baseAxe = new CurrentItemDetailsMetadata(
            UniqueName: "T4_MAIN_AXE",
            ItemType: ItemCatalogType.Weapon,
            ItemPower: "700",
            CraftingSpellListReference: "T8_MAIN_AXE", // intentional cycle
            CraftSpells:
            [
                new CurrentItemCraftSpellRef("RENDING_STRIKE"),
                new CurrentItemCraftSpellRef("PASSIVE_DEEP_CUTS", Slots: "4")
            ]);
        var tier8Axe = new CurrentItemDetailsMetadata(
            UniqueName: "T8_MAIN_AXE",
            ItemType: ItemCatalogType.Weapon,
            ItemPower: "1100",
            CraftingSpellListReference: "T4_MAIN_AXE",
            CraftSpells:
            [
                new CurrentItemCraftSpellRef("RENDING_SPIN"),
                new CurrentItemCraftSpellRef("RENDING_STRIKE") // duplicate should be deduped
            ],
            Enchantments: [new CurrentItemEnchantmentDetails(2, ItemPower: "1300")],
            AttackType: "physical",
            AttackDamage: "120",
            AttackSpeed: "1.2",
            AttackRange: "3",
            HitPointsRegenerationBonus: "2.5");
        var potion = new CurrentItemDetailsMetadata(
            UniqueName: "T6_POTION_HEAL",
            ItemType: ItemCatalogType.Consumable,
            ConsumeSpell: "POTION_HEAL_BASE",
            Enchantments: [new CurrentItemEnchantmentDetails(1, ConsumeSpell: "POTION_HEAL_E1")]);

        var infoResolver = new CurrentItemInformationResolver([baseAxe, tier8Axe, potion]);
        var axeSpells = infoResolver.GetSpells(tier8Axe, 2);
        axeSpells.ActiveSpellUniqueNames.Should().Equal("RENDING_STRIKE", "RENDING_SPIN");
        axeSpells.PassiveSpellUniqueNames.Should().Equal("PASSIVE_DEEP_CUTS");

        var potionSpells = infoResolver.GetSpells(potion, 1);
        potionSpells.ActiveSpellUniqueNames.Should().Equal("POTION_HEAL_E1");

        infoResolver.GetItemPower(tier8Axe, 2).Should().Be(1300d);
        var stats = infoResolver.GetStats(tier8Axe, 2);
        stats.Should().Contain(s => s.TranslationKey == "ITEM_POWER" && s.Value == 1300d);
        stats.Should().Contain(s => s.TranslationKey == "@ITEMDETAILS_STATS_ATTACKDAMAGE_PHYSICAL" && s.Value == 120d);
    }
}
