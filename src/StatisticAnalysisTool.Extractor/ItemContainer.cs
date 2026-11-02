namespace StatisticAnalysisTool.Extractor;

internal class ItemContainer : IdContainer
{
    public string? LocalizationNameVariable { get; set; }
    public string? LocalizationDescriptionVariable { get; set; }
    public Dictionary<string, string>? LocalizedNames { get; set; }
    public Dictionary<string, string>? LocalizedDescriptions { get; set; }
    public string? Tier { get; set; }
    public string? EnchantmentLevel { get; set; }
    public string? UiSprite { get; set; }
    public string? ShopCategory { get; set; }
    public string? ShopSubCategory2 { get; set; }
    public string? ShopSubCategory1 { get; set; }
    public string? ShopSubCategory3 { get; set; }
    public string? SlotType { get; set; }
    public string? ResourceType { get; set; }
    public string? ItemType { get; set; }
    public int InformationSchemaVersion { get; set; }
    public int GatheringSchemaVersion { get; set; } = 1;
    public string? FameValue { get; set; }
    public string? Weight { get; set; }
    public double Durability { get; set; }
    public bool CanBeOvercharged { get; set; }
    public bool ShowInMarketplace { get; set; }
}
