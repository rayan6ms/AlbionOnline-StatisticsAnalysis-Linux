using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using SkiaSharp;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Items;

namespace StatisticsAnalysisTool.LinuxDesktop.ViewModels;

internal sealed record ItemDetailsQualityOption(ItemWindowQuality Quality, string Name);

internal sealed class ItemDetailsLocationFilterViewModel : ViewModelBase
{
    private readonly Action _changed;
    private bool _isChecked;

    public ItemDetailsLocationFilterViewModel(
        ItemWindowMarketLocation location,
        string displayName,
        bool isChecked,
        Action changed)
    {
        Location = location;
        DisplayName = displayName;
        _isChecked = isChecked;
        _changed = changed;
    }

    public ItemWindowMarketLocation Location { get; }
    public string DisplayName { get; }

    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            if (SetField(ref _isChecked, value))
            {
                _changed();
            }
        }
    }
}

internal sealed record ItemDetailsMainPriceRowViewModel(
    ItemWindowMarketLocation Location,
    string LocationName,
    IBrush LocationBrush,
    ulong SellPriceMin,
    string SellPriceMinText,
    DateTime SellPriceMinDate,
    string SellPriceMinDateText,
    bool IsBestSellMin,
    ulong SellPriceMax,
    string SellPriceMaxText,
    DateTime SellPriceMaxDate,
    string SellPriceMaxDateText,
    ulong BuyPriceMin,
    string BuyPriceMinText,
    DateTime BuyPriceMinDate,
    string BuyPriceMinDateText,
    ulong BuyPriceMax,
    string BuyPriceMaxText,
    DateTime BuyPriceMaxDate,
    string BuyPriceMaxDateText,
    bool IsBestBuyMax);

internal sealed record ItemDetailsQualityPriceRowViewModel(
    ItemWindowMarketLocation Location,
    string LocationName,
    IBrush LocationBrush,
    string NormalText,
    string GoodText,
    string OutstandingText,
    string ExcellentText,
    string MasterpieceText,
    string NormalRealMoneyText,
    string GoodRealMoneyText,
    string OutstandingRealMoneyText,
    string ExcellentRealMoneyText,
    string MasterpieceRealMoneyText);

internal sealed record ItemDetailsStatRowViewModel(
    string Label,
    string ValueText,
    double BarPercent);

internal sealed record ItemDetailsSpellBadgeViewModel(
    string Label,
    IBrush BorderBrush,
    IBrush ForegroundBrush);

internal sealed record ItemDetailsSpellCardViewModel(
    string UniqueName,
    string Name,
    string PlainDescription,
    IReadOnlyList<CurrentItemSpellDescriptionSegment> Segments,
    IReadOnlyList<ItemDetailsSpellBadgeViewModel> TypeBadges);

internal sealed class ItemDetailsPanelViewModel : ViewModelBase
{
    private static readonly IBrush DefaultBorderBrush = new ImmutableSolidColorBrush(Color.Parse("#323B43"));
    private static readonly IBrush Enchant1Brush = new ImmutableSolidColorBrush(Color.Parse("#3EB35D"));
    private static readonly IBrush Enchant2Brush = new ImmutableSolidColorBrush(Color.Parse("#499AE8"));
    private static readonly IBrush Enchant3Brush = new ImmutableSolidColorBrush(Color.Parse("#A968F2"));
    private static readonly IBrush Enchant4Brush = new ImmutableSolidColorBrush(Color.Parse("#E3C558"));

    private static readonly IBrush SpellDamageBrush = new ImmutableSolidColorBrush(Color.Parse("#E25B5B"));
    private static readonly IBrush SpellHealBrush = new ImmutableSolidColorBrush(Color.Parse("#3EB35D"));
    private static readonly IBrush SpellBuffBrush = new ImmutableSolidColorBrush(Color.Parse("#499AE8"));
    private static readonly IBrush SpellDebuffBrush = new ImmutableSolidColorBrush(Color.Parse("#A968F2"));
    private static readonly IBrush SpellCcBrush = new ImmutableSolidColorBrush(Color.Parse("#E08B3E"));
    private static readonly IBrush SpellMoveBrush = new ImmutableSolidColorBrush(Color.Parse("#38B2AC"));
    private static readonly IBrush SpellPassiveBrush = new ImmutableSolidColorBrush(Color.Parse("#E3C558"));
    private static readonly IBrush SpellDefaultBrush = new ImmutableSolidColorBrush(Color.Parse("#CBD4DC"));

    private static readonly IBrush DefaultCityBrush = new ImmutableSolidColorBrush(Color.Parse("#E9EDF1"));

    private readonly DashboardTranslations _translations;
    private readonly IImage? _fallbackIcon;
    private readonly Func<ItemCatalogEntry, CancellationToken, Task<IImage?>>? _itemImageResolver;
    private readonly Func<string, IReadOnlyList<string>, CancellationToken, Task<IReadOnlyList<ItemWindowMarketPrice>>>? _priceFetcher;
    private readonly Func<string, IReadOnlyList<string>, ItemWindowQuality, DateTime, CancellationToken, Task<IReadOnlyList<ItemWindowMarketHistory>>>? _historyFetcher;
    private readonly Func<DateTimeOffset> _clock;
    private readonly CurrentItemRefreshCooldownTracker _cooldownTracker;
    private readonly CancellationToken _cancellationToken;

    private CurrentItemUserDataCatalog _userDataCatalog = new([]);
    private CurrentItemAlertController<CurrentItemUserDataItem> _alertController;
    private CurrentAlertStore? _alertStore;
    private SpellCatalog _spellCatalog = SpellCatalog.Empty;
    private CurrentItemInformationResolver _informationResolver = new([]);

    private ItemCatalogEntry? _selectedEntry;
    private IImage? _icon;
    private bool _isBusy;
    private bool _canRefreshManually = true;
    private string _lastUpdatedText = "-";
    private string _sortColumn = "LocationName";
    private bool _sortAscending = true;
    private double _silverPerUsd = 1_200_000d;

    private ItemDetailsQualityOption _selectedQuality;
    private CurrentHistoryTimeRange _selectedHistoryTimeRange;

    private IReadOnlyList<ItemWindowMarketPrice> _rawPrices = [];
    private IReadOnlyList<ItemWindowMarketHistory> _rawHistory = [];

    private string _priceAlertThresholdText = string.Empty;
    private string _priceAlertMaximumPriceAgeMinutesText = ItemUserDataRules.DefaultMaximumPriceAgeMinutes.ToString(CultureInfo.InvariantCulture);
    private string _availabilityAlertMaximumPriceAgeMinutesText = ItemUserDataRules.DefaultMaximumPriceAgeMinutes.ToString(CultureInfo.InvariantCulture);
    private string _blackMarketBuyOrderAlertThresholdText = string.Empty;
    private string _blackMarketAlertMaximumPriceAgeMinutesText = ItemUserDataRules.DefaultMaximumPriceAgeMinutes.ToString(CultureInfo.InvariantCulture);
    private bool _isPriceAlertActive;
    private bool _isAvailabilityAlertActive;
    private bool _isBlackMarketBuyOrderAlertActive;
    private bool _isAlertSoundEnabled = true;
    private string _monitoringErrorText = string.Empty;
    private string _lastTriggeredAlertSummary = string.Empty;

    private ObservableCollection<ISeries> _historySeries = [];
    private Axis[] _historyXAxes = [];

    public ItemDetailsPanelViewModel(
        DashboardTranslations translations,
        string? activeAlertsStorePath = null,
        IImage? fallbackIcon = null,
        Func<ItemCatalogEntry, CancellationToken, Task<IImage?>>? itemImageResolver = null,
        Func<string, IReadOnlyList<string>, CancellationToken, Task<IReadOnlyList<ItemWindowMarketPrice>>>? priceFetcher = null,
        Func<string, IReadOnlyList<string>, ItemWindowQuality, DateTime, CancellationToken, Task<IReadOnlyList<ItemWindowMarketHistory>>>? historyFetcher = null,
        Func<DateTimeOffset>? clock = null,
        CancellationToken cancellationToken = default)
    {
        _translations = translations ?? throw new ArgumentNullException(nameof(translations));
        _fallbackIcon = fallbackIcon;
        _itemImageResolver = itemImageResolver;
        _priceFetcher = priceFetcher;
        _historyFetcher = historyFetcher;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _cooldownTracker = new CurrentItemRefreshCooldownTracker(_clock);
        _cancellationToken = cancellationToken;

        if (!string.IsNullOrWhiteSpace(activeAlertsStorePath))
        {
            _alertStore = new CurrentAlertStore(activeAlertsStorePath);
        }

        _alertController = CreateAlertController();

        Qualities =
        [
            new(ItemWindowQuality.Normal, translations.Normal),
            new(ItemWindowQuality.Good, translations.Good),
            new(ItemWindowQuality.Outstanding, translations.Outstanding),
            new(ItemWindowQuality.Excellent, translations.Excellent),
            new(ItemWindowQuality.Masterpiece, translations.Masterpiece)
        ];
        _selectedQuality = Qualities[0];

        HistoryTimeRanges = CurrentHistoryTimeRange.CreateDefaultRanges(
            translations.Translate("ALL"));
        _selectedHistoryTimeRange = HistoryTimeRanges[1]; // 30D default

        foreach (var filter in ItemWindowMarketService.CreateLocationFilters(null))
        {
            LocationFilters.Add(new ItemDetailsLocationFilterViewModel(
                filter.Location,
                filter.DisplayName,
                filter.IsChecked,
                OnLocationFilterChanged));
        }

        RefreshCommand = new DelegateCommand(() => _ = TryRefreshAsync(_cancellationToken));
        ResetHistoryChart();
    }

    public event Action? AlertStatesChanged;
    public event Action<CurrentTriggeredAlertEvent<CurrentItemUserDataItem>>? AlertTriggered;

    public DashboardTranslations Translations => _translations;
    public CurrentItemAlertController<CurrentItemUserDataItem> AlertController => _alertController;
    public CurrentItemRefreshCooldownTracker CooldownTracker => _cooldownTracker;

    public IReadOnlyList<ItemDetailsQualityOption> Qualities { get; }
    public IReadOnlyList<CurrentHistoryTimeRange> HistoryTimeRanges { get; }
    public ObservableCollection<ItemDetailsLocationFilterViewModel> LocationFilters { get; } = [];
    public ObservableCollection<ItemDetailsMainPriceRowViewModel> MainPrices { get; } = [];
    public ObservableCollection<ItemDetailsQualityPriceRowViewModel> QualityPrices { get; } = [];
    public ObservableCollection<ItemDetailsStatRowViewModel> ItemStats { get; } = [];
    public ObservableCollection<ItemDetailsSpellCardViewModel> ActiveSpells { get; } = [];
    public ObservableCollection<ItemDetailsSpellCardViewModel> PassiveSpells { get; } = [];
    public SolidColorPaint HistoryLegendTextPaint { get; } = new(new SKColor(0xE9, 0xED, 0xF1));

    public ICommand RefreshCommand { get; }

    public bool HasSelectedItem => _selectedEntry is not null;
    public string TitleName => _selectedEntry?.GetLocalizedName(_translations.CultureName) ?? "-";
    public string ItemTierLevel => _selectedEntry?.TierLevel ?? "T0.0";
    public string ItemTier => _selectedEntry is { Tier: >= 1 and <= 8 } ? $"T{_selectedEntry.Tier}" : "-";
    public string ItemCategoryName => FormatCategory(_selectedEntry?.ShopCategory);
    public string ItemTypeName => _selectedEntry?.ItemType.ToString() ?? "-";
    public string ItemUniqueName => _selectedEntry?.UniqueName ?? "-";

    public IBrush EnchantmentBorderBrush => _selectedEntry?.EnchantmentLevel switch
    {
        1 => Enchant1Brush,
        2 => Enchant2Brush,
        3 => Enchant3Brush,
        4 => Enchant4Brush,
        _ => DefaultBorderBrush
    };

    public IImage? Icon
    {
        get => _icon;
        private set => SetField(ref _icon, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetField(ref _isBusy, value))
            {
                OnPropertyChanged(nameof(CanRefreshNow));
            }
        }
    }

    public bool CanRefreshManually
    {
        get => _canRefreshManually;
        private set
        {
            if (SetField(ref _canRefreshManually, value))
            {
                OnPropertyChanged(nameof(CanRefreshNow));
            }
        }
    }

    public bool CanRefreshNow => !IsBusy && CanRefreshManually && HasSelectedItem;

    public string LastUpdatedText
    {
        get => _lastUpdatedText;
        private set => SetField(ref _lastUpdatedText, value);
    }

    public ItemDetailsQualityOption SelectedQuality
    {
        get => _selectedQuality;
        set
        {
            if (SetField(ref _selectedQuality, value ?? Qualities[0]))
            {
                RebuildMarketProjections();
                RebuildHistoryChart();
            }
        }
    }

    public CurrentHistoryTimeRange SelectedHistoryTimeRange
    {
        get => _selectedHistoryTimeRange;
        set
        {
            if (SetField(ref _selectedHistoryTimeRange, value ?? HistoryTimeRanges[1]))
            {
                RebuildHistoryChart();
            }
        }
    }

    public ObservableCollection<ISeries> HistorySeries
    {
        get => _historySeries;
        private set => SetField(ref _historySeries, value);
    }

    public Axis[] HistoryXAxes
    {
        get => _historyXAxes;
        private set => SetField(ref _historyXAxes, value);
    }

    public string PriceAlertThresholdText
    {
        get => _priceAlertThresholdText;
        set => SetField(ref _priceAlertThresholdText, value ?? string.Empty);
    }

    public string PriceAlertMaximumPriceAgeMinutesText
    {
        get => _priceAlertMaximumPriceAgeMinutesText;
        set => SetField(ref _priceAlertMaximumPriceAgeMinutesText, value ?? string.Empty);
    }

    public string AvailabilityAlertMaximumPriceAgeMinutesText
    {
        get => _availabilityAlertMaximumPriceAgeMinutesText;
        set => SetField(ref _availabilityAlertMaximumPriceAgeMinutesText, value ?? string.Empty);
    }

    public string BlackMarketBuyOrderAlertThresholdText
    {
        get => _blackMarketBuyOrderAlertThresholdText;
        set => SetField(ref _blackMarketBuyOrderAlertThresholdText, value ?? string.Empty);
    }

    public string BlackMarketAlertMaximumPriceAgeMinutesText
    {
        get => _blackMarketAlertMaximumPriceAgeMinutesText;
        set => SetField(ref _blackMarketAlertMaximumPriceAgeMinutesText, value ?? string.Empty);
    }

    public bool IsPriceAlertActive
    {
        get => _isPriceAlertActive;
        private set
        {
            if (SetField(ref _isPriceAlertActive, value))
            {
                OnPropertyChanged(nameof(IsPriceAlertInactive));
            }
        }
    }

    public bool IsPriceAlertInactive => !IsPriceAlertActive;

    public bool IsAvailabilityAlertActive
    {
        get => _isAvailabilityAlertActive;
        private set
        {
            if (SetField(ref _isAvailabilityAlertActive, value))
            {
                OnPropertyChanged(nameof(IsAvailabilityAlertInactive));
            }
        }
    }

    public bool IsAvailabilityAlertInactive => !IsAvailabilityAlertActive;

    public bool IsBlackMarketBuyOrderAlertActive
    {
        get => _isBlackMarketBuyOrderAlertActive;
        private set
        {
            if (SetField(ref _isBlackMarketBuyOrderAlertActive, value))
            {
                OnPropertyChanged(nameof(IsBlackMarketBuyOrderAlertInactive));
            }
        }
    }

    public bool IsBlackMarketBuyOrderAlertInactive => !IsBlackMarketBuyOrderAlertActive;

    public bool IsBlackMarketEligible => IsItemBlackMarketEligible(_selectedEntry);

    public bool IsAlertSoundEnabled
    {
        get => _isAlertSoundEnabled;
        set
        {
            if (SetField(ref _isAlertSoundEnabled, value) && _selectedEntry is not null)
            {
                _alertController.UpdateSoundPreference(_selectedEntry.UniqueName, value);
            }
        }
    }

    public string MonitoringErrorText
    {
        get => _monitoringErrorText;
        private set
        {
            if (SetField(ref _monitoringErrorText, value))
            {
                OnPropertyChanged(nameof(HasMonitoringError));
            }
        }
    }

    public bool HasMonitoringError => !string.IsNullOrWhiteSpace(MonitoringErrorText);
    public int ActiveAlertsCount => _alertController.ActiveAlertCount;
    public string ActiveAlertsCountText =>
        $"{ActiveAlertsCount} / {CurrentAlertUserDataSequence.MaximumSimultaneousAlerts}";

    public string LastTriggeredAlertSummary
    {
        get => _lastTriggeredAlertSummary;
        private set => SetField(ref _lastTriggeredAlertSummary, value);
    }

    // Tab 5: Information metadata
    public string ShopCategoryText => FormatOrDash(_selectedEntry?.ItemWindowInformation?.ShopCategory ?? _selectedEntry?.ShopCategory);
    public string ShopSubCategory1Text => FormatOrDash(_selectedEntry?.ItemWindowInformation?.ShopSubCategory1 ?? _selectedEntry?.ShopSubCategory1);
    public string DurabilityText => _selectedEntry?.ItemWindowInformation is { Durability: > 0 } info
        ? info.Durability.ToString("N0", _translations.Culture)
        : "-";
    public string CanBeOverchargedText => _selectedEntry?.ItemWindowInformation is { } info
        ? info.CanBeOvercharged.ToString()
        : "-";
    public string ShowInMarketplaceText => _selectedEntry?.ItemWindowInformation is { } info
        ? info.ShowInMarketplace.ToString()
        : "-";
    public string WeightText => FormatOrDash(_selectedEntry?.ItemWindowInformation?.Weight);

    public bool HasItemStats => ItemStats.Count > 0;
    public bool HasActiveSpells => ActiveSpells.Count > 0;
    public bool HasPassiveSpells => PassiveSpells.Count > 0;
    public bool HasAnySpells => HasActiveSpells || HasPassiveSpells;

    public void SetCatalog(
        ItemCatalog catalog,
        SpellCatalog? spellCatalog = null,
        IEnumerable<CurrentItemDetailsMetadata>? detailsMetadata = null)
    {
        _userDataCatalog = new CurrentItemUserDataCatalog((catalog ?? ItemCatalog.Empty).Entries);
        if (spellCatalog is not null)
        {
            _spellCatalog = spellCatalog;
        }

        if (detailsMetadata is not null)
        {
            RegisterDetailsMetadata(detailsMetadata);
        }

        if (_selectedEntry is not null)
        {
            RefreshInformationTab();
            SyncMonitoringStateFromController();
        }
    }

    public void SetSpellCatalog(SpellCatalog spellCatalog)
    {
        _spellCatalog = spellCatalog ?? SpellCatalog.Empty;
        if (_selectedEntry is not null)
        {
            RefreshInformationTab();
        }
    }

    public void SetDetailsMetadata(IEnumerable<CurrentItemDetailsMetadata> metadata)
    {
        _informationResolver = new CurrentItemInformationResolver(metadata ?? []);
        if (_selectedEntry is not null)
        {
            RefreshInformationTab();
        }
    }

    public void SwitchAlertStore(string? activeAlertsStorePath)
    {
        _alertController.StopAllAlerts();
        _alertStore = string.IsNullOrWhiteSpace(activeAlertsStorePath)
            ? null
            : new CurrentAlertStore(activeAlertsStorePath);
        _alertController = CreateAlertController();
        SyncMonitoringStateFromController();
    }

    public async Task LoadAlertsAsync(CancellationToken cancellationToken = default)
    {
        if (_alertStore is null)
        {
            return;
        }

        await _alertController.LoadAsync(
                () => _alertStore.LoadAsync(cancellationToken))
            .ConfigureAwait(false);
        await RunOnUiAsync(SyncMonitoringStateFromController).ConfigureAwait(false);
    }

    public async Task SaveAlertsAsync(CancellationToken cancellationToken = default)
    {
        if (_alertStore is null)
        {
            return;
        }

        await _alertStore.SaveAsync(_alertController.ExportSaveObjects(), cancellationToken)
            .ConfigureAwait(false);
    }

    public void SelectItem(ItemCatalogEntry? entry, IImage? icon = null)
    {
        _selectedEntry = entry;
        Task<IImage?>? pendingIconTask = null;
        if (icon is not null)
        {
            _icon = icon;
        }
        else if (entry is not null && _itemImageResolver is not null && !_cancellationToken.IsCancellationRequested)
        {
            var loadTask = _itemImageResolver(entry, _cancellationToken);
            if (loadTask.IsCompletedSuccessfully)
            {
                _icon = loadTask.Result ?? _fallbackIcon;
            }
            else
            {
                _icon = _fallbackIcon;
                pendingIconTask = loadTask;
            }
        }
        else
        {
            _icon = _fallbackIcon;
        }

        _rawPrices = [];
        _rawHistory = [];
        _canRefreshManually = entry is not null;
        _lastUpdatedText = "-";
        _monitoringErrorText = string.Empty;

        OnPropertyChanged(nameof(HasSelectedItem));
        OnPropertyChanged(nameof(TitleName));
        OnPropertyChanged(nameof(ItemTierLevel));
        OnPropertyChanged(nameof(ItemTier));
        OnPropertyChanged(nameof(ItemCategoryName));
        OnPropertyChanged(nameof(ItemTypeName));
        OnPropertyChanged(nameof(ItemUniqueName));
        OnPropertyChanged(nameof(EnchantmentBorderBrush));
        OnPropertyChanged(nameof(Icon));
        OnPropertyChanged(nameof(CanRefreshManually));
        OnPropertyChanged(nameof(CanRefreshNow));
        OnPropertyChanged(nameof(LastUpdatedText));
        OnPropertyChanged(nameof(IsBlackMarketEligible));
        OnPropertyChanged(nameof(MonitoringErrorText));
        OnPropertyChanged(nameof(HasMonitoringError));
        OnPropertyChanged(nameof(ShopCategoryText));
        OnPropertyChanged(nameof(ShopSubCategory1Text));
        OnPropertyChanged(nameof(DurabilityText));
        OnPropertyChanged(nameof(CanBeOverchargedText));
        OnPropertyChanged(nameof(ShowInMarketplaceText));
        OnPropertyChanged(nameof(WeightText));

        RebuildMarketProjections();
        RebuildHistoryChart();
        RefreshInformationTab();
        SyncMonitoringStateFromController();

        if (entry is not null && pendingIconTask is not null)
        {
            _ = AwaitIconAsync(entry, pendingIconTask, _cancellationToken);
        }
    }

    public void ApplyMarketData(
        IReadOnlyList<ItemWindowMarketPrice>? prices,
        IReadOnlyList<ItemWindowMarketHistory>? history = null,
        DateTime? updatedAtUtc = null)
    {
        _rawPrices = prices ?? [];
        if (history is not null)
        {
            _rawHistory = history;
        }

        var timestamp = updatedAtUtc ?? _clock().UtcDateTime;
        LastUpdatedText = timestamp.ToLocalTime().ToString("g", _translations.Culture);
        RebuildMarketProjections();
        RebuildHistoryChart();

        if (_selectedEntry is not null && _rawPrices.Count > 0)
        {
            var quotes = _rawPrices.Select(p => new CurrentAlertMarketQuote(
                City: p.City,
                IsBlackMarket: ItemWindowMarketService.ResolveLocation(p.City) == ItemWindowMarketLocation.BlackMarket,
                SellPriceMin: p.SellPriceMin,
                SellPriceMinDateUtc: p.SellPriceMinDate,
                BuyPriceMax: p.BuyPriceMax,
                BuyPriceMaxDateUtc: p.BuyPriceMaxDate)).ToArray();
            EvaluateLiveQuotes(quotes, timestamp);
        }
    }

    public async Task<bool> TryRefreshAsync(CancellationToken cancellationToken = default)
    {
        var entry = _selectedEntry;
        if (entry is null || IsBusy)
        {
            return false;
        }

        if (!_cooldownTracker.TryStart(entry.UniqueName, out _))
        {
            await RunOnUiAsync(() => CanRefreshManually = false).ConfigureAwait(false);
            return false;
        }

        await RunOnUiAsync(() =>
        {
            IsBusy = true;
            CanRefreshManually = false;
        }).ConfigureAwait(false);

        try
        {
            var activeLocationParams = LocationFilters
                .Where(f => f.IsChecked)
                .Select(f => ItemWindowMarketService.GetApiLocationParameter(f.Location))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            IReadOnlyList<ItemWindowMarketPrice> prices = _rawPrices;
            if (_priceFetcher is not null)
            {
                prices = await _priceFetcher(entry.UniqueName, activeLocationParams, cancellationToken)
                    .ConfigureAwait(false);
            }

            IReadOnlyList<ItemWindowMarketHistory>? history = null;
            if (_historyFetcher is not null)
            {
                var days = SelectedHistoryTimeRange.Days > 0 ? SelectedHistoryTimeRange.Days : 365;
                history = await _historyFetcher(
                        entry.UniqueName,
                        activeLocationParams,
                        SelectedQuality.Quality,
                        _clock().UtcDateTime.AddDays(-days),
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            await RunOnUiAsync(() =>
            {
                if (ReferenceEquals(_selectedEntry, entry))
                {
                    ApplyMarketData(prices, history, _clock().UtcDateTime);
                }
            }).ConfigureAwait(false);

            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return false;
        }
        finally
        {
            await RunOnUiAsync(() => IsBusy = false).ConfigureAwait(false);
        }
    }

    public void SortBy(string column)
    {
        if (string.Equals(_sortColumn, column, StringComparison.Ordinal))
        {
            _sortAscending = !_sortAscending;
        }
        else
        {
            _sortColumn = column;
            _sortAscending = true;
        }

        RebuildMarketProjections();
    }

    public CurrentAlertActivationResult TogglePriceAlert()
    {
        if (_selectedEntry is null)
        {
            return CurrentAlertActivationResult.ItemNotFound;
        }

        var nextActive = !IsPriceAlertActive;
        var threshold = ParseUlong(PriceAlertThresholdText);
        var maxAge = ParseUint(PriceAlertMaximumPriceAgeMinutesText);
        var result = _alertController.SetPriceAlert(
            _selectedEntry.UniqueName,
            nextActive,
            threshold,
            maxAge,
            IsAlertSoundEnabled);
        ApplyAlertResult(result);
        return result;
    }

    public CurrentAlertActivationResult ToggleAvailabilityAlert()
    {
        if (_selectedEntry is null)
        {
            return CurrentAlertActivationResult.ItemNotFound;
        }

        var nextActive = !IsAvailabilityAlertActive;
        var maxAge = ParseUint(AvailabilityAlertMaximumPriceAgeMinutesText);
        var result = _alertController.SetAvailabilityAlert(
            _selectedEntry.UniqueName,
            nextActive,
            maxAge,
            IsAlertSoundEnabled);
        ApplyAlertResult(result);
        return result;
    }

    public CurrentAlertActivationResult ToggleBlackMarketBuyOrderAlert()
    {
        if (_selectedEntry is null)
        {
            return CurrentAlertActivationResult.ItemNotFound;
        }

        var nextActive = !IsBlackMarketBuyOrderAlertActive;
        var minBuyOrder = ParseUlong(BlackMarketBuyOrderAlertThresholdText);
        var maxAge = ParseUint(BlackMarketAlertMaximumPriceAgeMinutesText);
        var result = _alertController.SetBlackMarketBuyOrderAlert(
            _selectedEntry.UniqueName,
            nextActive,
            minBuyOrder,
            maxAge,
            IsAlertSoundEnabled);
        ApplyAlertResult(result);
        return result;
    }

    public async Task<IReadOnlyList<CurrentTriggeredAlertEvent<CurrentItemUserDataItem>>> EvaluateAllActiveAlertsAsync(
        CancellationToken cancellationToken = default)
    {
        if (_priceFetcher is null || _alertController.ActiveAlertCount == 0)
        {
            return [];
        }

        var activeNames = _alertController.ExportSaveObjects()
            .Select(x => x.UniqueName)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (activeNames.Length == 0)
        {
            return [];
        }

        var allLocationParams = LocationFilters
            .Select(f => ItemWindowMarketService.GetApiLocationParameter(f.Location))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var triggeredAll = new List<CurrentTriggeredAlertEvent<CurrentItemUserDataItem>>();
        var nowUtc = _clock().UtcDateTime;
        foreach (var uniqueName in activeNames)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyList<ItemWindowMarketPrice> responses;
            try
            {
                responses = await _priceFetcher(uniqueName, allLocationParams, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                continue;
            }

            var quotes = responses
                .Select(r => new CurrentAlertMarketQuote(
                    r.City ?? string.Empty,
                    string.Equals(r.City, "Black Market", StringComparison.OrdinalIgnoreCase),
                    r.SellPriceMin,
                    r.SellPriceMinDate,
                    r.BuyPriceMax,
                    r.BuyPriceMaxDate))
                .ToArray();
            var triggered = _alertController.EvaluateMarketQuotes(uniqueName, quotes, nowUtc);
            if (triggered.Count > 0)
            {
                triggeredAll.AddRange(triggered);
            }
        }

        if (triggeredAll.Count > 0)
        {
            var last = triggeredAll[^1];
            await RunOnUiAsync(() =>
            {
                LastTriggeredAlertSummary = $"{last.AlertType}: {last.Quote.City} ({last.Quote.SellPriceMin:N0} / {last.Quote.BuyPriceMax:N0})";
                SyncMonitoringStateFromController();
            }).ConfigureAwait(false);
        }

        return triggeredAll;
    }

    public IReadOnlyList<CurrentTriggeredAlertEvent<CurrentItemUserDataItem>> EvaluateLiveQuotes(
        IReadOnlyCollection<CurrentAlertMarketQuote> quotes,
        DateTime? referenceTimeUtc = null)
    {
        if (_selectedEntry is null)
        {
            return [];
        }

        var triggered = _alertController.EvaluateMarketQuotes(
            _selectedEntry.UniqueName,
            quotes,
            referenceTimeUtc ?? _clock().UtcDateTime);
        if (triggered.Count > 0)
        {
            var last = triggered[^1];
            LastTriggeredAlertSummary = $"{last.AlertType}: {last.Quote.City} ({last.Quote.SellPriceMin:N0} / {last.Quote.BuyPriceMax:N0})";
            SyncMonitoringStateFromController();
        }

        return triggered;
    }

    private CurrentItemAlertController<CurrentItemUserDataItem> CreateAlertController()
    {
        return new CurrentItemAlertController<CurrentItemUserDataItem>(
            resolveItem: uniqueName => _userDataCatalog.Resolve(uniqueName),
            getUniqueName: item => item.Metadata.UniqueName,
            isBlackMarketEligible: item => IsItemBlackMarketEligible(item.Metadata),
            onSave: alerts =>
            {
                if (_alertStore is not null)
                {
                    _ = _alertStore.SaveAsync(alerts, _cancellationToken);
                }
            },
            onStateChanged: _ => AlertStatesChanged?.Invoke(),
            onTriggered: ev => AlertTriggered?.Invoke(ev));
    }

    private void ApplyAlertResult(CurrentAlertActivationResult result)
    {
        MonitoringErrorText = result switch
        {
            CurrentAlertActivationResult.Success => string.Empty,
            CurrentAlertActivationResult.InvalidPriceThreshold => _translations.Translate("PRICE_LIMIT") + ": > 0",
            CurrentAlertActivationResult.InvalidMaximumPriceAge => _translations.Translate("MAXIMUM_PRICE_AGE") + ": > 0",
            CurrentAlertActivationResult.MaximumActiveAlertsReached =>
                $"Maximum active alerts reached ({CurrentAlertUserDataSequence.MaximumSimultaneousAlerts}).",
            CurrentAlertActivationResult.ItemNotBlackMarketEligible =>
                "Item is not eligible for Black Market buy order monitoring.",
            _ => _translations.Translate("ERROR_GENERAL_ERROR")
        };

        SyncMonitoringStateFromController();
    }

    private void SyncMonitoringStateFromController()
    {
        var item = _selectedEntry is not null
            ? _userDataCatalog.Resolve(_selectedEntry.UniqueName)
            : null;
        if (item is not null)
        {
            IsPriceAlertActive = _alertController.IsPriceAlertActive(_selectedEntry!.UniqueName);
            IsAvailabilityAlertActive = _alertController.IsAvailabilityAlertActive(_selectedEntry.UniqueName);
            IsBlackMarketBuyOrderAlertActive = _alertController.IsBlackMarketBuyOrderAlertActive(_selectedEntry.UniqueName);
            _isAlertSoundEnabled = item.IsAlertSoundEnabled;
            if (item.AlertModeMinSellPriceIsUndercutPrice > 0)
            {
                PriceAlertThresholdText = item.AlertModeMinSellPriceIsUndercutPrice.ToString(CultureInfo.InvariantCulture);
            }

            PriceAlertMaximumPriceAgeMinutesText = item.PriceAlertMaximumPriceAgeMinutes.ToString(CultureInfo.InvariantCulture);
            AvailabilityAlertMaximumPriceAgeMinutesText = item.AvailabilityAlertMaximumPriceAgeMinutes.ToString(CultureInfo.InvariantCulture);
            if (item.BlackMarketBuyOrderAlertThreshold > 0)
            {
                BlackMarketBuyOrderAlertThresholdText = item.BlackMarketBuyOrderAlertThreshold.ToString(CultureInfo.InvariantCulture);
            }

            BlackMarketAlertMaximumPriceAgeMinutesText = item.BlackMarketAlertMaximumPriceAgeMinutes.ToString(CultureInfo.InvariantCulture);
            OnPropertyChanged(nameof(IsAlertSoundEnabled));
        }
        else
        {
            IsPriceAlertActive = false;
            IsAvailabilityAlertActive = false;
            IsBlackMarketBuyOrderAlertActive = false;
        }

        OnPropertyChanged(nameof(ActiveAlertsCount));
        OnPropertyChanged(nameof(ActiveAlertsCountText));
    }

    private void OnLocationFilterChanged()
    {
        RebuildMarketProjections();
        RebuildHistoryChart();
    }

    private void RebuildMarketProjections()
    {
        MainPrices.Clear();
        QualityPrices.Clear();

        var filterStates = LocationFilters
            .Select(f => new ItemWindowLocationFilterState(f.Location, f.IsChecked))
            .ToArray();

        var snapshot = ItemWindowMarketService.CreateSnapshot(
            [],
            _rawPrices,
            filterStates,
            SelectedQuality.Quality);

        var mainRows = snapshot.MainPrices
            .Where(p => p.IsVisible)
            .Select(p => new ItemDetailsMainPriceRowViewModel(
                Location: p.Location,
                LocationName: ItemWindowMarketService.GetDisplayName(p.Location),
                LocationBrush: ResolveCityBrush(p.Location),
                SellPriceMin: p.Price.SellPriceMin,
                SellPriceMinText: FormatSilver(p.Price.SellPriceMin),
                SellPriceMinDate: p.Price.SellPriceMinDate,
                SellPriceMinDateText: FormatDate(p.Price.SellPriceMinDate),
                IsBestSellMin: p.IsBestSellMinPrice,
                SellPriceMax: p.Price.SellPriceMax,
                SellPriceMaxText: FormatSilver(p.Price.SellPriceMax),
                SellPriceMaxDate: p.Price.SellPriceMaxDate,
                SellPriceMaxDateText: FormatDate(p.Price.SellPriceMaxDate),
                BuyPriceMin: p.Price.BuyPriceMin,
                BuyPriceMinText: FormatSilver(p.Price.BuyPriceMin),
                BuyPriceMinDate: p.Price.BuyPriceMinDate,
                BuyPriceMinDateText: FormatDate(p.Price.BuyPriceMinDate),
                BuyPriceMax: p.Price.BuyPriceMax,
                BuyPriceMaxText: FormatSilver(p.Price.BuyPriceMax),
                BuyPriceMaxDate: p.Price.BuyPriceMaxDate,
                BuyPriceMaxDateText: FormatDate(p.Price.BuyPriceMaxDate),
                IsBestBuyMax: p.IsBestBuyMaxPrice));

        mainRows = (_sortColumn, _sortAscending) switch
        {
            ("SellPriceMin", true) => mainRows.OrderBy(r => r.SellPriceMin == 0 ? ulong.MaxValue : r.SellPriceMin),
            ("SellPriceMin", false) => mainRows.OrderByDescending(r => r.SellPriceMin),
            ("SellPriceMax", true) => mainRows.OrderBy(r => r.SellPriceMax),
            ("SellPriceMax", false) => mainRows.OrderByDescending(r => r.SellPriceMax),
            ("BuyPriceMin", true) => mainRows.OrderBy(r => r.BuyPriceMin),
            ("BuyPriceMin", false) => mainRows.OrderByDescending(r => r.BuyPriceMin),
            ("BuyPriceMax", true) => mainRows.OrderBy(r => r.BuyPriceMax),
            ("BuyPriceMax", false) => mainRows.OrderByDescending(r => r.BuyPriceMax),
            (_, false) => mainRows.OrderByDescending(r => r.LocationName, StringComparer.CurrentCultureIgnoreCase),
            _ => mainRows.OrderBy(r => r.LocationName, StringComparer.CurrentCultureIgnoreCase)
        };

        foreach (var row in mainRows)
        {
            MainPrices.Add(row);
        }

        foreach (var q in snapshot.QualityPrices.Where(x => x.IsVisible))
        {
            ulong GetVal(ItemWindowQuality quality) =>
                q.Prices.TryGetValue(quality, out var pt) ? pt.SellPriceMin : 0;

            var n = GetVal(ItemWindowQuality.Normal);
            var g = GetVal(ItemWindowQuality.Good);
            var o = GetVal(ItemWindowQuality.Outstanding);
            var e = GetVal(ItemWindowQuality.Excellent);
            var m = GetVal(ItemWindowQuality.Masterpiece);

            QualityPrices.Add(new ItemDetailsQualityPriceRowViewModel(
                Location: q.Location,
                LocationName: q.DisplayName,
                LocationBrush: ResolveCityBrush(q.Location),
                NormalText: FormatSilver(n),
                GoodText: FormatSilver(g),
                OutstandingText: FormatSilver(o),
                ExcellentText: FormatSilver(e),
                MasterpieceText: FormatSilver(m),
                NormalRealMoneyText: FormatRealMoney(n),
                GoodRealMoneyText: FormatRealMoney(g),
                OutstandingRealMoneyText: FormatRealMoney(o),
                ExcellentRealMoneyText: FormatRealMoney(e),
                MasterpieceRealMoneyText: FormatRealMoney(m)));
        }
    }

    private void RebuildHistoryChart()
    {
        var enabledLocations = LocationFilters
            .Where(f => f.IsChecked)
            .Select(f => f.Location)
            .ToHashSet();

        var utcNow = _clock().UtcDateTime;
        var days = SelectedHistoryTimeRange.Days;
        var filteredHistories = _rawHistory
            .Where(h => h.QualityLevel == (int) SelectedQuality.Quality || h.QualityLevel <= 0)
            .Where(h => enabledLocations.Contains(ItemWindowMarketService.ResolveLocation(h.Location)))
            .Select(h => (
                Location: ItemWindowMarketService.ResolveLocation(h.Location),
                Name: ItemWindowMarketService.GetDisplayName(ItemWindowMarketService.ResolveLocation(h.Location)),
                Points: CurrentHistoryTimeRange.FilterPoints(h.Data, days, utcNow)))
            .Where(x => x.Points.Count > 0)
            .ToArray();

        if (filteredHistories.Length == 0)
        {
            ResetHistoryChart();
            return;
        }

        var allDates = filteredHistories
            .SelectMany(x => x.Points.Select(p => p.Timestamp.Date))
            .Distinct()
            .OrderBy(d => d)
            .ToArray();
        var labels = allDates.Select(d => d.ToString("MM/dd", CultureInfo.InvariantCulture)).ToArray();

        var series = new ObservableCollection<ISeries>();
        foreach (var entry in filteredHistories)
        {
            var byDate = entry.Points
                .GroupBy(p => p.Timestamp.Date)
                .ToDictionary(g => g.Key, g => g.Average(p => (double) p.AveragePrice));
            var values = allDates
                .Select(d => byDate.TryGetValue(d, out var avg) ? (double?) avg : null)
                .ToArray();
            var color = ResolveCitySkColor(entry.Location);

            series.Add(new LineSeries<double?>
            {
                Name = entry.Name,
                Values = values,
                Fill = null,
                Stroke = new SolidColorPaint(color, 2),
                GeometrySize = 4,
                GeometryStroke = new SolidColorPaint(color, 2),
                YToolTipLabelFormatter = point =>
                    Math.Round(point.Coordinate.PrimaryValue).ToString("N0", CultureInfo.CurrentCulture)
            });
        }

        HistorySeries = series;
        HistoryXAxes =
        [
            new Axis
            {
                Labels = labels,
                LabelsRotation = 15,
                LabelsPaint = new SolidColorPaint(new SKColor(0x9A, 0xA5, 0xB1)),
                TextSize = 11
            }
        ];
    }

    private void ResetHistoryChart()
    {
        HistorySeries = [];
        HistoryXAxes =
        [
            new Axis
            {
                Labels = [],
                LabelsPaint = new SolidColorPaint(new SKColor(0x9A, 0xA5, 0xB1)),
                TextSize = 11
            }
        ];
    }

    private void RefreshInformationTab()
    {
        ItemStats.Clear();
        ActiveSpells.Clear();
        PassiveSpells.Clear();

        if (_selectedEntry is not null)
        {
            var metadata = ResolveMetadataFor(_selectedEntry);
            if (metadata is not null)
            {
                var stats = _informationResolver.GetStats(metadata, _selectedEntry.EnchantmentLevel);
                var maxValue = stats.Count > 0 ? Math.Max(1d, stats.Max(s => s.Value)) : 1d;
                foreach (var stat in stats.Where(s => s.Value > 0d))
                {
                    var translated = _translations.Translate(stat.TranslationKey);
                    var label = string.Equals(translated, stat.TranslationKey, StringComparison.Ordinal)
                        ? stat.FallbackName
                        : translated;
                    var pct = Math.Clamp(stat.Value / maxValue * 100d, 4d, 100d);
                    ItemStats.Add(new ItemDetailsStatRowViewModel(
                        label,
                        stat.Value.ToString("0.##", _translations.Culture),
                        pct));
                }

                var resolvedSpells = _informationResolver.GetSpells(metadata, _selectedEntry.EnchantmentLevel);
                foreach (var spellName in resolvedSpells.ActiveSpellUniqueNames)
                {
                    ActiveSpells.Add(BuildSpellCard(spellName, "activespell"));
                }

                foreach (var spellName in resolvedSpells.PassiveSpellUniqueNames)
                {
                    PassiveSpells.Add(BuildSpellCard(spellName, "passivespell"));
                }
            }
        }

        OnPropertyChanged(nameof(HasItemStats));
        OnPropertyChanged(nameof(HasActiveSpells));
        OnPropertyChanged(nameof(HasPassiveSpells));
        OnPropertyChanged(nameof(HasAnySpells));
    }

    private CurrentItemDetailsMetadata? ResolveMetadataFor(ItemCatalogEntry entry)
    {
        // Try exact lookup first, then base name without @enchantment
        var resolved = TryGetMetadata(entry.UniqueName);
        if (resolved is not null)
        {
            return resolved;
        }

        var atIndex = entry.UniqueName.IndexOf('@', StringComparison.Ordinal);
        return atIndex > 0 ? TryGetMetadata(entry.UniqueName[..atIndex]) : null;
    }

    private readonly Dictionary<string, CurrentItemDetailsMetadata> _metadataIndex =
        new(StringComparer.Ordinal);

    public void RegisterDetailsMetadata(IEnumerable<CurrentItemDetailsMetadata> metadata)
    {
        _metadataIndex.Clear();
        var list = (metadata ?? []).ToArray();
        foreach (var item in list)
        {
            if (!string.IsNullOrWhiteSpace(item.UniqueName))
            {
                _metadataIndex[item.UniqueName] = item;
            }
        }

        _informationResolver = new CurrentItemInformationResolver(list);
        if (_selectedEntry is not null)
        {
            RefreshInformationTab();
        }
    }

    public void ReleaseTransientCatalogForMemory()
    {
        _metadataIndex.Clear();
        _metadataIndex.TrimExcess();
        _informationResolver = new CurrentItemInformationResolver([]);
        SelectItem(null);
    }

    private CurrentItemDetailsMetadata? TryGetMetadata(string uniqueName) =>
        _metadataIndex.TryGetValue(uniqueName, out var meta) ? meta : null;

    private ItemDetailsSpellCardViewModel BuildSpellCard(string uniqueName, string spellKind)
    {
        var entry = _spellCatalog.GetByUniqueNameOrDefault(uniqueName);
        var name = entry is not null
            ? _spellCatalog.ResolveLocalizedName(uniqueName, _translations.Translate)
            : uniqueName;
        var rawDescription = entry is not null
            ? _spellCatalog.ResolveLocalizedDescription(uniqueName, _translations.Translate)
            : string.Empty;
        var plain = CurrentItemSpellParser.ParsePlainDescription(rawDescription);
        var segments = CurrentItemSpellParser.ParseDescriptionSegments(rawDescription);
        var typeKeys = CurrentItemSpellParser.ExtractSpellTypeKeys(
            uiType: null,
            category: entry?.Category,
            spellKind: spellKind,
            localizedDescription: rawDescription);

        var badges = typeKeys.Select(key =>
        {
            var brush = key switch
            {
                "damage" => SpellDamageBrush,
                "heal" => SpellHealBrush,
                "buff" => SpellBuffBrush,
                "debuff" => SpellDebuffBrush,
                "crowdcontrol" => SpellCcBrush,
                "movement" => SpellMoveBrush,
                "passive" => SpellPassiveBrush,
                _ => SpellDefaultBrush
            };
            var label = CultureInfo.CurrentCulture.TextInfo.ToTitleCase(key);
            return new ItemDetailsSpellBadgeViewModel(label, brush, brush);
        }).ToArray();

        return new ItemDetailsSpellCardViewModel(
            UniqueName: uniqueName,
            Name: string.IsNullOrWhiteSpace(name) ? uniqueName : name,
            PlainDescription: plain,
            Segments: segments,
            TypeBadges: badges);
    }

    private async Task AwaitIconAsync(ItemCatalogEntry entry, Task<IImage?> loadTask, CancellationToken cancellationToken)
    {
        try
        {
            var image = await loadTask.ConfigureAwait(false);
            if (image is not null && !cancellationToken.IsCancellationRequested)
            {
                await RunOnUiAsync(() =>
                {
                    if (ReferenceEquals(_selectedEntry, entry))
                    {
                        Icon = image;
                    }
                }).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private string FormatSilver(ulong value) =>
        value > 0 ? value.ToString("N0", _translations.Culture) : "-";

    private string FormatRealMoney(ulong silverValue) =>
        silverValue > 0 && _silverPerUsd > 0d
            ? $"${silverValue / _silverPerUsd:N2}"
            : "-";

    private string FormatDate(DateTime utcDate) =>
        utcDate > DateTime.MinValue
            ? utcDate.ToLocalTime().ToString("g", _translations.Culture)
            : "-";

    private string FormatCategory(string? category)
    {
        if (string.IsNullOrWhiteSpace(category))
        {
            return "-";
        }

        var key = "@MARKETPLACEGUI_ROLLOUT_SHOPCATEGORY_" + category.ToUpperInvariant();
        var translated = _translations.Translate(key);
        return string.Equals(translated, key, StringComparison.Ordinal)
            ? CultureInfo.CurrentCulture.TextInfo.ToTitleCase(category.Replace('_', ' '))
            : translated;
    }

    private static string FormatOrDash(string? value) =>
        string.IsNullOrWhiteSpace(value) ? "-" : value;

    private static ulong ParseUlong(string? text) =>
        ulong.TryParse(text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : 0;

    private static uint ParseUint(string? text) =>
        uint.TryParse(text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : 0;

    private static bool IsItemBlackMarketEligible(ItemCatalogEntry? entry)
    {
        if (entry is null)
        {
            return false;
        }

        return entry.ItemType is ItemCatalogType.Weapon
            or ItemCatalogType.Equipment
            or ItemCatalogType.TransformationWeapon;
    }

    private static SKColor ResolveCitySkColor(ItemWindowMarketLocation location) => location switch
    {
        ItemWindowMarketLocation.CaerleonMarket => new SKColor(0xE2, 0x5B, 0x5B),
        ItemWindowMarketLocation.BlackMarket => new SKColor(0xC0, 0x84, 0xFC),
        ItemWindowMarketLocation.ThetfordMarket or ItemWindowMarketLocation.ThetfordPortal => new SKColor(0xA8, 0x55, 0xF7),
        ItemWindowMarketLocation.FortSterlingMarket or ItemWindowMarketLocation.FortSterlingPortal => new SKColor(0xE2, 0xE8, 0xF0),
        ItemWindowMarketLocation.LymhurstMarket or ItemWindowMarketLocation.LymhurstPortal => new SKColor(0x4A, 0xDE, 0x80),
        ItemWindowMarketLocation.BridgewatchMarket or ItemWindowMarketLocation.BridgewatchPortal => new SKColor(0xFB, 0x92, 0x3C),
        ItemWindowMarketLocation.MartlockMarket or ItemWindowMarketLocation.MartlockPortal => new SKColor(0x60, 0xA5, 0xFA),
        ItemWindowMarketLocation.BrecilienMarket => new SKColor(0x2D, 0xD4, 0xBF),
        _ => new SKColor(0xCB, 0xD4, 0xDC)
    };

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<ItemWindowMarketLocation, IBrush> CityBrushCache = new();

    private static IBrush ResolveCityBrush(ItemWindowMarketLocation location)
    {
        return CityBrushCache.GetOrAdd(location, static loc =>
        {
            var c = ResolveCitySkColor(loc);
            return new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Color.FromRgb(c.Red, c.Green, c.Blue));
        });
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
}
