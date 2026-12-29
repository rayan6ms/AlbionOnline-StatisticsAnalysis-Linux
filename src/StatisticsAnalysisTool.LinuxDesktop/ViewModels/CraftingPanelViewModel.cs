using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;
using LiveChartsCore;
using LiveChartsCore.Defaults;
using LiveChartsCore.Measure;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using SkiaSharp;
using StatisticsAnalysisTool.ApplicationCore.Crafting;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Items;
using StatisticsAnalysisTool.ApplicationCore.LossExplorer;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.LinuxDesktop.ViewModels;

internal abstract class ViewModelBase : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}

internal sealed record CraftingCategoryOption(string Id, string DisplayName);
internal sealed record CraftingIntOption(int Key, string DisplayName);
internal sealed record CraftingDailyBonusOptionViewModel(string Name, decimal BonusPercent);
internal sealed record CraftingHideoutBonusOptionViewModel(
    string Name,
    int Level,
    decimal GeneralistBonusPercent,
    decimal SpecialistBonusPercent)
{
    public HideoutPowerLevel? ToPowerLevel() =>
        Level <= 0
            ? null
            : new HideoutPowerLevel(
                Level.ToString(CultureInfo.InvariantCulture),
                (GeneralistBonusPercent / 100m).ToString(CultureInfo.InvariantCulture),
                (SpecialistBonusPercent / 100m).ToString(CultureInfo.InvariantCulture));
}

internal sealed record CraftingMarketLocationOption(string ParameterName, string DisplayName, bool IsBlackMarket);

internal sealed record CraftingLocationOptionViewModel(
    CraftingLocationResult Result,
    string BonusSummary)
{
    public string ClusterId => Result.ClusterId;
    public string DisplayName => Result.DisplayName;
    public string ClusterType => Result.ClusterType;
    public decimal BaseCraftingBonusPercent => Result.BaseCraftingBonusPercent;
    public decimal MatchingModifierPercent => Result.MatchingModifierPercent;
    public decimal TotalProductionBonusPercent => Result.TotalProductionBonusPercent;
}

internal sealed class CraftingItemSearchResultViewModel : ViewModelBase
{
    private IImage? _icon;

    public CraftingItemSearchResultViewModel(
        string uniqueName,
        string name,
        IImage? icon,
        ItemCatalogEntry? catalogEntry,
        CurrentCraftingItemMetadata? metadata)
    {
        UniqueName = uniqueName;
        Name = name;
        _icon = icon;
        CatalogEntry = catalogEntry;
        Metadata = metadata;
    }

    public string UniqueName { get; }
    public string Name { get; }
    public ItemCatalogEntry? CatalogEntry { get; }
    public CurrentCraftingItemMetadata? Metadata { get; }

    public IImage? Icon
    {
        get => _icon;
        internal set => SetField(ref _icon, value);
    }
}

internal sealed class CraftingPriceOptionViewModel
{
    public required string LocationParameterName { get; init; }
    public required string LocationName { get; init; }
    public required decimal Price { get; init; }
    public required DateTime PriceDateUtc { get; init; }
    public required string PriceRankIndicator { get; init; }
    public required IBrush ForegroundBrush { get; init; }

    public string DisplayText
    {
        get
        {
            var priceText = Price > 0m
                ? Price.ToString("N0", CultureInfo.CurrentCulture)
                : "-";
            return string.IsNullOrEmpty(PriceRankIndicator)
                ? $"{LocationName}: {priceText}"
                : $"{LocationName}: {priceText} {PriceRankIndicator}";
        }
    }

    public string UpdateDateTimeText =>
        PriceDateUtc > DateTime.MinValue
            ? PriceDateUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)
            : "-";
}

internal sealed class CraftingResourceRowViewModel : ViewModelBase
{
    private decimal _unitPrice;
    private string _unitPriceText = "0";
    private decimal _grossQuantity;
    private decimal _expectedReturnQuantity;
    private decimal _netQuantity;
    private decimal _grossCost;
    private decimal _netCost;
    private bool _isPricePopupOpen;
    private bool _isUpdatingPriceText;
    private IImage? _icon;

    public string UniqueName { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public CurrentCraftingResourceKind ResourceKind { get; init; } = CurrentCraftingResourceKind.Standard;
    public string ResourceKindText { get; init; } = string.Empty;
    public decimal QuantityPerRun { get; init; }
    public double UnitWeight { get; init; }
    public bool IsReturnable { get; init; } = true;
    public decimal? MaxReturnQuantityPerRun { get; init; }

    public IImage? Icon
    {
        get => _icon;
        set => SetField(ref _icon, value);
    }

    public ObservableCollection<CraftingPriceOptionViewModel> PriceOptions { get; } = [];
    public Action? ValuesChanged { get; set; }

    public decimal UnitPrice
    {
        get => _unitPrice;
        set
        {
            var clamped = Math.Max(0m, value);
            if (_unitPrice == clamped)
            {
                return;
            }

            _unitPrice = clamped;
            if (!_isUpdatingPriceText)
            {
                _isUpdatingPriceText = true;
                _unitPriceText = clamped.ToString("0.##", CultureInfo.CurrentCulture);
                OnPropertyChanged(nameof(UnitPriceText));
                _isUpdatingPriceText = false;
            }

            OnPropertyChanged();
            ValuesChanged?.Invoke();
        }
    }

    public string UnitPriceText
    {
        get => _unitPriceText;
        set
        {
            if (_unitPriceText == value)
            {
                return;
            }

            _unitPriceText = value ?? string.Empty;
            OnPropertyChanged();
            if (!_isUpdatingPriceText && CraftingPanelViewModel.TryParseNonNegativeDecimal(_unitPriceText, out var parsed))
            {
                _isUpdatingPriceText = true;
                UnitPrice = parsed;
                _isUpdatingPriceText = false;
            }
        }
    }

    public decimal GrossQuantity
    {
        get => _grossQuantity;
        set
        {
            if (SetField(ref _grossQuantity, value))
            {
                OnPropertyChanged(nameof(GrossQuantityText));
            }
        }
    }

    public decimal ExpectedReturnQuantity
    {
        get => _expectedReturnQuantity;
        set
        {
            if (SetField(ref _expectedReturnQuantity, value))
            {
                OnPropertyChanged(nameof(ExpectedReturnQuantityText));
            }
        }
    }

    public decimal NetQuantity
    {
        get => _netQuantity;
        set
        {
            if (SetField(ref _netQuantity, value))
            {
                OnPropertyChanged(nameof(NetQuantityText));
            }
        }
    }

    public decimal GrossCost
    {
        get => _grossCost;
        set => SetField(ref _grossCost, value);
    }

    public decimal NetCost
    {
        get => _netCost;
        set
        {
            if (SetField(ref _netCost, value))
            {
                OnPropertyChanged(nameof(NetCostText));
            }
        }
    }

    public bool IsPricePopupOpen
    {
        get => _isPricePopupOpen;
        set => SetField(ref _isPricePopupOpen, value);
    }

    public string GrossQuantityText => GrossQuantity.ToString("#,0.##", CultureInfo.CurrentCulture);
    public string ExpectedReturnQuantityText => ExpectedReturnQuantity.ToString("#,0.##", CultureInfo.CurrentCulture);
    public string NetQuantityText => NetQuantity.ToString("#,0.##", CultureInfo.CurrentCulture);
    public string NetCostText => NetCost.ToString("N0", CultureInfo.CurrentCulture);
}

internal sealed class CraftingJournalRowViewModel : ViewModelBase
{
    private decimal _emptyJournalPrice;
    private string _emptyJournalPriceText = "0";
    private decimal _fullJournalPrice;
    private string _fullJournalPriceText = "0";
    private int _requiredEmptyJournals;
    private int _expectedFullJournals;
    private decimal _partialJournalPercent;
    private decimal _totalEmptyJournalCosts;
    private decimal _totalFullJournalRevenue;
    private bool _isEmptyJournalPricePopupOpen;
    private bool _isFullJournalPricePopupOpen;
    private bool _isUpdatingEmptyPriceText;
    private bool _isUpdatingFullPriceText;
    private IImage? _icon;

    public string EmptyJournalUniqueName { get; init; } = string.Empty;
    public string FullJournalUniqueName { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public decimal FamePerRun { get; init; }
    public decimal MaxFamePerJournal { get; init; }
    public double UnitWeight { get; init; }

    public IImage? Icon
    {
        get => _icon;
        set => SetField(ref _icon, value);
    }

    public ObservableCollection<CraftingPriceOptionViewModel> EmptyJournalPriceOptions { get; } = [];
    public ObservableCollection<CraftingPriceOptionViewModel> FullJournalPriceOptions { get; } = [];
    public Action? ValuesChanged { get; set; }

    public decimal EmptyJournalPrice
    {
        get => _emptyJournalPrice;
        set
        {
            var clamped = Math.Max(0m, value);
            if (_emptyJournalPrice == clamped)
            {
                return;
            }

            _emptyJournalPrice = clamped;
            if (!_isUpdatingEmptyPriceText)
            {
                _isUpdatingEmptyPriceText = true;
                _emptyJournalPriceText = clamped.ToString("0.##", CultureInfo.CurrentCulture);
                OnPropertyChanged(nameof(EmptyJournalPriceText));
                _isUpdatingEmptyPriceText = false;
            }

            OnPropertyChanged();
            ValuesChanged?.Invoke();
        }
    }

    public string EmptyJournalPriceText
    {
        get => _emptyJournalPriceText;
        set
        {
            if (_emptyJournalPriceText == value)
            {
                return;
            }

            _emptyJournalPriceText = value ?? string.Empty;
            OnPropertyChanged();
            if (!_isUpdatingEmptyPriceText && CraftingPanelViewModel.TryParseNonNegativeDecimal(_emptyJournalPriceText, out var parsed))
            {
                _isUpdatingEmptyPriceText = true;
                EmptyJournalPrice = parsed;
                _isUpdatingEmptyPriceText = false;
            }
        }
    }

    public decimal FullJournalPrice
    {
        get => _fullJournalPrice;
        set
        {
            var clamped = Math.Max(0m, value);
            if (_fullJournalPrice == clamped)
            {
                return;
            }

            _fullJournalPrice = clamped;
            if (!_isUpdatingFullPriceText)
            {
                _isUpdatingFullPriceText = true;
                _fullJournalPriceText = clamped.ToString("0.##", CultureInfo.CurrentCulture);
                OnPropertyChanged(nameof(FullJournalPriceText));
                _isUpdatingFullPriceText = false;
            }

            OnPropertyChanged();
            ValuesChanged?.Invoke();
        }
    }

    public string FullJournalPriceText
    {
        get => _fullJournalPriceText;
        set
        {
            if (_fullJournalPriceText == value)
            {
                return;
            }

            _fullJournalPriceText = value ?? string.Empty;
            OnPropertyChanged();
            if (!_isUpdatingFullPriceText && CraftingPanelViewModel.TryParseNonNegativeDecimal(_fullJournalPriceText, out var parsed))
            {
                _isUpdatingFullPriceText = true;
                FullJournalPrice = parsed;
                _isUpdatingFullPriceText = false;
            }
        }
    }

    public int RequiredEmptyJournals
    {
        get => _requiredEmptyJournals;
        set => SetField(ref _requiredEmptyJournals, value);
    }

    public int ExpectedFullJournals
    {
        get => _expectedFullJournals;
        set => SetField(ref _expectedFullJournals, value);
    }

    public decimal PartialJournalPercent
    {
        get => _partialJournalPercent;
        set
        {
            if (SetField(ref _partialJournalPercent, value))
            {
                OnPropertyChanged(nameof(PartialJournalPercentText));
            }
        }
    }

    public decimal TotalEmptyJournalCosts
    {
        get => _totalEmptyJournalCosts;
        set
        {
            if (SetField(ref _totalEmptyJournalCosts, value))
            {
                OnPropertyChanged(nameof(TotalEmptyJournalCostsText));
            }
        }
    }

    public decimal TotalFullJournalRevenue
    {
        get => _totalFullJournalRevenue;
        set
        {
            if (SetField(ref _totalFullJournalRevenue, value))
            {
                OnPropertyChanged(nameof(TotalFullJournalRevenueText));
            }
        }
    }

    public bool IsEmptyJournalPricePopupOpen
    {
        get => _isEmptyJournalPricePopupOpen;
        set => SetField(ref _isEmptyJournalPricePopupOpen, value);
    }

    public bool IsFullJournalPricePopupOpen
    {
        get => _isFullJournalPricePopupOpen;
        set => SetField(ref _isFullJournalPricePopupOpen, value);
    }

    public string PartialJournalPercentText => $"{PartialJournalPercent:N2}%";
    public string TotalEmptyJournalCostsText => TotalEmptyJournalCosts.ToString("N0", CultureInfo.CurrentCulture);
    public string TotalFullJournalRevenueText => TotalFullJournalRevenue.ToString("N0", CultureInfo.CurrentCulture);
}

internal sealed class SavedCraftingRowViewModel : ViewModelBase
{
    private static readonly IBrush PositiveBrush = new ImmutableSolidColorBrush(Color.Parse("#3EB35D"));
    private static readonly IBrush NegativeBrush = new ImmutableSolidColorBrush(Color.Parse("#E25B5B"));
    private static readonly IBrush NeutralBrush = new ImmutableSolidColorBrush(Color.Parse("#E9EDF1"));
    private static readonly IBrush FocusYesBrush = new ImmutableSolidColorBrush(Color.Parse("#3EB35D"));
    private static readonly IBrush FocusNoBrush = new ImmutableSolidColorBrush(Color.Parse("#C94A4A"));

    private IImage? _icon;

    public required CurrentSavedCraftingDto Dto { get; init; }
    public required string ItemName { get; init; }
    public required string Summary { get; init; }

    public IImage? Icon
    {
        get => _icon;
        set => SetField(ref _icon, value);
    }

    public Guid Id => Dto.Id;
    public string ItemUniqueName => Dto.ItemUniqueName;
    public bool UsesFocus => Dto.UsesFocus;
    public string FocusGlyph => Dto.UsesFocus ? "\uF00C" : "\uF00D";
    public IBrush FocusBrush => Dto.UsesFocus ? FocusYesBrush : FocusNoBrush;
    public string TotalCostsText => Dto.TotalCosts.ToString("N0", CultureInfo.CurrentCulture);
    public string ProfitText => Dto.Profit.ToString("N0", CultureInfo.CurrentCulture);
    public string ProfitPerItemText => Dto.ProfitPerItem.ToString("N0", CultureInfo.CurrentCulture);
    public string RoiText => $"{Dto.RoiPercent:N2}%";
    public string BreakEvenText => Dto.BreakEvenPrice.ToString("N0", CultureInfo.CurrentCulture);
    public string LastChangedText => Dto.LastChangedUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
    public string Notes
    {
        get => Dto.Notes;
        set
        {
            if (Dto.Notes == value)
            {
                return;
            }

            Dto.Notes = value;
            OnPropertyChanged();
        }
    }

    public IBrush ProfitBrush => Dto.Profit > 0m ? PositiveBrush : Dto.Profit < 0m ? NegativeBrush : NeutralBrush;
    public IBrush ProfitPerItemBrush => Dto.ProfitPerItem > 0m ? PositiveBrush : Dto.ProfitPerItem < 0m ? NegativeBrush : NeutralBrush;
    public IBrush RoiBrush => Dto.RoiPercent > 0m ? PositiveBrush : Dto.RoiPercent < 0m ? NegativeBrush : NeutralBrush;
}

internal sealed class BlackMarketItemRowViewModel : ViewModelBase
{
    private static readonly IBrush DefaultTextBrush = new ImmutableSolidColorBrush(Color.Parse("#E9EDF1"));
    private static readonly IBrush[] TierBrushes =
    [
        DefaultTextBrush,
        new ImmutableSolidColorBrush(Color.Parse("#8A8A8A")),
        new ImmutableSolidColorBrush(Color.Parse("#A87545")),
        new ImmutableSolidColorBrush(Color.Parse("#4CAF50")),
        new ImmutableSolidColorBrush(Color.Parse("#3F7FD8")),
        new ImmutableSolidColorBrush(Color.Parse("#C84040")),
        new ImmutableSolidColorBrush(Color.Parse("#D9822B")),
        new ImmutableSolidColorBrush(Color.Parse("#D8B637")),
        new ImmutableSolidColorBrush(Color.Parse("#E6E6E6"))
    ];

    private static readonly IBrush[] LevelBrushes =
    [
        new ImmutableSolidColorBrush(Color.Parse("#B1B0AE")),
        new ImmutableSolidColorBrush(Color.Parse("#6BFF91")),
        new ImmutableSolidColorBrush(Color.Parse("#4FF0FD")),
        new ImmutableSolidColorBrush(Color.Parse("#B866FE")),
        new ImmutableSolidColorBrush(Color.Parse("#F3DC59"))
    ];

    private CurrentBlackMarketHistoryEntry? _history;
    private DateTime _referenceUtc;
    private IImage? _icon;

    public BlackMarketItemRowViewModel(
        ItemCatalogEntry item,
        string displayName,
        int qualityLevel,
        string qualityName,
        IImage? icon,
        CurrentBlackMarketHistoryEntry? history,
        DateTime referenceUtc)
    {
        Item = item;
        ItemName = displayName;
        QualityLevel = qualityLevel;
        QualityName = qualityName;
        _icon = icon;
        _history = history;
        _referenceUtc = referenceUtc;
    }

    public ItemCatalogEntry Item { get; }
    public string ItemUniqueName => Item.UniqueName;
    public string ItemName { get; }
    public int Tier => Item.Tier;
    public int EnchantmentLevel => Item.EnchantmentLevel;
    public string TierLevelString => Item.TierLevel;
    public string TierText => Tier is >= 1 and <= 8 ? Tier.ToString(CultureInfo.InvariantCulture) : "T?";
    public string EnchantmentLevelText => EnchantmentLevel.ToString(CultureInfo.InvariantCulture);
    public IBrush TierBrush => Tier is >= 1 and <= 8 ? TierBrushes[Tier] : DefaultTextBrush;
    public IBrush EnchantmentBrush => EnchantmentLevel is >= 0 and <= 4 ? LevelBrushes[EnchantmentLevel] : DefaultTextBrush;
    public int QualityLevel { get; }
    public string QualityName { get; }

    public IImage? Icon
    {
        get => _icon;
        internal set => SetField(ref _icon, value);
    }

    public ulong CurrentBuyPrice => _history?.CurrentBuyPrice ?? 0UL;
    public long LatestAveragePrice => _history?.LatestAveragePrice ?? 0L;
    public int SoldLast30Days => _history?.GetSoldLast30Days(_referenceUtc) ?? 0;
    public int SoldLast365Days => _history?.GetSoldLast365Days(_referenceUtc) ?? 0;

    public string CurrentBuyPriceText => CurrentBuyPrice.ToString("N0", CultureInfo.CurrentCulture);
    public string LatestAveragePriceText => LatestAveragePrice.ToString("N0", CultureInfo.CurrentCulture);
    public string SoldLast30DaysText => SoldLast30Days.ToString("N0", CultureInfo.CurrentCulture);
    public string SoldLast365DaysText => SoldLast365Days.ToString("N0", CultureInfo.CurrentCulture);
    public string LastUpdatedText =>
        _history is { LastUpdatedUtc: var updated } && updated > DateTime.MinValue
            ? updated.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)
            : string.Empty;

    public CurrentBlackMarketItemRowDescriptor ToDescriptor() =>
        new(
            ItemUniqueName,
            ItemName,
            Item.ShopCategory,
            Item.ShopSubCategory1,
            Item.ShopSubCategory2,
            Item.ShopSubCategory3,
            Item.Tier,
            Item.EnchantmentLevel,
            QualityLevel);

    public void Refresh(CurrentBlackMarketHistoryEntry? history, DateTime referenceUtc)
    {
        _history = history;
        _referenceUtc = referenceUtc;
        OnPropertyChanged(nameof(CurrentBuyPrice));
        OnPropertyChanged(nameof(LatestAveragePrice));
        OnPropertyChanged(nameof(SoldLast30Days));
        OnPropertyChanged(nameof(SoldLast365Days));
        OnPropertyChanged(nameof(CurrentBuyPriceText));
        OnPropertyChanged(nameof(LatestAveragePriceText));
        OnPropertyChanged(nameof(SoldLast30DaysText));
        OnPropertyChanged(nameof(SoldLast365DaysText));
        OnPropertyChanged(nameof(LastUpdatedText));
    }
}

internal sealed class BlackMarketPanelViewModel : ViewModelBase
{
    private const int MaxConcurrentBlackMarketIconHydrations = 24;

    private readonly DashboardTranslations _translations;
    private readonly CurrentBlackMarketHistoryService _service = new();
    private readonly Func<DateTime> _utcNowProvider;
    private readonly IImage? _fallbackIcon;
    private readonly Func<ItemCatalogEntry, CancellationToken, Task<IImage?>>? _itemImageResolver;
    private readonly CancellationToken _cancellationToken;
    private readonly Dictionary<(string ItemUniqueName, int QualityLevel), BlackMarketItemRowViewModel> _rowsByKey = new();
    private readonly HashSet<string> _hydratedUniqueNames = new(StringComparer.Ordinal);
    private readonly List<BlackMarketItemRowViewModel> _allRows = [];
    private IReadOnlyList<BlackMarketItemRowViewModel> _filteredItems = Array.Empty<BlackMarketItemRowViewModel>();
    private bool _rowsDirty;
    private ItemCatalog _itemCatalog = ItemCatalog.Empty;
    private CurrentBlackMarketHistoryStore? _store;
    private CurrentBlackMarketCaptureAdapter _captureAdapter;

    private string _searchText = string.Empty;
    private CraftingCategoryOption? _selectedShopCategory;
    private CraftingCategoryOption? _selectedShopSubCategory1;
    private CraftingCategoryOption? _selectedShopSubCategory2;
    private CraftingCategoryOption? _selectedShopSubCategory3;
    private CraftingIntOption _selectedTier;
    private CraftingIntOption _selectedLevel;
    private CraftingIntOption _selectedQuality;
    private CraftingIntOption _selectedChartDays;
    private BlackMarketItemRowViewModel? _selectedItem;
    private string _selectedItemTitle = string.Empty;
    private double _selectedItemAverageItemsPerDay;
    private string _itemCounterText = "0/0";
    private string _marketStatusText;
    private string[] _chartLabels = [];

    private ObservableCollection<ISeries> _chartSeries = [];
    private Axis[] _chartXAxes = [];
    private Axis[] _chartYAxes = [];

    public BlackMarketPanelViewModel(
        DashboardTranslations translations,
        string? storeFilePath = null,
        IImage? fallbackIcon = null,
        Func<DateTime>? utcNowProvider = null,
        Func<ItemCatalogEntry, CancellationToken, Task<IImage?>>? itemImageResolver = null,
        CancellationToken cancellationToken = default)
    {
        _translations = translations ?? throw new ArgumentNullException(nameof(translations));
        _fallbackIcon = fallbackIcon;
        _itemImageResolver = itemImageResolver;
        _cancellationToken = cancellationToken;
        _utcNowProvider = utcNowProvider ?? (() => DateTime.UtcNow);
        _marketStatusText = translations.BlackMarketLocationHint;

        if (!string.IsNullOrWhiteSpace(storeFilePath))
        {
            _store = new CurrentBlackMarketHistoryStore(storeFilePath);
        }

        _captureAdapter = CreateCaptureAdapter();

        ItemTiers = CreateTierOptions(translations);
        ItemLevels = CreateLevelOptions(translations);
        ItemQualities = CreateQualityOptions(translations);
        ChartDayFilters =
        [
            new(7, "7d"),
            new(30, "30d"),
            new(90, "90d"),
            new(365, "365d")
        ];

        _selectedTier = ItemTiers[0];
        _selectedLevel = ItemLevels[0];
        _selectedQuality = ItemQualities[0];
        _selectedChartDays = ChartDayFilters[1]; // 30 days default

        ResetFiltersCommand = new DelegateCommand(ResetFilters);
        ResetChart();
    }

    public DashboardTranslations Translations => _translations;
    public CurrentBlackMarketHistoryService Service => _service;
    public IReadOnlyList<BlackMarketItemRowViewModel> FilteredItems
    {
        get
        {
            EnsureRowsInitialized();
            return _filteredItems;
        }
        private set => SetField(ref _filteredItems, value);
    }
    public ObservableCollection<CraftingCategoryOption> ItemShopCategories { get; } = [];
    public ObservableCollection<CraftingCategoryOption> ItemSubCategories1 { get; } = [];
    public ObservableCollection<CraftingCategoryOption> ItemSubCategories2 { get; } = [];
    public ObservableCollection<CraftingCategoryOption> ItemSubCategories3 { get; } = [];
    public IReadOnlyList<CraftingIntOption> ItemTiers { get; }
    public IReadOnlyList<CraftingIntOption> ItemLevels { get; }
    public IReadOnlyList<CraftingIntOption> ItemQualities { get; }
    public IReadOnlyList<CraftingIntOption> ChartDayFilters { get; }
    public ICommand ResetFiltersCommand { get; }
    public SolidColorPaint ChartLegendTextPaint { get; } = new(new SKColor(0xE9, 0xED, 0xF1));

    public ObservableCollection<ISeries> ChartSeries
    {
        get => _chartSeries;
        private set => SetField(ref _chartSeries, value);
    }

    public Axis[] ChartXAxes
    {
        get => _chartXAxes;
        private set => SetField(ref _chartXAxes, value);
    }

    public Axis[] ChartYAxes
    {
        get => _chartYAxes;
        private set => SetField(ref _chartYAxes, value);
    }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetField(ref _searchText, value ?? string.Empty))
            {
                RefreshFilteredItems();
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
                RebuildSubCategories1();
                RefreshFilteredItems();
            }
        }
    }

    public CraftingCategoryOption? SelectedShopSubCategory1
    {
        get => _selectedShopSubCategory1;
        set
        {
            if (SetField(ref _selectedShopSubCategory1, value))
            {
                RebuildSubCategories2();
                RefreshFilteredItems();
            }
        }
    }

    public CraftingCategoryOption? SelectedShopSubCategory2
    {
        get => _selectedShopSubCategory2;
        set
        {
            if (SetField(ref _selectedShopSubCategory2, value))
            {
                RebuildSubCategories3();
                RefreshFilteredItems();
            }
        }
    }

    public CraftingCategoryOption? SelectedShopSubCategory3
    {
        get => _selectedShopSubCategory3;
        set
        {
            if (SetField(ref _selectedShopSubCategory3, value))
            {
                RefreshFilteredItems();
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
                RefreshFilteredItems();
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
                RefreshFilteredItems();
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
                RefreshFilteredItems();
            }
        }
    }

    public CraftingIntOption SelectedChartDays
    {
        get => _selectedChartDays;
        set
        {
            if (SetField(ref _selectedChartDays, value ?? ChartDayFilters[1]))
            {
                RefreshSelectedItemDetails();
            }
        }
    }

    public BlackMarketItemRowViewModel? SelectedItem
    {
        get
        {
            EnsureRowsInitialized();
            return _selectedItem;
        }
        set
        {
            EnsureRowsInitialized();
            if (SetField(ref _selectedItem, value))
            {
                RefreshSelectedItemDetails();
            }
        }
    }

    public string SelectedItemTitle
    {
        get => _selectedItemTitle;
        private set => SetField(ref _selectedItemTitle, value);
    }

    public double SelectedItemAverageItemsPerDay
    {
        get => _selectedItemAverageItemsPerDay;
        private set
        {
            if (SetField(ref _selectedItemAverageItemsPerDay, value))
            {
                OnPropertyChanged(nameof(SelectedItemAverageItemsPerDayText));
            }
        }
    }

    public string SelectedItemAverageItemsPerDayText =>
        SelectedItemAverageItemsPerDay.ToString("N1", CultureInfo.CurrentCulture);

    public string SelectedItemCurrentBuyPriceText => SelectedItem?.CurrentBuyPriceText ?? "0";
    public string SelectedItemLatestAveragePriceText => SelectedItem?.LatestAveragePriceText ?? "0";
    public string SelectedItemSoldLast30DaysText => SelectedItem?.SoldLast30DaysText ?? "0";
    public string SelectedItemSoldLast365DaysText => SelectedItem?.SoldLast365DaysText ?? "0";

    public string MarketStatusText
    {
        get => _marketStatusText;
        private set => SetField(ref _marketStatusText, value);
    }

    public string ItemCounterText
    {
        get
        {
            EnsureRowsInitialized();
            return _itemCounterText;
        }
        private set => SetField(ref _itemCounterText, value);
    }

    public void SetItemCatalog(ItemCatalog itemCatalog)
    {
        var nextCatalog = itemCatalog ?? ItemCatalog.Empty;
        var sameCatalog = ReferenceEquals(_itemCatalog, nextCatalog);
        _itemCatalog = nextCatalog;
        if (sameCatalog && _rowsDirty && ItemShopCategories.Count > 1)
        {
            return;
        }

        _allRows.Clear();
        _rowsByKey.Clear();
        _hydratedUniqueNames.Clear();
        FilteredItems = Array.Empty<BlackMarketItemRowViewModel>();
        _selectedItem = null;
        _rowsDirty = true;
        if (!sameCatalog || ItemShopCategories.Count <= 1)
        {
            RebuildCategories();
        }

        ItemCounterText = "0/0";
        RefreshSelectedItemDetails();
    }

    public void ReleaseRowsForMemory()
    {
        // Keep _itemCatalog reference (already shared by MainWindowViewModel) so live Black Market
        // packet capture continues resolving item indices while Tab 7 is unmounted.
        _allRows.Clear();
        _allRows.TrimExcess();
        _rowsByKey.Clear();
        _rowsByKey.TrimExcess();
        _hydratedUniqueNames.Clear();
        _hydratedUniqueNames.TrimExcess();
        _rowsDirty = false;
        FilteredItems = Array.Empty<BlackMarketItemRowViewModel>();
        _selectedItem = null;
        _chartSeries = [];
        OnPropertyChanged(nameof(SelectedItem));
        OnPropertyChanged(nameof(ChartSeries));
        _rowsDirty = true;
    }

    private void EnsureRowsInitialized()
    {
        if (!_rowsDirty)
        {
            return;
        }

        _rowsDirty = false;
        BuildRows();
        RefreshFilteredItems();
        RefreshSelectedItemDetails();
    }

    public void SwitchStore(string? storeFilePath)
    {
        _store = string.IsNullOrWhiteSpace(storeFilePath)
            ? null
            : new CurrentBlackMarketHistoryStore(storeFilePath);
        _captureAdapter.Reset();
    }

    public async Task LoadFromStoreAsync(CancellationToken cancellationToken = default)
    {
        var store = _store;
        if (store is null)
        {
            return;
        }

        IReadOnlyList<CurrentBlackMarketHistoryEntry> entries;
        try
        {
            entries = await Task.Run(
                () => store.LoadAsync(cancellationToken),
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            entries = [];
        }

        var now = _utcNowProvider();
        if (Avalonia.Application.Current is null || Dispatcher.UIThread.CheckAccess())
        {
            _service.LoadEntries(entries, now);
            RefreshAllRowsFromHistory();
        }
        else
        {
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                _service.LoadEntries(entries, now);
                RefreshAllRowsFromHistory();
            });
        }
    }

    public async Task SaveToStoreAsync(CancellationToken cancellationToken = default)
    {
        if (_store is null)
        {
            return;
        }

        var now = _utcNowProvider();
        var entries = _service.ExportPersistableEntries(IsItemUniqueNameEligible, now);
        try
        {
            await _store.SaveAsync(entries, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    public CurrentBlackMarketCaptureReplayResult ApplyCaptureSnapshot(TrackingPacketSnapshot? snapshot)
    {
        var result = _captureAdapter.Apply(snapshot);
        if (result.UpdatedEntryCount > 0)
        {
            RefreshAllRowsFromHistory();
        }

        return result;
    }

    public void ResetFilters()
    {
        _searchText = string.Empty;
        _selectedShopCategory = ItemShopCategories.FirstOrDefault();
        _selectedShopSubCategory1 = null;
        _selectedShopSubCategory2 = null;
        _selectedShopSubCategory3 = null;
        _selectedTier = ItemTiers[0];
        _selectedLevel = ItemLevels[0];
        _selectedQuality = ItemQualities[0];
        RebuildSubCategories1();
        OnPropertyChanged(nameof(SearchText));
        OnPropertyChanged(nameof(SelectedShopCategory));
        OnPropertyChanged(nameof(SelectedShopSubCategory1));
        OnPropertyChanged(nameof(SelectedShopSubCategory2));
        OnPropertyChanged(nameof(SelectedShopSubCategory3));
        OnPropertyChanged(nameof(SelectedTier));
        OnPropertyChanged(nameof(SelectedLevel));
        OnPropertyChanged(nameof(SelectedQuality));
        RefreshFilteredItems();
    }

    internal static bool IsEligibleCatalogEntry(ItemCatalogEntry? item)
    {
        if (item is null)
        {
            return false;
        }

        var slot = item.SlotType?.Trim().ToLowerInvariant() ?? string.Empty;
        var kind = item.ItemType switch
        {
            ItemCatalogType.Weapon => CurrentBlackMarketItemKind.Weapon,
            ItemCatalogType.TransformationWeapon => CurrentBlackMarketItemKind.TransformationWeapon,
            ItemCatalogType.Equipment => CurrentBlackMarketItemKind.Equipment,
            _ => CurrentBlackMarketItemKind.Other
        };
        var isMainHand = slot == "mainhand";
        var isEquipmentSlot = slot is "offhand" or "armor" or "head" or "shoes" or "cape" or "bag";
        var isGatheringTool = item.ShopSubCategory1.Equals("tools", StringComparison.OrdinalIgnoreCase)
                              || item.UniqueName.Contains("_TOOL_", StringComparison.OrdinalIgnoreCase);

        return CurrentBlackMarketEligibility.IsEligible(
            new CurrentBlackMarketItemFacts(kind, isMainHand, isEquipmentSlot, isGatheringTool));
    }

    private bool IsItemUniqueNameEligible(string uniqueName)
    {
        if (_itemCatalog.Count == 0)
        {
            return !string.IsNullOrWhiteSpace(uniqueName);
        }

        return _itemCatalog.TryGet(uniqueName, out var entry) && IsEligibleCatalogEntry(entry);
    }

    private CurrentBlackMarketCaptureAdapter CreateCaptureAdapter()
    {
        return new CurrentBlackMarketCaptureAdapter(
            _service,
            index => _itemCatalog.TryGet(index, out var item) && item is not null
                ? (item.UniqueName, item.Tier, item.EnchantmentLevel)
                : null,
            uniqueName => _itemCatalog.TryGet(uniqueName, out var item) && item is not null
                ? (item.Index, item.Tier, item.EnchantmentLevel)
                : (0, 0, 0));
    }

    private void BuildRows()
    {
        _allRows.Clear();
        _rowsByKey.Clear();
        _hydratedUniqueNames.Clear();
        var now = _utcNowProvider();
        var cultureName = _translations.CultureName;

        var eligible = new List<(ItemCatalogEntry Item, string DisplayName)>();
        foreach (var item in _itemCatalog.Entries)
        {
            if (IsEligibleCatalogEntry(item))
            {
                eligible.Add((item, item.GetLocalizedName(cultureName)));
            }
        }

        eligible.Sort((a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.DisplayName, b.DisplayName));

        var totalRows = eligible.Count * 5;
        if (_allRows.Capacity < totalRows)
        {
            _allRows.Capacity = totalRows;
        }

        _rowsByKey.EnsureCapacity(totalRows);
        string[] qualityNames =
        [
            string.Empty,
            GetQualityName(1),
            GetQualityName(2),
            GetQualityName(3),
            GetQualityName(4),
            GetQualityName(5)
        ];

        foreach (var (item, displayName) in eligible)
        {
            for (var quality = 1; quality <= 5; quality++)
            {
                var entry = _service.GetEntry(item.UniqueName, quality, now);
                var row = new BlackMarketItemRowViewModel(
                    item,
                    displayName,
                    quality,
                    qualityNames[quality],
                    _fallbackIcon,
                    entry,
                    now);
                _allRows.Add(row);
                _rowsByKey[(item.UniqueName, quality)] = row;
            }
        }
    }

    private void RefreshAllRowsFromHistory()
    {
        if (_rowsDirty)
        {
            return;
        }

        var now = _utcNowProvider();
        foreach (var row in _allRows)
        {
            var entry = _service.GetEntry(row.ItemUniqueName, row.QualityLevel, now);
            row.Refresh(entry, now);
        }

        RefreshSelectedItemDetails();
    }

    private void RefreshFilteredItems()
    {
        if (_rowsDirty)
        {
            _rowsDirty = false;
            BuildRows();
        }

        var searchText = _searchText.Trim();
        var shopCategory = string.IsNullOrWhiteSpace(_selectedShopCategory?.Id) ? null : _selectedShopCategory.Id;
        var subCat1 = string.IsNullOrWhiteSpace(_selectedShopSubCategory1?.Id) ? null : _selectedShopSubCategory1.Id;
        var subCat2 = string.IsNullOrWhiteSpace(_selectedShopSubCategory2?.Id) ? null : _selectedShopSubCategory2.Id;
        var subCat3 = string.IsNullOrWhiteSpace(_selectedShopSubCategory3?.Id) ? null : _selectedShopSubCategory3.Id;
        int? tier = _selectedTier.Key > 0 ? _selectedTier.Key : null;
        int? enchantLevel = _selectedLevel.Key >= 0 ? _selectedLevel.Key : null;
        var qualityLevel = _selectedQuality.Key;

        IReadOnlyList<BlackMarketItemRowViewModel> nextFiltered;
        var isUnfiltered = searchText.Length == 0
                           && shopCategory is null
                           && subCat1 is null
                           && subCat2 is null
                           && subCat3 is null
                           && !tier.HasValue
                           && !enchantLevel.HasValue
                           && qualityLevel <= 0;

        if (isUnfiltered)
        {
            nextFiltered = _allRows.ToArray();
        }
        else
        {
            var matches = new List<BlackMarketItemRowViewModel>();
            foreach (var row in _allRows)
            {
                if (MatchesRowFilter(row, searchText, shopCategory, subCat1, subCat2, subCat3, tier, enchantLevel, qualityLevel))
                {
                    matches.Add(row);
                }
            }

            nextFiltered = matches;
        }

        HydrateVisibleRowIcons(nextFiltered);
        FilteredItems = nextFiltered;

        ItemCounterText = $"{nextFiltered.Count:N0}/{_allRows.Count:N0}";
        if (_selectedItem is not null && !nextFiltered.Contains(_selectedItem))
        {
            SelectedItem = nextFiltered.FirstOrDefault();
        }
    }

    private static bool MatchesRowFilter(
        BlackMarketItemRowViewModel row,
        string searchText,
        string? shopCategory,
        string? subCat1,
        string? subCat2,
        string? subCat3,
        int? tier,
        int? enchantLevel,
        int qualityLevel)
    {
        if (qualityLevel > 0 && row.QualityLevel != qualityLevel)
        {
            return false;
        }

        if (tier.HasValue && row.Tier != tier.Value)
        {
            return false;
        }

        if (enchantLevel.HasValue && row.EnchantmentLevel != enchantLevel.Value)
        {
            return false;
        }

        var item = row.Item;
        if (shopCategory is not null
            && !string.Equals(item.ShopCategory, shopCategory, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (subCat1 is not null
            && !string.Equals(item.ShopSubCategory1, subCat1, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (subCat2 is not null
            && !string.Equals(item.ShopSubCategory2, subCat2, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (subCat3 is not null
            && !string.Equals(item.ShopSubCategory3, subCat3, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (searchText.Length > 0
            && !row.ItemName.Contains(searchText, StringComparison.OrdinalIgnoreCase)
            && !row.ItemUniqueName.Contains(searchText, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return true;
    }

    internal void EnsureRowIconLoaded(BlackMarketItemRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        HydrateItemRowIcon(row.Item);
    }

    private void HydrateVisibleRowIcons(IReadOnlyList<BlackMarketItemRowViewModel> rows)
    {
        if (_itemImageResolver is null || _cancellationToken.IsCancellationRequested)
        {
            return;
        }

        var scheduled = 0;
        foreach (var row in rows)
        {
            if (scheduled >= MaxConcurrentBlackMarketIconHydrations)
            {
                break;
            }

            if (HydrateItemRowIcon(row.Item))
            {
                scheduled++;
            }
        }
    }

    private bool HydrateItemRowIcon(ItemCatalogEntry item)
    {
        if (_itemImageResolver is null
            || _cancellationToken.IsCancellationRequested
            || !_hydratedUniqueNames.Add(item.UniqueName))
        {
            return false;
        }

        var loadTask = _itemImageResolver(item, _cancellationToken);
        if (loadTask.IsCompletedSuccessfully)
        {
            if (loadTask.Result is { } cached)
            {
                ApplyRowIcon(item.UniqueName, cached);
            }

            return true;
        }

        _ = AwaitItemRowIconAsync(item.UniqueName, loadTask);
        return true;
    }

    private void ApplyRowIcon(string uniqueName, IImage image)
    {
        for (var quality = 1; quality <= 5; quality++)
        {
            if (_rowsByKey.TryGetValue((uniqueName, quality), out var row))
            {
                row.Icon = image;
            }
        }
    }

    private async Task AwaitItemRowIconAsync(string uniqueName, Task<IImage?> loadTask)
    {
        try
        {
            var image = await loadTask.ConfigureAwait(false);
            if (image is null || _cancellationToken.IsCancellationRequested)
            {
                return;
            }

            if (Avalonia.Application.Current is null || Dispatcher.UIThread.CheckAccess())
            {
                ApplyRowIcon(uniqueName, image);
            }
            else
            {
                Dispatcher.UIThread.Post(() => ApplyRowIcon(uniqueName, image));
            }
        }
        catch (OperationCanceledException) when (_cancellationToken.IsCancellationRequested)
        {
        }
    }

    private void RefreshSelectedItemDetails()
    {
        OnPropertyChanged(nameof(SelectedItemCurrentBuyPriceText));
        OnPropertyChanged(nameof(SelectedItemLatestAveragePriceText));
        OnPropertyChanged(nameof(SelectedItemSoldLast30DaysText));
        OnPropertyChanged(nameof(SelectedItemSoldLast365DaysText));

        var selected = _selectedItem;
        if (selected is null)
        {
            SelectedItemTitle = string.Empty;
            SelectedItemAverageItemsPerDay = 0d;
            ResetChart();
            return;
        }

        SelectedItemTitle = $"{selected.ItemName} | {selected.TierLevelString} | {selected.QualityName}";
        HydrateItemRowIcon(selected.Item);
        var now = _utcNowProvider();
        var entry = _service.GetEntry(selected.ItemUniqueName, selected.QualityLevel, now);
        var projection = CurrentBlackMarketHistoryService.ProjectChart(
            entry,
            SelectedChartDays.Key,
            now);

        SelectedItemAverageItemsPerDay = projection.AverageItemsPerDay;

        _chartLabels = Enumerable.Range(0, projection.ChartDays)
            .Select(offset => projection.FromDateUtc.AddDays(offset).ToString("dd.MM", CultureInfo.CurrentCulture))
            .ToArray();

        ChartXAxes =
        [
            new Axis
            {
                Labels = _chartLabels,
                LabelsRotation = 45,
                MinStep = 1,
                ForceStepToMin = true,
                Labeler = GetChartLabel,
                LabelsPaint = new SolidColorPaint(new SKColor(0xA9, 0xB5, 0xC1))
            }
        ];

        ChartYAxes =
        [
            new Axis
            {
                Name = "Items",
                MinLimit = 0,
                NamePaint = new SolidColorPaint(new SKColor(0xA9, 0xB5, 0xC1)),
                LabelsPaint = new SolidColorPaint(new SKColor(0xA9, 0xB5, 0xC1))
            },
            new Axis
            {
                Name = "Silver",
                Position = AxisPosition.End,
                MinLimit = 0,
                NamePaint = new SolidColorPaint(new SKColor(0xA9, 0xB5, 0xC1)),
                LabelsPaint = new SolidColorPaint(new SKColor(0xA9, 0xB5, 0xC1)),
                Labeler = value => value.ToString("N0", CultureInfo.CurrentCulture)
            }
        ];

        var pricePoints = projection.AveragePricePoints
            .Select(p => new ObservablePoint(p.DayIndex, p.AveragePrice))
            .ToList();

        ChartSeries =
        [
            new ColumnSeries<int>
            {
                Name = "Items",
                Values = projection.ItemCounts,
                Fill = new SolidColorPaint(new SKColor(0x22, 0x80, 0xBF)),
                Stroke = null,
                ScalesYAt = 0
            },
            new LineSeries<ObservablePoint>
            {
                Name = "Silver",
                Values = pricePoints,
                Fill = null,
                GeometrySize = 6,
                Stroke = new SolidColorPaint(new SKColor(208, 208, 208, 255), 2),
                GeometryStroke = new SolidColorPaint(new SKColor(208, 208, 208, 255), 2),
                GeometryFill = new SolidColorPaint(new SKColor(120, 120, 120, 255)),
                ScalesYAt = 1
            }
        ];
    }

    private string GetChartLabel(double value)
    {
        var index = (int)Math.Round(value);
        if (index < 0 || index >= _chartLabels.Length)
        {
            return string.Empty;
        }

        var step = Math.Max(1, _chartLabels.Length / 12);
        return index % step == 0 || index == _chartLabels.Length - 1
            ? _chartLabels[index]
            : string.Empty;
    }

    private void ResetChart()
    {
        _chartLabels = [];
        ChartSeries = [];
        ChartXAxes = [];
        ChartYAxes = [];
    }

    private void RebuildCategories()
    {
        var previousCategoryId = _selectedShopCategory?.Id;
        var eligible = _itemCatalog.Entries.Where(IsEligibleCatalogEntry).ToList();
        ItemShopCategories.Clear();
        ItemShopCategories.Add(new CraftingCategoryOption(string.Empty, string.Empty));
        foreach (var id in eligible.Select(x => x.ShopCategory)
                     .Where(x => !string.IsNullOrWhiteSpace(x))
                     .Distinct(StringComparer.OrdinalIgnoreCase)
                     .OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
        {
            ItemShopCategories.Add(new CraftingCategoryOption(id, FormatCategoryName(id)));
        }

        _selectedShopCategory = (!string.IsNullOrWhiteSpace(previousCategoryId)
                ? ItemShopCategories.FirstOrDefault(x => string.Equals(x.Id, previousCategoryId, StringComparison.OrdinalIgnoreCase))
                : null)
            ?? ItemShopCategories[0];
        OnPropertyChanged(nameof(SelectedShopCategory));
        RebuildSubCategories1();
    }

    private void RebuildSubCategories1()
    {
        ItemSubCategories1.Clear();
        ItemSubCategories1.Add(new CraftingCategoryOption(string.Empty, string.Empty));
        if (!string.IsNullOrWhiteSpace(_selectedShopCategory?.Id))
        {
            foreach (var id in _itemCatalog.Entries
                         .Where(x => IsEligibleCatalogEntry(x)
                                     && string.Equals(x.ShopCategory, _selectedShopCategory.Id, StringComparison.OrdinalIgnoreCase))
                         .Select(x => x.ShopSubCategory1)
                         .Where(x => !string.IsNullOrWhiteSpace(x))
                         .Distinct(StringComparer.OrdinalIgnoreCase)
                         .OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                ItemSubCategories1.Add(new CraftingCategoryOption(id, FormatCategoryName(id)));
            }
        }

        _selectedShopSubCategory1 = ItemSubCategories1[0];
        RebuildSubCategories2();
        OnPropertyChanged(nameof(SelectedShopSubCategory1));
    }

    private void RebuildSubCategories2()
    {
        ItemSubCategories2.Clear();
        ItemSubCategories2.Add(new CraftingCategoryOption(string.Empty, string.Empty));
        if (!string.IsNullOrWhiteSpace(_selectedShopSubCategory1?.Id))
        {
            foreach (var id in _itemCatalog.Entries
                         .Where(x => IsEligibleCatalogEntry(x)
                                     && string.Equals(x.ShopCategory, _selectedShopCategory?.Id, StringComparison.OrdinalIgnoreCase)
                                     && string.Equals(x.ShopSubCategory1, _selectedShopSubCategory1.Id, StringComparison.OrdinalIgnoreCase))
                         .Select(x => x.ShopSubCategory2)
                         .Where(x => !string.IsNullOrWhiteSpace(x))
                         .Distinct(StringComparer.OrdinalIgnoreCase)
                         .OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                ItemSubCategories2.Add(new CraftingCategoryOption(id, FormatCategoryName(id)));
            }
        }

        _selectedShopSubCategory2 = ItemSubCategories2[0];
        RebuildSubCategories3();
        OnPropertyChanged(nameof(SelectedShopSubCategory2));
    }

    private void RebuildSubCategories3()
    {
        ItemSubCategories3.Clear();
        ItemSubCategories3.Add(new CraftingCategoryOption(string.Empty, string.Empty));
        if (!string.IsNullOrWhiteSpace(_selectedShopSubCategory2?.Id))
        {
            foreach (var id in _itemCatalog.Entries
                         .Where(x => IsEligibleCatalogEntry(x)
                                     && string.Equals(x.ShopCategory, _selectedShopCategory?.Id, StringComparison.OrdinalIgnoreCase)
                                     && string.Equals(x.ShopSubCategory1, _selectedShopSubCategory1?.Id, StringComparison.OrdinalIgnoreCase)
                                     && string.Equals(x.ShopSubCategory2, _selectedShopSubCategory2.Id, StringComparison.OrdinalIgnoreCase))
                         .Select(x => x.ShopSubCategory3)
                         .Where(x => !string.IsNullOrWhiteSpace(x))
                         .Distinct(StringComparer.OrdinalIgnoreCase)
                         .OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                ItemSubCategories3.Add(new CraftingCategoryOption(id, FormatCategoryName(id)));
            }
        }

        _selectedShopSubCategory3 = ItemSubCategories3[0];
        OnPropertyChanged(nameof(SelectedShopSubCategory3));
    }

    private string GetQualityName(int qualityLevel) => qualityLevel switch
    {
        1 => _translations.Normal,
        2 => _translations.Good,
        3 => _translations.Outstanding,
        4 => _translations.Excellent,
        5 => _translations.Masterpiece,
        _ => string.Empty
    };

    private static string FormatCategoryName(string id) =>
        CultureInfo.CurrentCulture.TextInfo.ToTitleCase(id.Replace('_', ' ').ToLowerInvariant());

    internal static IReadOnlyList<CraftingIntOption> CreateTierOptions(DashboardTranslations translations) =>
    [
        new(0, string.Empty),
        new(1, "T1"),
        new(2, "T2"),
        new(3, "T3"),
        new(4, "T4"),
        new(5, "T5"),
        new(6, "T6"),
        new(7, "T7"),
        new(8, "T8")
    ];

    internal static IReadOnlyList<CraftingIntOption> CreateLevelOptions(DashboardTranslations translations) =>
    [
        new(-1, string.Empty),
        new(0, ".0"),
        new(1, ".1"),
        new(2, ".2"),
        new(3, ".3"),
        new(4, ".4")
    ];

    private static IReadOnlyList<CraftingIntOption> CreateQualityOptions(DashboardTranslations translations) =>
    [
        new(-1, string.Empty),
        new(1, translations.Normal),
        new(2, translations.Good),
        new(3, translations.Outstanding),
        new(4, translations.Excellent),
        new(5, translations.Masterpiece)
    ];
}

internal sealed class CraftingPanelViewModel : ViewModelBase
{
    private static readonly HashSet<string> ExcludedShopCategories = new(StringComparer.OrdinalIgnoreCase)
    {
        "artefact",
        "artefacts",
        "crafting",
        "farmable",
        "farming",
        "furniture"
    };

    private static readonly IBrush PositiveBrush = new ImmutableSolidColorBrush(Color.Parse("#3EB35D"));
    private static readonly IBrush NegativeBrush = new ImmutableSolidColorBrush(Color.Parse("#E25B5B"));
    private static readonly IBrush NeutralBrush = new ImmutableSolidColorBrush(Color.Parse("#E9EDF1"));
    private static readonly IBrush PriceAgeNormalBrush = new ImmutableSolidColorBrush(Color.Parse("#08997A"));
    private static readonly IBrush PriceAgeFirstBrush = new ImmutableSolidColorBrush(Color.Parse("#F2AA18"));
    private static readonly IBrush PriceAgeSecondBrush = new ImmutableSolidColorBrush(Color.Parse("#E66322"));
    private static readonly IBrush PriceAgeThirdBrush = new ImmutableSolidColorBrush(Color.Parse("#9E212A"));
    private static readonly IBrush PriceAgeNoValueBrush = new ImmutableSolidColorBrush(Color.Parse("#7D8894"));

    private static readonly CraftingMarketLocationOption[] DefaultMarketLocations =
    [
        new("BlackMarket", "Black Market", true),
        new("Caerleon", "Caerleon", false),
        new("Martlock", "Martlock", false),
        new("Thetford", "Thetford", false),
        new("FortSterling", "Fort Sterling", false),
        new("Lymhurst", "Lymhurst", false),
        new("Bridgewatch", "Bridgewatch", false),
        new("Brecilien", "Brecilien", false),
        new("SwampCross", "Swamp Cross", false),
        new("ForestCross", "Forest Cross", false),
        new("SteppeCross", "Steppe Cross", false),
        new("HighlandCross", "Highland Cross", false),
        new("MountainCross", "Mountain Cross", false),
        new("SmugglersNetwork", "Smuggler's Den", false)
    ];

    private readonly DashboardTranslations _translations;
    private readonly CurrentCraftingCalculator _calculator = new();
    private readonly CurrentCraftingRecipeResolver _recipeResolver = new();
    private readonly IImage? _fallbackIcon;
    private readonly Func<ItemCatalogEntry, CancellationToken, Task<IImage?>>? _itemImageResolver;
    private readonly CancellationToken _cancellationToken;
    private readonly Func<string, IReadOnlyList<string>, CancellationToken, Task<IReadOnlyList<ItemWindowMarketPrice>>>? _priceFetcher;
    private readonly Func<DateTime> _utcNowProvider;

    private ItemCatalog _itemCatalog = ItemCatalog.Empty;
    private WorldCatalog _worldCatalog = WorldCatalog.Empty;
    private CraftingModifierCatalog _craftingModifierCatalog = CraftingModifierCatalog.Empty;
    private HideoutPowerLevelCatalog _hideoutPowerLevelCatalog = HideoutPowerLevelCatalog.Empty;
    private IReadOnlyDictionary<string, CurrentCraftingItemMetadata> _craftingMetadata =
        new Dictionary<string, CurrentCraftingItemMetadata>(StringComparer.OrdinalIgnoreCase);
    private CurrentSavedCraftingStore? _savedCraftingStore;

    private int _selectedInnerTabIndex;
    private bool _isBlackMarketTabVisible = true;
    private bool _isLossExplorerTabVisible = true;
    private bool _isLoading;
    private bool _isUpdatingPercentText;
    private int _amountCrafted = 1;

    private string _itemSearchText = string.Empty;
    private bool _isItemSearchPopupOpen;
    private CraftingCategoryOption? _selectedShopCategory;
    private CraftingCategoryOption? _selectedShopSubCategory1;
    private CraftingCategoryOption? _selectedShopSubCategory2;
    private CraftingIntOption _selectedTier;
    private CraftingIntOption _selectedLevel;
    private CraftingItemSearchResultViewModel? _selectedItem;

    private int _craftingRuns = 1;
    private string _craftingRunsText = "1";
    private bool _usesFocus;
    private CraftingDailyBonusOptionViewModel _selectedDailyBonus;
    private CraftingHideoutBonusOptionViewModel _selectedHideoutBonus;
    private string _craftingLocationSearchText = string.Empty;
    private bool _isCraftingLocationPopupOpen;
    private CraftingLocationOptionViewModel? _selectedCraftingLocation;
    private decimal _returnRatePercent;
    private string _returnRatePercentText = "0";
    private CraftingMarketLocationOption _selectedMarketLocation;
    private decimal _stationFee;
    private string _stationFeeText = "0";
    private decimal _salesTaxPercent = 4m;
    private string _salesTaxPercentText = "4";
    private decimal _setupFeePercent = 2.5m;
    private string _setupFeePercentText = "2.5";
    private decimal _otherCosts;
    private string _otherCostsText = "0";
    private decimal _outputUnitPrice;
    private string _outputUnitPriceText = "0";
    private bool _isSellPricePopupOpen;
    private string _notes = string.Empty;
    private string _statusText = string.Empty;
    private CraftingJournalRowViewModel? _journal;
    private CurrentCraftingCalculationResult _calculation = new();
    private SavedCraftingRowViewModel? _selectedSavedCrafting;

    public CraftingPanelViewModel(
        DashboardTranslations translations,
        string? savedCraftingStorePath = null,
        string? blackMarketStorePath = null,
        IImage? fallbackIcon = null,
        Func<string, IReadOnlyList<string>, CancellationToken, Task<IReadOnlyList<ItemWindowMarketPrice>>>? priceFetcher = null,
        Func<DateTime>? utcNowProvider = null,
        string? lossExplorerStorePath = null,
        AlbionServerLocation activeServer = AlbionServerLocation.Unknown,
        ICurrentLossExplorerDataSource? lossExplorerDataSource = null,
        Func<ItemCatalogEntry, CancellationToken, Task<IImage?>>? itemImageResolver = null,
        CancellationToken cancellationToken = default)
    {
        _translations = translations ?? throw new ArgumentNullException(nameof(translations));
        _fallbackIcon = fallbackIcon;
        _itemImageResolver = itemImageResolver;
        _cancellationToken = cancellationToken;
        _priceFetcher = priceFetcher;
        _utcNowProvider = utcNowProvider ?? (() => DateTime.UtcNow);

        if (!string.IsNullOrWhiteSpace(savedCraftingStorePath))
        {
            _savedCraftingStore = new CurrentSavedCraftingStore(savedCraftingStorePath);
        }

        BlackMarket = new BlackMarketPanelViewModel(
            translations,
            blackMarketStorePath,
            fallbackIcon,
            _utcNowProvider,
            itemImageResolver,
            cancellationToken);

        LossExplorer = new LossExplorerPanelViewModel(
            translations,
            activeServer,
            lossExplorerStorePath,
            lossExplorerDataSource,
            fallbackIcon,
            itemImageResolver,
            _utcNowProvider,
            cancellationToken);

        DailyBonusOptions =
        [
            new(translations.NoneLabel, 0m),
            new("10%", 10m),
            new("20%", 20m)
        ];
        _selectedDailyBonus = DailyBonusOptions[0];

        HideoutBonusOptions = [];
        RebuildHideoutBonusOptions();
        _selectedHideoutBonus = HideoutBonusOptions[0];

        MarketLocations = DefaultMarketLocations;
        _selectedMarketLocation = MarketLocations[1]; // Caerleon default (matches WPF)

        ItemTiers = BlackMarketPanelViewModel.CreateTierOptions(translations);
        ItemLevels = BlackMarketPanelViewModel.CreateLevelOptions(translations);
        _selectedTier = ItemTiers[0];
        _selectedLevel = ItemLevels[0];

        NewCommand = new DelegateCommand(NewCrafting);
        SaveCommand = new DelegateCommand(() => _ = SaveCurrentAsync());
        DeleteCommand = new DelegateCommand(() => _ = DeleteSelectedAsync());
        LoadPricesCommand = new DelegateCommand(() => _ = LoadPricesAsync());
        ResetItemFiltersCommand = new DelegateCommand(ResetItemFilters);

        _salesTaxPercentText = FormatPercent(_salesTaxPercent);
        _setupFeePercentText = FormatPercent(_setupFeePercent);
    }

    public DashboardTranslations Translations => _translations;
    public BlackMarketPanelViewModel BlackMarket { get; }
    public LossExplorerPanelViewModel LossExplorer { get; }
    public BlackMarketPanelViewModel? ActiveBlackMarket => _selectedInnerTabIndex == 1 ? BlackMarket : null;
    public LossExplorerPanelViewModel? ActiveLossExplorer => _selectedInnerTabIndex == 2 ? LossExplorer : null;

    public IReadOnlyList<CraftingDailyBonusOptionViewModel> DailyBonusOptions { get; }
    public ObservableCollection<CraftingHideoutBonusOptionViewModel> HideoutBonusOptions { get; }
    public IReadOnlyList<CraftingMarketLocationOption> MarketLocations { get; }
    public IReadOnlyList<CraftingIntOption> ItemTiers { get; }
    public IReadOnlyList<CraftingIntOption> ItemLevels { get; }

    public ObservableCollection<CraftingCategoryOption> ItemShopCategories { get; } = [];
    public ObservableCollection<CraftingCategoryOption> ItemSubCategories1 { get; } = [];
    public ObservableCollection<CraftingCategoryOption> ItemSubCategories2 { get; } = [];
    public ObservableCollection<CraftingItemSearchResultViewModel> ItemSearchResults { get; } = [];
    private IReadOnlyList<CraftingLocationOptionViewModel> _craftingLocations = Array.Empty<CraftingLocationOptionViewModel>();
    public IReadOnlyList<CraftingLocationOptionViewModel> CraftingLocations => _craftingLocations;
    public ObservableCollection<CraftingLocationOptionViewModel> CraftingLocationSuggestions { get; } = [];
    public ObservableCollection<CraftingPriceOptionViewModel> SellPriceOptions { get; } = [];
    public ObservableCollection<CraftingResourceRowViewModel> Resources { get; } = [];
    public ObservableCollection<SavedCraftingRowViewModel> SavedCraftings { get; } = [];

    public ICommand NewCommand { get; }
    public ICommand SaveCommand { get; }
    public ICommand DeleteCommand { get; }
    public ICommand LoadPricesCommand { get; }
    public ICommand ResetItemFiltersCommand { get; }

    public int SelectedInnerTabIndex
    {
        get => _selectedInnerTabIndex;
        set
        {
            if (SetField(ref _selectedInnerTabIndex, value))
            {
                LossExplorer.IsActive = _selectedInnerTabIndex == 2;
                OnPropertyChanged(nameof(ActiveBlackMarket));
                OnPropertyChanged(nameof(ActiveLossExplorer));
            }
        }
    }

    public bool IsBlackMarketTabVisible
    {
        get => _isBlackMarketTabVisible;
        set => SetField(ref _isBlackMarketTabVisible, value);
    }

    public bool IsLossExplorerTabVisible
    {
        get => _isLossExplorerTabVisible;
        set => SetField(ref _isLossExplorerTabVisible, value);
    }

    public string ItemSearchText
    {
        get => _itemSearchText;
        set
        {
            if (SetField(ref _itemSearchText, value ?? string.Empty))
            {
                if (!_isLoading && _selectedItem is not null
                    && !string.Equals(_selectedItem.Name, _itemSearchText, StringComparison.Ordinal))
                {
                    SetSelectedItem(null);
                }

                UpdateItemSearchResults(openPopup: true);
            }
        }
    }

    public bool IsItemSearchPopupOpen
    {
        get => _isItemSearchPopupOpen;
        set => SetField(ref _isItemSearchPopupOpen, value);
    }

    public CraftingCategoryOption? SelectedShopCategory
    {
        get => _selectedShopCategory;
        set
        {
            if (SetField(ref _selectedShopCategory, value))
            {
                RebuildSubCategories1();
                UpdateItemSearchResults(openPopup: false);
            }
        }
    }

    public CraftingCategoryOption? SelectedShopSubCategory1
    {
        get => _selectedShopSubCategory1;
        set
        {
            if (SetField(ref _selectedShopSubCategory1, value))
            {
                RebuildSubCategories2();
                UpdateItemSearchResults(openPopup: false);
            }
        }
    }

    public CraftingCategoryOption? SelectedShopSubCategory2
    {
        get => _selectedShopSubCategory2;
        set
        {
            if (SetField(ref _selectedShopSubCategory2, value))
            {
                UpdateItemSearchResults(openPopup: false);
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
                UpdateItemSearchResults(openPopup: false);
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
                UpdateItemSearchResults(openPopup: false);
            }
        }
    }

    public CraftingItemSearchResultViewModel? SelectedItem => _selectedItem;

    public int CraftingRuns
    {
        get => _craftingRuns;
        set
        {
            var clamped = Math.Max(1, value);
            if (_craftingRuns == clamped)
            {
                return;
            }

            _craftingRuns = clamped;
            _craftingRunsText = clamped.ToString(CultureInfo.InvariantCulture);
            OnPropertyChanged();
            OnPropertyChanged(nameof(CraftingRunsText));
            Recalculate();
        }
    }

    public string CraftingRunsText
    {
        get => _craftingRunsText;
        set
        {
            if (!SetField(ref _craftingRunsText, value ?? string.Empty))
            {
                return;
            }

            if (int.TryParse(_craftingRunsText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                && parsed >= 1)
            {
                _craftingRuns = parsed;
                OnPropertyChanged(nameof(CraftingRuns));
                Recalculate();
            }
        }
    }

    public bool UsesFocus
    {
        get => _usesFocus;
        set
        {
            if (SetField(ref _usesFocus, value))
            {
                ApplySelectedCraftingLocationReturnRate();
            }
        }
    }

    public CraftingDailyBonusOptionViewModel SelectedDailyBonus
    {
        get => _selectedDailyBonus;
        set
        {
            if (SetField(ref _selectedDailyBonus, value ?? DailyBonusOptions[0]))
            {
                ApplySelectedCraftingLocationReturnRate();
            }
        }
    }

    public CraftingHideoutBonusOptionViewModel SelectedHideoutBonus
    {
        get => _selectedHideoutBonus;
        set
        {
            if (SetField(ref _selectedHideoutBonus, value ?? HideoutBonusOptions[0]))
            {
                ApplySelectedCraftingLocationReturnRate();
            }
        }
    }

    public string CraftingLocationSearchText
    {
        get => _craftingLocationSearchText;
        set
        {
            if (SetField(ref _craftingLocationSearchText, value ?? string.Empty))
            {
                UpdateCraftingLocationSuggestions(openPopup: true);
            }
        }
    }

    public bool IsCraftingLocationPopupOpen
    {
        get => _isCraftingLocationPopupOpen;
        set => SetField(ref _isCraftingLocationPopupOpen, value);
    }

    public CraftingLocationOptionViewModel? SelectedCraftingLocation
    {
        get => _selectedCraftingLocation;
        set
        {
            if (SetField(ref _selectedCraftingLocation, value))
            {
                OnPropertyChanged(nameof(SelectedCraftingLocationBonusSummary));
            }
        }
    }

    public decimal EffectiveCraftingBonusPercent =>
        CurrentCraftingRules.ComputeEffectiveCraftingBonusPercent(
            SelectedCraftingLocation?.Result,
            SelectedDailyBonus.BonusPercent,
            SelectedHideoutBonus.ToPowerLevel());

    public string SelectedCraftingLocationBonusSummary
    {
        get
        {
            if (SelectedCraftingLocation is null)
            {
                return string.Empty;
            }

            var expectedRrr = GetSelectedCraftingLocationReturnRate();
            var focusSuffix = UsesFocus
                ? $" | {_translations.Focus} +{CraftingModifierCatalog.FocusProductionBonusPercent:N2}%"
                : string.Empty;
            return $"{_translations.Bonus} {EffectiveCraftingBonusPercent:N2}%{focusSuffix}\n{_translations.ExpectedRrr} {expectedRrr:N2}%";
        }
    }

    public decimal ReturnRatePercent
    {
        get => _returnRatePercent;
        set
        {
            var clamped = Math.Clamp(value, 0m, 100m);
            if (_returnRatePercent == clamped)
            {
                return;
            }

            _returnRatePercent = clamped;
            if (!_isUpdatingPercentText)
            {
                _isUpdatingPercentText = true;
                _returnRatePercentText = FormatPercent(clamped);
                OnPropertyChanged(nameof(ReturnRatePercentText));
                _isUpdatingPercentText = false;
            }

            OnPropertyChanged();
            Recalculate();
        }
    }

    public string ReturnRatePercentText
    {
        get => _returnRatePercentText;
        set
        {
            if (!SetField(ref _returnRatePercentText, value ?? string.Empty)
                || _isUpdatingPercentText
                || IsPendingDecimal(_returnRatePercentText))
            {
                return;
            }

            if (TryParseNonNegativeDecimal(_returnRatePercentText, out var parsed))
            {
                _isUpdatingPercentText = true;
                ReturnRatePercent = parsed;
                _isUpdatingPercentText = false;
            }
        }
    }

    public CraftingMarketLocationOption SelectedMarketLocation
    {
        get => _selectedMarketLocation;
        set => SetField(ref _selectedMarketLocation, value ?? MarketLocations[1]);
    }

    public decimal StationFee
    {
        get => _stationFee;
        set
        {
            var clamped = Math.Max(0m, value);
            if (_stationFee == clamped)
            {
                return;
            }

            _stationFee = clamped;
            _stationFeeText = FormatPercent(clamped);
            OnPropertyChanged();
            OnPropertyChanged(nameof(StationFeeText));
            Recalculate();
        }
    }

    public string StationFeeText
    {
        get => _stationFeeText;
        set
        {
            if (!SetField(ref _stationFeeText, value ?? string.Empty) || IsPendingDecimal(_stationFeeText))
            {
                return;
            }

            if (TryParseNonNegativeDecimal(_stationFeeText, out var parsed))
            {
                _stationFee = parsed;
                OnPropertyChanged(nameof(StationFee));
                Recalculate();
            }
        }
    }

    public decimal SalesTaxPercent
    {
        get => _salesTaxPercent;
        set
        {
            var clamped = Math.Clamp(value, 0m, 100m);
            if (_salesTaxPercent == clamped)
            {
                return;
            }

            _salesTaxPercent = clamped;
            if (!_isUpdatingPercentText)
            {
                _isUpdatingPercentText = true;
                _salesTaxPercentText = FormatPercent(clamped);
                OnPropertyChanged(nameof(SalesTaxPercentText));
                _isUpdatingPercentText = false;
            }

            OnPropertyChanged();
            Recalculate();
        }
    }

    public string SalesTaxPercentText
    {
        get => _salesTaxPercentText;
        set
        {
            if (!SetField(ref _salesTaxPercentText, value ?? string.Empty)
                || _isUpdatingPercentText
                || IsPendingDecimal(_salesTaxPercentText))
            {
                return;
            }

            if (TryParseNonNegativeDecimal(_salesTaxPercentText, out var parsed))
            {
                _isUpdatingPercentText = true;
                SalesTaxPercent = parsed;
                _isUpdatingPercentText = false;
            }
        }
    }

    public decimal SetupFeePercent
    {
        get => _setupFeePercent;
        set
        {
            var clamped = Math.Clamp(value, 0m, 100m);
            if (_setupFeePercent == clamped)
            {
                return;
            }

            _setupFeePercent = clamped;
            if (!_isUpdatingPercentText)
            {
                _isUpdatingPercentText = true;
                _setupFeePercentText = FormatPercent(clamped);
                OnPropertyChanged(nameof(SetupFeePercentText));
                _isUpdatingPercentText = false;
            }

            OnPropertyChanged();
            Recalculate();
        }
    }

    public string SetupFeePercentText
    {
        get => _setupFeePercentText;
        set
        {
            if (!SetField(ref _setupFeePercentText, value ?? string.Empty)
                || _isUpdatingPercentText
                || IsPendingDecimal(_setupFeePercentText))
            {
                return;
            }

            if (TryParseNonNegativeDecimal(_setupFeePercentText, out var parsed))
            {
                _isUpdatingPercentText = true;
                SetupFeePercent = parsed;
                _isUpdatingPercentText = false;
            }
        }
    }

    public decimal OtherCosts
    {
        get => _otherCosts;
        set
        {
            var clamped = Math.Max(0m, value);
            if (_otherCosts == clamped)
            {
                return;
            }

            _otherCosts = clamped;
            _otherCostsText = FormatPercent(clamped);
            OnPropertyChanged();
            OnPropertyChanged(nameof(OtherCostsText));
            Recalculate();
        }
    }

    public string OtherCostsText
    {
        get => _otherCostsText;
        set
        {
            if (!SetField(ref _otherCostsText, value ?? string.Empty) || IsPendingDecimal(_otherCostsText))
            {
                return;
            }

            if (TryParseNonNegativeDecimal(_otherCostsText, out var parsed))
            {
                _otherCosts = parsed;
                OnPropertyChanged(nameof(OtherCosts));
                Recalculate();
            }
        }
    }

    public decimal OutputUnitPrice
    {
        get => _outputUnitPrice;
        set
        {
            var clamped = Math.Max(0m, value);
            if (_outputUnitPrice == clamped)
            {
                return;
            }

            _outputUnitPrice = clamped;
            _outputUnitPriceText = FormatPercent(clamped);
            OnPropertyChanged();
            OnPropertyChanged(nameof(OutputUnitPriceText));
            Recalculate();
        }
    }

    public string OutputUnitPriceText
    {
        get => _outputUnitPriceText;
        set
        {
            if (!SetField(ref _outputUnitPriceText, value ?? string.Empty) || IsPendingDecimal(_outputUnitPriceText))
            {
                return;
            }

            if (TryParseNonNegativeDecimal(_outputUnitPriceText, out var parsed))
            {
                _outputUnitPrice = parsed;
                OnPropertyChanged(nameof(OutputUnitPrice));
                Recalculate();
            }
        }
    }

    public bool IsSellPricePopupOpen
    {
        get => _isSellPricePopupOpen;
        set => SetField(ref _isSellPricePopupOpen, value);
    }

    public string Notes
    {
        get => _notes;
        set
        {
            if (SetField(ref _notes, value ?? string.Empty))
            {
                if (!_isLoading && SelectedSavedCrafting is not null
                    && string.Equals(SelectedSavedCrafting.ItemUniqueName, _selectedItem?.UniqueName, StringComparison.Ordinal))
                {
                    SelectedSavedCrafting.Notes = _notes;
                }
            }
        }
    }

    public string StatusText
    {
        get => _statusText;
        private set => SetField(ref _statusText, value);
    }

    public CraftingJournalRowViewModel? Journal
    {
        get => _journal;
        private set
        {
            if (_journal is not null)
            {
                _journal.ValuesChanged = null;
            }

            _journal = value;
            if (_journal is not null)
            {
                _journal.ValuesChanged = Recalculate;
            }

            OnPropertyChanged();
            OnPropertyChanged(nameof(HasJournal));
            Recalculate();
        }
    }

    public bool HasJournal => _journal is not null;

    public CurrentCraftingCalculationResult Calculation
    {
        get => _calculation;
        private set
        {
            _calculation = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(OutputQuantityText));
            OnPropertyChanged(nameof(TotalCostsText));
            OnPropertyChanged(nameof(SalesRevenueNetText));
            OnPropertyChanged(nameof(ProfitText));
            OnPropertyChanged(nameof(ProfitPerItemText));
            OnPropertyChanged(nameof(RoiPercentText));
            OnPropertyChanged(nameof(BreakEvenPriceText));
            OnPropertyChanged(nameof(GrossMaterialCostsText));
            OnPropertyChanged(nameof(NetMaterialCostsText));
            OnPropertyChanged(nameof(NonReturnableMaterialCostsText));
            OnPropertyChanged(nameof(StationFeeResultText));
            OnPropertyChanged(nameof(OtherCostsResultText));
            OnPropertyChanged(nameof(JournalCostsText));
            OnPropertyChanged(nameof(JournalRevenueText));
            OnPropertyChanged(nameof(SalesRevenueGrossText));
            OnPropertyChanged(nameof(SalesTaxResultText));
            OnPropertyChanged(nameof(SetupFeeResultText));
            OnPropertyChanged(nameof(WeightBeforeText));
            OnPropertyChanged(nameof(WeightAfterText));
            OnPropertyChanged(nameof(ProfitBrush));
            OnPropertyChanged(nameof(ProfitPerItemBrush));
            OnPropertyChanged(nameof(RoiBrush));
        }
    }

    public string OutputQuantityText => Calculation.OutputQuantity.ToString("N0", CultureInfo.CurrentCulture);
    public string TotalCostsText => Calculation.TotalCosts.ToString("N0", CultureInfo.CurrentCulture);
    public string SalesRevenueNetText => Calculation.SalesRevenueNet.ToString("N0", CultureInfo.CurrentCulture);
    public string ProfitText => Calculation.Profit.ToString("N0", CultureInfo.CurrentCulture);
    public string ProfitPerItemText => Calculation.ProfitPerItem.ToString("N0", CultureInfo.CurrentCulture);
    public string RoiPercentText => $"{Calculation.RoiPercent:N2}%";
    public string BreakEvenPriceText => Calculation.BreakEvenPrice.ToString("N0", CultureInfo.CurrentCulture);
    public string GrossMaterialCostsText => Calculation.GrossMaterialCosts.ToString("N0", CultureInfo.CurrentCulture);
    public string NetMaterialCostsText => Calculation.NetMaterialCosts.ToString("N0", CultureInfo.CurrentCulture);
    public string NonReturnableMaterialCostsText => Calculation.NonReturnableMaterialCosts.ToString("N0", CultureInfo.CurrentCulture);
    public string StationFeeResultText => Calculation.StationFee.ToString("N0", CultureInfo.CurrentCulture);
    public string OtherCostsResultText => Calculation.OtherCosts.ToString("N0", CultureInfo.CurrentCulture);
    public string JournalCostsText => Calculation.JournalCosts.ToString("N0", CultureInfo.CurrentCulture);
    public string JournalRevenueText => Calculation.JournalRevenue.ToString("N0", CultureInfo.CurrentCulture);
    public string SalesRevenueGrossText => Calculation.SalesRevenueGross.ToString("N0", CultureInfo.CurrentCulture);
    public string SalesTaxResultText => Calculation.SalesTax.ToString("N0", CultureInfo.CurrentCulture);
    public string SetupFeeResultText => Calculation.SetupFee.ToString("N0", CultureInfo.CurrentCulture);
    public string WeightBeforeText => Calculation.WeightBeforeCrafting.ToString("N2", CultureInfo.CurrentCulture);
    public string WeightAfterText => Calculation.WeightAfterCrafting.ToString("N2", CultureInfo.CurrentCulture);

    public IBrush ProfitBrush =>
        Calculation.IsProfitPositive ? PositiveBrush : Calculation.IsProfitNegative ? NegativeBrush : NeutralBrush;
    public IBrush ProfitPerItemBrush =>
        Calculation.IsProfitPerItemPositive ? PositiveBrush : Calculation.IsProfitPerItemNegative ? NegativeBrush : NeutralBrush;
    public IBrush RoiBrush =>
        Calculation.IsRoiPositive ? PositiveBrush : Calculation.IsRoiNegative ? NegativeBrush : NeutralBrush;

    public SavedCraftingRowViewModel? SelectedSavedCrafting
    {
        get => _selectedSavedCrafting;
        set => SetField(ref _selectedSavedCrafting, value);
    }

    public void SetGameData(
        ItemCatalog itemCatalog,
        WorldCatalog worldCatalog,
        CraftingModifierCatalog craftingModifierCatalog,
        HideoutPowerLevelCatalog hideoutPowerLevelCatalog,
        IReadOnlyDictionary<string, CurrentCraftingItemMetadata>? craftingMetadata = null)
    {
        _itemCatalog = itemCatalog ?? ItemCatalog.Empty;
        _worldCatalog = worldCatalog ?? WorldCatalog.Empty;
        _craftingModifierCatalog = craftingModifierCatalog ?? CraftingModifierCatalog.Empty;
        _hideoutPowerLevelCatalog = hideoutPowerLevelCatalog ?? HideoutPowerLevelCatalog.Empty;
        if (craftingMetadata is not null)
        {
            _craftingMetadata = craftingMetadata;
        }

        RebuildHideoutBonusOptions();
        RebuildItemCategories();
        RefreshCraftingLocations(_selectedItem?.Metadata, SelectedCraftingLocation?.ClusterId);
        BlackMarket.SetItemCatalog(_itemCatalog);
        LossExplorer.IsActive = _selectedInnerTabIndex == 2;
        LossExplorer.SetItemCatalog(_itemCatalog);
    }

    public void SetCraftingMetadata(
        IReadOnlyDictionary<string, CurrentCraftingItemMetadata> craftingMetadata)
    {
        _craftingMetadata = craftingMetadata ?? new Dictionary<string, CurrentCraftingItemMetadata>(StringComparer.OrdinalIgnoreCase);
        RebuildItemCategories();
        if (IsItemSearchPopupOpen
            || !string.IsNullOrWhiteSpace(_itemSearchText)
            || ItemSearchResults.Count > 0)
        {
            UpdateItemSearchResults(openPopup: IsItemSearchPopupOpen);
        }
    }

    public void ReleaseCatalogForMemory()
    {
        _itemCatalog = ItemCatalog.Empty;
        _craftingMetadata = new Dictionary<string, CurrentCraftingItemMetadata>(StringComparer.OrdinalIgnoreCase);
        ItemSearchResults.Clear();
        BlackMarket.ReleaseRowsForMemory();
        LossExplorer.ReleaseCatalogForMemory();
    }

    public void SetBlackMarketCaptureCatalog(ItemCatalog itemCatalog)
    {
        BlackMarket.SetItemCatalog(itemCatalog);
    }

    public void SwitchStores(
        string? savedCraftingStorePath,
        string? blackMarketStorePath,
        AlbionServerLocation activeServer = AlbionServerLocation.Unknown,
        string? lossExplorerStorePath = null)
    {
        _savedCraftingStore = string.IsNullOrWhiteSpace(savedCraftingStorePath)
            ? null
            : new CurrentSavedCraftingStore(savedCraftingStorePath);
        BlackMarket.SwitchStore(blackMarketStorePath);
        LossExplorer.SwitchServer(activeServer, lossExplorerStorePath);
    }

    public async Task LoadFromStoreAsync(CancellationToken cancellationToken = default)
    {
        if (_savedCraftingStore is not null)
        {
            var loaded = await _savedCraftingStore.LoadAsync(cancellationToken).ConfigureAwait(false);
            var ordered = loaded.OrderByDescending(x => x.LastChangedUtc).ToArray();
            void ApplySaved()
            {
                SavedCraftings.Clear();
                foreach (var dto in ordered)
                {
                    SavedCraftings.Add(CreateSavedCraftingRow(dto));
                }

                Volatile.Write(ref _savedCraftingsSnapshot, ordered);
            }

            if (Dispatcher.UIThread.CheckAccess())
            {
                ApplySaved();
            }
            else
            {
                await Dispatcher.UIThread.InvokeAsync(ApplySaved);
            }
        }

        await BlackMarket.LoadFromStoreAsync(cancellationToken).ConfigureAwait(false);
        await LossExplorer.LoadFromStoreAsync(cancellationToken).ConfigureAwait(false);
    }

    private CurrentSavedCraftingDto[] _savedCraftingsSnapshot = [];

    public async Task SaveToStoreAsync(CancellationToken cancellationToken = default)
    {
        if (_savedCraftingStore is not null)
        {
            var snapshot = Volatile.Read(ref _savedCraftingsSnapshot);
            await _savedCraftingStore.SaveAsync(
                    snapshot,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        await BlackMarket.SaveToStoreAsync(cancellationToken).ConfigureAwait(false);
    }

    public CurrentBlackMarketCaptureReplayResult ApplyCaptureSnapshot(TrackingPacketSnapshot? snapshot)
    {
        return BlackMarket.ApplyCaptureSnapshot(snapshot);
    }

    public void OpenItemSearch()
    {
        UpdateItemSearchResults(openPopup: true);
    }

    public void CloseItemSearch()
    {
        IsItemSearchPopupOpen = false;
    }

    public void SelectItemSearchResult(CraftingItemSearchResultViewModel? result)
    {
        if (result is null)
        {
            return;
        }

        _itemSearchText = result.Name;
        OnPropertyChanged(nameof(ItemSearchText));
        IsItemSearchPopupOpen = false;
        SetSelectedItem(result);
    }

    public void OpenCraftingLocationSearch()
    {
        UpdateCraftingLocationSuggestions(openPopup: true);
    }

    public void SelectCraftingLocation(CraftingLocationOptionViewModel? location)
    {
        if (location is null)
        {
            return;
        }

        SelectedCraftingLocation = location;
        _craftingLocationSearchText = location.DisplayName;
        OnPropertyChanged(nameof(CraftingLocationSearchText));
        IsCraftingLocationPopupOpen = false;
        ApplySelectedCraftingLocationReturnRate();
    }

    public void SelectSellPriceOption(CraftingPriceOptionViewModel? option)
    {
        if (option is null)
        {
            return;
        }

        OutputUnitPrice = option.Price;
        IsSellPricePopupOpen = false;
    }

    public void SelectResourcePriceOption(CraftingResourceRowViewModel? resource, CraftingPriceOptionViewModel? option)
    {
        if (resource is null || option is null)
        {
            return;
        }

        resource.UnitPrice = option.Price;
        resource.IsPricePopupOpen = false;
    }

    public void SelectJournalEmptyPriceOption(CraftingPriceOptionViewModel? option)
    {
        if (Journal is null || option is null)
        {
            return;
        }

        Journal.EmptyJournalPrice = option.Price;
        Journal.IsEmptyJournalPricePopupOpen = false;
    }

    public void SelectJournalFullPriceOption(CraftingPriceOptionViewModel? option)
    {
        if (Journal is null || option is null)
        {
            return;
        }

        Journal.FullJournalPrice = option.Price;
        Journal.IsFullJournalPricePopupOpen = false;
    }

    public void CloseAllPopups()
    {
        IsItemSearchPopupOpen = false;
        IsCraftingLocationPopupOpen = false;
        IsSellPricePopupOpen = false;
        foreach (var resource in Resources)
        {
            resource.IsPricePopupOpen = false;
        }

        if (Journal is not null)
        {
            Journal.IsEmptyJournalPricePopupOpen = false;
            Journal.IsFullJournalPricePopupOpen = false;
        }
    }

    public void ResetItemFilters()
    {
        _itemSearchText = string.Empty;
        _selectedShopCategory = ItemShopCategories.FirstOrDefault();
        _selectedShopSubCategory1 = null;
        _selectedShopSubCategory2 = null;
        _selectedTier = ItemTiers[0];
        _selectedLevel = ItemLevels[0];
        RebuildSubCategories1();
        OnPropertyChanged(nameof(ItemSearchText));
        OnPropertyChanged(nameof(SelectedShopCategory));
        OnPropertyChanged(nameof(SelectedShopSubCategory1));
        OnPropertyChanged(nameof(SelectedShopSubCategory2));
        OnPropertyChanged(nameof(SelectedTier));
        OnPropertyChanged(nameof(SelectedLevel));
        UpdateItemSearchResults(openPopup: false);
    }

    public void LoadSavedCrafting(SavedCraftingRowViewModel? row)
    {
        if (row is null)
        {
            return;
        }

        var dto = row.Dto;
        _isLoading = true;
        try
        {
            SelectedSavedCrafting = row;
            _itemCatalog.TryGet(dto.ItemUniqueName, out var catalogEntry);
            _craftingMetadata.TryGetValue(dto.ItemUniqueName, out var metadata);
            var displayName = ResolveItemDisplayName(dto.ItemUniqueName);
            _selectedItem = new CraftingItemSearchResultViewModel(
                dto.ItemUniqueName,
                displayName,
                _fallbackIcon,
                catalogEntry,
                metadata);
            HydrateItemIcon(dto.ItemUniqueName, img => _selectedItem.Icon = img);
            OnPropertyChanged(nameof(SelectedItem));

            _itemSearchText = displayName;
            OnPropertyChanged(nameof(ItemSearchText));
            IsItemSearchPopupOpen = false;

            _craftingRuns = Math.Max(1, dto.CraftingRuns);
            _craftingRunsText = _craftingRuns.ToString(CultureInfo.InvariantCulture);
            OnPropertyChanged(nameof(CraftingRuns));
            OnPropertyChanged(nameof(CraftingRunsText));

            _amountCrafted = Math.Max(1, dto.AmountCrafted);
            _usesFocus = dto.UsesFocus;
            OnPropertyChanged(nameof(UsesFocus));

            _selectedDailyBonus = DailyBonusOptions.FirstOrDefault(x => x.BonusPercent == dto.DailyBonusPercent)
                                  ?? DailyBonusOptions[0];
            OnPropertyChanged(nameof(SelectedDailyBonus));

            _selectedHideoutBonus = HideoutBonusOptions.FirstOrDefault(x => x.Level == dto.HideoutBonusLevel)
                                    ?? HideoutBonusOptions[0];
            OnPropertyChanged(nameof(SelectedHideoutBonus));

            RefreshCraftingLocations(metadata, dto.CraftingLocationId);

            _returnRatePercent = Math.Clamp(dto.ReturnRatePercent, 0m, 100m);
            _returnRatePercentText = FormatPercent(_returnRatePercent);
            OnPropertyChanged(nameof(ReturnRatePercent));
            OnPropertyChanged(nameof(ReturnRatePercentText));

            _selectedMarketLocation = MarketLocations.FirstOrDefault(x =>
                string.Equals(x.ParameterName, dto.CraftingContext, StringComparison.OrdinalIgnoreCase))
                ?? MarketLocations[1];
            OnPropertyChanged(nameof(SelectedMarketLocation));

            _stationFee = Math.Max(0m, dto.StationFee);
            _stationFeeText = FormatPercent(_stationFee);
            OnPropertyChanged(nameof(StationFee));
            OnPropertyChanged(nameof(StationFeeText));

            _salesTaxPercent = Math.Clamp(dto.SalesTaxPercent, 0m, 100m);
            _salesTaxPercentText = FormatPercent(_salesTaxPercent);
            OnPropertyChanged(nameof(SalesTaxPercent));
            OnPropertyChanged(nameof(SalesTaxPercentText));

            _setupFeePercent = Math.Clamp(dto.SetupFeePercent, 0m, 100m);
            _setupFeePercentText = FormatPercent(_setupFeePercent);
            OnPropertyChanged(nameof(SetupFeePercent));
            OnPropertyChanged(nameof(SetupFeePercentText));

            _otherCosts = Math.Max(0m, dto.OtherCosts);
            _otherCostsText = FormatPercent(_otherCosts);
            OnPropertyChanged(nameof(OtherCosts));
            OnPropertyChanged(nameof(OtherCostsText));

            _outputUnitPrice = Math.Max(0m, dto.OutputUnitPrice);
            _outputUnitPriceText = FormatPercent(_outputUnitPrice);
            OnPropertyChanged(nameof(OutputUnitPrice));
            OnPropertyChanged(nameof(OutputUnitPriceText));

            _notes = dto.Notes ?? string.Empty;
            OnPropertyChanged(nameof(Notes));

            Resources.Clear();
            foreach (var r in dto.Resources ?? [])
            {
                var resourceRow = new CraftingResourceRowViewModel
                {
                    UniqueName = r.UniqueName,
                    DisplayName = ResolveItemDisplayName(r.UniqueName),
                    ResourceKind = r.ResourceKind,
                    ResourceKindText = FormatResourceKind(r.ResourceKind),
                    QuantityPerRun = r.QuantityPerRun,
                    UnitWeight = r.UnitWeight,
                    IsReturnable = r.IsReturnable,
                    MaxReturnQuantityPerRun = r.MaxReturnQuantityPerRun,
                    Icon = _fallbackIcon
                };
                resourceRow.UnitPrice = r.UnitPrice;
                resourceRow.ValuesChanged = Recalculate;
                HydrateItemIcon(r.UniqueName, img => resourceRow.Icon = img);
                Resources.Add(resourceRow);
            }

            if (dto.Journal is not null)
            {
                var journalRow = new CraftingJournalRowViewModel
                {
                    EmptyJournalUniqueName = dto.Journal.EmptyJournalUniqueName,
                    FullJournalUniqueName = dto.Journal.FullJournalUniqueName,
                    DisplayName = ResolveItemDisplayName(dto.Journal.EmptyJournalUniqueName),
                    FamePerRun = dto.Journal.FamePerRun,
                    MaxFamePerJournal = dto.Journal.MaxFamePerJournal,
                    UnitWeight = dto.Journal.UnitWeight,
                    Icon = _fallbackIcon
                };
                journalRow.EmptyJournalPrice = dto.Journal.EmptyJournalPrice;
                journalRow.FullJournalPrice = dto.Journal.FullJournalPrice;
                HydrateItemIcon(dto.Journal.EmptyJournalUniqueName, img => journalRow.Icon = img);
                Journal = journalRow;
            }
            else
            {
                Journal = null;
            }
        }
        finally
        {
            _isLoading = false;
        }

        Recalculate();
        StatusText = _translations.CraftingLoaded;
    }

    public async Task SaveCurrentAsync(CancellationToken cancellationToken = default)
    {
        if (_selectedItem is null || string.IsNullOrWhiteSpace(_itemSearchText))
        {
            StatusText = _translations.CraftingSelectItemBeforeSaving;
            return;
        }

        var id = SelectedSavedCrafting is not null
                 && string.Equals(SelectedSavedCrafting.ItemUniqueName, _selectedItem.UniqueName, StringComparison.Ordinal)
            ? SelectedSavedCrafting.Id
            : Guid.NewGuid();

        var dto = new CurrentSavedCraftingDto
        {
            Id = id,
            ItemUniqueName = _selectedItem.UniqueName,
            CraftingRuns = Math.Max(1, Calculation.CraftingRuns),
            AmountCrafted = Math.Max(1, _amountCrafted),
            UsesFocus = UsesFocus,
            ReturnRatePercent = ReturnRatePercent,
            DailyBonusPercent = SelectedDailyBonus.BonusPercent,
            HideoutBonusLevel = SelectedHideoutBonus.Level,
            HideoutGeneralistBonusPercent = SelectedHideoutBonus.GeneralistBonusPercent,
            HideoutSpecialistBonusPercent = SelectedHideoutBonus.SpecialistBonusPercent,
            CraftingLocationId = SelectedCraftingLocation?.ClusterId ?? string.Empty,
            CraftingLocationName = SelectedCraftingLocation?.DisplayName ?? string.Empty,
            CraftingContext = SelectedMarketLocation.ParameterName,
            StationFee = StationFee,
            SalesTaxPercent = SalesTaxPercent,
            SetupFeePercent = SetupFeePercent,
            OtherCosts = OtherCosts,
            OutputUnitPrice = OutputUnitPrice,
            Notes = Notes,
            Resources = Resources.Select(r => new CurrentSavedCraftingResourceDto
            {
                UniqueName = r.UniqueName,
                QuantityPerRun = r.QuantityPerRun,
                UnitWeight = r.UnitWeight,
                IsReturnable = r.IsReturnable,
                MaxReturnQuantityPerRun = r.MaxReturnQuantityPerRun,
                ResourceKind = r.ResourceKind,
                UnitPrice = r.UnitPrice,
                GrossQuantity = r.GrossQuantity,
                ExpectedReturnQuantity = r.ExpectedReturnQuantity,
                NetQuantity = r.NetQuantity,
                GrossCost = r.GrossCost,
                NetCost = r.NetCost
            }).ToList(),
            Journal = Journal is null
                ? null
                : new CurrentSavedCraftingJournalDto
                {
                    EmptyJournalUniqueName = Journal.EmptyJournalUniqueName,
                    FullJournalUniqueName = Journal.FullJournalUniqueName,
                    FamePerRun = Journal.FamePerRun,
                    MaxFamePerJournal = Journal.MaxFamePerJournal,
                    UnitWeight = Journal.UnitWeight,
                    EmptyJournalPrice = Journal.EmptyJournalPrice,
                    FullJournalPrice = Journal.FullJournalPrice,
                    RequiredEmptyJournals = Journal.RequiredEmptyJournals,
                    ExpectedFullJournals = Journal.ExpectedFullJournals,
                    PartialJournalPercent = Journal.PartialJournalPercent,
                    TotalEmptyJournalCosts = Journal.TotalEmptyJournalCosts,
                    TotalFullJournalRevenue = Journal.TotalFullJournalRevenue
                },
            LastChangedUtc = _utcNowProvider(),
            NetMaterialCosts = Calculation.NetMaterialCosts,
            TotalCosts = Calculation.TotalCosts,
            Profit = Calculation.Profit,
            ProfitPerItem = Calculation.ProfitPerItem,
            RoiPercent = Calculation.RoiPercent,
            BreakEvenPrice = Calculation.BreakEvenPrice
        };

        var row = CreateSavedCraftingRow(dto);
        var existingIndex = -1;
        for (var i = 0; i < SavedCraftings.Count; i++)
        {
            if (SavedCraftings[i].Id == id)
            {
                existingIndex = i;
                break;
            }
        }

        if (existingIndex >= 0)
        {
            SavedCraftings[existingIndex] = row;
        }
        else
        {
            SavedCraftings.Insert(0, row);
        }

        SelectedSavedCrafting = row;
        var updatedSnapshot = SavedCraftings.Select(x => x.Dto).ToArray();
        Volatile.Write(ref _savedCraftingsSnapshot, updatedSnapshot);
        if (_savedCraftingStore is not null)
        {
            await _savedCraftingStore.SaveAsync(
                    updatedSnapshot,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        SetStatusTextOnUi(_translations.CraftingSaved);
    }

    public async Task DeleteSelectedAsync(CancellationToken cancellationToken = default)
    {
        if (SelectedSavedCrafting is null)
        {
            return;
        }

        SavedCraftings.Remove(SelectedSavedCrafting);
        SelectedSavedCrafting = null;
        var updatedSnapshot = SavedCraftings.Select(x => x.Dto).ToArray();
        Volatile.Write(ref _savedCraftingsSnapshot, updatedSnapshot);
        if (_savedCraftingStore is not null)
        {
            await _savedCraftingStore.SaveAsync(
                    updatedSnapshot,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        SetStatusTextOnUi(_translations.CraftingDeleted);
    }

    public async Task LoadPricesAsync(CancellationToken cancellationToken = default)
    {
        if (_selectedItem is null)
        {
            StatusText = _translations.CraftingSelectItemBeforeLoadingPrices;
            return;
        }

        if (_priceFetcher is null)
        {
            StatusText = _translations.CraftingMarketPricesCouldNotBeLoaded;
            return;
        }

        try
        {
            var locationNames = MarketLocations.Select(x => x.ParameterName).ToArray();
            var outputPrices = await _priceFetcher(_selectedItem.UniqueName, locationNames, cancellationToken)
                .ConfigureAwait(false);
            var resourceSnapshot = Resources.ToArray();
            var resourcePriceList = new List<(CraftingResourceRowViewModel Row, IReadOnlyList<ItemWindowMarketPrice> Prices)>(resourceSnapshot.Length);
            foreach (var resource in resourceSnapshot)
            {
                var resourcePrices = await _priceFetcher(resource.UniqueName, locationNames, cancellationToken)
                    .ConfigureAwait(false);
                resourcePriceList.Add((resource, resourcePrices));
            }

            var journal = Journal;
            IReadOnlyList<ItemWindowMarketPrice>? emptyPrices = null;
            IReadOnlyList<ItemWindowMarketPrice>? fullPrices = null;
            if (journal is not null)
            {
                emptyPrices = await _priceFetcher(journal.EmptyJournalUniqueName, locationNames, cancellationToken)
                    .ConfigureAwait(false);
                fullPrices = await _priceFetcher(journal.FullJournalUniqueName, locationNames, cancellationToken)
                    .ConfigureAwait(false);
            }

            void ApplyPrices()
            {
                PopulatePriceOptions(SellPriceOptions, outputPrices, CurrentCraftingPricePreference.HigherIsBetter);
                OutputUnitPrice = ResolveLocationPrice(outputPrices, SelectedMarketLocation);

                foreach (var (resource, resourcePrices) in resourcePriceList)
                {
                    PopulatePriceOptions(resource.PriceOptions, resourcePrices, CurrentCraftingPricePreference.LowerIsBetter);
                    resource.UnitPrice = ResolveLocationPrice(resourcePrices, SelectedMarketLocation, forceSellMin: true);
                }

                if (journal is not null && emptyPrices is not null && fullPrices is not null)
                {
                    PopulatePriceOptions(journal.EmptyJournalPriceOptions, emptyPrices, CurrentCraftingPricePreference.LowerIsBetter);
                    journal.EmptyJournalPrice = ResolveLocationPrice(emptyPrices, SelectedMarketLocation, forceSellMin: true);

                    PopulatePriceOptions(journal.FullJournalPriceOptions, fullPrices, CurrentCraftingPricePreference.HigherIsBetter);
                    journal.FullJournalPrice = ResolveLocationPrice(fullPrices, SelectedMarketLocation, forceSellMin: true);
                }

                StatusText = _translations.CraftingMarketPricesLoaded;
            }

            if (Dispatcher.UIThread.CheckAccess())
            {
                ApplyPrices();
            }
            else
            {
                await Dispatcher.UIThread.InvokeAsync(ApplyPrices);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception)
        {
            SetStatusTextOnUi(_translations.CraftingMarketPricesCouldNotBeLoaded);
        }
    }

    private void SetStatusTextOnUi(string text)
    {
        if (Avalonia.Application.Current is null || Dispatcher.UIThread.CheckAccess())
        {
            StatusText = text;
        }
        else
        {
            Dispatcher.UIThread.Post(() => StatusText = text);
        }
    }

    public void NewCrafting()
    {
        _isLoading = true;
        try
        {
            SelectedSavedCrafting = null;
            _selectedItem = null;
            OnPropertyChanged(nameof(SelectedItem));
            _itemSearchText = string.Empty;
            OnPropertyChanged(nameof(ItemSearchText));
            IsItemSearchPopupOpen = false;
            ItemSearchResults.Clear();
            SellPriceOptions.Clear();
            IsSellPricePopupOpen = false;
            _craftingLocationSearchText = string.Empty;
            OnPropertyChanged(nameof(CraftingLocationSearchText));
            IsCraftingLocationPopupOpen = false;
            _craftingLocations = Array.Empty<CraftingLocationOptionViewModel>();
            OnPropertyChanged(nameof(CraftingLocations));
            CraftingLocationSuggestions.Clear();
            SelectedCraftingLocation = null;
            Resources.Clear();
            Journal = null;
            _craftingRuns = 1;
            _craftingRunsText = "1";
            OnPropertyChanged(nameof(CraftingRuns));
            OnPropertyChanged(nameof(CraftingRunsText));
            _usesFocus = false;
            OnPropertyChanged(nameof(UsesFocus));
            _selectedDailyBonus = DailyBonusOptions[0];
            OnPropertyChanged(nameof(SelectedDailyBonus));
            _selectedHideoutBonus = HideoutBonusOptions[0];
            OnPropertyChanged(nameof(SelectedHideoutBonus));
            _returnRatePercent = 0m;
            _returnRatePercentText = "0";
            OnPropertyChanged(nameof(ReturnRatePercent));
            OnPropertyChanged(nameof(ReturnRatePercentText));
            _stationFee = 0m;
            _stationFeeText = "0";
            OnPropertyChanged(nameof(StationFee));
            OnPropertyChanged(nameof(StationFeeText));
            _salesTaxPercent = 4m;
            _salesTaxPercentText = FormatPercent(4m);
            OnPropertyChanged(nameof(SalesTaxPercent));
            OnPropertyChanged(nameof(SalesTaxPercentText));
            _setupFeePercent = 2.5m;
            _setupFeePercentText = FormatPercent(2.5m);
            OnPropertyChanged(nameof(SetupFeePercent));
            OnPropertyChanged(nameof(SetupFeePercentText));
            _otherCosts = 0m;
            _otherCostsText = "0";
            OnPropertyChanged(nameof(OtherCosts));
            OnPropertyChanged(nameof(OtherCostsText));
            _outputUnitPrice = 0m;
            _outputUnitPriceText = "0";
            OnPropertyChanged(nameof(OutputUnitPrice));
            OnPropertyChanged(nameof(OutputUnitPriceText));
            _notes = string.Empty;
            OnPropertyChanged(nameof(Notes));
            _amountCrafted = 1;
            Calculation = new CurrentCraftingCalculationResult();
        }
        finally
        {
            _isLoading = false;
        }

        StatusText = _translations.CraftingNewStarted;
    }

    internal static bool TryParseNonNegativeDecimal(string? text, out decimal value)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            value = 0m;
            return true;
        }

        const NumberStyles styles = NumberStyles.AllowDecimalPoint
                                    | NumberStyles.AllowLeadingWhite
                                    | NumberStyles.AllowTrailingWhite;
        if (decimal.TryParse(text, styles, CultureInfo.CurrentCulture, out value) && value >= 0m)
        {
            return true;
        }

        var normalized = text.Replace(',', '.');
        return decimal.TryParse(normalized, styles, CultureInfo.InvariantCulture, out value) && value >= 0m;
    }

    private void SetSelectedItem(CraftingItemSearchResultViewModel? item)
    {
        _selectedItem = item;
        OnPropertyChanged(nameof(SelectedItem));
        SellPriceOptions.Clear();
        IsSellPricePopupOpen = false;

        if (_isLoading)
        {
            return;
        }

        if (item is null)
        {
            Resources.Clear();
            Journal = null;
            _craftingLocations = Array.Empty<CraftingLocationOptionViewModel>();
            OnPropertyChanged(nameof(CraftingLocations));
            CraftingLocationSuggestions.Clear();
            SelectedCraftingLocation = null;
            _craftingLocationSearchText = string.Empty;
            OnPropertyChanged(nameof(CraftingLocationSearchText));
            _amountCrafted = 1;
            Notes = string.Empty;
            Calculation = new CurrentCraftingCalculationResult();
            return;
        }

        var metadata = item.Metadata;
        _amountCrafted = metadata is not null ? _recipeResolver.GetAmountCrafted(metadata) : 1;
        RefreshCraftingLocations(metadata, SelectedCraftingLocation?.ClusterId);
        Resources.Clear();

        if (metadata is not null)
        {
            foreach (var resolved in _recipeResolver.GetResources(metadata, LookupCraftingMetadata))
            {
                var row = new CraftingResourceRowViewModel
                {
                    UniqueName = resolved.UniqueName,
                    DisplayName = ResolveItemDisplayName(resolved.UniqueName),
                    ResourceKind = resolved.ResourceKind,
                    ResourceKindText = FormatResourceKind(resolved.ResourceKind),
                    QuantityPerRun = resolved.QuantityPerRun,
                    UnitWeight = resolved.UnitWeight,
                    IsReturnable = resolved.IsReturnable,
                    MaxReturnQuantityPerRun = resolved.MaxReturnQuantityPerRun,
                    Icon = _fallbackIcon,
                    ValuesChanged = Recalculate
                };
                HydrateItemIcon(resolved.UniqueName, img => row.Icon = img);
                Resources.Add(row);
            }

            var resolvedJournal = _recipeResolver.GetJournal(metadata, LookupCraftingMetadata);
            if (resolvedJournal is not null)
            {
                var journalRow = new CraftingJournalRowViewModel
                {
                    EmptyJournalUniqueName = resolvedJournal.EmptyJournalUniqueName,
                    FullJournalUniqueName = resolvedJournal.FullJournalUniqueName,
                    DisplayName = ResolveItemDisplayName(resolvedJournal.EmptyJournalUniqueName),
                    FamePerRun = resolvedJournal.FamePerRun,
                    MaxFamePerJournal = resolvedJournal.MaxFamePerJournal,
                    UnitWeight = resolvedJournal.UnitWeight,
                    Icon = _fallbackIcon
                };
                HydrateItemIcon(resolvedJournal.EmptyJournalUniqueName, img => journalRow.Icon = img);
                Journal = journalRow;
            }
            else
            {
                Journal = null;
            }
        }
        else
        {
            Journal = null;
        }

        Notes = string.Empty;
        Recalculate();
    }

    private CurrentCraftingItemMetadata? LookupCraftingMetadata(string uniqueName)
    {
        if (string.IsNullOrWhiteSpace(uniqueName))
        {
            return null;
        }

        if (_craftingMetadata.TryGetValue(uniqueName, out var metadata))
        {
            return metadata;
        }

        if (_itemCatalog.TryGet(uniqueName, out var entry) && entry is not null)
        {
            var weight = double.TryParse(
                entry.ItemWindowInformation?.Weight,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var parsedWeight)
                ? parsedWeight
                : 0d;
            return new CurrentCraftingItemMetadata(
                entry.UniqueName,
                entry.Tier,
                entry.EnchantmentLevel,
                entry.ItemType,
                ResourceType: entry.ResourceType,
                Weight: weight);
        }

        return null;
    }

    private void RefreshCraftingLocations(CurrentCraftingItemMetadata? metadata, string? selectedClusterId)
    {
        var modifierKeys = new List<string>();
        if (!string.IsNullOrWhiteSpace(metadata?.CraftingCategory))
        {
            modifierKeys.Add(metadata.CraftingCategory);
        }

        if (_selectedItem?.CatalogEntry is { } entry)
        {
            if (!string.IsNullOrWhiteSpace(entry.ShopSubCategory1))
            {
                modifierKeys.Add(entry.ShopSubCategory1);
            }

            if (!string.IsNullOrWhiteSpace(entry.ShopSubCategory2))
            {
                modifierKeys.Add(entry.ShopSubCategory2);
            }
        }

        var locations = _craftingModifierCatalog.GetCraftingLocations(modifierKeys, _worldCatalog);
        var nextLocations = new CraftingLocationOptionViewModel[locations.Count];
        for (var i = 0; i < locations.Count; i++)
        {
            var location = locations[i];
            var bonusText = location.TotalProductionBonusPercent > 0m
                ? $"+{location.TotalProductionBonusPercent:N0}% ({location.ClusterId})"
                : location.ClusterId;
            nextLocations[i] = new CraftingLocationOptionViewModel(location, bonusText);
        }

        _craftingLocations = nextLocations;
        OnPropertyChanged(nameof(CraftingLocations));

        SelectedCraftingLocation =
            CraftingLocations.FirstOrDefault(x => string.Equals(x.ClusterId, selectedClusterId, StringComparison.OrdinalIgnoreCase))
            ?? CraftingLocations.FirstOrDefault(x => string.Equals(x.ClusterId, "3003", StringComparison.OrdinalIgnoreCase))
            ?? CraftingLocations.FirstOrDefault();

        _craftingLocationSearchText = SelectedCraftingLocation?.DisplayName ?? string.Empty;
        OnPropertyChanged(nameof(CraftingLocationSearchText));
        ApplySelectedCraftingLocationReturnRate();
        UpdateCraftingLocationSuggestions(openPopup: false);
    }

    private void ApplySelectedCraftingLocationReturnRate()
    {
        if (!_isLoading && SelectedCraftingLocation is not null)
        {
            ReturnRatePercent = GetSelectedCraftingLocationReturnRate();
        }

        OnPropertyChanged(nameof(EffectiveCraftingBonusPercent));
        OnPropertyChanged(nameof(SelectedCraftingLocationBonusSummary));
    }

    private decimal GetSelectedCraftingLocationReturnRate()
    {
        return CurrentCraftingRules.ComputeExpectedReturnRatePercent(
            SelectedCraftingLocation?.Result,
            SelectedDailyBonus.BonusPercent,
            SelectedHideoutBonus.ToPowerLevel(),
            UsesFocus);
    }

    private void UpdateCraftingLocationSuggestions(bool openPopup)
    {
        CraftingLocationSuggestions.Clear();
        var query = _craftingLocationSearchText.Trim();
        foreach (var loc in CraftingLocations
                     .Where(x => string.IsNullOrWhiteSpace(query)
                                 || x.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase)
                                 || x.ClusterId.Contains(query, StringComparison.OrdinalIgnoreCase))
                     .Take(20))
        {
            CraftingLocationSuggestions.Add(loc);
        }

        IsCraftingLocationPopupOpen = openPopup && CraftingLocationSuggestions.Count > 0;
    }

    private void UpdateItemSearchResults(bool openPopup)
    {
        ItemSearchResults.Clear();
        var query = _itemSearchText.Trim();
        var hasQuery = query.Length > 0;
        var selectedCategory = _selectedShopCategory?.Id;
        var selectedSub1 = _selectedShopSubCategory1?.Id;
        var selectedSub2 = _selectedShopSubCategory2?.Id;
        var selectedTier = _selectedTier.Key;
        var selectedLevel = _selectedLevel.Key;
        var cultureName = _translations.CultureName;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var matches = new List<(string UniqueName, string Name, ItemCatalogEntry? Entry, CurrentCraftingItemMetadata? Metadata)>();

        if (_craftingMetadata.Count > 0)
        {
            foreach (var metadata in _craftingMetadata.Values)
            {
                if (!_recipeResolver.IsCraftable(metadata) || !seen.Add(metadata.UniqueName))
                {
                    continue;
                }

                _itemCatalog.TryGet(metadata.UniqueName, out var entry);
                if (!MatchesRawItemFilters(entry, metadata.Tier, metadata.EnchantmentLevel, selectedCategory, selectedSub1, selectedSub2, selectedTier, selectedLevel))
                {
                    continue;
                }

                var displayName = entry is not null
                    ? entry.GetLocalizedName(cultureName)
                    : metadata.UniqueName;
                if (hasQuery
                    && !displayName.Contains(query, StringComparison.OrdinalIgnoreCase)
                    && !metadata.UniqueName.Contains(query, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                matches.Add((metadata.UniqueName, displayName, entry, metadata));
            }
        }

        foreach (var entry in _itemCatalog.Entries)
        {
            if (ExcludedShopCategories.Contains(entry.ShopCategory)
                || !IsCraftableCatalogType(entry.ItemType)
                || !seen.Add(entry.UniqueName))
            {
                continue;
            }

            if (!MatchesRawItemFilters(entry, entry.Tier, entry.EnchantmentLevel, selectedCategory, selectedSub1, selectedSub2, selectedTier, selectedLevel))
            {
                continue;
            }

            var displayName = entry.GetLocalizedName(cultureName);
            if (hasQuery
                && !displayName.Contains(query, StringComparison.OrdinalIgnoreCase)
                && !entry.UniqueName.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            matches.Add((entry.UniqueName, displayName, entry, null));
        }

        matches.Sort((a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name));
        var limit = Math.Min(matches.Count, 50);
        for (var i = 0; i < limit; i++)
        {
            var m = matches[i];
            var candidate = new CraftingItemSearchResultViewModel(
                m.UniqueName,
                m.Name,
                _fallbackIcon,
                m.Entry,
                m.Metadata);
            HydrateItemIcon(candidate.UniqueName, img => candidate.Icon = img);
            ItemSearchResults.Add(candidate);
        }

        IsItemSearchPopupOpen = openPopup && ItemSearchResults.Count > 0;
    }

    private static bool IsCraftableCatalogType(ItemCatalogType itemType) =>
        itemType is ItemCatalogType.Weapon
            or ItemCatalogType.TransformationWeapon
            or ItemCatalogType.Equipment
            or ItemCatalogType.Mount
            or ItemCatalogType.Consumable
            or ItemCatalogType.TrackingItem;

    private static bool MatchesRawItemFilters(
        ItemCatalogEntry? entry,
        int tier,
        int level,
        string? selectedCategory,
        string? selectedSub1,
        string? selectedSub2,
        int selectedTier,
        int selectedLevel)
    {
        if (!string.IsNullOrWhiteSpace(selectedCategory)
            && !string.Equals(entry?.ShopCategory, selectedCategory, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(selectedSub1)
            && !string.Equals(entry?.ShopSubCategory1, selectedSub1, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(selectedSub2)
            && !string.Equals(entry?.ShopSubCategory2, selectedSub2, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (selectedTier > 0 && tier != selectedTier)
        {
            return false;
        }

        if (selectedLevel >= 0 && level != selectedLevel)
        {
            return false;
        }

        return true;
    }

    private void Recalculate()
    {
        if (_isLoading)
        {
            return;
        }

        var metadata = _selectedItem?.Metadata;
        var outputWeight = metadata?.Weight ?? 0d;
        if (outputWeight <= 0d && _selectedItem?.CatalogEntry?.ItemWindowInformation?.Weight is { } w
            && double.TryParse(w, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedW))
        {
            outputWeight = parsedW;
        }

        var input = new CurrentCraftingCalculationInput
        {
            ItemUniqueName = _selectedItem?.UniqueName ?? string.Empty,
            CraftingRuns = Math.Max(1, CraftingRuns),
            AmountCrafted = Math.Max(1, _amountCrafted),
            ReturnRatePercent = ReturnRatePercent,
            UsesFocus = UsesFocus,
            OutputUnitPrice = OutputUnitPrice,
            StationFee = StationFee,
            NutritionConsumedPerRun = CurrentCraftingRules.GetNutritionConsumedPerRun(metadata?.ItemValue ?? 0d),
            SalesTaxPercent = SalesTaxPercent,
            SetupFeePercent = SetupFeePercent,
            OtherCosts = OtherCosts,
            OutputUnitWeight = outputWeight,
            Resources = Resources.Select(r => new CurrentCraftingResourceInput
            {
                UniqueName = r.UniqueName,
                QuantityPerRun = r.QuantityPerRun,
                UnitPrice = r.UnitPrice,
                UnitWeight = r.UnitWeight,
                IsReturnable = r.IsReturnable,
                MaxReturnQuantityPerRun = r.MaxReturnQuantityPerRun,
                ResourceKind = r.ResourceKind
            }).ToList(),
            Journal = Journal is null
                ? null
                : new CurrentCraftingJournalInput
                {
                    EmptyJournalUniqueName = Journal.EmptyJournalUniqueName,
                    FullJournalUniqueName = Journal.FullJournalUniqueName,
                    FamePerRun = Journal.FamePerRun,
                    MaxFamePerJournal = Journal.MaxFamePerJournal,
                    EmptyJournalPrice = Journal.EmptyJournalPrice,
                    FullJournalPrice = Journal.FullJournalPrice,
                    UnitWeight = Journal.UnitWeight
                }
        };

        var result = _calculator.Calculate(input);
        Calculation = result;

        foreach (var rResult in result.Resources)
        {
            var row = Resources.FirstOrDefault(x => string.Equals(x.UniqueName, rResult.UniqueName, StringComparison.Ordinal));
            if (row is null)
            {
                continue;
            }

            row.GrossQuantity = rResult.GrossQuantity;
            row.ExpectedReturnQuantity = rResult.ExpectedReturnQuantity;
            row.NetQuantity = rResult.NetQuantity;
            row.GrossCost = rResult.GrossCost;
            row.NetCost = rResult.NetCost;
        }

        if (Journal is not null && result.Journal is not null)
        {
            Journal.RequiredEmptyJournals = result.Journal.RequiredEmptyJournals;
            Journal.ExpectedFullJournals = result.Journal.ExpectedFullJournals;
            Journal.PartialJournalPercent = result.Journal.PartialJournalPercent;
            Journal.TotalEmptyJournalCosts = result.Journal.TotalEmptyJournalCosts;
            Journal.TotalFullJournalRevenue = result.Journal.TotalFullJournalRevenue;
        }
    }

    private SavedCraftingRowViewModel CreateSavedCraftingRow(CurrentSavedCraftingDto dto)
    {
        var summary = $"{dto.CraftingRuns} {_translations.Runs} | {dto.ReturnRatePercent:N2}% RRR"
                      + (dto.DailyBonusPercent > 0m ? $" | {_translations.Daily} {dto.DailyBonusPercent:N0}%" : string.Empty)
                      + (dto.HideoutBonusLevel > 0 ? $" | {_translations.Hideout} L{dto.HideoutBonusLevel}" : string.Empty)
                      + (!string.IsNullOrWhiteSpace(dto.CraftingLocationName) ? $" | {dto.CraftingLocationName}" : string.Empty);

        var row = new SavedCraftingRowViewModel
        {
            Dto = dto,
            ItemName = ResolveItemDisplayName(dto.ItemUniqueName),
            Summary = summary,
            Icon = _fallbackIcon
        };
        HydrateItemIcon(dto.ItemUniqueName, img => row.Icon = img);
        return row;
    }

    private void HydrateItemIcon(string uniqueName, Action<IImage> apply)
    {
        if (_itemImageResolver is null
            || string.IsNullOrWhiteSpace(uniqueName)
            || _cancellationToken.IsCancellationRequested)
        {
            return;
        }

        if (!_itemCatalog.TryGet(uniqueName, out var entry) || entry is null)
        {
            var atIndex = uniqueName.IndexOf('@', StringComparison.Ordinal);
            if (atIndex <= 0 || !_itemCatalog.TryGet(uniqueName[..atIndex], out entry) || entry is null)
            {
                return;
            }
        }

        var loadTask = _itemImageResolver(entry, _cancellationToken);
        if (loadTask.IsCompletedSuccessfully)
        {
            if (loadTask.Result is { } cached)
            {
                apply(cached);
            }

            return;
        }

        _ = AwaitItemIconAsync(loadTask, apply);
    }

    private async Task AwaitItemIconAsync(Task<IImage?> loadTask, Action<IImage> apply)
    {
        try
        {
            var image = await loadTask.ConfigureAwait(false);
            if (image is null || _cancellationToken.IsCancellationRequested)
            {
                return;
            }

            if (Avalonia.Application.Current is null || Dispatcher.UIThread.CheckAccess())
            {
                apply(image);
            }
            else
            {
                Dispatcher.UIThread.Post(() => apply(image));
            }
        }
        catch (OperationCanceledException) when (_cancellationToken.IsCancellationRequested)
        {
        }
    }

    private void RebuildHideoutBonusOptions()
    {
        var currentLevel = _selectedHideoutBonus?.Level ?? 0;
        HideoutBonusOptions.Clear();
        HideoutBonusOptions.Add(new CraftingHideoutBonusOptionViewModel(_translations.NoneLabel, 0, 0m, 0m));

        foreach (var level in _hideoutPowerLevelCatalog.CraftingPowerLevels)
        {
            var label = $"L{level.ParsedLevel} (+{level.GeneralistBonusPercent:N0}% / +{level.SpecialistBonusPercent:N0}%)";
            HideoutBonusOptions.Add(new CraftingHideoutBonusOptionViewModel(
                label,
                level.ParsedLevel,
                level.GeneralistBonusPercent,
                level.SpecialistBonusPercent));
        }

        _selectedHideoutBonus = HideoutBonusOptions.FirstOrDefault(x => x.Level == currentLevel)
                                ?? HideoutBonusOptions[0];
        OnPropertyChanged(nameof(SelectedHideoutBonus));
    }

    private void RebuildItemCategories()
    {
        var previousCategoryId = _selectedShopCategory?.Id;
        var categorySet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (_craftingMetadata.Count > 0)
        {
            foreach (var metadata in _craftingMetadata.Values)
            {
                if (_recipeResolver.IsCraftable(metadata)
                    && _itemCatalog.TryGet(metadata.UniqueName, out var entry)
                    && entry is not null
                    && !string.IsNullOrWhiteSpace(entry.ShopCategory)
                    && !ExcludedShopCategories.Contains(entry.ShopCategory))
                {
                    categorySet.Add(entry.ShopCategory);
                }
            }
        }

        foreach (var entry in _itemCatalog.Entries)
        {
            if (!string.IsNullOrWhiteSpace(entry.ShopCategory)
                && !ExcludedShopCategories.Contains(entry.ShopCategory)
                && IsCraftableCatalogType(entry.ItemType))
            {
                categorySet.Add(entry.ShopCategory);
            }
        }

        ItemShopCategories.Clear();
        ItemShopCategories.Add(new CraftingCategoryOption(string.Empty, string.Empty));
        foreach (var id in categorySet.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
        {
            ItemShopCategories.Add(new CraftingCategoryOption(
                id,
                CultureInfo.CurrentCulture.TextInfo.ToTitleCase(id.Replace('_', ' ').ToLowerInvariant())));
        }

        _selectedShopCategory = (!string.IsNullOrWhiteSpace(previousCategoryId)
                ? ItemShopCategories.FirstOrDefault(x => string.Equals(x.Id, previousCategoryId, StringComparison.OrdinalIgnoreCase))
                : null)
            ?? ItemShopCategories[0];
        OnPropertyChanged(nameof(SelectedShopCategory));
        RebuildSubCategories1();
    }

    private void RebuildSubCategories1()
    {
        ItemSubCategories1.Clear();
        ItemSubCategories1.Add(new CraftingCategoryOption(string.Empty, string.Empty));
        if (!string.IsNullOrWhiteSpace(_selectedShopCategory?.Id))
        {
            foreach (var id in _itemCatalog.Entries
                         .Where(x => string.Equals(x.ShopCategory, _selectedShopCategory.Id, StringComparison.OrdinalIgnoreCase))
                         .Select(x => x.ShopSubCategory1)
                         .Where(x => !string.IsNullOrWhiteSpace(x))
                         .Distinct(StringComparer.OrdinalIgnoreCase)
                         .OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                ItemSubCategories1.Add(new CraftingCategoryOption(
                    id,
                    CultureInfo.CurrentCulture.TextInfo.ToTitleCase(id.Replace('_', ' ').ToLowerInvariant())));
            }
        }

        _selectedShopSubCategory1 = ItemSubCategories1[0];
        RebuildSubCategories2();
        OnPropertyChanged(nameof(SelectedShopSubCategory1));
    }

    private void RebuildSubCategories2()
    {
        ItemSubCategories2.Clear();
        ItemSubCategories2.Add(new CraftingCategoryOption(string.Empty, string.Empty));
        if (!string.IsNullOrWhiteSpace(_selectedShopSubCategory1?.Id))
        {
            foreach (var id in _itemCatalog.Entries
                         .Where(x => string.Equals(x.ShopCategory, _selectedShopCategory?.Id, StringComparison.OrdinalIgnoreCase)
                                     && string.Equals(x.ShopSubCategory1, _selectedShopSubCategory1.Id, StringComparison.OrdinalIgnoreCase))
                         .Select(x => x.ShopSubCategory2)
                         .Where(x => !string.IsNullOrWhiteSpace(x))
                         .Distinct(StringComparer.OrdinalIgnoreCase)
                         .OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
            {
                ItemSubCategories2.Add(new CraftingCategoryOption(
                    id,
                    CultureInfo.CurrentCulture.TextInfo.ToTitleCase(id.Replace('_', ' ').ToLowerInvariant())));
            }
        }

        _selectedShopSubCategory2 = ItemSubCategories2[0];
        OnPropertyChanged(nameof(SelectedShopSubCategory2));
    }

    private void PopulatePriceOptions(
        ObservableCollection<CraftingPriceOptionViewModel> target,
        IReadOnlyList<ItemWindowMarketPrice> prices,
        CurrentCraftingPricePreference preference)
    {
        var nowUtc = _utcNowProvider();
        var raw = new List<(CraftingMarketLocationOption Loc, decimal Price, DateTime DateUtc)>();
        foreach (var loc in MarketLocations)
        {
            var matched = prices
                .Where(p => MatchesMarketLocation(p.City, loc.ParameterName))
                .ToList();

            decimal price = 0m;
            var dateUtc = DateTime.MinValue;
            if (loc.IsBlackMarket)
            {
                var best = matched.Where(p => p.BuyPriceMax > 0)
                    .OrderByDescending(p => p.BuyPriceMax)
                    .ThenByDescending(p => p.BuyPriceMaxDate)
                    .FirstOrDefault();
                if (best is not null)
                {
                    price = best.BuyPriceMax;
                    dateUtc = best.BuyPriceMaxDate;
                }
            }
            else
            {
                var best = matched.Where(p => p.SellPriceMin > 0)
                    .OrderBy(p => p.SellPriceMin)
                    .ThenByDescending(p => p.SellPriceMinDate)
                    .FirstOrDefault();
                if (best is not null)
                {
                    price = best.SellPriceMin;
                    dateUtc = best.SellPriceMinDate;
                }
            }

            raw.Add((loc, price, dateUtc));
        }

        var ranked = (preference == CurrentCraftingPricePreference.LowerIsBetter
                ? raw.Where(x => x.Price > 0m).OrderBy(x => x.Price).ThenByDescending(x => x.DateUtc)
                : raw.Where(x => x.Price > 0m).OrderByDescending(x => x.Price).ThenByDescending(x => x.DateUtc))
            .Take(3)
            .Select((x, idx) => (x.Loc.ParameterName, Indicator: new string('<', 3 - idx)))
            .ToDictionary(x => x.ParameterName, x => x.Indicator, StringComparer.OrdinalIgnoreCase);

        target.Clear();
        foreach (var item in raw)
        {
            target.Add(new CraftingPriceOptionViewModel
            {
                LocationParameterName = item.Loc.ParameterName,
                LocationName = item.Loc.DisplayName,
                Price = item.Price,
                PriceDateUtc = item.DateUtc,
                PriceRankIndicator = ranked.TryGetValue(item.Loc.ParameterName, out var ind) ? ind : string.Empty,
                ForegroundBrush = ResolvePriceAgeBrush(item.Price, item.DateUtc, nowUtc)
            });
        }
    }

    private static decimal ResolveLocationPrice(
        IReadOnlyList<ItemWindowMarketPrice> prices,
        CraftingMarketLocationOption location,
        bool forceSellMin = false)
    {
        var useBuy = !forceSellMin && location.IsBlackMarket;
        var matched = prices
            .Where(p => MatchesMarketLocation(p.City, location.ParameterName))
            .OrderByDescending(p => useBuy ? p.BuyPriceMaxDate : p.SellPriceMinDate)
            .FirstOrDefault();
        if (matched is null)
        {
            return 0m;
        }

        return useBuy ? matched.BuyPriceMax : matched.SellPriceMin;
    }

    private static bool MatchesMarketLocation(string? city, string parameterName)
    {
        if (string.IsNullOrWhiteSpace(city))
        {
            return false;
        }

        var cleanCity = city.Replace(" ", string.Empty, StringComparison.Ordinal);
        return string.Equals(cleanCity, parameterName, StringComparison.OrdinalIgnoreCase);
    }

    private static IBrush ResolvePriceAgeBrush(decimal price, DateTime dateUtc, DateTime nowUtc)
    {
        if (price <= 0m || dateUtc <= DateTime.MinValue)
        {
            return PriceAgeNoValueBrush;
        }

        var age = nowUtc - dateUtc;
        if (age <= TimeSpan.FromHours(2))
        {
            return PriceAgeNormalBrush;
        }

        if (age <= TimeSpan.FromHours(8))
        {
            return PriceAgeFirstBrush;
        }

        if (age <= TimeSpan.FromHours(24))
        {
            return PriceAgeSecondBrush;
        }

        return PriceAgeThirdBrush;
    }

    private string ResolveItemDisplayName(string? uniqueName)
    {
        if (string.IsNullOrWhiteSpace(uniqueName))
        {
            return string.Empty;
        }

        return _itemCatalog.TryGet(uniqueName, out var entry) && entry is not null
            ? entry.GetLocalizedName(_translations.CultureName)
            : uniqueName;
    }

    private static string FormatResourceKind(CurrentCraftingResourceKind kind) => kind switch
    {
        CurrentCraftingResourceKind.Artefact => "Artefact",
        CurrentCraftingResourceKind.Favor => "Favor",
        CurrentCraftingResourceKind.Alchemy => "Alchemy",
        CurrentCraftingResourceKind.AvalonianEnergy => "Avalonian Energy",
        CurrentCraftingResourceKind.TomeOfInsight => "Tome of Insight",
        CurrentCraftingResourceKind.Essence => "Essence",
        CurrentCraftingResourceKind.Special => "Special",
        _ => "Standard"
    };

    private static string FormatPercent(decimal value) =>
        value.ToString("0.##", CultureInfo.CurrentCulture);

    private static bool IsPendingDecimal(string? text) =>
        !string.IsNullOrWhiteSpace(text)
        && (text.EndsWith(".", StringComparison.Ordinal) || text.EndsWith(",", StringComparison.Ordinal));
}
