using StatisticsAnalysisTool.ApplicationCore.GameData;
using System.Collections.ObjectModel;
using System.ComponentModel;

namespace StatisticsAnalysisTool.ApplicationCore.Items;

public interface IItemUserDataState
{
    bool IsFavorite { get; set; }
    bool IsAlertActive { get; set; }
    bool IsPriceAlertActive { get; set; }
    bool IsAvailabilityAlertActive { get; set; }
    bool IsBlackMarketBuyOrderAlertActive { get; set; }
    bool IsAlertSoundEnabled { get; set; }
    ulong AlertModeMinSellPriceIsUndercutPrice { get; set; }
    uint PriceAlertMaximumPriceAgeMinutes { get; set; }
    uint AvailabilityAlertMaximumPriceAgeMinutes { get; set; }
    ulong BlackMarketBuyOrderAlertThreshold { get; set; }
    uint BlackMarketAlertMaximumPriceAgeMinutes { get; set; }
}

public static class ItemUserDataRules
{
    public const uint DefaultMaximumPriceAgeMinutes = 5;
    public static void Reset(IEnumerable<IItemUserDataState>? items, uint maximumPriceAgeMinutes = DefaultMaximumPriceAgeMinutes)
    {
        foreach (var item in items ?? [])
        {
            item.IsFavorite = false;
            item.IsAlertActive = false;
            item.IsPriceAlertActive = false;
            item.IsAvailabilityAlertActive = false;
            item.IsBlackMarketBuyOrderAlertActive = false;
            item.IsAlertSoundEnabled = true;
            item.AlertModeMinSellPriceIsUndercutPrice = 0;
            item.PriceAlertMaximumPriceAgeMinutes = maximumPriceAgeMinutes;
            item.AvailabilityAlertMaximumPriceAgeMinutes = maximumPriceAgeMinutes;
            item.BlackMarketBuyOrderAlertThreshold = 0;
            item.BlackMarketAlertMaximumPriceAgeMinutes = maximumPriceAgeMinutes;
        }
    }
}

/// <summary>Clear the pre-read collection; resolve each saved name against the caller's current post-read catalog. No deduplication.</summary>
public static class ItemFavoritesLoadSequence
{
    public static async Task LoadAsync(IEnumerable<IItemUserDataState>? items, Func<Task<List<string>?>> read,
        Func<string?, IItemUserDataState?> resolve)
    {
        foreach (var item in items ?? []) item.IsFavorite = false;
        var favorites = await read();
        if (favorites is not null)
            foreach (var item in favorites.Select(resolve).Where(item => item is not null)) item!.IsFavorite = true;
    }
}

public sealed class CurrentItemUserDataItem(ItemCatalogEntry metadata) : IItemUserDataState, INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public List<CurrentEstimatedQualityValue>? EstimatedMarketValues
    {
        get;
        set
        {
            field = value;
            EstimatedMarketValueNotifications.Raise(name => PropertyChanged?.Invoke(this, new(name)));
        }
    }
    public long AverageEstMarketValue => EstimatedMarketValueSelection.CalculateNearestToAverage(EstimatedMarketValues).IntegerValue;
    public ItemCatalogEntry Metadata { get; } = metadata;
    public bool IsFavorite { get; set; }
    public bool IsAlertActive { get; set; }
    public bool IsPriceAlertActive { get; set; }
    public bool IsAvailabilityAlertActive { get; set; }
    public bool IsBlackMarketBuyOrderAlertActive { get; set; }
    public bool IsAlertSoundEnabled { get; set; } = true;
    public ulong AlertModeMinSellPriceIsUndercutPrice { get; set; }
    public uint PriceAlertMaximumPriceAgeMinutes { get; set; } = ItemUserDataRules.DefaultMaximumPriceAgeMinutes;
    public uint AvailabilityAlertMaximumPriceAgeMinutes { get; set; } = ItemUserDataRules.DefaultMaximumPriceAgeMinutes;
    public ulong BlackMarketBuyOrderAlertThreshold { get; set; }
    public uint BlackMarketAlertMaximumPriceAgeMinutes { get; set; } = ItemUserDataRules.DefaultMaximumPriceAgeMinutes;
}

/// <summary>Explicitly owned current items in source order; exact keys win over the first base-name alias. Readiness is caller proof.</summary>
public sealed class CurrentItemUserDataCatalog
{
    private readonly Dictionary<string, CurrentItemUserDataItem> _exact = new(StringComparer.Ordinal), _baseNames = new(StringComparer.Ordinal);
    private readonly Dictionary<int, CurrentItemUserDataItem> _byIndex = [];
    private readonly Dictionary<CurrentItemUserDataItem, int> _ordinals = new(ReferenceEqualityComparer.Instance);
    public CurrentItemUserDataCatalog(IEnumerable<ItemCatalogEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var items = entries.Select(entry => new CurrentItemUserDataItem(entry with
        {
            LocalizedNames = new ReadOnlyDictionary<string, string>(entry.LocalizedNames.ToDictionary())
        })).ToArray();
        Items = Array.AsReadOnly(items);
        for (var ordinal = 0; ordinal < items.Length; ordinal++)
        {
            var item = items[ordinal];
            _ordinals[item] = ordinal;
            _byIndex.TryAdd(item.Metadata.Index, item);
            var name = item.Metadata.UniqueName;
            if (string.IsNullOrEmpty(name)) continue;
            _exact.TryAdd(name, item);
            _baseNames.TryAdd(name.Split("@")[0], item);
        }
    }
    public IReadOnlyList<CurrentItemUserDataItem> Items { get; }
    public CurrentItemUserDataItem? Resolve(string? name)
        => string.IsNullOrEmpty(name) ? null : _exact.GetValueOrDefault(name) ?? _baseNames.GetValueOrDefault(name);
    public CurrentItemUserDataItem? ResolveIndex(int? index) => index is null ? null : _byIndex.GetValueOrDefault(index.Value);
    internal int? ResolveOrdinal(string? name) => Resolve(name) is { } item ? _ordinals[item] : null;
    internal int? ResolveIndexOrdinal(int index) => ResolveIndex(index) is { } item ? _ordinals[item] : null;
}
