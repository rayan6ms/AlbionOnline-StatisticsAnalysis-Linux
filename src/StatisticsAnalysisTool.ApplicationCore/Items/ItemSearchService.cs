using System.Globalization;
using StatisticsAnalysisTool.ApplicationCore.GameData;

namespace StatisticsAnalysisTool.ApplicationCore.Items;

public sealed record ItemSearchQuery(
    string? SearchText = null,
    string? ShopCategory = null,
    string? ShopSubCategory1 = null,
    string? ShopSubCategory2 = null,
    string? ShopSubCategory3 = null,
    int Tier = -1,
    int EnchantmentLevel = -1,
    bool ShowOnlyItemsWithAlertOn = false,
    bool ShowOnlyFavorites = false);

public sealed record ItemSearchItemState(
    bool IsAlertActive = false,
    int AlertMinSellPrice = 0,
    bool IsFavorite = false,
    EstimatedMarketValuePoint? EstimatedMarketValue = null);

public sealed record ItemReference(
    int ItemIndex,
    string UniqueName);

public enum ItemWindowOpenMode
{
    OpenNewWindow,
    ReuseExistingWindow
}

public sealed record ItemWindowOpenRequest(
    ItemReference Item,
    ItemWindowOpenMode OpenMode);

public sealed record ItemSearchResult(
    ItemReference Item,
    ItemCatalogEntry Metadata,
    string LocalizedName,
    string EnglishName,
    string DisplayName,
    bool IsAlertActive,
    int AlertMinSellPrice,
    bool IsFavorite,
    long EstimatedMarketValue,
    DateTimeOffset? EstimatedMarketValueUpdatedAt);

public sealed record ItemSearchSnapshot(
    IReadOnlyList<ItemSearchResult> Items,
    int FilteredCount,
    int TotalCount);

public sealed class ItemSearchService
{
    private static readonly ItemSearchItemState DefaultState = new();

    public ItemSearchSnapshot Search(
        ItemCatalog catalog,
        ItemSearchQuery? query,
        string? cultureName,
        IReadOnlyDictionary<string, ItemSearchItemState>? itemStates = null)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        query ??= new ItemSearchQuery();
        var culture = ResolveCulture(cultureName);
        var compareInfo = culture.CompareInfo;
        var isEnglish = IsEnglish(culture);
        var search = query.SearchText ?? string.Empty;
        var hasSearch = search.Length > 0;
        var results = new List<ItemSearchResult>();

        foreach (var item in catalog.Entries)
        {
            if ((query.Tier >= 0 && item.Tier != query.Tier)
                || (query.EnchantmentLevel >= 0 && item.EnchantmentLevel != query.EnchantmentLevel)
                || !Matches(query.ShopCategory, item.ShopCategory)
                || !Matches(query.ShopSubCategory1, item.ShopSubCategory1)
                || !Matches(query.ShopSubCategory2, item.ShopSubCategory2)
                || !Matches(query.ShopSubCategory3, item.ShopSubCategory3))
            {
                continue;
            }

            var state = GetState(itemStates, item.UniqueName);
            if (query.ShowOnlyItemsWithAlertOn)
            {
                if (!state.IsAlertActive)
                {
                    continue;
                }
            }
            else if (query.ShowOnlyFavorites && !state.IsFavorite)
            {
                continue;
            }

            var localizedName = GetName(item, culture.Name, item.UniqueName);
            var englishName = GetName(item, "en-US", string.Empty);
            var displayName = isEnglish
                ? localizedName
                : $"{localizedName}\n{englishName}";

            if (hasSearch
                && compareInfo.IndexOf(displayName, search, CompareOptions.IgnoreCase) < 0)
            {
                continue;
            }

            results.Add(new ItemSearchResult(
                new ItemReference(item.Index, item.UniqueName),
                item,
                localizedName,
                englishName,
                displayName,
                state.IsAlertActive,
                state.AlertMinSellPrice,
                state.IsFavorite,
                state.EstimatedMarketValue?.IntegerValue ?? 0,
                state.EstimatedMarketValue is { } estimatedValue
                    ? new DateTimeOffset(
                        DateTime.SpecifyKind(
                            estimatedValue.TimestampUtc,
                            DateTimeKind.Utc))
                    : null));
        }

        return new ItemSearchSnapshot(
            results.AsReadOnly(),
            results.Count,
            catalog.Count);
    }

    public static bool TryCreateOpenRequest(
        ItemCatalog catalog,
        int itemIndex,
        string? uniqueName,
        ItemWindowOpenMode openMode,
        out ItemWindowOpenRequest? request)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ItemCatalogEntry? item = null;
        if (itemIndex > 0)
        {
            catalog.TryGet(itemIndex, out item);
        }

        if (item is null && !string.IsNullOrWhiteSpace(uniqueName))
        {
            catalog.TryGet(uniqueName, out item);
        }

        if (item is null)
        {
            request = null;
            return false;
        }

        return TryCreateOpenRequest(item, openMode, out request);
    }

    public static bool TryCreateOpenRequest(
        ItemCatalogEntry? item,
        ItemWindowOpenMode openMode,
        out ItemWindowOpenRequest? request)
    {
        if (item is null
            || item.Index <= 0
            || string.IsNullOrWhiteSpace(item.UniqueName))
        {
            request = null;
            return false;
        }

        request = new ItemWindowOpenRequest(
            new ItemReference(item.Index, item.UniqueName),
            openMode);
        return true;
    }

    private static ItemSearchItemState GetState(
        IReadOnlyDictionary<string, ItemSearchItemState>? states,
        string uniqueName)
    {
        return states is not null
               && states.TryGetValue(uniqueName, out var state)
            ? state
            : DefaultState;
    }

    private static string GetName(
        ItemCatalogEntry item,
        string cultureName,
        string fallback)
    {
        return item.TryGetLocalizedName(cultureName, out var localizedName)
            ? localizedName
            : fallback;
    }

    private static bool Matches(string? expected, string actual)
    {
        return string.IsNullOrWhiteSpace(expected)
               || string.Equals(expected, actual, StringComparison.Ordinal);
    }

    private static bool IsEnglish(CultureInfo culture)
    {
        return string.Equals(
            culture.TextInfo.CultureName,
            "en-US",
            StringComparison.OrdinalIgnoreCase);
    }

    private static CultureInfo ResolveCulture(string? cultureName)
    {
        if (!string.IsNullOrWhiteSpace(cultureName))
        {
            try
            {
                return CultureInfo.GetCultureInfo(cultureName);
            }
            catch (CultureNotFoundException)
            {
            }
        }

        return CultureInfo.GetCultureInfo("en-US");
    }
}
