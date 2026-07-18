// Frozen complete bodies from upstream v10.0.3/main 3c90f930. Instance-owned neutral hosts only.
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Text.Json.Serialization;
using StatisticsAnalysisTool.EstimatedMarketValue;
using StatisticsAnalysisTool.ApplicationCore.Items;
namespace StatisticsAnalysisTool.WindowsContracts.TestsSupport;
public sealed class ItemFavoritesReference
{
    public ObservableCollection<Item> Items = [];
    private readonly object ItemLookupLock = new();
    private ObservableCollection<Item> _cachedItemsSource;
    private int _cachedItemsCount = -1;
    private Dictionary<int, Item> _itemsByIndex = new();
    private Dictionary<string, Item> _itemsByUniqueName = new(StringComparer.Ordinal);
    private Dictionary<string, Item> _itemsByCleanUniqueName = new(StringComparer.Ordinal);
    private ItemFavoritesReference ItemController => this;
    private readonly PathHost AppDataPaths;
    private readonly SettingsHost Settings;
    private readonly ReaderHost FileController;
    public ItemFavoritesReference(Func<string> filename, Func<string, Task<List<string>>> read)
    { AppDataPaths = new(); Settings = new(filename); FileController = new(read); }
    private static class AlertOptions { public const uint DefaultMaximumPriceAgeMinutes = 5; }
    private sealed class PathHost { public string UserDataFile(string filename) => filename; }
    private sealed class SettingsHost(Func<string> name)
    { public SettingsHost Default => this; public string FavoriteItemsFileName => name(); }
    private sealed class ReaderHost(Func<string, Task<List<string>>> read)
    { public async Task<T> LoadAsync<T>(string path) => (T)(object)await read(path); }
    public void ResetItemUserDataState()
    {
        foreach (var item in ItemController.Items ?? [])
        {
            item.IsFavorite = false;
            item.IsAlertActive = false;
            item.IsPriceAlertActive = false;
            item.IsAvailabilityAlertActive = false;
            item.IsBlackMarketBuyOrderAlertActive = false;
            item.IsAlertSoundEnabled = true;
            item.AlertModeMinSellPriceIsUndercutPrice = 0;
            item.PriceAlertMaximumPriceAgeMinutes = AlertOptions.DefaultMaximumPriceAgeMinutes;
            item.AvailabilityAlertMaximumPriceAgeMinutes = AlertOptions.DefaultMaximumPriceAgeMinutes;
            item.BlackMarketBuyOrderAlertThreshold = 0;
            item.BlackMarketAlertMaximumPriceAgeMinutes = AlertOptions.DefaultMaximumPriceAgeMinutes;
        }
    }

    public Item GetItemByIndex(int? index)
    {
        if (index == null)
        {
            return null;
        }

        EnsureItemLookupIsCurrent();
        return _itemsByIndex.GetValueOrDefault((int) index);
    }

    public string GetCleanUniqueName(string uniqueName)
    {
        var uniqueNameArray = uniqueName.Split("@");
        return uniqueNameArray[0];
    }

    public Item GetItemByUniqueName(string uniqueName)
    {
        if (string.IsNullOrEmpty(uniqueName))
        {
            return null;
        }

        EnsureItemLookupIsCurrent();
        return _itemsByUniqueName.GetValueOrDefault(uniqueName) ?? _itemsByCleanUniqueName.GetValueOrDefault(uniqueName);
    }

    public async Task SetFavoriteItemsFromLocalFileAsync()
    {
        foreach (var item in Items ?? [])
        {
            item.IsFavorite = false;
        }

        var favoriteItemList = await FileController.LoadAsync<List<string>>(AppDataPaths.UserDataFile(Settings.Default.FavoriteItemsFileName));
        if (favoriteItemList != null)
        {
            foreach (Item item in favoriteItemList
                         .Select(GetItemByUniqueName)
                         .Where(item => item != null))
            {
                item.IsFavorite = true;
            }
        }
    }

    private void EnsureItemLookupIsCurrent()
    {
        var items = Items;
        var itemCount = items?.Count ?? 0;

        if (ReferenceEquals(_cachedItemsSource, items) && _cachedItemsCount == itemCount)
        {
            return;
        }

        RebuildItemLookup(items);
    }

    private void RebuildItemLookup(ObservableCollection<Item> items)
    {
        lock (ItemLookupLock)
        {
            var itemCount = items?.Count ?? 0;
            if (ReferenceEquals(_cachedItemsSource, items) && _cachedItemsCount == itemCount)
            {
                return;
            }

            if (_cachedItemsSource != null)
            {
                _cachedItemsSource.CollectionChanged -= ItemsCollectionChanged;
            }

            _cachedItemsSource = items;

            if (_cachedItemsSource != null)
            {
                _cachedItemsSource.CollectionChanged += ItemsCollectionChanged;
            }

            var itemsByIndex = new Dictionary<int, Item>();
            var itemsByUniqueName = new Dictionary<string, Item>(StringComparer.Ordinal);
            var itemsByCleanUniqueName = new Dictionary<string, Item>(StringComparer.Ordinal);

            foreach (var item in items ?? [])
            {
                if (item == null)
                {
                    continue;
                }

                itemsByIndex.TryAdd(item.Index, item);

                if (string.IsNullOrEmpty(item.UniqueName))
                {
                    continue;
                }

                itemsByUniqueName.TryAdd(item.UniqueName, item);
                itemsByCleanUniqueName.TryAdd(GetCleanUniqueName(item.UniqueName), item);
            }

            _itemsByIndex = itemsByIndex;
            _itemsByUniqueName = itemsByUniqueName;
            _itemsByCleanUniqueName = itemsByCleanUniqueName;
            _cachedItemsCount = itemCount;
        }
    }

    private void ItemsCollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
    {
        lock (ItemLookupLock)
        {
            _cachedItemsCount = -1;
        }
    }

    public void SetEstimatedMarketValue(string uniqueName, List<EstQualityValue> estimatedMarketValues)
    {
        var item = GetItemByUniqueName(uniqueName);
        if (item == null)
        {
            return;
        }

        item.EstimatedMarketValues = estimatedMarketValues;
    }

    // Setter instrumentation allows exact ordering and injected partial failures without WPF.
    public sealed class Item : IItemUserDataState
    {
        public int Index { get; set; }
        public string UniqueName { get; set; }
    [JsonIgnore]
    public List<EstQualityValue> EstimatedMarketValues
    {
        get;
        set
        {
            field = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(AverageEstMarketValue));
            OnPropertyChanged(nameof(LastEstimatedUpdateTimeString));
            OnPropertyChanged(nameof(EstimatedMarketValueStatus));
        }
    }

        public Action<string> PriceChanged { get; set; }
        private void OnPropertyChanged([System.Runtime.CompilerServices.CallerMemberName] string name = null) => PriceChanged?.Invoke(name);
        public long AverageEstMarketValue => EstimatedPriceReference.CalculateNearestToAverage(EstimatedMarketValues).MarketValue.IntegerValue;
        private string LastEstimatedUpdateTimeString => null;
        private object EstimatedMarketValueStatus => null;
        public decimal EstimatedValue { get; set; }
        private object _fullItemInformation;
        public Func<object> FullItemInformationProvider { get; set; }
        public object FullItemInformation { get => FullItemInformationProvider?.Invoke() ?? _fullItemInformation; set => _fullItemInformation = value; }
        public Action<string> BeforeSet { get; set; }
        public List<(string Name, object Value)> Writes { get; } = [];
        private bool _IsFavorite = false;
        public bool IsFavorite { get => _IsFavorite; set { BeforeSet?.Invoke(nameof(IsFavorite)); _IsFavorite = value; Writes.Add((nameof(IsFavorite), value)); } }
        private bool _IsAlertActive = false;
        public bool IsAlertActive { get => _IsAlertActive; set { BeforeSet?.Invoke(nameof(IsAlertActive)); _IsAlertActive = value; Writes.Add((nameof(IsAlertActive), value)); } }
        private bool _IsPriceAlertActive = false;
        public bool IsPriceAlertActive { get => _IsPriceAlertActive; set { BeforeSet?.Invoke(nameof(IsPriceAlertActive)); _IsPriceAlertActive = value; Writes.Add((nameof(IsPriceAlertActive), value)); } }
        private bool _IsAvailabilityAlertActive = false;
        public bool IsAvailabilityAlertActive { get => _IsAvailabilityAlertActive; set { BeforeSet?.Invoke(nameof(IsAvailabilityAlertActive)); _IsAvailabilityAlertActive = value; Writes.Add((nameof(IsAvailabilityAlertActive), value)); } }
        private bool _IsBlackMarketBuyOrderAlertActive = false;
        public bool IsBlackMarketBuyOrderAlertActive { get => _IsBlackMarketBuyOrderAlertActive; set { BeforeSet?.Invoke(nameof(IsBlackMarketBuyOrderAlertActive)); _IsBlackMarketBuyOrderAlertActive = value; Writes.Add((nameof(IsBlackMarketBuyOrderAlertActive), value)); } }
        private bool _IsAlertSoundEnabled = true;
        public bool IsAlertSoundEnabled { get => _IsAlertSoundEnabled; set { BeforeSet?.Invoke(nameof(IsAlertSoundEnabled)); _IsAlertSoundEnabled = value; Writes.Add((nameof(IsAlertSoundEnabled), value)); } }
        private ulong _AlertModeMinSellPriceIsUndercutPrice = 0;
        public ulong AlertModeMinSellPriceIsUndercutPrice { get => _AlertModeMinSellPriceIsUndercutPrice; set { BeforeSet?.Invoke(nameof(AlertModeMinSellPriceIsUndercutPrice)); _AlertModeMinSellPriceIsUndercutPrice = value; Writes.Add((nameof(AlertModeMinSellPriceIsUndercutPrice), value)); } }
        private uint _PriceAlertMaximumPriceAgeMinutes = 5;
        public uint PriceAlertMaximumPriceAgeMinutes { get => _PriceAlertMaximumPriceAgeMinutes; set { BeforeSet?.Invoke(nameof(PriceAlertMaximumPriceAgeMinutes)); _PriceAlertMaximumPriceAgeMinutes = value; Writes.Add((nameof(PriceAlertMaximumPriceAgeMinutes), value)); } }
        private uint _AvailabilityAlertMaximumPriceAgeMinutes = 5;
        public uint AvailabilityAlertMaximumPriceAgeMinutes { get => _AvailabilityAlertMaximumPriceAgeMinutes; set { BeforeSet?.Invoke(nameof(AvailabilityAlertMaximumPriceAgeMinutes)); _AvailabilityAlertMaximumPriceAgeMinutes = value; Writes.Add((nameof(AvailabilityAlertMaximumPriceAgeMinutes), value)); } }
        private ulong _BlackMarketBuyOrderAlertThreshold = 0;
        public ulong BlackMarketBuyOrderAlertThreshold { get => _BlackMarketBuyOrderAlertThreshold; set { BeforeSet?.Invoke(nameof(BlackMarketBuyOrderAlertThreshold)); _BlackMarketBuyOrderAlertThreshold = value; Writes.Add((nameof(BlackMarketBuyOrderAlertThreshold), value)); } }
        private uint _BlackMarketAlertMaximumPriceAgeMinutes = 5;
        public uint BlackMarketAlertMaximumPriceAgeMinutes { get => _BlackMarketAlertMaximumPriceAgeMinutes; set { BeforeSet?.Invoke(nameof(BlackMarketAlertMaximumPriceAgeMinutes)); _BlackMarketAlertMaximumPriceAgeMinutes = value; Writes.Add((nameof(BlackMarketAlertMaximumPriceAgeMinutes), value)); } }
    }
}
