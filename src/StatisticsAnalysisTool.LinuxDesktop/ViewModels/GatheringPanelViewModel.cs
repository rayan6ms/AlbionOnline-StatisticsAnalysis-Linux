using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using LiveChartsCore;
using LiveChartsCore.Defaults;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using SkiaSharp;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Gathering;
using StatisticsAnalysisTool.ApplicationCore.Items;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;
using GatheringChartValueType = StatisticsAnalysisTool.ApplicationCore.Gathering.GatheringChartValueType;
using V10GatheringTimeRangeOption = StatisticsAnalysisTool.ApplicationCore.Gathering.GatheringTimeRangeOption;

namespace StatisticsAnalysisTool.LinuxDesktop.ViewModels;

internal sealed class GatheringRangeFilterItem
{
    public GatheringRangeFilterItem(V10GatheringTimeRangeOption option, string displayName)
    {
        Option = option;
        DisplayName = displayName;
    }

    public V10GatheringTimeRangeOption Option { get; }
    public string DisplayName { get; }
    public override string ToString() => DisplayName;
}

internal sealed class GatheringSessionFilterItem
{
    public GatheringSessionFilterItem(Guid? sessionId, string displayName, bool canDelete)
    {
        SessionId = sessionId;
        DisplayName = displayName;
        CanDelete = canDelete;
    }

    public Guid? SessionId { get; }
    public string DisplayName { get; }
    public bool CanDelete { get; }
    public override string ToString() => DisplayName;
}

internal sealed class GatheringChartValueOptionItem
{
    public GatheringChartValueOptionItem(GatheringChartValueType valueType, string displayName)
    {
        ValueType = valueType;
        DisplayName = displayName;
    }

    public GatheringChartValueType ValueType { get; }
    public string DisplayName { get; }
    public override string ToString() => DisplayName;
}

internal sealed class GatheringChartSeriesFilterItem : INotifyPropertyChanged
{
    private readonly Action _onChanged;
    private bool _isSelected;

    public GatheringChartSeriesFilterItem(
        GatheringResourceType resourceType,
        string displayName,
        string colorHex,
        bool isSelected,
        Action onChanged)
    {
        ResourceType = resourceType;
        DisplayName = displayName;
        ColorHex = colorHex;
        _isSelected = isSelected;
        _onChanged = onChanged;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public GatheringResourceType ResourceType { get; }
    public string DisplayName { get; }
    public string ColorHex { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value)
            {
                return;
            }

            _isSelected = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
            _onChanged();
        }
    }
}

internal sealed class GatheringResourceTypeRowViewModel
{
    public GatheringResourceTypeRowViewModel(
        GatheringResourceType resourceType,
        string name,
        string colorHex,
        string amountText,
        string valueText,
        string shareText)
    {
        ResourceType = resourceType;
        Name = name;
        ColorHex = colorHex;
        AmountText = amountText;
        ValueText = valueText;
        ShareText = shareText;
    }

    public GatheringResourceType ResourceType { get; }
    public string Name { get; }
    public string ColorHex { get; }
    public string AmountText { get; }
    public string ValueText { get; }
    public string ShareText { get; }
}

internal sealed class GatheringTopResourceRowViewModel : INotifyPropertyChanged
{
    private IImage? _icon;

    public GatheringTopResourceRowViewModel(
        int rank,
        string name,
        string tierLevel,
        string topLocation,
        string amountText,
        string valueText,
        IImage? icon = null)
    {
        Rank = rank;
        Name = name;
        TierLevel = tierLevel;
        TopLocation = topLocation;
        AmountText = amountText;
        ValueText = valueText;
        _icon = icon;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public int Rank { get; }
    public string Name { get; }
    public string TierLevel { get; }
    public string TopLocation { get; }
    public string AmountText { get; }
    public string ValueText { get; }

    public IImage? Icon
    {
        get => _icon;
        internal set
        {
            if (ReferenceEquals(_icon, value))
            {
                return;
            }

            _icon = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Icon)));
        }
    }
}

internal sealed class GatheringRecentRowViewModel : INotifyPropertyChanged
{
    private IImage? _icon;

    public GatheringRecentRowViewModel(
        string name,
        string tierLevel,
        string amountText,
        string valueText,
        string mapName,
        string timeText,
        IImage? icon = null)
    {
        Name = name;
        TierLevel = tierLevel;
        AmountText = amountText;
        ValueText = valueText;
        MapName = mapName;
        TimeText = timeText;
        _icon = icon;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Name { get; }
    public string TierLevel { get; }
    public string AmountText { get; }
    public string ValueText { get; }
    public string MapName { get; }
    public string TimeText { get; }

    public IImage? Icon
    {
        get => _icon;
        internal set
        {
            if (ReferenceEquals(_icon, value))
            {
                return;
            }

            _icon = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Icon)));
        }
    }
}

internal sealed class GatheringGroupedResourceRowViewModel : INotifyPropertyChanged
{
    private IImage? _icon;

    public GatheringGroupedResourceRowViewModel(
        string name,
        string tierLevel,
        string standardText,
        string bonusText,
        string premiumText,
        string totalText,
        string processesText,
        string fameText,
        string valueText,
        string mapName,
        IImage? icon = null)
    {
        Name = name;
        TierLevel = tierLevel;
        StandardText = standardText;
        BonusText = bonusText;
        PremiumText = premiumText;
        TotalText = totalText;
        ProcessesText = processesText;
        FameText = fameText;
        ValueText = valueText;
        MapName = mapName;
        _icon = icon;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Name { get; }
    public string TierLevel { get; }
    public string StandardText { get; }
    public string BonusText { get; }
    public string PremiumText { get; }
    public string TotalText { get; }
    public string ProcessesText { get; }
    public string FameText { get; }
    public string ValueText { get; }
    public string MapName { get; }

    public IImage? Icon
    {
        get => _icon;
        internal set
        {
            if (ReferenceEquals(_icon, value))
            {
                return;
            }

            _icon = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Icon)));
        }
    }
}

internal sealed class GatheringCategoryTabViewModel : INotifyPropertyChanged
{
    private string _totalValueText = "0";
    private string _valuePerHourText = "0/h";
    private string _totalAmountText = "0";
    private string _standardAmountText = "0";
    private string _bonusAmountText = "0";
    private string _premiumAmountText = "0";
    private string _processesText = "0";
    private string _fameText = "0";

    public GatheringCategoryTabViewModel(
        GatheringResourceType resourceType,
        string title,
        string accentColorHex)
    {
        ResourceType = resourceType;
        Title = title;
        AccentColorHex = accentColorHex;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public GatheringResourceType ResourceType { get; }
    public string Title { get; }
    public string AccentColorHex { get; }
    public ObservableCollection<GatheringGroupedResourceRowViewModel> Rows { get; } = [];

    public string TotalValueText { get => _totalValueText; set => SetField(ref _totalValueText, value); }
    public string ValuePerHourText { get => _valuePerHourText; set => SetField(ref _valuePerHourText, value); }
    public string TotalAmountText { get => _totalAmountText; set => SetField(ref _totalAmountText, value); }
    public string StandardAmountText { get => _standardAmountText; set => SetField(ref _standardAmountText, value); }
    public string BonusAmountText { get => _bonusAmountText; set => SetField(ref _bonusAmountText, value); }
    public string PremiumAmountText { get => _premiumAmountText; set => SetField(ref _premiumAmountText, value); }
    public string ProcessesText { get => _processesText; set => SetField(ref _processesText, value); }
    public string FameText { get => _fameText; set => SetField(ref _fameText, value); }
    public bool HasRows => Rows.Count > 0;

    public void NotifyRowsChanged() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasRows)));

    private void SetField(ref string field, string value, [CallerMemberName] string? propertyName = null)
    {
        if (string.Equals(field, value, StringComparison.Ordinal))
        {
            return;
        }

        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}

internal sealed class GatheringPanelViewModel : INotifyPropertyChanged, IDisposable
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, IImage?> IconCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly string[] LocationPalette =
    [
        "#3498DB", "#2ECC71", "#F1C40F", "#9B59B6", "#E67E22", "#7F8C8D"
    ];

    private readonly Func<DateTime> _utcNow;
    private readonly TimeZoneInfo _timeZone;
    private readonly SemaphoreSlim _hostGate = new(1, 1);
    private readonly Action<bool>? _onGatheringActiveChanged;
    private readonly Func<ItemCatalogEntry, CancellationToken, Task<IImage?>>? _itemImageResolver;
    private readonly IImage? _fallbackIcon;
    private readonly CancellationToken _cancellationToken;
    private readonly DelegateCommand _toggleGatheringActiveCommand;
    private readonly DelegateCommand _resetSessionCommand;
    private readonly DelegateCommand _deleteSessionCommand;

    private GatheringSessionHost? _host;
    private CurrentGatheringPriceTimeline? _priceTimeline;
    private CurrentGatheringPriceTimelineStore? _priceTimelineStore;
    private AlbionServerLocation _activeServer = AlbionServerLocation.Unknown;
    private GatheringSessionHostSnapshot _hostSnapshot = new([], [], null, null, false, false, false, null);
    private GatheringSessionStatisticsSnapshot? _projection;
    private ItemCatalog _itemCatalog = ItemCatalog.Empty;
    private WorldCatalog _worldCatalog = WorldCatalog.Empty;
    private DateTime? _overrideNowUtc;
    private bool _suppressSelectionCallbacks;
    private bool _disposed;

    private bool _isGatheringActive = true;
    private int _selectedTabIndex;
    private GatheringRangeFilterItem _selectedTimeRange;
    private GatheringSessionFilterItem? _selectedSessionFilter;
    private GatheringChartValueOptionItem _selectedChartValueType;
    private Axis[] _activityXAxes = [new Axis { Labels = Array.Empty<string>() }];
    private const double PieHoverPushout = 6;
    private string? _lastResourceValuePieFingerprint;
    private string? _lastActivityLineFingerprint;
    private string? _lastActivityLocationPieFingerprint;
    private readonly Dictionary<string, (ObservableValue Value, PieSeries<ObservableValue> Series, string ColorHex)> _resourceValuePieSlices = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (ObservableValue Value, PieSeries<ObservableValue> Series, string ColorHex)> _activityLocationPieSlices = new(StringComparer.Ordinal);

    // Summary KPIs
    private string _totalValueText = "0";
    private string _totalValuePerHourText = "0/h";
    private string _totalResourcesText = "0";
    private string _uniqueResourceTypesCountText = "0";
    private string _uniqueResourceTypesSubtitle = "0 unique resource types";
    private string _totalGatheringProcessesText = "0";
    private string _averageResourceValueText = "0";
    private string _bestSingleGatheringValueText = "0";

    // Best Resource
    private IImage? _bestResourceIcon;
    private string _bestResourceName = "—";
    private string _bestResourceValueText = "0";

    // Most Gathered Resource
    private IImage? _mostGatheredIcon;
    private string _mostGatheredTierLevel = string.Empty;
    private string _mostGatheredName = "—";
    private string _mostGatheredTimesText = "0";
    private string _mostGatheredAmountText = "0";
    private string _mostGatheredValueText = "0";
    private string _mostGatheredAvgPerGatherText = "0";

    // Best Gathering Map
    private IImage? _bestMapIcon;
    private string _bestMapName = "—";
    private string _bestMapTimesText = "0";
    private string _bestMapValueText = "0";
    private string _bestMapResourceTypeCountText = "0";
    private string _bestMapMostGatheredResourceName = "—";

    private string _statusMessage = string.Empty;

    public GatheringPanelViewModel(
        DashboardTranslations translations,
        Func<DateTime>? utcNow = null,
        TimeZoneInfo? timeZone = null,
        Action<bool>? onGatheringActiveChanged = null,
        Func<ItemCatalogEntry, CancellationToken, Task<IImage?>>? itemImageResolver = null,
        IImage? fallbackIcon = null,
        CancellationToken cancellationToken = default)
    {
        Translations = translations ?? throw new ArgumentNullException(nameof(translations));
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
        _timeZone = timeZone ?? TimeZoneInfo.Local;
        _onGatheringActiveChanged = onGatheringActiveChanged;
        _itemImageResolver = itemImageResolver;
        _fallbackIcon = fallbackIcon;
        _cancellationToken = cancellationToken;

        TimeRanges = GatheringTimeBuckets.Defaults
            .Select(option => new GatheringRangeFilterItem(option, FormatRangeOption(option)))
            .ToArray();
        _selectedTimeRange = TimeRanges.FirstOrDefault(x => x.Option == GatheringTimeBuckets.Default)
            ?? TimeRanges[0];

        ChartValueTypes =
        [
            new GatheringChartValueOptionItem(GatheringChartValueType.ResourceAmount, Translations.GatheringChartResourceAmount),
            new GatheringChartValueOptionItem(GatheringChartValueType.ResourceSilverValue, Translations.GatheringChartResourceSilverValue)
        ];
        _selectedChartValueType = ChartValueTypes[0];

        ChartSeriesFilters = GatheringOverview.ChartOrder
            .Select(type => new GatheringChartSeriesFilterItem(
                type,
                TranslateResourceType(type),
                ResolveResourceColor(type),
                true,
                RefreshProjection))
            .ToArray();

        WoodTab = new GatheringCategoryTabViewModel(GatheringResourceType.Wood, Translations.Wood, ResolveResourceColor(GatheringResourceType.Wood));
        FiberTab = new GatheringCategoryTabViewModel(GatheringResourceType.Fiber, Translations.Fiber, ResolveResourceColor(GatheringResourceType.Fiber));
        OreTab = new GatheringCategoryTabViewModel(GatheringResourceType.Ore, Translations.Ore, ResolveResourceColor(GatheringResourceType.Ore));
        HideTab = new GatheringCategoryTabViewModel(GatheringResourceType.Hide, Translations.Hide, ResolveResourceColor(GatheringResourceType.Hide));
        RockTab = new GatheringCategoryTabViewModel(GatheringResourceType.Rock, Translations.Rock, ResolveResourceColor(GatheringResourceType.Rock));
        FishingTab = new GatheringCategoryTabViewModel(GatheringResourceType.Fishing, Translations.Fishing, ResolveResourceColor(GatheringResourceType.Fishing));

        _toggleGatheringActiveCommand = new DelegateCommand(() => IsGatheringActive = !IsGatheringActive);
        _resetSessionCommand = new DelegateCommand(ExecuteResetSession);
        _deleteSessionCommand = new DelegateCommand(ExecuteDeleteSession, () => CanDeleteSelectedSession);

        SessionFilters.Add(new GatheringSessionFilterItem(null, Translations.AllSessions, false));
        _selectedSessionFilter = SessionFilters[0];

        RefreshProjection();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public DashboardTranslations Translations { get; }
    public IReadOnlyList<GatheringRangeFilterItem> TimeRanges { get; }
    public IReadOnlyList<GatheringChartValueOptionItem> ChartValueTypes { get; }
    public IReadOnlyList<GatheringChartSeriesFilterItem> ChartSeriesFilters { get; }

    public ObservableCollection<GatheringSessionFilterItem> SessionFilters { get; } = [];
    public ObservableCollection<ISeries> ResourceValueByTypeSeries { get; } = [];
    public ObservableCollection<ISeries> ActivitySeries { get; } = [];
    public ObservableCollection<ISeries> ActivityByLocationSeries { get; } = [];
    public ObservableCollection<GatheringResourceTypeRowViewModel> ResourceTypeSummaries { get; } = [];
    public ObservableCollection<GatheringTopResourceRowViewModel> TopGatheredResources { get; } = [];
    public ObservableCollection<GatheringRecentRowViewModel> RecentGatherings { get; } = [];

    public GatheringCategoryTabViewModel WoodTab { get; }
    public GatheringCategoryTabViewModel FiberTab { get; }
    public GatheringCategoryTabViewModel OreTab { get; }
    public GatheringCategoryTabViewModel HideTab { get; }
    public GatheringCategoryTabViewModel RockTab { get; }
    public GatheringCategoryTabViewModel FishingTab { get; }

    public ICommand ToggleGatheringActiveCommand => _toggleGatheringActiveCommand;
    public ICommand ResetSessionCommand => _resetSessionCommand;
    public ICommand DeleteSessionCommand => _deleteSessionCommand;

    public GatheringSessionStatisticsSnapshot? CurrentProjection => _projection;

    public bool IsGatheringActive
    {
        get => _isGatheringActive;
        set
        {
            if (SetField(ref _isGatheringActive, value))
            {
                OnPropertyChanged(nameof(TrackingToggleText));
                OnPropertyChanged(nameof(TrackingToggleGlyph));
                OnPropertyChanged(nameof(TrackingToggleAccent));
                _onGatheringActiveChanged?.Invoke(value);
            }
        }
    }

    public void SyncGatheringActiveFromParent(bool value)
    {
        if (SetField(ref _isGatheringActive, value, nameof(IsGatheringActive)))
        {
            OnPropertyChanged(nameof(TrackingToggleText));
            OnPropertyChanged(nameof(TrackingToggleGlyph));
            OnPropertyChanged(nameof(TrackingToggleAccent));
        }
    }

    public string TrackingToggleText => IsGatheringActive
        ? Translations.TrackingIsActive
        : Translations.TrackingIsNotActive;
    public string TrackingToggleGlyph => IsGatheringActive ? "\uf205" : "\uf204";
    public string TrackingToggleAccent => IsGatheringActive ? "#3498DB" : "#9BA7B4";

    public int SelectedTabIndex
    {
        get => _selectedTabIndex;
        set => SetField(ref _selectedTabIndex, value);
    }

    public GatheringRangeFilterItem SelectedTimeRange
    {
        get => _selectedTimeRange;
        set
        {
            if (value is not null && SetField(ref _selectedTimeRange, value))
            {
                RefreshProjection();
            }
        }
    }

    public GatheringSessionFilterItem? SelectedSessionFilter
    {
        get => _selectedSessionFilter;
        set
        {
            if (SetField(ref _selectedSessionFilter, value))
            {
                OnPropertyChanged(nameof(CanDeleteSelectedSession));
                _deleteSessionCommand.RaiseCanExecuteChanged();
                if (!_suppressSelectionCallbacks)
                {
                    _ = SelectSessionAsync(value?.SessionId);
                }
            }
        }
    }

    public bool CanDeleteSelectedSession =>
        SelectedSessionFilter?.CanDelete == true && SelectedSessionFilter.SessionId.HasValue;

    public GatheringChartValueOptionItem SelectedChartValueType
    {
        get => _selectedChartValueType;
        set
        {
            if (value is not null && SetField(ref _selectedChartValueType, value))
            {
                RefreshProjection();
            }
        }
    }

    public Axis[] ActivityXAxes
    {
        get => _activityXAxes;
        private set => SetField(ref _activityXAxes, value);
    }

    public SolidColorPaint ChartLegendTextPaint { get; } = new(SKColor.Parse("#C8D2DC"));

    // Summary & Detail card bindings
    public string TotalValueText { get => _totalValueText; private set => SetField(ref _totalValueText, value); }
    public string TotalValuePerHourText { get => _totalValuePerHourText; private set => SetField(ref _totalValuePerHourText, value); }
    public string TotalResourcesText { get => _totalResourcesText; private set => SetField(ref _totalResourcesText, value); }
    public string UniqueResourceTypesCountText { get => _uniqueResourceTypesCountText; private set => SetField(ref _uniqueResourceTypesCountText, value); }
    public string UniqueResourceTypesSubtitle { get => _uniqueResourceTypesSubtitle; private set => SetField(ref _uniqueResourceTypesSubtitle, value); }
    public string TotalGatheringProcessesText { get => _totalGatheringProcessesText; private set => SetField(ref _totalGatheringProcessesText, value); }
    public string AverageResourceValueText { get => _averageResourceValueText; private set => SetField(ref _averageResourceValueText, value); }
    public string BestSingleGatheringValueText { get => _bestSingleGatheringValueText; private set => SetField(ref _bestSingleGatheringValueText, value); }

    public IImage? BestResourceIcon { get => _bestResourceIcon; private set => SetField(ref _bestResourceIcon, value); }
    public string BestResourceName { get => _bestResourceName; private set => SetField(ref _bestResourceName, value); }
    public string BestResourceValueText { get => _bestResourceValueText; private set => SetField(ref _bestResourceValueText, value); }

    public IImage? MostGatheredIcon { get => _mostGatheredIcon; private set => SetField(ref _mostGatheredIcon, value); }
    public string MostGatheredTierLevel { get => _mostGatheredTierLevel; private set => SetField(ref _mostGatheredTierLevel, value); }
    public string MostGatheredName { get => _mostGatheredName; private set => SetField(ref _mostGatheredName, value); }
    public string MostGatheredTimesText { get => _mostGatheredTimesText; private set => SetField(ref _mostGatheredTimesText, value); }
    public string MostGatheredAmountText { get => _mostGatheredAmountText; private set => SetField(ref _mostGatheredAmountText, value); }
    public string MostGatheredValueText { get => _mostGatheredValueText; private set => SetField(ref _mostGatheredValueText, value); }
    public string MostGatheredAvgPerGatherText { get => _mostGatheredAvgPerGatherText; private set => SetField(ref _mostGatheredAvgPerGatherText, value); }

    public IImage? BestMapIcon { get => _bestMapIcon; private set => SetField(ref _bestMapIcon, value); }
    public string BestMapName { get => _bestMapName; private set => SetField(ref _bestMapName, value); }
    public string BestMapTimesText { get => _bestMapTimesText; private set => SetField(ref _bestMapTimesText, value); }
    public string BestMapValueText { get => _bestMapValueText; private set => SetField(ref _bestMapValueText, value); }
    public string BestMapResourceTypeCountText { get => _bestMapResourceTypeCountText; private set => SetField(ref _bestMapResourceTypeCountText, value); }
    public string BestMapMostGatheredResourceName { get => _bestMapMostGatheredResourceName; private set => SetField(ref _bestMapMostGatheredResourceName, value); }

    public string StatusMessage
    {
        get => _statusMessage;
        private set
        {
            if (SetField(ref _statusMessage, value))
            {
                OnPropertyChanged(nameof(HasStatusMessage));
            }
        }
    }

    public bool HasStatusMessage => !string.IsNullOrWhiteSpace(_statusMessage);

    public void SetCatalogs(ItemCatalog itemCatalog, WorldCatalog worldCatalog)
    {
        _itemCatalog = itemCatalog ?? ItemCatalog.Empty;
        _worldCatalog = worldCatalog ?? WorldCatalog.Empty;
        RefreshProjection();
    }

    public void ApplyHostSnapshot(GatheringSessionHostSnapshot snapshot, DateTime? nowUtc = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        _hostSnapshot = snapshot;
        _overrideNowUtc = nowUtc;
        RefreshProjection();
    }

    public bool HasActivePriceTimeline => _priceTimeline is not null;

    public async Task InitializeHostAsync(
        AlbionServerLocation server,
        string sessionDirectory,
        string? isolatedUserDataRoot = null,
        CancellationToken cancellationToken = default)
    {
        if (server is not (AlbionServerLocation.America or AlbionServerLocation.Asia or AlbionServerLocation.Europe))
        {
            return;
        }

        GatheringSessionHostSnapshot current;
        await _hostGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_host is not null && _activeServer == server)
            {
                return;
            }

            if (_host is not null)
            {
                await SaveLockedAsync(_utcNow(), cancellationToken).ConfigureAwait(false);
            }

            CurrentGatheringPriceTimeline? timeline = null;
            CurrentGatheringPriceTimelineStore? timelineStore = null;
            if (!string.IsNullOrWhiteSpace(isolatedUserDataRoot) && _itemCatalog.Count > 0)
            {
                var paths = new IsolatedServerUserDataPaths(isolatedUserDataRoot);
                timelineStore = new CurrentGatheringPriceTimelineStore(paths, server);
                timeline = new CurrentGatheringPriceTimeline(
                    paths,
                    server,
                    _itemCatalog.Entries,
                    isReady: () => true,
                    new CurrentPriceAcquisitionPhases(
                        policy: _ => true,
                        vault: (_, _) => { },
                        equipment: (_, _, _) => { },
                        utcNow: _utcNow));

                var loadedTimeline = await timelineStore.LoadAsync(cancellationToken).ConfigureAwait(false);
                if (loadedTimeline.Recovery is { } recovery)
                {
                    try
                    {
                        await timeline.RestoreRecoveryAsync(recovery, cancellationToken).ConfigureAwait(false);
                    }
                    catch (Exception)
                    {
                        // Ignore stale or catalog-mismatched timeline recovery; start fresh cleanly.
                    }
                }
            }

            var store = new GatheringSessionRecordStore(sessionDirectory, server);
            var host = new GatheringSessionHost(
                store,
                ResolveGatheringItemContext,
                ResolveWorldClusterTypeString,
                resolveOriginalItemName: ResolveOriginalItemName,
                currentPriceProvider: timeline);
            await host.LoadAsync(_utcNow(), cancellationToken).ConfigureAwait(false);
            _host = host;
            _priceTimeline = timeline;
            _priceTimelineStore = timelineStore;
            _activeServer = server;
            current = host.Current;
        }
        finally
        {
            _hostGate.Release();
        }

        await RunOnUiAsync(() =>
        {
            _hostSnapshot = current;
            _overrideNowUtc = null;
            RefreshProjection();
            OnPropertyChanged(nameof(HasActivePriceTimeline));
        }).ConfigureAwait(false);
    }

    public async Task SaveDurableStateAsync(
        DateTime? nowUtc = null,
        CancellationToken cancellationToken = default)
    {
        await _hostGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await SaveLockedAsync(nowUtc ?? _utcNow(), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _hostGate.Release();
        }
    }

    private async Task SaveLockedAsync(DateTime nowUtc, CancellationToken cancellationToken)
    {
        if (_host is not null)
        {
            await _host.SaveAsync(nowUtc, cancellationToken).ConfigureAwait(false);
        }

        if (_priceTimeline is not null && _priceTimelineStore is not null)
        {
            var recovery = await _priceTimeline.CaptureRecoveryAsync(cancellationToken).ConfigureAwait(false);
            await _priceTimelineStore.SaveAsync(recovery, cancellationToken).ConfigureAwait(false);
        }
    }

    private bool _isHostVisible = true;
    private bool _projectionRefreshPending;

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
            if (value && _projectionRefreshPending)
            {
                _projectionRefreshPending = false;
                RefreshProjection();
            }
        }
    }

    public async Task HandleLiveSnapshotAsync(
        TrackingPacketSnapshot snapshot,
        string? mainTrackingCharacterName = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        GatheringSessionHostSnapshot updated;
        await _hostGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_host is null)
            {
                return;
            }

            if (_priceTimeline is not null)
            {
                await _priceTimeline.AcquireAsync(snapshot, cancellationToken).ConfigureAwait(false);
            }

            updated = await _host.ApplyAsync(
                snapshot,
                IsGatheringActive,
                mainTrackingCharacterName,
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _hostGate.Release();
        }

        await RunOnUiAsync(() =>
        {
            if (ReferenceEquals(_hostSnapshot, updated) && _overrideNowUtc is null)
            {
                return;
            }

            _hostSnapshot = updated;
            _overrideNowUtc = null;
            if (_isHostVisible)
            {
                _projectionRefreshPending = false;
                RefreshProjection();
            }
            else
            {
                _projectionRefreshPending = true;
            }
        }).ConfigureAwait(false);
    }

    public async Task SelectSessionAsync(Guid? sessionId, CancellationToken cancellationToken = default)
    {
        if (_host is not null)
        {
            GatheringSessionHostSnapshot? current = null;
            await _hostGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (_host is not null)
                {
                    await _host.SelectAsync(sessionId, cancellationToken).ConfigureAwait(false);
                    current = _host.Current;
                }
            }
            finally
            {
                _hostGate.Release();
            }

            if (current is not null)
            {
                await RunOnUiAsync(() =>
                {
                    _hostSnapshot = current;
                    RefreshProjection();
                }).ConfigureAwait(false);
                return;
            }
        }

        await RunOnUiAsync(() =>
        {
            _hostSnapshot = _hostSnapshot with { SelectedSessionId = sessionId };
            RefreshProjection();
        }).ConfigureAwait(false);
    }

    public async Task ResetSessionAsync(CancellationToken cancellationToken = default)
    {
        if (_host is null)
        {
            return;
        }

        GatheringSessionHostSnapshot? current = null;
        await _hostGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_host is not null)
            {
                await _host.ResetAsync(_utcNow(), cancellationToken).ConfigureAwait(false);
                current = _host.Current;
            }
        }
        finally
        {
            _hostGate.Release();
        }

        if (current is not null)
        {
            await RunOnUiAsync(() =>
            {
                _hostSnapshot = current;
                RefreshProjection();
            }).ConfigureAwait(false);
        }
    }

    public async Task DeleteSelectedSessionAsync(CancellationToken cancellationToken = default)
    {
        var selectedId = SelectedSessionFilter?.SessionId;
        if (!selectedId.HasValue || !CanDeleteSelectedSession)
        {
            return;
        }

        if (_host is not null)
        {
            GatheringSessionHostSnapshot? current = null;
            await _hostGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (_host is not null)
                {
                    await _host.DeleteAsync(selectedId.Value, _utcNow(), cancellationToken).ConfigureAwait(false);
                    current = _host.Current;
                }
            }
            finally
            {
                _hostGate.Release();
            }

            if (current is not null)
            {
                await RunOnUiAsync(() =>
                {
                    _hostSnapshot = current;
                    RefreshProjection();
                }).ConfigureAwait(false);
                return;
            }
        }

        await RunOnUiAsync(() =>
        {
            var remainingRows = _hostSnapshot.Rows.Where(r => r.SessionId != selectedId.Value).ToArray();
            var remainingChoices = _hostSnapshot.Choices.Where(c => c.SessionId != selectedId.Value).ToArray();
            _hostSnapshot = _hostSnapshot with
            {
                Rows = remainingRows,
                Choices = remainingChoices,
                SelectedSessionId = null
            };
            RefreshProjection();
        }).ConfigureAwait(false);
    }

    public void RefreshProjection()
    {
        var nowUtc = _overrideNowUtc ?? _utcNow();
        if (nowUtc.Kind != DateTimeKind.Utc)
        {
            nowUtc = nowUtc.ToUniversalTime();
        }

        var selectedTypes = ChartSeriesFilters
            .Where(x => x.IsSelected)
            .Select(x => x.ResourceType)
            .ToHashSet();

        var culture = Translations.Culture;
        var snapshot = GatheringSessionProjection.Create(
            _hostSnapshot,
            SelectedTimeRange.Option,
            nowUtc,
            _timeZone,
            ResolveShopSubCategory2,
            ResolveMapDisplayName,
            ResolveClusterType,
            culture,
            Translations.AllSessions,
            Translations.NoData,
            Translations.OtherMaps,
            SelectedChartValueType.ValueType,
            selectedTypes);

        _projection = snapshot;
        ApplyProjectionToViewModel(snapshot, culture);
    }

    private void ApplyProjectionToViewModel(GatheringSessionStatisticsSnapshot snapshot, CultureInfo culture)
    {
        var overview = snapshot.Overview;

        TotalValueText = snapshot.TotalValue.ToString("N0", culture);
        TotalValuePerHourText = $"{Math.Round(snapshot.TotalValuePerHour).ToString("N0", culture)}/{Translations.HourAbbreviation}";
        TotalResourcesText = snapshot.TotalResources.ToString("N0", culture);
        UniqueResourceTypesCountText = overview.UniqueResourceTypes.ToString("N0", culture);
        UniqueResourceTypesSubtitle = $"{overview.UniqueResourceTypes.ToString("N0", culture)} {Translations.UniqueResourceTypes}";
        TotalGatheringProcessesText = snapshot.TotalGatheringProcesses.ToString("N0", culture);
        AverageResourceValueText = Math.Round(overview.AverageResourceValue).ToString("N0", culture);
        BestSingleGatheringValueText = overview.BestSingleGatheringValue.ToString("N0", culture);

        if (overview.BestResource is { } bestRes)
        {
            BestResourceIcon = ResolveItemIcon(bestRes.UniqueName, img => BestResourceIcon = img);
            BestResourceName = ResolveItemDisplayName(bestRes.UniqueName);
            BestResourceValueText = bestRes.TotalValue.ToString("N0", culture);
        }
        else
        {
            BestResourceIcon = null;
            BestResourceName = "—";
            BestResourceValueText = "0";
        }

        if (overview.MostGatheredResourceDetails is { } mostRes)
        {
            MostGatheredIcon = ResolveItemIcon(mostRes.UniqueName, img => MostGatheredIcon = img);
            MostGatheredTierLevel = ResolveItemTierLevel(mostRes.UniqueName);
            MostGatheredName = ResolveItemDisplayName(mostRes.UniqueName);
            MostGatheredTimesText = mostRes.TimesGathered.ToString("N0", culture);
            MostGatheredAmountText = mostRes.TotalAmount.ToString("N0", culture);
            MostGatheredValueText = mostRes.TotalValue.ToString("N0", culture);
            MostGatheredAvgPerGatherText = Math.Round(mostRes.AverageValuePerGather).ToString("N0", culture);
        }
        else
        {
            MostGatheredIcon = null;
            MostGatheredTierLevel = string.Empty;
            MostGatheredName = "—";
            MostGatheredTimesText = "0";
            MostGatheredAmountText = "0";
            MostGatheredValueText = "0";
            MostGatheredAvgPerGatherText = "0";
        }

        if (overview.BestGatheringMap is { } bestMap)
        {
            BestMapIcon = ResolveClusterIcon(bestMap.ClusterType);
            BestMapName = bestMap.Name;
            BestMapTimesText = bestMap.TimesGathered.ToString("N0", culture);
            BestMapValueText = bestMap.TotalValue.ToString("N0", culture);
            BestMapResourceTypeCountText = bestMap.ResourceTypeCount.ToString("N0", culture);
            BestMapMostGatheredResourceName = string.IsNullOrWhiteSpace(bestMap.MostGatheredResource)
                ? "—"
                : ResolveItemDisplayName(bestMap.MostGatheredResource);
        }
        else
        {
            BestMapIcon = ResolveClusterIcon(GatheringClusterType.Unknown);
            BestMapName = "—";
            BestMapTimesText = "0";
            BestMapValueText = "0";
            BestMapResourceTypeCountText = "0";
            BestMapMostGatheredResourceName = "—";
        }

        SyncSessionFilters(snapshot.Sessions, snapshot.SelectedSessionId);
        UpdateCharts(snapshot);
        UpdateTables(snapshot, culture);
        UpdateCategoryTabs(snapshot.Categories, culture);

        StatusMessage = !string.IsNullOrWhiteSpace(snapshot.Error) ? snapshot.Error! : string.Empty;
    }

    private void SyncSessionFilters(IReadOnlyList<GatheringSessionLabel> labels, Guid? selectedSessionId)
    {
        _suppressSelectionCallbacks = true;
        try
        {
            SessionFilters.Clear();
            if (labels.Count == 0)
            {
                SessionFilters.Add(new GatheringSessionFilterItem(null, Translations.AllSessions, false));
            }
            else
            {
                foreach (var label in labels)
                {
                    SessionFilters.Add(new GatheringSessionFilterItem(
                        label.Choice.SessionId,
                        label.Label,
                        label.Choice.CanDelete));
                }
            }

            var match = SessionFilters.FirstOrDefault(x => x.SessionId == selectedSessionId)
                ?? SessionFilters[0];
            SetField(ref _selectedSessionFilter, match, nameof(SelectedSessionFilter));
            OnPropertyChanged(nameof(CanDeleteSelectedSession));
            _deleteSessionCommand.RaiseCanExecuteChanged();
        }
        finally
        {
            _suppressSelectionCallbacks = false;
        }
    }

    private void UpdateCharts(GatheringSessionStatisticsSnapshot snapshot)
    {
        // Pie 1: Resource Value by Type
        var valuePieFingerprint = BuildResourceValuePieFingerprint(snapshot);
        if (!string.Equals(_lastResourceValuePieFingerprint, valuePieFingerprint, StringComparison.Ordinal))
        {
            _lastResourceValuePieFingerprint = valuePieFingerprint;
            var valueSlices = new List<(string Key, string Name, double Value, string ColorHex)>();
            foreach (var summary in snapshot.Overview.ResourceTypeSummaries)
            {
                if (summary.Value <= 0)
                {
                    continue;
                }

                var colorHex = ResolveResourceColor(summary.ResourceType);
                var name = TranslateResourceType(summary.ResourceType);
                valueSlices.Add(($"{(int)summary.ResourceType}|{name}", name, summary.Value, colorHex));
            }

            UpdatePieSeriesInPlace(
                ResourceValueByTypeSeries,
                _resourceValuePieSlices,
                valueSlices);
        }

        // Line Chart: Gathering Activity Over Time
        var activityLineFingerprint = BuildActivityLineFingerprint(snapshot);
        if (!string.Equals(_lastActivityLineFingerprint, activityLineFingerprint, StringComparison.Ordinal))
        {
            _lastActivityLineFingerprint = activityLineFingerprint;
            ActivityXAxes =
            [
                new Axis
                {
                    Labels = snapshot.Buckets.Select(b => b.Label).ToArray(),
                    LabelsPaint = new SolidColorPaint(SKColor.Parse("#A9B5C1")),
                    TextSize = 11
                }
            ];

            ActivitySeries.Clear();
            foreach (var series in snapshot.Series)
            {
                var color = SKColor.Parse(ResolveResourceColor(series.ResourceType));
                ActivitySeries.Add(new LineSeries<double>
                {
                    Name = TranslateResourceType(series.ResourceType),
                    Values = series.Values.ToArray(),
                    Fill = null,
                    GeometrySize = 4,
                    Stroke = new SolidColorPaint(color, 2),
                    GeometryStroke = new SolidColorPaint(color, 2),
                    YToolTipLabelFormatter = point => FormatChartTooltipNumber(point.Coordinate.PrimaryValue)
                });
            }
        }

        // Pie 2: Gathering Activity by Location
        var locationPieFingerprint = BuildActivityLocationPieFingerprint(snapshot);
        if (!string.Equals(_lastActivityLocationPieFingerprint, locationPieFingerprint, StringComparison.Ordinal))
        {
            _lastActivityLocationPieFingerprint = locationPieFingerprint;
            var locationSlices = new List<(string Key, string Name, double Value, string ColorHex)>();
            foreach (var loc in snapshot.Overview.LocationSummaries)
            {
                if (loc.TotalValue <= 0)
                {
                    continue;
                }

                var hex = LocationPalette[Math.Clamp(loc.PaletteIndex, 0, LocationPalette.Length - 1)];
                locationSlices.Add((loc.Name, loc.Name, loc.TotalValue, hex));
            }

            UpdatePieSeriesInPlace(
                ActivityByLocationSeries,
                _activityLocationPieSlices,
                locationSlices);
        }
    }

    private static void UpdatePieSeriesInPlace(
        ObservableCollection<ISeries> targetSeries,
        Dictionary<string, (ObservableValue Value, PieSeries<ObservableValue> Series, string ColorHex)> trackedSlices,
        IReadOnlyList<(string Key, string Name, double Value, string ColorHex)> slices)
    {
        var sameKeySet = trackedSlices.Count == slices.Count
                         && targetSeries.Count == slices.Count;
        if (sameKeySet)
        {
            for (var i = 0; i < slices.Count; i++)
            {
                if (!trackedSlices.ContainsKey(slices[i].Key))
                {
                    sameKeySet = false;
                    break;
                }
            }
        }

        if (sameKeySet)
        {
            for (var i = 0; i < slices.Count; i++)
            {
                var slice = slices[i];
                var tracked = trackedSlices[slice.Key];
                tracked.Value.Value = slice.Value;
                if (!string.Equals(tracked.ColorHex, slice.ColorHex, StringComparison.Ordinal))
                {
                    tracked.Series.Fill = new SolidColorPaint(SKColor.Parse(slice.ColorHex));
                    trackedSlices[slice.Key] = (tracked.Value, tracked.Series, slice.ColorHex);
                }
            }

            return;
        }

        targetSeries.Clear();
        trackedSlices.Clear();
        foreach (var slice in slices)
        {
            var observableValue = new ObservableValue(slice.Value);
            var pieSeries = new PieSeries<ObservableValue>
            {
                Name = slice.Name,
                Values = [observableValue],
                Fill = new SolidColorPaint(SKColor.Parse(slice.ColorHex)),
                Stroke = null,
                HoverPushout = PieHoverPushout,
                ToolTipLabelFormatter = point => FormatChartTooltipNumber(point.Coordinate.PrimaryValue)
            };
            trackedSlices[slice.Key] = (observableValue, pieSeries, slice.ColorHex);
            targetSeries.Add(pieSeries);
        }
    }

    private static string FormatChartTooltipNumber(double value) =>
        Math.Round(value).ToString("N0", CultureInfo.CurrentCulture);

    private string BuildResourceValuePieFingerprint(GatheringSessionStatisticsSnapshot snapshot)
    {
        var sb = new System.Text.StringBuilder(128);
        foreach (var summary in snapshot.Overview.ResourceTypeSummaries)
        {
            if (summary.Value <= 0)
            {
                continue;
            }

            sb.Append((int)summary.ResourceType).Append(':')
              .Append(TranslateResourceType(summary.ResourceType)).Append(':')
              .Append(BitConverter.DoubleToInt64Bits(summary.Value)).Append(';');
        }

        return sb.ToString();
    }

    private string BuildActivityLineFingerprint(GatheringSessionStatisticsSnapshot snapshot)
    {
        var sb = new System.Text.StringBuilder(256);
        sb.Append(snapshot.Buckets.Count).Append('|');
        foreach (var bucket in snapshot.Buckets)
        {
            sb.Append(bucket.Label).Append('\x1F');
        }

        sb.Append('|').Append(snapshot.Series.Count).Append('|');
        foreach (var series in snapshot.Series)
        {
            sb.Append((int)series.ResourceType).Append(':')
              .Append(TranslateResourceType(series.ResourceType)).Append(':');
            foreach (var value in series.Values)
            {
                sb.Append(BitConverter.DoubleToInt64Bits(value)).Append(',');
            }

            sb.Append(';');
        }

        return sb.ToString();
    }

    private static string BuildActivityLocationPieFingerprint(GatheringSessionStatisticsSnapshot snapshot)
    {
        var sb = new System.Text.StringBuilder(128);
        foreach (var loc in snapshot.Overview.LocationSummaries)
        {
            if (loc.TotalValue <= 0)
            {
                continue;
            }

            sb.Append(loc.Name).Append(':')
              .Append(loc.PaletteIndex).Append(':')
              .Append(BitConverter.DoubleToInt64Bits(loc.TotalValue)).Append(';');
        }

        return sb.ToString();
    }

    private void UpdateTables(GatheringSessionStatisticsSnapshot snapshot, CultureInfo culture)
    {
        ResourceTypeSummaries.Clear();
        foreach (var item in snapshot.Overview.ResourceTypeSummaries)
        {
            ResourceTypeSummaries.Add(new GatheringResourceTypeRowViewModel(
                item.ResourceType,
                TranslateResourceType(item.ResourceType),
                ResolveResourceColor(item.ResourceType),
                item.Amount.ToString("N0", culture),
                item.Value.ToString("N0", culture),
                $"{item.SharePercentage.ToString("N1", culture)}%"));
        }

        TopGatheredResources.Clear();
        foreach (var item in snapshot.Overview.TopGatheredResources)
        {
            var topRow = new GatheringTopResourceRowViewModel(
                item.Rank,
                ResolveItemDisplayName(item.UniqueName),
                ResolveItemTierLevel(item.UniqueName),
                item.TopLocation,
                item.TotalAmount.ToString("N0", culture),
                item.TotalValue.ToString("N0", culture),
                _fallbackIcon);
            HydrateItemIcon(item.UniqueName, img => topRow.Icon = img);
            TopGatheredResources.Add(topRow);
        }

        RecentGatherings.Clear();
        foreach (var row in snapshot.Overview.RecentGatherings)
        {
            var uniqueName = row.UniqueItemName ?? string.Empty;
            var totalAmount = unchecked(row.GainedStandardAmount + row.GainedBonusAmount + row.GainedPremiumBonusAmount);
            var totalValue = GatheringStatisticsMath.RowValue(totalAmount, row.EstimatedMarketValueInternal);
            var localTime = TimeZoneInfo.ConvertTimeFromUtc(new DateTime(row.Timestamp, DateTimeKind.Utc), _timeZone);
            var recentRow = new GatheringRecentRowViewModel(
                ResolveItemDisplayName(uniqueName),
                ResolveItemTierLevel(uniqueName),
                totalAmount.ToString("N0", culture),
                totalValue.ToString("N0", culture),
                ResolveMapDisplayName(row.ClusterIndex ?? string.Empty, row.MapType, row.InstanceName ?? string.Empty),
                localTime.ToString("g", culture),
                _fallbackIcon);
            HydrateItemIcon(uniqueName, img => recentRow.Icon = img);
            RecentGatherings.Add(recentRow);
        }
    }

    private void UpdateCategoryTabs(IReadOnlyList<GatheringCategoryStatistics> categories, CultureInfo culture)
    {
        var byType = categories.ToDictionary(x => x.ResourceType);
        UpdateCategoryTab(WoodTab, byType.GetValueOrDefault(GatheringResourceType.Wood), culture);
        UpdateCategoryTab(FiberTab, byType.GetValueOrDefault(GatheringResourceType.Fiber), culture);
        UpdateCategoryTab(OreTab, byType.GetValueOrDefault(GatheringResourceType.Ore), culture);
        UpdateCategoryTab(HideTab, byType.GetValueOrDefault(GatheringResourceType.Hide), culture);
        UpdateCategoryTab(RockTab, byType.GetValueOrDefault(GatheringResourceType.Rock), culture);
        UpdateCategoryTab(FishingTab, byType.GetValueOrDefault(GatheringResourceType.Fishing), culture);
    }

    private void UpdateCategoryTab(
        GatheringCategoryTabViewModel tab,
        GatheringCategoryStatistics? stats,
        CultureInfo culture)
    {
        tab.Rows.Clear();
        if (stats is null)
        {
            tab.TotalValueText = "0";
            tab.ValuePerHourText = $"0/{Translations.HourAbbreviation}";
            tab.TotalAmountText = "0";
            tab.StandardAmountText = "0";
            tab.BonusAmountText = "0";
            tab.PremiumAmountText = "0";
            tab.ProcessesText = "0";
            tab.FameText = "0";
            tab.NotifyRowsChanged();
            return;
        }

        tab.TotalValueText = stats.TotalValue.ToString("N0", culture);
        tab.ValuePerHourText = $"{Math.Round(stats.ValuePerHour).ToString("N0", culture)}/{Translations.HourAbbreviation}";
        tab.TotalAmountText = stats.Resources.Sum(r => (long)r.GainedTotalAmount).ToString("N0", culture);
        tab.StandardAmountText = stats.Resources.Sum(r => (long)r.GainedStandardAmount).ToString("N0", culture);
        tab.BonusAmountText = stats.Resources.Sum(r => (long)r.GainedBonusAmount).ToString("N0", culture);
        tab.PremiumAmountText = stats.Resources.Sum(r => (long)r.GainedPremiumBonusAmount).ToString("N0", culture);
        tab.ProcessesText = stats.Resources.Sum(r => (long)(r.HasBeenFished ? 1 : r.MiningProcesses)).ToString("N0", culture);
        tab.FameText = stats.Resources.Sum(r => (long)r.GainedFame).ToString("N0", culture);

        foreach (var r in stats.Resources.OrderByDescending(x => x.TotalMarketValue).ThenByDescending(x => x.GainedTotalAmount))
        {
            var groupedRow = new GatheringGroupedResourceRowViewModel(
                ResolveItemDisplayName(r.UniqueName),
                ResolveItemTierLevel(r.UniqueName),
                r.GainedStandardAmount.ToString("N0", culture),
                r.GainedBonusAmount.ToString("N0", culture),
                r.GainedPremiumBonusAmount.ToString("N0", culture),
                r.GainedTotalAmount.ToString("N0", culture),
                (r.HasBeenFished ? 1 : r.MiningProcesses).ToString("N0", culture),
                r.GainedFame.ToString("N0", culture),
                r.TotalMarketValue.ToString("N0", culture),
                ResolveMapDisplayName(r.ClusterIndex, GatheringMapType.Unknown, string.Empty),
                _fallbackIcon);
            HydrateItemIcon(r.UniqueName, img => groupedRow.Icon = img);
            tab.Rows.Add(groupedRow);
        }

        tab.NotifyRowsChanged();
    }

    private IImage? ResolveItemIcon(string uniqueName, Action<IImage> applyAsync)
    {
        if (_itemImageResolver is null
            || string.IsNullOrWhiteSpace(uniqueName)
            || _cancellationToken.IsCancellationRequested
            || !TryResolveCatalogEntry(uniqueName, out var entry))
        {
            return _fallbackIcon;
        }

        var loadTask = _itemImageResolver(entry, _cancellationToken);
        if (loadTask.IsCompletedSuccessfully)
        {
            return loadTask.Result ?? _fallbackIcon;
        }

        _ = AwaitItemIconAsync(loadTask, applyAsync);
        return _fallbackIcon;
    }

    private void HydrateItemIcon(string uniqueName, Action<IImage> apply)
    {
        if (_itemImageResolver is null
            || string.IsNullOrWhiteSpace(uniqueName)
            || _cancellationToken.IsCancellationRequested
            || !TryResolveCatalogEntry(uniqueName, out var entry))
        {
            return;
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

    private bool TryResolveCatalogEntry(string uniqueName, out ItemCatalogEntry entry)
    {
        if (_itemCatalog.TryGet(uniqueName, out var direct) && direct is not null)
        {
            entry = direct;
            return true;
        }

        var atIndex = uniqueName.IndexOf('@', StringComparison.Ordinal);
        if (atIndex > 0 && _itemCatalog.TryGet(uniqueName[..atIndex], out var baseEntry) && baseEntry is not null)
        {
            entry = baseEntry;
            return true;
        }

        entry = null!;
        return false;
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

    private GatheringItemContext? ResolveGatheringItemContext(int itemIndex)
    {
        if (!_itemCatalog.TryGet(itemIndex, out var entry) || entry is null)
        {
            return null;
        }

        var fame = 0;
        if (entry.GatheringMetadata?.FameValue is { } fameStr
            && double.TryParse(fameStr, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
        {
            fame = (int)Math.Round(parsed);
        }

        return new GatheringItemContext(entry.UniqueName, fame);
    }

    private string? ResolveOriginalItemName(string uniqueName)
    {
        return _itemCatalog.TryGet(uniqueName, out var entry) && entry is not null
            ? entry.UniqueName
            : uniqueName;
    }

    private string? ResolveWorldClusterTypeString(string clusterIndex)
    {
        return _worldCatalog.TryGet(clusterIndex, out var entry) ? entry?.Type : null;
    }

    private string? ResolveShopSubCategory2(string uniqueName)
    {
        if (_itemCatalog.TryGet(uniqueName, out var entry) && entry is not null)
        {
            if (!string.IsNullOrWhiteSpace(entry.ShopSubCategory2))
            {
                return entry.ShopSubCategory2;
            }

            if (!string.IsNullOrWhiteSpace(entry.GatheringMetadata?.ShopSubCategory2))
            {
                return entry.GatheringMetadata.ShopSubCategory2;
            }
        }

        if (uniqueName.Contains("_WOOD", StringComparison.OrdinalIgnoreCase)) return "wood";
        if (uniqueName.Contains("_FIBER", StringComparison.OrdinalIgnoreCase)) return "fiber";
        if (uniqueName.Contains("_HIDE", StringComparison.OrdinalIgnoreCase)) return "hide";
        if (uniqueName.Contains("_ORE", StringComparison.OrdinalIgnoreCase)) return "ore";
        if (uniqueName.Contains("_ROCK", StringComparison.OrdinalIgnoreCase)) return "rock";
        return string.Empty;
    }

    private string ResolveMapDisplayName(string clusterIndex, GatheringMapType mapType, string instanceName)
    {
        if (!string.IsNullOrWhiteSpace(instanceName))
        {
            return instanceName;
        }

        if (!string.IsNullOrWhiteSpace(clusterIndex))
        {
            var resolved = _worldCatalog.ResolveDisplayName(clusterIndex, null, Translations.Translate);
            if (!string.IsNullOrWhiteSpace(resolved))
            {
                return resolved;
            }
        }

        return mapType != GatheringMapType.Unknown ? mapType.ToString() : Translations.Unknown;
    }

    private GatheringClusterType ResolveClusterType(string clusterIndex)
    {
        var type = ResolveWorldClusterTypeString(clusterIndex);
        if (string.IsNullOrWhiteSpace(type))
        {
            return GatheringClusterType.Unknown;
        }

        if (type.Contains("SAFEAREA", StringComparison.OrdinalIgnoreCase)) return GatheringClusterType.SafeArea;
        if (type.Contains("YELLOW", StringComparison.OrdinalIgnoreCase)) return GatheringClusterType.Yellow;
        if (type.Contains("RED", StringComparison.OrdinalIgnoreCase)) return GatheringClusterType.Red;
        if (type.Contains("BLACK", StringComparison.OrdinalIgnoreCase) || type.Contains("TUNNEL", StringComparison.OrdinalIgnoreCase)) return GatheringClusterType.Black;
        if (type.Contains("CORRUPTED", StringComparison.OrdinalIgnoreCase)) return GatheringClusterType.Corrupted;
        if (type.Contains("EXPEDITION", StringComparison.OrdinalIgnoreCase)) return GatheringClusterType.Expedition;
        if (type.Contains("ISLAND", StringComparison.OrdinalIgnoreCase)) return GatheringClusterType.PlayerIsland;
        return GatheringClusterType.Unknown;
    }

    private string ResolveItemDisplayName(string uniqueName)
    {
        if (string.IsNullOrWhiteSpace(uniqueName))
        {
            return "—";
        }

        return _itemCatalog.TryGet(uniqueName, out var entry) && entry is not null
            ? entry.GetLocalizedName(Translations.CultureName)
            : uniqueName;
    }

    private string ResolveItemTierLevel(string uniqueName)
    {
        if (_itemCatalog.TryGet(uniqueName, out var entry) && entry is not null)
        {
            return entry.TierLevel;
        }

        return string.Empty;
    }

    private string TranslateResourceType(GatheringResourceType type) => type switch
    {
        GatheringResourceType.Wood => Translations.Wood,
        GatheringResourceType.Fiber => Translations.Fiber,
        GatheringResourceType.Hide => Translations.Hide,
        GatheringResourceType.Ore => Translations.Ore,
        GatheringResourceType.Rock => Translations.Rock,
        GatheringResourceType.Fishing => Translations.Fishing,
        _ => Translations.Unknown
    };

    private string FormatRangeOption(V10GatheringTimeRangeOption option) => option.Unit switch
    {
        GatheringTimeRangeUnit.Minute => $"{option.BucketCount} min",
        GatheringTimeRangeUnit.Hour => option.BucketCount == 1
            ? $"1 {Translations.HourAbbreviation}"
            : $"{option.BucketCount} {Translations.Hours}",
        GatheringTimeRangeUnit.Day => option.BucketCount == 7
            ? Translations.Last7Days
            : option.BucketCount == 30
                ? Translations.Last30Days
                : $"{option.BucketCount} {Translations.Days}",
        _ => option.BucketCount.ToString(Translations.Culture)
    };

    private static string ResolveResourceColor(GatheringResourceType type) => type switch
    {
        GatheringResourceType.Wood => "#8D6E63",
        GatheringResourceType.Fiber => "#66BB6A",
        GatheringResourceType.Hide => "#FFA726",
        GatheringResourceType.Ore => "#42A5F5",
        GatheringResourceType.Rock => "#BDBDBD",
        GatheringResourceType.Fishing => "#26C6DA",
        _ => "#7F8C8D"
    };

    private static IImage? ResolveClusterIcon(GatheringClusterType clusterType)
    {
        var file = clusterType switch
        {
            GatheringClusterType.SafeArea => "map_blue_icon.png",
            GatheringClusterType.Yellow => "map_yellow_icon.png",
            GatheringClusterType.Red => "map_red_icon.png",
            GatheringClusterType.Black => "map_black_icon.png",
            GatheringClusterType.Corrupted => "map_orange_icon.png",
            _ => "map_white_icon.png"
        };
        return TryLoadAsset($"avares://StatisticsAnalysisTool.LinuxDesktop/Assets/{file}");
    }

    private static IImage? TryLoadAsset(string uri)
    {
        if (IconCache.TryGetValue(uri, out var cached))
        {
            return cached;
        }

        try
        {
            using var stream = AssetLoader.Open(new Uri(uri));
            var image = new Bitmap(stream);
            IconCache[uri] = image;
            return image;
        }
        catch
        {
            IconCache[uri] = null;
            return null;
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

    private async void ExecuteResetSession()
    {
        try
        {
            await ResetSessionAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await RunOnUiAsync(() => StatusMessage = ex.Message).ConfigureAwait(false);
        }
    }

    private async void ExecuteDeleteSession()
    {
        try
        {
            await DeleteSelectedSessionAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await RunOnUiAsync(() => StatusMessage = ex.Message).ConfigureAwait(false);
        }
    }

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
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
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            Task.Run(async () =>
            {
                await SaveDurableStateAsync(_utcNow(), cts.Token).ConfigureAwait(false);
                if (_priceTimeline is not null)
                {
                    await _priceTimeline.QuiesceAsync(cts.Token).ConfigureAwait(false);
                }
            }, cts.Token).Wait(TimeSpan.FromSeconds(3));
        }
        catch
        {
            // Ignore shutdown flush errors on dispose.
        }
    }
}
