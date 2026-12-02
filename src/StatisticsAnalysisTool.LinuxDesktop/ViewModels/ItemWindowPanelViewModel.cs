using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using Avalonia.Media;
using LiveChartsCore;
using LiveChartsCore.Defaults;
using LiveChartsCore.SkiaSharpView;
using StatisticsAnalysisTool.ApplicationCore.Items;
using StatisticsAnalysisTool.LinuxDesktop.Services;

namespace StatisticsAnalysisTool.LinuxDesktop.ViewModels;

internal sealed record ItemWindowQualityOption(
    ItemWindowQuality Value,
    string Name);

internal sealed record ItemWindowMainPriceRow(
    string Location,
    string SellMin,
    string SellMinDate,
    string SellMax,
    string SellMaxDate,
    string BuyMin,
    string BuyMinDate,
    string BuyMax,
    string BuyMaxDate,
    bool IsBestSell,
    bool IsBestBuy);

internal sealed record ItemWindowQualityPriceRow(
    string Location,
    string Normal,
    string Good,
    string Outstanding,
    string Excellent,
    string Masterpiece);

internal sealed class ItemWindowLocationFilterViewModel :
    INotifyPropertyChanged
{
    private bool _isChecked;
    private readonly Func<Task> _changed;

    public ItemWindowLocationFilterViewModel(
        ItemWindowLocationFilter filter,
        Func<Task> changed)
    {
        Location = filter.Location;
        Name = filter.DisplayName;
        _isChecked = filter.IsChecked;
        _changed = changed;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public ItemWindowMarketLocation Location { get; }
    public string Name { get; }

    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            if (_isChecked == value)
            {
                return;
            }

            _isChecked = value;
            PropertyChanged?.Invoke(
                this,
                new PropertyChangedEventArgs(nameof(IsChecked)));
            _ = _changed();
        }
    }
}

internal sealed class ItemWindowPanelViewModel : INotifyPropertyChanged
{
    private readonly ItemWindowDesktopSession _session;
    private readonly DashboardTranslations _translations;
    private readonly Func<object?, Task> _copy;
    private bool _synchronizingLocations;
    private ItemWindowQualityOption _selectedMainQuality = null!;
    private ItemWindowQualityOption _selectedHistoryQuality = null!;
    private int _selectedTabIndex;
    private IImage _itemImage;

    public ItemWindowPanelViewModel(
        ItemWindowDesktopSession session,
        DashboardTranslations translations,
        IImage itemImage,
        Func<object?, Task> copy)
    {
        _session = session;
        _translations = translations;
        _copy = copy;
        _itemImage = itemImage;
        TitleName = session.Item.GetLocalizedName(translations.CultureName);
        ItemTierLevel = session.Item.TierLevel;
        QualityOptions =
        [
            new(ItemWindowQuality.Normal, translations.Translate("NORMAL")),
            new(ItemWindowQuality.Good, translations.Translate("GOOD")),
            new(ItemWindowQuality.Outstanding,
                translations.Translate("OUTSTANDING")),
            new(ItemWindowQuality.Excellent,
                translations.Translate("EXCELLENT")),
            new(ItemWindowQuality.Masterpiece,
                translations.Translate("MASTERPIECE"))
        ];
        RefreshFromRuntime();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public Guid SessionId => _session.Id;
    public IImage ItemImage
    {
        get => _itemImage;
        private set => SetField(ref _itemImage, value);
    }
    public string TitleName { get; }
    public string ItemTierLevel { get; }
    public string MainTabTitle => _translations.Translate("MAIN");
    public string QualityTabTitle => _translations.Translate("QUALITY");
    public string HistoryTabTitle => _translations.Translate("HISTORY");
    public string RealMoneyTabTitle =>
        _translations.Translate("REAL_MONEY_PRICE");
    public string InformationTabTitle =>
        _translations.Translate("INFORMATION");
    public string ItemWindowText => T("ITEM_WINDOW");
    public string LocationText => T("LOCATION");
    public string CityText => T("CITY");
    public string SellPriceMinText => T("SELL_PRICE_MIN");
    public string SellPriceMinDateText => T("SELL_PRICE_MIN_DATE");
    public string SellPriceMaxText => T("SELL_PRICE_MAX");
    public string SellPriceMaxDateText => T("SELL_PRICE_MAX_DATE");
    public string BuyPriceMinText => T("BUY_PRICE_MIN");
    public string BuyPriceMinDateText => T("BUY_PRICE_MIN_DATE");
    public string BuyPriceMaxText => T("BUY_PRICE_MAX");
    public string BuyPriceMaxDateText => T("BUY_PRICE_MAX_DATE");
    public string NormalText => T("NORMAL");
    public string GoodText => T("GOOD");
    public string OutstandingText => T("OUTSTANDING");
    public string ExcellentText => T("EXCELLENT");
    public string MasterpieceText => T("MASTERPIECE");
    public string ShopCategoryText => $"{T("SHOP_CATEGORY")}:";
    public string ShopSubCategoryText => $"{T("SHOP_SUB_CATEGORY")}:";
    public string DurabilityText => $"{T("DURABILITY")}:";
    public string CanBeOverchargedText => $"{T("CAN_BE_OVERCHARGED")}:";
    public string ShowInMarketplaceText => $"{T("SHOW_IN_MARKET_PLACE")}:";
    public string WeightText => $"{T("WEIGHT")}:";
    public string QualityTooltipText => T("TAB_ALL_QUALITY_TOOLTIP_DESCRIPTION");
    public IReadOnlyList<ItemWindowQualityOption> QualityOptions { get; }
    public string LocationFilterSummary => LocationText;
    public ObservableCollection<ItemWindowLocationFilterViewModel>
        LocationFilters { get; } = [];
    public ObservableCollection<ItemWindowMainPriceRow> MainPrices { get; } = [];
    public ObservableCollection<ItemWindowQualityPriceRow> QualityPrices
        { get; } = [];
    public ObservableCollection<ItemWindowQualityPriceRow> RealMoneyPrices
        { get; } = [];
    public ObservableCollection<ISeries> HistorySeries { get; } = [];
    public Axis[] HistoryXAxes { get; private set; } = [new Axis()];
    public ItemWindowInformationProjection Information { get; private set; } =
        ItemWindowInformationService.Create(null);
    public string RefreshTooltip { get; private set; } = string.Empty;
    public bool IsRefreshing { get; private set; }
    public bool IsAutomaticRefreshActive { get; private set; }
    public bool HasError { get; private set; }
    public string ErrorText { get; private set; } = string.Empty;

    public int SelectedTabIndex
    {
        get => _selectedTabIndex;
        set => SetField(ref _selectedTabIndex, value);
    }

    public void SetItemImage(IImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        ItemImage = image;
    }

    public ItemWindowQualityOption SelectedMainQuality
    {
        get => _selectedMainQuality;
        set
        {
            if (value is null
                || !SetField(ref _selectedMainQuality, value))
            {
                return;
            }

            _ = SetMainQualityAsync(value.Value);
        }
    }

    public ItemWindowQualityOption SelectedHistoryQuality
    {
        get => _selectedHistoryQuality;
        set
        {
            if (value is null
                || !SetField(ref _selectedHistoryQuality, value))
            {
                return;
            }

            _ = SetHistoryQualityAsync(value.Value);
        }
    }

    public async Task ManualRefreshAsync(CancellationToken cancellationToken = default)
    {
        await _session.Runtime.RefreshMarketAsync(
            cancellationToken: cancellationToken);
        await _session.Runtime.RefreshHistoryAsync(
            cancellationToken: cancellationToken);
        RefreshFromRuntime();
    }

    public async Task ToggleAutomaticRefreshAsync(
        CancellationToken cancellationToken = default)
    {
        await _session.Runtime.SetAutomaticRefreshAsync(
            !_session.Runtime.Current.IsAutomaticRefreshActive,
            cancellationToken: cancellationToken);
        RefreshFromRuntime();
    }

    public async Task TickAsync(
        DateTimeOffset observedAt,
        CancellationToken cancellationToken = default)
    {
        var previous = _session.Runtime.Current;
        await _session.Runtime.RefreshIfDueAsync(
            _session.Runtime.Current.RefreshInterval,
            observedAt,
            cancellationToken);
        if (!ReferenceEquals(previous, _session.Runtime.Current))
        {
            RefreshFromRuntime();
        }
    }

    public Task CopyAsync(object? value) => _copy(value);

    public void RefreshFromRuntime()
    {
        var state = _session.Runtime.Current;
        SynchronizeLocations(state.LocationFilters);
        _selectedMainQuality = FindQuality(state.MainQuality);
        _selectedHistoryQuality = FindQuality(state.HistoryQuality);
        OnPropertyChanged(nameof(SelectedMainQuality));
        OnPropertyChanged(nameof(SelectedHistoryQuality));

        Replace(MainPrices, state.Prices.MainPrices
            .Where(row => row.IsVisible)
            .Select(row => new ItemWindowMainPriceRow(
                ItemWindowMarketService.GetDisplayName(row.Location),
                FormatPrice(row.Price.SellPriceMin),
                FormatDate(row.Price.SellPriceMinDate),
                FormatPrice(row.Price.SellPriceMax),
                FormatDate(row.Price.SellPriceMaxDate),
                FormatPrice(row.Price.BuyPriceMin),
                FormatDate(row.Price.BuyPriceMinDate),
                FormatPrice(row.Price.BuyPriceMax),
                FormatDate(row.Price.BuyPriceMaxDate),
                row.IsBestSellMinPrice,
                row.IsBestBuyMaxPrice)));
        Replace(QualityPrices, state.Prices.QualityPrices
            .Where(row => row.IsVisible)
            .Select(ToQualityRow));
        Replace(RealMoneyPrices, state.RealMoneyPrices
            .Where(row => row.IsVisible)
            .Select(row => new ItemWindowQualityPriceRow(
                row.DisplayName,
                Get(row.Prices, ItemWindowQuality.Normal),
                Get(row.Prices, ItemWindowQuality.Good),
                Get(row.Prices, ItemWindowQuality.Outstanding),
                Get(row.Prices, ItemWindowQuality.Excellent),
                Get(row.Prices, ItemWindowQuality.Masterpiece))));
        BuildHistory(state.History);
        Information = state.Information;
        RefreshTooltip = state.LastMarketRefresh is null
            ? $"{T("LAST_UPDATE")}: -"
            : $"{T("LAST_UPDATE")}: "
              + state.LastMarketRefresh.Value.ToLocalTime()
                  .ToString("G", _translations.Culture);
        IsRefreshing = state.IsRefreshInProgress;
        IsAutomaticRefreshActive = state.IsAutomaticRefreshActive;
        HasError = state.Error != ItemWindowRuntimeError.None;
        ErrorText = state.Error switch
        {
            ItemWindowRuntimeError.NoItemInformation =>
                T("ERROR_NO_ITEM_INFO"),
            ItemWindowRuntimeError.TooManyRequests =>
                T("TOO_MANY_REQUESTS_CLOSE_WINDOWS_OR_WAIT"),
            ItemWindowRuntimeError.GeneralError =>
                T("ERROR_GENERAL_ERROR"),
            _ => string.Empty
        };
        OnPropertyChanged(nameof(Information));
        OnPropertyChanged(nameof(RefreshTooltip));
        OnPropertyChanged(nameof(IsRefreshing));
        OnPropertyChanged(nameof(IsAutomaticRefreshActive));
        OnPropertyChanged(nameof(HasError));
        OnPropertyChanged(nameof(ErrorText));
    }

    private async Task LocationChangedAsync()
    {
        if (_synchronizingLocations)
        {
            return;
        }

        await _session.Runtime.SetLocationFiltersAsync(LocationFilters.Select(
            filter => new ItemWindowLocationFilterState(
                filter.Location,
                filter.IsChecked)));
        RefreshFromRuntime();
    }

    private async Task SetMainQualityAsync(ItemWindowQuality quality)
    {
        await _session.Runtime.SetMainQualityAsync(quality);
        RefreshFromRuntime();
    }

    private async Task SetHistoryQualityAsync(ItemWindowQuality quality)
    {
        await _session.Runtime.SetHistoryQualityAsync(quality);
        RefreshFromRuntime();
    }

    private void SynchronizeLocations(
        IReadOnlyList<ItemWindowLocationFilter> filters)
    {
        if (LocationFilters.Count == filters.Count
            && LocationFilters.Select(filter => filter.Location)
                .SequenceEqual(filters.Select(filter => filter.Location)))
        {
            return;
        }

        _synchronizingLocations = true;
        try
        {
            LocationFilters.Clear();
            foreach (var filter in filters)
            {
                LocationFilters.Add(new ItemWindowLocationFilterViewModel(
                    filter,
                    LocationChangedAsync));
            }
        }
        finally
        {
            _synchronizingLocations = false;
        }
    }

    private ItemWindowQualityPriceRow ToQualityRow(
        ItemWindowQualityPrice row) => new(
        row.DisplayName,
        FormatQuality(row, ItemWindowQuality.Normal),
        FormatQuality(row, ItemWindowQuality.Good),
        FormatQuality(row, ItemWindowQuality.Outstanding),
        FormatQuality(row, ItemWindowQuality.Excellent),
        FormatQuality(row, ItemWindowQuality.Masterpiece));

    private string FormatQuality(
        ItemWindowQualityPrice row,
        ItemWindowQuality quality) => row.Prices.TryGetValue(quality, out var point)
        ? FormatPrice(point.SellPriceMin)
        : "-";

    private void BuildHistory(ItemWindowHistoryProjection? history)
    {
        HistorySeries.Clear();
        if (history is null)
        {
            HistoryXAxes = [new Axis()];
            OnPropertyChanged(nameof(HistoryXAxes));
            return;
        }

        foreach (var series in history.Series)
        {
            HistorySeries.Add(new LineSeries<ObservablePoint>
            {
                Name = series.Name,
                Values = series.Points.Select(point =>
                    new ObservablePoint(point.X, point.AveragePrice)).ToArray(),
                GeometrySize = 4,
                LineSmoothness = 0,
                YToolTipLabelFormatter = point =>
                    Math.Round(point.Coordinate.PrimaryValue).ToString("N0", _translations.Culture)
            });
        }

        HistoryXAxes =
        [
            new Axis
            {
                Labels = history.Labels.ToArray(),
                LabelsRotation = history.LabelsRotation
            }
        ];
        OnPropertyChanged(nameof(HistoryXAxes));
    }

    private ItemWindowQualityOption FindQuality(ItemWindowQuality quality) =>
        QualityOptions.First(option => option.Value == quality);

    private string FormatPrice(ulong value) => value == 0
        ? "-"
        : value.ToString("N0", _translations.Culture);

    private string FormatDate(DateTime value) => value == default
        ? "-"
        : value.ToString("g", _translations.Culture);

    private static string Get(
        IReadOnlyDictionary<ItemWindowQuality, string> values,
        ItemWindowQuality quality) => values.TryGetValue(quality, out var value)
        ? value
        : "0";

    private string T(string key) => _translations.Translate(key);

    private static void Replace<T>(
        ObservableCollection<T> target,
        IEnumerable<T> values)
    {
        target.Clear();
        foreach (var value in values)
        {
            target.Add(value);
        }
    }

    private bool SetField<T>(ref T field, T value,
        [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(
            this,
            new PropertyChangedEventArgs(propertyName));
}
