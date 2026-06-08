namespace StatisticsAnalysisTool.ApplicationCore.Crafting;

public enum CurrentCraftingResourceKind
{
    Standard = 0,
    Artefact = 1,
    Favor = 2,
    Alchemy = 3,
    AvalonianEnergy = 4,
    TomeOfInsight = 5,
    Essence = 6,
    Special = 7
}

public enum CurrentCraftingPricePreference
{
    HigherIsBetter = 0,
    LowerIsBetter = 1
}

public enum CurrentCraftingJournalType
{
    Unknown = 0,
    JournalMage = 1,
    JournalHunter = 2,
    JournalWarrior = 3,
    JournalToolMaker = 4
}

public sealed class CurrentCraftingResourceInput
{
    public string UniqueName { get; set; } = string.Empty;
    public decimal QuantityPerRun { get; set; }
    public decimal UnitPrice { get; set; }
    public double UnitWeight { get; set; }
    public bool IsReturnable { get; set; } = true;
    public decimal? MaxReturnQuantityPerRun { get; set; }
    public CurrentCraftingResourceKind ResourceKind { get; set; } = CurrentCraftingResourceKind.Standard;
}

public sealed class CurrentCraftingResourceResult
{
    public string UniqueName { get; set; } = string.Empty;
    public CurrentCraftingResourceKind ResourceKind { get; set; }
    public bool IsReturnable { get; set; }
    public decimal QuantityPerRun { get; set; }
    public decimal GrossQuantity { get; set; }
    public decimal ExpectedReturnQuantity { get; set; }
    public decimal NetQuantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal GrossCost { get; set; }
    public decimal NetCost { get; set; }
    public double GrossWeight { get; set; }
    public double ExpectedReturnWeight { get; set; }
}

public sealed class CurrentCraftingJournalInput
{
    public string EmptyJournalUniqueName { get; set; } = string.Empty;
    public string FullJournalUniqueName { get; set; } = string.Empty;
    public decimal FamePerRun { get; set; }
    public decimal MaxFamePerJournal { get; set; }
    public decimal EmptyJournalPrice { get; set; }
    public decimal FullJournalPrice { get; set; }
    public double UnitWeight { get; set; }
}

public sealed class CurrentCraftingJournalResult
{
    public string EmptyJournalUniqueName { get; set; } = string.Empty;
    public string FullJournalUniqueName { get; set; } = string.Empty;
    public decimal TotalFame { get; set; }
    public decimal MaxFamePerJournal { get; set; }
    public int RequiredEmptyJournals { get; set; }
    public int ExpectedFullJournals { get; set; }
    public decimal PartialJournalFame { get; set; }
    public decimal PartialJournalPercent { get; set; }
    public decimal EmptyJournalPrice { get; set; }
    public decimal FullJournalPrice { get; set; }
    public decimal TotalEmptyJournalCosts { get; set; }
    public decimal TotalFullJournalRevenue { get; set; }
    public double TotalJournalWeight { get; set; }
}

public sealed class CurrentCraftingCalculationInput
{
    public string ItemUniqueName { get; set; } = string.Empty;
    public int CraftingRuns { get; set; } = 1;
    public int AmountCrafted { get; set; } = 1;
    public decimal ReturnRatePercent { get; set; }
    public bool UsesFocus { get; set; }
    public decimal OutputUnitPrice { get; set; }
    public decimal StationFee { get; set; }
    public decimal NutritionConsumedPerRun { get; set; }
    public decimal SalesTaxPercent { get; set; }
    public decimal SetupFeePercent { get; set; } = 2.5m;
    public decimal OtherCosts { get; set; }
    public double OutputUnitWeight { get; set; }
    public List<CurrentCraftingResourceInput> Resources { get; set; } = [];
    public CurrentCraftingJournalInput? Journal { get; set; }
}

public sealed class CurrentCraftingCalculationResult
{
    public int CraftingRuns { get; set; }
    public int AmountCrafted { get; set; }
    public int OutputQuantity { get; set; }
    public decimal ReturnRatePercent { get; set; }
    public bool UsesFocus { get; set; }
    public List<CurrentCraftingResourceResult> Resources { get; set; } = [];
    public CurrentCraftingJournalResult? Journal { get; set; }
    public decimal GrossMaterialCosts { get; set; }
    public decimal NetMaterialCosts { get; set; }
    public decimal NonReturnableMaterialCosts { get; set; }
    public decimal StationFee { get; set; }
    public decimal NutritionConsumed { get; set; }
    public decimal SalesTax { get; set; }
    public decimal SetupFee { get; set; }
    public decimal OtherCosts { get; set; }
    public decimal JournalCosts { get; set; }
    public decimal JournalRevenue { get; set; }
    public decimal SalesRevenueGross { get; set; }
    public decimal SalesRevenueNet { get; set; }
    public decimal TotalCosts { get; set; }
    public decimal Profit { get; set; }
    public decimal RoiPercent { get; set; }
    public decimal BreakEvenPrice { get; set; }
    public decimal ProfitPerItem { get; set; }
    public double WeightBeforeCrafting { get; set; }
    public double WeightAfterCrafting { get; set; }

    public bool IsProfitPositive => Profit > 0m;
    public bool IsProfitNegative => Profit < 0m;
    public bool IsRoiPositive => RoiPercent > 0m;
    public bool IsRoiNegative => RoiPercent < 0m;
    public bool IsProfitPerItemPositive => ProfitPerItem > 0m;
    public bool IsProfitPerItemNegative => ProfitPerItem < 0m;
}

public sealed class CurrentSavedCraftingResourceDto
{
    public string UniqueName { get; set; } = string.Empty;
    public decimal QuantityPerRun { get; set; }
    public double UnitWeight { get; set; }
    public bool IsReturnable { get; set; }
    public decimal? MaxReturnQuantityPerRun { get; set; }
    public CurrentCraftingResourceKind ResourceKind { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal GrossQuantity { get; set; }
    public decimal ExpectedReturnQuantity { get; set; }
    public decimal NetQuantity { get; set; }
    public decimal GrossCost { get; set; }
    public decimal NetCost { get; set; }
}

public sealed class CurrentSavedCraftingJournalDto
{
    public string EmptyJournalUniqueName { get; set; } = string.Empty;
    public string FullJournalUniqueName { get; set; } = string.Empty;
    public decimal FamePerRun { get; set; }
    public decimal MaxFamePerJournal { get; set; }
    public double UnitWeight { get; set; }
    public decimal EmptyJournalPrice { get; set; }
    public decimal FullJournalPrice { get; set; }
    public int RequiredEmptyJournals { get; set; }
    public int ExpectedFullJournals { get; set; }
    public decimal PartialJournalPercent { get; set; }
    public decimal TotalEmptyJournalCosts { get; set; }
    public decimal TotalFullJournalRevenue { get; set; }
}

public sealed class CurrentSavedCraftingDto
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string ItemUniqueName { get; set; } = string.Empty;
    public int CraftingRuns { get; set; } = 1;
    public int AmountCrafted { get; set; } = 1;
    public bool UsesFocus { get; set; }
    public decimal ReturnRatePercent { get; set; }
    public decimal DailyBonusPercent { get; set; }
    public int HideoutBonusLevel { get; set; }
    public decimal HideoutGeneralistBonusPercent { get; set; }
    public decimal HideoutSpecialistBonusPercent { get; set; }
    public string CraftingLocationId { get; set; } = string.Empty;
    public string CraftingLocationName { get; set; } = string.Empty;
    public string CraftingContext { get; set; } = string.Empty;
    public decimal StationFee { get; set; }
    public decimal SalesTaxPercent { get; set; } = 4.0m;
    public decimal SetupFeePercent { get; set; } = 2.5m;
    public decimal OtherCosts { get; set; }
    public decimal OutputUnitPrice { get; set; }
    public string Notes { get; set; } = string.Empty;
    public List<CurrentSavedCraftingResourceDto> Resources { get; set; } = [];
    public CurrentSavedCraftingJournalDto? Journal { get; set; }
    public DateTime LastChangedUtc { get; set; } = DateTime.UtcNow;
    public decimal NetMaterialCosts { get; set; }
    public decimal TotalCosts { get; set; }
    public decimal Profit { get; set; }
    public decimal ProfitPerItem { get; set; }
    public decimal RoiPercent { get; set; }
    public decimal BreakEvenPrice { get; set; }
}
