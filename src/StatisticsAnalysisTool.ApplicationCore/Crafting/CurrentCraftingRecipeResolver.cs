using System.Globalization;
using StatisticsAnalysisTool.ApplicationCore.GameData;

namespace StatisticsAnalysisTool.ApplicationCore.Crafting;

public sealed record CurrentCraftResourceRequirement(
    string UniqueName,
    int Count,
    string? EnchantmentLevel = null,
    string? MaxReturnAmount = null);

public sealed record CurrentCraftingRequirements(
    string? AmountCrafted,
    IReadOnlyList<CurrentCraftResourceRequirement> CraftResources);

public sealed record CurrentCraftingEnchantmentRequirements(
    int EnchantmentLevel,
    IReadOnlyList<CurrentCraftingRequirements> CraftingRequirements);

public sealed record CurrentCraftingItemMetadata(
    string UniqueName,
    int Tier,
    int EnchantmentLevel,
    ItemCatalogType ItemType,
    string? CraftingCategory = null,
    string? ResourceType = null,
    double Weight = 0d,
    double ItemValue = 0d,
    IReadOnlyList<CurrentCraftingRequirements>? CraftingRequirements = null,
    IReadOnlyList<CurrentCraftingEnchantmentRequirements>? Enchantments = null);

public sealed record CurrentResolvedCraftingResource(
    string UniqueName,
    int QuantityPerRun,
    double UnitWeight,
    CurrentCraftingResourceKind ResourceKind,
    bool IsReturnable,
    decimal? MaxReturnQuantityPerRun);

public sealed record CurrentResolvedCraftingJournal(
    string EmptyJournalUniqueName,
    string FullJournalUniqueName,
    decimal FamePerRun,
    decimal MaxFamePerJournal,
    double UnitWeight);

public sealed class CurrentCraftingRecipeResolver
{
    public static decimal GetMaxJournalFame(int tier)
    {
        return tier switch
        {
            2 => 900m,
            3 => 1800m,
            4 => 3600m,
            5 => 7200m,
            6 => 14400m,
            7 => 28380m,
            8 => 58590m,
            _ => 0m
        };
    }

    public static int GetTotalAmountResources(CurrentCraftingRequirements? requirements)
    {
        if (requirements?.CraftResources is not { Count: > 0 })
        {
            return 0;
        }

        return requirements.CraftResources
            .Where(x =>
            {
                var upper = (x.UniqueName ?? string.Empty).ToUpperInvariant();
                return !upper.Contains("_ARTEFACT_", StringComparison.Ordinal)
                       && !upper.Contains("_FAVOR_", StringComparison.Ordinal)
                       && !upper.Contains("_ALCHEMY_", StringComparison.Ordinal);
            })
            .Sum(x => x.Count);
    }

    public static string GetGeneralJournalName(string uniqueName)
    {
        if (string.IsNullOrWhiteSpace(uniqueName))
        {
            return string.Empty;
        }

        return uniqueName
            .Replace("_EMPTY", string.Empty, StringComparison.Ordinal)
            .Replace("_FULL", string.Empty, StringComparison.Ordinal);
    }

    public bool IsCraftable(CurrentCraftingItemMetadata? item)
    {
        return GetCraftingRequirements(item)?.CraftResources.Count > 0;
    }

    public int GetAmountCrafted(CurrentCraftingItemMetadata? item)
    {
        var requirements = GetCraftingRequirements(item);
        if (int.TryParse(
                requirements?.AmountCrafted,
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var amountCrafted)
            && amountCrafted > 0)
        {
            return amountCrafted;
        }

        return 1;
    }

    public CurrentCraftingRequirements? GetCraftingRequirements(CurrentCraftingItemMetadata? item)
    {
        if (item is null)
        {
            return null;
        }

        if (item.ItemType is ItemCatalogType.Weapon
            or ItemCatalogType.Equipment
            or ItemCatalogType.Consumable
            or ItemCatalogType.TransformationWeapon)
        {
            var enchantment = item.Enchantments?
                .FirstOrDefault(x => x.EnchantmentLevel == item.EnchantmentLevel);
            var enchantedReq = enchantment?.CraftingRequirements?.FirstOrDefault();
            if (enchantedReq?.CraftResources.Count > 0)
            {
                return enchantedReq;
            }
        }

        return item.ItemType switch
        {
            ItemCatalogType.Weapon
                or ItemCatalogType.TransformationWeapon
                or ItemCatalogType.Equipment
                or ItemCatalogType.Mount
                or ItemCatalogType.Consumable
                or ItemCatalogType.TrackingItem => item.CraftingRequirements?.FirstOrDefault(),
            _ => null
        };
    }

    public IReadOnlyList<CurrentResolvedCraftingResource> GetResources(
        CurrentCraftingItemMetadata? item,
        Func<string, CurrentCraftingItemMetadata?> itemLookup)
    {
        ArgumentNullException.ThrowIfNull(itemLookup);
        if (item is null)
        {
            return [];
        }

        var requirements = GetCraftingRequirements(item);
        if (requirements?.CraftResources is not { Count: > 0 })
        {
            return [];
        }

        var results = new List<CurrentResolvedCraftingResource>();
        var groups = requirements.CraftResources
            .Where(x => !string.IsNullOrWhiteSpace(x.UniqueName))
            .GroupBy(x => (x.UniqueName, EnchantmentLevel: GetResourceEnchantmentLevel(x)));

        foreach (var group in groups)
        {
            var resolved = GetSuitableResourceItem(
                group.Key.UniqueName,
                group.Key.EnchantmentLevel,
                item.EnchantmentLevel,
                itemLookup);
            if (resolved is null)
            {
                continue;
            }

            var groupItems = group.ToList();
            var quantityPerRun = groupItems.Sum(x => x.Count);
            var (isReturnable, maxReturnQuantityPerRun) = GetReturnPolicy(groupItems);
            var resourceKind = GetResourceKind(resolved);

            results.Add(new CurrentResolvedCraftingResource(
                resolved.UniqueName,
                quantityPerRun,
                resolved.Weight,
                resourceKind,
                isReturnable,
                maxReturnQuantityPerRun));
        }

        return results;
    }

    public CurrentResolvedCraftingJournal? GetJournal(
        CurrentCraftingItemMetadata? item,
        Func<string, CurrentCraftingItemMetadata?> itemLookup)
    {
        ArgumentNullException.ThrowIfNull(itemLookup);
        if (item is null)
        {
            return null;
        }

        if (item.ItemType is not (ItemCatalogType.Weapon
            or ItemCatalogType.TransformationWeapon
            or ItemCatalogType.Equipment
            or ItemCatalogType.TrackingItem))
        {
            return null;
        }

        var journalType = CurrentCraftingRules.GetCraftingJournalType(
            item.UniqueName,
            item.CraftingCategory);
        var journalNames = CurrentCraftingRules.GetJournalUniqueNames(item.Tier, journalType);
        if (journalNames is null)
        {
            return null;
        }

        var emptyJournalItem = itemLookup(journalNames.Value.EmptyUniqueName);
        if (emptyJournalItem is null)
        {
            return null;
        }

        var generalJournalName = GetGeneralJournalName(emptyJournalItem.UniqueName);
        var fullJournalUniqueName = emptyJournalItem.UniqueName.Replace(
            "_EMPTY",
            "_FULL",
            StringComparison.Ordinal);
        var generalJournalItem = itemLookup(generalJournalName);
        var resources = GetTotalAmountResources(GetCraftingRequirements(item));
        var famePerRun = CurrentCraftingRules.GetTotalBaseFame(
            resources,
            item.Tier,
            item.EnchantmentLevel);
        var maxFamePerJournal = GetMaxJournalFame(item.Tier);

        if (famePerRun <= 0d || maxFamePerJournal <= 0m)
        {
            return null;
        }

        return new CurrentResolvedCraftingJournal(
            emptyJournalItem.UniqueName,
            fullJournalUniqueName,
            (decimal)famePerRun,
            maxFamePerJournal,
            generalJournalItem?.Weight ?? emptyJournalItem.Weight);
    }

    public static (bool IsReturnable, decimal? MaxReturnQuantityPerRun) GetReturnPolicy(
        IEnumerable<CurrentCraftResourceRequirement> resources)
    {
        var maxReturnQuantityPerRun = 0m;

        foreach (var resource in resources ?? [])
        {
            if (string.IsNullOrWhiteSpace(resource?.MaxReturnAmount))
            {
                return (true, null);
            }

            if (decimal.TryParse(
                    resource.MaxReturnAmount,
                    NumberStyles.Number,
                    CultureInfo.InvariantCulture,
                    out var parsed)
                && parsed > 0m)
            {
                maxReturnQuantityPerRun += parsed;
            }
        }

        return maxReturnQuantityPerRun > 0m
            ? (true, maxReturnQuantityPerRun)
            : (false, null);
    }

    public static CurrentCraftingItemMetadata? GetSuitableResourceItem(
        string uniqueName,
        int? resourceEnchantmentLevel,
        int craftedItemLevel,
        Func<string, CurrentCraftingItemMetadata?> itemLookup)
    {
        ArgumentNullException.ThrowIfNull(itemLookup);

        if (resourceEnchantmentLevel is > 0 && !HasEnchantmentSuffix(uniqueName))
        {
            var enchanted = GetEnchantedResourceItem(
                uniqueName,
                resourceEnchantmentLevel.Value,
                itemLookup);
            if (enchanted is not null)
            {
                return enchanted;
            }
        }

        var direct = itemLookup(uniqueName);
        if (direct is not null)
        {
            return direct;
        }

        return GetEnchantedResourceItem(uniqueName, craftedItemLevel, itemLookup);
    }

    public static CurrentCraftingResourceKind GetResourceKind(CurrentCraftingItemMetadata? item)
    {
        var uniqueName = item?.UniqueName?.ToUpperInvariant() ?? string.Empty;

        if (uniqueName.Contains("ARTEFACT", StringComparison.Ordinal))
        {
            return CurrentCraftingResourceKind.Artefact;
        }

        if (uniqueName.Contains("_FAVOR_", StringComparison.Ordinal)
            || uniqueName.Contains("TOKEN_FAVOR", StringComparison.Ordinal))
        {
            return CurrentCraftingResourceKind.Favor;
        }

        if (uniqueName.Contains("_ALCHEMY_", StringComparison.Ordinal))
        {
            return CurrentCraftingResourceKind.Alchemy;
        }

        if (uniqueName.Contains("QUESTITEM_TOKEN_AVALON", StringComparison.Ordinal))
        {
            return CurrentCraftingResourceKind.AvalonianEnergy;
        }

        if (uniqueName.Contains("SKILLBOOK_STANDARD", StringComparison.Ordinal))
        {
            return CurrentCraftingResourceKind.TomeOfInsight;
        }

        if (item is { ItemType: ItemCatalogType.Simple, ResourceType: "ESSENCE" })
        {
            return CurrentCraftingResourceKind.Essence;
        }

        return CurrentCraftingResourceKind.Standard;
    }

    private static int? GetResourceEnchantmentLevel(CurrentCraftResourceRequirement requirement)
    {
        if (int.TryParse(
                requirement?.EnchantmentLevel,
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var level))
        {
            return level > 0 ? level : null;
        }

        return null;
    }

    private static bool HasEnchantmentSuffix(string uniqueName)
    {
        return uniqueName.Contains('@', StringComparison.Ordinal)
               || uniqueName.Contains("_LEVEL", StringComparison.Ordinal);
    }

    private static CurrentCraftingItemMetadata? GetEnchantedResourceItem(
        string uniqueName,
        int enchantmentLevel,
        Func<string, CurrentCraftingItemMetadata?> itemLookup)
    {
        return itemLookup($"{uniqueName}@{enchantmentLevel}")
               ?? itemLookup($"{uniqueName}_LEVEL{enchantmentLevel}@{enchantmentLevel}");
    }
}
