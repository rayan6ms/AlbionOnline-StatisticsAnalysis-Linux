using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.LossExplorer;
using StatisticsAnalysisTool.LinuxDesktop.Services;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.LinuxDesktop.ViewModels;

internal sealed class LossExplorerItemCardViewModel : ViewModelBase
{
    private static readonly IBrush DefaultBadgeBorder = new ImmutableSolidColorBrush(Color.Parse("#3A434D"));
    private static readonly IBrush DefaultBadgeText = new ImmutableSolidColorBrush(Color.Parse("#E9EDF1"));

    private static readonly IBrush Tier1Brush = new ImmutableSolidColorBrush(Color.Parse("#A4A4A4"));
    private static readonly IBrush Tier2Brush = new ImmutableSolidColorBrush(Color.Parse("#C2B59B"));
    private static readonly IBrush Tier3Brush = new ImmutableSolidColorBrush(Color.Parse("#67A76B"));
    private static readonly IBrush Tier4Brush = new ImmutableSolidColorBrush(Color.Parse("#569CD6"));
    private static readonly IBrush Tier5Brush = new ImmutableSolidColorBrush(Color.Parse("#C95B5B"));
    private static readonly IBrush Tier6Brush = new ImmutableSolidColorBrush(Color.Parse("#E08B3E"));
    private static readonly IBrush Tier7Brush = new ImmutableSolidColorBrush(Color.Parse("#E3C558"));
    private static readonly IBrush Tier8Brush = new ImmutableSolidColorBrush(Color.Parse("#ECECEC"));

    private static readonly IBrush Enchant0Border = new ImmutableSolidColorBrush(Color.Parse("#4B5662"));
    private static readonly IBrush Enchant0Text = new ImmutableSolidColorBrush(Color.Parse("#CBD4DC"));
    private static readonly IBrush Enchant1Brush = new ImmutableSolidColorBrush(Color.Parse("#3EB35D"));
    private static readonly IBrush Enchant2Brush = new ImmutableSolidColorBrush(Color.Parse("#499AE8"));
    private static readonly IBrush Enchant3Brush = new ImmutableSolidColorBrush(Color.Parse("#A968F2"));
    private static readonly IBrush Enchant4Brush = new ImmutableSolidColorBrush(Color.Parse("#E3C558"));

    private static readonly IBrush Quality1Border = new ImmutableSolidColorBrush(Color.Parse("#8F99A3"));
    private static readonly IBrush Quality1Text = new ImmutableSolidColorBrush(Color.Parse("#CBD4DC"));
    private static readonly IBrush Quality2Brush = new ImmutableSolidColorBrush(Color.Parse("#4B9CE2"));
    private static readonly IBrush Quality3Brush = new ImmutableSolidColorBrush(Color.Parse("#65C466"));
    private static readonly IBrush Quality4Brush = new ImmutableSolidColorBrush(Color.Parse("#D98C3F"));
    private static readonly IBrush Quality5Brush = new ImmutableSolidColorBrush(Color.Parse("#E7C85B"));

    private readonly DashboardTranslations _translations;
    private readonly ItemCatalogEntry? _catalogEntry;
    private readonly Func<ItemCatalogEntry, CancellationToken, Task<IImage?>>? _itemImageResolver;
    private readonly CancellationToken _cancellationToken;

    private IImage? _icon;
    private bool _iconLoadRequested;
    private string? _tierText;
    private string? _enchantmentText;
    private string? _qualityName;
    private string? _totalValueText;
    private string? _unitValueText;
    private string? _quantityText;

    public LossExplorerItemCardViewModel(
        CurrentLossExplorerItemRow row,
        DashboardTranslations translations,
        ItemCatalogEntry? catalogEntry,
        IImage? fallbackIcon,
        Func<ItemCatalogEntry, CancellationToken, Task<IImage?>>? itemImageResolver,
        CancellationToken cancellationToken)
    {
        _translations = translations;
        _catalogEntry = catalogEntry;
        _itemImageResolver = itemImageResolver;
        _cancellationToken = cancellationToken;
        _icon = fallbackIcon;

        ItemUniqueName = row.ItemUniqueName;
        ItemName = row.ItemName;
        ShopCategory = row.ShopCategory;
        ShopSubCategory1 = row.ShopSubCategory1;
        Tier = row.Tier;
        EnchantmentLevel = row.EnchantmentLevel;
        QualityLevel = row.QualityLevel;
        Quantity = row.Quantity;
        UnitValue = row.UnitValue;
        TotalValue = row.TotalValue;

        (TierBorderBrush, TierForegroundBrush) = Tier switch
        {
            1 => (Tier1Brush, Tier1Brush),
            2 => (Tier2Brush, Tier2Brush),
            3 => (Tier3Brush, Tier3Brush),
            4 => (Tier4Brush, Tier4Brush),
            5 => (Tier5Brush, Tier5Brush),
            6 => (Tier6Brush, Tier6Brush),
            7 => (Tier7Brush, Tier7Brush),
            8 => (Tier8Brush, Tier8Brush),
            _ => (DefaultBadgeBorder, DefaultBadgeText)
        };

        (EnchantmentBorderBrush, EnchantmentForegroundBrush) = EnchantmentLevel switch
        {
            0 => (Enchant0Border, Enchant0Text),
            1 => (Enchant1Brush, Enchant1Brush),
            2 => (Enchant2Brush, Enchant2Brush),
            3 => (Enchant3Brush, Enchant3Brush),
            4 => (Enchant4Brush, Enchant4Brush),
            _ => (DefaultBadgeBorder, DefaultBadgeText)
        };

        (QualityBorderBrush, QualityForegroundBrush) = QualityLevel switch
        {
            1 => (Quality1Border, Quality1Text),
            2 => (Quality2Brush, Quality2Brush),
            3 => (Quality3Brush, Quality3Brush),
            4 => (Quality4Brush, Quality4Brush),
            5 => (Quality5Brush, Quality5Brush),
            _ => (DefaultBadgeBorder, DefaultBadgeText)
        };
    }

    public string ItemUniqueName { get; }
    public string ItemName { get; }
    public string ShopCategory { get; }
    public string ShopSubCategory1 { get; }
    public int Tier { get; }
    public int EnchantmentLevel { get; }
    public int QualityLevel { get; }
    public decimal Quantity { get; }
    public ulong UnitValue { get; }
    public decimal TotalValue { get; }

    public string TierText =>
        _tierText ??= Tier is >= 1 and <= 8 ? $"T{Tier}" : "T?";
    public string EnchantmentText =>
        _enchantmentText ??= $".{Math.Max(0, EnchantmentLevel)}";
    public string QualityName =>
        _qualityName ??= QualityLevel switch
        {
            1 => _translations.Normal,
            2 => _translations.Good,
            3 => _translations.Outstanding,
            4 => _translations.Excellent,
            5 => _translations.Masterpiece,
            _ => _translations.Translate("UNKNOWN")
        };
    public string TotalValueText =>
        _totalValueText ??= _translations.FormatLossExplorerValuePerDay(TotalValue);
    public string UnitValueText =>
        _unitValueText ??= _translations.FormatLossExplorerUnitValue(UnitValue);
    public string QuantityText =>
        _quantityText ??= _translations.FormatLossExplorerAmountPerDay(
            decimal.Round(Quantity, 0, MidpointRounding.AwayFromZero));

    public IBrush TierBorderBrush { get; }
    public IBrush TierForegroundBrush { get; }
    public IBrush EnchantmentBorderBrush { get; }
    public IBrush EnchantmentForegroundBrush { get; }
    public IBrush QualityBorderBrush { get; }
    public IBrush QualityForegroundBrush { get; }

    public IImage? Icon
    {
        get => _icon;
        private set => SetField(ref _icon, value);
    }

    internal void EnsureIconLoaded()
    {
        if (_iconLoadRequested
            || _catalogEntry is null
            || _itemImageResolver is null
            || _cancellationToken.IsCancellationRequested)
        {
            return;
        }

        _iconLoadRequested = true;
        var loadTask = _itemImageResolver(_catalogEntry, _cancellationToken);
        if (loadTask.IsCompletedSuccessfully)
        {
            if (loadTask.Result is { } cached)
            {
                Icon = cached;
            }

            return;
        }

        _ = AwaitIconAsync(loadTask, _cancellationToken);
    }

    private async Task AwaitIconAsync(
        Task<IImage?> loadTask,
        CancellationToken cancellationToken)
    {
        try
        {
            var image = await loadTask.ConfigureAwait(false);
            if (image is not null && !cancellationToken.IsCancellationRequested)
            {
                if (Dispatcher.UIThread.CheckAccess())
                {
                    Icon = image;
                }
                else
                {
                    Dispatcher.UIThread.Post(() => Icon = image);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }
}

internal sealed class LossExplorerPanelViewModel : ViewModelBase
{
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(10);

    private readonly DashboardTranslations _translations;
    private readonly ICurrentLossExplorerDataSource? _dataSource;
    private readonly IImage? _fallbackIcon;
    private readonly Func<ItemCatalogEntry, CancellationToken, Task<IImage?>>? _itemImageResolver;
    private readonly Func<DateTime> _utcNowProvider;
    private readonly CancellationToken _cancellationToken;
    private readonly SemaphoreSlim _loadSemaphore = new(1, 1);

    private ItemCatalog _itemCatalog = ItemCatalog.Empty;
    private AlbionServerLocation _activeServer;
    private string? _cacheFilePath;
    private CurrentLossExplorerCache _cache = new();

    private string _searchText = string.Empty;
    private CraftingCategoryOption? _selectedShopCategory;
    private CraftingIntOption _selectedTier;
    private CraftingIntOption _selectedLevel;
    private CraftingIntOption _selectedQuality;
    private bool _isBusy;
    private string _statusText;
    private long _storedEventCount;
    private bool _isActive;
    private bool _projectionDirty;
    private IReadOnlyList<LossExplorerItemCardViewModel> _equipmentItems = Array.Empty<LossExplorerItemCardViewModel>();
    private IReadOnlyList<LossExplorerItemCardViewModel> _inventoryItems = Array.Empty<LossExplorerItemCardViewModel>();
    private IReadOnlyList<LossExplorerItemCardViewModel> _craftingItems = Array.Empty<LossExplorerItemCardViewModel>();

    public LossExplorerPanelViewModel(
        DashboardTranslations translations,
        AlbionServerLocation activeServer = AlbionServerLocation.Unknown,
        string? cacheFilePath = null,
        ICurrentLossExplorerDataSource? dataSource = null,
        IImage? fallbackIcon = null,
        Func<ItemCatalogEntry, CancellationToken, Task<IImage?>>? itemImageResolver = null,
        Func<DateTime>? utcNowProvider = null,
        CancellationToken cancellationToken = default)
    {
        _translations = translations ?? throw new ArgumentNullException(nameof(translations));
        _activeServer = activeServer;
        _cacheFilePath = cacheFilePath;
        _dataSource = dataSource;
        _fallbackIcon = fallbackIcon;
        _itemImageResolver = itemImageResolver;
        _utcNowProvider = utcNowProvider ?? (() => DateTime.UtcNow);
        _cancellationToken = cancellationToken;

        ItemTiers = BlackMarketPanelViewModel.CreateTierOptions(translations);
        ItemLevels =
        [
            new(-1, string.Empty),
            new(0, ".0"),
            new(1, ".1"),
            new(2, ".2"),
            new(3, ".3"),
            new(4, ".4")
        ];
        ItemQualities =
        [
            new(0, string.Empty),
            new(1, translations.Normal),
            new(2, translations.Good),
            new(3, translations.Outstanding),
            new(4, translations.Excellent),
            new(5, translations.Masterpiece)
        ];

        _selectedTier = ItemTiers[0];
        _selectedLevel = ItemLevels[0];
        _selectedQuality = ItemQualities[0];
        _statusText = translations.LossExplorerLoadHint;

        RebuildCategories();

        ResetFiltersCommand = new DelegateCommand(ResetFilters);
        RefreshCommand = new DelegateCommand(() => _ = RefreshAsync(force: true, cancellationToken: _cancellationToken));
    }

    public DashboardTranslations Translations => _translations;

    public IReadOnlyList<LossExplorerItemCardViewModel> EquipmentItems
    {
        get
        {
            EnsureProjectionInitialized();
            return _equipmentItems;
        }
        private set => SetField(ref _equipmentItems, value);
    }

    public IReadOnlyList<LossExplorerItemCardViewModel> InventoryItems
    {
        get
        {
            EnsureProjectionInitialized();
            return _inventoryItems;
        }
        private set => SetField(ref _inventoryItems, value);
    }

    public IReadOnlyList<LossExplorerItemCardViewModel> CraftingItems
    {
        get
        {
            EnsureProjectionInitialized();
            return _craftingItems;
        }
        private set => SetField(ref _craftingItems, value);
    }

    internal bool IsActive
    {
        get => _isActive;
        set
        {
            if (_isActive == value)
            {
                return;
            }

            _isActive = value;
            if (_isActive && _projectionDirty)
            {
                RefreshProjection();
            }
        }
    }

    public ObservableCollection<CraftingCategoryOption> ItemShopCategories { get; } = [];
    public IReadOnlyList<CraftingIntOption> ItemTiers { get; }
    public IReadOnlyList<CraftingIntOption> ItemLevels { get; }
    public IReadOnlyList<CraftingIntOption> ItemQualities { get; }

    public ICommand ResetFiltersCommand { get; }
    public ICommand RefreshCommand { get; }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetField(ref _searchText, value ?? string.Empty))
            {
                InvalidateOrRefreshProjection();
            }
        }
    }

    public CraftingCategoryOption? SelectedShopCategory
    {
        get => _selectedShopCategory;
        set
        {
            if (SetField(ref _selectedShopCategory, value))
            {
                InvalidateOrRefreshProjection();
            }
        }
    }

    public CraftingIntOption SelectedTier
    {
        get => _selectedTier;
        set
        {
            if (SetField(ref _selectedTier, value ?? ItemTiers[0]))
            {
                InvalidateOrRefreshProjection();
            }
        }
    }

    public CraftingIntOption SelectedLevel
    {
        get => _selectedLevel;
        set
        {
            if (SetField(ref _selectedLevel, value ?? ItemLevels[0]))
            {
                InvalidateOrRefreshProjection();
            }
        }
    }

    public CraftingIntOption SelectedQuality
    {
        get => _selectedQuality;
        set
        {
            if (SetField(ref _selectedQuality, value ?? ItemQualities[0]))
            {
                InvalidateOrRefreshProjection();
            }
        }
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set => SetField(ref _isBusy, value);
    }

    public string StatusText
    {
        get => _statusText;
        private set => SetField(ref _statusText, value);
    }

    public long StoredEventCount
    {
        get
        {
            EnsureProjectionInitialized();
            return _storedEventCount;
        }
        private set
        {
            if (SetField(ref _storedEventCount, value))
            {
                OnPropertyChanged(nameof(StoredEventCountText));
            }
        }
    }

    public string StoredEventCountText => _translations.FormatLossExplorerStoredEvents(StoredEventCount);

    public bool HasEquipmentItems => EquipmentItems.Count > 0;
    public bool HasInventoryItems => InventoryItems.Count > 0;
    public bool HasCraftingItems => CraftingItems.Count > 0;
    public bool IsEquipmentEmpty => EquipmentItems.Count == 0;
    public bool IsInventoryEmpty => InventoryItems.Count == 0;
    public bool IsCraftingEmpty => CraftingItems.Count == 0;

    public void SetItemCatalog(ItemCatalog itemCatalog)
    {
        var nextCatalog = itemCatalog ?? ItemCatalog.Empty;
        var sameCatalog = ReferenceEquals(_itemCatalog, nextCatalog);
        _itemCatalog = nextCatalog;
        if (!sameCatalog || ItemShopCategories.Count <= 1)
        {
            RebuildCategories();
        }

        InvalidateOrRefreshProjection();
    }

    public void ReleaseCatalogForMemory()
    {
        _isActive = false;
        _itemCatalog = ItemCatalog.Empty;
        _projectionDirty = false;
        _equipmentItems = Array.Empty<LossExplorerItemCardViewModel>();
        _inventoryItems = Array.Empty<LossExplorerItemCardViewModel>();
        _craftingItems = Array.Empty<LossExplorerItemCardViewModel>();
        NotifyProjectionCollectionsChanged();
    }

    public void SwitchServer(AlbionServerLocation server, string? cacheFilePath)
    {
        _activeServer = server;
        _cacheFilePath = cacheFilePath;
        _cache = new CurrentLossExplorerCache();
        PostToUi(() =>
        {
            InvalidateOrRefreshProjection();
            StatusText = server == AlbionServerLocation.Unknown
                ? _translations.LossExplorerServerUnavailable
                : _translations.LossExplorerLoadHint;
        });
    }

    public void ApplyCache(CurrentLossExplorerCache? cache)
    {
        _cache = cache ?? new CurrentLossExplorerCache();
        PostToUi(() =>
        {
            InvalidateOrRefreshProjection();
            StatusText = _cache.Items.Count > 0
                ? CreateReadyStatusText(_cache)
                : _translations.LossExplorerLoadHint;
        });
    }

    public async Task LoadFromStoreAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_cacheFilePath))
        {
            return;
        }

        var cachePath = _cacheFilePath;
        CurrentLossExplorerCache? loaded;
        await _loadSemaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            loaded = await Task.Run(
                async () =>
                {
                    var service = new CurrentLossExplorerService(
                        _dataSource ?? new NullLossExplorerDataSource(),
                        _utcNowProvider);
                    return await service.LoadCacheAsync(cachePath, cancellationToken).ConfigureAwait(false);
                },
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _loadSemaphore.Release();
        }

        await RunOnUiAsync(() =>
        {
            _cache = loaded ?? new CurrentLossExplorerCache();
            InvalidateOrRefreshProjection();
            StatusText = _cache.Items.Count > 0
                ? CreateReadyStatusText(_cache)
                : _translations.LossExplorerLoadHint;
        }).ConfigureAwait(false);
    }

    public async Task RefreshAsync(bool force = false, CancellationToken cancellationToken = default)
    {
        if (_dataSource is null)
        {
            return;
        }

        string? earlyStatus = null;
        CurrentLossExplorerCache? updated = null;
        var failed = false;
        var setBusy = false;

        await _loadSemaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_activeServer == AlbionServerLocation.Unknown || string.IsNullOrWhiteSpace(_cacheFilePath))
            {
                earlyStatus = _translations.LossExplorerServerUnavailable;
            }
            else if (!force
                     && _cache.LastSuccessfulSyncUtc >= _utcNowProvider().Subtract(RefreshInterval)
                     && _cache.Items.Count > 0
                     && _cache.Items.All(x => x.HasPrice))
            {
                earlyStatus = CreateReadyStatusText(_cache);
            }
            else
            {
                setBusy = true;
                PostToUi(() =>
                {
                    IsBusy = true;
                    StatusText = _translations.FormatLossExplorerLoadingEvents(0);
                });

                var service = new CurrentLossExplorerService(_dataSource, _utcNowProvider);
                updated = await service.UpdateAsync(
                        _cache,
                        _cacheFilePath,
                        eventPageLoaded: page => PostToUi(() =>
                            StatusText = _translations.FormatLossExplorerLoadingEvents(page)),
                        priceBatchLoaded: (batch, total) => PostToUi(() =>
                            StatusText = _translations.FormatLossExplorerLoadingPrices(batch, total)),
                        cancellationToken: cancellationToken)
                    .ConfigureAwait(false);

                _cache = updated;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch
        {
            failed = true;
        }
        finally
        {
            _loadSemaphore.Release();
        }

        if (earlyStatus is not null)
        {
            await RunOnUiAsync(() => StatusText = earlyStatus).ConfigureAwait(false);
            return;
        }

        if (updated is not null)
        {
            await RunOnUiAsync(() =>
            {
                InvalidateOrRefreshProjection();
                StatusText = CreateReadyStatusText(updated);
                if (setBusy)
                {
                    IsBusy = false;
                }
            }).ConfigureAwait(false);
            return;
        }

        if (failed)
        {
            await RunOnUiAsync(() =>
            {
                StatusText = _translations.LossExplorerLoadError;
                if (setBusy)
                {
                    IsBusy = false;
                }
            }).ConfigureAwait(false);
            return;
        }

        if (setBusy)
        {
            await RunOnUiAsync(() => IsBusy = false).ConfigureAwait(false);
        }
    }

    public void ResetFilters()
    {
        _searchText = string.Empty;
        _selectedShopCategory = ItemShopCategories.FirstOrDefault();
        _selectedTier = ItemTiers[0];
        _selectedLevel = ItemLevels[0];
        _selectedQuality = ItemQualities[0];

        OnPropertyChanged(nameof(SearchText));
        OnPropertyChanged(nameof(SelectedShopCategory));
        OnPropertyChanged(nameof(SelectedTier));
        OnPropertyChanged(nameof(SelectedLevel));
        OnPropertyChanged(nameof(SelectedQuality));
        InvalidateOrRefreshProjection();
    }

    private void RebuildCategories()
    {
        var previousId = _selectedShopCategory?.Id;
        ItemShopCategories.Clear();
        ItemShopCategories.Add(new CraftingCategoryOption(string.Empty, string.Empty));

        var categories = _itemCatalog.Entries
            .Select(x => x.ShopCategory)
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        foreach (var category in categories)
        {
            var translated = TranslateShopCategory(category);
            ItemShopCategories.Add(new CraftingCategoryOption(category, translated));
        }

        _selectedShopCategory = ItemShopCategories.FirstOrDefault(x =>
                                    string.Equals(x.Id, previousId, StringComparison.OrdinalIgnoreCase))
                                ?? ItemShopCategories[0];
        OnPropertyChanged(nameof(SelectedShopCategory));
    }

    private string TranslateShopCategory(string categoryId)
    {
        var key = "@MARKETPLACEGUI_ROLLOUT_SHOPCATEGORY_" + categoryId.ToUpperInvariant();
        var translated = _translations.Translate(key);
        return string.Equals(translated, key, StringComparison.Ordinal)
            ? CultureInfo.CurrentCulture.TextInfo.ToTitleCase(categoryId.Replace('_', ' '))
            : translated;
    }

    private void InvalidateOrRefreshProjection()
    {
        if (_isActive)
        {
            RefreshProjection();
        }
        else
        {
            _projectionDirty = true;
        }
    }

    private void EnsureProjectionInitialized()
    {
        if (!_projectionDirty)
        {
            return;
        }

        RefreshProjection();
    }

    private void RefreshProjection()
    {
        _projectionDirty = false;
        var filter = new CurrentLossExplorerQueryFilter(
            SearchText: _searchText,
            ShopCategory: _selectedShopCategory?.Id,
            Tier: _selectedTier.Key > 0 ? _selectedTier.Key : null,
            EnchantmentLevel: _selectedLevel.Key >= 0 ? _selectedLevel.Key : null,
            QualityLevel: _selectedQuality.Key > 0 ? _selectedQuality.Key : null);

        var metadataCache = new Dictionary<string, CurrentLossExplorerItemMetadata?>(StringComparer.Ordinal);
        var entryCache = new Dictionary<string, ItemCatalogEntry?>(StringComparer.Ordinal);

        ItemCatalogEntry? GetEntryCached(string uniqueName)
        {
            if (entryCache.TryGetValue(uniqueName, out var cachedEntry))
            {
                return cachedEntry;
            }

            var resolved = ResolveCatalogEntry(uniqueName);
            entryCache[uniqueName] = resolved;
            return resolved;
        }

        CurrentLossExplorerItemMetadata? ResolveMetadataCached(string uniqueName)
        {
            if (metadataCache.TryGetValue(uniqueName, out var cachedMeta))
            {
                return cachedMeta;
            }

            var entry = GetEntryCached(uniqueName);
            var meta = entry is null
                ? null
                : new CurrentLossExplorerItemMetadata(
                    entry.GetLocalizedName(_translations.CultureName),
                    entry.ShopCategory ?? string.Empty,
                    entry.ShopSubCategory1 ?? string.Empty,
                    entry.Tier,
                    entry.EnchantmentLevel);
            metadataCache[uniqueName] = meta;
            return meta;
        }

        var projection = CurrentLossExplorerQueryService.Project(
            _cache,
            ResolveMetadataCached,
            filter);

        _storedEventCount = projection.StoredEventCount;
        _equipmentItems = CreateCards(projection.EquipmentItems, GetEntryCached);
        _inventoryItems = CreateCards(projection.InventoryItems, GetEntryCached);
        _craftingItems = CreateCards(projection.CraftingItems, GetEntryCached);

        OnPropertyChanged(nameof(StoredEventCount));
        OnPropertyChanged(nameof(StoredEventCountText));
        NotifyProjectionCollectionsChanged();
    }

    private void NotifyProjectionCollectionsChanged()
    {
        OnPropertyChanged(nameof(EquipmentItems));
        OnPropertyChanged(nameof(InventoryItems));
        OnPropertyChanged(nameof(CraftingItems));
        OnPropertyChanged(nameof(HasEquipmentItems));
        OnPropertyChanged(nameof(HasInventoryItems));
        OnPropertyChanged(nameof(HasCraftingItems));
        OnPropertyChanged(nameof(IsEquipmentEmpty));
        OnPropertyChanged(nameof(IsInventoryEmpty));
        OnPropertyChanged(nameof(IsCraftingEmpty));
    }

    private LossExplorerItemCardViewModel[] CreateCards(
        IReadOnlyList<CurrentLossExplorerItemRow> rows,
        Func<string, ItemCatalogEntry?> resolveEntry)
    {
        if (rows.Count == 0)
        {
            return Array.Empty<LossExplorerItemCardViewModel>();
        }

        var cards = new LossExplorerItemCardViewModel[rows.Count];
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            cards[i] = new LossExplorerItemCardViewModel(
                row,
                _translations,
                resolveEntry(row.ItemUniqueName),
                _fallbackIcon,
                _itemImageResolver,
                _cancellationToken);
        }

        return cards;
    }

    private ItemCatalogEntry? ResolveCatalogEntry(string uniqueName)
    {
        if (_itemCatalog.TryGet(uniqueName, out var exact))
        {
            return exact;
        }

        var atIndex = uniqueName.IndexOf('@', StringComparison.Ordinal);
        if (atIndex > 0 && _itemCatalog.TryGet(uniqueName[..atIndex], out var baseEntry))
        {
            return baseEntry;
        }

        return null;
    }

    private string CreateReadyStatusText(CurrentLossExplorerCache cache)
    {
        var timestamp = cache.LastSuccessfulSyncUtc > DateTime.MinValue
            ? cache.LastSuccessfulSyncUtc
            : cache.CreatedUtc;
        return _translations.FormatLossExplorerReady(
            cache.ObservedDays.Count,
            timestamp.ToLocalTime());
    }

    private static void PostToUi(Action action)
    {
        if (Avalonia.Application.Current is null || Dispatcher.UIThread.CheckAccess())
        {
            action();
        }
        else
        {
            Dispatcher.UIThread.Post(action);
        }
    }

    private static async Task RunOnUiAsync(Action action)
    {
        if (Avalonia.Application.Current is null || Dispatcher.UIThread.CheckAccess())
        {
            action();
            return;
        }

        await Dispatcher.UIThread.InvokeAsync(action);
    }

    private sealed class NullLossExplorerDataSource : ICurrentLossExplorerDataSource
    {
        public Task<IReadOnlyList<CurrentLossExplorerEvent>?> GetEventsPageAsync(
            int limit, int offset, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<CurrentLossExplorerEvent>?>([]);

        public Task<IReadOnlyList<CurrentLossExplorerMarketPrice>?> GetPricesAsync(
            IReadOnlyCollection<string> itemUniqueNames, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<CurrentLossExplorerMarketPrice>?>([]);
    }
}
