using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Crafting;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using WpfCrafting = StatisticsAnalysisTool.Crafting;
using WpfEnums = StatisticsAnalysisTool.Enumerations;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class CurrentCraftingV10FoundationTests
{
    [Test]
    public void Enums_MatchWpfContracts()
    {
        ((int)CurrentCraftingResourceKind.Standard).Should().Be((int)WpfCrafting.CraftingResourceKind.Standard);
        ((int)CurrentCraftingResourceKind.Artefact).Should().Be((int)WpfCrafting.CraftingResourceKind.Artefact);
        ((int)CurrentCraftingResourceKind.Special).Should().Be((int)WpfCrafting.CraftingResourceKind.Special);

        ((int)CurrentCraftingPricePreference.HigherIsBetter).Should().Be((int)WpfCrafting.CraftingPricePreference.HigherIsBetter);
        ((int)CurrentCraftingPricePreference.LowerIsBetter).Should().Be((int)WpfCrafting.CraftingPricePreference.LowerIsBetter);

        ((int)CurrentCraftingJournalType.Unknown).Should().Be((int)WpfEnums.CraftingJournalType.Unknown);
        ((int)CurrentCraftingJournalType.JournalMage).Should().Be((int)WpfEnums.CraftingJournalType.JournalMage);
        ((int)CurrentCraftingJournalType.JournalHunter).Should().Be((int)WpfEnums.CraftingJournalType.JournalHunter);
        ((int)CurrentCraftingJournalType.JournalWarrior).Should().Be((int)WpfEnums.CraftingJournalType.JournalWarrior);
        ((int)CurrentCraftingJournalType.JournalToolMaker).Should().Be((int)WpfEnums.CraftingJournalType.JournalToolMaker);
    }

    [Test]
    public void CraftingCalculator_MatchesWpfOracleExactlyAcrossAllFields()
    {
        var wpfInput = new WpfCrafting.CraftingCalculationInput
        {
            ItemUniqueName = "T8_2H_AXE_AVALON@2",
            CraftingRuns = 7,
            AmountCrafted = 1,
            ReturnRatePercent = 47.9m,
            UsesFocus = true,
            OutputUnitPrice = 620_000m,
            StationFee = 850m,
            NutritionConsumedPerRun = 115.2m,
            SalesTaxPercent = 4.0m,
            SetupFeePercent = 2.5m,
            OtherCosts = 15_000m,
            OutputUnitWeight = 7.4,
            Resources =
            [
                new WpfCrafting.CraftingResourceInput
                {
                    UniqueName = "T8_METALBAR_LEVEL2@2",
                    QuantityPerRun = 20m,
                    UnitPrice = 14_500m,
                    UnitWeight = 1.2,
                    IsReturnable = true,
                    MaxReturnQuantityPerRun = 8m,
                    ResourceKind = WpfCrafting.CraftingResourceKind.Standard
                },
                new WpfCrafting.CraftingResourceInput
                {
                    UniqueName = "T8_PLANKS_LEVEL2@2",
                    QuantityPerRun = 12m,
                    UnitPrice = 11_200m,
                    UnitWeight = 1.0,
                    IsReturnable = true,
                    ResourceKind = WpfCrafting.CraftingResourceKind.Standard
                },
                new WpfCrafting.CraftingResourceInput
                {
                    UniqueName = "T8_ARTEFACT_2H_AXE_AVALON",
                    QuantityPerRun = 1m,
                    UnitPrice = 240_000m,
                    UnitWeight = 0.5,
                    IsReturnable = false,
                    ResourceKind = WpfCrafting.CraftingResourceKind.Artefact
                }
            ],
            Journal = new WpfCrafting.CraftingJournalInput
            {
                EmptyJournalUniqueName = "T8_JOURNAL_WARRIOR_EMPTY",
                FullJournalUniqueName = "T8_JOURNAL_WARRIOR_FULL",
                FamePerRun = 17_856m,
                MaxFamePerJournal = 30_000m,
                EmptyJournalPrice = 32_000m,
                FullJournalPrice = 138_000m,
                UnitWeight = 0.4
            }
        };

        var portableInput = new CurrentCraftingCalculationInput
        {
            ItemUniqueName = wpfInput.ItemUniqueName,
            CraftingRuns = wpfInput.CraftingRuns,
            AmountCrafted = wpfInput.AmountCrafted,
            ReturnRatePercent = wpfInput.ReturnRatePercent,
            UsesFocus = wpfInput.UsesFocus,
            OutputUnitPrice = wpfInput.OutputUnitPrice,
            StationFee = wpfInput.StationFee,
            NutritionConsumedPerRun = wpfInput.NutritionConsumedPerRun,
            SalesTaxPercent = wpfInput.SalesTaxPercent,
            SetupFeePercent = wpfInput.SetupFeePercent,
            OtherCosts = wpfInput.OtherCosts,
            OutputUnitWeight = wpfInput.OutputUnitWeight,
            Resources = wpfInput.Resources.Select(r => new CurrentCraftingResourceInput
            {
                UniqueName = r.UniqueName,
                QuantityPerRun = r.QuantityPerRun,
                UnitPrice = r.UnitPrice,
                UnitWeight = r.UnitWeight,
                IsReturnable = r.IsReturnable,
                MaxReturnQuantityPerRun = r.MaxReturnQuantityPerRun,
                ResourceKind = (CurrentCraftingResourceKind)(int)r.ResourceKind
            }).ToList(),
            Journal = new CurrentCraftingJournalInput
            {
                EmptyJournalUniqueName = wpfInput.Journal.EmptyJournalUniqueName,
                FullJournalUniqueName = wpfInput.Journal.FullJournalUniqueName,
                FamePerRun = wpfInput.Journal.FamePerRun,
                MaxFamePerJournal = wpfInput.Journal.MaxFamePerJournal,
                EmptyJournalPrice = wpfInput.Journal.EmptyJournalPrice,
                FullJournalPrice = wpfInput.Journal.FullJournalPrice,
                UnitWeight = wpfInput.Journal.UnitWeight
            }
        };

        var expected = new WpfCrafting.CraftingCalculator().Calculate(wpfInput);
        var actual = new CurrentCraftingCalculator().Calculate(portableInput);

        actual.OutputQuantity.Should().Be(expected.OutputQuantity);
        actual.NutritionConsumed.Should().Be(expected.NutritionConsumed);
        actual.StationFee.Should().Be(expected.StationFee);
        actual.GrossMaterialCosts.Should().Be(expected.GrossMaterialCosts);
        actual.NetMaterialCosts.Should().Be(expected.NetMaterialCosts);
        actual.NonReturnableMaterialCosts.Should().Be(expected.NonReturnableMaterialCosts);
        actual.SalesRevenueGross.Should().Be(expected.SalesRevenueGross);
        actual.SalesTax.Should().Be(expected.SalesTax);
        actual.SetupFee.Should().Be(expected.SetupFee);
        actual.SalesRevenueNet.Should().Be(expected.SalesRevenueNet);
        actual.JournalCosts.Should().Be(expected.JournalCosts);
        actual.JournalRevenue.Should().Be(expected.JournalRevenue);
        actual.TotalCosts.Should().Be(expected.TotalCosts);
        actual.Profit.Should().Be(expected.Profit);
        actual.RoiPercent.Should().Be(expected.RoiPercent);
        actual.BreakEvenPrice.Should().Be(expected.BreakEvenPrice);
        actual.ProfitPerItem.Should().Be(expected.ProfitPerItem);
        actual.WeightBeforeCrafting.Should().BeApproximately(expected.WeightBeforeCrafting, 1e-9);
        actual.WeightAfterCrafting.Should().BeApproximately(expected.WeightAfterCrafting, 1e-9);

        actual.Journal.Should().NotBeNull();
        actual.Journal!.RequiredEmptyJournals.Should().Be(expected.Journal.RequiredEmptyJournals);
        actual.Journal.ExpectedFullJournals.Should().Be(expected.Journal.ExpectedFullJournals);
        actual.Journal.PartialJournalFame.Should().Be(expected.Journal.PartialJournalFame);
        actual.Journal.PartialJournalPercent.Should().Be(expected.Journal.PartialJournalPercent);
        actual.Resources.Select(x => (x.UniqueName, x.ExpectedReturnQuantity, x.NetQuantity, x.NetCost))
            .Should().Equal(expected.Resources.Select(x => (x.UniqueName, x.ExpectedReturnQuantity, x.NetQuantity, x.NetCost)));
    }

    [Test]
    public void CraftingRules_ComputeNutrition_HideoutBonuses_JournalTypes_AndBaseFame()
    {
        CurrentCraftingRules.GetNutritionConsumedPerRun(1024).Should().Be(115.2m);
        CurrentCraftingRules.GetNutritionConsumedPerRun(0).Should().Be(0m);

        var hideoutLevel = new HideoutPowerLevel("5", "0.10", "0.25");
        var specialistOutlands = new CraftingLocationResult("4001", "Astolat", "OPENPVP_BLACK_4", 15m, 15m);
        var generalistOutlands = new CraftingLocationResult("4002", "Sunfang", "OPENPVP_BLACK_4", 15m, 0m);
        var royalCity = new CraftingLocationResult("1002", "Lymhurst", "PLAYERCITY", 18m, 15m);

        // Hideout generalist + specialist bonuses stack in Outlands when matching modifier > 0: 30 + 10 + (10 + 25) = 75%
        CurrentCraftingRules.ComputeEffectiveCraftingBonusPercent(specialistOutlands, 10m, hideoutLevel)
            .Should().Be(75m);
        // Outlands without matching specialty applies generalist hideout bonus only: 15 + 10 + 10 = 35%
        CurrentCraftingRules.ComputeEffectiveCraftingBonusPercent(generalistOutlands, 10m, hideoutLevel)
            .Should().Be(35m);
        // Hideout bonus does NOT apply in Royal City: 33 + 10 + 0 = 43%
        CurrentCraftingRules.ComputeEffectiveCraftingBonusPercent(royalCity, 10m, hideoutLevel)
            .Should().Be(43m);

        CurrentCraftingRules.GetCraftingJournalType("T8_OFF_BOOK", "offhand")
            .Should().Be(CurrentCraftingJournalType.JournalMage);
        CurrentCraftingRules.GetCraftingJournalType("T8_CAPEITEM_FW_MARTLOCK", "cape")
            .Should().Be(CurrentCraftingJournalType.JournalToolMaker);
        CurrentCraftingRules.GetCraftingJournalType("T8_MAIN_AXE", "axe")
            .Should().Be(CurrentCraftingJournalType.JournalWarrior);
        CurrentCraftingRules.GetJournalUniqueNames(8, CurrentCraftingJournalType.JournalHunter)
            .Should().Be(("T8_JOURNAL_HUNTER_EMPTY", "T8_JOURNAL_HUNTER_FULL"));

        CurrentCraftingRules.GetTotalBaseFame(32, tier: 8, enchantmentLevel: 2).Should().Be(32 * 5580);
        CurrentCraftingRules.GetTotalBaseFame(16, tier: 4, enchantmentLevel: 0).Should().Be(16 * 22.5);
    }

    [Test]
    public async Task SavedCraftingStoreAndHost_MigrateLegacyNotes_PersistAtomically_AndIntegrateWithGlobalSave()
    {
        var root = Path.Combine(Path.GetTempPath(), "sat-crafting-v10-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            var craftingsPath = Path.Combine(root, CurrentSavedCraftingStore.DefaultFileName);
            var legacyNotesPath = Path.Combine(root, CurrentSavedCraftingStore.LegacyNotesFileName);
            var now = new DateTime(2026, 11, 26, 14, 40, 0, DateTimeKind.Utc);

            var store = new CurrentSavedCraftingStore(craftingsPath, legacyNotesPath);
            var firstId = Guid.NewGuid();
            var secondId = Guid.NewGuid();
            await store.SaveAsync(
            [
                new CurrentSavedCraftingDto
                {
                    Id = firstId,
                    ItemUniqueName = "T8_MAIN_AXE",
                    Notes = string.Empty,
                    LastChangedUtc = now.AddMinutes(-5),
                    Profit = 100_000m
                },
                new CurrentSavedCraftingDto
                {
                    Id = secondId,
                    ItemUniqueName = "T8_MAIN_SWORD",
                    Notes = "Keep existing note",
                    LastChangedUtc = now,
                    Profit = 50_000m
                }
            ]);

            await File.WriteAllTextAsync(
                legacyNotesPath,
                """
                [
                  { "UniqueItemName": "t8_main_axe", "Note": "Old note" },
                  { "UniqueItemName": "T8_MAIN_AXE", "Note": "Latest migrated note" },
                  { "UniqueItemName": "T8_MAIN_SWORD", "Note": "Should not overwrite" }
                ]
                """);
            await File.WriteAllTextAsync(legacyNotesPath + ".tmp", "temp");

            var host = new CurrentSavedCraftingSessionHost(store);
            var loaded = await host.LoadAsync();
            loaded.Should().HaveCount(2);
            loaded[0].Id.Should().Be(secondId); // newest first
            loaded[0].Notes.Should().Be("Keep existing note");
            loaded[1].Id.Should().Be(firstId);
            loaded[1].Notes.Should().Be("Latest migrated note");
            File.Exists(legacyNotesPath).Should().BeFalse();
            File.Exists(legacyNotesPath + ".tmp").Should().BeFalse();

            if (OperatingSystem.IsLinux())
            {
                File.GetUnixFileMode(craftingsPath).Should().Be(UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            var participant = SessionGlobalSaveParticipants.Crafting(host);
            await participant.Save(now, CancellationToken.None);
            await participant.Quiesce(CancellationToken.None);

            (await host.DeleteAsync(firstId)).Should().BeFalse(); // blocked after quiesce
            await participant.Stop(now.AddMinutes(1), CancellationToken.None);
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
