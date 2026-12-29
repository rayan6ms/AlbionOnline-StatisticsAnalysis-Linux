using StatisticsAnalysisTool.ApplicationCore.GameData;

namespace StatisticsAnalysisTool.ApplicationCore.Crafting;

public static class CurrentCraftingRules
{
    public const decimal NutritionPerItemValue = 0.1125m;

    public static decimal GetNutritionConsumedPerRun(double itemValue)
    {
        return itemValue <= 0d
            ? 0m
            : (decimal)itemValue * NutritionPerItemValue;
    }

    public static bool IsHideoutCraftingLocation(
        string? clusterType,
        string? clusterId)
    {
        var type = clusterType ?? string.Empty;
        var id = clusterId ?? string.Empty;
        return type.Contains("OPENPVP_BLACK", StringComparison.OrdinalIgnoreCase)
               || type.Contains("TUNNEL", StringComparison.OrdinalIgnoreCase)
               || id.StartsWith("TNL-", StringComparison.OrdinalIgnoreCase);
    }

    public static decimal ComputeEffectiveCraftingBonusPercent(
        CraftingLocationResult? location,
        decimal dailyBonusPercent,
        HideoutPowerLevel? hideoutLevel)
    {
        var locationBonus = location?.TotalProductionBonusPercent ?? 0m;
        var hideoutBonus = 0m;
        if (location is not null
            && hideoutLevel is not null
            && IsHideoutCraftingLocation(location.ClusterType, location.ClusterId))
        {
            hideoutBonus = hideoutLevel.GeneralistBonusPercent
                + (location.MatchingModifierPercent > 0m
                    ? hideoutLevel.SpecialistBonusPercent
                    : 0m);
        }

        return locationBonus + dailyBonusPercent + hideoutBonus;
    }

    public static decimal ComputeExpectedReturnRatePercent(
        CraftingLocationResult? location,
        decimal dailyBonusPercent,
        HideoutPowerLevel? hideoutLevel,
        bool usesFocus)
    {
        var effectiveBonus = ComputeEffectiveCraftingBonusPercent(
            location,
            dailyBonusPercent,
            hideoutLevel);
        return CraftingModifierCatalog.GetExpectedReturnRatePercent(
            effectiveBonus,
            usesFocus);
    }

    public static CurrentCraftingJournalType GetCraftingJournalType(
        string? uniqueName,
        string? craftingCategory)
    {
        var name = uniqueName ?? string.Empty;
        if (craftingCategory is "offhand" or null)
        {
            if (name.Contains("OFF_SHIELD", StringComparison.Ordinal)
                || name.Contains("OFF_SCHIELD", StringComparison.Ordinal)
                || name.Contains("OFF_TOWERSHIELD", StringComparison.Ordinal)
                || name.Contains("OFF_SPIKEDSHIELD", StringComparison.Ordinal))
            {
                return CurrentCraftingJournalType.JournalWarrior;
            }

            if (name.Contains("OFF_JESTERCANE", StringComparison.Ordinal)
                || name.Contains("OFF_TORCH", StringComparison.Ordinal)
                || name.Contains("OFF_LAMP", StringComparison.Ordinal)
                || name.Contains("OFF_TALISMAN", StringComparison.Ordinal)
                || name.Contains("OFF_HORN", StringComparison.Ordinal))
            {
                return CurrentCraftingJournalType.JournalHunter;
            }

            if (name.Contains("OFF_CENSER", StringComparison.Ordinal)
                || name.Contains("OFF_TOTEM", StringComparison.Ordinal)
                || name.Contains("OFF_DEMONSKULL", StringComparison.Ordinal)
                || name.Contains("OFF_ORB", StringComparison.Ordinal)
                || name.Contains("OFF_BOOK", StringComparison.Ordinal))
            {
                return CurrentCraftingJournalType.JournalMage;
            }
        }

        if (name.Contains("_CAPE", StringComparison.Ordinal)
            || name.Contains("_BAG", StringComparison.Ordinal)
            || name.Contains("_BAG_INSIGHT", StringComparison.Ordinal))
        {
            return CurrentCraftingJournalType.JournalToolMaker;
        }

        return craftingCategory switch
        {
            "tools" or "gatherergear" or "trackingtool" =>
                CurrentCraftingJournalType.JournalToolMaker,
            "cloth_helmet" or "cloth_armor" or "cloth_shoes"
                or "cursestaff" or "firestaff" or "froststaff"
                or "arcanestaff" or "holystaff" =>
                CurrentCraftingJournalType.JournalMage,
            "plate_helmet" or "plate_armor" or "plate_shoes"
                or "crossbow" or "axe" or "sword" or "hammer"
                or "mace" or "knuckles" =>
                CurrentCraftingJournalType.JournalWarrior,
            "leather_helmet" or "leather_armor" or "leather_shoes"
                or "bow" or "naturestaff" or "dagger" or "spear"
                or "quarterstaff" or "shapeshifterstaff" =>
                CurrentCraftingJournalType.JournalHunter,
            _ => CurrentCraftingJournalType.Unknown
        };
    }

    public static (string EmptyUniqueName, string FullUniqueName)? GetJournalUniqueNames(
        int tier,
        CurrentCraftingJournalType journalType)
    {
        var prefix = journalType switch
        {
            CurrentCraftingJournalType.JournalMage => $"T{tier}_JOURNAL_MAGE",
            CurrentCraftingJournalType.JournalHunter => $"T{tier}_JOURNAL_HUNTER",
            CurrentCraftingJournalType.JournalWarrior => $"T{tier}_JOURNAL_WARRIOR",
            CurrentCraftingJournalType.JournalToolMaker => $"T{tier}_JOURNAL_TOOLMAKER",
            _ => null
        };
        return prefix is null ? null : ($"{prefix}_EMPTY", $"{prefix}_FULL");
    }

    public static double GetTotalBaseFame(
        int numberOfMaterials,
        int tier,
        int enchantmentLevel)
    {
        return (tier, enchantmentLevel) switch
        {
            (2, 0) => numberOfMaterials * 1.5,
            (3, 0) => numberOfMaterials * 7.5,
            (4, 0) => numberOfMaterials * 22.5,
            (4, 1) => numberOfMaterials * 45,
            (4, 2) => numberOfMaterials * 90,
            (4, 3) => numberOfMaterials * 180,
            (4, 4) => numberOfMaterials * 360,
            (5, 0) => numberOfMaterials * 90,
            (5, 1) => numberOfMaterials * 180,
            (5, 2) => numberOfMaterials * 360,
            (5, 3) => numberOfMaterials * 720,
            (5, 4) => numberOfMaterials * 1440,
            (6, 0) => numberOfMaterials * 270,
            (6, 1) => numberOfMaterials * 540,
            (6, 2) => numberOfMaterials * 1080,
            (6, 3) => numberOfMaterials * 2160,
            (6, 4) => numberOfMaterials * 4320,
            (7, 0) => numberOfMaterials * 645,
            (7, 1) => numberOfMaterials * 1290,
            (7, 2) => numberOfMaterials * 2580,
            (7, 3) => numberOfMaterials * 5160,
            (7, 4) => numberOfMaterials * 10320,
            (8, 0) => numberOfMaterials * 1395,
            (8, 1) => numberOfMaterials * 2790,
            (8, 2) => numberOfMaterials * 5580,
            (8, 3) => numberOfMaterials * 11160,
            (8, 4) => numberOfMaterials * 22320,
            _ => 0
        };
    }
}

public sealed class CurrentCraftingCalculator
{
    public CurrentCraftingCalculationResult Calculate(CurrentCraftingCalculationInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var craftingRuns = Math.Max(0, input.CraftingRuns);
        var amountCrafted = Math.Max(1, input.AmountCrafted);
        var outputQuantity = craftingRuns * amountCrafted;
        var clampedReturnRatePercent = Math.Clamp(input.ReturnRatePercent, 0m, 100m);
        var returnRate = clampedReturnRatePercent / 100m;

        var result = new CurrentCraftingCalculationResult
        {
            CraftingRuns = craftingRuns,
            AmountCrafted = amountCrafted,
            OutputQuantity = outputQuantity,
            ReturnRatePercent = clampedReturnRatePercent,
            UsesFocus = input.UsesFocus,
            NutritionConsumed = RoundQuantity(Math.Max(0m, input.NutritionConsumedPerRun) * craftingRuns),
            StationFee = CalculateStationFee(input.StationFee, input.NutritionConsumedPerRun, craftingRuns),
            OtherCosts = RoundSilver(input.OtherCosts)
        };

        foreach (var resource in input.Resources ?? [])
        {
            if (resource is null)
            {
                continue;
            }

            var grossQuantity = resource.QuantityPerRun * craftingRuns;
            var expectedReturnQuantity = GetExpectedReturnQuantity(
                resource,
                grossQuantity,
                craftingRuns,
                returnRate);
            var netQuantity = Math.Max(0m, grossQuantity - expectedReturnQuantity);

            result.Resources.Add(new CurrentCraftingResourceResult
            {
                UniqueName = resource.UniqueName,
                ResourceKind = resource.ResourceKind,
                IsReturnable = resource.IsReturnable,
                QuantityPerRun = resource.QuantityPerRun,
                GrossQuantity = RoundQuantity(grossQuantity),
                ExpectedReturnQuantity = RoundQuantity(expectedReturnQuantity),
                NetQuantity = RoundQuantity(netQuantity),
                UnitPrice = RoundSilver(resource.UnitPrice),
                GrossCost = RoundSilver(grossQuantity * resource.UnitPrice),
                NetCost = RoundSilver(netQuantity * resource.UnitPrice),
                GrossWeight = (double)grossQuantity * resource.UnitWeight,
                ExpectedReturnWeight = (double)expectedReturnQuantity * resource.UnitWeight
            });
        }

        result.GrossMaterialCosts = RoundSilver(result.Resources.Sum(x => x.GrossCost));
        result.NetMaterialCosts = RoundSilver(result.Resources.Sum(x => x.NetCost));
        result.NonReturnableMaterialCosts = RoundSilver(
            result.Resources.Where(x => !x.IsReturnable).Sum(x => x.NetCost));
        result.SalesRevenueGross = RoundSilver(outputQuantity * input.OutputUnitPrice);
        result.SalesTax = RoundSilver(
            result.SalesRevenueGross * Math.Clamp(input.SalesTaxPercent, 0m, 100m) / 100m);
        result.SetupFee = RoundSilver(
            result.SalesRevenueGross * Math.Clamp(input.SetupFeePercent, 0m, 100m) / 100m);
        result.SalesRevenueNet = RoundSilver(
            result.SalesRevenueGross - result.SalesTax - result.SetupFee);
        result.Journal = CalculateJournal(input.Journal, craftingRuns);
        result.JournalCosts = result.Journal?.TotalEmptyJournalCosts ?? 0m;
        result.JournalRevenue = result.Journal?.TotalFullJournalRevenue ?? 0m;
        result.TotalCosts = RoundSilver(
            result.NetMaterialCosts + result.StationFee + result.JournalCosts + result.OtherCosts);
        result.Profit = RoundSilver(
            result.SalesRevenueNet + result.JournalRevenue - result.TotalCosts);
        result.RoiPercent = result.TotalCosts > 0m
            ? RoundPercent(result.Profit / result.TotalCosts * 100m)
            : 0m;
        result.BreakEvenPrice = CalculateBreakEvenPrice(
            result,
            input.SalesTaxPercent,
            input.SetupFeePercent);
        result.ProfitPerItem = outputQuantity > 0
            ? RoundSilver(result.Profit / outputQuantity)
            : 0m;
        result.WeightBeforeCrafting =
            result.Resources.Sum(x => x.GrossWeight)
            + (result.Journal?.TotalJournalWeight ?? 0d);
        result.WeightAfterCrafting =
            (outputQuantity * input.OutputUnitWeight)
            + result.Resources.Sum(x => x.ExpectedReturnWeight)
            + (result.Journal?.TotalJournalWeight ?? 0d);

        return result;
    }

    private static decimal CalculateStationFee(
        decimal usageFeePerHundredNutrition,
        decimal nutritionConsumedPerRun,
        int craftingRuns)
    {
        if (usageFeePerHundredNutrition <= 0m
            || nutritionConsumedPerRun <= 0m
            || craftingRuns <= 0)
        {
            return 0m;
        }

        return RoundSilver(
            usageFeePerHundredNutrition * nutritionConsumedPerRun * craftingRuns / 100m);
    }

    private static decimal GetExpectedReturnQuantity(
        CurrentCraftingResourceInput resource,
        decimal grossQuantity,
        int craftingRuns,
        decimal returnRate)
    {
        if (!resource.IsReturnable || grossQuantity <= 0m || returnRate <= 0m)
        {
            return 0m;
        }

        var expectedReturn = grossQuantity * returnRate;
        if (resource.MaxReturnQuantityPerRun is not > 0m)
        {
            return expectedReturn;
        }

        var maxReturn = resource.MaxReturnQuantityPerRun.Value * craftingRuns;
        return Math.Min(expectedReturn, maxReturn);
    }

    private static CurrentCraftingJournalResult? CalculateJournal(
        CurrentCraftingJournalInput? journal,
        int craftingRuns)
    {
        if (journal is not { MaxFamePerJournal: > 0m }
            || journal.FamePerRun <= 0m
            || craftingRuns <= 0)
        {
            return null;
        }

        var totalFame = journal.FamePerRun * craftingRuns;
        var requiredEmpty = (int)Math.Ceiling(totalFame / journal.MaxFamePerJournal);
        var expectedFull = (int)Math.Floor(totalFame / journal.MaxFamePerJournal);
        var partialFame = totalFame % journal.MaxFamePerJournal;

        return new CurrentCraftingJournalResult
        {
            EmptyJournalUniqueName = journal.EmptyJournalUniqueName,
            FullJournalUniqueName = journal.FullJournalUniqueName,
            TotalFame = RoundQuantity(totalFame),
            MaxFamePerJournal = RoundQuantity(journal.MaxFamePerJournal),
            RequiredEmptyJournals = requiredEmpty,
            ExpectedFullJournals = expectedFull,
            PartialJournalFame = RoundQuantity(partialFame),
            PartialJournalPercent = RoundPercent(partialFame / journal.MaxFamePerJournal * 100m),
            EmptyJournalPrice = RoundSilver(journal.EmptyJournalPrice),
            FullJournalPrice = RoundSilver(journal.FullJournalPrice),
            TotalEmptyJournalCosts = RoundSilver(requiredEmpty * journal.EmptyJournalPrice),
            TotalFullJournalRevenue = RoundSilver(expectedFull * journal.FullJournalPrice),
            TotalJournalWeight = requiredEmpty * journal.UnitWeight
        };
    }

    private static decimal CalculateBreakEvenPrice(
        CurrentCraftingCalculationResult result,
        decimal salesTaxPercent,
        decimal setupFeePercent)
    {
        if (result.OutputQuantity <= 0)
        {
            return 0m;
        }

        var taxMultiplier =
            1m - (Math.Clamp(salesTaxPercent, 0m, 100m) + Math.Clamp(setupFeePercent, 0m, 100m)) / 100m;
        if (taxMultiplier <= 0m)
        {
            return 0m;
        }

        var requiredRevenue = result.TotalCosts - result.JournalRevenue;
        return RoundSilver(requiredRevenue / result.OutputQuantity / taxMultiplier);
    }

    private static decimal RoundSilver(decimal value) =>
        Math.Round(value, 2, MidpointRounding.AwayFromZero);

    private static decimal RoundQuantity(decimal value) =>
        Math.Round(value, 4, MidpointRounding.AwayFromZero);

    private static decimal RoundPercent(decimal value) =>
        Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
