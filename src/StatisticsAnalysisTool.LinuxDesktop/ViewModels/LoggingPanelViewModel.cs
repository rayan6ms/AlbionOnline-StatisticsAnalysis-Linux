using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using Avalonia.Media;
using Avalonia.Threading;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Logging;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.LinuxDesktop.Services;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.LinuxDesktop.ViewModels;

internal sealed class LoggingFilterOptionViewModel : INotifyPropertyChanged
{
    private readonly Action<bool>? _changed;
    private bool _isSelected;

    public LoggingFilterOptionViewModel(
        string name,
        bool isSelected,
        Action<bool>? changed = null)
    {
        Name = name;
        _isSelected = isSelected;
        _changed = changed;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public string Name { get; }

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
            PropertyChanged?.Invoke(
                this,
                new PropertyChangedEventArgs(nameof(IsSelected)));
            _changed?.Invoke(value);
        }
    }
}

internal sealed class LoggingItemImageViewModel : INotifyPropertyChanged
{
    private readonly ItemCatalogEntry? _item;
    private readonly Func<ItemCatalogEntry, CancellationToken, Task<IImage?>>? _resolver;
    private readonly CancellationToken _cancellationToken;
    private IImage? _icon;
    private bool _loadRequested;

    public LoggingItemImageViewModel(
        ItemCatalogEntry? item,
        IImage? fallbackIcon,
        Func<ItemCatalogEntry, CancellationToken, Task<IImage?>>? resolver,
        CancellationToken cancellationToken,
        bool deferLoad = false)
    {
        _item = item;
        _resolver = resolver;
        _cancellationToken = cancellationToken;
        _icon = fallbackIcon;

        if (!deferLoad)
        {
            EnsureLoaded();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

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

    internal void EnsureLoaded()
    {
        if (_loadRequested
            || _item is null
            || _resolver is null
            || _cancellationToken.IsCancellationRequested)
        {
            return;
        }

        _loadRequested = true;
        var loadTask = _resolver(_item, _cancellationToken);
        if (loadTask.IsCompletedSuccessfully)
        {
            if (loadTask.Result is { } cached)
            {
                Icon = cached;
            }

            return;
        }

        _ = AwaitLoadAsync(loadTask, _cancellationToken);
    }

    private async Task AwaitLoadAsync(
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
        catch (OperationCanceledException) when (
            cancellationToken.IsCancellationRequested)
        {
        }
    }
}

internal sealed record LoggingFameNotificationViewModel(
    string TotalPlayerFame,
    string TotalGainedFame,
    string ZoneFame,
    string PremiumFame,
    string SatchelFame,
    bool IsBonusFactorActive,
    string BonusFactorPercent);

internal sealed record LoggingSilverNotificationViewModel(
    string TotalGainedSilver,
    string ClusterBonus,
    string PremiumBonus,
    string ClusterTax,
    bool IsPremium);

internal sealed record LoggingFactionNotificationViewModel(
    int CityFaction,
    string GainedPoints,
    string PremiumPoints,
    string TotalPoints,
    string CoinImageUri,
    string FlagImageUri);

internal sealed record LoggingLootNotificationViewModel(
    int ItemIndex,
    string UniqueName,
    string DisplayName,
    string TierLevel,
    LoggingLootCategory Category,
    int Quantity,
    string QuantityText,
    long UnitEstimatedMarketValue,
    string EstimatedMarketValue,
    bool IsLootedFromMob,
    string LootedByName,
    string LootedByGuild,
    string LootedByAlliance,
    string LootedFromName,
    string LootedFromGuild,
    string LootedFromAlliance,
    ItemCatalogEntry? Item,
    LoggingItemImageViewModel Image)
{
    public string LootedByAffiliation =>
        CurrentPlayerAffiliationFormatter.Format(LootedByGuild, LootedByAlliance);
    public bool HasLootedByAffiliation =>
        !string.IsNullOrEmpty(LootedByAffiliation);
    public string LootedFromAffiliation =>
        CurrentPlayerAffiliationFormatter.Format(LootedFromGuild, LootedFromAlliance);
    public bool HasLootedFromAffiliation =>
        !string.IsNullOrEmpty(LootedFromAffiliation);
}

internal sealed record LoggingKillNotificationViewModel(
    string DiedName,
    string DiedGuild,
    string KilledBy,
    string KilledByGuild,
    string DiedAlliance = "",
    string KilledByAlliance = "")
{
    public string DiedAffiliation =>
        CurrentPlayerAffiliationFormatter.Format(DiedGuild, DiedAlliance);
    public bool HasDiedAffiliation => !string.IsNullOrEmpty(DiedAffiliation);
    public string KilledByAffiliation =>
        CurrentPlayerAffiliationFormatter.Format(KilledByGuild, KilledByAlliance);
    public bool HasKilledByAffiliation => !string.IsNullOrEmpty(KilledByAffiliation);
}

internal sealed record LoggingNotificationRowViewModel(
    long SourceSequence,
    LoggingNotificationKind Kind,
    string Time,
    string ClusterText,
    LoggingFameNotificationViewModel? Fame,
    LoggingSilverNotificationViewModel? Silver,
    LoggingFactionNotificationViewModel? Faction,
    LoggingLootNotificationViewModel? Loot,
    LoggingKillNotificationViewModel? Kill)
{
    public bool IsFame => Kind == LoggingNotificationKind.Fame;
    public bool IsSilver => Kind == LoggingNotificationKind.Silver;
    public bool IsFactionStanding =>
        Kind == LoggingNotificationKind.FactionStanding;
    public bool IsFactionPoints =>
        Kind == LoggingNotificationKind.FactionPoints;
    public bool IsLoot => Kind == LoggingNotificationKind.Loot;
    public bool IsKill => Kind == LoggingNotificationKind.Kill;
    public bool HasCluster => !string.IsNullOrWhiteSpace(ClusterText);
}

internal sealed record LoggingTextViewModel(
    string Logging,
    string LootComparator,
    string Notifications,
    string Stats,
    string Search,
    string Reset,
    string ExportCsv,
    string ExportJson,
    string YouHave,
    string Fame,
    string Silver,
    string FactionPoints,
    string FactionStanding,
    string Gained,
    string Looted,
    string From,
    string WasKilledBy,
    string TotalLootValue,
    string LootValuePerHour,
    string ComparatorFilters,
    string ComparatorChestInput,
    string ComparatorComparison,
    string ComparatorActions,
    string ComparatorSavedState,
    string ChestLogPlaceholder,
    string LoadChestText,
    string UploadChestFiles,
    string AddLootLogFiles,
    string CompareLogs,
    string DeleteChestLogs,
    string DeleteAllLogs,
    string SaveComparatorState,
    string LoadComparatorState,
    string DeleteComparatorState,
    string RemoveComparatorPlayer,
    string EstimatedMarketValue,
    string Save,
    string Cancel,
    string SaveNamePrompt,
    string InfoChestHeader,
    IReadOnlyList<string> InfoChestDescriptions,
    string InfoColorHeader,
    IReadOnlyList<string> InfoColorDescriptions,
    string InfoLootLogHeader,
    string InfoLootLogDescription,
    string TrackingIsActive = "Tracking is active",
    string TrackingIsNotActive = "Tracking is not active");

internal sealed record LoggingStatisticsEntryViewModel(
    int Rank,
    string Name,
    string Value,
    string Detail,
    int ItemIndex,
    string UniqueName,
    ItemCatalogEntry? Item,
    LoggingItemImageViewModel Image);

internal enum LoggingStatisticsSectionKind
{
    LootSummary,
    BestSingleLoot,
    HighestKillValue,
    HighestLootedValue,
    MostLootedItems,
    MostKills,
    MostDeaths
}

internal sealed record LoggingStatisticsSectionViewModel(
    LoggingStatisticsSectionKind Kind,
    string Title,
    string AccentColor,
    IReadOnlyList<LoggingStatisticsEntryViewModel> Entries);

internal sealed record LoggingStatisticsViewModel(
    bool HasData,
    string TotalLootValue,
    string LootValuePerHour,
    string TotalFame,
    string FamePerHour,
    string TotalSilver,
    string SilverPerHour,
    string TotalFactionPoints,
    string FactionPointsPerHour,
    IReadOnlyList<LoggingStatisticsSectionViewModel> Sections)
{
    public LoggingStatisticsSectionViewModel BestSingleLoot => Sections[1];
    public LoggingStatisticsSectionViewModel HighestKillValue => Sections[2];
    public LoggingStatisticsSectionViewModel HighestLootedValue => Sections[3];
    public LoggingStatisticsSectionViewModel MostLootedItems => Sections[4];
    public LoggingStatisticsSectionViewModel MostKills => Sections[5];
    public LoggingStatisticsSectionViewModel MostDeaths => Sections[6];
}

internal sealed record LootComparatorItemViewModel(
    DateTimeOffset PickupTime,
    int ItemIndex,
    int Quantity,
    string QuantityText,
    string LootedByName,
    string LootedFromName,
    string LootedFromGuild,
    bool IsTrash,
    LootComparatorItemStatus Status,
    bool IsFromChestLog,
    bool IsVisible,
    string UniqueName,
    string DisplayName,
    string TierLevel,
    LootComparatorItemType ItemType,
    string ToolTip,
    string OverlayColor,
    double OverlayOpacity,
    ItemCatalogEntry? Item,
    LoggingItemImageViewModel Image,
    bool ShowOverlay);

internal sealed record LootComparatorPlayerViewModel(
    string PlayerName,
    string PlayerGuild,
    string PlayerAlliance,
    string DisplayName,
    bool IsVisible,
    long TotalEstimatedMarketValue,
    string TotalEstimatedMarketValueText,
    bool ShowEstimatedMarketValue,
    IReadOnlyList<LootComparatorItemViewModel> Items)
{
    public IReadOnlyList<LootComparatorItemViewModel> VisibleItems =>
        Items.Where(item => item.IsVisible).ToArray();
    public string AffiliationText =>
        CurrentPlayerAffiliationFormatter.Format(PlayerGuild, PlayerAlliance);
    public bool HasAffiliation => !string.IsNullOrEmpty(AffiliationText);
}

internal sealed record LootComparatorStoredStateViewModel(
    string Name,
    DateTimeOffset CreatedAt,
    string DirectoryPath,
    int ChestLogEntryCount,
    int LootLogEntryCount);

internal sealed record LoggingPanelPresentation(
    LoggingFeaturePresentation Source,
    IReadOnlyList<LoggingNotificationRowViewModel> Notifications,
    LoggingStatisticsViewModel Statistics,
    IReadOnlyList<LootComparatorPlayerViewModel> ComparatorPlayers,
    IReadOnlyList<LoggingFilterOptionViewModel> NotificationFilters,
    IReadOnlyList<LoggingFilterOptionViewModel> TrackingFilters,
    IReadOnlyList<LoggingFilterOptionViewModel> StatusFilters,
    IReadOnlyList<LoggingFilterOptionViewModel> TierFilters,
    IReadOnlyList<LoggingFilterOptionViewModel> TypeFilters,
    IReadOnlyList<LoggingFilterOptionViewModel> GuildFilters,
    IReadOnlyList<LootComparatorStoredStateViewModel> StoredStates,
    LootComparatorStoredStateViewModel? SelectedStoredState,
    string NotificationFilterSummary,
    string TrackingSummary,
    string StatusFilterSummary,
    string TierFilterSummary,
    string TypeFilterSummary,
    string GuildFilterSummary,
    string ComparatorLogCountSummary,
    string ComparatorLogCountToolTip,
    string ErrorText)
{
    public LoggingSessionPresentationState SessionState =>
        Source.SessionState;
    public LootComparatorPresentationState ComparatorState =>
        Source.ComparatorState;
    public TrackingSessionStatus TrackingStatus => Source.TrackingStatus;
    public string TrackingMessage => Source.TrackingMessage;
    public bool IsBusy => Source.IsBusy;
    public bool IsNotBusy => !Source.IsBusy;
    public bool CanExport => Source.CanExport;
    public bool CanCompare => Source.CanCompare;
    public bool CanSaveState => Source.CanSaveState;
    public bool CanLoadState => Source.CanLoadState;
    public bool CanDeleteState => Source.CanDeleteState;
    public bool HasErrors => Source.Errors.Count > 0;
    public bool HasSequenceGap => Source.Session.HasSequenceGap;
    public bool IsLoggingTrackingActive => Source.IsLoggingTrackingActive;
    public bool IsLootComparatorTrackingActive =>
        Source.IsLootComparatorTrackingActive;
    public string LoggingTrackingToggleGlyph =>
        Source.IsLoggingTrackingActive ? "\uF205" : "\uF204";
    public string ComparatorTrackingToggleGlyph =>
        Source.IsLootComparatorTrackingActive ? "\uF205" : "\uF204";
    public string LoggingTrackingToggleColor =>
        Source.IsLoggingTrackingActive ? "#2280BF" : "#9AA5B1";
    public string ComparatorTrackingToggleColor =>
        Source.IsLootComparatorTrackingActive ? "#2280BF" : "#9AA5B1";
    public IReadOnlyList<LootComparatorPlayerViewModel> VisiblePlayers =>
        ComparatorPlayers.Where(player => player.IsVisible).ToArray();
}

internal sealed class LoggingPanelViewModel : INotifyPropertyChanged
{
    private readonly LoggingFeatureAdapter _feature;
    private readonly DashboardTranslations _translations;
    private readonly Func<int, ItemCatalogEntry?> _itemResolver;
    private readonly Func<string, long> _estimatedValueResolver;
    private readonly IImage? _fallbackItemImage;
    private readonly Func<ItemCatalogEntry, CancellationToken, Task<IImage?>>?
        _itemImageResolver;
    private readonly CancellationToken _cancellationToken;
    private readonly Action<LoggingTrackingOptions, LoggingFilterOptions>?
        _saveSettings;
    private LoggingPanelPresentation _current;
    private bool _isFixture;
    private int _initialContentTabIndex;
    private int _initialTopTabIndex;
    private string _chestLogText = string.Empty;
    private bool _isComparatorInfoVisible;
    private bool _isComparatorHoverFixture;

    public LoggingPanelViewModel(
        LoggingFeatureAdapter feature,
        DashboardTranslations translations,
        Func<int, ItemCatalogEntry?> itemResolver,
        Func<string, long> estimatedValueResolver,
        IImage? fallbackItemImage = null,
        Func<ItemCatalogEntry, CancellationToken, Task<IImage?>>?
            itemImageResolver = null,
        CancellationToken cancellationToken = default,
        Action<LoggingTrackingOptions, LoggingFilterOptions>?
            saveSettings = null)
    {
        _feature = feature ?? throw new ArgumentNullException(nameof(feature));
        _translations = translations
            ?? throw new ArgumentNullException(nameof(translations));
        _itemResolver = itemResolver
            ?? throw new ArgumentNullException(nameof(itemResolver));
        _estimatedValueResolver = estimatedValueResolver
            ?? throw new ArgumentNullException(nameof(estimatedValueResolver));
        _fallbackItemImage = fallbackItemImage;
        _itemImageResolver = itemImageResolver;
        _cancellationToken = cancellationToken;
        _saveSettings = saveSettings;
        Text = new LoggingTextViewModel(
            T("LOGGING"),
            T("LOOT_COMPARATOR"),
            T("NOTIFICATIONS"),
            T("STATS"),
            T("SEARCH"),
            T("RESET_TRACKING_NOTIFICATIONS"),
            T("EXPORT_LOOT_TO_FILE"),
            T("EXPORT_LOOT_TO_JSON_FILE"),
            T("YOU_HAVE"),
            T("FAME"),
            T("SILVER"),
            T("FACTION_POINTS"),
            T("FACTION_FLAG_POINTS"),
            T("GAINED"),
            T("LOOTED"),
            T("FROM"),
            T("WAS_KILLED_BY"),
            T("TOTAL_LOOT_VALUE"),
            T("LOOT_VALUE_PER_HOUR"),
            T("LOOT_COMPARATOR_FILTERS"),
            T("LOOT_COMPARATOR_CHEST_LOG_INPUT"),
            T("LOOT_COMPARATOR_COMPARISON"),
            T("LOOT_COMPARATOR_ACTIONS"),
            T("LOOT_COMPARATOR_SAVED_STATE"),
            T("CHEST_LOG_TEXT_PLACEHOLDER"),
            T("LOAD_CHEST_LOG_TEXT"),
            T("UPLOAD_CHEST_FILES"),
            T("ADD_LOOT_LOG_FILES"),
            T("COMPARE_LOGS"),
            T("DELETE_CHEST_LOGS"),
            T("DELETE_ALL_LOGS"),
            T("SAVE_LOOT_COMPARATOR_STATE"),
            T("LOAD_LOOT_COMPARATOR_STATE"),
            T("DELETE_LOOT_COMPARATOR_STATE"),
            T("REMOVE_PLAYER_FROM_LOOT_COMPARATOR"),
            T("EST_MARKET_VALUE"),
            T("SAVE"),
            T("CANCEL"),
            T("LOOT_COMPARATOR_SAVE_NAME_PROMPT"),
            T("HOW_DO_I_GET_THE_CHEST_LOGS"),
            Enumerable.Range(1, 7)
                .Select(index => T($"LOOT_COMPARATOR_DESCRIPTION_{index}"))
                .ToArray(),
            T("WHAT_THE_ITEM_SLOTS_COLORS_MEAN"),
            new[] { "GRAY", "GREEN", "BLUE", "RED" }
                .Select(color => T(
                    $"LOOT_COMPARATOR_SLOTS_COLORS_DESCRIPTION_{color}"))
                .ToArray(),
            T("LOOT_COMPARATOR_HEADER_LOOT_LOG_FILES"),
            T("LOOT_COMPARATOR_DESCRIPTION_8"),
            T("TRACKING_IS_ACTIVE"),
            T("TRACKING_IS_NOT_ACTIVE"));
        _current = CreatePresentation(_feature.Current);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public LoggingPanelPresentation Current => _current;
    public LoggingTextViewModel Text { get; }
    public bool IsFixture => _isFixture;
    public int InitialContentTabIndex
    {
        get => _initialContentTabIndex;
        set
        {
            if (_initialContentTabIndex != value)
            {
                _initialContentTabIndex = value;
                OnPropertyChanged();
            }
        }
    }

    public int InitialTopTabIndex
    {
        get => _initialTopTabIndex;
        set
        {
            if (_initialTopTabIndex != value)
            {
                _initialTopTabIndex = value;
                OnPropertyChanged();
            }
        }
    }
    public bool IsComparatorInfoVisible
    {
        get => _isComparatorInfoVisible;
        set
        {
            if (_isComparatorInfoVisible == value)
            {
                return;
            }

            _isComparatorInfoVisible = value;
            OnPropertyChanged();
        }
    }

    public string ChestLogText
    {
        get => _chestLogText;
        set
        {
            var next = value ?? string.Empty;
            if (string.Equals(_chestLogText, next, StringComparison.Ordinal))
            {
                return;
            }

            _chestLogText = next;
            OnPropertyChanged();
        }
    }

    public LootComparatorStoredStateViewModel? SelectedStoredState
    {
        get => _current.SelectedStoredState;
        set
        {
            var next = value?.DirectoryPath;
            if (string.Equals(
                    next,
                    _current.SelectedStoredState?.DirectoryPath,
                    PathComparison))
            {
                return;
            }

            SetCurrent(_feature.SelectStoredState(next));
            OnPropertyChanged();
        }
    }
    public string SearchText
    {
        get => _current.Source.Session.SearchText;
        set
        {
            var searchText = value ?? string.Empty;
            if (string.Equals(
                    searchText,
                    _current.Source.Session.SearchText,
                    StringComparison.Ordinal))
            {
                return;
            }

            SetCurrent(_feature.SetLoggingFilters(
                _current.Source.Session.Filters,
                searchText));
        }
    }

    public void Refresh()
    {
        SetCurrent(_feature.Current);
    }

    public string LoggingTrackingStatusText =>
        _current.IsLoggingTrackingActive
            ? Text.TrackingIsActive
            : Text.TrackingIsNotActive;

    public string ComparatorTrackingStatusText =>
        _current.IsLootComparatorTrackingActive
            ? Text.TrackingIsActive
            : Text.TrackingIsNotActive;

    public void ToggleLoggingTracking() =>
        SetLoggingTrackingActive(!_current.IsLoggingTrackingActive);

    public void SetLoggingTrackingActive(bool isActive) =>
        SetCurrent(_feature.SetLoggingTrackingActive(isActive));

    public void ToggleLootComparatorTracking() =>
        SetLootComparatorTrackingActive(!_current.IsLootComparatorTrackingActive);

    public void SetLootComparatorTrackingActive(bool isActive) =>
        SetCurrent(_feature.SetLootComparatorTrackingActive(isActive));

    public string ExportPlayerV10Csv(string playerName) =>
        _feature.ExportPlayerV10Csv(playerName);

    public void ApplyFixture(string? fixture, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(fixture))
        {
            return;
        }

        var normalized = fixture.Trim().ToLowerInvariant();
        _initialContentTabIndex = normalized == "stats" ? 1 : 0;
        _initialTopTabIndex = normalized.StartsWith(
            "comparator-",
            StringComparison.Ordinal)
            ? 1
            : 0;
        _isComparatorInfoVisible = normalized == "comparator-info";
        _isComparatorHoverFixture = normalized == "comparator-hover";
        _current = CreatePresentation(
            LoggingFixtureData.Apply(_feature, normalized, now));
        _isFixture = true;
        OnPropertyChanged(nameof(Current));
        OnPropertyChanged(nameof(IsFixture));
        OnPropertyChanged(nameof(InitialContentTabIndex));
        OnPropertyChanged(nameof(InitialTopTabIndex));
        OnPropertyChanged(nameof(IsComparatorInfoVisible));
    }

    public async Task ResetAsync()
    {
        var operation = _feature.ResetAsync(
            new LoggingConfirmationRequest(
                LoggingConfirmationKind.ResetNotifications,
                T("RESET_TRACKING_NOTIFICATIONS"),
                T("SURE_YOU_WANT_TO_RESET_TRACKING_NOTIFICATIONS")),
            cancellationToken: _cancellationToken);
        SetCurrent(_feature.Current);
        SetCurrent(await operation.ConfigureAwait(false));
    }

    public Task ExportCsvAsync() => ExportAsync(LoggingExportFormat.Csv);
    public Task ExportJsonAsync() => ExportAsync(LoggingExportFormat.Json);

    public async Task ImportChestFilesAsync()
    {
        var operation = _feature.ImportChestFilesAsync(
            cancellationToken: _cancellationToken);
        SetCurrent(_feature.Current);
        SetCurrent(await operation.ConfigureAwait(false));
    }

    public async Task ImportLootLogFilesAsync()
    {
        var operation = _feature.ImportLootLogFilesAsync(
            cancellationToken: _cancellationToken);
        SetCurrent(_feature.Current);
        SetCurrent(await operation.ConfigureAwait(false));
    }

    public async Task ImportChestTextAsync()
    {
        var before = _feature.Current.Comparator.ChestLogEntries.Count;
        var operation = _feature.ImportChestTextAsync(
            ChestLogText,
            cancellationToken: _cancellationToken);
        SetCurrent(_feature.Current);
        var result = await operation.ConfigureAwait(false);
        SetCurrent(result);
        if (result.Comparator.ChestLogEntries.Count > before)
        {
            if (Avalonia.Application.Current is null || Dispatcher.UIThread.CheckAccess())
            {
                ChestLogText = string.Empty;
            }
            else
            {
                Dispatcher.UIThread.Post(() => ChestLogText = string.Empty);
            }
        }
    }

    public void Compare() => SetCurrent(_feature.Compare());
    public void ClearChestLogs() => SetCurrent(_feature.ClearChestLogs());
    public void ClearLootLogs() => SetCurrent(_feature.ClearLootLogs());
    public void ClearAllComparatorLogs() =>
        SetCurrent(_feature.ClearAllComparatorLogs());

    public void RemovePlayer(string playerName)
    {
        if (!string.IsNullOrWhiteSpace(playerName))
        {
            SetCurrent(_feature.RemovePlayer(playerName));
        }
    }

    public async Task SaveStateAsync(string name)
    {
        var operation = _feature.SaveStateAsync(
            name,
            cancellationToken: _cancellationToken);
        SetCurrent(_feature.Current);
        SetCurrent(await operation.ConfigureAwait(false));
    }

    public async Task LoadSelectedStateAsync()
    {
        var operation = _feature.LoadSelectedStateAsync(
            new LoggingConfirmationRequest(
                LoggingConfirmationKind.ReplaceComparatorState,
                Text.LoadComparatorState,
                T("LOOT_COMPARATOR_LOAD_CONFIRMATION")),
            cancellationToken: _cancellationToken);
        SetCurrent(_feature.Current);
        SetCurrent(await operation.ConfigureAwait(false));
    }

    public async Task DeleteSelectedStateAsync()
    {
        var name = SelectedStoredState?.Name ?? string.Empty;
        var message = ReplaceTokens(
            T("LOOT_COMPARATOR_DELETE_CONFIRMATION"),
            ("SAVE_NAME", name));
        var operation = _feature.DeleteSelectedStateAsync(
            new LoggingConfirmationRequest(
                LoggingConfirmationKind.DeleteComparatorState,
                Text.DeleteComparatorState,
                message),
            cancellationToken: _cancellationToken);
        SetCurrent(_feature.Current);
        SetCurrent(await operation.ConfigureAwait(false));
    }

    private async Task ExportAsync(LoggingExportFormat format)
    {
        var operation = _feature.ExportAsync(
            format,
            cancellationToken: _cancellationToken);
        SetCurrent(_feature.Current);
        SetCurrent(await operation.ConfigureAwait(false));
    }

    internal LoggingPanelPresentation CreatePresentation(
        LoggingFeaturePresentation source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var selectedDirectory = source.SelectedStoredState?.DirectoryPath;
        var states = source.StoredStates.Select(state =>
                new LootComparatorStoredStateViewModel(
                    state.Name,
                    state.CreatedAt,
                    state.DirectoryPath,
                    state.ChestLogEntryCount,
                    state.LootLogEntryCount))
            .ToArray();

        var notificationFilters = CreateNotificationFilters(
            source.Session.Filters);
        var trackingFilters = CreateTrackingFilters(
            source.Session.TrackingOptions);
        var statusFilters = CreateStatusFilters(source.Comparator.Filters);
        var tierFilters = CreateTierFilters(source.Comparator.Filters);
        var typeFilters = CreateTypeFilters(source.Comparator.Filters);
        var guildFilters = source.Comparator.GuildFilters
            .Select(filter => new LoggingFilterOptionViewModel(
                filter.GuildName,
                filter.IsSelected,
                value => SetGuildFilter(filter.GuildName, value)))
            .ToArray();

        return new LoggingPanelPresentation(
            source,
            source.Session.VisibleNotifications
                .Select((notification, index) => CreateNotification(notification, deferImageLoad: index >= 24))
                .ToArray(),
            CreateStatistics(source.Session.Statistics),
            source.Comparator.Players.Select(CreatePlayer).ToArray(),
            notificationFilters,
            trackingFilters,
            statusFilters,
            tierFilters,
            typeFilters,
            guildFilters,
            states,
            states.FirstOrDefault(state => string.Equals(
                state.DirectoryPath,
                selectedDirectory,
                PathComparison)),
            FilterSummary(
                T("FILTER"),
                notificationFilters.Count(option => option.IsSelected),
                notificationFilters.Count),
            FilterSummary(
                T("TRACKING"),
                trackingFilters.Count(option => option.IsSelected),
                trackingFilters.Count),
            FilterSummary(
                T("LOOT_FILTER_STATUS"),
                statusFilters.Count(option => option.IsSelected),
                statusFilters.Count),
            FilterSummary(
                T("LOOT_FILTER_TIER"),
                tierFilters.Count(option => option.IsSelected),
                tierFilters.Count),
            FilterSummary(
                T("LOOT_FILTER_TYPE"),
                typeFilters.Count(option => option.IsSelected),
                typeFilters.Count),
            guildFilters.Length == 0
                ? $"{T("GUILD")}: {T("LOOT_FILTER_ALL")}"
                : FilterSummary(
                    T("GUILD"),
                    guildFilters.Count(option => option.IsSelected),
                    guildFilters.Length),
            ReplaceTokens(
                T("LOOT_COMPARATOR_LOG_COUNT_SUMMARY"),
                ("CHEST_COUNT", source.Comparator.ChestLogSourceCount
                    .ToString(CultureInfo.InvariantCulture)),
                ("LOOT_COUNT", source.Comparator.LootLogFileCount
                    .ToString(CultureInfo.InvariantCulture))),
            T("LOOT_COMPARATOR_LOG_COUNT_TOOLTIP"),
            string.Join(Environment.NewLine,
                source.Errors.Select(error => error.Message)));
    }

    private LoggingNotificationRowViewModel CreateNotification(
        LoggingNotificationSnapshot notification,
        bool deferImageLoad = false)
    {
        var item = notification.Loot is { } loot
            ? _itemResolver(loot.ItemIndex)
            : null;
        return new LoggingNotificationRowViewModel(
            notification.SourceSequence,
            notification.Kind,
            $"[{notification.ObservedAt.LocalDateTime.ToString(
                "hh:mm:ss",
                _translations.Culture)}]",
            string.IsNullOrWhiteSpace(notification.ClusterName)
                ? string.Empty
                : $"[{notification.ClusterName.Trim()}]",
            notification.Fame is { } fame
                ? new LoggingFameNotificationViewModel(
                    N0(fame.TotalPlayerFame),
                    N0(fame.TotalGainedFame),
                    N0(fame.ZoneFame),
                    N0(fame.PremiumFame),
                    N0(fame.SatchelFame),
                    fame.IsBonusFactorActive,
                    N2(fame.BonusFactorPercent))
                : null,
            notification.Silver is { } silver
                ? new LoggingSilverNotificationViewModel(
                    N2(silver.TotalGainedSilver),
                    N2(silver.ClusterBonus),
                    N2(silver.PremiumBonus),
                    N2(silver.ClusterTax),
                    silver.IsPremium)
                : null,
            notification.Faction is { } faction
                ? new LoggingFactionNotificationViewModel(
                    faction.CityFaction,
                    notification.Kind == LoggingNotificationKind.FactionStanding
                        ? N2(faction.GainedPoints)
                        : N0(faction.GainedPoints),
                    notification.Kind == LoggingNotificationKind.FactionStanding
                        ? N2(faction.PremiumPoints)
                        : N0(faction.PremiumPoints),
                    notification.Kind == LoggingNotificationKind.FactionStanding
                        ? N2(faction.TotalPoints)
                        : N0(faction.TotalPoints),
                    FactionImageUri("coin", faction.CityFaction),
                    FactionImageUri("flag", faction.CityFaction))
                : null,
            notification.Loot is { } lootDetails
                ? new LoggingLootNotificationViewModel(
                    lootDetails.ItemIndex,
                    lootDetails.UniqueName,
                    lootDetails.DisplayName,
                    TierLevel(
                        lootDetails.Tier,
                        lootDetails.EnchantmentLevel),
                    lootDetails.Category,
                    lootDetails.Quantity,
                    lootDetails.Quantity.ToString(
                        _translations.Culture),
                    lootDetails.UnitEstimatedMarketValue,
                    FormatLootValue(
                        lootDetails.UnitEstimatedMarketValue,
                        lootDetails.Quantity),
                    lootDetails.IsLootedFromMob,
                    lootDetails.LootedByName,
                    lootDetails.LootedByGuild,
                    lootDetails.LootedByAlliance,
                    lootDetails.LootedFromName,
                    lootDetails.LootedFromGuild,
                    lootDetails.LootedFromAlliance,
                    item,
                    CreateItemImage(item, deferImageLoad))
                : null,
            notification.Kill is { } kill
                ? new LoggingKillNotificationViewModel(
                    kill.DiedName,
                    kill.DiedGuild,
                    kill.KilledBy,
                    kill.KilledByGuild,
                    kill.DiedAlliance,
                    kill.KilledByAlliance)
                : null);
    }

    private LoggingStatisticsViewModel CreateStatistics(
        LoggingStatisticsSnapshot statistics)
    {
        return new LoggingStatisticsViewModel(
            statistics.HasData,
            Short(statistics.TotalLootValue),
            PerHour(statistics.LootValuePerHour),
            Short(statistics.TotalFame),
            PerHour(statistics.FamePerHour),
            Short(statistics.TotalSilver),
            PerHour(statistics.SilverPerHour),
            Short(statistics.TotalFactionPoints),
            PerHour(statistics.FactionPointsPerHour),
            [
                new LoggingStatisticsSectionViewModel(
                    LoggingStatisticsSectionKind.LootSummary,
                    T("LOOT_STATS"),
                    "#EBA50F",
                    []),
                Section(
                    LoggingStatisticsSectionKind.BestSingleLoot,
                    "BEST_SINGLE_LOOT",
                    "#EBA50F",
                    statistics.BestSingleLoots),
                Section(
                    LoggingStatisticsSectionKind.HighestKillValue,
                    "HIGHEST_KILL_VALUE",
                    "#B7B7B7",
                    statistics.HighestKillValues),
                Section(
                    LoggingStatisticsSectionKind.HighestLootedValue,
                    "HIGHEST_LOOTED_VALUE",
                    "#35DB6C",
                    statistics.HighestLootedValues),
                Section(
                    LoggingStatisticsSectionKind.MostLootedItems,
                    "MOST_LOOTED_ITEMS",
                    "#63B0E3",
                    statistics.MostLootedItems),
                Section(
                    LoggingStatisticsSectionKind.MostKills,
                    "MOST_KILLS",
                    "#FC6163",
                    statistics.MostKills),
                Section(
                    LoggingStatisticsSectionKind.MostDeaths,
                    "MOST_DEATHS",
                    "#FA7548",
                    statistics.MostDeaths)
            ]);
    }

    private LoggingStatisticsSectionViewModel Section(
        LoggingStatisticsSectionKind kind,
        string titleKey,
        string accentColor,
        IReadOnlyList<LoggingStatisticsEntry> entries)
    {
        return new LoggingStatisticsSectionViewModel(
            kind,
            T(titleKey),
            accentColor,
            entries.Select(entry =>
                {
                    var item = entry.ItemIndex > 0
                        ? _itemResolver(entry.ItemIndex)
                        : null;
                    return new LoggingStatisticsEntryViewModel(
                        entry.Rank,
                        entry.Name,
                        Short(entry.Value),
                        entry.Detail,
                        entry.ItemIndex,
                        entry.UniqueName,
                        item,
                        CreateItemImage(item));
                })
                .ToArray());
    }

    private LootComparatorPlayerViewModel CreatePlayer(
        LootComparatorPlayerSnapshot player)
    {
        var items = player.Items.Select(CreateComparatorItem).ToArray();
        var total = TotalEstimatedMarketValue(player.Items);
        return new LootComparatorPlayerViewModel(
            player.PlayerName,
            player.PlayerGuild,
            player.PlayerAlliance,
            player.DisplayName,
            player.IsVisible,
            total,
            Short(total),
            total > 0,
            items);
    }

    private LootComparatorItemViewModel CreateComparatorItem(
        LootComparatorItemSnapshot item)
    {
        var overlay = item.Status switch
        {
            LootComparatorItemStatus.Resolved => ("#22BF57", 0.4),
            LootComparatorItemStatus.Donated => ("#2280BF", 0.5),
            LootComparatorItemStatus.Unknown => ("#E23B3E", 0.4),
            LootComparatorItemStatus.Lost or
                LootComparatorItemStatus.Ignored => ("#444F5A", 0.6),
            _ => ("#E23B3E", 0.4)
        };
        var name = string.IsNullOrWhiteSpace(item.DisplayName)
            ? item.UniqueName
            : item.DisplayName;
        return new LootComparatorItemViewModel(
            item.PickupTime,
            item.ItemIndex,
            item.Quantity,
            item.Quantity.ToString(_translations.Culture),
            item.LootedByName,
            item.LootedFromName,
            item.LootedFromGuild,
            item.IsTrash,
            item.Status,
            item.IsFromChestLog,
            item.IsVisible,
            item.UniqueName,
            name,
            TierLevel(item.Tier, item.EnchantmentLevel),
            item.ItemType,
            $"{name} - {item.UniqueName}{Environment.NewLine}"
            + $"{Environment.NewLine}{item.Quantity}x Looted from "
            + $"{item.LootedFromName} at "
            + item.PickupTime.LocalDateTime.ToString(
                "dddd, MMMM d, yyyy h:mm tt",
                _translations.Culture),
            overlay.Item1,
            overlay.Item2,
            item.Item ?? _itemResolver(item.ItemIndex),
            CreateItemImage(item.Item ?? _itemResolver(item.ItemIndex)),
            !(_isComparatorHoverFixture
              && string.Equals(
                  item.LootedByName,
                  "Alice",
                  StringComparison.Ordinal)));
    }

    private IReadOnlyList<LoggingFilterOptionViewModel>
        CreateNotificationFilters(LoggingFilterOptions filters) =>
    [
        new(T("FAME"), filters.ShowFame,
            value => SetNotificationFilter(0, value)),
        new(T("SILVER"), filters.ShowSilver,
            value => SetNotificationFilter(1, value)),
        new(T("FACTION"), filters.ShowFaction,
            value => SetNotificationFilter(2, value)),
        new(T("CONSUMABLE_LOOT"), filters.ShowConsumableLoot,
            value => SetNotificationFilter(3, value)),
        new(T("EQUIPMENT_LOOT"), filters.ShowEquipmentLoot,
            value => SetNotificationFilter(4, value)),
        new(T("SIMPLE_LOOT"), filters.ShowSimpleLoot,
            value => SetNotificationFilter(5, value)),
        new(T("UNKNOWN_LOOT"), filters.ShowUnknownLoot,
            value => SetNotificationFilter(6, value)),
        new(T("SHOW_LOOT_FROM_MOBS"), filters.ShowLootFromMob,
            value => SetNotificationFilter(7, value)),
        new(T("SHOW_KILLS"), filters.ShowKills,
            value => SetNotificationFilter(8, value))
    ];

    private IReadOnlyList<LoggingFilterOptionViewModel>
        CreateTrackingFilters(LoggingTrackingOptions options) =>
    [
        new(T("TRACK_PARTY_LOOT_ONLY"), options.TrackPartyLootOnly,
            value => SetTrackingFilter(0, value)),
        new(T("TRACKING_SILVER"), options.TrackSilver,
            value => SetTrackingFilter(1, value)),
        new(T("TRACKING_FAME"), options.TrackFame,
            value => SetTrackingFilter(2, value)),
        new(T("TRACKING_MOB_LOOT"), options.TrackMobLoot,
            value => SetTrackingFilter(3, value)),
        new(T("SHOW_KILLS"), options.TrackKills,
            value => SetTrackingFilter(4, value))
    ];

    private IReadOnlyList<LoggingFilterOptionViewModel>
        CreateStatusFilters(LootComparatorFilterOptions filters) =>
    [
        new(T("LOST"), filters.ShowLost,
            value => SetComparatorFilter(0, value)),
        new(T("RESOLVED"), filters.ShowResolved,
            value => SetComparatorFilter(1, value)),
        new(T("DONATED"), filters.ShowDonated,
            value => SetComparatorFilter(2, value)),
        new(T("TRASH"), filters.ShowTrash,
            value => SetComparatorFilter(3, value))
    ];

    private IReadOnlyList<LoggingFilterOptionViewModel>
        CreateTierFilters(LootComparatorFilterOptions filters) =>
    [
        new(T("T1_TO_T3"), filters.ShowTier1To3,
            value => SetComparatorFilter(4, value)),
        new(T("T4"), filters.ShowTier4,
            value => SetComparatorFilter(5, value)),
        new(T("T5"), filters.ShowTier5,
            value => SetComparatorFilter(6, value)),
        new(T("T6"), filters.ShowTier6,
            value => SetComparatorFilter(7, value)),
        new(T("T7"), filters.ShowTier7,
            value => SetComparatorFilter(8, value)),
        new(T("T8"), filters.ShowTier8,
            value => SetComparatorFilter(9, value))
    ];

    private IReadOnlyList<LoggingFilterOptionViewModel>
        CreateTypeFilters(LootComparatorFilterOptions filters) =>
    [
        new(T("FOOD"), filters.ShowFood,
            value => SetComparatorFilter(14, value)),
        new(T("POTION"), filters.ShowPotion,
            value => SetComparatorFilter(15, value)),
        new(T("BAG"), filters.ShowBag,
            value => SetComparatorFilter(10, value)),
        new(T("CAPE"), filters.ShowCape,
            value => SetComparatorFilter(11, value)),
        new(T("WEAPON"), filters.ShowWeapon,
            value => SetComparatorFilter(12, value)),
        new(T("ARMOR"), filters.ShowArmor,
            value => SetComparatorFilter(13, value)),
        new(T("MOUNT"), filters.ShowMount,
            value => SetComparatorFilter(16, value)),
        new(T("OTHERS"), filters.ShowOthers,
            value => SetComparatorFilter(17, value))
    ];

    private void SetComparatorFilter(int filter, bool value)
    {
        var current = _current.Source.Comparator.Filters;
        var filters = filter switch
        {
            0 => current with { ShowLost = value },
            1 => current with { ShowResolved = value },
            2 => current with { ShowDonated = value },
            3 => current with { ShowTrash = value },
            4 => current with { ShowTier1To3 = value },
            5 => current with { ShowTier4 = value },
            6 => current with { ShowTier5 = value },
            7 => current with { ShowTier6 = value },
            8 => current with { ShowTier7 = value },
            9 => current with { ShowTier8 = value },
            10 => current with { ShowBag = value },
            11 => current with { ShowCape = value },
            12 => current with { ShowWeapon = value },
            13 => current with { ShowArmor = value },
            14 => current with { ShowFood = value },
            15 => current with { ShowPotion = value },
            16 => current with { ShowMount = value },
            17 => current with { ShowOthers = value },
            _ => current
        };
        SetCurrent(_feature.SetComparatorFilters(filters));
    }

    private void SetGuildFilter(string guildName, bool value)
    {
        SetCurrent(_feature.SetGuildSelected(guildName, value));
    }

    private void SetNotificationFilter(int filter, bool value)
    {
        var current = _current.Source.Session;
        var filters = filter switch
        {
            0 => current.Filters with { ShowFame = value },
            1 => current.Filters with { ShowSilver = value },
            2 => current.Filters with { ShowFaction = value },
            3 => current.Filters with { ShowConsumableLoot = value },
            4 => current.Filters with { ShowEquipmentLoot = value },
            5 => current.Filters with { ShowSimpleLoot = value },
            6 => current.Filters with { ShowUnknownLoot = value },
            7 => current.Filters with { ShowLootFromMob = value },
            8 => current.Filters with { ShowKills = value },
            _ => current.Filters
        };
        SetCurrent(_feature.SetLoggingFilters(
            filters,
            current.SearchText));
        SaveSettings();
    }

    private void SetTrackingFilter(int filter, bool value)
    {
        var current = _current.Source.Session.TrackingOptions;
        var options = filter switch
        {
            0 => current with { TrackPartyLootOnly = value },
            1 => current with { TrackSilver = value },
            2 => current with { TrackFame = value },
            3 => current with { TrackMobLoot = value },
            4 => current with { TrackKills = value },
            _ => current
        };
        SetCurrent(_feature.SetTrackingOptions(options));
        SaveSettings();
    }

    private void SaveSettings()
    {
        var session = _current.Source.Session;
        _saveSettings?.Invoke(session.TrackingOptions, session.Filters);
    }

    private LoggingItemImageViewModel CreateItemImage(
        ItemCatalogEntry? item,
        bool deferLoad = false) =>
        new(
            item,
            _fallbackItemImage,
            _itemImageResolver,
            _cancellationToken,
            deferLoad);

    private void SetCurrent(LoggingFeaturePresentation source)
    {
        _current = CreatePresentation(source);
        void Notify()
        {
            OnPropertyChanged(nameof(Current));
            OnPropertyChanged(nameof(SearchText));
            OnPropertyChanged(nameof(SelectedStoredState));
            OnPropertyChanged(nameof(LoggingTrackingStatusText));
            OnPropertyChanged(nameof(ComparatorTrackingStatusText));
        }

        if (Dispatcher.UIThread.CheckAccess())
        {
            Notify();
        }
        else
        {
            Dispatcher.UIThread.Post(Notify);
        }
    }

    private string FilterSummary(string name, int selected, int total)
    {
        var selectedText = selected switch
        {
            0 => T("LOOT_FILTER_NONE"),
            var count when count == total => T("LOOT_FILTER_ALL"),
            _ => ReplaceTokens(
                T("LOOT_FILTER_SELECTED_COUNT"),
                ("COUNT", selected.ToString(CultureInfo.InvariantCulture)))
        };
        return $"{name}: {selectedText}";
    }

    private string FormatLootValue(long unitValue, int quantity)
    {
        var safeUnit = Math.Max(0, unitValue);
        var unitText = Short(safeUnit);
        if (quantity <= 1)
        {
            return unitText;
        }

        double total = safeUnit * (double) quantity;
        return ReplaceTokens(
            T("LOOT_NOTIFICATION_UNIT_PRICE_FORMAT"),
            ("TOTAL_VALUE", Short(total)),
            ("UNIT_PRICE", unitText));
    }

    private string PerHour(double value) => ReplaceTokens(
        T("LOOT_LOGGER_PER_HOUR_VALUE_FORMAT"),
        ("VALUE", Short(value)));

    private string N0(double value) => double.IsFinite(value)
        ? value.ToString("N0", _translations.Culture)
        : "0";

    private string N2(double value) => double.IsFinite(value)
        ? value.ToString("N2", _translations.Culture)
        : "0.00";

    private static string FactionImageUri(string kind, int faction)
    {
        var city = faction switch
        {
            1 => "martlock",
            2 => "lymhurst",
            3 => "bridgewatch",
            4 => "fortsterling",
            5 => "thetford",
            6 => "caerleon",
            _ => null
        };
        return city is null
            ? string.Empty
            : $"avares://StatisticsAnalysisTool.LinuxDesktop/Resources/faction{kind}_{city}.png";
    }

    private static string TierLevel(int tier, int enchantment) =>
        tier is >= 1 and <= 8
            ? $"T{tier}.{Math.Max(0, enchantment)}"
            : "T?.?";

    private static string Short(double value) =>
        DungeonPanelViewModel.FormatMetric(value);

    private long TotalEstimatedMarketValue(
        IReadOnlyList<LootComparatorItemSnapshot> items)
    {
        long total = 0;
        foreach (var item in items)
        {
            var unitValue = Math.Max(
                0,
                _estimatedValueResolver(item.UniqueName));
            try
            {
                total = checked(
                    total + checked(
                        unitValue * Math.Max(0, item.Quantity)));
            }
            catch (OverflowException)
            {
                return long.MaxValue;
            }
        }

        return total;
    }

    private string T(string key) => _translations.Translate(key);

    private static string ReplaceTokens(
        string value,
        params (string Name, string Value)[] tokens)
    {
        foreach (var token in tokens)
        {
            value = value.Replace(
                $"{{{token.Name}}}",
                token.Value,
                StringComparison.Ordinal);
        }

        return value;
    }

    private static StringComparison PathComparison =>
        OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
