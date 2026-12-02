using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using SkiaSharp;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Items;
using StatisticsAnalysisTool.ApplicationCore.Trade;
using StatisticsAnalysisTool.LinuxDesktop.Services;

namespace StatisticsAnalysisTool.LinuxDesktop.ViewModels;

internal enum TradePanelState
{
    Unavailable,
    Busy,
    Error,
    Empty,
    Populated,
    Filtered,
    Selected
}

internal enum TradeRowKind
{
    Unknown,
    MailBuyFinished,
    MailSellFinished,
    MailSellExpired,
    MailBuyExpired,
    InstantSell,
    InstantBuy,
    ManualSell,
    ManualBuy,
    Crafting,
    PlayerTradeIncoming,
    PlayerTradeOutgoing
}

internal enum TradeRowTemplateKind
{
    MailBuyExpired,
    MailBuyFinished,
    MailSellExpired,
    MailSellFinished,
    InstantSell,
    InstantBuy,
    ManualSell,
    ManualBuy,
    PlayerTrade,
    Crafting
}

internal enum TradeTimeOfDayChartMode
{
    Heatmap,
    HourlyBars
}

internal enum TradeTimeOfDayMetric
{
    NetProfit,
    AverageProfitPerTrade,
    TradeCount
}

internal sealed record TradeFilterOptionViewModel<T>(T Value, string Name);

internal sealed record TradeOverviewPeriodViewModel(
    TradeOverviewPeriod Period,
    string Name,
    long Sold,
    long Bought,
    long Tax,
    long NetProfit,
    string SoldText,
    string BoughtText,
    string TaxText,
    string NetProfitText);

internal sealed record TradeOverviewMetricValueViewModel(
    TradeOverviewPeriod Period,
    string Text,
    string Foreground);

internal sealed record TradeOverviewMetricViewModel(
    string Name,
    string Foreground,
    IReadOnlyList<TradeOverviewMetricValueViewModel> Values);

internal sealed record TradeMostExpensiveViewModel(
    long RecordId,
    string ItemUniqueName,
    string ItemName,
    string TierLevel,
    long Value,
    string ValueText,
    ItemCatalogEntry? Item,
    TradeItemImageViewModel Image);

internal sealed record TradeProfitTimePointViewModel(
    DateTime PeriodStart,
    DateTime PeriodEnd,
    double Sold,
    double Bought,
    double Tax,
    double NetProfit,
    double CumulativeNetProfit,
    double AverageProfitPerTrade,
    int TradeCount,
    string AxisLabel,
    string NetProfitText);

internal sealed record TradeTimeOfDayPointViewModel(
    int Hour,
    DayOfWeek? DayOfWeek,
    double Sold,
    double Bought,
    double Tax,
    double NetProfit,
    double AverageProfitPerTrade,
    int TradeCount,
    string HourLabel,
    string DayLabel,
    string Tooltip);

internal sealed record TradeRankingEntryViewModel(
    int Rank,
    string ItemUniqueName,
    string ItemName,
    string TierLevel,
    double NetProfit,
    double Roi,
    long SoldQuantity,
    long BoughtQuantity,
    int TradeCount,
    string HighlightText,
    ItemCatalogEntry? Item,
    TradeItemImageViewModel Image,
    string TransferQuantityPrefix)
{
    public string RankText => $"{Rank}.";

    public string HighlightColor => NetProfit < 0
        ? "#FA494C"
        : "#35DB6C";
}

internal sealed record TradeRankingViewModel(
    IReadOnlyList<TradeRankingEntryViewModel> Profit,
    IReadOnlyList<TradeRankingEntryViewModel> Loss,
    IReadOnlyList<TradeRankingEntryViewModel> Roi,
    IReadOnlyList<TradeRankingEntryViewModel> SoldVolume,
    IReadOnlyList<TradeRankingEntryViewModel> BoughtVolume);

internal sealed record TradeSettingsViewModel(
    bool IsTradeMonitoringActive,
    bool IsPlayerTradeMonitoringActive,
    bool IgnoreMailsWithZeroValues,
    int DeleteTradesOlderThanSpecifiedDays,
    double MarketTaxRate,
    double MarketTaxSetupRate);

internal sealed record TradeTextViewModel(
    string TradeOverview,
    string Diagrams,
    string TopItemRanking,
    string Search,
    string From,
    string To,
    string DeleteSelectedTrades,
    string SelectDeselectAll,
    string Reset,
    string Export,
    string ExportTradesAsCsv,
    string AddTradeManually,
    string Settings,
    string TradeMonitoringActive,
    string PlayerTradeMonitoringActive,
    string IgnoreMailsWithZeroValues,
    string MarketTaxRate,
    string MarketTaxSetupRate,
    string Description,
    string Value,
    string AddTrade,
    string CurrentCount,
    string TotalCount,
    string Sold,
    string Bought,
    string Tax,
    string NetProfit,
    string MostExpensiveSale,
    string MostExpensivePurchase,
    string ProfitOverTime,
    string ProfitByTimeOfDay,
    string TopTransferByProfit,
    string TopTransferByLoss,
    string TopItemsByRoi,
    string TopSoldItemsByVolume,
    string TopBoughtItemsByVolume,
    string TradeMonitoringDescription,
    string CostPerItem,
    string TotalDistanceFee,
    string SetupTax,
    string TotalCost,
    string TotalRevenue,
    string TotalIncomeWithoutTaxDeductions,
    string TotalCostWithoutAddedTaxes,
    string TotalPriceWithDeductedTaxes,
    string SelectToDelete,
    string Silver)
{
    public string Locations { get; init; } = "LOCATIONS";
    public string TradingActivityByLocation { get; init; } = "TRADING ACTIVITY BY LOCATION";
    public string Location { get; init; } = "LOCATION";
    public string Sales { get; init; } = "SALES";
    public string Purchases { get; init; } = "PURCHASES";
    public string Count { get; init; } = "COUNT";
    public string Margin { get; init; } = "MARGIN";
    public string TaxPaid { get; init; } = "TAX PAID";
    public string MostTradedCategory { get; init; } = "MOST TRADED CATEGORY";
    public string Volume { get; init; } = "VOLUME";
    public string Tier { get; init; } = "TIER";
    public string Enchantment { get; init; } = "ENCHANTMENT";
    public string PeriodComparisonTitle { get; init; } = "Period Comparison";
    public string PreviousPeriodLabel { get; init; } = "Previous";
}

internal sealed record TradeLocationStatisticsRowViewModel(
    TradeMarketLocation Location,
    string LocationName,
    string LocationColor,
    int SalesCount,
    string SalesCountText,
    double SalesValue,
    string SalesValueText,
    int PurchasesCount,
    string PurchasesCountText,
    double PurchasesValue,
    string PurchasesValueText,
    double NetProfit,
    string NetProfitText,
    string NetProfitColor,
    double Margin,
    string MarginText,
    string MarginColor,
    double TaxPaid,
    string TaxPaidText,
    string MostTradedCategory);

internal sealed record TradePeriodComparisonViewModel(
    long CurrentNetProfit,
    long PreviousNetProfit,
    long NetProfitDelta,
    string CurrentNetProfitText,
    string PreviousNetProfitText,
    string NetProfitDeltaText,
    string NetProfitDeltaColor,
    long CurrentVolume,
    long PreviousVolume,
    long VolumeDelta,
    string CurrentVolumeText,
    string PreviousVolumeText,
    string VolumeDeltaText,
    string VolumeDeltaColor);

internal sealed record TradeTimeRangePresetOptionViewModel(
    TradeTimeRangePreset Preset,
    string DisplayName,
    bool IsSelected);

internal sealed record TradeMultiSelectChipViewModel<T>(
    T Value,
    string DisplayName,
    bool IsSelected);

internal sealed record TradeRowMetricCellViewModel(
    string Text,
    double Width,
    string Foreground,
    bool ShowSilverIcon,
    string ToolTip);

internal sealed record TradeRowLayoutViewModel(
    TradeRowTemplateKind TemplateKind,
    bool ShowItemIcon,
    bool ShowSilverIcon,
    bool ShowManualSellIcon,
    bool ShowManualBuyIcon,
    string LeadText,
    string LeadColor,
    bool ShowStandardItemHeader,
    bool ShowExpiredItemHeader,
    bool ShowDescription,
    bool ShowPlayerSilverHeader,
    string QuantityText,
    string QuantityColor,
    string UsedQuantityText,
    string FromText,
    string AvailableQuantityText,
    string TierLevel,
    string ItemName,
    string Description,
    bool ShowPartner,
    string PartnerDirectionText,
    string PartnerName,
    string LocationName,
    string LocationColor,
    string SelectionToolTip,
    IReadOnlyList<TradeRowMetricCellViewModel> LabelCells,
    IReadOnlyList<TradeRowMetricCellViewModel> ValueCells);

internal sealed class TradeItemImageViewModel : INotifyPropertyChanged
{
    private readonly ItemCatalogEntry? _item;
    private readonly IImage? _fallbackIcon;
    private readonly Func<ItemCatalogEntry, CancellationToken, Task<IImage?>>? _resolver;
    private readonly CancellationToken _parentCancellationToken;
    private CancellationTokenSource? _activationCts;
    private bool _isActive;
    private IImage? _icon;

    public TradeItemImageViewModel(
        ItemCatalogEntry? item,
        IImage? fallbackIcon,
        Func<ItemCatalogEntry, CancellationToken, Task<IImage?>>? resolver,
        CancellationToken cancellationToken,
        bool deferLoad = false,
        IImage? initialIcon = null)
    {
        _item = item;
        _fallbackIcon = fallbackIcon;
        _resolver = resolver;
        _parentCancellationToken = cancellationToken;

        if (deferLoad)
        {
            _icon = initialIcon ?? fallbackIcon;
            return;
        }

        _isActive = true;
        if (item is not null && resolver is not null)
        {
            var loadTask = resolver(item, cancellationToken);
            if (loadTask.IsCompletedSuccessfully)
            {
                _icon = loadTask.Result ?? fallbackIcon;
                return;
            }

            _icon = fallbackIcon;
            _ = AwaitLoadAsync(loadTask, cancellationToken, generationCts: null);
            return;
        }

        _icon = fallbackIcon;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    internal bool HasLoadedIcon =>
        _icon is not null && !ReferenceEquals(_icon, _fallbackIcon);

    public IImage? Icon
    {
        get => _icon;
        private set
        {
            if (ReferenceEquals(_icon, value))
            {
                return;
            }

            _icon = value;
            PropertyChanged?.Invoke(
                this,
                new PropertyChangedEventArgs(nameof(Icon)));
        }
    }

    internal void Activate()
    {
        _isActive = true;
        if (_item is null || _resolver is null || HasLoadedIcon)
        {
            return;
        }

        _activationCts?.Cancel();
        _activationCts?.Dispose();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(
            _parentCancellationToken);
        _activationCts = cts;

        var loadTask = _resolver(_item, cts.Token);
        if (loadTask.IsCompletedSuccessfully)
        {
            Icon = loadTask.Result ?? _fallbackIcon;
            return;
        }

        _ = AwaitLoadAsync(loadTask, cts.Token, cts);
    }

    internal void Deactivate()
    {
        _isActive = false;
        _activationCts?.Cancel();
        _activationCts?.Dispose();
        _activationCts = null;
        Icon = _fallbackIcon;
    }

    private async Task AwaitLoadAsync(
        Task<IImage?> loadTask,
        CancellationToken cancellationToken,
        CancellationTokenSource? generationCts)
    {
        try
        {
            var image = await loadTask.ConfigureAwait(false);
            if (image is not null && !cancellationToken.IsCancellationRequested)
            {
                void Apply()
                {
                    if (!_isActive
                        || cancellationToken.IsCancellationRequested
                        || (generationCts is not null
                            && !ReferenceEquals(_activationCts, generationCts)))
                    {
                        return;
                    }

                    Icon = image;
                }

                if (Dispatcher.UIThread.CheckAccess())
                {
                    Apply();
                }
                else
                {
                    Dispatcher.UIThread.Post(Apply);
                }
            }
        }
        catch (OperationCanceledException) when (
            cancellationToken.IsCancellationRequested)
        {
        }
    }
}

internal sealed record TradeRowViewModel(
    long Id,
    TradeRecordType Type,
    TradeRowKind Kind,
    TradeMailType MailType,
    DateTime Timestamp,
    string TimestampText,
    string TypeDescription,
    string MailTypeDescription,
    string Description,
    TradeMarketLocation Location,
    string LocationName,
    string LocationColor,
    string TypeColor,
    bool IsSelected,
    int ItemIndex,
    string ItemUniqueName,
    string ItemName,
    string TierLevel,
    ItemCatalogEntry? Item,
    TradeItemImageViewModel Image,
    TradeRowLayoutViewModel Layout,
    int Quantity,
    int UsedQuantity,
    string DirectionText,
    string PartnerDirectionText,
    string PartnerName,
    bool IsSilver,
    string UnitPrice,
    string TotalPrice,
    string DistanceFee,
    string Tax,
    string SetupTax,
    string TotalWithAddedTaxes,
    string TotalWithDeductedTaxes,
    string Overpaid,
    bool HasDistanceFee,
    bool HasTaxes,
    double TaxRate,
    double TaxSetupRate);

internal sealed record TradePanelPresentation(
    TradePanelState State,
    TradeFeatureSnapshot Source,
    TradeTextViewModel Text,
    IReadOnlyList<TradeRowViewModel> Rows,
    IReadOnlyList<TradeOverviewPeriodViewModel> OverviewPeriods,
    IReadOnlyList<TradeOverviewMetricViewModel> OverviewMetrics,
    TradeMostExpensiveViewModel? MostExpensiveSale,
    TradeMostExpensiveViewModel? MostExpensivePurchase,
    IReadOnlyList<TradeProfitTimePointViewModel> ProfitOverTime,
    IReadOnlyList<TradeTimeOfDayPointViewModel> ProfitByTimeOfDayHeatmap,
    IReadOnlyList<TradeTimeOfDayPointViewModel> ProfitByTimeOfDayHourly,
    TradeRankingViewModel Rankings,
    TradeSettingsViewModel Settings,
    IReadOnlyList<TradeFilterOptionViewModel<int>> RetentionOptions,
    IReadOnlyList<TradeFilterOptionViewModel<int>> TierOptions,
    IReadOnlyList<TradeFilterOptionViewModel<int>> LevelOptions,
    IReadOnlyList<TradeFilterOptionViewModel<TradeMarketLocation>> LocationOptions,
    IReadOnlyList<TradeFilterOptionViewModel<TradeProfitTimeAggregation>> AggregationOptions,
    IReadOnlyList<TradeFilterOptionViewModel<TradeTimeOfDayChartMode>> TimeOfDayModeOptions,
    IReadOnlyList<TradeFilterOptionViewModel<TradeTimeOfDayMetric>> TimeOfDayMetricOptions,
    TradeTimeOfDayChartMode TimeOfDayMode,
    TradeTimeOfDayMetric TimeOfDayMetric,
    int CurrentCount,
    int TotalCount,
    int SelectedCount,
    string CountText,
    string? ErrorMessage,
    bool IsBusy,
    bool CanDeleteSelected,
    bool CanExport,
    bool CanReset,
    bool IsSelectAllActive,
    string? LastExportPath,
    int LastExportRecordCount,
    DateTimeOffset? LastExportedAt)
{
    public bool IsAvailable => Source.IsAvailable;
    public bool IsEmpty => Rows.Count == 0;
    public bool IsFiltered => CurrentCount != TotalCount;
    public bool HasSelection => SelectedCount > 0;
}

internal sealed class TradePanelViewModel : INotifyPropertyChanged
{
    private static readonly TradeOverviewPeriod[] OverviewOrder =
    [
        TradeOverviewPeriod.Today,
        TradeOverviewPeriod.ThisWeek,
        TradeOverviewPeriod.LastWeek,
        TradeOverviewPeriod.Month,
        TradeOverviewPeriod.LastMonth,
        TradeOverviewPeriod.Year,
        TradeOverviewPeriod.Total
    ];

    private readonly TradeFeatureAdapter _feature;
    private readonly DashboardTranslations _translations;
    private readonly Func<string, ItemCatalogEntry?> _itemResolver;
    private readonly Func<TradeMarketLocation, string> _locationResolver;
    private readonly IImage? _fallbackItemImage;
    private readonly Func<ItemCatalogEntry, CancellationToken, Task<IImage?>>?
        _itemImageResolver;
    private readonly CancellationToken _cancellationToken;
    private readonly Action<double>? _saveSplitterPosition;
    private readonly Action<TradeSettingsViewModel>? _saveSettings;
    private readonly string? _fixtureMode;
    private double _splitterPosition;
    private TradeTimeOfDayChartMode _timeOfDayMode =
        TradeTimeOfDayChartMode.Heatmap;
    private TradeTimeOfDayMetric _timeOfDayMetric =
        TradeTimeOfDayMetric.NetProfit;
    private ObservableCollection<ISeries> _profitOverTimeSeries = [];
    private Axis[] _profitOverTimeXAxes = [new Axis()];
    private Axis[] _profitOverTimeYAxes = [new Axis()];
    private ObservableCollection<ISeries> _profitByTimeOfDaySeries = [];
    private Axis[] _profitByTimeOfDayXAxes = [new Axis()];
    private Axis[] _profitByTimeOfDayYAxes = [new Axis()];
    private TradePanelPresentation _current;
    private int _filteringOperationCount;
    private TradeTimeRangePreset? _selectedTimeRangePreset = TradeTimeRangePreset.All;
    private string _locationSortColumn = "Activity";
    private bool _locationSortDescending = true;
    private IReadOnlyList<TradeLocationStatisticsRowViewModel> _locationStatistics = [];
    private TradePeriodComparisonViewModel _periodComparison = null!;
    private IReadOnlyList<TradeTimeRangePresetOptionViewModel> _timeRangePresets = [];
    private IReadOnlyList<TradeMultiSelectChipViewModel<int>> _tierFilterChips = [];
    private IReadOnlyList<TradeMultiSelectChipViewModel<int>> _enchantmentFilterChips = [];
    private IReadOnlyList<TradeMultiSelectChipViewModel<TradeMarketLocation>> _locationFilterChips = [];

    public TradePanelViewModel(
        TradeFeatureAdapter feature,
        DashboardTranslations translations,
        Func<string, ItemCatalogEntry?>? itemResolver = null,
        Func<TradeMarketLocation, string>? locationResolver = null,
        string? fixtureMode = null,
        double splitterPosition = 125,
        IImage? fallbackItemImage = null,
        Func<ItemCatalogEntry, CancellationToken, Task<IImage?>>?
            itemImageResolver = null,
        CancellationToken cancellationToken = default,
        Action<double>? saveSplitterPosition = null,
        Action<TradeSettingsViewModel>? saveSettings = null,
        int initialTabIndex = 0,
        bool showInformation = false)
    {
        _feature = feature ?? throw new ArgumentNullException(nameof(feature));
        _translations = translations
                        ?? throw new ArgumentNullException(nameof(translations));
        _itemResolver = itemResolver ?? (_ => null);
        _locationResolver = locationResolver ?? DefaultLocationName;
        _fixtureMode = string.IsNullOrWhiteSpace(fixtureMode)
            ? null
            : TradeFixtureData.NormalizeMode(fixtureMode);
        _splitterPosition = double.IsFinite(splitterPosition)
                            && splitterPosition > 0
            ? splitterPosition
            : 125;
        _fallbackItemImage = fallbackItemImage;
        _itemImageResolver = itemImageResolver;
        _cancellationToken = cancellationToken;
        _saveSplitterPosition = saveSplitterPosition;
        _saveSettings = saveSettings;
        InitialTabIndex = initialTabIndex is >= 0 and <= 4
            ? initialTabIndex
            : 0;
        IsInformationVisible = showInformation && InitialTabIndex == 2;
        ApplyInitialFixtureProjection();
        _current = CreatePresentation(_feature.Current);
        RebuildV10Extensions(_feature.Current);
        RefreshDiagramCharts();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public TradePanelPresentation Current
    {
        get => _current;
        private set
        {
            if (ReferenceEquals(_current, value))
            {
                return;
            }

            _current = value;
            RebuildV10Extensions(value.Source);
            RefreshDiagramCharts();
            if (Dispatcher.UIThread.CheckAccess())
            {
                RaisePresentationProperties();
            }
            else
            {
                Dispatcher.UIThread.Post(RaisePresentationProperties);
            }
        }
    }

    public IReadOnlyList<TradeLocationStatisticsRowViewModel> LocationStatistics =>
        _locationStatistics;
    public string LocationSortColumn => _locationSortColumn;
    public bool LocationSortDescending => _locationSortDescending;
    public TradePeriodComparisonViewModel PeriodComparison => _periodComparison;
    public IReadOnlyList<TradeTimeRangePresetOptionViewModel> TimeRangePresets =>
        _timeRangePresets;
    public TradeTimeRangePreset? SelectedTimeRangePreset => _selectedTimeRangePreset;
    public IReadOnlyList<TradeMultiSelectChipViewModel<int>> TierFilterChips =>
        _tierFilterChips;
    public IReadOnlyList<TradeMultiSelectChipViewModel<int>> EnchantmentFilterChips =>
        _enchantmentFilterChips;
    public IReadOnlyList<TradeMultiSelectChipViewModel<TradeMarketLocation>>
        LocationFilterChips => _locationFilterChips;

    public bool IsFixture => _fixtureMode is not null;
    public int InitialTabIndex { get; }
    private bool _isFilterCardExpanded;
    public bool IsFilterCardExpanded
    {
        get => _isFilterCardExpanded;
        set
        {
            if (_isFilterCardExpanded != value)
            {
                _isFilterCardExpanded = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(FilterCardGlyph));
            }
        }
    }
    public string FilterCardGlyph => IsFilterCardExpanded ? "\uF068" : "\uF067";
    public string TradeTrackingGlyph => Current.Settings.IsTradeMonitoringActive ? "\uF205" : "\uF204";
    public string TradeTrackingBrush => Current.Settings.IsTradeMonitoringActive ? "#3AA6E8" : "#E8EEF5";
    public string TradeTrackingStatusText => Current.Settings.IsTradeMonitoringActive
        ? _translations.TrackingIsActive
        : _translations.TrackingIsNotActive;
    public string TotalSalesSummaryText => OverviewPeriods.LastOrDefault()?.SoldText ?? "0";
    public string TotalPurchasesSummaryText => OverviewPeriods.LastOrDefault()?.BoughtText ?? "0";
    public string TradeVolumeSummaryText => PeriodComparison.CurrentVolumeText;
    public string NetProfitSummaryText => OverviewPeriods.LastOrDefault()?.NetProfitText ?? "0";
    public string NetProfitSummaryColor => (OverviewPeriods.LastOrDefault()?.NetProfit ?? 0) < 0 ? "#FC6163" : "#7BF0A4";
    public string NetProfitDeltaText => PeriodComparison.NetProfitDeltaText;
    public string VolumeDeltaText => PeriodComparison.VolumeDeltaText;
    public TradeTextViewModel Text => Current.Text;
    public IReadOnlyList<TradeRowViewModel> Rows => Current.Rows;
    public IReadOnlyList<TradeOverviewPeriodViewModel> OverviewPeriods =>
        Current.OverviewPeriods;
    public IReadOnlyList<TradeOverviewMetricViewModel> OverviewMetrics =>
        Current.OverviewMetrics;
    public TradeMostExpensiveViewModel? MostExpensiveSale =>
        Current.MostExpensiveSale;
    public TradeMostExpensiveViewModel? MostExpensivePurchase =>
        Current.MostExpensivePurchase;
    public TradeRankingViewModel Rankings => Current.Rankings;
    public IReadOnlyList<TradeFilterOptionViewModel<int>> RetentionOptions =>
        Current.RetentionOptions;
    public TradeFilterOptionViewModel<int> SelectedRetentionOption =>
        RetentionOptions.First(option =>
            option.Value == Current.Settings.DeleteTradesOlderThanSpecifiedDays);
    public IReadOnlyList<TradeFilterOptionViewModel<int>> TierOptions =>
        Current.TierOptions;
    public IReadOnlyList<TradeFilterOptionViewModel<int>> LevelOptions =>
        Current.LevelOptions;
    public IReadOnlyList<TradeFilterOptionViewModel<TradeMarketLocation>>
        LocationOptions => Current.LocationOptions;
    public TradeFilterOptionViewModel<int> SelectedTierOption =>
        TierOptions.First(option =>
            option.Value == Current.Source.Projection.Options.Tier);
    public TradeFilterOptionViewModel<int> SelectedLevelOption =>
        LevelOptions.First(option =>
            option.Value == Current.Source.Projection.Options.EnchantmentLevel);
    public TradeFilterOptionViewModel<TradeMarketLocation>
        SelectedLocationOption => LocationOptions.First(option =>
            option.Value == Current.Source.Projection.Options.Location);
    public string SearchText => Current.Source.Projection.Options.SearchText;
    public DateTimeOffset FromDate => ToUtcOffset(
        Current.Source.Projection.Options.From);
    public DateTimeOffset ToDate => ToUtcOffset(
        Current.Source.Projection.Options.To);
    public bool CanDeleteSelected => Current.CanDeleteSelected;
    public bool CanExport => Current.CanExport;
    public bool CanReset => Current.CanReset;
    public bool IsSelectAllActive => Current.IsSelectAllActive;
    public string CountText => Current.CountText;
    public string? ErrorMessage => Current.ErrorMessage;
    public bool IsBusy => Current.IsBusy;
    public bool IsFiltering => Volatile.Read(ref _filteringOperationCount) > 0;
    public bool IsEmpty => Current.IsEmpty;
    public bool HasError => !string.IsNullOrWhiteSpace(Current.ErrorMessage);

    public static bool TryCreateItemWindowRequest(
        TradeRowViewModel? row,
        ItemWindowOpenMode openMode,
        out ItemWindowOpenRequest? request)
    {
        return ItemSearchService.TryCreateOpenRequest(
            row?.Item,
            openMode,
            out request);
    }

    public IReadOnlyList<TradeFilterOptionViewModel<TradeProfitTimeAggregation>>
        AggregationOptions => Current.AggregationOptions;
    public IReadOnlyList<TradeFilterOptionViewModel<TradeTimeOfDayChartMode>>
        TimeOfDayModeOptions => Current.TimeOfDayModeOptions;
    public IReadOnlyList<TradeFilterOptionViewModel<TradeTimeOfDayMetric>>
        TimeOfDayMetricOptions => Current.TimeOfDayMetricOptions;
    public TradeFilterOptionViewModel<TradeProfitTimeAggregation>
        SelectedAggregationOption => AggregationOptions.First(option =>
            option.Value == Current.Source.Projection.Options
                .ProfitTimeAggregation);
    public TradeFilterOptionViewModel<TradeTimeOfDayChartMode>
        SelectedTimeOfDayModeOption => TimeOfDayModeOptions.First(option =>
            option.Value == Current.TimeOfDayMode);
    public TradeFilterOptionViewModel<TradeTimeOfDayMetric>
        SelectedTimeOfDayMetricOption => TimeOfDayMetricOptions.First(option =>
            option.Value == Current.TimeOfDayMetric);
    public bool IsTimeOfDayHeatmapVisible =>
        Current.TimeOfDayMode == TradeTimeOfDayChartMode.Heatmap;
    public bool IsTimeOfDayHourlyVisible => !IsTimeOfDayHeatmapVisible;
    public bool IsInformationVisible { get; private set; }
    public ObservableCollection<ISeries> ProfitOverTimeSeries =>
        _profitOverTimeSeries;
    public Axis[] ProfitOverTimeXAxes => _profitOverTimeXAxes;
    public Axis[] ProfitOverTimeYAxes => _profitOverTimeYAxes;
    public ObservableCollection<ISeries> ProfitByTimeOfDaySeries =>
        _profitByTimeOfDaySeries;
    public Axis[] ProfitByTimeOfDayXAxes => _profitByTimeOfDayXAxes;
    public Axis[] ProfitByTimeOfDayYAxes => _profitByTimeOfDayYAxes;

    private readonly object _splitterSaveLock = new();
    private Timer? _splitterSaveDebounceTimer;
    private bool _isSplitterDragging;
    private bool _hasPendingSplitterSave;

    public double SplitterPosition
    {
        get => _splitterPosition;
        set
        {
            if (!double.IsFinite(value)
                || value <= 0
                || Math.Abs(_splitterPosition - value) < 0.5)
            {
                return;
            }

            _splitterPosition = value;
            lock (_splitterSaveLock)
            {
                _hasPendingSplitterSave = true;
                if (!_isSplitterDragging && _saveSplitterPosition is not null)
                {
                    ScheduleSplitterSaveLocked();
                }
            }

            OnPropertyChanged();
            OnPropertyChanged(nameof(SplitterGridLength));
        }
    }

    internal void BeginSplitterDrag()
    {
        lock (_splitterSaveLock)
        {
            _isSplitterDragging = true;
            _splitterSaveDebounceTimer?.Change(Timeout.Infinite, Timeout.Infinite);
        }
    }

    internal void EndSplitterDrag()
    {
        double? positionToSave = null;
        lock (_splitterSaveLock)
        {
            _isSplitterDragging = false;
            if (_hasPendingSplitterSave)
            {
                _hasPendingSplitterSave = false;
                positionToSave = _splitterPosition;
            }

            _splitterSaveDebounceTimer?.Change(Timeout.Infinite, Timeout.Infinite);
        }

        if (positionToSave is { } position)
        {
            _saveSplitterPosition?.Invoke(position);
        }
    }

    internal void FlushPendingSplitterSave()
    {
        double? positionToSave = null;
        lock (_splitterSaveLock)
        {
            _isSplitterDragging = false;
            if (_hasPendingSplitterSave)
            {
                _hasPendingSplitterSave = false;
                positionToSave = _splitterPosition;
            }

            _splitterSaveDebounceTimer?.Dispose();
            _splitterSaveDebounceTimer = null;
        }

        if (positionToSave is { } position)
        {
            _saveSplitterPosition?.Invoke(position);
        }
    }

    private void ScheduleSplitterSaveLocked()
    {
        _splitterSaveDebounceTimer ??= new Timer(
            static state => ((TradePanelViewModel)state!).OnSplitterSaveDebounceTick(),
            this,
            Timeout.Infinite,
            Timeout.Infinite);
        _splitterSaveDebounceTimer.Change(250, Timeout.Infinite);
    }

    private void OnSplitterSaveDebounceTick()
    {
        double? positionToSave = null;
        lock (_splitterSaveLock)
        {
            if (_isSplitterDragging || !_hasPendingSplitterSave)
            {
                return;
            }

            _hasPendingSplitterSave = false;
            positionToSave = _splitterPosition;
        }

        if (positionToSave is { } position)
        {
            _saveSplitterPosition?.Invoke(position);
        }
    }

    public GridLength SplitterGridLength
    {
        get => new(SplitterPosition, GridUnitType.Pixel);
        set
        {
            if (value.GridUnitType == GridUnitType.Pixel)
            {
                SplitterPosition = value.Value;
            }
        }
    }

    private bool _isHostVisible = true;
    private bool _refreshPending;

    internal bool IsHostVisible
    {
        get => _isHostVisible;
        set
        {
            if (_isHostVisible == value)
            {
                return;
            }

            _isHostVisible = value;
            if (value && _refreshPending)
            {
                _refreshPending = false;
                Current = CreatePresentation(_feature.Current);
            }
        }
    }

    public void Refresh()
    {
        if (!_isHostVisible)
        {
            _refreshPending = true;
            return;
        }

        _refreshPending = false;
        Current = CreatePresentation(_feature.Current);
    }

    public void SetTimeOfDayPresentation(
        TradeTimeOfDayChartMode mode,
        TradeTimeOfDayMetric metric)
    {
        _timeOfDayMode = mode;
        _timeOfDayMetric = metric;
        Refresh();
    }

    public void ShowInformation()
    {
        if (IsInformationVisible)
        {
            return;
        }

        IsInformationVisible = true;
        OnPropertyChanged(nameof(IsInformationVisible));
    }

    public void HideInformation()
    {
        if (!IsInformationVisible)
        {
            return;
        }

        IsInformationVisible = false;
        OnPropertyChanged(nameof(IsInformationVisible));
    }

    public async Task UpdateProjectionAsync(
        TradeQueryOptions options,
        CancellationToken cancellationToken = default)
    {
        await _feature.UpdateProjectionAsync(
            options,
            cancellationToken: cancellationToken).ConfigureAwait(false);
        Refresh();
    }

    public Task SetSearchAsync(
        string? searchText,
        CancellationToken cancellationToken = default) =>
        UpdateFilteringProjectionAsync(
            _feature.Current.Projection.Options with
            {
                SearchText = searchText?.Trim() ?? string.Empty
            },
            cancellationToken);

    public Task SetDateRangeAsync(
        DateTime from,
        DateTime to,
        CancellationToken cancellationToken = default)
    {
        _selectedTimeRangePreset = null;
        return UpdateFilteringProjectionAsync(
            _feature.Current.Projection.Options with { From = from, To = to },
            cancellationToken);
    }

    public Task ApplyTimeRangePresetAsync(
        TradeTimeRangePreset preset,
        CancellationToken cancellationToken = default)
    {
        _selectedTimeRangePreset = preset;
        var referenceDate = _feature.Current.Projection.CalculatedAtUtc != DateTime.UnixEpoch
            ? _feature.Current.Projection.CalculatedAtUtc
            : DateTime.UtcNow;
        var ticks = _feature.Current.Session.Records.Select(r => r.Ticks);
        var (from, to) = TradeQueryOptions.GetTimeRange(preset, referenceDate, ticks);
        return UpdateFilteringProjectionAsync(
            _feature.Current.Projection.Options with { From = from, To = to },
            cancellationToken);
    }

    public Task ToggleTierChipAsync(
        int tier,
        CancellationToken cancellationToken = default)
    {
        var current = _feature.Current.Projection.Options.SelectedTiers is { } set
            ? new HashSet<int>(set)
            : new HashSet<int>();
        if (!current.Add(tier))
        {
            current.Remove(tier);
        }

        return UpdateFilteringProjectionAsync(
            _feature.Current.Projection.Options with
            {
                Tier = 0,
                SelectedTiers = current.Count > 0 ? current : null
            },
            cancellationToken);
    }

    public Task ToggleEnchantmentChipAsync(
        int level,
        CancellationToken cancellationToken = default)
    {
        var current = _feature.Current.Projection.Options.SelectedEnchantmentLevels is { } set
            ? new HashSet<int>(set)
            : new HashSet<int>();
        if (!current.Add(level))
        {
            current.Remove(level);
        }

        return UpdateFilteringProjectionAsync(
            _feature.Current.Projection.Options with
            {
                EnchantmentLevel = -1,
                SelectedEnchantmentLevels = current.Count > 0 ? current : null
            },
            cancellationToken);
    }

    public Task ToggleLocationChipAsync(
        TradeMarketLocation location,
        CancellationToken cancellationToken = default)
    {
        var current = _feature.Current.Projection.Options.SelectedLocations is { } set
            ? new HashSet<TradeMarketLocation>(set)
            : new HashSet<TradeMarketLocation>();
        if (!current.Add(location))
        {
            current.Remove(location);
        }

        return UpdateFilteringProjectionAsync(
            _feature.Current.Projection.Options with
            {
                Location = TradeMarketLocation.Unknown,
                SelectedLocations = current.Count > 0 ? current : null
            },
            cancellationToken);
    }

    public void SortLocationsBy(string column)
    {
        if (string.IsNullOrWhiteSpace(column))
        {
            return;
        }

        if (string.Equals(_locationSortColumn, column, StringComparison.Ordinal))
        {
            _locationSortDescending = !_locationSortDescending;
        }
        else
        {
            _locationSortColumn = column;
            _locationSortDescending = !string.Equals(
                column,
                "LocationName",
                StringComparison.Ordinal)
                && !string.Equals(
                    column,
                    "MostTradedCategory",
                    StringComparison.Ordinal);
        }

        RebuildV10Extensions(Current.Source);
        OnPropertyChanged(nameof(LocationStatistics));
        OnPropertyChanged(nameof(LocationSortColumn));
        OnPropertyChanged(nameof(LocationSortDescending));
    }

    public Task SetTierAsync(
        int tier,
        CancellationToken cancellationToken = default) =>
        UpdateFilteringProjectionAsync(
            _feature.Current.Projection.Options with { Tier = tier },
            cancellationToken);

    public Task SetLevelAsync(
        int level,
        CancellationToken cancellationToken = default) =>
        UpdateFilteringProjectionAsync(
            _feature.Current.Projection.Options with
            {
                EnchantmentLevel = level
            },
            cancellationToken);

    public Task SetLocationAsync(
        TradeMarketLocation location,
        CancellationToken cancellationToken = default) =>
        UpdateFilteringProjectionAsync(
            _feature.Current.Projection.Options with { Location = location },
            cancellationToken);

    public Task SetAggregationAsync(
        TradeProfitTimeAggregation aggregation,
        CancellationToken cancellationToken = default) =>
        UpdateProjectionAsync(
            _feature.Current.Projection.Options with
            {
                ProfitTimeAggregation = aggregation
            },
            cancellationToken);

    public async Task SetRowSelectedAsync(
        long recordId,
        bool isSelected,
        CancellationToken cancellationToken = default)
    {
        var selected = _feature.Current.Projection.Options.SelectedRecordIds
            .ToHashSet();
        if (isSelected)
        {
            selected.Add(recordId);
        }
        else
        {
            selected.Remove(recordId);
        }

        await UpdateProjectionAsync(
            _feature.Current.Projection.Options with
            {
                SelectedRecordIds = Array.AsReadOnly(
                    selected.Order().ToArray())
            },
            cancellationToken).ConfigureAwait(false);
    }

    public async Task ToggleVisibleSelectionAsync(
        CancellationToken cancellationToken = default)
    {
        await _feature.ToggleVisibleSelectionAsync(
            cancellationToken: cancellationToken).ConfigureAwait(false);
        Refresh();
    }

    public async Task ResetFiltersAsync(
        CancellationToken cancellationToken = default)
    {
        _selectedTimeRangePreset = TradeTimeRangePreset.All;
        BeginFiltering();
        try
        {
            await _feature.ResetFiltersAsync(
                cancellationToken: cancellationToken).ConfigureAwait(false);
            Refresh();
        }
        finally
        {
            EndFiltering();
        }
    }

    private async Task UpdateFilteringProjectionAsync(
        TradeQueryOptions options,
        CancellationToken cancellationToken)
    {
        BeginFiltering();
        try
        {
            await UpdateProjectionAsync(options, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            EndFiltering();
        }
    }

    private void BeginFiltering()
    {
        if (Interlocked.Increment(ref _filteringOperationCount) == 1)
        {
            RaiseFilteringChanged();
        }
    }

    private void EndFiltering()
    {
        if (Interlocked.Decrement(ref _filteringOperationCount) == 0)
        {
            RaiseFilteringChanged();
        }
    }

    private void RaiseFilteringChanged()
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            OnPropertyChanged(nameof(IsFiltering));
        }
        else
        {
            Dispatcher.UIThread.Post(
                () => OnPropertyChanged(nameof(IsFiltering)));
        }
    }

    public async Task<TradeFeatureDeleteResult> DeleteSelectedAsync(
        CancellationToken cancellationToken = default)
    {
        var operation = _feature.DeleteSelectedVisibleAsync(
            cancellationToken: cancellationToken);
        Refresh();
        try
        {
            return await operation.ConfigureAwait(false);
        }
        finally
        {
            Refresh();
        }
    }

    public async Task<TradeFeatureManualCommandResult> AddManualAsync(
        TradeRecordType type,
        long value,
        string? description,
        CancellationToken cancellationToken = default)
    {
        var result = await _feature.AddManualAsync(
            new ManualTradeCommand(type, value, description),
            cancellationToken: cancellationToken).ConfigureAwait(false);
        Refresh();
        return result;
    }

    public async Task<TradeFeatureExportResult> ExportCsvAsync(
        CancellationToken cancellationToken = default) =>
        await ExportCsvCoreAsync(null, cancellationToken);

    internal async Task<TradeFeatureExportResult> ExportFixtureCsvAsync(
        DateTimeOffset observedAt,
        CancellationToken cancellationToken = default) =>
        await ExportCsvCoreAsync(observedAt, cancellationToken);

    private async Task<TradeFeatureExportResult> ExportCsvCoreAsync(
        DateTimeOffset? observedAt,
        CancellationToken cancellationToken)
    {
        var operation = _feature.ExportCsvAsync(
            observedAt,
            cancellationToken: cancellationToken);
        Refresh();
        try
        {
            return await operation.ConfigureAwait(false);
        }
        finally
        {
            Refresh();
        }
    }

    public async Task UpdateSettingsAsync(
        TradeSettingsViewModel settings,
        CancellationToken cancellationToken = default)
    {
        await _feature.UpdateOptionsAsync(
            new TradeFeatureOptions(
                settings.IsTradeMonitoringActive,
                settings.IsPlayerTradeMonitoringActive,
                settings.IgnoreMailsWithZeroValues,
                settings.DeleteTradesOlderThanSpecifiedDays,
                settings.MarketTaxRate,
                settings.MarketTaxSetupRate),
            cancellationToken: cancellationToken).ConfigureAwait(false);
        _saveSettings?.Invoke(settings);
        Refresh();
    }

    public Task SetRetentionAsync(
        int days,
        CancellationToken cancellationToken = default) =>
        UpdateSettingsAsync(
            Current.Settings with
            {
                DeleteTradesOlderThanSpecifiedDays = days
            },
            cancellationToken);

    public Task SetMarketTaxRatesAsync(
        double marketTaxRate,
        double marketTaxSetupRate,
        CancellationToken cancellationToken = default) =>
        UpdateSettingsAsync(
            Current.Settings with
            {
                MarketTaxRate = marketTaxRate,
                MarketTaxSetupRate = marketTaxSetupRate
            },
            cancellationToken);

    internal TradePanelPresentation CreatePresentation(
        TradeFeatureSnapshot snapshot)
    {
        var culture = ResolveCulture(snapshot.Projection.CultureName);
        var text = CreateText();
        Dictionary<long, IImage>? visibleIcons = null;
        var existingRows = Current?.Rows;
        if (existingRows is { Count: > 0 })
        {
            for (var i = 0; i < existingRows.Count; i++)
            {
                var existing = existingRows[i];
                if (existing.Image.HasLoadedIcon && existing.Image.Icon is { } icon)
                {
                    visibleIcons ??= [];
                    visibleIcons[existing.Id] = icon;
                }
            }
        }

        var rows = snapshot.Projection.Rows
            .Select(row => CreateRow(row, culture, visibleIcons))
            .ToArray();
        var periods = OverviewOrder.Select(period =>
        {
            var value = snapshot.Projection.Overview[period];
            return new TradeOverviewPeriodViewModel(
                period,
                TranslateOverviewPeriod(period),
                value.Sold,
                value.Bought,
                value.Tax,
                value.NetProfit,
                FormatNumber(value.Sold, culture),
                FormatNumber(value.Bought, culture),
                FormatNumber(value.Tax, culture),
                FormatNumber(value.NetProfit, culture));
        }).ToArray();
        var timeline = CreateTimeline(snapshot.Projection, culture);
        var heatmap = snapshot.Projection.ProfitByTimeOfDay.HeatmapPoints
            .Select(point => CreateTimeOfDayPoint(point, culture, text))
            .ToArray();
        var hourly = snapshot.Projection.ProfitByTimeOfDay.HourlyPoints
            .Select(point => CreateTimeOfDayPoint(point, culture, text))
            .ToArray();
        var state = ResolveState(snapshot);

        return new TradePanelPresentation(
            state,
            snapshot,
            text,
            Array.AsReadOnly(rows),
            Array.AsReadOnly(periods),
            CreateOverviewMetrics(periods, text),
            CreateMostExpensive(
                snapshot.Projection.Overview.MostExpensiveSale,
                isSale: true,
                culture),
            CreateMostExpensive(
                snapshot.Projection.Overview.MostExpensivePurchase,
                isSale: false,
                culture),
            Array.AsReadOnly(timeline),
            Array.AsReadOnly(heatmap),
            Array.AsReadOnly(hourly),
            CreateRankings(snapshot.Projection.Rankings, culture),
            new TradeSettingsViewModel(
                snapshot.Options.IsTradeMonitoringActive,
                snapshot.Options.IsPlayerTradeMonitoringActive,
                snapshot.Options.IgnoreMailsWithZeroValues,
                snapshot.Options.DeleteTradesOlderThanSpecifiedDays,
                snapshot.Options.MarketTaxRate,
                snapshot.Options.MarketTaxSetupRate),
            CreateRetentionOptions(),
            CreateTierOptions(),
            CreateLevelOptions(),
            CreateLocationOptions(),
            CreateAggregationOptions(),
            CreateTimeOfDayModeOptions(),
            CreateTimeOfDayMetricOptions(),
            _timeOfDayMode,
            _timeOfDayMetric,
            snapshot.Projection.CurrentCount,
            snapshot.Projection.TotalCount,
            snapshot.Projection.SelectedCount,
            snapshot.Projection.CurrentCount.ToString("N0", culture)
            + " / "
            + snapshot.Projection.TotalCount.ToString("N0", culture),
            snapshot.Commands.ErrorMessage ?? snapshot.ErrorMessage,
            snapshot.Commands.IsBusy,
            // WPF leaves Delete and Export enabled for an empty result. Both
            // commands still have meaningful behavior: Delete opens the
            // confirmation and Export writes the header-only CSV.
            snapshot.IsAvailable && !snapshot.Commands.IsBusy,
            snapshot.IsAvailable && !snapshot.Commands.IsBusy,
            snapshot.IsAvailable && !snapshot.Commands.IsBusy,
            snapshot.Commands.IsSelectAllActive,
            snapshot.Commands.LastExportPath,
            snapshot.Commands.LastExportRecordCount,
            snapshot.Commands.LastExportedAt);
    }

    private TradeRowViewModel CreateRow(
        TradeQueryRow row,
        CultureInfo culture,
        IReadOnlyDictionary<long, IImage>? visibleIcons = null)
    {
        var record = row.Record;
        var mail = record.MailContent;
        var instant = record.InstantBuySellContent;
        var player = record.PlayerTradeContent;
        var mailType = TradeMailSessionService.ConvertToMailType(
            record.MailTypeText);
        var values = new TradeRecordValueService().GetValues(record);
        var timestamp = new DateTime(record.Ticks);
        var item = _itemResolver(row.Metadata.ItemUniqueName);
        var mailTotal = values.MailTotalPrice;
        var instantTotal = values.InstantTotalPrice;
        var mailTax = TradeRecordValueService.GetMailTax(mail);
        var mailSetupTax = TradeRecordValueService.GetMailSetupTax(mail);
        var instantTax = TradeRecordValueService.GetInstantTax(instant);
        var baseTotal = record.Type switch
        {
            TradeRecordType.Mail => mailTotal,
            TradeRecordType.PlayerTradeIncoming
                or TradeRecordType.PlayerTradeOutgoing => values.PlayerSilver,
            _ => instantTotal
        };
        var tax = record.Type == TradeRecordType.Mail ? mailTax : instantTax;
        var setupTax = record.Type == TradeRecordType.Mail ? mailSetupTax : 0;
        var added = baseTotal + tax + setupTax;
        var deducted = baseTotal - tax - setupTax;
        var overpaid = mail is null
            ? 0
            : TradeRecordValueService.ToInteger(
                unchecked(
                    mail.InternalUnitPricePaidWithOverpayment
                    * mail.UsedQuantity
                    - mail.InternalTotalPriceWithoutTax));
        var quantity = mail?.Quantity
                       ?? instant?.Quantity
                       ?? player?.Quantity
                       ?? record.Amount;
        var itemName = player?.IsSilver == true
            ? T("SILVER")
            : row.Metadata.ItemName;
        var kind = ResolveRowKind(record.Type, mailType);
        var typeDescription = TranslateType(record.Type);
        var description = record.Description ?? string.Empty;
        var directionText = player is null
            ? string.Empty
            : T(player.Direction == TradePlayerDirection.Incoming
                ? "PLAYER_TRADE_RECEIVED"
                : "PLAYER_TRADE_GIVEN");
        var partnerDirectionText = player is null
            ? string.Empty
            : T(player.Direction == TradePlayerDirection.Incoming
                ? "FROM"
                : "TO");
        var unitPriceText = FormatNumber(
            record.Type == TradeRecordType.Mail
                ? values.MailUnitPrice
                : values.InstantUnitPrice,
            culture);
        var totalPriceText = FormatNumber(baseTotal, culture);
        var distanceFeeText = FormatNumber(
            TradeRecordValueService.ToInteger(
                mail?.InternalTotalDistanceFee
                ?? unchecked(
                    (instant?.InternalDistanceFee ?? 0)
                    * (instant?.Quantity ?? 0))),
            culture);
        var taxText = FormatNumber(tax, culture);
        var setupTaxText = FormatNumber(setupTax, culture);
        var addedText = FormatNumber(added, culture);
        var deductedText = FormatNumber(deducted, culture);
        var hasDistanceFee =
            (mail?.InternalTotalDistanceFee
             ?? instant?.InternalDistanceFee
             ?? 0) > 0;
        var hasTaxes = (mail?.TaxRate ?? instant?.TaxRate ?? 0) > 0;
        var taxRate = mail?.TaxRate ?? instant?.TaxRate ?? 0;
        var setupTaxRate = mail?.TaxSetupRate ?? 0;
        var typeColor = ResolveTypeColor(record.Type, mailType);
        var locationColor = ResolveLocationColor(row.Location);

        return new TradeRowViewModel(
            record.Id,
            record.Type,
            kind,
            mailType,
            timestamp,
            string.Format(culture, "{0}", timestamp),
            typeDescription,
            row.Metadata.MailTypeDescription,
            description,
            row.Location,
            row.Metadata.LocationName,
            locationColor,
            typeColor,
            row.IsSelected,
            record.ItemIndex,
            row.Metadata.ItemUniqueName,
            itemName,
            row.Metadata.TierLevelDisplay,
            item,
            new TradeItemImageViewModel(
                item,
                _fallbackItemImage,
                _itemImageResolver,
                _cancellationToken,
                deferLoad: true,
                initialIcon: visibleIcons is not null
                             && visibleIcons.TryGetValue(record.Id, out var reusedIcon)
                    ? reusedIcon
                    : null),
            CreateRowLayout(
                kind,
                typeDescription,
                row.Metadata.MailTypeDescription,
                typeColor,
                quantity,
                mail?.UsedQuantity ?? 0,
                row.Metadata.TierLevelDisplay,
                itemName,
                description,
                directionText,
                partnerDirectionText,
                player?.PartnerName ?? string.Empty,
                player?.IsSilver == true,
                row.Metadata.LocationName,
                locationColor,
                unitPriceText,
                totalPriceText,
                distanceFeeText,
                taxText,
                setupTaxText,
                addedText,
                deductedText,
                hasDistanceFee,
                hasTaxes,
                taxRate,
                setupTaxRate,
                culture),
            quantity,
            mail?.UsedQuantity ?? 0,
            directionText,
            partnerDirectionText,
            player?.PartnerName ?? string.Empty,
            player?.IsSilver == true,
            unitPriceText,
            totalPriceText,
            distanceFeeText,
            taxText,
            setupTaxText,
            addedText,
            deductedText,
            FormatNumber(overpaid, culture),
            hasDistanceFee,
            hasTaxes,
            taxRate,
            setupTaxRate);
    }

    private TradeRowLayoutViewModel CreateRowLayout(
        TradeRowKind kind,
        string typeDescription,
        string mailTypeDescription,
        string typeColor,
        int quantity,
        int usedQuantity,
        string tierLevel,
        string itemName,
        string description,
        string directionText,
        string partnerDirectionText,
        string partnerName,
        bool isSilver,
        string locationName,
        string locationColor,
        string unitPrice,
        string totalPrice,
        string distanceFee,
        string tax,
        string setupTax,
        string totalWithAddedTaxes,
        string totalWithDeductedTaxes,
        bool hasDistanceFee,
        bool hasTaxes,
        double taxRate,
        double setupTaxRate,
        CultureInfo culture)
    {
        const string mutedColor = "#FFA9B5C1";
        const string redColor = "#FFFA494C";
        const string greenColor = "#FF35DB6C";
        var template = kind switch
        {
            TradeRowKind.MailBuyExpired =>
                TradeRowTemplateKind.MailBuyExpired,
            TradeRowKind.MailBuyFinished =>
                TradeRowTemplateKind.MailBuyFinished,
            TradeRowKind.MailSellExpired =>
                TradeRowTemplateKind.MailSellExpired,
            TradeRowKind.MailSellFinished =>
                TradeRowTemplateKind.MailSellFinished,
            TradeRowKind.InstantSell => TradeRowTemplateKind.InstantSell,
            TradeRowKind.InstantBuy => TradeRowTemplateKind.InstantBuy,
            TradeRowKind.ManualSell => TradeRowTemplateKind.ManualSell,
            TradeRowKind.ManualBuy => TradeRowTemplateKind.ManualBuy,
            TradeRowKind.Crafting => TradeRowTemplateKind.Crafting,
            TradeRowKind.PlayerTradeIncoming
                or TradeRowKind.PlayerTradeOutgoing =>
                TradeRowTemplateKind.PlayerTrade,
            _ => TradeRowTemplateKind.InstantBuy
        };
        var isMail = kind is TradeRowKind.MailBuyExpired
            or TradeRowKind.MailBuyFinished
            or TradeRowKind.MailSellExpired
            or TradeRowKind.MailSellFinished;
        var isExpired = kind is TradeRowKind.MailBuyExpired
            or TradeRowKind.MailSellExpired;
        var isManual = kind is TradeRowKind.ManualSell
            or TradeRowKind.ManualBuy;
        var isPlayer = kind is TradeRowKind.PlayerTradeIncoming
            or TradeRowKind.PlayerTradeOutgoing;
        var showPlayerSilver = isPlayer && isSilver;
        var leadText = isMail
            ? mailTypeDescription
            : isPlayer
                ? directionText
                : typeDescription;
        var labels = new List<TradeRowMetricCellViewModel>();
        var values = new List<TradeRowMetricCellViewModel>();

        TradeRowMetricCellViewModel Label(string text, double width) => new(
            text,
            width,
            mutedColor,
            false,
            string.Empty);

        TradeRowMetricCellViewModel Value(
            string text,
            double width,
            string color,
            string toolTip = "") => new(
            text,
            width,
            color,
            true,
            toolTip);

        var formattedTaxRate = FormatRate(taxRate, culture);
        var formattedSetupTaxRate = FormatRate(setupTaxRate, culture);
        var incomeToolTip =
            $"{T("TOTAL_INCOME_WITHOUT_TAX_DEDUCTIONS")}: {totalPrice}";
        var costToolTip =
            $"{T("TOTAL_COST_WITHOUT_ADDED_TAXES")}: {totalPrice}";

        switch (template)
        {
            case TradeRowTemplateKind.MailBuyExpired:
            case TradeRowTemplateKind.MailBuyFinished:
            case TradeRowTemplateKind.MailSellExpired:
            case TradeRowTemplateKind.MailSellFinished:
                var isBuy = template is TradeRowTemplateKind.MailBuyExpired
                    or TradeRowTemplateKind.MailBuyFinished;
                labels.Add(Label(T("COST_PER_ITEM"), 160));
                if (hasDistanceFee)
                {
                    labels.Add(Label(T("TOTAL_DISTANCE_FEE"), 160));
                }

                labels.Add(Label(
                    $"{T("SETUP_TAX")} ({formattedSetupTaxRate}%)",
                    160));
                if (hasTaxes)
                {
                    labels.Add(Label(
                        $"{T("TAX")} ({formattedTaxRate}%)",
                        160));
                }

                labels.Add(Label(
                    T(isBuy ? "TOTAL_COST" : "TOTAL_REVENUE"),
                    isBuy ? 160 : 120));
                values.Add(Value(unitPrice, 160, typeColor));
                if (hasDistanceFee)
                {
                    values.Add(Value(distanceFee, 160, typeColor));
                }

                values.Add(Value(setupTax, 160, redColor));
                if (hasTaxes)
                {
                    values.Add(Value(tax, 160, redColor));
                }

                values.Add(Value(
                    isBuy ? totalWithAddedTaxes : totalWithDeductedTaxes,
                    120,
                    typeColor,
                    isBuy ? costToolTip : incomeToolTip));
                break;
            case TradeRowTemplateKind.InstantSell:
                labels.Add(Label(T("COST_PER_ITEM"), 160));
                labels.Add(Label(
                    $"{T("TAX")} ({formattedTaxRate}%)",
                    160));
                labels.Add(Label(T("TOTAL_REVENUE"), 160));
                values.Add(Value(unitPrice, 160, greenColor));
                values.Add(Value(tax, 160, redColor));
                values.Add(Value(
                    totalWithDeductedTaxes,
                    160,
                    greenColor,
                    incomeToolTip));
                break;
            case TradeRowTemplateKind.InstantBuy:
                labels.Add(Label(T("COST_PER_ITEM"), 160));
                if (hasDistanceFee)
                {
                    labels.Add(Label(T("TOTAL_DISTANCE_FEE"), 160));
                }

                labels.Add(Label(T("TOTAL_COST"), 160));
                values.Add(Value(unitPrice, 160, redColor));
                if (hasDistanceFee)
                {
                    values.Add(Value(distanceFee, 160, redColor));
                }

                values.Add(Value(totalWithDeductedTaxes, 160, redColor));
                break;
            case TradeRowTemplateKind.ManualSell:
                labels.Add(Label(T("COST_PER_ITEM"), 160));
                labels.Add(Label(T("TOTAL_REVENUE"), 160));
                labels.Add(Label(
                    $"{T("TAX")} ({formattedTaxRate}%)",
                    110));
                values.Add(Value(unitPrice, 160, greenColor));
                values.Add(Value(totalPrice, 160, greenColor));
                values.Add(Value(
                    tax,
                    160,
                    redColor,
                    $"{T("TOTAL_PRICE_WITH_DEDUCTED_TAXES")}: "
                    + totalWithDeductedTaxes));
                break;
            case TradeRowTemplateKind.ManualBuy:
            case TradeRowTemplateKind.Crafting:
                labels.Add(Label(T("COST_PER_ITEM"), 160));
                labels.Add(Label(T("TOTAL_COST"), 160));
                values.Add(Value(unitPrice, 160, redColor));
                values.Add(Value(totalPrice, 160, redColor));
                break;
            case TradeRowTemplateKind.PlayerTrade when showPlayerSilver:
                values.Add(Value(totalPrice, 160, typeColor));
                break;
        }

        return new TradeRowLayoutViewModel(
            template,
            !isManual && !showPlayerSilver,
            showPlayerSilver,
            kind == TradeRowKind.ManualSell,
            kind == TradeRowKind.ManualBuy,
            leadText,
            typeColor,
            !isManual && !showPlayerSilver && !isExpired,
            isExpired,
            isManual,
            showPlayerSilver,
            quantity.ToString("N0", culture) + "x",
            isPlayer ? typeColor : "#FFE9EDF1",
            usedQuantity.ToString("N0", culture),
            T("FROM"),
            quantity.ToString("N0", culture),
            tierLevel,
            itemName,
            description,
            isPlayer,
            partnerDirectionText,
            partnerName,
            locationName,
            locationColor,
            T("SELECT_TO_DELETE"),
            Array.AsReadOnly(labels.ToArray()),
            Array.AsReadOnly(values.ToArray()));
    }

    private TradeProfitTimePointViewModel[] CreateTimeline(
        TradeQueryResult projection,
        CultureInfo culture)
    {
        var points = projection.ProfitOverTime.Points;
        var labelStep = Math.Max(
            1,
            (int) Math.Ceiling(points.Count / 10d));
        return points.Select((point, index) =>
            new TradeProfitTimePointViewModel(
                point.PeriodStart,
                point.PeriodEnd,
                point.Sold,
                point.Bought,
                point.Tax,
                point.NetProfit,
                point.CumulativeNetProfit,
                point.AverageProfitPerTrade,
                point.TradeCount,
                index % labelStep == 0 || index == points.Count - 1
                    ? FormatAxisLabel(
                        point.PeriodStart,
                        projection.ProfitOverTime.EffectiveAggregation,
                        culture)
                    : string.Empty,
                FormatChartNumber(point.NetProfit, culture)))
            .ToArray();
    }

    private TradeTimeOfDayPointViewModel CreateTimeOfDayPoint(
        TradeProfitTimeOfDayPoint point,
        CultureInfo culture,
        TradeTextViewModel text)
    {
        var day = point.DayOfWeek is { } dayOfWeek
            ? culture.DateTimeFormat.GetDayName(dayOfWeek)
            : string.Empty;
        var hour = $"{point.Hour:00}:00 - {(point.Hour + 1) % 24:00}:00";
        var prefix = string.IsNullOrEmpty(day)
            ? string.Empty
            : day + Environment.NewLine;
        var tooltip = prefix + hour + Environment.NewLine
                      + $"{text.NetProfit}: "
                      + FormatChartNumber(point.NetProfit, culture)
                      + Environment.NewLine
                      + $"{T("AVERAGE_PROFIT_PER_TRADE")}: "
                      + FormatChartNumber(
                          point.AverageNetProfitPerTrade,
                          culture)
                      + Environment.NewLine
                      + $"{T("TRADE_COUNT")}: "
                      + point.TradeCount.ToString("N0", culture)
                      + Environment.NewLine
                      + $"{text.Sold}: "
                      + FormatChartNumber(point.Sold, culture)
                      + Environment.NewLine
                      + $"{text.Bought}: "
                      + FormatChartNumber(point.Bought, culture)
                      + Environment.NewLine
                      + $"{text.Tax}: "
                      + FormatChartNumber(point.Tax, culture);
        return new TradeTimeOfDayPointViewModel(
            point.Hour,
            point.DayOfWeek,
            point.Sold,
            point.Bought,
            point.Tax,
            point.NetProfit,
            point.AverageNetProfitPerTrade,
            point.TradeCount,
            point.Hour.ToString("00", culture),
            day,
            tooltip);
    }

    private TradeRankingViewModel CreateRankings(
        TradeItemRankingResult rankings,
        CultureInfo culture)
    {
        return new TradeRankingViewModel(
            CreateRankingList(rankings.TopItemsByProfit, RankingKind.Profit, culture),
            CreateRankingList(rankings.TopItemsByLoss, RankingKind.Profit, culture),
            CreateRankingList(rankings.TopItemsByRoi, RankingKind.Roi, culture),
            CreateRankingList(rankings.TopSoldItemsByVolume, RankingKind.Sold, culture),
            CreateRankingList(rankings.TopBoughtItemsByVolume, RankingKind.Bought, culture));
    }

    private IReadOnlyList<TradeRankingEntryViewModel> CreateRankingList(
        IReadOnlyList<TradeItemRankingEntry> entries,
        RankingKind kind,
        CultureInfo culture)
    {
        return Array.AsReadOnly(entries.Select(entry =>
        {
            var item = _itemResolver(entry.ItemUniqueName);
            var transferQuantity = entry.SoldQuantity > 0
                ? entry.SoldQuantity
                : entry.BoughtQuantity;
            return new TradeRankingEntryViewModel(
                entry.Rank,
                entry.ItemUniqueName,
                entry.ItemName,
                entry.TierLevelDisplay,
                entry.NetProfit,
                entry.Roi,
                entry.SoldQuantity,
                entry.BoughtQuantity,
                entry.TradeCount,
                kind switch
                {
                    RankingKind.Profit => FormatChartNumber(
                        entry.NetProfit,
                        culture),
                    RankingKind.Roi =>
                        $"{entry.Roi.ToString("N2", culture)} % "
                        + $"({entry.SoldQuantity.ToString("N0", culture)} "
                        + $"{T("SOLD").ToLower(culture)} | "
                        + $"{entry.BoughtQuantity.ToString("N0", culture)} "
                        + $"{T("BOUGHT").ToLower(culture)})",
                    RankingKind.Sold => entry.SoldQuantity.ToString(
                        "N0",
                        culture),
                    RankingKind.Bought => entry.BoughtQuantity.ToString(
                        "N0",
                        culture),
                    _ => string.Empty
                },
                item,
                new TradeItemImageViewModel(
                    item,
                    _fallbackItemImage,
                    _itemImageResolver,
                    _cancellationToken),
                $"{transferQuantity.ToString("N0", culture)}x");
        }).ToArray());
    }

    private TradeMostExpensiveViewModel? CreateMostExpensive(
        TradeQueryRow? row,
        bool isSale,
        CultureInfo culture)
    {
        if (row is null)
        {
            return null;
        }

        var value = isSale ? row.Analytics.Sold : row.Analytics.Bought;
        var item = _itemResolver(row.Metadata.ItemUniqueName);
        return new TradeMostExpensiveViewModel(
            row.Record.Id,
            row.Metadata.ItemUniqueName,
            row.Metadata.ItemName,
            row.Metadata.TierLevelDisplay,
            checked((long) Math.Round(value)),
            FormatChartNumber(value, culture),
            item,
            new TradeItemImageViewModel(
                item,
                _fallbackItemImage,
                _itemImageResolver,
                _cancellationToken));
    }

    private static IReadOnlyList<TradeOverviewMetricViewModel>
        CreateOverviewMetrics(
            IReadOnlyList<TradeOverviewPeriodViewModel> periods,
            TradeTextViewModel text) =>
        Array.AsReadOnly(
        [
            CreateOverviewMetric(
                text.Sold,
                "#35DB6C",
                periods,
                period => period.SoldText),
            CreateOverviewMetric(
                text.Bought,
                "#FA494C",
                periods,
                period => period.BoughtText),
            CreateOverviewMetric(
                text.Tax,
                "#FA494C",
                periods,
                period => period.TaxText),
            CreateOverviewMetric(
                text.NetProfit,
                "#63B0E3",
                periods,
                period => period.NetProfitText)
        ]);

    private static TradeOverviewMetricViewModel CreateOverviewMetric(
        string name,
        string foreground,
        IReadOnlyList<TradeOverviewPeriodViewModel> periods,
        Func<TradeOverviewPeriodViewModel, string> selectText) =>
        new(
            name,
            foreground,
            Array.AsReadOnly(periods.Select(period =>
                new TradeOverviewMetricValueViewModel(
                    period.Period,
                    $" {selectText(period)}",
                    foreground)).ToArray()));

    private IReadOnlyList<TradeFilterOptionViewModel<int>> CreateTierOptions()
    {
        return Array.AsReadOnly(
            new[] { new TradeFilterOptionViewModel<int>(0, T("ALL")) }
                .Concat(Enumerable.Range(1, 8).Select(tier =>
                    new TradeFilterOptionViewModel<int>(tier, $"T{tier}")))
                .ToArray());
    }

    private IReadOnlyList<TradeFilterOptionViewModel<int>> CreateLevelOptions()
    {
        var level = T("LEVEL");
        return Array.AsReadOnly(
            new[] { new TradeFilterOptionViewModel<int>(-1, T("ALL")) }
                .Concat(Enumerable.Range(0, 5).Select(value =>
                    new TradeFilterOptionViewModel<int>(
                        value,
                        $"{level} {value}")))
                .ToArray());
    }

    private IReadOnlyList<TradeFilterOptionViewModel<TradeMarketLocation>>
        CreateLocationOptions()
    {
        TradeMarketLocation[] values =
        [
            TradeMarketLocation.Unknown,
            TradeMarketLocation.BlackMarket,
            TradeMarketLocation.MartlockMarket,
            TradeMarketLocation.ThetfordMarket,
            TradeMarketLocation.FortSterlingMarket,
            TradeMarketLocation.LymhurstMarket,
            TradeMarketLocation.BridgewatchMarket,
            TradeMarketLocation.CaerleonMarket,
            TradeMarketLocation.BrecilienMarket,
            TradeMarketLocation.SmugglersDen
        ];
        return Array.AsReadOnly(values.Select(value =>
            new TradeFilterOptionViewModel<TradeMarketLocation>(
                value,
                value == TradeMarketLocation.Unknown
                    ? T("ALL")
                    : _locationResolver(value))).ToArray());
    }

    private IReadOnlyList<TradeFilterOptionViewModel<TradeProfitTimeAggregation>>
        CreateAggregationOptions()
    {
        TradeProfitTimeAggregation[] values =
        [
            TradeProfitTimeAggregation.Hour,
            TradeProfitTimeAggregation.Day,
            TradeProfitTimeAggregation.Week,
            TradeProfitTimeAggregation.Month,
            TradeProfitTimeAggregation.Year
        ];
        return Array.AsReadOnly(values.Select(value =>
            new TradeFilterOptionViewModel<TradeProfitTimeAggregation>(
                value,
                T(value.ToString().ToUpperInvariant()))).ToArray());
    }

    private IReadOnlyList<TradeFilterOptionViewModel<TradeTimeOfDayChartMode>>
        CreateTimeOfDayModeOptions() => Array.AsReadOnly(new[]
        {
            new TradeFilterOptionViewModel<TradeTimeOfDayChartMode>(
                TradeTimeOfDayChartMode.Heatmap,
                T("HEATMAP")),
            new TradeFilterOptionViewModel<TradeTimeOfDayChartMode>(
                TradeTimeOfDayChartMode.HourlyBars,
                T("HOURLY_BARS"))
        });

    private IReadOnlyList<TradeFilterOptionViewModel<TradeTimeOfDayMetric>>
        CreateTimeOfDayMetricOptions() => Array.AsReadOnly(new[]
        {
            new TradeFilterOptionViewModel<TradeTimeOfDayMetric>(
                TradeTimeOfDayMetric.NetProfit,
                T("NET_PROFIT")),
            new TradeFilterOptionViewModel<TradeTimeOfDayMetric>(
                TradeTimeOfDayMetric.AverageProfitPerTrade,
                T("AVERAGE_PROFIT_PER_TRADE")),
            new TradeFilterOptionViewModel<TradeTimeOfDayMetric>(
                TradeTimeOfDayMetric.TradeCount,
                T("TRADE_COUNT"))
        });

    private TradeTextViewModel CreateText() => new(
        T("TRADE_OVERVIEW"),
        T("DIAGRAMS"),
        T("TOP_ITEM_RANKING"),
        T("SEARCH"),
        T("FROM"),
        T("TO"),
        T("DELETE_SELECTED_TRADES"),
        T("SELECT_DESELECT_ALL"),
        T("RESET"),
        T("EXPORT"),
        T("EXPORT_TRADES_AS_CSV"),
        T("ADD_TRADE_MANUALLY"),
        T("SETTINGS"),
        T("TRADE_MONITORING_ACTIVE"),
        T("PLAYER_TRADE_MONITORING_ACTIVE"),
        T("IGNORE_MAILS_WITH_ZERO_VALUES"),
        T("MARKET_TAX_RATE"),
        T("MARKET_TAX_SETUP_RATE"),
        T("DESCRIPTION"),
        T("VALUE"),
        T("ADD_TRADE"),
        T("CURRENT"),
        T("TOTAL"),
        T("SOLD"),
        T("BOUGHT"),
        T("TAX"),
        T("NET_PROFIT"),
        T("MOST_EXPENSIVE_SALE"),
        T("MOST_EXPENSIVE_PURCHASE"),
        T("PROFIT_OVER_TIME"),
        T("PROFIT_BY_TIME_OF_DAY"),
        T("TOP_TRANSFER_BY_PROFIT"),
        T("TOP_TRANSFER_BY_LOSS"),
        T("TOP_ITEMS_BY_ROI"),
        T("TOP_SOLD_ITEMS_BY_VOLUME"),
        T("TOP_BOUGHT_ITEMS_BY_VOLUME"),
        T("TRADE_MONITORING_DESCRIPTION1"),
        T("COST_PER_ITEM"),
        T("TOTAL_DISTANCE_FEE"),
        T("SETUP_TAX"),
        T("TOTAL_COST"),
        T("TOTAL_REVENUE"),
        T("TOTAL_INCOME_WITHOUT_TAX_DEDUCTIONS"),
        T("TOTAL_COST_WITHOUT_ADDED_TAXES"),
        T("TOTAL_PRICE_WITH_DEDUCTED_TAXES"),
        T("SELECT_TO_DELETE"),
        T("SILVER"))
    {
        Locations = T("LOCATIONS"),
        TradingActivityByLocation = T("TRADING_ACTIVITY_BY_LOCATION"),
        Location = T("LOCATION"),
        Sales = T("SALES"),
        Purchases = T("PURCHASES"),
        Count = T("COUNT"),
        Margin = T("MARGIN"),
        TaxPaid = T("TAX_PAID"),
        MostTradedCategory = T("MOST_TRADED_CATEGORY"),
        Volume = T("VOLUME"),
        Tier = T("TIER"),
        Enchantment = T("ENCHANTMENT")
    };

    private void RebuildV10Extensions(TradeFeatureSnapshot snapshot)
    {
        var projection = snapshot.Projection;
        var culture = ResolveCulture(projection.CultureName);

        var rawLocations = projection.LocationStatistics.Select(entry =>
            new TradeLocationStatisticsRowViewModel(
                entry.Location,
                entry.LocationName,
                ResolveLocationColor(entry.Location),
                entry.SalesCount,
                entry.SalesCount.ToString("N0", culture),
                entry.SalesValue,
                Math.Round(entry.SalesValue).ToString("N0", culture),
                entry.PurchasesCount,
                entry.PurchasesCount.ToString("N0", culture),
                entry.PurchasesValue,
                Math.Round(entry.PurchasesValue).ToString("N0", culture),
                entry.NetProfit,
                Math.Round(entry.NetProfit).ToString("N0", culture),
                entry.NetProfit < 0 ? "#FA494C" : "#35DB6C",
                entry.Margin,
                $"{entry.Margin.ToString("N1", culture)}%",
                entry.Margin < 0 ? "#FA494C" : "#35DB6C",
                entry.TaxPaid,
                Math.Round(entry.TaxPaid).ToString("N0", culture),
                entry.MostTradedCategory));

        IEnumerable<TradeLocationStatisticsRowViewModel> ordered = _locationSortColumn switch
        {
            "LocationName" => _locationSortDescending
                ? rawLocations.OrderByDescending(x => x.LocationName, StringComparer.OrdinalIgnoreCase)
                : rawLocations.OrderBy(x => x.LocationName, StringComparer.OrdinalIgnoreCase),
            "SalesCount" => _locationSortDescending
                ? rawLocations.OrderByDescending(x => x.SalesCount).ThenByDescending(x => x.SalesValue)
                : rawLocations.OrderBy(x => x.SalesCount).ThenBy(x => x.SalesValue),
            "PurchasesCount" => _locationSortDescending
                ? rawLocations.OrderByDescending(x => x.PurchasesCount).ThenByDescending(x => x.PurchasesValue)
                : rawLocations.OrderBy(x => x.PurchasesCount).ThenBy(x => x.PurchasesValue),
            "NetProfit" => _locationSortDescending
                ? rawLocations.OrderByDescending(x => x.NetProfit)
                : rawLocations.OrderBy(x => x.NetProfit),
            "Margin" => _locationSortDescending
                ? rawLocations.OrderByDescending(x => x.Margin)
                : rawLocations.OrderBy(x => x.Margin),
            "TaxPaid" => _locationSortDescending
                ? rawLocations.OrderByDescending(x => x.TaxPaid)
                : rawLocations.OrderBy(x => x.TaxPaid),
            "MostTradedCategory" => _locationSortDescending
                ? rawLocations.OrderByDescending(x => x.MostTradedCategory, StringComparer.OrdinalIgnoreCase)
                : rawLocations.OrderBy(x => x.MostTradedCategory, StringComparer.OrdinalIgnoreCase),
            _ => rawLocations
                .OrderByDescending(x => x.SalesCount + x.PurchasesCount)
                .ThenBy(x => x.LocationName, StringComparer.OrdinalIgnoreCase)
        };
        _locationStatistics = ordered.ToArray();

        var comparison = projection.PeriodComparison;
        var netDelta = comparison.CurrentNetProfit - comparison.PreviousNetProfit;
        var volDelta = comparison.CurrentVolume - comparison.PreviousVolume;
        _periodComparison = new TradePeriodComparisonViewModel(
            comparison.CurrentNetProfit,
            comparison.PreviousNetProfit,
            netDelta,
            FormatNumber(comparison.CurrentNetProfit, culture),
            FormatNumber(comparison.PreviousNetProfit, culture),
            (netDelta >= 0 ? "+" : string.Empty) + FormatNumber(netDelta, culture),
            netDelta < 0 ? "#FA494C" : "#35DB6C",
            comparison.CurrentVolume,
            comparison.PreviousVolume,
            volDelta,
            FormatNumber(comparison.CurrentVolume, culture),
            FormatNumber(comparison.PreviousVolume, culture),
            (volDelta >= 0 ? "+" : string.Empty) + FormatNumber(volDelta, culture),
            volDelta < 0 ? "#FA494C" : "#63B0E3");

        _timeRangePresets =
        [
            new(TradeTimeRangePreset.All, T("ALL"), _selectedTimeRangePreset == TradeTimeRangePreset.All),
            new(TradeTimeRangePreset.Today, T("TODAY"), _selectedTimeRangePreset == TradeTimeRangePreset.Today),
            new(TradeTimeRangePreset.Last7Days, "7d", _selectedTimeRangePreset == TradeTimeRangePreset.Last7Days),
            new(TradeTimeRangePreset.Last30Days, "30d", _selectedTimeRangePreset == TradeTimeRangePreset.Last30Days),
            new(TradeTimeRangePreset.Last90Days, "90d", _selectedTimeRangePreset == TradeTimeRangePreset.Last90Days),
            new(TradeTimeRangePreset.LastYear, "1y", _selectedTimeRangePreset == TradeTimeRangePreset.LastYear)
        ];

        var selectedTiers = projection.Options.SelectedTiers;
        _tierFilterChips = Enumerable.Range(1, 8)
            .Select(tier => new TradeMultiSelectChipViewModel<int>(
                tier,
                $"T{tier}",
                selectedTiers?.Contains(tier) == true))
            .ToArray();

        var selectedEnchants = projection.Options.SelectedEnchantmentLevels;
        _enchantmentFilterChips = Enumerable.Range(0, 5)
            .Select(level => new TradeMultiSelectChipViewModel<int>(
                level,
                $".{level}",
                selectedEnchants?.Contains(level) == true))
            .ToArray();

        var selectedLocations = projection.Options.SelectedLocations;
        _locationFilterChips = TradeLocationStatisticsService.SupportedMarketLocations
            .Select(kvp => new TradeMultiSelectChipViewModel<TradeMarketLocation>(
                kvp.Key,
                kvp.Value,
                selectedLocations?.Contains(kvp.Key) == true))
            .ToArray();
    }

    private string TranslateOverviewPeriod(TradeOverviewPeriod period) =>
        T(period switch
        {
            TradeOverviewPeriod.Today => "TODAY",
            TradeOverviewPeriod.ThisWeek => "THIS_WEEK",
            TradeOverviewPeriod.LastWeek => "LAST_WEEK",
            TradeOverviewPeriod.Month => "MONTH",
            TradeOverviewPeriod.LastMonth => "LAST_MONTH",
            TradeOverviewPeriod.Year => "YEAR",
            TradeOverviewPeriod.Total => "TOTAL",
            _ => period.ToString().ToUpperInvariant()
        });

    private IReadOnlyList<TradeFilterOptionViewModel<int>>
        CreateRetentionOptions() => Array.AsReadOnly(new[]
        {
            new TradeFilterOptionViewModel<int>(
                0,
                T("DELETE_TRADES_NEVER")),
            new TradeFilterOptionViewModel<int>(
                7,
                T("DELETE_TRADES_AFTER_7_DAYS")),
            new TradeFilterOptionViewModel<int>(
                14,
                T("DELETE_TRADES_AFTER_14_DAYS")),
            new TradeFilterOptionViewModel<int>(
                30,
                T("DELETE_TRADES_AFTER_30_DAYS")),
            new TradeFilterOptionViewModel<int>(
                60,
                T("DELETE_TRADES_AFTER_60_DAYS")),
            new TradeFilterOptionViewModel<int>(
                90,
                T("DELETE_TRADES_AFTER_90_DAYS")),
            new TradeFilterOptionViewModel<int>(
                180,
                T("DELETE_TRADES_AFTER_180_DAYS")),
            new TradeFilterOptionViewModel<int>(
                365,
                T("DELETE_TRADES_AFTER_365_DAYS"))
        });

    private string TranslateType(TradeRecordType type) => type switch
    {
        TradeRecordType.InstantSell => T("INSTANT_SELL"),
        TradeRecordType.InstantBuy => T("INSTANT_BUY"),
        TradeRecordType.ManualSell => T("MANUAL_SELL"),
        TradeRecordType.ManualBuy => T("MANUAL_BUY"),
        TradeRecordType.Crafting => T("CRAFTING"),
        TradeRecordType.Mail => T("MAIL"),
        TradeRecordType.PlayerTradeIncoming or TradeRecordType.PlayerTradeOutgoing =>
            $"{T("TRADE")} {T("PLAYER")}",
        _ => T("UNKNOWN_TRADE")
    };

    private static TradePanelState ResolveState(TradeFeatureSnapshot snapshot)
    {
        if (!snapshot.IsAvailable)
        {
            return TradePanelState.Unavailable;
        }

        if (snapshot.Commands.IsBusy)
        {
            return TradePanelState.Busy;
        }

        if (!string.IsNullOrWhiteSpace(
                snapshot.Commands.ErrorMessage ?? snapshot.ErrorMessage))
        {
            return TradePanelState.Error;
        }

        if (snapshot.Projection.TotalCount == 0)
        {
            return TradePanelState.Empty;
        }

        if (snapshot.Projection.SelectedCount > 0)
        {
            return TradePanelState.Selected;
        }

        return snapshot.Projection.CurrentCount != snapshot.Projection.TotalCount
            ? TradePanelState.Filtered
            : TradePanelState.Populated;
    }

    private static TradeRowKind ResolveRowKind(
        TradeRecordType type,
        TradeMailType mailType) => type switch
    {
        TradeRecordType.Mail => mailType switch
        {
            TradeMailType.MarketplaceBuyOrderFinished =>
                TradeRowKind.MailBuyFinished,
            TradeMailType.MarketplaceSellOrderFinished =>
                TradeRowKind.MailSellFinished,
            TradeMailType.MarketplaceSellOrderExpired =>
                TradeRowKind.MailSellExpired,
            TradeMailType.MarketplaceBuyOrderExpired =>
                TradeRowKind.MailBuyExpired,
            _ => TradeRowKind.Unknown
        },
        TradeRecordType.InstantSell => TradeRowKind.InstantSell,
        TradeRecordType.InstantBuy => TradeRowKind.InstantBuy,
        TradeRecordType.ManualSell => TradeRowKind.ManualSell,
        TradeRecordType.ManualBuy => TradeRowKind.ManualBuy,
        TradeRecordType.Crafting => TradeRowKind.Crafting,
        TradeRecordType.PlayerTradeIncoming =>
            TradeRowKind.PlayerTradeIncoming,
        TradeRecordType.PlayerTradeOutgoing =>
            TradeRowKind.PlayerTradeOutgoing,
        _ => TradeRowKind.Unknown
    };

    private static string ResolveTypeColor(
        TradeRecordType type,
        TradeMailType mailType) => type switch
    {
        TradeRecordType.Mail => mailType switch
        {
            TradeMailType.MarketplaceSellOrderFinished => "#FF35DB6C",
            TradeMailType.MarketplaceBuyOrderFinished => "#FFFA494C",
            TradeMailType.MarketplaceSellOrderExpired => "#FF10602B",
            TradeMailType.MarketplaceBuyOrderExpired => "#FFB52F31",
            _ => "#FFA9B5C1"
        },
        TradeRecordType.InstantSell or TradeRecordType.ManualSell
            or TradeRecordType.PlayerTradeIncoming => "#FF35DB6C",
        TradeRecordType.InstantBuy or TradeRecordType.ManualBuy
            or TradeRecordType.PlayerTradeOutgoing => "#FFFA494C",
        TradeRecordType.Crafting => "#FFFA7548",
        _ => "#FFA9B5C1"
    };

    private static string ResolveLocationColor(TradeMarketLocation location) =>
        location switch
        {
            TradeMarketLocation.CaerleonMarket => "#FFDE2643",
            TradeMarketLocation.ThetfordMarket or TradeMarketLocation.ThetfordPortal => "#FF873FD4",
            TradeMarketLocation.BridgewatchMarket or TradeMarketLocation.BridgewatchPortal => "#FFFFA64D",
            TradeMarketLocation.MartlockMarket or TradeMarketLocation.MartlockPortal => "#FF5066CC",
            TradeMarketLocation.LymhurstMarket or TradeMarketLocation.LymhurstPortal => "#FF18A170",
            TradeMarketLocation.FortSterlingMarket or TradeMarketLocation.FortSterlingPortal => "#FFE1F7FA",
            TradeMarketLocation.BrecilienMarket => "#FFEE68BB",
            TradeMarketLocation.ArthursRest => "#FFF75656",
            TradeMarketLocation.MerlynsRest => "#FF3A9DC7",
            TradeMarketLocation.MorganasRest => "#FF83AF00",
            TradeMarketLocation.BlackMarket => "#FF95233F",
            TradeMarketLocation.SmugglersDen => "#FFB4273A",
            _ => "#FF444F5A"
        };

    private static string DefaultLocationName(TradeMarketLocation location) =>
        location switch
        {
            TradeMarketLocation.BlackMarket => "Black Market",
            TradeMarketLocation.MartlockMarket => "Martlock",
            TradeMarketLocation.ThetfordMarket => "Thetford",
            TradeMarketLocation.FortSterlingMarket => "Fort Sterling",
            TradeMarketLocation.LymhurstMarket => "Lymhurst",
            TradeMarketLocation.BridgewatchMarket => "Bridgewatch",
            TradeMarketLocation.CaerleonMarket => "Caerleon",
            TradeMarketLocation.BrecilienMarket => "Brecilien",
            TradeMarketLocation.SmugglersDen => "Smuggler's Den",
            _ => location.ToString()
        };

    private static string FormatAxisLabel(
        DateTime value,
        TradeProfitTimeAggregation aggregation,
        CultureInfo culture) => aggregation switch
    {
        TradeProfitTimeAggregation.Hour or TradeProfitTimeAggregation.Day =>
            value.ToString("HH:mm", culture),
        TradeProfitTimeAggregation.Week or TradeProfitTimeAggregation.Month =>
            value.ToString("dd.MM", culture),
        TradeProfitTimeAggregation.Year => value.ToString("MM.yy", culture),
        _ => value.ToString("g", culture)
    };

    private static string FormatNumber(long value, CultureInfo culture) =>
        value.ToString("N0", culture);

    private static string FormatRate(double value, CultureInfo culture) =>
        value.ToString("0.##", culture);

    private static DateTimeOffset ToUtcOffset(DateTime value) =>
        new(DateTime.SpecifyKind(value, DateTimeKind.Utc));

    private static string FormatChartNumber(double value, CultureInfo culture)
    {
        if (double.IsNaN(value))
        {
            value = 0;
        }
        else if (double.IsInfinity(value))
        {
            value = double.MaxValue;
        }

        return Math.Round(value).ToString("N0", culture);
    }

    private static CultureInfo ResolveCulture(string? cultureName)
    {
        try
        {
            return string.IsNullOrWhiteSpace(cultureName)
                ? CultureInfo.CurrentCulture
                : CultureInfo.GetCultureInfo(cultureName);
        }
        catch (CultureNotFoundException)
        {
            return CultureInfo.CurrentCulture;
        }
    }

    private void RefreshDiagramCharts()
    {
        var culture = ResolveCulture(Current.Source.Projection.CultureName);
        _profitOverTimeXAxes =
        [
            new Axis
            {
                LabelsRotation = 15,
                Labels = Current.ProfitOverTime
                    .Select(point => point.AxisLabel)
                    .ToArray()
            }
        ];
        _profitOverTimeYAxes =
        [
            new Axis
            {
                Labeler = value => FormatShortNumber(value, culture)
            }
        ];
        _profitOverTimeSeries = Current.ProfitOverTime.Count == 0
            ? []
            : new ObservableCollection<ISeries>(
            [
                CreateProfitOverTimeSeries(
                    isPositive: true,
                    new SKColor(0x34, 0x98, 0xDB),
                    culture),
                CreateProfitOverTimeSeries(
                    isPositive: false,
                    new SKColor(0xE2, 0x3B, 0x3E),
                    culture)
            ]);

        _profitByTimeOfDayXAxes =
        [
            new Axis
            {
                LabelsRotation = 0,
                Labels = Current.ProfitByTimeOfDayHourly
                    .Select(point => point.HourLabel)
                    .ToArray()
            }
        ];
        _profitByTimeOfDayYAxes =
        [
            new Axis
            {
                LabelsRotation = 0,
                Labeler = Current.TimeOfDayMetric ==
                    TradeTimeOfDayMetric.TradeCount
                    ? value => Math.Round(value).ToString("N0", culture)
                    : value => FormatShortNumber(value, culture)
            }
        ];

        var hourlyValues = Current.ProfitByTimeOfDayHourly
            .Select(GetTimeOfDayMetricValue)
            .ToArray();
        if (hourlyValues.Length == 0)
        {
            _profitByTimeOfDaySeries = [];
        }
        else
        {
            var series = new List<ISeries>
            {
                CreateTimeOfDaySeries(
                    isPositive: true,
                    new SKColor(0x35, 0xDB, 0x6C),
                    hourlyValues)
            };
            if (hourlyValues.Any(value => value < 0d))
            {
                series.Add(CreateTimeOfDaySeries(
                    isPositive: false,
                    new SKColor(0xFA, 0x49, 0x4C),
                    hourlyValues));
            }

            _profitByTimeOfDaySeries = new ObservableCollection<ISeries>(
                series);
        }
    }

    private ISeries CreateProfitOverTimeSeries(
        bool isPositive,
        SKColor color,
        CultureInfo culture) => new ColumnSeries<double>
    {
        Name = string.Empty,
        Values = Current.ProfitOverTime
            .Select(point => isPositive
                ? Math.Max(0d, point.NetProfit)
                : Math.Min(0d, point.NetProfit))
            .ToArray(),
        Stroke = null,
        Fill = new SolidColorPaint(color),
        MaxBarWidth = 20,
        YToolTipLabelFormatter = point =>
            FormatChartNumber(point.Coordinate.PrimaryValue, culture)
    };

    private ISeries CreateTimeOfDaySeries(
        bool isPositive,
        SKColor color,
        IReadOnlyList<double> values) => new ColumnSeries<double>
    {
        Name = string.Empty,
        Values = values.Select(value => isPositive
                ? Math.Max(0d, value)
                : Math.Min(0d, value))
            .ToArray(),
        Stroke = null,
        Fill = new SolidColorPaint(color),
        MaxBarWidth = 18,
        YToolTipLabelFormatter = point =>
        {
            var index = (int)Math.Round(point.Coordinate.SecondaryValue);
            return index >= 0
                   && index < Current.ProfitByTimeOfDayHourly.Count
                ? Current.ProfitByTimeOfDayHourly[index].Tooltip
                : string.Empty;
        }
    };

    private double GetTimeOfDayMetricValue(
        TradeTimeOfDayPointViewModel point) => Current.TimeOfDayMetric switch
    {
        TradeTimeOfDayMetric.AverageProfitPerTrade =>
            point.AverageProfitPerTrade,
        TradeTimeOfDayMetric.TradeCount => point.TradeCount,
        _ => point.NetProfit
    };

    private static string FormatShortNumber(
        double value,
        CultureInfo culture)
    {
        if (double.IsNaN(value))
        {
            return "0";
        }

        if (double.IsInfinity(value))
        {
            return double.MaxValue.ToString(CultureInfo.InvariantCulture);
        }

        var number = (decimal)value;
        if (number < -10_000_000)
        {
            return (number / 1_000_000m).ToString("#.##'M'", culture);
        }

        if (number < -1_000_000)
        {
            return (number / 1_000m).ToString("#.##'K'", culture);
        }

        if (number < -10_000)
        {
            return (number / 1_000m).ToString("#.##'K'", culture);
        }

        if (number < 1_000)
        {
            return number.ToString("N0", culture);
        }

        if (number < 10_000)
        {
            return (number / 1_000m).ToString("#.##'K'", culture);
        }

        if (number < 1_000_000)
        {
            return (number / 1_000m).ToString("#.##'K'", culture);
        }

        return (number / 1_000_000m).ToString("#.##'M'", culture);
    }

    private string T(string key) => _translations.Translate(key);

    private void ApplyInitialFixtureProjection()
    {
        if (_fixtureMode is not ("filtered" or "selected"))
        {
            return;
        }

        var options = _feature.Current.Projection.Options;
        options = _fixtureMode == "filtered"
            ? options with { SearchText = "Fixture manual" }
            : options with
            {
                SelectedRecordIds = Array.AsReadOnly(
                    _feature.Current.Session.Records
                        .OrderByDescending(record => record.Ticks)
                        .Take(2)
                        .Select(record => record.Id)
                        .Order()
                        .ToArray())
            };
        // UpdateProjectionAsync deliberately yields before taking its gate so
        // interactive requests remain cancellable. Running that operation on
        // the Avalonia thread and synchronously waiting here would deadlock
        // selected/filtered fixture startup when the continuation tries to
        // return to the same dispatcher. Fixture construction is synchronous,
        // so perform its isolated projection on the thread pool instead.
        Task.Run(() => _feature.UpdateProjectionAsync(
                options,
                new DateTimeOffset(options.To, TimeSpan.Zero)))
            .GetAwaiter()
            .GetResult();
    }

    private void RaisePresentationProperties()
    {
        OnPropertyChanged(nameof(Current));
        OnPropertyChanged(nameof(TradeTrackingGlyph));
        OnPropertyChanged(nameof(TradeTrackingBrush));
        OnPropertyChanged(nameof(TradeTrackingStatusText));
        OnPropertyChanged(nameof(TotalSalesSummaryText));
        OnPropertyChanged(nameof(TotalPurchasesSummaryText));
        OnPropertyChanged(nameof(TradeVolumeSummaryText));
        OnPropertyChanged(nameof(NetProfitSummaryText));
        OnPropertyChanged(nameof(NetProfitSummaryColor));
        OnPropertyChanged(nameof(NetProfitDeltaText));
        OnPropertyChanged(nameof(VolumeDeltaText));
        OnPropertyChanged(nameof(Text));
        OnPropertyChanged(nameof(Rows));
        OnPropertyChanged(nameof(OverviewPeriods));
        OnPropertyChanged(nameof(OverviewMetrics));
        OnPropertyChanged(nameof(MostExpensiveSale));
        OnPropertyChanged(nameof(MostExpensivePurchase));
        OnPropertyChanged(nameof(Rankings));
        OnPropertyChanged(nameof(RetentionOptions));
        OnPropertyChanged(nameof(SelectedRetentionOption));
        OnPropertyChanged(nameof(TierOptions));
        OnPropertyChanged(nameof(LevelOptions));
        OnPropertyChanged(nameof(LocationOptions));
        OnPropertyChanged(nameof(SelectedTierOption));
        OnPropertyChanged(nameof(SelectedLevelOption));
        OnPropertyChanged(nameof(SelectedLocationOption));
        OnPropertyChanged(nameof(SearchText));
        OnPropertyChanged(nameof(FromDate));
        OnPropertyChanged(nameof(ToDate));
        OnPropertyChanged(nameof(CanDeleteSelected));
        OnPropertyChanged(nameof(CanExport));
        OnPropertyChanged(nameof(CanReset));
        OnPropertyChanged(nameof(IsSelectAllActive));
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(ErrorMessage));
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(HasError));
        OnPropertyChanged(nameof(AggregationOptions));
        OnPropertyChanged(nameof(TimeOfDayModeOptions));
        OnPropertyChanged(nameof(TimeOfDayMetricOptions));
        OnPropertyChanged(nameof(SelectedAggregationOption));
        OnPropertyChanged(nameof(SelectedTimeOfDayModeOption));
        OnPropertyChanged(nameof(SelectedTimeOfDayMetricOption));
        OnPropertyChanged(nameof(IsTimeOfDayHeatmapVisible));
        OnPropertyChanged(nameof(IsTimeOfDayHourlyVisible));
        OnPropertyChanged(nameof(ProfitOverTimeSeries));
        OnPropertyChanged(nameof(ProfitOverTimeXAxes));
        OnPropertyChanged(nameof(ProfitOverTimeYAxes));
        OnPropertyChanged(nameof(ProfitByTimeOfDaySeries));
        OnPropertyChanged(nameof(ProfitByTimeOfDayXAxes));
        OnPropertyChanged(nameof(ProfitByTimeOfDayYAxes));
        OnPropertyChanged(nameof(LocationStatistics));
        OnPropertyChanged(nameof(LocationSortColumn));
        OnPropertyChanged(nameof(LocationSortDescending));
        OnPropertyChanged(nameof(PeriodComparison));
        OnPropertyChanged(nameof(TimeRangePresets));
        OnPropertyChanged(nameof(SelectedTimeRangePreset));
        OnPropertyChanged(nameof(TierFilterChips));
        OnPropertyChanged(nameof(EnchantmentFilterChips));
        OnPropertyChanged(nameof(LocationFilterChips));
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    private enum RankingKind
    {
        Profit,
        Roi,
        Sold,
        Bought
    }
}
