using StatisticsAnalysisTool.ApplicationCore.GameData;

namespace StatisticsAnalysisTool.ApplicationCore.Items;

public sealed record ItemWindowInformationProjection(
    bool IsAvailable,
    string? ShopCategory,
    string? ShopSubCategory1,
    double Durability,
    bool? CanBeOvercharged,
    bool? ShowInMarketplace,
    string? Weight);

public static class ItemWindowInformationService
{
    public static ItemWindowInformationProjection Create(
        ItemCatalogEntry? item)
    {
        return item is null
            ? Unavailable()
            : Create(item.ItemType, item.ItemWindowInformation);
    }

    public static ItemWindowInformationProjection Create(
        ItemCatalogType itemType,
        ItemWindowInformationMetadata? information)
    {
        if (information is null || !IsSupported(itemType))
        {
            return Unavailable();
        }

        return new ItemWindowInformationProjection(
            true,
            information.ShopCategory,
            information.ShopSubCategory1,
            HasDurability(itemType) ? information.Durability : 0,
            HasOvercharge(itemType)
                ? information.CanBeOvercharged
                : null,
            HasMarketplace(itemType)
                ? information.ShowInMarketplace
                : null,
            information.Weight);
    }

    private static bool IsSupported(ItemCatalogType itemType)
    {
        return itemType is
            ItemCatalogType.Weapon
            or ItemCatalogType.Equipment
            or ItemCatalogType.Simple
            or ItemCatalogType.Consumable
            or ItemCatalogType.ConsumableFromInventory
            or ItemCatalogType.Farmable
            or ItemCatalogType.Journal
            or ItemCatalogType.LabourerContract
            or ItemCatalogType.Furniture
            or ItemCatalogType.Hideout
            or ItemCatalogType.Mount
            or ItemCatalogType.CrystalLeague
            or ItemCatalogType.KillTrophy
            or ItemCatalogType.TrackingItem
            or ItemCatalogType.TransformationWeapon;
    }

    private static bool HasDurability(ItemCatalogType itemType)
    {
        return itemType is
            ItemCatalogType.Weapon
            or ItemCatalogType.Equipment
            or ItemCatalogType.Mount
            or ItemCatalogType.Furniture;
    }

    private static bool HasOvercharge(ItemCatalogType itemType)
    {
        return itemType is
            ItemCatalogType.Weapon
            or ItemCatalogType.Equipment;
    }

    private static bool HasMarketplace(ItemCatalogType itemType)
    {
        return itemType is
            ItemCatalogType.Weapon
            or ItemCatalogType.Equipment
            or ItemCatalogType.Farmable
            or ItemCatalogType.Mount
            or ItemCatalogType.Furniture;
    }

    private static ItemWindowInformationProjection Unavailable()
    {
        return new ItemWindowInformationProjection(
            false,
            null,
            null,
            0,
            null,
            null,
            null);
    }
}
