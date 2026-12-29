using System.ComponentModel;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows.Input;
using Avalonia.Threading;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Immutable;
using Avalonia.Platform;
using LiveChartsCore;
using LiveChartsCore.Defaults;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using SkiaSharp;
using StatisticsAnalysisTool.ApplicationCore.Dashboard;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Items;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.ApplicationCore.Trade;
using StatisticsAnalysisTool.LinuxDesktop.Services;
using StatisticsAnalysisTool.LinuxIpc;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.LinuxDesktop.ViewModels;

internal sealed class MainWindowViewModel : INotifyPropertyChanged, IDisposable
{
    private const string GitHubRepoUrl =
        "https://github.com/Triky313/AlbionOnline-StatisticsAnalysis";
    private const string DiscordUrl =
        "https://discord.com/invite/sahSrSPmaJ";
    private const string DonateUrl =
        "https://www.paypal.com/donate/?hosted_button_id=N6T3CWXYNGHKC";
    private const string PatreonUrl =
        "https://www.patreon.com/triky313";
    private static readonly IImage AvalonianChestImage = LoadImage(
        "avares://StatisticsAnalysisTool.LinuxDesktop/Assets/ava_chest.png");
    private static readonly IImage StaticChestImage = LoadImage(
        "avares://StatisticsAnalysisTool.LinuxDesktop/Assets/static_chest.png");
    private static readonly IImage MissingItemImage = LoadImage(
        "avares://StatisticsAnalysisTool.LinuxDesktop/Resources/Trash.png");
    private static readonly IImage AutoAttackImage = LoadImage(
        "avares://StatisticsAnalysisTool.LinuxDesktop/Assets/auto_attack.png");
    private static readonly IReadOnlyDictionary<string, IImage> NavigationIcons =
        CreateNavigationIcons();
    private static readonly IReadOnlyDictionary<DashboardChestRarity, IImage> ChestGlowImages =
        new Dictionary<DashboardChestRarity, IImage>
        {
            [DashboardChestRarity.Common] = LoadImage(
                "avares://StatisticsAnalysisTool.LinuxDesktop/Assets/green_glow.png"),
            [DashboardChestRarity.Uncommon] = LoadImage(
                "avares://StatisticsAnalysisTool.LinuxDesktop/Assets/blue_glow.png"),
            [DashboardChestRarity.Rare] = LoadImage(
                "avares://StatisticsAnalysisTool.LinuxDesktop/Assets/purple_glow.png"),
            [DashboardChestRarity.Legendary] = LoadImage(
                "avares://StatisticsAnalysisTool.LinuxDesktop/Assets/gold_glow.png")
        };
    private readonly CancellationTokenSource _cancellationTokenSource = new();
    private readonly TimeSpan _refreshInterval = TimeSpan.FromSeconds(1);
    private readonly SocketsHttpHandler _sharedHttpHandler;
    private readonly HttpClient _httpClient;
    private readonly HttpClient _itemWindowHttpClient;
    private readonly FooterVersionInfo _footerVersion =
        FooterVersionInfo.Current;
    private readonly LinuxReleaseUpdateService _releaseUpdateService;
    private readonly AlbionKillDeathClient _killDeathClient;
    private readonly DashboardChestService _chestService;
    private readonly DashboardFixtureData? _fixture;
    private readonly DashboardHistoryService _historyService;
    private readonly DashboardRepairCostService _repairCostService;
    private readonly GatheringChartService _gatheringChartService = new();
    private readonly GatheringService _gatheringService;
    private EstimatedMarketValueService _estimatedMarketValueService;
    private ItemSearchUserStateService _itemSearchUserStateService;
    private readonly LinuxItemCatalogService _itemCatalogService = new();
    private readonly LinuxWorldCatalogService _worldCatalogService = new();
    private readonly LinuxCombatMetadataService
        _combatMetadataService = new();
    private readonly LinuxMistsCatalogService _mistsCatalogService = new();
    private readonly LinuxCraftingMetadataService
        _craftingMetadataService = new();
    private readonly LinuxItemsMetadataService
        _itemsMetadataService = new();
    private readonly LinuxItemImageService _itemImageService;
    private readonly LinuxDungeonSoundPlayer _dungeonSoundPlayer = new();
    private readonly LinuxAlertSoundPlayer _alertSoundPlayer = new();
    private readonly LinuxAutostartService _autostartService = new();
    private readonly LinuxGameProcessWatcherService _gameProcessWatcher;
    private readonly bool _startInTrayArg;
    private readonly GlobalSaveCoordinator _globalSaveCoordinator;
    private readonly LinuxBackgroundRuntimeService _backgroundRuntime;
    private readonly DashboardSessionService _dashboardSession = new();
    private readonly DungeonFeatureAdapter _dungeonFeature;
    private readonly LoggingFeatureAdapter _loggingFeature;
    private readonly TradeFeatureAdapter _tradeFeature;
    private readonly ItemWindowFeatureAdapter _itemWindowFeature;
    private readonly TrackingDisplayCoordinator _displayCoordinator = new();
    private readonly ServerContextService _serverContext;
    private readonly CaptureIpcClient _ipcClient;
    private readonly DamageMeterFeatureAdapter _damageMeterFeature;
    private readonly CaptureServiceManager _captureServiceManager = new();
    private readonly DashboardSettingsStore _settingsStore;
    private DashboardSettings _persistedSettings;
    private string _settingsCultureName;
    private readonly string? _catalogOverride;
    private readonly string? _worldCatalogOverride;
    private readonly string? _mobCatalogOverride;
    private readonly string? _spellCatalogOverride;
    private readonly string? _mistsCatalogOverride;
    private readonly string? _craftingModifiersCatalogOverride;
    private readonly string? _hideoutPowerLevelsCatalogOverride;
    private readonly string? _itemsMetadataCatalogOverride;
    private readonly string? _estimatedMarketValuesOverride;
    private readonly string? _damageMeterSnapshotsOverride;
    private readonly string? _dungeonHistoryOverride;
    private readonly string? _tradeRecordsOverride;
    private readonly string? _gameFolderOverride;
    private readonly TrackingSessionService _sessionService;
    private readonly DelegateCommand _resetDashboardCommand;
    private readonly DelegateCommand _startCaptureCommand;
    private readonly DelegateCommand _stopCaptureCommand;
    private readonly DelegateCommand _toggleKillDeathCommand;
    private readonly DelegateCommand _toggleLootedChestsCommand;
    private readonly DelegateCommand _toggleActivityChartCommand;
    private readonly DelegateCommand _toggleRepairCostsCommand;
    private readonly DelegateCommand _toggleReSpecCommand;
    private readonly DelegateCommand _toggleNavigationCommand;
    private readonly DelegateCommand _deleteSelectedGatheringCommand;
    private readonly DelegateCommand _selectAllGatheringCommand;
    private readonly string? _guildStorePathOverride;
    private readonly string? _mapHistoryStorePathOverride;
    private readonly string? _storageHistoryStorePathOverride;
    private readonly string? _craftingStorePathOverride;
    private readonly string? _blackMarketStorePathOverride;
    private DashboardChestSnapshot _chestSnapshot = DashboardChestSnapshot.Empty;
    private DashboardRepairCostSnapshot _repairCostSnapshot =
        DashboardRepairCostSnapshot.Empty;
    private DashboardSessionSnapshot _dashboardSnapshot;
    private DungeonSessionSnapshot _dungeonSnapshot;
    private GatheringSnapshot _gatheringSnapshot = GatheringSnapshot.Empty;
    private IReadOnlyList<GatheringEntry> _gatheringStatsEntries = [];
    private ItemCatalog _itemCatalog = ItemCatalog.Empty;
    private WorldCatalog _worldCatalog = WorldCatalog.Empty;
    private MobCatalog _mobCatalog = MobCatalog.Empty;
    private SpellCatalog _spellCatalog = SpellCatalog.Empty;
    private MistsCatalog _mistsCatalog = MistsCatalog.Empty;
    private CraftingModifierCatalog _craftingModifierCatalog =
        CraftingModifierCatalog.Empty;
    private HideoutPowerLevelCatalog _hideoutPowerLevelCatalog =
        HideoutPowerLevelCatalog.Empty;
    private DashboardKillDeathSnapshot _killDeathSnapshot = DashboardKillDeathSnapshot.Waiting;
    private TrackingPlayerIdentity? _killDeathPlayer;
    private DateTimeOffset _nextKillDeathRefreshAt = DateTimeOffset.MinValue;
    private bool _killDeathLoading;
    private string _captureCommandText = "Checking capture service installation…";
    private string _captureServiceText = "Checking capture service installation…";
    private bool _isMapChangeResetEnabled;
    private bool _isKillDeathVisible = true;
    private bool _isLootedChestsVisible = true;
    private bool _isActivityChartVisible = true;
    private bool _isRepairCostsVisible = true;
    private bool _isReSpecVisible = true;
    private bool _isNavigationMenuOpen = true;
    private bool _isGatheringActive = true;
    private bool _supportsLifecycleCommands;
    private readonly bool _hasExplicitIpcSocket;
    private LinuxCaptureSetupMode _captureSetupMode;
    private TrackingPacketSnapshot? _snapshot;
    private string _snapshotState = "Connecting";
    private string _lastUpdatedText = "Waiting for capture helper";
    private TrackingSessionStatus _trackingStatus = TrackingSessionStatus.Connecting;
    private DateTimeOffset _nextHistoryRefreshAt = DateTimeOffset.MinValue;
    private DashboardHistoryRangeOption _selectedDashboardHistoryRange = null!;
    private ObservableCollection<ISeries> _dashboardHistorySeries = [];
    private Axis[] _dashboardHistoryXAxes = [new Axis()];
    private GatheringTimeRangeOption _selectedGatheringTimeRange = null!;
    private GatheringFilterOption _selectedGatheringFilter = null!;
    private GatheringAutoDeleteOption _selectedGatheringAutoDelete = null!;
    private GatheringChartValueOption _selectedGatheringChartValue = null!;
    private ObservableCollection<ISeries> _gatheringChartSeries = [];
    private Axis[] _gatheringChartXAxes = [new Axis()];
    private string _gameDataStatus = "Loading game data…";
    private string _mainGameFolderPath;
    private bool _hasSelectedStartupUserDataServer;
    private AlbionServerLocation _estimatedMarketValueServer;
    private bool _isFooterUpdateAvailable;
    private bool _isFooterUpdateBlinkRed;
    private Uri? _footerUpdatePage;
    private LinuxReleaseUpdateResult? _latestUpdateResult;
    private string _footerUpdateMessage = "Checking for Linux updates…";
    private DispatcherTimer? _footerBlinkTimer;
    private int _activeMainTabIndex;
    private bool _loggingRefreshPending;
    private bool _dungeonsRefreshPending;
    private bool _isExtendedDashboardWindowOpen;
    private bool _isDamageMeterWindowOpen;
    private readonly Lock _avatarCacheLock = new();
    private readonly Dictionary<string, IImage> _remoteAvatarCache = new(StringComparer.Ordinal);
    private readonly LinkedList<string> _remoteAvatarLru = new();
    private readonly Lock _memoryTrimLock = new();
    private Timer? _memoryTrimDebounceTimer;
    private Timer? _periodicMemoryTrimTimer;

    public MainWindowViewModel(string[] args)
    {
        SettingsPath = Path.GetFullPath(
            GetOption(args, "--settings")
            ?? LinuxDesktopPaths.GetSettingsPath());
        _settingsStore = new DashboardSettingsStore(SettingsPath);
        var settings = _settingsStore.Load();
        _persistedSettings = settings;
        ItemSearchFixture = GetOption(args, "--item-search-fixture");
        ItemWindowFixture = GetOption(args, "--item-window-fixture");
        ItemWindowFixtureSize =
            StatisticsAnalysisTool.LinuxDesktop.ItemWindowFixtureSize
                .FromArguments(args);
        var fixtureNow = ParseFixtureNow(GetOption(args, "--fixture-now"));
        FixtureNow = fixtureNow;
        var startupServerOverride = ParseServerLocation(
            GetOption(args, "--startup-server"));
        _serverContext = new ServerContextService(
            startupServerOverride
            ?? settings.StartupUserDataServerLocation);
        _hasSelectedStartupUserDataServer =
            startupServerOverride is not null
            || settings.HasSelectedStartupUserDataServer;
        _dungeonHistoryOverride =
            GetOption(args, "--dungeon-history");
        _dungeonFeature = new DungeonFeatureAdapter(
            CreateDungeonHistoryStore(ActiveDataServer),
            new DungeonPresentationSettings(
                settings.IsDungeonClosedSoundActive,
                settings.DungeonsGridSplitterPosition),
            savePresentationSettings:
                SaveDungeonPresentationSettings);
        _dungeonFeature.DungeonClosedSoundRequested +=
            OnDungeonClosedSoundRequested;
        _dungeonSnapshot = _dungeonFeature.Current.Session;
        _sharedHttpHandler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10)
        };
        _httpClient = new HttpClient(_sharedHttpHandler, disposeHandler: false)
        {
            Timeout = TimeSpan.FromSeconds(30)
        };
        _itemWindowHttpClient = HasItemPresentationFixture
            ? new HttpClient(new ItemWindowFixtureHttpMessageHandler(fixtureNow))
            {
                Timeout = TimeSpan.FromSeconds(30)
            }
            : new HttpClient(_sharedHttpHandler, disposeHandler: false)
            {
                Timeout = TimeSpan.FromSeconds(300)
            };
        _itemWindowFeature = ItemWindowFeatureAdapter.CreateAsync(
                ActiveDataServer,
                ItemCatalog.Empty,
                CreateItemWindowPreferences(settings),
                TimeSpan.FromMilliseconds(
                    NormalizeItemWindowRefreshRate(settings)),
                settings.CurrentCultureIetfLanguageTag,
                _itemWindowHttpClient,
                server => new ItemWindowLocalMarketStore(
                    LinuxDesktopPaths.GetLocalMarketPricesPath(server)),
                ResolveAlbionDataProjectBaseUri,
                SaveItemWindowPreferences)
            .GetAwaiter()
            .GetResult();
        _releaseUpdateService = new LinuxReleaseUpdateService(_httpClient);
        _killDeathClient = new AlbionKillDeathClient(
            _httpClient,
            new PlayerKillDeathCacheStore(
                GetOption(args, "--player-kill-death-cache")
                ?? LinuxDesktopPaths.GetPlayerKillDeathPath()));
        _chestService = new DashboardChestService(
            new DashboardChestStore(
                GetOption(args, "--chest-history")
                ?? LinuxDesktopPaths.GetChestHistoryPath()));
        var dashboardStatisticsRepository = new DashboardStatisticsRepository(
            new DashboardStatisticsStore(
                GetOption(args, "--dashboard-statistics")
                ?? LinuxDesktopPaths.GetDashboardStatisticsPath()));
        _repairCostService = new DashboardRepairCostService(
            dashboardStatisticsRepository);
        _historyService = new DashboardHistoryService(
            dashboardStatisticsRepository);
        _gatheringService = new GatheringService(
            new GatheringStore(
                GetOption(args, "--gathering-history")
                ?? LinuxDesktopPaths.GetGatheringHistoryPath()));
        _estimatedMarketValuesOverride =
            GetOption(args, "--estimated-market-values");
        _damageMeterSnapshotsOverride =
            GetOption(args, "--damage-meter-snapshots");
        _tradeRecordsOverride = GetOption(args, "--trade-records");
        TradeFixture = GetOption(args, "--trade-fixture");
        TradeFixturePresentation =
            TradeFixturePresentationOptions.FromArguments(args);
        if (!string.IsNullOrWhiteSpace(TradeFixture))
        {
            var seeded = CreateTradeRecordStore(ActiveDataServer)
                .SaveAsync(TradeFixtureData.CreateRecords(
                    TradeFixture,
                    fixtureNow))
                .GetAwaiter()
                .GetResult();
            if (seeded.Status != TradeRecordSaveStatus.Saved)
            {
                throw new InvalidOperationException(
                    seeded.ErrorMessage
                    ?? "The deterministic Trade fixture could not be saved.");
            }
        }

        _tradeFeature = TradeFeatureAdapter.CreateAsync(
                ActiveDataServer,
                CreateTradeRecordStore,
                CreateTradeFeatureOptions(settings),
                observedAt: string.IsNullOrWhiteSpace(TradeFixture)
                    ? null
                    : fixtureNow)
            .GetAwaiter()
            .GetResult();
        if (string.IsNullOrWhiteSpace(_estimatedMarketValuesOverride)
            && _hasSelectedStartupUserDataServer)
        {
            LinuxDesktopPaths.TryMigrateEstimatedMarketValues(
                StartupDataServer);
        }

        _estimatedMarketValueServer = ActiveDataServer;
        _estimatedMarketValueService =
            CreateEstimatedMarketValueService(ActiveDataServer);
        _itemSearchUserStateService =
            CreateItemSearchUserStateService(ActiveDataServer);
        _catalogOverride = GetOption(args, "--item-catalog");
        _worldCatalogOverride = GetOption(args, "--world-catalog");
        _mobCatalogOverride = GetOption(args, "--mob-catalog");
        _spellCatalogOverride = GetOption(args, "--spell-catalog");
        _mistsCatalogOverride = GetOption(args, "--mists-catalog");
        _craftingModifiersCatalogOverride =
            GetOption(args, "--crafting-modifiers-catalog");
        _hideoutPowerLevelsCatalogOverride =
            GetOption(args, "--hideout-catalog");
        _itemsMetadataCatalogOverride =
            GetOption(args, "--items-metadata-catalog");
        _gameFolderOverride = GetOption(args, "--game-folder");
        _mainGameFolderPath = settings.MainGameFolderPath;
        var cultureOverride = GetOption(args, "--culture");
        Translations = DashboardTranslations.Load(
            cultureOverride ?? settings.CurrentCultureIetfLanguageTag);
        _loggingFeature = new LoggingFeatureAdapter(
            LoggingHostServices.CreateDormant(Translations.Translate),
            stateStore: new LootComparatorStateStore(
                LinuxDesktopPaths.GetLootComparatorStatesPath(
                    ActiveDataServer)));
        _loggingFeature.SetMetadata(
            ItemCatalog.Empty,
            WorldCatalog.Empty,
            Translations.CultureName);
        _loggingFeature.SetTrackingOptions(new LoggingTrackingOptions(
            settings.IsTrackingPartyLootOnly,
            settings.IsTrackingSilver,
            settings.IsTrackingFame,
            settings.IsTrackingMobLoot,
            settings.IsTrackingKill,
            settings.MainTrackingCharacterName));
        _loggingFeature.SetLoggingFilters(new LoggingFilterOptions(
            settings.IsMainTrackerFilterFame,
            settings.IsMainTrackerFilterSilver,
            settings.IsMainTrackerFilterFaction,
            settings.IsMainTrackerFilterEquipmentLoot,
            settings.IsMainTrackerFilterConsumableLoot,
            settings.IsMainTrackerFilterSimpleLoot,
            settings.IsMainTrackerFilterUnknownLoot,
            settings.IsLootFromMobShown,
            settings.IsMainTrackerFilterKill), string.Empty);
        SettingsFixture = GetOption(args, "--settings-fixture");
        DungeonFixture = GetOption(args, "--dungeon-fixture");
        LoggingFixture = GetOption(args, "--logging-fixture");
        var selectedTab = GetOption(args, "--selected-tab");
        InitialTabIndex = ResolveInitialTabIndex(
            SettingsFixture,
            HasItemPresentationFixture,
            selectedTab);
        _settingsCultureName = cultureOverride is null
            ? Translations.CultureName
            : settings.CurrentCultureIetfLanguageTag;
        _hasExplicitIpcSocket = GetOption(args, "--ipc-socket") is not null;
        _captureSetupMode = _hasExplicitIpcSocket
            ? NormalizeCaptureSetupMode(settings.LinuxCaptureSetupMode)
            : LinuxCaptureSetupMode.ManagedService;
        if (!_hasExplicitIpcSocket
            && string.IsNullOrWhiteSpace(SettingsFixture)
            && settings.LinuxCaptureSetupMode != LinuxCaptureSetupMode.ManagedService)
        {
            settings = settings with
            {
                LinuxCaptureSetupMode = LinuxCaptureSetupMode.ManagedService
            };
            _persistedSettings = settings;
        }
        SettingsPanel = new LinuxSettingsViewModel(
            Translations,
            string.IsNullOrWhiteSpace(SettingsFixture)
                ? settings
                : settings with
                {
                    CurrentCultureIetfLanguageTag =
                        Translations.CultureName
                },
            SettingsFixture);
        DonationsPanel = new DonationsPanelViewModel(Translations);
        ThanksPanel = new ThanksPanelViewModel(Translations);
        _guildStorePathOverride = GetOption(args, "--guild-history");
        _mapHistoryStorePathOverride = GetOption(args, "--map-history");
        _storageHistoryStorePathOverride = GetOption(args, "--storage-history");
        _craftingStorePathOverride = GetOption(args, "--crafting-store");
        _blackMarketStorePathOverride = GetOption(args, "--black-market-history");
        CultureInfo.DefaultThreadCurrentCulture = Translations.Culture;
        CultureInfo.DefaultThreadCurrentUICulture = Translations.Culture;
        CultureInfo.CurrentCulture = Translations.Culture;
        CultureInfo.CurrentUICulture = Translations.Culture;
        _tradeFeature.SetProjectionMetadataAsync(
                ItemCatalog.Empty,
                WorldCatalog.Empty,
                Translations.CultureName,
                Translations.Translate,
                observedAt: string.IsNullOrWhiteSpace(TradeFixture)
                    ? null
                    : fixtureNow)
            .GetAwaiter()
            .GetResult();
        _fixture = DashboardFixtureData.Create(
            GetOption(args, "--dashboard-fixture"),
            ParseFixtureNow(GetOption(args, "--fixture-now")));
        GuildPanel = new GuildPanelViewModel(
            Translations,
            storeFilePath: ResolveGuildStorePath(ActiveDataServer),
            isTrackingActive: () => IsTrackingLive);
        MapHistoryPanel = new MapHistoryPanelViewModel(
            Translations,
            storeFilePath: ResolveMapHistoryStorePath(ActiveDataServer),
            resolveWorld: ResolveMapHistoryWorldCluster,
            isTrackingAllowed: () => IsTrackingLive);
        StorageHistoryPanel = new StorageHistoryPanelViewModel(
            Translations,
            resolveZone: ResolveStorageZoneMetadata,
            storeFilePath: ResolveStorageHistoryStorePath(ActiveDataServer),
            resolveItemMetadata: ResolveStorageItemMetadata,
            resolveMainLocation: index =>
                _worldCatalog.ResolveDisplayName(index, translate: Translations.Translate),
            fallbackItemImage: MissingItemImage,
            isTrackingAllowed: () => IsTrackingLive,
            resolveItemImageAsync: ResolveDamageMeterItemImageAsync,
            cancellationToken: _cancellationTokenSource.Token);
        var playerInfoClient = new StatisticsAnalysisTool.ApplicationCore.GameInfo.AlbionPlayerInformationClient(_httpClient);
        PlayerInformationPanel = new PlayerInformationPanelViewModel(
            Translations,
            playerInfoClient,
            currentDetectedServer: ActiveDataServer,
            startupServer: settings.StartupUserDataServerLocation,
            avatarSource: playerInfoClient,
            avatarImageResolver: _fixture is null ? FetchRemoteAvatarBitmapAsync : null,
            cancellationToken: _cancellationTokenSource.Token);
        DebugConsole = new DebugConsoleViewModel(
            Translations,
            settings.DebugConsoleFilter);
        PartyPanel = new PartyPanelViewModel(
            Translations,
            ResolvePartyItemSlot,
            resolveSpellName: ResolvePartySpellName,
            fallbackImage: MissingItemImage,
            resolveItemImageAsync: ResolveDamageMeterItemImageAsync,
            cancellationToken: _cancellationTokenSource.Token);
        CraftingPanel = new CraftingPanelViewModel(
            Translations,
            savedCraftingStorePath: ResolveCraftingStorePath(ActiveDataServer),
            blackMarketStorePath: ResolveBlackMarketStorePath(ActiveDataServer),
            fallbackIcon: MissingItemImage,
            priceFetcher: _fixture is null ? FetchCraftingMarketPricesAsync : null,
            lossExplorerStorePath: ResolveLossExplorerStorePath(ActiveDataServer),
            activeServer: ActiveDataServer,
            lossExplorerDataSource: _fixture is null
                ? new AlbionLossExplorerHttpDataSource(
                    _httpClient,
                    () => ActiveDataServer,
                    ResolveAlbionDataProjectBaseUri)
                : null,
            itemImageResolver: (item, ct) =>
                _itemImageService is { } imageService
                    ? imageService.GetAsync(item, ct)
                    : Task.FromResult<IImage?>(null),
            cancellationToken: _cancellationTokenSource.Token);
        GameDataFixture = GetOption(args, "--game-data-fixture");
        ServerFixture = GetOption(args, "--server-fixture");
        _itemImageService = new LinuxItemImageService(
            _httpClient,
            LinuxDesktopPaths.GetItemImagesDirectory(),
            allowDownloads: _fixture is null
                            && DungeonFixture is null
                            && !HasItemPresentationFixture);
        _isMapChangeResetEnabled = settings.IsTrackingResetByMapChangeActive;
        _isKillDeathVisible = settings.IsKillDeathStatsVisible;
        _isLootedChestsVisible = settings.IsLootedChestsStatsVisible;
        _isReSpecVisible = settings.IsReSpecStatsVisible;
        _isRepairCostsVisible = settings.IsRepairCostsStatsVisible;
        _isActivityChartVisible = settings.IsActivityChartVisible;
        _isGatheringActive = settings.IsGatheringActive;
        _isNavigationMenuOpen = string.Equals(
            GetOption(args, "--navigation"),
            "collapsed",
            StringComparison.OrdinalIgnoreCase)
            ? false
            : settings.IsNavigationMenuOpen;
        _dashboardSession.ResetOnMapChange = _isMapChangeResetEnabled;
        DashboardHistoryRanges =
        [
            new($"12 {Translations.Hours}", DashboardHistoryRange.Hours12),
            new($"24 {Translations.Hours}", DashboardHistoryRange.Hours24),
            new($"3 {Translations.Days}", DashboardHistoryRange.Days3),
            new(Translations.Last7Days, DashboardHistoryRange.Days7),
            new(Translations.Last30Days, DashboardHistoryRange.Days30)
        ];
        _selectedDashboardHistoryRange = DashboardHistoryRanges[0];
        DashboardHistoryFilters = CreateDashboardHistoryFilters();
        GatheringTimeRanges =
        [
            new(Translations.Hour, GatheringTimeRange.Hour),
            new(Translations.Today, GatheringTimeRange.Today),
            new(Translations.ThisWeek, GatheringTimeRange.ThisWeek),
            new(Translations.LastWeek, GatheringTimeRange.LastWeek),
            new(Translations.Last30Days, GatheringTimeRange.Last30Days),
            new(Translations.Last365Days, GatheringTimeRange.Last365Days)
        ];
        _selectedGatheringTimeRange = GatheringTimeRanges[1];
        GatheringFilters =
        [
            new(Translations.Generally, null),
            new(Translations.Wood, GatheringResourceCategory.Wood),
            new(Translations.Fiber, GatheringResourceCategory.Fiber),
            new(Translations.Hide, GatheringResourceCategory.Hide),
            new(Translations.Ore, GatheringResourceCategory.Ore),
            new(Translations.Rock, GatheringResourceCategory.Rock),
            new(Translations.Fishing, GatheringResourceCategory.Fishing)
        ];
        _selectedGatheringFilter = SelectGatheringFilter(
            GatheringFilters,
            GetOption(args, "--gathering-filter"));
        GatheringChartValueOptions =
        [
            new(
                Translations.GatheringChartResourceAmount,
                GatheringChartValueType.ResourceAmount),
            new(
                Translations.GatheringChartResourceSilverValue,
                GatheringChartValueType.ResourceSilverValue)
        ];
        _selectedGatheringChartValue = SelectGatheringChartValue(
            GatheringChartValueOptions,
            GetOption(args, "--gathering-chart-value"));
        GatheringChartFilters = CreateGatheringChartFilters(
            GetOption(args, "--gathering-chart-series"));
        GatheringAutoDeleteOptions =
        [
            new(
                Translations.NeverDelete,
                GatheringAutoDelete.NeverDelete),
            new(
                Translations.DeleteAfter7Days,
                GatheringAutoDelete.DeleteAfter7Days),
            new(
                Translations.DeleteAfter14Days,
                GatheringAutoDelete.DeleteAfter14Days),
            new(
                Translations.DeleteAfter30Days,
                GatheringAutoDelete.DeleteAfter30Days),
            new(
                Translations.DeleteAfter365Days,
                GatheringAutoDelete.DeleteAfter365Days)
        ];
        _selectedGatheringAutoDelete = SelectGatheringAutoDelete(
            GatheringAutoDeleteOptions,
            GetOption(args, "--gathering-auto-delete"),
            settings.AutoDeleteGatheringStats);

        _dashboardSnapshot = _dashboardSession.Current;
        _dungeonSnapshot = _dungeonFeature.Current.Session;
        _resetDashboardCommand = new DelegateCommand(ResetDashboard, () => IsTrackingLive);
        _startCaptureCommand = new DelegateCommand(StartCapture, CanStartCapture);
        _stopCaptureCommand = new DelegateCommand(StopCapture, CanStopCapture);
        _toggleKillDeathCommand = new DelegateCommand(ToggleKillDeath);
        _toggleLootedChestsCommand = new DelegateCommand(ToggleLootedChests);
        _toggleActivityChartCommand = new DelegateCommand(ToggleActivityChart);
        _toggleReSpecCommand = new DelegateCommand(ToggleReSpec);
        _toggleRepairCostsCommand = new DelegateCommand(ToggleRepairCosts);
        _toggleNavigationCommand = new DelegateCommand(ToggleNavigation);
        _deleteSelectedGatheringCommand = new DelegateCommand(
            DeleteSelectedGathering,
            () => GatheringRows.Any(x => x.IsSelected));
        _selectAllGatheringCommand = new DelegateCommand(
            SelectAllGathering,
            () => GatheringRows.Count > 0);
        SnapshotPath = SnapshotFileReader.ResolvePath(GetOption(args, "--snapshot")
                                                      ?? Path.Combine("artifacts", "linux-probe", "latest-snapshot.json"));
        IpcSocketPath = Path.GetFullPath(
            GetOption(args, "--ipc-socket")
            ?? CaptureIpcPaths.GetDefaultSocketPath());
        TrackingSource = $"IPC v{CaptureIpcProtocol.CurrentVersion}: {IpcSocketPath}";

        _ipcClient = new CaptureIpcClient(IpcSocketPath);
        _damageMeterFeature = new DamageMeterFeatureAdapter(
            _ipcClient,
            ResolveDamageMeterSnapshotsPath(ActiveDataServer),
            new TrackingDamageMeterPolicy(
                settings.IsDamageMeterTrackingActive,
                settings.OnlyDamageToPlayersCounts,
                settings.IsDamageMeterResetByMapChangeActive,
                settings.IsDamageMeterResetBeforeCombatActive,
                settings.IsSnapshotAfterMapChangeActive),
            locationResolver: zone => _worldCatalog.ResolveDisplayName(
                zone?.MapIndex,
                zone?.SourceClusterIndex,
                Translations.Translate));
        DamageMeterPanel = new DamageMeterPanelViewModel(
            _damageMeterFeature,
            Translations,
            new DamageMeterPresentationSettings(
                settings.ShortDamageMeterToClipboard,
                settings.DamageMeterGridSplitterPosition),
            ResolveDamageMeterShopCategory,
            ResolveDamageMeterItemImageAsync,
            ResolveDamageMeterItemIndex,
            _cancellationTokenSource.Token,
            SaveDamageMeterSettings,
            zoneResolver: ResolveDamageMeterZoneContext,
            spellMetadataResolver: ResolveDamageMeterSpellMetadata,
            mobMetadataResolver: ResolveDamageMeterMobMetadata,
            spellNameResolver: ResolveDamageMeterSpellName,
            itemUniqueNameResolver: ResolveDamageMeterItemUniqueName,
            spellImageResolver: ResolveDamageMeterSpellImageAsync,
            autoAttackImage: AutoAttackImage);
        DashboardPanel = new DashboardPanelViewModel(
            Translations,
            onResetOnMapChangeChanged: value => IsMapChangeResetEnabled = value,
            onLegacyResetRequested: ResetDashboard,
            startCaptureCommand: StartCaptureCommand,
            stopCaptureCommand: StopCaptureCommand,
            openExtendedWindowCommand: new DelegateCommand(() =>
                OpenExtendedDashboardWindowRequested?.Invoke(this, EventArgs.Empty)));
        DashboardPanel.SyncResetOnMapChangeFromParent(_isMapChangeResetEnabled);
        DashboardPanel.SetCatalogs(
            _itemCatalog,
            _worldCatalog,
            runtimeMobCatalog: _mobCatalog,
            resolveUnitPrice: ResolveDashboardItemUnitPrice);
        GatheringPanel = new GatheringPanelViewModel(
            Translations,
            onGatheringActiveChanged: value => IsGatheringActive = value,
            itemImageResolver: (item, ct) => _itemImageService.GetAsync(item, ct),
            fallbackIcon: MissingItemImage,
            cancellationToken: _cancellationTokenSource.Token);
        GatheringPanel.SyncGatheringActiveFromParent(_isGatheringActive);
        DungeonsPanel = new DungeonPanelViewModel(
            _dungeonFeature,
            Translations,
            DungeonFixture,
            ParseFixtureNow(GetOption(args, "--fixture-now")),
            ResolveDungeonMapName,
            ResolveDungeonItem,
            MissingItemImage,
            _itemImageService,
            _cancellationTokenSource.Token,
            v10ClusterResolver: ResolveDungeonV10Cluster,
            v10UniqueItemNameResolver: ResolveDungeonUniqueItemName,
            getPartySize: () => Math.Max(1, PartyPanel.HeaderMembers.Count),
            onTrackingActiveChanged: SaveDungeonTrackingActive);
        DungeonsPanel.SyncTrackingActive(settings.IsDungeonTrackingActive);
        LoggingPanel = new LoggingPanelViewModel(
            _loggingFeature,
            Translations,
            ResolveLoggingItem,
            ResolveLoggingEstimatedMarketValue,
            MissingItemImage,
            (item, cancellationToken) =>
                _itemImageService.GetAsync(item, cancellationToken),
            _cancellationTokenSource.Token,
            SaveLoggingSettings);
        TradePanel = new TradePanelViewModel(
            _tradeFeature,
            Translations,
            ResolveTradeItem,
            fixtureMode: TradeFixture,
            splitterPosition:
                settings.TradeMonitoringGridSplitterPosition,
            fallbackItemImage: MissingItemImage,
            itemImageResolver: (item, cancellationToken) =>
                _itemImageService.GetAsync(item, cancellationToken),
            cancellationToken: _cancellationTokenSource.Token,
            saveSplitterPosition: SaveTradeSplitterPosition,
            saveSettings: SaveTradeSettings,
            initialTabIndex: TradeFixturePresentation?.TabIndex ?? 0,
            showInformation:
                TradeFixturePresentation?.ShowInformation == true);
        ItemSearchPanel = new ItemSearchPanelViewModel(
            Translations,
            MissingItemImage,
            ItemSearchFixture,
            fixtureNow,
            OpenItemWindowAsync,
            (item, cancellationToken) =>
                _itemImageService.GetAsync(item, cancellationToken),
            _itemImageService.GetCachedImageCount,
            SetItemSearchFavorite,
            SetItemSearchAlert,
            _cancellationTokenSource.Token,
            activeAlertsStorePath: _fixture is null && AlbionServerDetectionStateMachine.IsKnown(ActiveDataServer)
                ? LinuxDesktopPaths.GetActiveAlertsPath(ActiveDataServer)
                : null,
            priceFetcher: _fixture is null ? FetchCraftingMarketPricesAsync : null,
            historyFetcher: _fixture is null ? FetchItemDetailsHistoryAsync : null);
        DamageMeterPanel.ApplyInitialView(
            GetOption(args, "--damage-meter-view"));
        DamageMeterFixture = GetOption(args, "--damage-meter-fixture");
        OpenDamageMeterWindowOnStartup = args.Contains(
            "--open-damage-meter-window",
            StringComparer.Ordinal);
        _startInTrayArg = args.Contains(
            "--start-in-tray",
            StringComparer.Ordinal);
        if (!IsFixtureMode)
        {
            _ = Task.Run(() => _itemImageService.GetCachedImageCount());
        }

        _sessionService = new TrackingSessionService(_ipcClient);
        _sessionService.Updated += OnSessionUpdated;
        ItemSearchPanel.ItemDetails.AlertTriggered += OnItemDetailsAlertTriggered;
        PartyPanel.DeathAlertTriggered += OnPartyDeathAlertTriggered;
        PartyPanel.PartyHeaderChanged += OnPartyHeaderChanged;
        RebuildPartyHeaderCircles();
        DashboardPanel.PropertyChanged += OnDashboardPanelPropertyChanged;
        _globalSaveCoordinator = CreateGlobalSaveCoordinator();
        _gameProcessWatcher = new LinuxGameProcessWatcherService(
            () => new LinuxGameProcessWatcherOptions(
                OpenWithGame: _persistedSettings.IsOpenWithGameActive,
                HideWithGame: _persistedSettings.IsHideWithGameActive,
                StartTrackingWithGame: _persistedSettings.IsStartTrackingWithGameActive,
                StopTrackingWithGame: _persistedSettings.IsStopTrackingWithGameActive));
        _gameProcessWatcher.ShowWindowRequested += OnGameWatcherShowWindowRequested;
        _gameProcessWatcher.HideWindowRequested += OnGameWatcherHideWindowRequested;
        _gameProcessWatcher.StartTrackingRequested += OnGameWatcherStartTrackingRequested;
        _gameProcessWatcher.StopTrackingRequested += OnGameWatcherStopTrackingRequested;
        _backgroundRuntime = new LinuxBackgroundRuntimeService(
            globalSave: (nowUtc, ct) => _globalSaveCoordinator.SaveAsync(nowUtc, ct),
            lossExplorerRefresh: async ct =>
            {
                if (_lossExplorerActivated
                    && AlbionServerDetectionStateMachine.IsKnown(ActiveDataServer))
                {
                    await CraftingPanel.LossExplorer.RefreshAsync(force: false, ct)
                        .ConfigureAwait(false);
                }
            },
            alertPoll: async ct =>
            {
                var triggered = await ItemSearchPanel.ItemDetails
                    .EvaluateAllActiveAlertsAsync(ct)
                    .ConfigureAwait(false);
                return triggered.Count;
            });
        InitializeFooterUpdateState(GetOption(args, "--footer-fixture"));
        if (_fixture is not null || HasItemPresentationFixture)
        {
            _itemCatalog = CreateFixtureItemCatalog();
            _worldCatalog = CreateFixtureWorldCatalog();
            _mobCatalog = CreateFixtureMobCatalog();
            _dungeonFeature.SetItemCatalog(_itemCatalog);
            _dungeonFeature.SetWorldCatalog(_worldCatalog);
            _dungeonSnapshot =
                _dungeonFeature.SetMobCatalog(_mobCatalog).Session;
            _spellCatalog = CreateFixtureSpellCatalog();
            _mistsCatalog = CreateFixtureMistsCatalog();
            _dungeonSnapshot =
                _dungeonFeature.SetMistsCatalog(_mistsCatalog).Session;
            _loggingFeature.SetMetadata(
                _itemCatalog,
                _worldCatalog,
                Translations.CultureName);
            _tradeFeature.SetProjectionMetadataAsync(
                    _itemCatalog,
                    _worldCatalog,
                    Translations.CultureName,
                    Translations.Translate,
                    observedAt: string.IsNullOrWhiteSpace(TradeFixture)
                        ? null
                        : fixtureNow)
                .GetAwaiter()
                .GetResult();
            _itemWindowFeature.SetCatalogAsync(
                    _itemCatalog,
                    Translations.CultureName)
                .GetAwaiter()
                .GetResult();
            ItemSearchPanel.SetCatalog(_itemCatalog);
            SeedItemSearchFixtureState();
            RefreshItemSearchStates();
            LoggingPanel.Refresh();
            TradePanel.Refresh();
            DungeonsPanel.Refresh();
            _gameDataStatus =
                $"{_itemCatalog.Count:N0} fixture items and "
                + $"{_worldCatalog.Count:N0} fixture world clusters, "
                + $"{_mobCatalog.Count:N0} fixture mob, and "
                + $"{_spellCatalog.Count:N0} fixture spell, and "
                + $"{_mistsCatalog.Count:N0} fixture Mists map loaded.";
            if (_fixture is not null)
            {
                ApplyFixture(_fixture);
            }
            LoggingPanel.ApplyFixture(
                LoggingFixture,
                ParseFixtureNow(GetOption(args, "--fixture-now")));
        }
        else
        {
            _ = _sessionService.RunAsync(_cancellationTokenSource.Token);
            if (!_hasExplicitIpcSocket
                && LinuxSettingsViewModel.UsesManagedCaptureService(_captureSetupMode))
            {
                _ = EnsureCaptureServiceAsync(
                    _cancellationTokenSource.Token);
            }
            else
            {
                _captureServiceText =
                    "Manual capture helper mode is selected.";
                CaptureCommandText = _captureServiceText;
            }
            _ = RefreshFallbackLoopAsync(_cancellationTokenSource.Token);
        }

        DamageMeterPanel.ApplyFixture(DamageMeterFixture);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string SnapshotPath { get; }
    public string SettingsPath { get; }
    public string IpcSocketPath { get; }
    public string TrackingSource { get; }
    internal CancellationToken ShutdownToken =>
        _cancellationTokenSource.Token;
    internal DamageMeterFeatureAdapter DamageMeterFeature =>
        _damageMeterFeature;
    public string? GameDataFixture { get; }
    public string? ServerFixture { get; }
    public string? SettingsFixture { get; }
    public string? DamageMeterFixture { get; }
    public string? DungeonFixture { get; }
    public string? ItemSearchFixture { get; }
    public string? ItemWindowFixture { get; }
    internal ItemWindowFixtureSize? ItemWindowFixtureSize { get; }
    public bool HasItemPresentationFixture =>
        !string.IsNullOrWhiteSpace(ItemSearchFixture)
        || !string.IsNullOrWhiteSpace(ItemWindowFixture);
    public bool OpenDamageMeterWindowOnStartup { get; }
    public bool IsDashboardFixture => _fixture is not null;
    internal bool IsFixtureMode =>
        IsDashboardFixture
        || HasItemPresentationFixture
        || !string.IsNullOrWhiteSpace(GameDataFixture)
        || !string.IsNullOrWhiteSpace(ServerFixture)
        || !string.IsNullOrWhiteSpace(SettingsFixture)
        || !string.IsNullOrWhiteSpace(DamageMeterFixture)
        || !string.IsNullOrWhiteSpace(DungeonFixture);
    public bool HasCatalogOverride =>
        !string.IsNullOrWhiteSpace(_catalogOverride);
    public bool HasGameFolderOverride =>
        !string.IsNullOrWhiteSpace(_gameFolderOverride);
    internal MobCatalog MobCatalog => _mobCatalog;
    internal SpellCatalog SpellCatalog => _spellCatalog;
    internal MistsCatalog MistsCatalog => _mistsCatalog;
    internal CraftingModifierCatalog CraftingModifierCatalog =>
        _craftingModifierCatalog;
    internal HideoutPowerLevelCatalog HideoutPowerLevelCatalog =>
        _hideoutPowerLevelCatalog;
    internal DungeonSessionSnapshot DungeonSnapshot =>
        _dungeonSnapshot;
    internal DungeonHistoryLoadStatus DungeonHistoryLoadStatus =>
        _dungeonFeature.LoadStatus;
    internal DungeonHistorySaveStatus DungeonHistorySaveStatus =>
        _dungeonFeature.SaveStatus;
    internal DungeonFeatureProjection DungeonFeature =>
        _dungeonFeature.Current;
    internal DungeonSoundPlaybackStatus DungeonSoundPlaybackStatus =>
        _dungeonSoundPlayer.LastStatus;
    public bool RequiresStartupServerSelection =>
        !_hasSelectedStartupUserDataServer;
    public AlbionServerLocation StartupDataServer =>
        _serverContext.Current.StartupDataServer;
    public AlbionServerLocation DetectedServer =>
        _serverContext.Current.DetectedServer;
    public AlbionServerLocation ActiveDataServer =>
        _serverContext.Current.ActiveDataServer;
    public DashboardTranslations Translations { get; }
    public DashboardPanelViewModel DashboardPanel { get; }
    public GatheringPanelViewModel GatheringPanel { get; }
    public event EventHandler? OpenExtendedDashboardWindowRequested;
    public DamageMeterPanelViewModel DamageMeterPanel { get; }
    public DungeonPanelViewModel DungeonsPanel { get; }
    public LoggingPanelViewModel LoggingPanel { get; }
    public TradePanelViewModel TradePanel { get; }
    public ItemSearchPanelViewModel ItemSearchPanel { get; }
    public string? LoggingFixture { get; }
    public string? TradeFixture { get; }
    public TradeFixturePresentationOptions? TradeFixturePresentation { get; }
    public DateTimeOffset FixtureNow { get; }
    public TradeFixtureDialog InitialTradeFixtureDialog =>
        TradeFixturePresentation?.Dialog ?? TradeFixtureDialog.None;
    public LinuxSettingsViewModel SettingsPanel { get; }
    public DonationsPanelViewModel DonationsPanel { get; }
    public ThanksPanelViewModel ThanksPanel { get; }
    public GuildPanelViewModel GuildPanel { get; }
    public MapHistoryPanelViewModel MapHistoryPanel { get; }
    public StorageHistoryPanelViewModel StorageHistoryPanel { get; }
    public PlayerInformationPanelViewModel PlayerInformationPanel { get; }
    public PartyPanelViewModel PartyPanel { get; }
    public CraftingPanelViewModel CraftingPanel { get; }
    public DebugConsoleViewModel DebugConsole { get; }
    public int InitialTabIndex { get; }
    public IReadOnlyDictionary<string, IImage> Navigation => NavigationIcons;
    public string FooterVersionText => _footerVersion.DisplayText;
    public string FooterGitHubUrl => GitHubRepoUrl;
    public string FooterDiscordUrl => DiscordUrl;
    public string FooterDonateUrl => DonateUrl;
    public string FooterPatreonUrl => PatreonUrl;
    public string FooterUpdateMessage => _footerUpdateMessage;
    public bool IsFooterUpdateAvailable => _isFooterUpdateAvailable;
    private static readonly IBrush FooterVersionDefaultBrush = new ImmutableSolidColorBrush(Color.Parse("#2280BF"));
    private static readonly IBrush FooterVersionUpdateBrush = new ImmutableSolidColorBrush(Color.Parse("#FC6163"));

    public IBrush FooterVersionBrush =>
        IsFooterUpdateAvailable && _isFooterUpdateBlinkRed
            ? FooterVersionUpdateBrush
            : FooterVersionDefaultBrush;
    public bool IsDashboardTabVisible =>
        _persistedSettings.IsDashboardNaviTabActive;
    internal LoggingFeatureAdapter LoggingFeature => _loggingFeature;
    internal TradeFeatureAdapter TradeFeature => _tradeFeature;
    internal ItemWindowFeatureAdapter ItemWindowFeature =>
        _itemWindowFeature;
    internal IImage ItemWindowFallbackImage => MissingItemImage;
    internal Task<IImage?> ResolveItemWindowImageAsync(
        ItemCatalogEntry item,
        CancellationToken cancellationToken) =>
        _itemImageService.GetAsync(item, cancellationToken);

    internal void AttachLoggingHost(LoggingHostServices host)
    {
        _loggingFeature.AttachHost(host);
    }

    internal void AttachTradeHost(TradeHostServices host)
    {
        _tradeFeature.AttachHost(host);
    }

    internal void AttachItemWindowClipboardHost(
        IItemWindowClipboardHost host)
    {
        _itemWindowFeature.AttachClipboardHost(host);
    }

    internal void AttachItemWindowHosts(
        IItemWindowPresentationHost presentationHost,
        IItemWindowClipboardHost clipboardHost)
    {
        _itemWindowFeature.AttachHosts(presentationHost, clipboardHost);
    }

    internal async Task CloseItemWindowAsync(Guid sessionId)
    {
        await _itemWindowFeature.CloseAsync(
            sessionId,
            cancellationToken: _cancellationTokenSource.Token);
    }

    internal async Task CopyItemWindowValueAsync(object? value)
    {
        await _itemWindowFeature.CopyAsync(
            value,
            _cancellationTokenSource.Token);
    }

    internal async Task OpenInitialItemWindowFixtureAsync()
    {
        if (string.IsNullOrWhiteSpace(ItemWindowFixture)
            || _itemCatalog.Entries.FirstOrDefault(candidate =>
                candidate.UniqueName.Contains(
                    "FIXTURE",
                    StringComparison.Ordinal)) is not { } item
            || !ItemSearchService.TryCreateOpenRequest(
                item,
                ItemWindowOpenMode.OpenNewWindow,
                out var request))
        {
            return;
        }

        await OpenItemWindowAsync(request!);
    }

    private async Task OpenItemWindowAsync(ItemWindowOpenRequest request)
    {
        var result = await _itemWindowFeature.OpenAsync(
            request,
            HasItemPresentationFixture ? FixtureNow : null,
            _cancellationTokenSource.Token);
        if (HasItemPresentationFixture
            && result.Status is ItemWindowOpenStatus.Failed)
        {
            throw new InvalidOperationException(
                result.Snapshot.ErrorMessage
                ?? "The Item Window fixture could not be opened.");
        }
    }
    public bool IsItemSearchTabVisible =>
        _persistedSettings.IsItemSearchNaviTabActive;
    public bool IsLoggingTabVisible =>
        _persistedSettings.IsLoggingNaviTabActive;
    public bool IsGuildTabVisible =>
        _persistedSettings.IsGuildTabActive;
    public bool IsDungeonsTabVisible =>
        _persistedSettings.IsDungeonsNaviTabActive;
    public bool IsDamageMeterTabVisible =>
        _persistedSettings.IsDamageMeterNaviTabActive;
    public bool IsTradeMonitoringTabVisible =>
        _persistedSettings.IsTradeMonitoringNaviTabActive;
    public bool IsGatheringTabVisible =>
        _persistedSettings.IsGatheringNaviTabActive;
    public bool IsCraftingTabVisible =>
        _persistedSettings.IsCraftingNaviTabActive;
    public bool IsPartyTabVisible =>
        _persistedSettings.IsPartyNaviTabActive;
    public bool IsStorageHistoryTabVisible =>
        _persistedSettings.IsStorageHistoryNaviTabActive;
    public bool IsMapHistoryTabVisible =>
        _persistedSettings.IsMapHistoryNaviTabActive;
    public bool IsPlayerInformationTabVisible =>
        _persistedSettings.IsPlayerInformationNaviTabActive;
    public ICommand ResetDashboardCommand => _resetDashboardCommand;
    public ICommand StartCaptureCommand => _startCaptureCommand;
    public ICommand StopCaptureCommand => _stopCaptureCommand;
    public ICommand ToggleKillDeathCommand => _toggleKillDeathCommand;
    public ICommand ToggleLootedChestsCommand => _toggleLootedChestsCommand;
    public ICommand ToggleActivityChartCommand => _toggleActivityChartCommand;
    public ICommand ToggleReSpecCommand => _toggleReSpecCommand;
    public ICommand ToggleRepairCostsCommand => _toggleRepairCostsCommand;
    public ICommand ToggleNavigationCommand => _toggleNavigationCommand;
    public ICommand DeleteSelectedGatheringCommand =>
        _deleteSelectedGatheringCommand;
    public ICommand SelectAllGatheringCommand => _selectAllGatheringCommand;
    public string CaptureCommandText
    {
        get => _captureCommandText;
        private set => SetField(ref _captureCommandText, value);
    }

    public bool IsTrackingLive =>
        _fixture?.Mode is DashboardFixtureMode.Loading
            or DashboardFixtureMode.Populated
        || _displayCoordinator.IsIpcLive;
    public bool IsMapChangeResetEnabled
    {
        get => _isMapChangeResetEnabled;
        set
        {
            if (SetField(ref _isMapChangeResetEnabled, value))
            {
                _dashboardSession.ResetOnMapChange = value;
                DashboardPanel?.SyncResetOnMapChangeFromParent(value);
                SaveDashboardSettings();
            }
        }
    }

    public bool IsNavigationMenuOpen
    {
        get => _isNavigationMenuOpen;
        private set
        {
            if (SetField(ref _isNavigationMenuOpen, value))
            {
                OnPropertyChanged(nameof(IsNavigationMenuClosed));
                OnPropertyChanged(nameof(NavigationMenuWidth));
                OnPropertyChanged(nameof(NavigationToggleGlyph));
                SaveDashboardSettings();
            }
        }
    }

    public bool IsNavigationMenuClosed => !IsNavigationMenuOpen;
    public double NavigationMenuWidth => IsNavigationMenuOpen ? 190 : 64;
    public string NavigationToggleGlyph => IsNavigationMenuOpen ? "«" : "»";

    public bool IsGatheringActive
    {
        get => _isGatheringActive;
        set
        {
            if (SetField(ref _isGatheringActive, value))
            {
                GatheringPanel?.SyncGatheringActiveFromParent(value);
                SaveDashboardSettings();
            }
        }
    }

    public IReadOnlyList<GatheringTimeRangeOption> GatheringTimeRanges
    {
        get;
    }

    public IReadOnlyList<GatheringFilterOption> GatheringFilters
    {
        get;
    }

    public GatheringFilterOption SelectedGatheringFilter
    {
        get => _selectedGatheringFilter;
        set
        {
            if (value is not null
                && SetField(ref _selectedGatheringFilter, value))
            {
                OnPropertyChanged(nameof(IsGatheringGeneralSelected));
                RefreshGatheringRows();
            }
        }
    }

    public bool IsGatheringGeneralSelected =>
        SelectedGatheringFilter.Category is null;

    public bool IsGatheringFilterEnabled => _itemCatalog.Count > 0;

    public GatheringTimeRangeOption SelectedGatheringTimeRange
    {
        get => _selectedGatheringTimeRange;
        set
        {
            if (value is not null
                && SetField(ref _selectedGatheringTimeRange, value))
            {
                RefreshGatheringRows();
            }
        }
    }

    public IReadOnlyList<GatheringAutoDeleteOption>
        GatheringAutoDeleteOptions { get; }

    public GatheringAutoDeleteOption SelectedGatheringAutoDelete
    {
        get => _selectedGatheringAutoDelete;
        set
        {
            if (value is not null
                && SetField(ref _selectedGatheringAutoDelete, value))
            {
                SaveDashboardSettings();
            }
        }
    }

    public IReadOnlyList<GatheringChartValueOption>
        GatheringChartValueOptions { get; }

    public GatheringChartValueOption SelectedGatheringChartValue
    {
        get => _selectedGatheringChartValue;
        set
        {
            if (value is not null
                && SetField(ref _selectedGatheringChartValue, value))
            {
                RefreshGatheringChart();
            }
        }
    }

    public IReadOnlyList<GatheringChartSeriesFilterViewModel>
        GatheringChartFilters { get; }

    public ObservableCollection<ISeries> GatheringChartSeries
    {
        get => _gatheringChartSeries;
        private set => SetField(ref _gatheringChartSeries, value);
    }

    public Axis[] GatheringChartXAxes
    {
        get => _gatheringChartXAxes;
        private set => SetField(ref _gatheringChartXAxes, value);
    }

    public ObservableCollection<GatheringRowViewModel> GatheringRows
    {
        get;
    } = [];

    public int GatheringTotalAmount =>
        _gatheringStatsEntries.Sum(x => x.TotalAmount);
    public int GatheringStandardAmount =>
        _gatheringStatsEntries.Sum(x => x.StandardAmount);
    public int GatheringBonusAmount =>
        _gatheringStatsEntries.Sum(x => x.CollectorBonusAmount);
    public int GatheringPremiumAmount =>
        _gatheringStatsEntries.Sum(x => x.PremiumBonusAmount);
    public int GatheringMiningProcesses =>
        _gatheringStatsEntries.Sum(x => x.MiningProcesses);
    public long GatheringResourceValue =>
        _gatheringStatsEntries.Sum(x => x.TotalMarketValue);
    public double GatheringResourceValuePerHour =>
        CalculateGatheringValuePerHour(_gatheringStatsEntries);
    public string GatheringDataStatus => GatheringRows.Count == 0
        ? Translations.NoGatheringData
        : $"{GatheringRows.Count:N0} resource objects • "
          + _gameDataStatus;

    public bool IsKillDeathVisible
    {
        get => _isKillDeathVisible;
        private set
        {
            if (SetField(ref _isKillDeathVisible, value))
            {
                OnPropertyChanged(nameof(KillDeathToggleGlyph));
                SaveDashboardSettings();
            }
        }
    }

    public string KillDeathToggleGlyph => IsKillDeathVisible ? "−" : "+";

    public bool IsLootedChestsVisible
    {
        get => _isLootedChestsVisible;
        private set
        {
            if (SetField(ref _isLootedChestsVisible, value))
            {
                OnPropertyChanged(nameof(LootedChestsToggleGlyph));
                SaveDashboardSettings();
            }
        }
    }

    public string LootedChestsToggleGlyph => IsLootedChestsVisible ? "−" : "+";
    public bool IsActivityChartVisible
    {
        get => _isActivityChartVisible;
        private set
        {
            if (SetField(ref _isActivityChartVisible, value))
            {
                OnPropertyChanged(nameof(ActivityChartToggleGlyph));
                SaveDashboardSettings();
            }
        }
    }

    public string ActivityChartToggleGlyph =>
        IsActivityChartVisible ? "−" : "+";
    public bool IsReSpecVisible
    {
        get => _isReSpecVisible;
        private set
        {
            if (SetField(ref _isReSpecVisible, value))
            {
                OnPropertyChanged(nameof(ReSpecToggleGlyph));
                SaveDashboardSettings();
            }
        }
    }

    public bool IsRepairCostsVisible
    {
        get => _isRepairCostsVisible;
        private set
        {
            if (SetField(ref _isRepairCostsVisible, value))
            {
                OnPropertyChanged(nameof(RepairCostsToggleGlyph));
                SaveDashboardSettings();
            }
        }
    }

    public string ReSpecToggleGlyph => IsReSpecVisible ? "−" : "+";
    public string RepairCostsToggleGlyph => IsRepairCostsVisible ? "−" : "+";
    public IReadOnlyList<DashboardHistoryRangeOption> DashboardHistoryRanges { get; }
    public IReadOnlyList<DashboardHistorySeriesFilterViewModel> DashboardHistoryFilters { get; }

    public DashboardHistoryRangeOption SelectedDashboardHistoryRange
    {
        get => _selectedDashboardHistoryRange;
        set
        {
            if (value is not null
                && SetField(ref _selectedDashboardHistoryRange, value))
            {
                RefreshHistoryChart(force: true);
            }
        }
    }

    public ObservableCollection<ISeries> DashboardHistorySeries
    {
        get => _dashboardHistorySeries;
        private set => SetField(ref _dashboardHistorySeries, value);
    }

    public Axis[] DashboardHistoryXAxes
    {
        get => _dashboardHistoryXAxes;
        private set => SetField(ref _dashboardHistoryXAxes, value);
    }
    private IReadOnlyList<DashboardChestCategoryViewModel>? _cachedChestRowOne;
    private IReadOnlyList<DashboardChestCategoryViewModel>? _cachedChestRowTwo;
    private IReadOnlyList<DashboardChestCategoryViewModel>? _cachedChestRowThree;
    private DashboardChestSnapshot? _cachedChestRowsSource;

    private void EnsureChestRowsCached()
    {
        if (ReferenceEquals(_cachedChestRowsSource, _chestSnapshot)
            && _cachedChestRowOne is not null
            && _cachedChestRowTwo is not null
            && _cachedChestRowThree is not null)
        {
            return;
        }

        _cachedChestRowsSource = _chestSnapshot;
        _cachedChestRowOne =
        [
            CreateChestCategory(
                DashboardChestType.RandomSoloDungeon,
                Translations.RandomSoloDungeons),
            CreateChestCategory(
                DashboardChestType.RandomGroupDungeon,
                Translations.RandomGroupDungeons)
        ];
        _cachedChestRowTwo =
        [
            CreateChestCategory(
                DashboardChestType.Avalon,
                Translations.AvalonianRoads,
                isAvalonian: true),
            CreateChestCategory(
                DashboardChestType.OpenWorld,
                Translations.OpenWorld)
        ];
        _cachedChestRowThree =
        [
            CreateChestCategory(
                DashboardChestType.HellGate,
                Translations.HellGates),
            CreateChestCategory(
                DashboardChestType.Corrupted,
                Translations.Corrupted)
        ];
    }

    public IReadOnlyList<DashboardChestCategoryViewModel> ChestRowOne
    {
        get
        {
            EnsureChestRowsCached();
            return _cachedChestRowOne!;
        }
    }

    public IReadOnlyList<DashboardChestCategoryViewModel> ChestRowTwo
    {
        get
        {
            EnsureChestRowsCached();
            return _cachedChestRowTwo!;
        }
    }

    public IReadOnlyList<DashboardChestCategoryViewModel> ChestRowThree
    {
        get
        {
            EnsureChestRowsCached();
            return _cachedChestRowThree!;
        }
    }

    public string SnapshotState
    {
        get => _snapshotState;
        private set => SetField(ref _snapshotState, value);
    }

    public string LastUpdatedText
    {
        get => _lastUpdatedText;
        private set => SetField(ref _lastUpdatedText, value);
    }

    public IBrush SnapshotStateBrush => SnapshotState switch
    {
        "Live" => Brushes.ForestGreen,
        "Snapshot" => Brushes.SteelBlue,
        "Permission" or "Error" or "Unauthorized" or "Incompatible" => Brushes.Firebrick,
        _ => Brushes.DarkOrange
    };

    public IBrush ParserErrorBrush => ParserErrors == "0" ? Brushes.ForestGreen : Brushes.Firebrick;

    private IReadOnlyList<PartyHeaderCircleViewModel> _partyMemberCircles = [];
    public int PartyMemberCount => _partyMemberCircles.Count;
    public IReadOnlyList<PartyHeaderCircleViewModel> PartyMemberCircles => _partyMemberCircles;
    public string PartyClipboardText =>
        string.Join(",", PartyPanel.HeaderMembers.Select(m => m.Username).Where(n => !string.IsNullOrWhiteSpace(n)));

    private void OnPartyHeaderChanged(object? sender, EventArgs e)
    {
        RebuildPartyHeaderCircles();
    }

    private void RebuildPartyHeaderCircles()
    {
        _partyMemberCircles = PartyPanel.HeaderMembers
            .Select(m => PartyHeaderCircleViewModel.Create(m.Guid, m.Username))
            .ToArray();
        OnPropertyChanged(nameof(PartyMemberCount));
        OnPropertyChanged(nameof(PartyMemberCircles));
    }
    private bool _isStatsDropDownOpen;
    public bool IsStatsDropDownOpen
    {
        get => _isStatsDropDownOpen;
        private set
        {
            if (SetField(ref _isStatsDropDownOpen, value))
            {
                OnPropertyChanged(nameof(StatsDropDownChevronGlyph));
                UpdateDashboardHostTabActive();
            }
        }
    }
    public string StatsDropDownChevronGlyph => IsStatsDropDownOpen ? "\uF102" : "\uF103";
    public ICommand ToggleStatsDropDownCommand =>
        _toggleStatsDropDownCommand ??= new DelegateCommand(() => IsStatsDropDownOpen = !IsStatsDropDownOpen);
    private DelegateCommand? _toggleStatsDropDownCommand;

    public bool IsInGame =>
        _trackingStatus == TrackingSessionStatus.Capturing
        && _snapshot?.CurrentPlayer is not null;
    public bool IsServerDetected =>
        AlbionServerDetectionStateMachine.IsKnown(DetectedServer);
    public bool IsCharacterDetected =>
        !string.IsNullOrWhiteSpace(_snapshot?.CurrentPlayer?.CharacterName);
    public bool IsLocationDetected =>
        _snapshot?.CurrentZone is { } zone
        && (!string.IsNullOrWhiteSpace(zone.MapIndex)
            || !string.IsNullOrWhiteSpace(zone.SourceClusterIndex));
    public IBrush InGameStatusBrush => StatusBrush(IsInGame);
    public IBrush ServerStatusBrush => StatusBrush(IsServerDetected);
    public IBrush CharacterStatusBrush => StatusBrush(IsCharacterDetected);
    public IBrush LocationStatusBrush => StatusBrush(IsLocationDetected);
    public string InGameStatusText =>
        IsInGame ? Translations.StatusInGame : Translations.StatusLoggedOut;
    public string ServerStatusText => IsServerDetected
        ? Translations.Format(
            "STATUS_SERVER_DETECTED_FORMAT",
            GetServerDisplayName(DetectedServer))
        : Translations.StatusServerUndetected;
    public string CharacterStatusText => IsCharacterDetected
        ? Translations.Format(
            "STATUS_CHARACTER_DETECTED_FORMAT",
            _snapshot!.CurrentPlayer.CharacterName)
        : Translations.StatusCharacterUndetected;
    public string LocationStatusText => IsLocationDetected
        ? Translations.StatusLocationDetected
        : Translations.StatusLocationUndetected;
    public string CurrentCharacterName =>
        _snapshot?.CurrentPlayer?.CharacterName ?? string.Empty;
    public string CurrentMapName =>
        _worldCatalog.ResolveDisplayName(
            _snapshot?.CurrentZone?.MapIndex,
            _snapshot?.CurrentZone?.SourceClusterIndex,
            Translations.Translate);
    public string DiagnosticSummary =>
        $"{SnapshotState} • {LastUpdatedText} • parser errors {ParserErrors}";

    public string RequestCount => Format(_snapshot?.RequestCount);
    public string EventCount => Format(_snapshot?.EventCount);
    public string PhotonCandidates => Format(_snapshot?.Capture?.PhotonCandidates);
    public string ParserErrors => Format(_snapshot?.Capture?.ParserErrors);
    public string FameGained => Format(_dashboardSnapshot.Fame.Total);
    public string FameGainedShort => FormatShortNumber(_dashboardSnapshot.Fame.Total);
    public string FamePerHour => FormatPerHour(_dashboardSnapshot.Fame.PerHour);
    public string SilverGained => Format(_dashboardSnapshot.Silver.Total);
    public string SilverGainedShort => FormatShortNumber(_dashboardSnapshot.Silver.Total);
    public string SilverPerHour => FormatPerHour(_dashboardSnapshot.Silver.PerHour);
    public string ReSpecGained => Format(_dashboardSnapshot.ReSpec.Total);
    public string ReSpecGainedShort => FormatShortNumber(_dashboardSnapshot.ReSpec.Total);
    public string ReSpecPerHour => FormatPerHour(_dashboardSnapshot.ReSpec.PerHour);
    public string PaidSilverForReSpec =>
        $"-{Format(_dashboardSnapshot.PaidSilverForReSpec.Total)}";
    public string PaidSilverForReSpecPerHour =>
        $"-{Format(_dashboardSnapshot.PaidSilverForReSpec.PerHour)}/h";
    public string RepairCostsToday => $"-{FormatShortNumber(_repairCostSnapshot.Today)}";
    public string RepairCostsLast7Days =>
        $"-{FormatShortNumber(_repairCostSnapshot.Last7Days)}";
    public string RepairCostsLast30Days =>
        $"-{FormatShortNumber(_repairCostSnapshot.Last30Days)}";
    public string MightGained => Format(_dashboardSnapshot.Might.Total);
    public string MightGainedShort => FormatShortNumber(_dashboardSnapshot.Might.Total);
    public string MightPerHour => FormatPerHour(_dashboardSnapshot.Might.PerHour);
    public string FavorGained => Format(_dashboardSnapshot.Favor.Total);
    public string FavorGainedShort => FormatShortNumber(_dashboardSnapshot.Favor.Total);
    public string FavorPerHour => FormatPerHour(_dashboardSnapshot.Favor.PerHour);
    public string SessionElapsed => FormatElapsed(_dashboardSnapshot.Elapsed);
    public string SilverLooted => Format(_snapshot?.Session?.SilverLooted);
    public string LootObjectsSeen => Format(_snapshot?.Session?.LootObjectsSeen);
    public string ItemsLooted => Format(_snapshot?.Session?.ItemsLooted);
    public string CombatEvents => Format(ObservationCount(TrackingObservationKind.Combat, "combat_event"));
    public string CombatRequests => Format(ObservationCount(TrackingObservationKind.Combat, "combat_request"));
    public string MobsSeen => Format(ObservationCount(TrackingObservationKind.Entity, "mob_seen"));
    public string SoloKillsToday => Format(_killDeathSnapshot.SoloKillsToday);
    public string SoloKillsThisWeek => Format(_killDeathSnapshot.SoloKillsThisWeek);
    public string SoloKillsThisMonth => Format(_killDeathSnapshot.SoloKillsThisMonth);
    public string KillsToday => Format(_killDeathSnapshot.KillsToday);
    public string KillsThisWeek => Format(_killDeathSnapshot.KillsThisWeek);
    public string KillsThisMonth => Format(_killDeathSnapshot.KillsThisMonth);
    public string DeathsToday => Format(_killDeathSnapshot.DeathsToday);
    public string DeathsThisWeek => Format(_killDeathSnapshot.DeathsThisWeek);
    public string DeathsThisMonth => Format(_killDeathSnapshot.DeathsThisMonth);
    public string AverageItemPowerWhenKilling => Format(_killDeathSnapshot.AverageItemPowerWhenKilling);
    public string AverageItemPowerOfKilledEnemies => Format(_killDeathSnapshot.AverageItemPowerOfKilledEnemies);
    public string AverageItemPowerWhenDying => Format(_killDeathSnapshot.AverageItemPowerWhenDying);
    public string KillDeathHeader => _killDeathLoading
        ? Translations.KillsDeathsLoading
        : Translations.KillsDeaths;
    public string KillDeathStatus
    {
        get
        {
            if (_killDeathPlayer is null)
            {
                return "Waiting for an in-game character and Albion server";
            }

            if (_killDeathLoading)
            {
                return $"Loading {_killDeathPlayer.CharacterName} on {_killDeathPlayer.Server}…";
            }

            if (_killDeathSnapshot.Error is not null)
            {
                return _killDeathSnapshot.IsCached
                    ? $"Cached data • {_killDeathSnapshot.Error}"
                    : $"Data unavailable • {_killDeathSnapshot.Error}";
            }

            return $"{_killDeathPlayer.CharacterName} • {_killDeathPlayer.Server}";
        }
    }

    public string KillDeathLastUpdate => _killDeathSnapshot.LastUpdate is { } lastUpdate
        ? lastUpdate.UtcDateTime.ToString("HH:mm:ss 'UTC'")
        : "00:00:00 UTC";
    public string HarvestedResources => Format(_snapshot?.Session?.HarvestedResources);
    public string HarvestedStandardResources => Format(_snapshot?.Session?.HarvestedStandardResources);
    public string HarvestedBonusResources => Format(_snapshot?.Session?.HarvestedBonusResources);
    public string HarvestedPremiumResources => Format(_snapshot?.Session?.HarvestedPremiumResources);
    public string HarvestFinishedActions => Format(_snapshot?.Session?.HarvestFinishedActions);
    public string HarvestStartedActions => Format(_snapshot?.Session?.HarvestStartedActions);

    internal event EventHandler? ShowWindowFromGameWatcherRequested;
    internal event EventHandler? HideWindowFromGameWatcherRequested;

    internal void StartBackgroundRuntime()
    {
        if (_fixture is not null || HasItemPresentationFixture)
        {
            return;
        }

        _backgroundRuntime.Start();
        _gameProcessWatcher.Start();
        StartPeriodicMemoryTrim();
    }

    private void StartPeriodicMemoryTrim()
    {
        lock (_memoryTrimLock)
        {
            if (_disposed != 0 || _periodicMemoryTrimTimer is not null)
            {
                return;
            }

            _periodicMemoryTrimTimer = new Timer(
                _ => RunPeriodicMemoryTrim(),
                state: null,
                dueTime: TimeSpan.FromMinutes(3),
                period: TimeSpan.FromMinutes(3));
        }
    }

    private void RunPeriodicMemoryTrim()
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        _itemImageService.TrimInMemoryCache(maxRetained: 64);
        LinuxNativeMemory.TrimLight();
    }

    private bool _pendingHeavyMemoryCompaction;

    internal void ScheduleMemoryTrim()
    {
        if (IsFixtureMode || Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        lock (_memoryTrimLock)
        {
            if (_disposed != 0)
            {
                return;
            }

            if (_memoryTrimDebounceTimer is null)
            {
                _memoryTrimDebounceTimer = new Timer(
                    _ =>
                    {
                        if (Volatile.Read(ref _disposed) == 0)
                        {
                            var heavy = _pendingHeavyMemoryCompaction;
                            _pendingHeavyMemoryCompaction = false;
                            if (heavy)
                            {
                                LinuxNativeMemory.CompactManagedAndTrimNative();
                            }
                            else
                            {
                                LinuxNativeMemory.TrimLight();
                            }
                        }
                    },
                    state: null,
                    dueTime: TimeSpan.FromMilliseconds(1500),
                    period: Timeout.InfiniteTimeSpan);
            }
            else
            {
                _memoryTrimDebounceTimer.Change(
                    TimeSpan.FromMilliseconds(1500),
                    Timeout.InfiniteTimeSpan);
            }
        }
    }

    internal async Task InitializeV10DungeonAndDamageMeterStoresAsync(
        CancellationToken cancellationToken)
    {
        if (_fixture is not null
            || HasItemPresentationFixture
            || !AlbionServerDetectionStateMachine.IsKnown(ActiveDataServer))
        {
            return;
        }

        try
        {
            await DungeonsPanel.InitializeV10StoreAsync(
                    LinuxDesktopPaths.GetCurrentDungeonRunsPath(ActiveDataServer),
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            await DamageMeterPanel.InitializeV10SnapshotHostAsync(
                    LinuxDesktopPaths.GetDamageMeterSnapshotsDirectory(ActiveDataServer),
                    legacyFilePath: null,
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(
                $"v10 Dungeon/DamageMeter store initialization failed: {ex}");
        }
    }

    private void OnGameWatcherShowWindowRequested(object? sender, EventArgs e)
    {
        ShowWindowFromGameWatcherRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnGameWatcherHideWindowRequested(object? sender, EventArgs e)
    {
        HideWindowFromGameWatcherRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnGameWatcherStartTrackingRequested(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (StartCaptureCommand.CanExecute(null))
            {
                StartCaptureCommand.Execute(null);
            }
        });
    }

    private void OnGameWatcherStopTrackingRequested(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (StopCaptureCommand.CanExecute(null))
            {
                StopCaptureCommand.Execute(null);
            }
        });
    }

    internal GlobalSaveCoordinator GlobalSaveCoordinator => _globalSaveCoordinator;

    internal bool IsMinimizeToSystemTrayActive =>
        _persistedSettings.IsMinimizeToSystemTrayActive;

    internal bool IsStartInSystemTrayActive =>
        _persistedSettings.IsStartInSystemTrayActive;

    internal bool ShouldStartInSystemTray =>
        (_persistedSettings.IsStartInSystemTrayActive || _startInTrayArg)
        && _fixture is null
        && !HasItemPresentationFixture;

    internal bool OpenDebugConsoleOnStartup =>
        _persistedSettings.IsOpenDebugConsoleWhenStartingTheToolChecked
        && _fixture is null
        && !HasItemPresentationFixture;

    internal bool LaunchConfiguredCompanionApp()
    {
        if (_fixture is not null || HasItemPresentationFixture)
        {
            return false;
        }

        return _autostartService.TryLaunchConfiguredCompanionApp(
            _persistedSettings.AnotherAppToStartPath);
    }

    private void OnItemDetailsAlertTriggered(
        CurrentTriggeredAlertEvent<CurrentItemUserDataItem> triggeredEvent)
    {
        if (_fixture is not null || !triggeredEvent.PlaySound)
        {
            return;
        }

        var soundPath = LinuxAlertSoundPlayer.ResolveBundledSoundPath(
            _persistedSettings.SelectedAlertSound,
            defaultFileName: "alert1.wav");
        DebugConsole.Append("ALERT", $"Item alert triggered for {triggeredEvent.Item.Metadata.UniqueName} ({triggeredEvent.AlertType})");
        _alertSoundPlayer.Play(soundPath, _persistedSettings.AlertSoundVolumePercentage);
    }

    private void OnPartyDeathAlertTriggered(
        object? sender,
        IReadOnlyList<string> triggeredPlayers)
    {
        if (_fixture is not null || triggeredPlayers.Count == 0)
        {
            return;
        }

        var soundPath = LinuxAlertSoundPlayer.ResolveBundledSoundPath(
            _persistedSettings.SelectedDeathAlertSound,
            defaultFileName: "deathalert1.wav");
        DebugConsole.Append("ALERT", $"Party death alert triggered: {string.Join(", ", triggeredPlayers)}");
        _alertSoundPlayer.Play(soundPath, _persistedSettings.DeathAlertSoundVolumePercentage);
    }

    private GlobalSaveCoordinator CreateGlobalSaveCoordinator()
    {
        GlobalSaveParticipant Participant(Func<DateTime, CancellationToken, Task> save) =>
            new(
                Save: save,
                Quiesce: _ => Task.CompletedTask,
                Stop: save);

        var participants = new Dictionary<TrackingSaveFeature, GlobalSaveParticipant>
        {
            [TrackingSaveFeature.Vault] = Participant((_, ct) => StorageHistoryPanel.SaveToStoreAsync(ct)),
            [TrackingSaveFeature.Trade] = Participant((_, ct) => _tradeFeature.SaveAsync(cancellationToken: ct)),
            [TrackingSaveFeature.Treasure] = Participant((_, _) => Task.CompletedTask),
            [TrackingSaveFeature.Dashboard] = Participant((_, ct) => DashboardPanel.SaveDurableStateAsync(ct)),
            [TrackingSaveFeature.Dungeons] = new GlobalSaveParticipant(
                Save: async (_, ct) =>
                {
                    _dungeonFeature.Save();
                    await DungeonsPanel.SaveV10StoreAsync(ct).ConfigureAwait(false);
                },
                Quiesce: _ => Task.CompletedTask,
                Stop: async (_, ct) =>
                {
                    _dungeonFeature.Save();
                    await DungeonsPanel.StopV10StoreAsync(ct).ConfigureAwait(false);
                }),
            [TrackingSaveFeature.Gathering] = Participant((nowUtc, ct) => GatheringPanel.SaveDurableStateAsync(nowUtc, ct)),
            [TrackingSaveFeature.Guild] = Participant((_, ct) => GuildPanel.SaveToStoreAsync(ct)),
            [TrackingSaveFeature.Combat] = Participant((_, ct) => DamageMeterPanel.SaveV10SnapshotsAsync(ct)),
            [TrackingSaveFeature.Market] = Participant((_, ct) => _itemWindowFeature.SaveAsync(cancellationToken: ct)),
            [TrackingSaveFeature.Crafting] = Participant((_, ct) => CraftingPanel.SaveToStoreAsync(ct)),
            [TrackingSaveFeature.Cluster] = Participant((_, ct) => MapHistoryPanel.SaveToStoreAsync(ct)),
            [TrackingSaveFeature.EstimatedMarketValue] = Participant((_, _) => Task.CompletedTask)
        };

        var services = new GlobalSaveServices(
            SaveSettings: _ => { SaveDashboardSettings(); return Task.CompletedTask; },
            IsUserDataAvailable: () => _fixture is null && AlbionServerDetectionStateMachine.IsKnown(ActiveDataServer),
            SaveFavorites: ct => ItemSearchPanel.ItemDetails.SaveAlertsAsync(ct),
            NotifySaved: () => { },
            LogMissingService: ex => System.Diagnostics.Debug.WriteLine($"Global save missing service: {ex.Message}"));

        return new GlobalSaveCoordinator(participants, services);
    }

    private int _shutdownCompleted;
    private int _disposed;

    public async Task ShutdownAsync()
    {
        if (Interlocked.Exchange(ref _shutdownCompleted, 1) != 0)
        {
            return;
        }

        UnsubscribeRuntimeEvents();
        TradePanel.FlushPendingSplitterSave();
        _cancellationTokenSource.Cancel();

        await Task.Run(async () =>
        {
            _gameProcessWatcher.Dispose();
            _backgroundRuntime.Dispose();
            using var saveCts = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            if (_fixture is null && !HasItemPresentationFixture)
            {
                try
                {
                    await _globalSaveCoordinator
                        .StopAsync(DateTime.UtcNow, saveCts.Token)
                        .ConfigureAwait(false);
                }
                catch
                {
                    // Ignore shutdown global-save errors during shutdown.
                }
            }

            await FlushFeatureStoresAsync(saveCts.Token).ConfigureAwait(false);

            if (!IsFixtureMode
                && !_hasExplicitIpcSocket
                && LinuxSettingsViewModel.UsesManagedCaptureService(_captureSetupMode))
            {
                try
                {
                    using var stopCts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                    await _captureServiceManager
                        .StopAsync(stopCts.Token)
                        .ConfigureAwait(false);
                }
                catch
                {
                    // Never block desktop exit if systemd user stop fails.
                }
            }
        }).ConfigureAwait(false);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        if (Interlocked.Exchange(ref _shutdownCompleted, 1) == 0)
        {
            UnsubscribeRuntimeEvents();
            _cancellationTokenSource.Cancel();
            _gameProcessWatcher.Dispose();
            _backgroundRuntime.Dispose();

            try
            {
                Task.Run(async () =>
                {
                    using var saveCts = new CancellationTokenSource(TimeSpan.FromSeconds(4));
                    if (_fixture is null && !HasItemPresentationFixture)
                    {
                        try
                        {
                            await _globalSaveCoordinator
                                .StopAsync(DateTime.UtcNow, saveCts.Token)
                                .ConfigureAwait(false);
                        }
                        catch
                        {
                            // Ignore shutdown global-save errors during dispose.
                        }
                    }

                    await FlushFeatureStoresAsync(saveCts.Token).ConfigureAwait(false);
                }).Wait(TimeSpan.FromSeconds(5));
            }
            catch
            {
                // Best-effort bounded flush on synchronous dispose.
            }
        }

        lock (_memoryTrimLock)
        {
            _memoryTrimDebounceTimer?.Dispose();
            _memoryTrimDebounceTimer = null;
            _periodicMemoryTrimTimer?.Dispose();
            _periodicMemoryTrimTimer = null;
        }

        _footerBlinkTimer?.Stop();
        TradePanel.FlushPendingSplitterSave();
        DashboardPanel.Dispose();
        GatheringPanel.Dispose();
        PlayerInformationPanel.Dispose();
        _httpClient.Dispose();
        _itemWindowFeature.Dispose();
        _itemWindowHttpClient.Dispose();
        _sharedHttpHandler.Dispose();
        _cancellationTokenSource.Dispose();
    }

    private void UnsubscribeRuntimeEvents()
    {
        _sessionService.Updated -= OnSessionUpdated;
        ItemSearchPanel.ItemDetails.AlertTriggered -= OnItemDetailsAlertTriggered;
        DashboardPanel.PropertyChanged -= OnDashboardPanelPropertyChanged;
        PartyPanel.DeathAlertTriggered -= OnPartyDeathAlertTriggered;
        PartyPanel.PartyHeaderChanged -= OnPartyHeaderChanged;
        _gameProcessWatcher.ShowWindowRequested -= OnGameWatcherShowWindowRequested;
        _gameProcessWatcher.HideWindowRequested -= OnGameWatcherHideWindowRequested;
        _gameProcessWatcher.StartTrackingRequested -= OnGameWatcherStartTrackingRequested;
        _gameProcessWatcher.StopTrackingRequested -= OnGameWatcherStopTrackingRequested;
        _dungeonFeature.DungeonClosedSoundRequested -= OnDungeonClosedSoundRequested;
    }

    private async Task FlushFeatureStoresAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _itemWindowFeature.SaveAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch
        {
        }

        try
        {
            await _tradeFeature.SaveAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch
        {
        }

        try
        {
            _dungeonFeature.Save();
        }
        catch
        {
        }

        if (_fixture is null || !string.IsNullOrWhiteSpace(_guildStorePathOverride))
        {
            try
            {
                await GuildPanel.SaveToStoreAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
            }
        }

        if (_fixture is null || !string.IsNullOrWhiteSpace(_mapHistoryStorePathOverride))
        {
            try
            {
                await MapHistoryPanel.SaveToStoreAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
            }
        }

        if (_fixture is null || !string.IsNullOrWhiteSpace(_storageHistoryStorePathOverride))
        {
            try
            {
                await StorageHistoryPanel.SaveToStoreAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
            }
        }

        if (_fixture is null
            || !string.IsNullOrWhiteSpace(_craftingStorePathOverride)
            || !string.IsNullOrWhiteSpace(_blackMarketStorePathOverride))
        {
            try
            {
                await CraftingPanel.SaveToStoreAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
            }
        }
    }

    private void OnDungeonClosedSoundRequested(
        object? sender,
        EventArgs eventArgs)
    {
        _dungeonSoundPlayer.Play();
    }

    private TrackingSessionUpdate? _pendingUiSessionUpdate;
    private int _uiSessionUpdateScheduled;
    private TrackingSessionUpdate? _pendingDashboardSessionUpdate;
    private int _dashboardSessionDrainRunning;

    private void OnSessionUpdated(object? sender, TrackingSessionUpdate update)
    {
        if (update.Snapshot is { } snapshot)
        {
            update = update with
            {
                Snapshot = JoinZoneSnapshotResolver.Resolve(snapshot, _worldCatalog)
            };
        }
        _ = ProcessDamageMeterSessionUpdateAsync(
            update,
            _cancellationTokenSource.Token);
        EnqueueDashboardSessionUpdate(update);
        _ = ProcessGatheringSessionUpdateAsync(
            update,
            _cancellationTokenSource.Token);
        _ = ProcessTradeSessionUpdateAsync(
            update,
            _cancellationTokenSource.Token);
        _ = ProcessItemWindowSessionUpdateAsync(
            update,
            _cancellationTokenSource.Token);

        Volatile.Write(ref _pendingUiSessionUpdate, update);
        if (Interlocked.Exchange(ref _uiSessionUpdateScheduled, 1) != 0)
        {
            return;
        }

        Dispatcher.UIThread.Post(DrainPendingUiSessionUpdate);
    }

    private void DrainPendingUiSessionUpdate()
    {
        Interlocked.Exchange(ref _uiSessionUpdateScheduled, 0);
        var update = Interlocked.Exchange(ref _pendingUiSessionUpdate, null);
        if (update is null)
        {
            return;
        }

        if (!_displayCoordinator.TryPresentIpc(update))
        {
            return;
        }

        _trackingStatus = update.Status;
        _loggingFeature.SetTrackingStatus(
            update.Status,
            update.Message,
            update.ObservedAt);
        _supportsLifecycleCommands = update.SupportsLifecycleCommands;
        CaptureCommandText = _supportsLifecycleCommands
            ? "Capture helper commands are available"
            : _captureServiceText;
        DashboardPanel.IsTrackingLive = IsTrackingLive;
        DashboardPanel.CaptureStatusText = CaptureCommandText;
        if (update.Snapshot is not null)
        {
            ApplySnapshot(update.Snapshot, alreadyZoneResolved: true);
        }
        else if (_activeMainTabIndex == 2 || IsFixtureMode)
        {
            _loggingRefreshPending = false;
            LoggingPanel.Refresh();
        }
        else
        {
            _loggingRefreshPending = true;
        }

        SnapshotState = update.Status switch
        {
            TrackingSessionStatus.Ready => "Ready",
            TrackingSessionStatus.Capturing => "Live",
            TrackingSessionStatus.Stopped => "Stopped",
            TrackingSessionStatus.PermissionDenied => "Permission",
            TrackingSessionStatus.Faulted => "Error",
            TrackingSessionStatus.Disconnected => "Disconnected",
            TrackingSessionStatus.Unauthorized => "Unauthorized",
            TrackingSessionStatus.Incompatible => "Incompatible",
            _ => "Connecting"
        };

        LastUpdatedText = update.Status == TrackingSessionStatus.Capturing
            ? FormatAge(update.Snapshot?.CreatedAt ?? update.ObservedAt, "IPC")
            : update.Message ?? SnapshotState;
        RaiseAllSnapshotProperties();

        if (Volatile.Read(ref _pendingUiSessionUpdate) is not null
            && Interlocked.Exchange(ref _uiSessionUpdateScheduled, 1) == 0)
        {
            Dispatcher.UIThread.Post(DrainPendingUiSessionUpdate);
        }
    }

    internal async Task InitializeDashboardHostAsync(
        CancellationToken cancellationToken)
    {
        try
        {
            var server = ActiveDataServer;
            if (!AlbionServerDetectionStateMachine.IsKnown(server))
            {
                return;
            }

            await DashboardPanel.InitializeHostAsync(
                server,
                LinuxDesktopPaths.GetDashboardSessionDirectory(server),
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (
            cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(
                $"Dashboard host initialization failed: {ex}");
        }
    }

    private void EnqueueDashboardSessionUpdate(TrackingSessionUpdate update)
    {
        Volatile.Write(ref _pendingDashboardSessionUpdate, update);
        if (Interlocked.Exchange(ref _dashboardSessionDrainRunning, 1) != 0)
        {
            return;
        }

        _ = DrainDashboardSessionUpdatesAsync(_cancellationTokenSource.Token);
    }

    private async Task DrainDashboardSessionUpdatesAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var next = Interlocked.Exchange(ref _pendingDashboardSessionUpdate, null);
                if (next is null)
                {
                    break;
                }

                await ProcessDashboardSessionUpdateAsync(next, cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        finally
        {
            Interlocked.Exchange(ref _dashboardSessionDrainRunning, 0);
            if (!cancellationToken.IsCancellationRequested
                && Volatile.Read(ref _pendingDashboardSessionUpdate) is not null
                && Interlocked.Exchange(ref _dashboardSessionDrainRunning, 1) == 0)
            {
                _ = DrainDashboardSessionUpdatesAsync(cancellationToken);
            }
        }
    }

    private long ResolveDashboardItemUnitPrice(int itemIndex)
    {
        if (itemIndex <= 0 || !AlbionServerDetectionStateMachine.IsKnown(ActiveDataServer))
        {
            return 0L;
        }

        var avgInternal = _estimatedMarketValueService.GetNearestToAverageInternal(
            itemIndex,
            _itemCatalog);
        return avgInternal > 0 ? avgInternal / 10_000L : 0L;
    }

    private async Task ProcessDashboardSessionUpdateAsync(
        TrackingSessionUpdate update,
        CancellationToken cancellationToken)
    {
        if (update.Snapshot is not { } snapshot)
        {
            return;
        }

        try
        {
            var observedServer = snapshot.DetectedServer
                                 ?? snapshot.CurrentPlayer?.Server;
            var server = observedServer is { } detected
                         && AlbionServerDetectionStateMachine.IsKnown(detected)
                ? detected
                : ActiveDataServer;
            if (!AlbionServerDetectionStateMachine.IsKnown(server))
            {
                return;
            }

            await DashboardPanel.InitializeHostAsync(
                server,
                LinuxDesktopPaths.GetDashboardSessionDirectory(server),
                cancellationToken).ConfigureAwait(false);
            await DashboardPanel.HandleLiveSnapshotAsync(
                snapshot,
                _persistedSettings.MainTrackingCharacterName,
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (
            cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(
                $"Dashboard session update failed: {ex}");
        }
    }

    internal async Task InitializeGatheringHostAsync(
        CancellationToken cancellationToken)
    {
        try
        {
            var server = ActiveDataServer;
            if (!AlbionServerDetectionStateMachine.IsKnown(server))
            {
                return;
            }

            await GatheringPanel.InitializeHostAsync(
                server,
                LinuxDesktopPaths.GetGatheringSessionDirectory(server),
                LinuxDesktopPaths.GetIsolatedServerUserDataRoot(),
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (
            cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(
                $"Gathering host initialization failed: {ex}");
        }
    }

    private async Task ProcessGatheringSessionUpdateAsync(
        TrackingSessionUpdate update,
        CancellationToken cancellationToken)
    {
        if (update.Snapshot is not { } snapshot)
        {
            return;
        }

        try
        {
            var observedServer = snapshot.DetectedServer
                                 ?? snapshot.CurrentPlayer?.Server;
            var server = observedServer is { } detected
                         && AlbionServerDetectionStateMachine.IsKnown(detected)
                ? detected
                : ActiveDataServer;
            if (!AlbionServerDetectionStateMachine.IsKnown(server))
            {
                return;
            }

            await GatheringPanel.InitializeHostAsync(
                server,
                LinuxDesktopPaths.GetGatheringSessionDirectory(server),
                LinuxDesktopPaths.GetIsolatedServerUserDataRoot(),
                cancellationToken).ConfigureAwait(false);
            await GatheringPanel.HandleLiveSnapshotAsync(
                snapshot,
                _persistedSettings.MainTrackingCharacterName,
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (
            cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(
                $"Gathering session update failed: {ex}");
        }
    }

    private async Task ProcessDamageMeterSessionUpdateAsync(
        TrackingSessionUpdate update,
        CancellationToken cancellationToken)
    {
        try
        {
            var observedServer = update.Snapshot?.DetectedServer
                                 ?? update.Snapshot?.CurrentPlayer?.Server;
            var server = observedServer is { } detected
                         && AlbionServerDetectionStateMachine.IsKnown(detected)
                ? detected
                : ActiveDataServer;
            var beforeSession = _damageMeterFeature.Current;
            var beforeState = _damageMeterFeature.RecoveryState;
            var beforeMessage = _damageMeterFeature.PersistenceError ?? _damageMeterFeature.RecoveryMessage;
            await _damageMeterFeature
                .HandleSessionUpdateAsync(
                    update,
                    ResolveDamageMeterSnapshotsPath(server),
                    cancellationToken)
                .ConfigureAwait(false);
            var afterMessage = _damageMeterFeature.PersistenceError ?? _damageMeterFeature.RecoveryMessage;
            if (!ReferenceEquals(beforeSession, _damageMeterFeature.Current)
                || beforeState != _damageMeterFeature.RecoveryState
                || !string.Equals(beforeMessage, afterMessage, StringComparison.Ordinal))
            {
                await Dispatcher.UIThread.InvokeAsync(
                    DamageMeterPanel.Refresh);
            }
        }
        catch (OperationCanceledException) when (
            cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(
                $"Damage Meter session update failed: {ex}");
        }
    }

    private async Task ProcessTradeSessionUpdateAsync(
        TrackingSessionUpdate update,
        CancellationToken cancellationToken)
    {
        try
        {
            var observedServer = update.Snapshot?.DetectedServer
                                 ?? update.Snapshot?.CurrentPlayer?.Server;
            var server = observedServer is { } detected
                         && AlbionServerDetectionStateMachine.IsKnown(detected)
                ? detected
                : ActiveDataServer;
            var before = _tradeFeature.Current;
            var applyResult = await _tradeFeature.HandleSessionUpdateAsync(
                    update,
                    server,
                    cancellationToken)
                .ConfigureAwait(false);
            if (HasTradeStateChanged(before, applyResult))
            {
                await Dispatcher.UIThread.InvokeAsync(TradePanel.Refresh);
            }
        }
        catch (OperationCanceledException) when (
            cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(
                $"Trade session update failed: {ex}");
        }
    }

    private async Task ProcessItemWindowSessionUpdateAsync(
        TrackingSessionUpdate update,
        CancellationToken cancellationToken)
    {
        if (update.Snapshot is null)
        {
            return;
        }

        try
        {
            var observedServer = update.Snapshot.DetectedServer
                                 ?? update.Snapshot.CurrentPlayer?.Server;
            var server = observedServer is { } detected
                         && AlbionServerDetectionStateMachine.IsKnown(detected)
                ? detected
                : ActiveDataServer;
            await _itemWindowFeature.ApplySnapshotAsync(
                    update.Snapshot,
                    server,
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (
            cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(
                $"Item Window session update failed: {ex}");
        }
    }

    private async Task ProcessTradeSnapshotAsync(
        TrackingPacketSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        try
        {
            snapshot = JoinZoneSnapshotResolver.Resolve(snapshot, _worldCatalog);
            var observedServer = snapshot.DetectedServer
                                 ?? snapshot.CurrentPlayer?.Server;
            var server = observedServer is { } detected
                         && AlbionServerDetectionStateMachine.IsKnown(detected)
                ? detected
                : ActiveDataServer;
            var before = _tradeFeature.Current;
            var applyResult = await _tradeFeature.ApplySnapshotAsync(
                    snapshot,
                    server,
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            if (HasTradeStateChanged(before, applyResult))
            {
                await Dispatcher.UIThread.InvokeAsync(TradePanel.Refresh);
            }
        }
        catch (OperationCanceledException) when (
            cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(
                $"Trade diagnostic snapshot failed: {ex}");
        }
    }

    private static bool HasTradeStateChanged(
        TradeFeatureSnapshot before,
        TradeFeatureApplyResult applyResult)
    {
        var after = applyResult.Snapshot;
        return applyResult.AcceptedRecords.Count > 0
               || applyResult.PersistenceAttempted
               || applyResult.ShouldShowEncryptedDataNotice
               || after.ActiveServer != before.ActiveServer
               || after.TrackingStatus != before.TrackingStatus
               || after.LoadStatus != before.LoadStatus
               || after.SaveStatus != before.SaveStatus
               || after.Session.Records.Count != before.Session.Records.Count
               || after.Session.PersistenceActivitySequence != before.Session.PersistenceActivitySequence
               || after.UpdatedAt.Date != before.UpdatedAt.Date
               || after.HasSequenceGap != before.HasSequenceGap
               || !string.Equals(after.ErrorMessage, before.ErrorMessage, StringComparison.Ordinal);
    }

    private async Task RefreshFallbackLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                TrackingPacketSnapshot? snapshot = null;
                string? fallbackError = null;

                if (!_displayCoordinator.IsIpcLive)
                {
                    try
                    {
                        snapshot = await SnapshotFileReader.ReadAsync(SnapshotPath, cancellationToken)
                            .ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is IOException or JsonException)
                    {
                        fallbackError = ex.Message;
                    }
                }

                if (snapshot is not null)
                {
                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        if (!_displayCoordinator.TryPresentDiagnostic())
                        {
                            return;
                        }

                        _ = ProcessTradeSnapshotAsync(
                            snapshot,
                            _cancellationTokenSource.Token);
                        _ = ProcessItemWindowSessionUpdateAsync(
                            new TrackingSessionUpdate(
                                snapshot.CreatedAt,
                                TrackingSessionStatus.Capturing,
                                snapshot),
                            _cancellationTokenSource.Token);
                        ApplySnapshot(snapshot);
                        var age = DateTimeOffset.UtcNow - snapshot.CreatedAt;
                        SnapshotState = age <= TimeSpan.FromSeconds(15) ? "Snapshot" : "Stale";
                        LastUpdatedText = FormatAge(snapshot.CreatedAt, "Diagnostic file");
                        RaiseAllSnapshotProperties();
                    });
                }
                else if (fallbackError is not null)
                {
                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        if (_displayCoordinator.TryPresentDiagnostic())
                        {
                            SnapshotState = "Error";
                            LastUpdatedText = $"Diagnostic snapshot failed: {fallbackError}";
                            RaiseAllSnapshotProperties();
                        }
                    });
                }

                var needsExtendedDashboardTick = _isExtendedDashboardWindowOpen || IsFixtureMode;
                var needsDashboardSessionTimeTick = _activeMainTabIndex == 0
                    && _isMainWindowVisible
                    && DashboardPanel.HasActiveSession;
                var needsDungeonTimerTick = (_dungeonFeature.CloseTimer.IsVisible
                        && !_dungeonFeature.CloseTimer.IsDungeonClosed)
                    || (_activeMainTabIndex == 3 && _isMainWindowVisible);
                var needsDamageMeterTimerTick = DamageMeterPanel.IsHostVisible
                    && DamageMeterPanel.HasActiveCombatInterval;
                if (needsExtendedDashboardTick || needsDashboardSessionTimeTick || needsDungeonTimerTick || needsDamageMeterTimerTick)
                {
                    await Dispatcher.UIThread.InvokeAsync(() =>
                    {
                        if (needsDashboardSessionTimeTick)
                        {
                            DashboardPanel.RefreshLiveSessionTime();
                        }

                        if (needsDungeonTimerTick)
                        {
                            _dungeonFeature.TickCloseTimer();
                            DungeonsPanel.RefreshTimer();
                        }

                        if (needsDamageMeterTimerTick)
                        {
                            DamageMeterPanel.TickLiveCombatTimers();
                        }

                        if (needsExtendedDashboardTick)
                        {
                            _dashboardSnapshot = _dashboardSession.Refresh();
                            var previousChest = _chestSnapshot;
                            _chestSnapshot = _chestService.CreateSnapshot(
                                _snapshot?.CurrentPlayer,
                                DateTimeOffset.UtcNow);
                            _repairCostSnapshot = _repairCostService.CreateSnapshot(
                                _snapshot?.CurrentPlayer,
                                DateTimeOffset.Now);
                            RefreshHistoryChart(force: false);
                            RaiseDashboardProperties();
                            if (!Equals(previousChest, _chestSnapshot))
                            {
                                RaiseChestProperties();
                            }

                            RaiseRepairCostProperties();
                        }
                    });
                }

                await Task.Delay(_refreshInterval, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private async Task EnsureCaptureServiceAsync(CancellationToken cancellationToken)
    {
        try
        {
            var result = await _captureServiceManager
                .EnsureStartedAsync(cancellationToken)
                .ConfigureAwait(false);
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                _captureServiceText = result.Message;
                if (!_supportsLifecycleCommands)
                {
                    CaptureCommandText = result.Message;
                }
            });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    internal bool TryGetFooterUpdatePage(out Uri? releasePage)
    {
        releasePage = _footerUpdatePage;
        return IsFooterUpdateAvailable && releasePage is not null;
    }

    internal FooterVersionInfo CurrentFooterVersion => _footerVersion;
    internal LinuxReleaseUpdateResult? LatestUpdateResult => _latestUpdateResult;
    internal HttpClient SharedHttpClient => _httpClient;

    internal async Task<LinuxReleaseUpdateResult> CheckForUpdatesNowAsync(
        CancellationToken cancellationToken = default)
    {
        if (_fixture is not null)
        {
            return _latestUpdateResult ?? new LinuxReleaseUpdateResult(
                LinuxReleaseUpdateStatus.Current,
                _footerVersion.Version,
                _footerVersion.Version,
                null,
                "Fixture mode: update check disabled.",
                CurrentReleaseVersion: _footerVersion.ReleaseVersion,
                LatestReleaseVersion: _footerVersion.ReleaseVersion);
        }

        var result = await _releaseUpdateService.CheckAsync(
                _footerVersion.ReleaseVersion,
                cancellationToken)
            .ConfigureAwait(false);
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            _latestUpdateResult = result;
            SetFooterUpdateState(
                result.IsUpdateAvailable,
                result.ReleasePage,
                result.Message,
                blink: result.IsUpdateAvailable);
        });
        return result;
    }

    private void InitializeFooterUpdateState(string? fixture)
    {
        switch (fixture?.Trim().ToLowerInvariant())
        {
            case "update":
                var deterministicPage = new Uri(LinuxReleaseUpdateService.ReleasesPageUrl);
                _latestUpdateResult = new LinuxReleaseUpdateResult(
                    LinuxReleaseUpdateStatus.Available,
                    _footerVersion.Version,
                    new Version(_footerVersion.Version.Major, _footerVersion.Version.Minor, _footerVersion.Version.Build + 1),
                    deterministicPage,
                    "Deterministic Linux update available.",
                    CurrentReleaseVersion: _footerVersion.ReleaseVersion,
                    LatestReleaseVersion: new LinuxReleaseVersion(_footerVersion.Version, _footerVersion.LinuxRevision + 1),
                    ReleaseTag: $"v{LinuxReleaseVersion.FormatBaseVersion(_footerVersion.Version)}-linux.{_footerVersion.LinuxRevision + 1}",
                    ReleaseNotes: "Deterministic test update notes.");
                SetFooterUpdateState(
                    true,
                    deterministicPage,
                    "Deterministic Linux update available.",
                    blink: false);
                _isFooterUpdateBlinkRed = true;
                OnPropertyChanged(nameof(FooterVersionBrush));
                return;
            case "current":
                _latestUpdateResult = null;
                SetFooterUpdateState(
                    false,
                    null,
                    "Deterministic current-version state.",
                    blink: false);
                return;
        }

        if (_fixture is null)
        {
            _ = RunFooterUpdateLoopAsync(
                _cancellationTokenSource.Token);
        }
        else
        {
            SetFooterUpdateState(
                false,
                null,
                "Fixture mode: update check disabled.",
                blink: false);
        }
    }

    private async Task RunFooterUpdateLoopAsync(
        CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var result = await _releaseUpdateService.CheckAsync(
                        _footerVersion.ReleaseVersion,
                        cancellationToken)
                    .ConfigureAwait(false);
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    _latestUpdateResult = result;
                    SetFooterUpdateState(
                        result.IsUpdateAvailable,
                        result.ReleasePage,
                        result.Message,
                        blink: result.IsUpdateAvailable);
                });
                await Task.Delay(
                        TimeSpan.FromMinutes(30),
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (
            cancellationToken.IsCancellationRequested)
        {
        }
    }

    private bool _isMainWindowVisible = true;
    private bool _footerBlinkDesired;

    internal void SetMainWindowVisible(bool isVisible)
    {
        if (_isMainWindowVisible == isVisible)
        {
            return;
        }

        _isMainWindowVisible = isVisible;
        if (_footerBlinkTimer is not null)
        {
            if (isVisible && _footerBlinkDesired)
            {
                _footerBlinkTimer.Start();
            }
            else
            {
                _footerBlinkTimer.Stop();
            }
        }
    }

    private void SetFooterUpdateState(
        bool isAvailable,
        Uri? releasePage,
        string message,
        bool blink)
    {
        _footerUpdatePage = releasePage;
        _footerUpdateMessage = message;
        _isFooterUpdateAvailable = isAvailable;
        _isFooterUpdateBlinkRed = isAvailable;
        _footerBlinkDesired = isAvailable && blink;

        _footerBlinkTimer?.Stop();
        _footerBlinkTimer = null;
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }
        if (_footerBlinkDesired)
        {
            _footerBlinkTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(550)
            };
            _footerBlinkTimer.Tick += (_, _) =>
            {
                if (!_isMainWindowVisible)
                {
                    return;
                }

                _isFooterUpdateBlinkRed = !_isFooterUpdateBlinkRed;
                OnPropertyChanged(nameof(FooterVersionBrush));
            };
            if (_isMainWindowVisible)
            {
                _footerBlinkTimer.Start();
            }
        }

        OnPropertyChanged(nameof(IsFooterUpdateAvailable));
        OnPropertyChanged(nameof(FooterVersionBrush));
        OnPropertyChanged(nameof(FooterUpdateMessage));
    }

    private void RaiseAllSnapshotProperties()
    {
        OnPropertyChanged(nameof(IsTrackingLive));
        _resetDashboardCommand.RaiseCanExecuteChanged();
        _startCaptureCommand.RaiseCanExecuteChanged();
        _stopCaptureCommand.RaiseCanExecuteChanged();
        OnPropertyChanged(nameof(SnapshotStateBrush));
        OnPropertyChanged(nameof(ParserErrorBrush));
        OnPropertyChanged(nameof(RequestCount));
        OnPropertyChanged(nameof(EventCount));
        OnPropertyChanged(nameof(PhotonCandidates));
        OnPropertyChanged(nameof(ParserErrors));
        OnPropertyChanged(nameof(IsInGame));
        OnPropertyChanged(nameof(IsServerDetected));
        OnPropertyChanged(nameof(IsCharacterDetected));
        OnPropertyChanged(nameof(IsLocationDetected));
        OnPropertyChanged(nameof(InGameStatusBrush));
        OnPropertyChanged(nameof(ServerStatusBrush));
        OnPropertyChanged(nameof(CharacterStatusBrush));
        OnPropertyChanged(nameof(LocationStatusBrush));
        OnPropertyChanged(nameof(InGameStatusText));
        OnPropertyChanged(nameof(ServerStatusText));
        OnPropertyChanged(nameof(CharacterStatusText));
        OnPropertyChanged(nameof(LocationStatusText));
        OnPropertyChanged(nameof(CurrentCharacterName));
        OnPropertyChanged(nameof(CurrentMapName));
        OnPropertyChanged(nameof(DiagnosticSummary));
        OnPropertyChanged(nameof(FameGained));
        OnPropertyChanged(nameof(FameGainedShort));
        OnPropertyChanged(nameof(SilverGained));
        OnPropertyChanged(nameof(SilverGainedShort));
        OnPropertyChanged(nameof(SilverLooted));
        OnPropertyChanged(nameof(LootObjectsSeen));
        OnPropertyChanged(nameof(ItemsLooted));
        OnPropertyChanged(nameof(CombatEvents));
        OnPropertyChanged(nameof(CombatRequests));
        OnPropertyChanged(nameof(MobsSeen));
        RaiseChestProperties();
        RaiseRepairCostProperties();
        RaiseKillDeathProperties();
        OnPropertyChanged(nameof(HarvestedResources));
        OnPropertyChanged(nameof(HarvestedStandardResources));
        OnPropertyChanged(nameof(HarvestedBonusResources));
        OnPropertyChanged(nameof(HarvestedPremiumResources));
        OnPropertyChanged(nameof(HarvestFinishedActions));
        OnPropertyChanged(nameof(HarvestStartedActions));
        RaiseGatheringProperties();
        RaiseDashboardProperties();
    }

    private void RaiseDashboardProperties()
    {
        OnPropertyChanged(nameof(FameGained));
        OnPropertyChanged(nameof(FamePerHour));
        OnPropertyChanged(nameof(SilverGained));
        OnPropertyChanged(nameof(SilverPerHour));
        OnPropertyChanged(nameof(ReSpecGained));
        OnPropertyChanged(nameof(ReSpecGainedShort));
        OnPropertyChanged(nameof(ReSpecPerHour));
        OnPropertyChanged(nameof(PaidSilverForReSpec));
        OnPropertyChanged(nameof(PaidSilverForReSpecPerHour));
        OnPropertyChanged(nameof(MightGained));
        OnPropertyChanged(nameof(MightGainedShort));
        OnPropertyChanged(nameof(MightPerHour));
        OnPropertyChanged(nameof(FavorGained));
        OnPropertyChanged(nameof(FavorGainedShort));
        OnPropertyChanged(nameof(FavorPerHour));
        OnPropertyChanged(nameof(SessionElapsed));
    }

    private void ApplySnapshot(TrackingPacketSnapshot snapshot, bool alreadyZoneResolved = false)
    {
        if (!alreadyZoneResolved)
        {
            snapshot = JoinZoneSnapshotResolver.Resolve(snapshot, _worldCatalog);
        }
        var observedServer = snapshot.DetectedServer
                             ?? snapshot.CurrentPlayer?.Server;
        var serverTransition = observedServer is { } detectedServer
            ? _serverContext.ObserveDetectedServer(detectedServer)
            : null;
        if (serverTransition?.ActiveDataServerChanged == true
            && AlbionServerDetectionStateMachine.IsKnown(ActiveDataServer))
        {
            SwitchEstimatedMarketValueServer(ActiveDataServer);
            SwitchItemSearchUserStateServer(ActiveDataServer);
            SwitchDungeonHistoryServer(ActiveDataServer);
            SwitchLootComparatorStateStore(ActiveDataServer);
            _ = SwitchTradeRecordStoreAsync(
                ActiveDataServer,
                _cancellationTokenSource.Token);
            _ = SwitchItemWindowServerAsync(
                ActiveDataServer,
                _cancellationTokenSource.Token);
            _ = SwitchGuildStoreAsync(
                ActiveDataServer,
                _cancellationTokenSource.Token);
            _ = SwitchMapHistoryStoreAsync(
                ActiveDataServer,
                _cancellationTokenSource.Token);
            _ = SwitchStorageHistoryStoreAsync(
                ActiveDataServer,
                _cancellationTokenSource.Token);
            _ = SwitchCraftingStoresAsync(
                ActiveDataServer,
                _cancellationTokenSource.Token);
            _ = SwitchDamageMeterSnapshotStoreAsync(
                ResolveDamageMeterSnapshotsPath(ActiveDataServer),
                _cancellationTokenSource.Token);
            if (_fixture is null)
            {
                _ = PlayerInformationPanel.OnDetectedServerChangedAsync(
                    ActiveDataServer,
                    cancellationToken: _cancellationTokenSource.Token);
            }
        }

        _snapshot = snapshot;
        _loggingFeature.Apply(snapshot);
        PartyPanel.ApplyCaptureSnapshot(snapshot);
        _dashboardSnapshot = _dashboardSession.Apply(snapshot);
        _dungeonSnapshot = _dungeonFeature.Apply(snapshot).Session;
        DungeonsPanel.ApplyCaptureSnapshot(snapshot);
        if (_activeMainTabIndex == 3 || IsFixtureMode)
        {
            _dungeonsRefreshPending = false;
            DungeonsPanel.Refresh();
        }
        else
        {
            _dungeonsRefreshPending = true;
        }
        GuildPanel.ApplyCaptureSnapshot(snapshot);
        MapHistoryPanel.ApplyCaptureSnapshot(snapshot);
        StorageHistoryPanel.ApplyCaptureSnapshot(snapshot);
        CraftingPanel.ApplyCaptureSnapshot(snapshot);
        DamageMeterPanel.ApplyCaptureSnapshot(snapshot);
        if (_fixture is null
            && !string.IsNullOrWhiteSpace(snapshot.CurrentPlayer?.CharacterName))
        {
            _ = PlayerInformationPanel.LoadLocalPlayerAsync(
                snapshot.CurrentPlayer.CharacterName,
                cancellationToken: _cancellationTokenSource.Token);
        }
        _chestSnapshot = _chestService.Apply(snapshot);
        _historyService.Apply(snapshot);
        _repairCostSnapshot = _repairCostService.Apply(snapshot);
        if (AlbionServerDetectionStateMachine.IsKnown(ActiveDataServer))
        {
            var previousMarketVersion = _estimatedMarketValueService.Version;
            _estimatedMarketValueService.Apply(
                snapshot,
                _itemCatalog,
                ActiveDataServer);
            if ((_itemSearchCatalogApplied || IsFixtureMode)
                && _estimatedMarketValueService.Version != previousMarketVersion)
            {
                RefreshItemSearchStates();
            }
        }

        _gatheringSnapshot = _gatheringService.Apply(
            snapshot,
            acceptNewEvents: IsGatheringActive,
            estimatedMarketValueResolver: itemIndex =>
                AlbionServerDetectionStateMachine.IsKnown(ActiveDataServer)
                    ? _estimatedMarketValueService
                        .GetNearestToAverageInternal(
                            itemIndex,
                            _itemCatalog)
                    : 0,
            autoDelete: SelectedGatheringAutoDelete.Value);
        if (serverTransition?.ShouldRefreshServerBoundFeatures == true
            && snapshot.CurrentPlayer is null)
        {
            _killDeathPlayer = null;
            _killDeathSnapshot = DashboardKillDeathSnapshot.Waiting;
        }

        if (IsFixtureMode)
        {
            RefreshGatheringRows();
        }

        RefreshHistoryChart(force: false);
        if (_activeMainTabIndex == 2 || IsFixtureMode)
        {
            _loggingRefreshPending = false;
            LoggingPanel.Refresh();
        }
        else
        {
            _loggingRefreshPending = true;
        }
        ScheduleKillDeathRefresh(snapshot.CurrentPlayer);
    }

    private void RaiseChestProperties()
    {
        OnPropertyChanged(nameof(ChestRowOne));
        OnPropertyChanged(nameof(ChestRowTwo));
        OnPropertyChanged(nameof(ChestRowThree));
    }

    private DashboardChestCategoryViewModel CreateChestCategory(
        DashboardChestType type,
        string displayName,
        bool isAvalonian = false)
    {
        var category = _chestSnapshot.Get(type);
        var iconSource = isAvalonian
            ? AvalonianChestImage
            : StaticChestImage;

        return new DashboardChestCategoryViewModel(
            displayName,
            DashboardChestClassifier.DisplayRarities
                .Select(rarity =>
                {
                    var counts = category.Get(rarity);
                    return new DashboardChestRarityViewModel(
                        iconSource,
                        isAvalonian ? 45 : 28,
                        GetChestGlowSource(rarity),
                        Format(counts.Last7Days),
                        Format(counts.Last30Days),
                        Format(counts.Last365Days));
                })
                .ToArray());
    }

    private static IImage GetChestGlowSource(DashboardChestRarity rarity)
    {
        return ChestGlowImages[rarity];
    }

    private static IImage LoadImage(string uri)
    {
        return LinuxAssetBitmapCache.GetOrLoad(uri, decodeWidth: 64);
    }

    private static IReadOnlyDictionary<string, IImage> CreateNavigationIcons()
    {
        const string root =
            "avares://StatisticsAnalysisTool.LinuxDesktop/Assets/Navigation/";
        return new Dictionary<string, IImage>(StringComparer.Ordinal)
        {
            ["Dashboard"] = LoadTintedImage($"{root}dashboard.png", "#677683"),
            ["ItemSearch"] = LoadTintedImage($"{root}magnifying-glass.png", "#677683"),
            ["Logging"] = LoadTintedImage($"{root}log.png", "#677683"),
            ["Dungeons"] = LoadTintedImage($"{root}dark.png", "#677683"),
            ["DamageMeter"] = LoadTintedImage($"{root}bar-chart-rotated.png", "#677683"),
            ["TradeMonitoring"] = LoadTintedImage($"{root}market.png", "#677683"),
            ["Gathering"] = LoadTintedImage($"{root}pickaxe.png", "#677683"),
            ["Crafting"] = LoadTintedImage($"{root}anvil.png", "#677683"),
            ["Party"] = LoadTintedImage($"{root}teamwork.png", "#677683"),
            ["Guild"] = LoadTintedImage($"{root}shield.png", "#677683"),
            ["StorageHistory"] = LoadTintedImage($"{root}treasure.png", "#677683"),
            ["MapHistory"] = LoadTintedImage($"{root}location.png", "#677683"),
            ["PlayerInformation"] = LoadTintedImage($"{root}baseball-player.png", "#677683"),
            ["Donations"] = LoadTintedImage($"{root}money.png", "#FBBA00"),
            ["Thanks"] = LoadTintedImage(
                "avares://StatisticsAnalysisTool.LinuxDesktop/Assets/heart.png",
                "#C85358"),
            ["Settings"] = LoadTintedImage($"{root}setting.png", "#677683")
        };
    }

    private static IImage LoadTintedImage(string uri, string color)
    {
        return LinuxAssetBitmapCache.GetOrLoadTinted(uri, color, targetSize: 44);
    }

    private static readonly IBrush DetectedStatusBrush =
        new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Color.Parse("#35DB6C"));
    private static readonly IBrush PendingStatusBrush =
        new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Color.Parse("#F2B83B"));

    private static IBrush StatusBrush(bool isDetected)
    {
        return isDetected ? DetectedStatusBrush : PendingStatusBrush;
    }

    private string GetServerDisplayName(AlbionServerLocation server)
    {
        return server switch
        {
            AlbionServerLocation.America => Translations.StatusServerAmerica,
            AlbionServerLocation.Asia => Translations.StatusServerAsia,
            AlbionServerLocation.Europe => Translations.StatusServerEurope,
            _ => string.Empty
        };
    }

    private void ToggleLootedChests()
    {
        IsLootedChestsVisible = !IsLootedChestsVisible;
    }

    private void ToggleKillDeath()
    {
        IsKillDeathVisible = !IsKillDeathVisible;
    }

    private void ToggleActivityChart()
    {
        IsActivityChartVisible = !IsActivityChartVisible;
        if (IsActivityChartVisible)
        {
            RefreshHistoryChart(force: true);
        }
    }

    private void ToggleReSpec()
    {
        IsReSpecVisible = !IsReSpecVisible;
    }

    private void ToggleRepairCosts()
    {
        IsRepairCostsVisible = !IsRepairCostsVisible;
    }

    private void ToggleNavigation()
    {
        IsNavigationMenuOpen = !IsNavigationMenuOpen;
    }

    private void RaiseRepairCostProperties()
    {
        OnPropertyChanged(nameof(RepairCostsToday));
        OnPropertyChanged(nameof(RepairCostsLast7Days));
        OnPropertyChanged(nameof(RepairCostsLast30Days));
    }

    private void RefreshGatheringRows()
    {
        var selectedIds = GatheringRows
            .Where(x => x.IsSelected)
            .SelectMany(x => x.Entry.RecordIds)
            .ToHashSet();
        GatheringRows.Clear();
        foreach (var entry in _gatheringSnapshot.Entries)
        {
            _itemCatalog.TryGet(entry.ItemIndex, out var item);
            var row = new GatheringRowViewModel(
                entry,
                item,
                _worldCatalog,
                Translations.Translate,
                Translations.CultureName,
                MissingItemImage,
                _itemImageService,
                _cancellationTokenSource.Token,
                RaiseGatheringCommandState);
            if (entry.RecordIds.Any(selectedIds.Contains))
            {
                row.IsSelected = true;
            }

            GatheringRows.Add(row);
        }

        _gatheringStatsEntries = _gatheringSnapshot.Entries
            .Where(entry => IsInGatheringTimeRange(
                entry.GatheredAt,
                SelectedGatheringTimeRange.Range))
            .Where(IsInSelectedGatheringCategory)
            .ToArray();
        RaiseGatheringProperties();
    }

    private bool IsInSelectedGatheringCategory(GatheringEntry entry)
    {
        if (SelectedGatheringFilter.Category is not { } category)
        {
            return true;
        }

        if (entry.HasBeenFished)
        {
            return category == GatheringResourceCategory.Fishing;
        }

        return _itemCatalog.TryGet(entry.ItemIndex, out var item)
               && item?.GatheringCategory == category;
    }

    private void RaiseGatheringProperties()
    {
        OnPropertyChanged(nameof(GatheringTotalAmount));
        OnPropertyChanged(nameof(GatheringStandardAmount));
        OnPropertyChanged(nameof(GatheringBonusAmount));
        OnPropertyChanged(nameof(GatheringPremiumAmount));
        OnPropertyChanged(nameof(GatheringMiningProcesses));
        OnPropertyChanged(nameof(GatheringResourceValue));
        OnPropertyChanged(nameof(GatheringResourceValuePerHour));
        OnPropertyChanged(nameof(GatheringDataStatus));
        OnPropertyChanged(nameof(IsGatheringFilterEnabled));
        if (IsFixtureMode)
        {
            RefreshGatheringChart();
        }

        RaiseGatheringCommandState();
    }

    private void RefreshGatheringChart()
    {
        if (_selectedGatheringTimeRange is null
            || _selectedGatheringChartValue is null
            || GatheringChartFilters is null)
        {
            return;
        }

        var chart = _gatheringChartService.CreateChart(
            _gatheringSnapshot.Entries,
            _itemCatalog,
            SelectedGatheringTimeRange.Range,
            GatheringChartFilters
                .Where(filter => filter.IsSelected)
                .Select(filter => filter.Category),
            SelectedGatheringChartValue.Value,
            _fixture?.Now,
            Translations.Culture);
        GatheringChartXAxes =
        [
            new Axis
            {
                LabelsRotation = 15,
                Labels = chart.Labels.ToArray()
            }
        ];
        GatheringChartSeries = new ObservableCollection<ISeries>(
            chart.Series.Select(CreateGatheringLineSeries));
    }

    private ISeries CreateGatheringLineSeries(
        GatheringChartSeries series)
    {
        var filter = GatheringChartFilters.First(x =>
            x.Category == series.ResourceCategory);
        var color = GetGatheringColor(series.ResourceCategory);
        var points = series.Values
            .Select((value, index) => new ObservablePoint(index, value))
            .ToArray();

        return new LineSeries<ObservablePoint>
        {
            Name = filter.Name,
            Values = points,
            Fill = new SolidColorPaint(color.WithAlpha(0x33)),
            Stroke = new SolidColorPaint(color),
            GeometryStroke = new SolidColorPaint(color),
            GeometryFill = new SolidColorPaint(color),
            GeometrySize = 5,
            YToolTipLabelFormatter = point =>
                Math.Round(point.Coordinate.PrimaryValue)
                    .ToString("N0", CultureInfo.CurrentCulture)
        };
    }

    private IReadOnlyList<GatheringChartSeriesFilterViewModel>
        CreateGatheringChartFilters(string? selectedSeries)
    {
        var selected = ParseGatheringChartSeries(selectedSeries);
        var filters = new List<GatheringChartSeriesFilterViewModel>();
        foreach (var category in GatheringChartService.ResourceCategories)
        {
            var color = GetGatheringColor(category);
            var filter = new GatheringChartSeriesFilterViewModel(
                category,
                GetGatheringCategoryName(category),
                new ImmutableSolidColorBrush(
                    Avalonia.Media.Color.FromArgb(
                        color.Alpha,
                        color.Red,
                        color.Green,
                        color.Blue)),
                RefreshGatheringChart);
            if (selected is not null)
            {
                filter.IsSelected = selected.Contains(category);
            }

            filters.Add(filter);
        }

        return filters;
    }

    private string GetGatheringCategoryName(
        GatheringResourceCategory category)
    {
        return category switch
        {
            GatheringResourceCategory.Wood => Translations.Wood,
            GatheringResourceCategory.Fiber => Translations.Fiber,
            GatheringResourceCategory.Hide => Translations.Hide,
            GatheringResourceCategory.Ore => Translations.Ore,
            GatheringResourceCategory.Rock => Translations.Rock,
            GatheringResourceCategory.Fishing => Translations.Fishing,
            _ => category.ToString()
        };
    }

    private static SKColor GetGatheringColor(
        GatheringResourceCategory category)
    {
        return category switch
        {
            GatheringResourceCategory.Wood =>
                new SKColor(0xF3, 0x72, 0x2C),
            GatheringResourceCategory.Fiber =>
                new SKColor(0xF9, 0xC7, 0x4F),
            GatheringResourceCategory.Hide =>
                new SKColor(0x43, 0xAA, 0x8B),
            GatheringResourceCategory.Ore =>
                new SKColor(0xF9, 0x41, 0x44),
            GatheringResourceCategory.Rock =>
                new SKColor(0x81, 0x56, 0x8F),
            GatheringResourceCategory.Fishing =>
                new SKColor(0x27, 0x7D, 0xA1),
            _ => new SKColor(0, 0, 0, 0)
        };
    }

    internal string? ResolveGameFolder()
    {
        var requestedPath = _gameFolderOverride;
        if (string.IsNullOrWhiteSpace(requestedPath))
        {
            requestedPath = _mainGameFolderPath;
        }

        return _itemCatalogService.FindGameFolder(requestedPath);
    }

    internal bool IsValidGameFolder(string path)
    {
        return _itemCatalogService.IsValidGameFolder(path);
    }

    internal void SaveMainGameFolder(string path)
    {
        _mainGameFolderPath = Path.GetFullPath(path);
        SaveDashboardSettings();
    }

    internal void ClearMainGameFolder()
    {
        _mainGameFolderPath = string.Empty;
        SaveDashboardSettings();
    }

    internal void SelectStartupDataServer(AlbionServerLocation server)
    {
        ApplyStartupDataServer(server);
        _hasSelectedStartupUserDataServer = true;
        SaveDashboardSettings();
        RaiseAllSnapshotProperties();
    }

    internal bool IsSettingsGameFolderChanged =>
        !string.Equals(
            SettingsPanel.MainGameFolderPath,
            _mainGameFolderPath,
            StringComparison.Ordinal);

    internal DashboardSettings BuildStartupSettings()
    {
        return SettingsPanel.BuildSettings(_persistedSettings);
    }

    internal async Task<CaptureServiceActivationResult>
        EnsureSettingsCaptureModeAsync(
            DashboardSettings settings,
            CancellationToken cancellationToken)
    {
        if (settings.LinuxCaptureSetupMode
            == LinuxCaptureSetupMode.ManualHelper)
        {
            return new CaptureServiceActivationResult(
                CaptureServiceActivationStatus.Running,
                "Manual capture helper mode selected; the desktop will "
                + "wait for an external IPC helper.");
        }

        return await _captureServiceManager
            .EnsureStartedAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    internal bool ApplyStartupSettings(
        DashboardSettings settings,
        out bool cultureChanged)
    {
        ArgumentNullException.ThrowIfNull(settings);
        cultureChanged = !string.Equals(
            _persistedSettings.CurrentCultureIetfLanguageTag,
            settings.CurrentCultureIetfLanguageTag,
            StringComparison.OrdinalIgnoreCase);
        if (!_settingsStore.Save(settings))
        {
            return false;
        }

        _mainGameFolderPath = settings.MainGameFolderPath;
        _settingsCultureName =
            settings.CurrentCultureIetfLanguageTag;
        _captureSetupMode = NormalizeCaptureSetupMode(
            settings.LinuxCaptureSetupMode);
        _persistedSettings = settings;
        DebugConsole.FilterText = settings.DebugConsoleFilter ?? string.Empty;
        DebugConsole.Append("SAVE", "Settings saved.");
        if (_fixture is null && !HasItemPresentationFixture)
        {
            _autostartService.SetEnabled(
                settings.IsStartWithWindowsActive,
                startInTray: settings.IsStartInSystemTrayActive);
        }
        ApplyStartupDataServer(
            settings.StartupUserDataServerLocation);
        _hasSelectedStartupUserDataServer =
            settings.HasSelectedStartupUserDataServer;
        _ = UpdateTradeOptionsAsync(
            CreateTradeFeatureOptions(settings),
            _cancellationTokenSource.Token);
        _dungeonFeature.ApplyPersistedPresentationSettings(
            new DungeonPresentationSettings(
                settings.IsDungeonClosedSoundActive,
                settings.DungeonsGridSplitterPosition));
        DungeonsPanel.SyncTrackingActive(settings.IsDungeonTrackingActive);
        RaiseNavigationVisibilityProperties();
        RaiseAllSnapshotProperties();
        return true;
    }

    private bool SaveDungeonPresentationSettings(
        DungeonPresentationSettings settings)
    {
        var updated = _persistedSettings with
        {
            IsDungeonClosedSoundActive =
                settings.IsDungeonClosedSoundActive,
            DungeonsGridSplitterPosition =
                settings.GridSplitterPosition
        };
        if (!_settingsStore.Save(updated))
        {
            return false;
        }

        _persistedSettings = updated;
        return true;
    }

    private void SaveDungeonTrackingActive(bool isTrackingActive)
    {
        if (_persistedSettings.IsDungeonTrackingActive == isTrackingActive)
        {
            return;
        }

        var updated = _persistedSettings with
        {
            IsDungeonTrackingActive = isTrackingActive
        };
        if (_settingsStore.Save(updated))
        {
            _persistedSettings = updated;
        }
    }

    private bool SaveItemWindowPreferences(
        ItemWindowPreferences preferences)
    {
        var updated = _persistedSettings with
        {
            ItemWindowLocationFilters =
                preferences.LocationFilters.ToList(),
            ItemWindowMainQualitySelection =
                preferences.MainQualitySelection,
            ItemWindowHistoryQualitySelection =
                preferences.HistoryQualitySelection
        };
        if (!_settingsStore.Save(updated))
        {
            return false;
        }

        _persistedSettings = updated;
        return true;
    }

    private static ItemWindowPreferences CreateItemWindowPreferences(
        DashboardSettings settings) => new(
        settings.ItemWindowLocationFilters.ToArray(),
        settings.ItemWindowMainQualitySelection,
        settings.ItemWindowHistoryQualitySelection);

    private static int NormalizeItemWindowRefreshRate(
        DashboardSettings settings) =>
        settings.ItemWindowRefreshRateMilliseconds > 0
            ? settings.ItemWindowRefreshRateMilliseconds
            : 10_000;

    private Uri ResolveAlbionDataProjectBaseUri(
        AlbionServerLocation server)
    {
        var value = server switch
        {
            AlbionServerLocation.America =>
                _persistedSettings.AlbionDataProjectBaseUrlWest,
            AlbionServerLocation.Asia =>
                _persistedSettings.AlbionDataProjectBaseUrlEast,
            AlbionServerLocation.Europe =>
                _persistedSettings.AlbionDataProjectBaseUrlEurope,
            _ => throw new ArgumentOutOfRangeException(nameof(server))
        };
        if (Uri.TryCreate(value, UriKind.Absolute, out var result))
        {
            return result;
        }

        return new Uri(server switch
        {
            AlbionServerLocation.America =>
                "https://west.albion-online-data.com/api/v2/",
            AlbionServerLocation.Asia =>
                "https://east.albion-online-data.com/api/v2/",
            AlbionServerLocation.Europe =>
                "https://europe.albion-online-data.com/api/v2/",
            _ => throw new ArgumentOutOfRangeException(nameof(server))
        });
    }

    private void ApplyStartupDataServer(AlbionServerLocation server)
    {
        var previousActiveServer = ActiveDataServer;
        _serverContext.SelectStartupDataServer(server);
        if (string.IsNullOrWhiteSpace(_estimatedMarketValuesOverride))
        {
            LinuxDesktopPaths.TryMigrateEstimatedMarketValues(server);
        }

        if (ActiveDataServer != previousActiveServer
            || ActiveDataServer == server)
        {
            SwitchEstimatedMarketValueServer(
                ActiveDataServer,
                forceReload: true);
            SwitchDungeonHistoryServer(
                ActiveDataServer,
                forceReload: true);
            SwitchLootComparatorStateStore(
                ActiveDataServer,
                forceReload: true);
            _ = SwitchTradeRecordStoreAsync(
                ActiveDataServer,
                _cancellationTokenSource.Token);
            _ = SwitchItemWindowServerAsync(
                ActiveDataServer,
                _cancellationTokenSource.Token);
            _ = SwitchDamageMeterSnapshotStoreAsync(
                ResolveDamageMeterSnapshotsPath(ActiveDataServer),
                _cancellationTokenSource.Token);
        }
    }

    private async Task SwitchDamageMeterSnapshotStoreAsync(
        string snapshotPath,
        CancellationToken cancellationToken)
    {
        try
        {
            await _damageMeterFeature
                .SwitchSnapshotStoreAsync(
                    snapshotPath,
                    cancellationToken)
                .ConfigureAwait(false);
            if (_fixture is null && AlbionServerDetectionStateMachine.IsKnown(ActiveDataServer))
            {
                await DamageMeterPanel.InitializeV10SnapshotHostAsync(
                        LinuxDesktopPaths.GetDamageMeterSnapshotsDirectory(ActiveDataServer),
                        legacyFilePath: null,
                        cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
            }
            await Dispatcher.UIThread.InvokeAsync(
                DamageMeterPanel.Refresh);
        }
        catch (OperationCanceledException) when (
            cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(
                $"Damage Meter snapshot store switch failed: {ex}");
        }
    }

    private async Task SwitchItemWindowServerAsync(
        AlbionServerLocation server,
        CancellationToken cancellationToken)
    {
        try
        {
            await _itemWindowFeature.SwitchServerAsync(
                    server,
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            if (_fixture is null && AlbionServerDetectionStateMachine.IsKnown(server))
            {
                ItemSearchPanel.SwitchAlertStore(
                    LinuxDesktopPaths.GetActiveAlertsPath(server));
                await ItemSearchPanel.LoadAlertsAsync(cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (
            cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(
                $"Item Window server switch failed: {ex}");
        }
    }

    private string ResolveDamageMeterSnapshotsPath(
        AlbionServerLocation server)
    {
        return !string.IsNullOrWhiteSpace(_damageMeterSnapshotsOverride)
            ? Path.GetFullPath(_damageMeterSnapshotsOverride)
            : LinuxDesktopPaths.GetDamageMeterSnapshotsPath(server);
    }

    private async Task SwitchTradeRecordStoreAsync(
        AlbionServerLocation server,
        CancellationToken cancellationToken)
    {
        try
        {
            await _tradeFeature.SwitchServerAsync(
                    server,
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            await Dispatcher.UIThread.InvokeAsync(TradePanel.Refresh);
        }
        catch (OperationCanceledException) when (
            cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(
                $"Trade record store switch failed: {ex}");
        }
    }

    private async Task UpdateTradeOptionsAsync(
        TradeFeatureOptions options,
        CancellationToken cancellationToken)
    {
        try
        {
            await _tradeFeature.UpdateOptionsAsync(
                    options,
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            await Dispatcher.UIThread.InvokeAsync(TradePanel.Refresh);
        }
        catch (OperationCanceledException) when (
            cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(
                $"Trade settings update failed: {ex}");
        }
    }

    internal static int ResolveInitialTabIndex(
        string? settingsFixture,
        bool hasItemPresentationFixture,
        string? selectedTab)
    {
        if (!string.IsNullOrWhiteSpace(settingsFixture)
            || string.Equals(
                selectedTab,
                "settings",
                StringComparison.OrdinalIgnoreCase))
        {
            return 15;
        }

        if (hasItemPresentationFixture
            || string.Equals(
                selectedTab,
                "item-search",
                StringComparison.OrdinalIgnoreCase))
        {
            return 1;
        }

        return selectedTab?.Trim().ToLowerInvariant() switch
        {
            "logging" => 2,
            "dungeons" => 3,
            "damage-meter" => 4,
            "trade-monitoring" => 5,
            "gathering" => 6,
            "crafting" => 7,
            "party" => 8,
            "guild" => 9,
            "storage-history" => 10,
            "map-history" => 11,
            "player-information" => 12,
            "donations" => 13,
            "thanks" => 14,
            _ => 0
        };
    }

    private string? ResolveGuildStorePath(AlbionServerLocation server)
    {
        if (!string.IsNullOrWhiteSpace(_guildStorePathOverride))
        {
            return Path.GetFullPath(_guildStorePathOverride);
        }

        return _fixture is null && AlbionServerDetectionStateMachine.IsKnown(server)
            ? LinuxDesktopPaths.GetGuildPath(server)
            : null;
    }

    private async Task SwitchGuildStoreAsync(
        AlbionServerLocation server,
        CancellationToken cancellationToken)
    {
        try
        {
            await GuildPanel.SaveToStoreAsync(cancellationToken);
            GuildPanel.SwitchStore(ResolveGuildStorePath(server));
            await GuildPanel.LoadFromStoreAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private string? ResolveMapHistoryStorePath(AlbionServerLocation server)
    {
        if (!string.IsNullOrWhiteSpace(_mapHistoryStorePathOverride))
        {
            return Path.GetFullPath(_mapHistoryStorePathOverride);
        }

        return _fixture is null && AlbionServerDetectionStateMachine.IsKnown(server)
            ? LinuxDesktopPaths.GetMapHistoryPath(server)
            : null;
    }

    private StatisticsAnalysisTool.ApplicationCore.MapHistory.CurrentWorldClusterMetadata?
        ResolveMapHistoryWorldCluster(string index)
    {
        if (!_worldCatalog.TryGet(index, out var entry) || entry is null)
        {
            return null;
        }

        return new StatisticsAnalysisTool.ApplicationCore.MapHistory.CurrentWorldClusterMetadata(
            UniqueName: entry.DisplayName,
            UniqueNameOrDefault: string.IsNullOrWhiteSpace(entry.DisplayName)
                ? entry.Index
                : entry.DisplayName,
            WorldJsonType: entry.Type,
            File: entry.File);
    }

    private async Task SwitchMapHistoryStoreAsync(
        AlbionServerLocation server,
        CancellationToken cancellationToken)
    {
        try
        {
            await MapHistoryPanel.SaveToStoreAsync(cancellationToken);
            MapHistoryPanel.SwitchStore(ResolveMapHistoryStorePath(server));
            await MapHistoryPanel.LoadFromStoreAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private string? ResolveStorageHistoryStorePath(AlbionServerLocation server)
    {
        if (!string.IsNullOrWhiteSpace(_storageHistoryStorePathOverride))
        {
            return Path.GetFullPath(_storageHistoryStorePathOverride);
        }

        return _fixture is null && AlbionServerDetectionStateMachine.IsKnown(server)
            ? LinuxDesktopPaths.GetStorageHistoryPath(server)
            : null;
    }

    private StatisticsAnalysisTool.ApplicationCore.StorageHistory.CurrentStorageZoneMetadata?
        ResolveStorageZoneMetadata(TrackingZoneIdentity? zone)
    {
        if (zone is null)
        {
            return null;
        }

        var clusterName = _worldCatalog.ResolveDisplayName(
            zone.MapIndex,
            zone.SourceClusterIndex,
            Translations.Translate);
        var mapType = zone.WorldMapDataType.Contains("HIDEOUT", StringComparison.OrdinalIgnoreCase)
            ? StatisticsAnalysisTool.ApplicationCore.Dungeons.CurrentDungeonMapType.Hideout
            : zone.WorldMapDataType.Contains("ISLAND", StringComparison.OrdinalIgnoreCase)
                ? StatisticsAnalysisTool.ApplicationCore.Dungeons.CurrentDungeonMapType.Island
                : StatisticsAnalysisTool.ApplicationCore.Dungeons.CurrentDungeonMapType.Unknown;
        return new StatisticsAnalysisTool.ApplicationCore.StorageHistory.CurrentStorageZoneMetadata(
            clusterName,
            zone.SourceClusterIndex,
            mapType);
    }

    private StatisticsAnalysisTool.ApplicationCore.StorageHistory.CurrentVaultItemMetadata?
        ResolveStorageItemMetadata(int itemIndex)
    {
        if (!_itemCatalog.TryGet(itemIndex, out var entry) || entry is null)
        {
            return null;
        }

        var weight = double.TryParse(
            entry.ItemWindowInformation?.Weight,
            NumberStyles.Float,
            CultureInfo.InvariantCulture,
            out var parsedWeight)
            ? parsedWeight
            : 0d;
        var estimatedValue = AlbionServerDetectionStateMachine.IsKnown(ActiveDataServer)
            ? _estimatedMarketValueService.GetNearestToAverageInternal(itemIndex, _itemCatalog) / 10_000d
            : 0d;

        return new StatisticsAnalysisTool.ApplicationCore.StorageHistory.CurrentVaultItemMetadata(
            LocalizedName: entry.GetLocalizedName(Translations.CultureName),
            Tier: entry.Tier,
            Level: entry.EnchantmentLevel,
            ItemValue: 0d,
            FullDurability: entry.ItemWindowInformation?.Durability ?? 0d,
            Weight: weight,
            EstimatedMarketValue: estimatedValue);
    }

    private async Task SwitchStorageHistoryStoreAsync(
        AlbionServerLocation server,
        CancellationToken cancellationToken)
    {
        try
        {
            await StorageHistoryPanel.SaveToStoreAsync(cancellationToken);
            StorageHistoryPanel.SwitchStore(ResolveStorageHistoryStorePath(server));
            await StorageHistoryPanel.LoadFromStoreAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private StatisticsAnalysisTool.ApplicationCore.Party.CurrentPartyItemSlot?
        ResolvePartyItemSlot(int itemIndex)
    {
        if (!_itemCatalog.TryGet(itemIndex, out var entry) || entry is null)
        {
            return null;
        }

        var isWeapon = string.Equals(entry.SlotType, "mainhand", StringComparison.OrdinalIgnoreCase);
        var isTwoHanded = isWeapon && entry.UniqueName.Contains("_2H_", StringComparison.OrdinalIgnoreCase);
        return new StatisticsAnalysisTool.ApplicationCore.Party.CurrentPartyItemSlot(
            ItemIndex: entry.Index,
            UniqueName: entry.UniqueName,
            Tier: entry.Tier,
            Level: entry.EnchantmentLevel,
            IsWeapon: isWeapon,
            IsTwoHanded: isTwoHanded);
    }

    private string ResolvePartySpellName(int spellIndex)
    {
        var spell = _spellCatalog.GetByIndexOrDefault(spellIndex);
        return spell is not null && !string.IsNullOrWhiteSpace(spell.UniqueName)
            ? spell.UniqueName
            : $"Spell #{spellIndex}";
    }

    private string? ResolveCraftingStorePath(AlbionServerLocation server)
    {
        if (!string.IsNullOrWhiteSpace(_craftingStorePathOverride))
        {
            return Path.GetFullPath(_craftingStorePathOverride);
        }

        return _fixture is null && AlbionServerDetectionStateMachine.IsKnown(server)
            ? LinuxDesktopPaths.GetCraftingsPath(server)
            : null;
    }

    private string? ResolveBlackMarketStorePath(AlbionServerLocation server)
    {
        if (!string.IsNullOrWhiteSpace(_blackMarketStorePathOverride))
        {
            return Path.GetFullPath(_blackMarketStorePathOverride);
        }

        return _fixture is null && AlbionServerDetectionStateMachine.IsKnown(server)
            ? LinuxDesktopPaths.GetBlackMarketHistoryPath(server)
            : null;
    }

    private string? ResolveLossExplorerStorePath(AlbionServerLocation server)
    {
        return _fixture is null && AlbionServerDetectionStateMachine.IsKnown(server)
            ? LinuxDesktopPaths.GetLossExplorerPath(server)
            : null;
    }

    private async Task SwitchCraftingStoresAsync(
        AlbionServerLocation server,
        CancellationToken cancellationToken)
    {
        try
        {
            await CraftingPanel.SaveToStoreAsync(cancellationToken).ConfigureAwait(false);
            var craftingPath = ResolveCraftingStorePath(server);
            var bmPath = ResolveBlackMarketStorePath(server);
            var lossPath = ResolveLossExplorerStorePath(server);
            if (Avalonia.Application.Current is null || Dispatcher.UIThread.CheckAccess())
            {
                CraftingPanel.SwitchStores(craftingPath, bmPath, server, lossPath);
            }
            else
            {
                await Dispatcher.UIThread.InvokeAsync(() =>
                    CraftingPanel.SwitchStores(craftingPath, bmPath, server, lossPath));
            }
            await CraftingPanel.LoadFromStoreAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private async Task<IReadOnlyList<ItemWindowMarketPrice>> FetchCraftingMarketPricesAsync(
        string itemUniqueName,
        IReadOnlyList<string> locations,
        CancellationToken cancellationToken)
    {
        var baseUri = ResolveAlbionDataProjectBaseUri(ActiveDataServer);
        using var source = new AlbionDataItemWindowSource(baseUri, httpClient: _httpClient);
        var result = await source.GetApiPricesAsync(itemUniqueName, locations, cancellationToken)
            .ConfigureAwait(false);
        return result.Status == ItemWindowSourceStatus.Success && result.Value is not null
            ? result.Value
            : [];
    }

    private async Task<IReadOnlyList<ItemWindowMarketHistory>> FetchItemDetailsHistoryAsync(
        string itemUniqueName,
        IReadOnlyList<string> locations,
        ItemWindowQuality quality,
        DateTime startDateUtc,
        CancellationToken cancellationToken)
    {
        var baseUri = ResolveAlbionDataProjectBaseUri(ActiveDataServer);
        using var source = new AlbionDataItemWindowSource(baseUri, httpClient: _httpClient);
        var request = new ItemWindowHistoryRequest(
            itemUniqueName,
            [],
            locations,
            startDateUtc,
            quality,
            TimeScaleHours: 24);
        var result = await source.GetHistoryAsync(request, cancellationToken)
            .ConfigureAwait(false);
        return result.Status == ItemWindowSourceStatus.Success && result.Value is not null
            ? result.Value
            : [];
    }

    public Task<bool> LoadDonationsAsync(
        CancellationToken cancellationToken = default)
    {
        return DonationsPanel.LoadFromFeedAsync(
            _httpClient,
            cancellationToken: cancellationToken);
    }

    private void RaiseNavigationVisibilityProperties()
    {
        OnPropertyChanged(nameof(IsDashboardTabVisible));
        OnPropertyChanged(nameof(IsItemSearchTabVisible));
        OnPropertyChanged(nameof(IsLoggingTabVisible));
        OnPropertyChanged(nameof(IsGuildTabVisible));
        OnPropertyChanged(nameof(IsDungeonsTabVisible));
        OnPropertyChanged(nameof(IsDamageMeterTabVisible));
        OnPropertyChanged(nameof(IsTradeMonitoringTabVisible));
        OnPropertyChanged(nameof(IsGatheringTabVisible));
        OnPropertyChanged(nameof(IsCraftingTabVisible));
        OnPropertyChanged(nameof(IsPartyTabVisible));
        OnPropertyChanged(nameof(IsStorageHistoryTabVisible));
        OnPropertyChanged(nameof(IsMapHistoryTabVisible));
        OnPropertyChanged(nameof(IsPlayerInformationTabVisible));
    }

    private string? _resolvedGameFolder;
    private bool _itemsMetadataLoaded;
    private Task? _itemsMetadataLoadTask;
    private bool _dashboardMobCatalogLoaded;
    private Task? _dashboardMobCatalogLoadTask;
    private bool _craftingCatalogApplied;
    private bool _itemSearchCatalogApplied;
    private ItemsMetadataCatalog? _loadedItemsMetadata;

    internal Task EnsureDashboardMobCatalogLoadedAsync(CancellationToken cancellationToken)
    {
        if (_dashboardMobCatalogLoaded || IsFixtureMode)
        {
            return Task.CompletedTask;
        }

        return _dashboardMobCatalogLoadTask ??= LoadDashboardMobCatalogCoreAsync(cancellationToken);
    }

    private bool _lossExplorerActivated;

    private void UpdateDashboardHostTabActive()
    {
        DashboardPanel.IsHostTabActive = _activeMainTabIndex == 0 || _isStatsDropDownOpen || IsFixtureMode;
    }

    internal void OnMainTabActivated(int index)
    {
        _activeMainTabIndex = index;
        UpdateDashboardHostTabActive();
        DungeonsPanel.IsHostVisible = index == 3 || IsFixtureMode;
        DamageMeterPanel.IsHostVisible = index == 4 || _isDamageMeterWindowOpen || IsFixtureMode;
        TradePanel.IsHostVisible = index == 5 || IsFixtureMode;
        GatheringPanel.IsHostVisible = index == 6 || IsFixtureMode;
        PartyPanel.IsHostVisible = index == 8 || IsFixtureMode;
        GuildPanel.IsHostVisible = index == 9 || IsFixtureMode;
        StorageHistoryPanel.IsHostVisible = index == 10 || IsFixtureMode;
        MapHistoryPanel.IsHostVisible = index == 11 || IsFixtureMode;
        if (index == 0 && DashboardPanel.SelectedTabIndex == 4)
        {
            _ = EnsureDashboardMobCatalogLoadedAsync(_cancellationTokenSource.Token);
        }
        else if (index == 1)
        {
            EnsureItemSearchCatalogApplied();
            _ = EnsureItemsMetadataLoadedAsync(_cancellationTokenSource.Token);
        }
        else if (index == 2 && _loggingRefreshPending)
        {
            _loggingRefreshPending = false;
            LoggingPanel.Refresh();
        }
        else if (index == 3 && _dungeonsRefreshPending)
        {
            _dungeonsRefreshPending = false;
            DungeonsPanel.Refresh();
        }
        else if (index == 7)
        {
            _lossExplorerActivated = true;
            EnsureCraftingCatalogApplied();
            _ = EnsureItemsMetadataLoadedAsync(_cancellationTokenSource.Token);
        }
    }

    internal void SetExtendedDashboardWindowOpen(bool isOpen)
    {
        _isExtendedDashboardWindowOpen = isOpen;
        if (isOpen)
        {
            RefreshHistoryChart(force: true);
        }
        else if (!IsFixtureMode)
        {
            DashboardHistorySeries = [];
            DashboardHistoryXAxes = [new Axis()];
        }
    }

    internal void SetDamageMeterWindowOpen(bool isOpen)
    {
        _isDamageMeterWindowOpen = isOpen;
        DamageMeterPanel.IsHostVisible = _activeMainTabIndex == 4 || _isDamageMeterWindowOpen || IsFixtureMode;
    }

    internal void OnMainTabDeactivated(int index)
    {
        if (index == 0)
        {
            UpdateDashboardHostTabActive();
        }
        else if (index == 3)
        {
            DungeonsPanel.IsHostVisible = IsFixtureMode;
        }
        else if (index == 4)
        {
            DamageMeterPanel.IsHostVisible = _isDamageMeterWindowOpen || IsFixtureMode;
        }
        else if (index == 5)
        {
            TradePanel.IsHostVisible = IsFixtureMode;
        }
        else if (index == 6)
        {
            GatheringPanel.IsHostVisible = IsFixtureMode;
        }
        else if (index == 8)
        {
            PartyPanel.IsHostVisible = IsFixtureMode;
        }
        else if (index == 9)
        {
            GuildPanel.IsHostVisible = IsFixtureMode;
        }
        else if (index == 10)
        {
            StorageHistoryPanel.IsHostVisible = IsFixtureMode;
        }
        else if (index == 11)
        {
            MapHistoryPanel.IsHostVisible = IsFixtureMode;
        }

        if (IsFixtureMode)
        {
            return;
        }

        if (index == 0 && _dashboardMobCatalogLoaded)
        {
            ReleaseDashboardMobCatalogForMemory();
            _pendingHeavyMemoryCompaction = true;
        }
        else if (index == 1 && _itemSearchCatalogApplied)
        {
            _itemSearchCatalogApplied = false;
            ItemSearchPanel.ReleaseCatalogForMemory();
            ReleaseItemsMetadataIfUnused();
            _itemImageService.TrimInMemoryCache(maxRetained: 24);
            _pendingHeavyMemoryCompaction = true;
        }
        else if (index == 7 && _craftingCatalogApplied)
        {
            _craftingCatalogApplied = false;
            CraftingPanel.ReleaseCatalogForMemory();
            ReleaseItemsMetadataIfUnused();
            _itemImageService.TrimInMemoryCache(maxRetained: 24);
            _pendingHeavyMemoryCompaction = true;
        }
        else
        {
            _itemImageService.TrimInMemoryCache(maxRetained: 48);
        }
    }

    private void ReleaseDashboardMobCatalogForMemory()
    {
        _dashboardMobCatalogLoaded = false;
        _dashboardMobCatalogLoadTask = null;
        DashboardPanel.ReleaseMobsCatalogForMemory();
    }

    private void ReleaseItemsMetadataIfUnused()
    {
        if (_itemSearchCatalogApplied || _craftingCatalogApplied)
        {
            return;
        }

        _loadedItemsMetadata = null;
        _itemsMetadataLoaded = false;
        _itemsMetadataLoadTask = null;
    }

    private void OnDashboardPanelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!string.Equals(e.PropertyName, nameof(DashboardPanelViewModel.SelectedTabIndex), StringComparison.Ordinal))
        {
            return;
        }

        if (DashboardPanel.SelectedTabIndex == 4)
        {
            _ = EnsureDashboardMobCatalogLoadedAsync(_cancellationTokenSource.Token);
        }
        else if (!IsFixtureMode && _dashboardMobCatalogLoaded)
        {
            ReleaseDashboardMobCatalogForMemory();
            ScheduleMemoryTrim();
        }
    }

    private async Task LoadDashboardMobCatalogCoreAsync(CancellationToken cancellationToken)
    {
        try
        {
            var catalog = await Task.Run(
                    () => _combatMetadataService.LoadCachedDashboardMobCatalogAsync(
                        _mobCatalogOverride,
                        cancellationToken),
                    cancellationToken)
                .ConfigureAwait(false);
            if (catalog is null || !catalog.HasDashboardMetadata)
            {
                _dashboardMobCatalogLoadTask = null;
                return;
            }

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (_activeMainTabIndex != 0 || DashboardPanel.SelectedTabIndex != 4)
                {
                    _dashboardMobCatalogLoadTask = null;
                    return;
                }

                _dashboardMobCatalogLoaded = true;
                var dashboardWorldCatalog = new DashboardWorldCatalog(
                    _worldCatalog.Entries.Select(e => new DashboardWorldEntry(
                        e.Index,
                        string.IsNullOrEmpty(e.DisplayName) ? null : e.DisplayName,
                        string.IsNullOrEmpty(e.Type) ? null : e.Type)));
                DashboardPanel.SetCatalogs(
                    _itemCatalog,
                    _worldCatalog,
                    catalog,
                    dashboardWorldCatalog,
                    runtimeMobCatalog: _mobCatalog,
                    resolveUnitPrice: ResolveDashboardItemUnitPrice);
            });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _dashboardMobCatalogLoadTask = null;
        }
        catch
        {
            _dashboardMobCatalogLoadTask = null;
        }
    }

    internal void EnsureCraftingCatalogApplied()
    {
        if (_craftingCatalogApplied || IsFixtureMode || _itemCatalog.Count == 0)
        {
            return;
        }

        _craftingCatalogApplied = true;
        CraftingPanel.SetGameData(
            _itemCatalog,
            _worldCatalog,
            _craftingModifierCatalog,
            _hideoutPowerLevelCatalog,
            _loadedItemsMetadata?.CraftingMetadata);
    }

    internal void EnsureItemSearchCatalogApplied()
    {
        if (_itemSearchCatalogApplied || IsFixtureMode || _itemCatalog.Count == 0)
        {
            return;
        }

        _itemSearchCatalogApplied = true;
        var initialStates = _itemSearchUserStateService.CreateItemStates(
            _itemCatalog,
            _estimatedMarketValueService);
        ItemSearchPanel.SetCatalog(_itemCatalog, initialStates);
        ItemSearchPanel.SetSpellCatalog(_spellCatalog);
        if (_loadedItemsMetadata is { ItemDetailsMetadata.Count: > 0 } detailsCatalog)
        {
            ItemSearchPanel.RegisterDetailsMetadata(detailsCatalog.ItemDetailsMetadata);
        }
    }

    internal Task EnsureItemsMetadataLoadedAsync(CancellationToken cancellationToken)
    {
        if (_itemsMetadataLoaded || IsFixtureMode)
        {
            return Task.CompletedTask;
        }

        return _itemsMetadataLoadTask ??= LoadItemsMetadataCoreAsync(cancellationToken);
    }

    private async Task LoadItemsMetadataCoreAsync(CancellationToken cancellationToken)
    {
        try
        {
            var itemsMetadataResult = await Task.Run(
                    () => _itemsMetadataService.PrepareAsync(
                        _itemsMetadataCatalogOverride,
                        _resolvedGameFolder ?? _mainGameFolderPath,
                        progress: null,
                        cancellationToken),
                    cancellationToken)
                .ConfigureAwait(false);
            var catalog = itemsMetadataResult.Catalog;
            if (catalog is null || catalog.Count == 0)
            {
                _itemsMetadataLoadTask = null;
                return;
            }

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (!_craftingCatalogApplied && !_itemSearchCatalogApplied)
                {
                    _itemsMetadataLoadTask = null;
                    return;
                }

                _loadedItemsMetadata = catalog;
                _itemsMetadataLoaded = true;
                if (_craftingCatalogApplied)
                {
                    CraftingPanel.SetCraftingMetadata(catalog.CraftingMetadata);
                }

                if (_itemSearchCatalogApplied && catalog.ItemDetailsMetadata.Count > 0)
                {
                    ItemSearchPanel.RegisterDetailsMetadata(catalog.ItemDetailsMetadata);
                }
            });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _itemsMetadataLoadTask = null;
        }
        catch
        {
            _itemsMetadataLoadTask = null;
        }
    }

    internal async Task<LinuxGameDataResult> PrepareGameDataAsync(
        string? gameFolder,
        IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        try
        {
            var itemProgress = new ScaledProgress(
                progress,
                0,
                45);
            var itemResult = await _itemCatalogService.PrepareAsync(
                    _catalogOverride,
                    gameFolder,
                    itemProgress,
                    cancellationToken,
                    preferredCulture: Translations.CultureName)
                .ConfigureAwait(false);
            if (itemResult.State is LinuxItemCatalogState.Missing
                or LinuxItemCatalogState.Faulted)
            {
                return new LinuxGameDataResult(
                    itemResult.Catalog,
                    WorldCatalog.Empty,
                    MobCatalog.Empty,
                    SpellCatalog.Empty,
                    MistsCatalog.Empty,
                    CraftingModifierCatalog.Empty,
                    HideoutPowerLevelCatalog.Empty,
                    itemResult.State == LinuxItemCatalogState.Missing
                        ? LinuxGameDataState.Missing
                        : LinuxGameDataState.Faulted,
                    itemResult.Message,
                    itemResult.GameFolder);
            }

            var effectiveGameFolder = itemResult.GameFolder ?? gameFolder;
            var worldTask = _worldCatalogService.PrepareAsync(
                    _worldCatalogOverride,
                    effectiveGameFolder,
                    new ScaledProgress(progress, 45, 18),
                    cancellationToken);
            var combatTask = _combatMetadataService.PrepareAsync(
                    _mobCatalogOverride,
                    _spellCatalogOverride,
                    effectiveGameFolder,
                    new ScaledProgress(progress, 63, 17),
                    cancellationToken,
                    loadDashboardMobCatalog: false);
            var mistsTask = _mistsCatalogService.PrepareAsync(
                    _mistsCatalogOverride,
                    effectiveGameFolder,
                    new ScaledProgress(progress, 80, 10),
                    cancellationToken);
            var craftingTask = _craftingMetadataService.PrepareAsync(
                    _craftingModifiersCatalogOverride,
                    _hideoutPowerLevelsCatalogOverride,
                    effectiveGameFolder,
                    new ScaledProgress(progress, 88, 6),
                    cancellationToken);

            await Task.WhenAll(worldTask, combatTask, mistsTask, craftingTask).ConfigureAwait(false);
            var worldResult = await worldTask.ConfigureAwait(false);
            if (worldResult.State is LinuxWorldCatalogState.Missing
                or LinuxWorldCatalogState.Faulted)
            {
                return new LinuxGameDataResult(
                    itemResult.Catalog,
                    worldResult.Catalog,
                    MobCatalog.Empty,
                    SpellCatalog.Empty,
                    MistsCatalog.Empty,
                    CraftingModifierCatalog.Empty,
                    HideoutPowerLevelCatalog.Empty,
                    worldResult.State == LinuxWorldCatalogState.Missing
                        ? LinuxGameDataState.Missing
                        : LinuxGameDataState.Faulted,
                    $"{itemResult.Message} {worldResult.Message}",
                    itemResult.GameFolder ?? worldResult.GameFolder);
            }

            var combatResult = await combatTask.ConfigureAwait(false);
            var mistsResult = await mistsTask.ConfigureAwait(false);
            var craftingResult = await craftingTask.ConfigureAwait(false);
            var resolvedGameFolder =
                itemResult.GameFolder
                ?? worldResult.GameFolder
                ?? combatResult.GameFolder
                ?? mistsResult.GameFolder
                ?? craftingResult.GameFolder;
            _resolvedGameFolder = resolvedGameFolder;

            var eagerLoadItemsMetadata =
                !string.IsNullOrWhiteSpace(_itemsMetadataCatalogOverride)
                || InitialTabIndex is 1 or 7;
            LinuxItemsMetadataResult? itemsMetadataResult = null;
            if (eagerLoadItemsMetadata)
            {
                itemsMetadataResult =
                    await _itemsMetadataService.PrepareAsync(
                            _itemsMetadataCatalogOverride,
                            resolvedGameFolder ?? gameFolder,
                            new ScaledProgress(progress, 94, 6),
                            cancellationToken)
                        .ConfigureAwait(false);
                _itemsMetadataLoaded = itemsMetadataResult.Catalog is { Count: > 0 };
            }
            else
            {
                progress?.Report(100);
            }

            var state = CombineGameDataState(
                itemResult.State,
                worldResult.State,
                combatResult.State,
                mistsResult.State,
                craftingResult.State);
            var result = new LinuxGameDataResult(
                itemResult.Catalog,
                worldResult.Catalog,
                combatResult.MobCatalog,
                combatResult.SpellCatalog,
                mistsResult.Catalog,
                craftingResult.CraftingModifiers,
                craftingResult.HideoutPowerLevels,
                state,
                $"{itemResult.Message} {worldResult.Message} "
                + $"{combatResult.Message} {mistsResult.Message} "
                + $"{craftingResult.Message}"
                + (itemsMetadataResult is not null ? $" {itemsMetadataResult.Message}" : string.Empty),
                resolvedGameFolder ?? itemsMetadataResult?.GameFolder,
                itemsMetadataResult?.Catalog,
                combatResult.DashboardMobCatalog);
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                _itemCatalog = result.ItemCatalog;
                _worldCatalog = result.WorldCatalog;
                _mobCatalog = result.MobCatalog;
                _dungeonFeature.SetItemCatalog(_itemCatalog);
                _dungeonFeature.SetWorldCatalog(_worldCatalog);
                _dungeonSnapshot =
                    _dungeonFeature.SetMobCatalog(_mobCatalog).Session;
                _spellCatalog = result.SpellCatalog;
                _mistsCatalog = result.MistsCatalog;
                _dungeonSnapshot =
                    _dungeonFeature.SetMistsCatalog(_mistsCatalog).Session;
                _loggingFeature.SetMetadata(
                    _itemCatalog,
                    _worldCatalog,
                    Translations.CultureName);
                DungeonsPanel.SetV10Catalogs(_mobCatalog, _mistsCatalog);
                DungeonsPanel.Refresh();
                _craftingModifierCatalog = result.CraftingModifierCatalog;
                _hideoutPowerLevelCatalog = result.HideoutPowerLevelCatalog;
                _loadedItemsMetadata = result.ItemsMetadataCatalog;
                _craftingCatalogApplied = false;
                _itemSearchCatalogApplied = false;
                CraftingPanel.SetBlackMarketCaptureCatalog(_itemCatalog);
                if (InitialTabIndex == 7)
                {
                    EnsureCraftingCatalogApplied();
                }

                var dashboardWorldCatalog = new DashboardWorldCatalog(
                    _worldCatalog.Entries.Select(e => new DashboardWorldEntry(
                        e.Index,
                        string.IsNullOrEmpty(e.DisplayName) ? null : e.DisplayName,
                        string.IsNullOrEmpty(e.Type) ? null : e.Type)));
                DashboardPanel.SetCatalogs(
                    _itemCatalog,
                    _worldCatalog,
                    result.DashboardMobCatalog,
                    dashboardWorldCatalog,
                    runtimeMobCatalog: _mobCatalog,
                    resolveUnitPrice: ResolveDashboardItemUnitPrice);
                if (result.DashboardMobCatalog is { HasDashboardMetadata: true })
                {
                    _dashboardMobCatalogLoaded = true;
                }
                GatheringPanel.SetCatalogs(_itemCatalog, _worldCatalog);
                _gameDataStatus = result.Message;
                if (_snapshot is not null)
                {
                    _snapshot = JoinZoneSnapshotResolver.Resolve(_snapshot, _worldCatalog);
                    _estimatedMarketValueService.Apply(
                        _snapshot,
                        _itemCatalog);
                }

                LoggingPanel.Refresh();
                RefreshGatheringRows();
                OnPropertyChanged(nameof(CurrentMapName));
            });
            await _tradeFeature.SetProjectionMetadataAsync(
                    result.ItemCatalog,
                    result.WorldCatalog,
                    Translations.CultureName,
                    Translations.Translate,
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            await Dispatcher.UIThread.InvokeAsync(TradePanel.Refresh);
            await _itemWindowFeature.SetCatalogAsync(
                    result.ItemCatalog,
                    Translations.CultureName,
                    cancellationToken)
                .ConfigureAwait(false);
            await Dispatcher.UIThread.InvokeAsync(
                () =>
                {
                    if (InitialTabIndex == 1 || HasItemPresentationFixture)
                    {
                        EnsureItemSearchCatalogApplied();
                    }
                });
            await _damageMeterFeature.SetMetadataAsync(
                    result.MobCatalog,
                    result.SpellCatalog,
                    result.ItemCatalog,
                    Translations.Translate,
                    cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            await Dispatcher.UIThread.InvokeAsync(
                DamageMeterPanel.Refresh);
            LinuxNativeMemory.CompactManagedAndTrimNative();

            return result;
        }
        catch (OperationCanceledException) when (
            cancellationToken.IsCancellationRequested)
        {
            throw;
        }
    }

    internal static LinuxGameDataState CombineGameDataState(
        LinuxItemCatalogState itemState,
        LinuxWorldCatalogState worldState,
        LinuxCombatMetadataState combatState,
        LinuxMistsCatalogState mistsState,
        LinuxCraftingMetadataState craftingState =
            LinuxCraftingMetadataState.Current)
    {
        if (worldState == LinuxWorldCatalogState.Faulted
            || combatState == LinuxCombatMetadataState.Faulted
            || mistsState == LinuxMistsCatalogState.Faulted
            || craftingState == LinuxCraftingMetadataState.Faulted)
        {
            return LinuxGameDataState.Faulted;
        }

        if (worldState == LinuxWorldCatalogState.Missing
            || combatState == LinuxCombatMetadataState.Missing
            || mistsState == LinuxMistsCatalogState.Missing
            || craftingState == LinuxCraftingMetadataState.Missing)
        {
            return LinuxGameDataState.Missing;
        }

        if (itemState == LinuxItemCatalogState.Refreshed
            || worldState == LinuxWorldCatalogState.Refreshed
            || combatState == LinuxCombatMetadataState.Refreshed
            || mistsState == LinuxMistsCatalogState.Refreshed
            || craftingState == LinuxCraftingMetadataState.Refreshed)
        {
            return LinuxGameDataState.Refreshed;
        }

        if (itemState == LinuxItemCatalogState.Cached
            || worldState == LinuxWorldCatalogState.Cached
            || combatState == LinuxCombatMetadataState.Cached
            || mistsState == LinuxMistsCatalogState.Cached
            || craftingState == LinuxCraftingMetadataState.Cached)
        {
            return LinuxGameDataState.Cached;
        }

        return LinuxGameDataState.Current;
    }

    private void RaiseGatheringCommandState()
    {
        _deleteSelectedGatheringCommand.RaiseCanExecuteChanged();
        _selectAllGatheringCommand.RaiseCanExecuteChanged();
    }

    private void DeleteSelectedGathering()
    {
        var selectedIds = GatheringRows
            .Where(x => x.IsSelected)
            .SelectMany(x => x.Entry.RecordIds)
            .ToArray();
        if (!_gatheringService.Delete(selectedIds, _snapshot?.CurrentPlayer))
        {
            return;
        }

        _gatheringSnapshot =
            _gatheringService.CreateSnapshot(_snapshot?.CurrentPlayer);
        RefreshGatheringRows();
    }

    private void SelectAllGathering()
    {
        var select = GatheringRows.Any(x => !x.IsSelected);
        foreach (var row in GatheringRows)
        {
            row.IsSelected = select;
        }
    }

    private bool IsInGatheringTimeRange(
        DateTimeOffset gatheredAt,
        GatheringTimeRange range)
    {
        var timestamp = gatheredAt.UtcDateTime;
        var now = _fixture?.Now.UtcDateTime ?? DateTime.UtcNow;
        var today = now.Date;
        var currentMinute = new DateTime(
            now.Year,
            now.Month,
            now.Day,
            now.Hour,
            now.Minute,
            0,
            DateTimeKind.Utc);
        var startOfWeek = today.AddDays(
            -((7 + (today.DayOfWeek - DayOfWeek.Monday)) % 7));
        return range switch
        {
            GatheringTimeRange.Hour =>
                timestamp >= currentMinute.AddHours(-1)
                && timestamp < currentMinute.AddMinutes(1),
            GatheringTimeRange.Today =>
                timestamp >= today && timestamp < today.AddDays(1),
            GatheringTimeRange.ThisWeek =>
                timestamp >= startOfWeek
                && timestamp < startOfWeek.AddDays(7),
            GatheringTimeRange.LastWeek =>
                timestamp >= startOfWeek.AddDays(-7)
                && timestamp < startOfWeek,
            GatheringTimeRange.Last30Days =>
                timestamp >= today.AddDays(-29)
                && timestamp < today.AddDays(1),
            GatheringTimeRange.Last365Days =>
                timestamp >= today.AddDays(-364)
                && timestamp < today.AddDays(1),
            _ => true
        };
    }

    private void SaveDashboardSettings()
    {
        _persistedSettings = _persistedSettings with
        {
            CurrentCultureIetfLanguageTag = _settingsCultureName,
            MainGameFolderPath = _mainGameFolderPath,
            StartupUserDataServerLocation = StartupDataServer,
            HasSelectedStartupUserDataServer =
                _hasSelectedStartupUserDataServer,
            IsNavigationMenuOpen = IsNavigationMenuOpen,
            IsGatheringActive = IsGatheringActive,
            AutoDeleteGatheringStats = SelectedGatheringAutoDelete.Value,
            IsTrackingResetByMapChangeActive = IsMapChangeResetEnabled,
            IsKillDeathStatsVisible = IsKillDeathVisible,
            IsLootedChestsStatsVisible = IsLootedChestsVisible,
            IsReSpecStatsVisible = IsReSpecVisible,
            IsRepairCostsStatsVisible = IsRepairCostsVisible,
            IsActivityChartVisible = IsActivityChartVisible
        };
        _settingsStore.Save(_persistedSettings);
    }

    private void SaveDamageMeterSettings(
        TrackingDamageMeterPolicy policy,
        DamageMeterPresentationSettings presentation)
    {
        _persistedSettings = _persistedSettings with
        {
            IsDamageMeterTrackingActive = policy.IsTrackingActive,
            OnlyDamageToPlayersCounts =
                policy.OnlyDamageToPlayersCounts,
            IsDamageMeterResetByMapChangeActive =
                policy.IsDamageMeterResetByMapChangeActive,
            IsDamageMeterResetBeforeCombatActive =
                policy.IsDamageMeterResetBeforeCombatActive,
            IsSnapshotAfterMapChangeActive =
                policy.IsSnapshotAfterMapChangeActive,
            ShortDamageMeterToClipboard =
                presentation.ShortClipboard,
            DamageMeterGridSplitterPosition =
                presentation.SplitterPosition
        };
        _settingsStore.Save(_persistedSettings);
    }

    private void SaveLoggingSettings(
        LoggingTrackingOptions tracking,
        LoggingFilterOptions filters)
    {
        _persistedSettings = _persistedSettings with
        {
            IsTrackingPartyLootOnly = tracking.TrackPartyLootOnly,
            IsTrackingSilver = tracking.TrackSilver,
            IsTrackingFame = tracking.TrackFame,
            IsTrackingMobLoot = tracking.TrackMobLoot,
            IsTrackingKill = tracking.TrackKills,
            MainTrackingCharacterName = tracking.MainCharacterName,
            IsMainTrackerFilterFame = filters.ShowFame,
            IsMainTrackerFilterSilver = filters.ShowSilver,
            IsMainTrackerFilterFaction = filters.ShowFaction,
            IsMainTrackerFilterEquipmentLoot = filters.ShowEquipmentLoot,
            IsMainTrackerFilterConsumableLoot = filters.ShowConsumableLoot,
            IsMainTrackerFilterSimpleLoot = filters.ShowSimpleLoot,
            IsMainTrackerFilterUnknownLoot = filters.ShowUnknownLoot,
            IsLootFromMobShown = filters.ShowLootFromMob,
            IsMainTrackerFilterKill = filters.ShowKills
        };
        _settingsStore.Save(_persistedSettings);
    }

    private void SaveTradeSplitterPosition(double position)
    {
        _persistedSettings = _persistedSettings with
        {
            TradeMonitoringGridSplitterPosition = position
        };
        _settingsStore.Save(_persistedSettings);
    }

    private void SaveTradeSettings(TradeSettingsViewModel settings)
    {
        _persistedSettings = _persistedSettings with
        {
            IsTradeMonitoringActive = settings.IsTradeMonitoringActive,
            IsPlayerTradeMonitoringActive =
                settings.IsPlayerTradeMonitoringActive,
            IgnoreMailsWithZeroValues =
                settings.IgnoreMailsWithZeroValues,
            DeleteTradesOlderThanSpecifiedDays =
                settings.DeleteTradesOlderThanSpecifiedDays,
            TradeMonitoringMarketTaxRate = settings.MarketTaxRate,
            TradeMonitoringMarketTaxSetupRate = settings.MarketTaxSetupRate
        };
        _settingsStore.Save(_persistedSettings);
    }

    private string? ResolveDamageMeterShopCategory(int itemIndex)
    {
        return _itemCatalog.TryGet(itemIndex, out var item)
            ? item?.ShopSubCategory1
            : null;
    }

    private Task<IImage?> ResolveDamageMeterItemImageAsync(
        int itemIndex,
        CancellationToken cancellationToken)
    {
        return _itemImageService is { } imageService
               && _itemCatalog.TryGet(itemIndex, out var item)
               && item is not null
            ? imageService.GetAsync(item, cancellationToken)
            : Task.FromResult<IImage?>(null);
    }

    private async Task<IImage?> FetchRemoteAvatarBitmapAsync(
        string imageUrl,
        CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(imageUrl, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps)
        {
            return null;
        }

        lock (_avatarCacheLock)
        {
            if (_remoteAvatarCache.TryGetValue(imageUrl, out var cached))
            {
                return cached;
            }
        }

        try
        {
            using var response = await _httpClient.GetAsync(
                    uri,
                    HttpCompletionOption.ResponseHeadersRead,
                    cancellationToken)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode
                || response.Content.Headers.ContentLength is > 4 * 1024 * 1024)
            {
                return null;
            }

            var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken)
                .ConfigureAwait(false);
            if (bytes.Length == 0 || bytes.Length > 4 * 1024 * 1024)
            {
                return null;
            }

            using var stream = new MemoryStream(bytes, writable: false);
            var bitmap = Bitmap.DecodeToWidth(stream, 96, BitmapInterpolationMode.MediumQuality);
            lock (_avatarCacheLock)
            {
                if (!_remoteAvatarCache.ContainsKey(imageUrl))
                {
                    _remoteAvatarCache[imageUrl] = bitmap;
                    _remoteAvatarLru.AddLast(imageUrl);
                    while (_remoteAvatarLru.Count > 64 && _remoteAvatarLru.First is { } oldest)
                    {
                        _remoteAvatarLru.RemoveFirst();
                        _remoteAvatarCache.Remove(oldest.Value);
                    }
                }
            }

            return bitmap;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    private int? ResolveDamageMeterItemIndex(string uniqueName)
    {
        return _itemCatalog.TryGet(uniqueName, out var item)
            ? item?.Index
            : null;
    }

    private string? ResolveDamageMeterItemUniqueName(int itemIndex)
    {
        return _itemCatalog.TryGet(itemIndex, out var item)
            ? item?.UniqueName
            : null;
    }

    private StatisticsAnalysisTool.ApplicationCore.DamageMeter.CurrentDamageMeterSpellMetadata?
        ResolveDamageMeterSpellMetadata(int spellIndex)
    {
        var entry = _spellCatalog.GetByIndexOrDefault(spellIndex);
        if (entry is null)
        {
            return null;
        }

        return new StatisticsAnalysisTool.ApplicationCore.DamageMeter.CurrentDamageMeterSpellMetadata(
            entry.IgnoresArmorAgainstPlayers,
            entry.IgnoresArmorAgainstMobs);
    }

    private Task<IImage?> ResolveDamageMeterSpellImageAsync(
        int spellIndex,
        CancellationToken cancellationToken)
    {
        if (spellIndex <= 0)
        {
            return Task.FromResult<IImage?>(AutoAttackImage);
        }

        var entry = _spellCatalog.GetByIndexOrDefault(spellIndex);
        if (entry is null || string.IsNullOrWhiteSpace(entry.UniqueName))
        {
            return Task.FromResult<IImage?>(null);
        }

        return _itemImageService.GetSpellAsync(entry.UniqueName, cancellationToken);
    }

    private string? ResolveDamageMeterSpellName(int spellIndex)
    {
        var entry = _spellCatalog.GetByIndexOrDefault(spellIndex);
        if (entry is null)
        {
            return null;
        }

        var localized = _spellCatalog.ResolveLocalizedName(
            entry.UniqueName,
            Translations.Translate);
        return !string.IsNullOrWhiteSpace(localized) ? localized : entry.UniqueName;
    }

    private StatisticsAnalysisTool.ApplicationCore.DamageMeter.CurrentCombatMobMetadata?
        ResolveDamageMeterMobMetadata(int mobIndex, double maxHealth, int mapTier)
    {
        var entry = _mobCatalog.GetByInGameIndexOrDefault(mobIndex);
        if (entry is null)
        {
            return null;
        }

        return new StatisticsAnalysisTool.ApplicationCore.DamageMeter.CurrentCombatMobMetadata(
            mobIndex,
            entry.UniqueName,
            entry.Faction,
            maxHealth > 0 ? maxHealth : entry.HitPointsMax,
            entry.Tier > 0 ? entry.Tier : mapTier,
            IsProvisional: false);
    }

    private StatisticsAnalysisTool.ApplicationCore.DamageMeter.CurrentDamageMeterZoneContext
        ResolveDamageMeterZoneContext(TrackingZoneIdentity? zone)
    {
        var clusterKey = zone?.MapIndex ?? string.Empty;
        var clusterName = _worldCatalog.ResolveDisplayName(
            zone?.MapIndex,
            zone?.SourceClusterIndex,
            Translations.Translate);
        var mapDataType = zone?.WorldMapDataType ?? string.Empty;
        var contentType = mapDataType.Contains("CORRUPTED", StringComparison.OrdinalIgnoreCase)
            ? StatisticsAnalysisTool.ApplicationCore.Dashboard.DashboardContentType.CorruptedDungeon
            : mapDataType.Contains("HELLGATE", StringComparison.OrdinalIgnoreCase)
                ? StatisticsAnalysisTool.ApplicationCore.Dashboard.DashboardContentType.HellGate
                : mapDataType.Contains("MISTS_DUNGEON", StringComparison.OrdinalIgnoreCase)
                    ? StatisticsAnalysisTool.ApplicationCore.Dashboard.DashboardContentType.MistsDungeon
                    : mapDataType.Contains("MISTS", StringComparison.OrdinalIgnoreCase)
                        ? StatisticsAnalysisTool.ApplicationCore.Dashboard.DashboardContentType.Mists
                        : mapDataType.Contains("ARENA", StringComparison.OrdinalIgnoreCase)
                            ? StatisticsAnalysisTool.ApplicationCore.Dashboard.DashboardContentType.Arena
                            : mapDataType.Contains("EXPEDITION", StringComparison.OrdinalIgnoreCase)
                                ? StatisticsAnalysisTool.ApplicationCore.Dashboard.DashboardContentType.Expedition
                                : mapDataType.Contains("AVALON", StringComparison.OrdinalIgnoreCase)
                                    ? StatisticsAnalysisTool.ApplicationCore.Dashboard.DashboardContentType.AvalonianRoads
                                    : mapDataType.Contains("RANDOM_DUNGEON_SOLO", StringComparison.OrdinalIgnoreCase)
                                        ? StatisticsAnalysisTool.ApplicationCore.Dashboard.DashboardContentType.SoloDungeon
                                        : mapDataType.Contains("RANDOM_DUNGEON", StringComparison.OrdinalIgnoreCase)
                                            ? StatisticsAnalysisTool.ApplicationCore.Dashboard.DashboardContentType.StandardDungeon
                                            : mapDataType.Contains("OPENWORLD", StringComparison.OrdinalIgnoreCase)
                                              || mapDataType.Contains("BLACK", StringComparison.OrdinalIgnoreCase)
                                              || mapDataType.Contains("RED", StringComparison.OrdinalIgnoreCase)
                                              || mapDataType.Contains("YELLOW", StringComparison.OrdinalIgnoreCase)
                                              || mapDataType.Contains("SAFEAREA", StringComparison.OrdinalIgnoreCase)
                                                ? StatisticsAnalysisTool.ApplicationCore.Dashboard.DashboardContentType.OpenWorld
                                                : StatisticsAnalysisTool.ApplicationCore.Dashboard.DashboardContentType.Others;
        return new StatisticsAnalysisTool.ApplicationCore.DamageMeter.CurrentDamageMeterZoneContext(
            clusterKey,
            string.IsNullOrWhiteSpace(clusterName) ? clusterKey : clusterName,
            contentType,
            -1);
    }

    private string ResolveDungeonMapName(string mapIndex)
    {
        return _worldCatalog.ResolveDisplayName(
            mapIndex,
            null,
            Translations.Translate);
    }

    private ItemCatalogEntry? ResolveDungeonItem(string uniqueName)
    {
        return _itemCatalog.TryGet(uniqueName, out var item)
            ? item
            : null;
    }

    private string ResolveDungeonUniqueItemName(int itemIndex)
    {
        return _itemCatalog.TryGet(itemIndex, out var item)
               && item is not null
            ? item.UniqueName
            : $"ITEM_{itemIndex}";
    }

    private StatisticsAnalysisTool.ApplicationCore.Dungeons.CurrentDungeonCaptureZoneResolution?
        ResolveDungeonV10Cluster(TrackingDashboardDungeonEvent ev)
    {
        var loc = ev.Location;
        if (loc is null)
        {
            return null;
        }

        var index = ev.JoinMapIndex ?? loc.Index ?? string.Empty;
        var instanceName = loc.InstanceName ?? ev.UniqueName ?? string.Empty;
        var mapGuid = Guid.TryParse(instanceName, out var parsed)
            ? parsed
            : DungeonSessionClassifier.GetMapGuid(index);
        var classifiedMapType = DungeonSessionClassifier.GetMapType(index);
        var mapType = classifiedMapType switch
        {
            DungeonSessionMapType.RandomDungeon => StatisticsAnalysisTool.ApplicationCore.Dungeons.CurrentDungeonMapType.RandomDungeon,
            DungeonSessionMapType.HellGate => StatisticsAnalysisTool.ApplicationCore.Dungeons.CurrentDungeonMapType.HellGate,
            DungeonSessionMapType.CorruptedDungeon => StatisticsAnalysisTool.ApplicationCore.Dungeons.CurrentDungeonMapType.CorruptedDungeon,
            DungeonSessionMapType.Island => StatisticsAnalysisTool.ApplicationCore.Dungeons.CurrentDungeonMapType.Island,
            DungeonSessionMapType.Hideout => StatisticsAnalysisTool.ApplicationCore.Dungeons.CurrentDungeonMapType.Hideout,
            DungeonSessionMapType.Expedition => StatisticsAnalysisTool.ApplicationCore.Dungeons.CurrentDungeonMapType.Expedition,
            DungeonSessionMapType.Arena => StatisticsAnalysisTool.ApplicationCore.Dungeons.CurrentDungeonMapType.Arena,
            DungeonSessionMapType.Mists => StatisticsAnalysisTool.ApplicationCore.Dungeons.CurrentDungeonMapType.Mists,
            DungeonSessionMapType.MistsDungeon => StatisticsAnalysisTool.ApplicationCore.Dungeons.CurrentDungeonMapType.MistsDungeon,
            DungeonSessionMapType.AbyssalDepths => StatisticsAnalysisTool.ApplicationCore.Dungeons.CurrentDungeonMapType.AbyssalDepths,
            _ => StatisticsAnalysisTool.ApplicationCore.Dungeons.CurrentDungeonMapType.Unknown
        };
        _worldCatalog.TryGet(index, out var worldEntry);
        var clusterFile = worldEntry?.File ?? string.Empty;
        var clusterDisplayName = worldEntry?.DisplayName ?? instanceName;
        if (mapType == StatisticsAnalysisTool.ApplicationCore.Dungeons.CurrentDungeonMapType.Unknown)
        {
            var combined = $"{index} {clusterFile} {clusterDisplayName} {ev.DungeonType}".ToUpperInvariant();
            if (combined.Contains("STATIC", StringComparison.Ordinal))
            {
                mapType = StatisticsAnalysisTool.ApplicationCore.Dungeons.CurrentDungeonMapType.StaticDungeon;
            }
            else if (combined.Contains("DRAGON", StringComparison.Ordinal))
            {
                mapType = StatisticsAnalysisTool.ApplicationCore.Dungeons.CurrentDungeonMapType.DragonArea;
            }
            else if (mapGuid.HasValue
                     || combined.Contains("DUNGEON", StringComparison.Ordinal)
                     || index.Contains('@', StringComparison.Ordinal))
            {
                mapType = StatisticsAnalysisTool.ApplicationCore.Dungeons.CurrentDungeonMapType.RandomDungeon;
            }
        }

        var sourceCluster = ev.JoinParents is not null
            ? JoinClusterResolver.ResolveSourceClusterIndex(
                ev.JoinParents.Primary,
                ev.JoinParents.Secondary,
                mapType == StatisticsAnalysisTool.ApplicationCore.Dungeons.CurrentDungeonMapType.StaticDungeon)
            : loc.Index ?? string.Empty;
        var worldMapDataType = worldEntry?.Type;
        if (string.IsNullOrWhiteSpace(worldMapDataType)
            && mapType == StatisticsAnalysisTool.ApplicationCore.Dungeons.CurrentDungeonMapType.RandomDungeon
            && !string.IsNullOrWhiteSpace(sourceCluster)
            && _worldCatalog.TryGet(sourceCluster, out var sourceWorldEntry))
        {
            worldMapDataType = sourceWorldEntry?.Type;
        }
        return new StatisticsAnalysisTool.ApplicationCore.Dungeons.CurrentDungeonCaptureZoneResolution(
            mapType,
            mapGuid,
            sourceCluster,
            sourceCluster,
            index,
            clusterFile,
            clusterDisplayName,
            clusterDisplayName,
            worldMapDataType ?? string.Empty,
            StatisticsAnalysisTool.ApplicationCore.Dungeons.CurrentDungeonMistsRarity.Unknown,
            StatisticsAnalysisTool.ApplicationCore.Dungeons.CurrentDungeonTier.Unknown,
            StatisticsAnalysisTool.ApplicationCore.Dungeons.CurrentDungeonTier.Unknown);
    }

    private ItemCatalogEntry? ResolveLoggingItem(int itemIndex)
    {
        return _itemCatalog.TryGet(itemIndex, out var item)
            ? item
            : null;
    }

    private ItemCatalogEntry? ResolveTradeItem(string uniqueName)
    {
        return _itemCatalog.TryGet(uniqueName, out var item)
            ? item
            : null;
    }

    private long ResolveLoggingEstimatedMarketValue(string uniqueName)
    {
        return _estimatedMarketValueService
            .GetNearestToAverageInternal(uniqueName) / 10_000;
    }

    private IReadOnlyList<DashboardHistorySeriesFilterViewModel>
        CreateDashboardHistoryFilters()
    {
        return
        [
            CreateHistoryFilter(
                DashboardStatisticValueType.Fame,
                Translations.Fame,
                "#FFCF2026"),
            CreateHistoryFilter(
                DashboardStatisticValueType.Silver,
                Translations.Silver,
                "#B7B7B7"),
            CreateHistoryFilter(
                DashboardStatisticValueType.ReSpec,
                Translations.ReSpec,
                "#FFFBBA00"),
            CreateHistoryFilter(
                DashboardStatisticValueType.FactionFame,
                Translations.FactionFame,
                "#FFA1434F"),
            CreateHistoryFilter(
                DashboardStatisticValueType.FactionPoints,
                Translations.FactionPoints,
                "#FF80436C"),
            CreateHistoryFilter(
                DashboardStatisticValueType.Might,
                Translations.Might,
                "#FF60AEE2"),
            CreateHistoryFilter(
                DashboardStatisticValueType.Favor,
                Translations.Favor,
                "#FF1D70A2")
        ];
    }

    private DashboardHistorySeriesFilterViewModel CreateHistoryFilter(
        DashboardStatisticValueType valueType,
        string name,
        string brush)
    {
        return new DashboardHistorySeriesFilterViewModel(
            valueType,
            name,
            brush,
            () => RefreshHistoryChart(force: true));
    }

    private void RefreshHistoryChart(bool force)
    {
        if (!IsActivityChartVisible
            || (!_isExtendedDashboardWindowOpen && !IsFixtureMode))
        {
            return;
        }

        var now = DateTimeOffset.Now;
        if (!force && now < _nextHistoryRefreshAt)
        {
            return;
        }

        var selectedTypes = DashboardHistoryFilters
            .Where(x => x.IsSelected)
            .Select(x => x.ValueType)
            .ToArray();
        var chart = _fixture is not null
            ? _fixture.CreateHistoryChart(
                SelectedDashboardHistoryRange.Range,
                selectedTypes,
                CultureInfo.CurrentCulture)
            : _historyService.CreateChart(
                _snapshot?.CurrentPlayer,
                SelectedDashboardHistoryRange.Range,
                selectedTypes,
                now,
                CultureInfo.CurrentCulture);
        DashboardHistoryXAxes =
        [
            new Axis
            {
                LabelsRotation = 15,
                Labels = chart.Labels.ToArray()
            }
        ];
        DashboardHistorySeries = new ObservableCollection<ISeries>(
            chart.Series.Select(CreateHistoryLineSeries));
        _nextHistoryRefreshAt = now.AddSeconds(20);
    }

    private ISeries CreateHistoryLineSeries(
        DashboardHistoryChartSeries series)
    {
        var filter = DashboardHistoryFilters.First(x =>
            x.ValueType == series.ValueType);
        var color = GetHistoryColor(series.ValueType);
        var points = series.Values
            .Select((value, index) => new ObservablePoint(index, value))
            .ToArray();

        return new LineSeries<ObservablePoint>
        {
            Name = filter.Name,
            Values = points,
            Fill = new SolidColorPaint(
                GetHistoryTransparentColor(series.ValueType)),
            Stroke = new SolidColorPaint(color),
            GeometryStroke = new SolidColorPaint(color),
            GeometryFill = new SolidColorPaint(color),
            GeometrySize = 5,
            YToolTipLabelFormatter = point =>
                point.Coordinate.PrimaryValue.ToString("N0")
        };
    }

    private static SKColor GetHistoryTransparentColor(
        DashboardStatisticValueType valueType)
    {
        return valueType == DashboardStatisticValueType.Silver
            ? new SKColor(0x78, 0x78, 0x78, 0x33)
            : GetHistoryColor(valueType).WithAlpha(0x33);
    }

    private static SKColor GetHistoryColor(
        DashboardStatisticValueType valueType)
    {
        return valueType switch
        {
            DashboardStatisticValueType.Fame => new SKColor(0xCF, 0x20, 0x26),
            DashboardStatisticValueType.Silver => new SKColor(0xB7, 0xB7, 0xB7),
            DashboardStatisticValueType.ReSpec => new SKColor(0xFB, 0xBA, 0x00),
            DashboardStatisticValueType.FactionFame => new SKColor(0xA1, 0x43, 0x4F),
            DashboardStatisticValueType.FactionPoints => new SKColor(0x80, 0x43, 0x6C),
            DashboardStatisticValueType.Might => new SKColor(0x60, 0xAE, 0xE2),
            DashboardStatisticValueType.Favor => new SKColor(0x1D, 0x70, 0xA2),
            _ => SKColors.Transparent
        };
    }

    private void ScheduleKillDeathRefresh(TrackingPlayerIdentity? player)
    {
        if (player is null)
        {
            if (_killDeathPlayer is not null)
            {
                _killDeathPlayer = null;
                _killDeathSnapshot = DashboardKillDeathSnapshot.Waiting;
                _killDeathLoading = false;
                RaiseKillDeathProperties();
            }

            return;
        }

        var now = DateTimeOffset.UtcNow;
        if (_killDeathPlayer != player)
        {
            _killDeathPlayer = player;
            _killDeathSnapshot = DashboardKillDeathSnapshot.Waiting;
            _killDeathLoading = false;
            _nextKillDeathRefreshAt = DateTimeOffset.MinValue;
        }

        if (_killDeathLoading || now < _nextKillDeathRefreshAt)
        {
            return;
        }

        _killDeathLoading = true;
        _nextKillDeathRefreshAt = now + AlbionKillDeathClient.RefreshInterval;
        RaiseKillDeathProperties();
        _ = RefreshKillDeathAsync(player, now, _cancellationTokenSource.Token);
    }

    private async Task RefreshKillDeathAsync(
        TrackingPlayerIdentity player,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await _killDeathClient
                .GetAsync(player, now, cancellationToken)
                .ConfigureAwait(false);
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (_killDeathPlayer != player)
                {
                    return;
                }

                _killDeathSnapshot = result;
                _killDeathLoading = false;
                RaiseKillDeathProperties();
            });
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception)
        {
            if (Volatile.Read(ref _disposed) == 0)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (_killDeathPlayer == player)
                    {
                        _killDeathLoading = false;
                        RaiseKillDeathProperties();
                    }
                });
            }
        }
    }

    private void RaiseKillDeathProperties()
    {
        OnPropertyChanged(nameof(SoloKillsToday));
        OnPropertyChanged(nameof(SoloKillsThisWeek));
        OnPropertyChanged(nameof(SoloKillsThisMonth));
        OnPropertyChanged(nameof(KillsToday));
        OnPropertyChanged(nameof(KillsThisWeek));
        OnPropertyChanged(nameof(KillsThisMonth));
        OnPropertyChanged(nameof(DeathsToday));
        OnPropertyChanged(nameof(DeathsThisWeek));
        OnPropertyChanged(nameof(DeathsThisMonth));
        OnPropertyChanged(nameof(AverageItemPowerWhenKilling));
        OnPropertyChanged(nameof(AverageItemPowerOfKilledEnemies));
        OnPropertyChanged(nameof(AverageItemPowerWhenDying));
        OnPropertyChanged(nameof(KillDeathHeader));
        OnPropertyChanged(nameof(KillDeathStatus));
        OnPropertyChanged(nameof(KillDeathLastUpdate));
    }

    private void ResetDashboard()
    {
        _dashboardSnapshot = _dashboardSession.Reset();
        RaiseDashboardProperties();
    }

    private bool CanStartCapture()
    {
        return _displayCoordinator.Source == TrackingDisplaySource.Ipc
               && _supportsLifecycleCommands
               && _trackingStatus is TrackingSessionStatus.Ready
                   or TrackingSessionStatus.Stopped
                   or TrackingSessionStatus.PermissionDenied
                   or TrackingSessionStatus.Faulted;
    }

    private async void StartCapture()
    {
        await SendCaptureCommandAsync(CaptureSessionCommandKind.StartCapture);
    }

    private async void StopCapture()
    {
        await SendCaptureCommandAsync(CaptureSessionCommandKind.StopCapture);
    }

    private bool CanStopCapture()
    {
        return _supportsLifecycleCommands && IsTrackingLive;
    }

    private async Task SendCaptureCommandAsync(CaptureSessionCommandKind kind)
    {
        CaptureCommandText = kind == CaptureSessionCommandKind.StartCapture
            ? "Starting capture…"
            : "Stopping capture…";
        try
        {
            var result = await _ipcClient.SendAsync(kind, _cancellationTokenSource.Token);
            CaptureCommandText = result.Message;
        }
        catch (OperationCanceledException) when (_cancellationTokenSource.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            CaptureCommandText = $"Capture command failed: {ex.Message}";
        }
    }

    private static string Format(double? value)
    {
        return value is null ? "0" : Math.Round(value.Value).ToString("N0");
    }

    private static string Format(long? value)
    {
        return value is null ? "0" : value.Value.ToString("N0");
    }

    private static string FormatPerHour(double value)
    {
        return $"{Format(value)}/h";
    }

    private static string FormatShortNumber(double value)
    {
        return FormatShortNumber((decimal) value);
    }

    private static string FormatShortNumber(long value)
    {
        return FormatShortNumber((decimal) value);
    }

    private static string FormatShortNumber(decimal number)
    {
        if (number < 1_000)
        {
            return number.ToString("N0");
        }

        if (number < 10_000)
        {
            return (number / 1_000m).ToString("#.##'K'");
        }

        if (number < 1_000_000)
        {
            return (number / 1_000m).ToString("#.##'K'");
        }

        return (number / 1_000_000m).ToString("#.##'M'");
    }

    private static string FormatElapsed(TimeSpan elapsed)
    {
        return $"{(int) elapsed.TotalHours:00}:{elapsed.Minutes:00}:{elapsed.Seconds:00}";
    }

    private static string FormatAge(DateTimeOffset createdAt, string source)
    {
        var age = DateTimeOffset.UtcNow - createdAt;
        return $"{source} • {Math.Max(0, Math.Round(age.TotalSeconds)):N0}s old";
    }

    private void ApplyFixture(DashboardFixtureData fixture)
    {
        _dashboardSnapshot = fixture.Session;
        _killDeathPlayer = fixture.Player;
        _killDeathSnapshot = fixture.KillDeath;
        _killDeathLoading = fixture.IsKillDeathLoading;
        _chestSnapshot = fixture.Chests;
        _repairCostSnapshot = fixture.RepairCosts;
        _trackingStatus = fixture.Mode switch
        {
            DashboardFixtureMode.Empty => TrackingSessionStatus.Ready,
            DashboardFixtureMode.Error => TrackingSessionStatus.Faulted,
            _ => TrackingSessionStatus.Capturing
        };
        SnapshotState = fixture.Mode switch
        {
            DashboardFixtureMode.Empty => "Ready",
            DashboardFixtureMode.Loading => "Loading",
            DashboardFixtureMode.Error => "Error",
            _ => "Live"
        };
        LastUpdatedText =
            $"Deterministic {fixture.Mode.ToString().ToLowerInvariant()} fixture"
            + $" • {fixture.Now:O}";
        CaptureCommandText = "Fixture mode: capture commands are disabled";
        _snapshot = new TrackingPacketSnapshot(
            fixture.Now,
            fixture.Mode == DashboardFixtureMode.Populated ? 512 : 0,
            fixture.Mode == DashboardFixtureMode.Populated ? 23 : 0,
            fixture.Mode == DashboardFixtureMode.Populated ? 912 : 0,
            [],
            [],
            [],
            [],
            [])
        {
            Capture = new TrackingCaptureSnapshot(
                fixture.Mode == DashboardFixtureMode.Populated ? 2_277 : 0,
                fixture.Mode == DashboardFixtureMode.Populated ? 2_087 : 0,
                fixture.Mode == DashboardFixtureMode.Populated ? 2_087 : 0,
                fixture.Mode == DashboardFixtureMode.Error ? 1 : 0),
            CaptureStartedAt = fixture.Now.AddHours(-2),
            DetectedServer =
                fixture.Player?.Server
                ?? AlbionServerLocation.Unknown,
            CurrentPlayer = fixture.Player!,
            CurrentZone = fixture.Mode == DashboardFixtureMode.Empty
                ? null!
                : new TrackingZoneIdentity("1001", "fixture-cluster"),
            GatheringEvents = fixture.Mode == DashboardFixtureMode.Populated
                ?
                [
                    new TrackingGatheringEvent(
                        1,
                        fixture.Now.AddMinutes(-8),
                        1562,
                        420,
                        2715,
                        3,
                        1,
                        2,
                        7,
                        fixture.Player?.CharacterGuid,
                        AlbionServerLocation.Europe,
                        new TrackingZoneIdentity(
                            "1001",
                            "fixture-cluster"),
                        EstimatedMarketValueInternal: 1_250_000),
                    new TrackingGatheringEvent(
                        2,
                        fixture.Now.AddMinutes(-7),
                        1562,
                        420,
                        2715,
                        4,
                        0,
                        2,
                        6,
                        fixture.Player?.CharacterGuid,
                        AlbionServerLocation.Europe,
                        new TrackingZoneIdentity(
                            "1001",
                            "fixture-cluster"),
                        EstimatedMarketValueInternal: 1_250_000),
                    new TrackingGatheringEvent(
                        3,
                        fixture.Now.AddMinutes(-4),
                        1562,
                        421,
                        2716,
                        5,
                        1,
                        0,
                        9,
                        fixture.Player?.CharacterGuid,
                        AlbionServerLocation.Europe,
                        new TrackingZoneIdentity(
                            "1001",
                            "fixture-cluster"),
                        EstimatedMarketValueInternal: 4_500_000),
                    new TrackingGatheringEvent(
                        4,
                        fixture.Now.AddMinutes(-2),
                        -1,
                        900,
                        2717,
                        2,
                        0,
                        0,
                        0,
                        fixture.Player?.CharacterGuid,
                        AlbionServerLocation.Europe,
                        new TrackingZoneIdentity(
                            "1001",
                            "fixture-cluster"),
                        HasBeenFished: true,
                        EstimatedMarketValueInternal: 800_000)
                ]
                : [],
            LatestGatheringEventSequence =
                fixture.Mode == DashboardFixtureMode.Populated ? 4 : null,
            Session = new TrackingSessionSummary(
                fixture.Session.Fame.Total,
                fixture.Session.Silver.Total,
                0,
                0,
                0,
                0,
                0,
                0,
                0,
                0,
                0)
            {
                ReSpecGained = fixture.Session.ReSpec.Total,
                MightGained = fixture.Session.Might.Total,
                FavorGained = fixture.Session.Favor.Total,
                PaidSilverForReSpec =
                    fixture.Session.PaidSilverForReSpec.Total
            }
        };
        _serverContext.ObserveDetectedServer(
            _snapshot.DetectedServer
            ?? AlbionServerLocation.Unknown);
        _gatheringSnapshot = _gatheringService.Apply(
            _snapshot,
            fixture.Now,
            IsGatheringActive,
            autoDelete: SelectedGatheringAutoDelete.Value);
        RefreshGatheringRows();
        RefreshHistoryChart(force: true);
        RaiseAllSnapshotProperties();
    }

    private double? ObservationCount(TrackingObservationKind kind, string name)
    {
        return _snapshot?.Observations
            .Where(x => x.Kind == kind && x.Name == name)
            .Sum(x => x.Count);
    }

    private static string? GetOption(string[] args, string name)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1];
            }
        }

        return null;
    }

    private static DateTimeOffset ParseFixtureNow(string? value)
    {
        return DateTimeOffset.TryParse(
            value,
            CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind,
            out var parsed)
            ? parsed
            : new DateTimeOffset(2026, 7, 29, 12, 0, 0, TimeSpan.Zero);
    }

    private static AlbionServerLocation? ParseServerLocation(string? value)
    {
        return value?.Trim().ToLowerInvariant() switch
        {
            "america" or "americas" or "west" or "us" =>
                AlbionServerLocation.America,
            "asia" or "east" => AlbionServerLocation.Asia,
            "europe" or "eu" => AlbionServerLocation.Europe,
            _ => null
        };
    }

    private static LinuxCaptureSetupMode NormalizeCaptureSetupMode(
        LinuxCaptureSetupMode mode)
    {
        return mode is LinuxCaptureSetupMode.ManagedService
            or LinuxCaptureSetupMode.ManualHelper
            ? mode
            : LinuxCaptureSetupMode.ManagedService;
    }

    private EstimatedMarketValueService CreateEstimatedMarketValueService(
        AlbionServerLocation server)
    {
        string path;
        if (!string.IsNullOrWhiteSpace(_estimatedMarketValuesOverride))
        {
            path = _estimatedMarketValuesOverride;
        }
        else
        {
            path = LinuxDesktopPaths.GetEstimatedMarketValuesPath(server);
        }

        return new EstimatedMarketValueService(
            new EstimatedMarketValueStore(path));
    }

    private ItemSearchUserStateService CreateItemSearchUserStateService(
        AlbionServerLocation server)
    {
        return new ItemSearchUserStateService(
            new ItemSearchUserStateStore(
                LinuxDesktopPaths.GetFavoriteItemsPath(server),
                LinuxDesktopPaths.GetActiveAlertsPath(server)));
    }

    private DungeonHistoryStore CreateDungeonHistoryStore(
        AlbionServerLocation server)
    {
        var path = !string.IsNullOrWhiteSpace(_dungeonHistoryOverride)
            ? Path.GetFullPath(_dungeonHistoryOverride)
            : LinuxDesktopPaths.GetDungeonHistoryPath(server);
        return new DungeonHistoryStore(path);
    }

    private TradeRecordStore CreateTradeRecordStore(
        AlbionServerLocation server)
    {
        var path = !string.IsNullOrWhiteSpace(_tradeRecordsOverride)
            ? Path.GetFullPath(_tradeRecordsOverride)
            : LinuxDesktopPaths.GetTradeRecordsPath(server);
        return new TradeRecordStore(path);
    }

    private static TradeFeatureOptions CreateTradeFeatureOptions(
        DashboardSettings settings)
    {
        return new TradeFeatureOptions(
            settings.IsTradeMonitoringActive,
            settings.IsPlayerTradeMonitoringActive,
            settings.IgnoreMailsWithZeroValues,
            settings.DeleteTradesOlderThanSpecifiedDays,
            settings.TradeMonitoringMarketTaxRate,
            settings.TradeMonitoringMarketTaxSetupRate);
    }

    private void SwitchDungeonHistoryServer(
        AlbionServerLocation server,
        bool forceReload = false)
    {
        var next = CreateDungeonHistoryStore(server);
        if (!forceReload
            && string.Equals(
                next.FilePath,
                _dungeonFeature.HistoryPath,
                StringComparison.Ordinal))
        {
            return;
        }

        _dungeonSnapshot =
            _dungeonFeature.SwitchHistoryStore(next).Session;
        if (_fixture is null && AlbionServerDetectionStateMachine.IsKnown(server))
        {
            _ = DungeonsPanel.InitializeV10StoreAsync(
                LinuxDesktopPaths.GetCurrentDungeonRunsPath(server),
                cancellationToken: _cancellationTokenSource.Token);
        }
    }

    private void SwitchLootComparatorStateStore(
        AlbionServerLocation server,
        bool forceReload = false)
    {
        var path = LinuxDesktopPaths.GetLootComparatorStatesPath(server);
        if (!forceReload
            && string.Equals(
                path,
                _loggingFeature.StateStorePath,
                StringComparison.Ordinal))
        {
            return;
        }

        _loggingFeature.SwitchStateStore(
            new LootComparatorStateStore(path));
        LoggingPanel.Refresh();
    }

    private void SwitchEstimatedMarketValueServer(
        AlbionServerLocation server,
        bool forceReload = false)
    {
        if (!forceReload && _estimatedMarketValueServer == server)
        {
            return;
        }

        _estimatedMarketValueService =
            CreateEstimatedMarketValueService(server);
        _estimatedMarketValueServer = server;
        LoggingPanel.Refresh();
    }

    private void SwitchItemSearchUserStateServer(
        AlbionServerLocation server)
    {
        _itemSearchUserStateService =
            CreateItemSearchUserStateService(server);
        RefreshItemSearchStates();
    }

    private void SeedItemSearchFixtureState()
    {
        if (!HasItemPresentationFixture)
        {
            return;
        }

        var fixtureStates = ItemSearchFixtureData.CreateStates(
            ItemSearchFixture,
            FixtureNow);
        foreach (var pair in fixtureStates)
        {
            var favoriteChange = _itemSearchUserStateService.SetFavorite(
                pair.Key,
                pair.Value.IsFavorite);
            if (favoriteChange.Status is ItemSearchUserStateChangeStatus.SaveFailed)
            {
                throw new InvalidOperationException(
                    favoriteChange.ErrorMessage
                    ?? "The deterministic favorite state could not be saved.");
            }

            if (pair.Value.IsAlertActive)
            {
                var alertChange = _itemSearchUserStateService.SetAlert(
                    pair.Key,
                    true,
                    pair.Value.AlertMinSellPrice);
                if (alertChange.Status is ItemSearchUserStateChangeStatus.Rejected
                    or ItemSearchUserStateChangeStatus.SaveFailed)
                {
                    throw new InvalidOperationException(
                        alertChange.ErrorMessage
                        ?? "The deterministic alert state could not be saved.");
                }
            }
        }

        var estimatedEntries = fixtureStates
            .Where(pair => pair.Value.EstimatedMarketValue is not null)
            .Select(pair => new EstimatedMarketValueEntry(
                pair.Key,
                [pair.Value.EstimatedMarketValue!]))
            .ToArray();
        if (estimatedEntries.Length == 0)
        {
            return;
        }

        var store = new EstimatedMarketValueStore(
            string.IsNullOrWhiteSpace(_estimatedMarketValuesOverride)
                ? LinuxDesktopPaths.GetEstimatedMarketValuesPath(
                    ActiveDataServer)
                : _estimatedMarketValuesOverride);
        if (!store.Save(estimatedEntries))
        {
            throw new InvalidOperationException(
                "The deterministic Item Search values could not be saved.");
        }

        _estimatedMarketValueService = new EstimatedMarketValueService(store);
    }

    private void RefreshItemSearchStates()
    {
        if (ItemSearchPanel is null)
        {
            return;
        }

        ItemSearchPanel.SetStates(
            _itemSearchUserStateService.CreateItemStates(
                _itemCatalog,
                _estimatedMarketValueService));
    }

    private ItemSearchUserStateChange SetItemSearchFavorite(
        string uniqueName,
        bool isFavorite)
    {
        var change = _itemSearchUserStateService.SetFavorite(
            uniqueName,
            isFavorite);
        if (change.Status is ItemSearchUserStateChangeStatus.Applied)
        {
            RefreshItemSearchStates();
        }

        return change;
    }

    private ItemSearchUserStateChange SetItemSearchAlert(
        string uniqueName,
        bool isActive,
        int minSellUndercutPrice)
    {
        var change = _itemSearchUserStateService.SetAlert(
            uniqueName,
            isActive,
            minSellUndercutPrice);
        if (change.Status is ItemSearchUserStateChangeStatus.Applied)
        {
            RefreshItemSearchStates();
        }

        return change;
    }

    private static GatheringFilterOption SelectGatheringFilter(
        IReadOnlyList<GatheringFilterOption> filters,
        string? value)
    {
        var category = value?.ToLowerInvariant() switch
        {
            "wood" => GatheringResourceCategory.Wood,
            "fiber" => GatheringResourceCategory.Fiber,
            "hide" => GatheringResourceCategory.Hide,
            "ore" => GatheringResourceCategory.Ore,
            "rock" => GatheringResourceCategory.Rock,
            "fishing" => GatheringResourceCategory.Fishing,
            _ => (GatheringResourceCategory?) null
        };
        return filters.First(x => x.Category == category);
    }

    private static GatheringAutoDeleteOption SelectGatheringAutoDelete(
        IReadOnlyList<GatheringAutoDeleteOption> options,
        string? value,
        GatheringAutoDelete savedValue)
    {
        var selectedValue = value?.ToLowerInvariant() switch
        {
            "7" => GatheringAutoDelete.DeleteAfter7Days,
            "14" => GatheringAutoDelete.DeleteAfter14Days,
            "30" => GatheringAutoDelete.DeleteAfter30Days,
            "365" => GatheringAutoDelete.DeleteAfter365Days,
            "never" => GatheringAutoDelete.NeverDelete,
            _ => savedValue
        };
        return options.FirstOrDefault(x => x.Value == selectedValue)
               ?? options[0];
    }

    private static GatheringChartValueOption SelectGatheringChartValue(
        IReadOnlyList<GatheringChartValueOption> options,
        string? value)
    {
        var selectedValue = string.Equals(
            value,
            "silver",
            StringComparison.OrdinalIgnoreCase)
            ? GatheringChartValueType.ResourceSilverValue
            : GatheringChartValueType.ResourceAmount;
        return options.First(x => x.Value == selectedValue);
    }

    private static HashSet<GatheringResourceCategory>?
        ParseGatheringChartSeries(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)
            || string.Equals(value, "all", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (string.Equals(value, "none", StringComparison.OrdinalIgnoreCase))
        {
            return [];
        }

        var categories = new HashSet<GatheringResourceCategory>();
        foreach (var token in value.Split(
                     ',',
                     StringSplitOptions.TrimEntries
                     | StringSplitOptions.RemoveEmptyEntries))
        {
            if (Enum.TryParse<GatheringResourceCategory>(
                    token,
                    ignoreCase: true,
                    out var category)
                && GatheringChartService.ResourceCategories.Contains(category))
            {
                categories.Add(category);
            }
        }

        return categories;
    }

    private static double CalculateGatheringValuePerHour(
        IReadOnlyCollection<GatheringEntry> entries)
    {
        if (entries.Count == 0)
        {
            return 0;
        }

        var first = entries.Min(x => x.GatheredAt);
        var last = entries.Max(x => x.GatheredAt);
        var durationSeconds = Math.Max(
            3600d,
            (last - first).TotalSeconds);
        return entries.Sum(x => (double) x.TotalMarketValue)
               / (durationSeconds / 3600d);
    }

    private static ItemCatalog CreateFixtureItemCatalog()
    {
        return new ItemCatalog(
        [
            new ItemCatalogEntry(
                2715,
                "T4_WOOD",
                new Dictionary<string, string>(
                    StringComparer.OrdinalIgnoreCase)
                {
                    ["en-US"] = "Pine Logs",
                    ["pt-BR"] = "Toras de Pinheiro"
                },
                4,
                0,
                "T4_WOOD",
                "wood",
                "WOOD"),
            new ItemCatalogEntry(
                2716,
                "T5_ORE@1",
                new Dictionary<string, string>(
                    StringComparer.OrdinalIgnoreCase)
                {
                    ["en-US"] = "Titanium Ore",
                    ["pt-BR"] = "Minério de Titânio"
                },
                5,
                1,
                "T5_ORE_LEVEL1",
                "ore",
                "ORE"),
            new ItemCatalogEntry(
                2717,
                "T3_FISH_FRESHWATER_ALL_COMMON",
                new Dictionary<string, string>(
                    StringComparer.OrdinalIgnoreCase)
                {
                    ["en-US"] = "Common Rudd",
                    ["pt-BR"] = "Rutilo Comum"
                },
                3,
                0,
                "T3_FISH_FRESHWATER_ALL_COMMON",
                "fish",
                "FISH"),
            new ItemCatalogEntry(
                9_101,
                "T6_MAIN_SWORD_FIXTURE",
                new Dictionary<string, string>(
                    StringComparer.OrdinalIgnoreCase)
                {
                    ["en-US"] = "Fixture Sword"
                },
                6,
                0,
                "T6_MAIN_SWORD_FIXTURE",
                string.Empty,
                string.Empty)
            {
                ShopCategory = "weapons",
                ShopSubCategory1 = "sword",
                SlotType = "mainhand",
                ItemType = ItemCatalogType.Weapon,
                ItemWindowInformation = new ItemWindowInformationMetadata(
                    "weapons",
                    "sword",
                    "5.1",
                    100,
                    true,
                    true)
            },
            new ItemCatalogEntry(
                9_202,
                "T6_MAIN_HOLYSTAFF_FIXTURE",
                new Dictionary<string, string>(
                    StringComparer.OrdinalIgnoreCase)
                {
                    ["en-US"] = "Fixture Holy Staff"
                },
                6,
                0,
                "T6_MAIN_HOLYSTAFF_FIXTURE",
                string.Empty,
                string.Empty)
            {
                ShopSubCategory1 = "holystaff",
                SlotType = "mainhand"
            },
            new ItemCatalogEntry(
                9_303,
                "T6_MAIN_MACE_FIXTURE",
                new Dictionary<string, string>(
                    StringComparer.OrdinalIgnoreCase)
                {
                    ["en-US"] = "Fixture Mace"
                },
                6,
                0,
                "T6_MAIN_MACE_FIXTURE",
                string.Empty,
                string.Empty)
            {
                ShopSubCategory1 = "mace",
                SlotType = "mainhand"
            }
        ]);
    }

    private static WorldCatalog CreateFixtureWorldCatalog()
    {
        return new WorldCatalog(
        [
            new WorldCatalogEntry(
                "0007",
                "Thetford",
                string.Empty,
                string.Empty,
                "true",
                "STANDARD",
                []),
            new WorldCatalogEntry(
                "3003",
                "Black Market",
                string.Empty,
                string.Empty,
                "true",
                "STANDARD",
                []),
            new WorldCatalogEntry(
                "3005",
                "Caerleon",
                string.Empty,
                string.Empty,
                "true",
                "STANDARD",
                []),
            new WorldCatalogEntry(
                "5003",
                "Brecilien",
                string.Empty,
                string.Empty,
                "true",
                "STANDARD",
                []),
            new WorldCatalogEntry(
                "1001",
                "Mardale",
                "OPENWORLD_RED",
                "Level01",
                "true",
                "STANDARD",
                ["Wood", "dungeon_solo"]),
            new WorldCatalogEntry(
                "4001",
                "The Eternal Battle",
                "EXPEDITION",
                "Expedition01",
                "true",
                "STANDARD",
                ["expedition"]),
            new WorldCatalogEntry(
                "5001",
                "The Willows",
                "MISTS",
                "Mists01",
                "true",
                "STANDARD",
                ["mists"]),
            new WorldCatalogEntry(
                "6001",
                "Knightfall Abbey",
                "MISTS_DUNGEON",
                "MistsDungeon01",
                "true",
                "STANDARD",
                ["mists_dungeon"]),
            new WorldCatalogEntry(
                "7001",
                "Abyssal Depths",
                "ABYSSAL_DEPTHS",
                "AbyssalDepths01",
                "true",
                "STANDARD",
                ["abyssal_depths"])
        ]);
    }

    private static MobCatalog CreateFixtureMobCatalog()
    {
        return new MobCatalog(
        [
            new MobCatalogEntry(
                "T6_MOB_RD_MORGANA_SOLDIER",
                6,
                1328,
                "@MOB_MORGANA_SOLDIER",
                "MORGANASOLDIER1",
                "MORGANA")
        ]);
    }

    private static MistsCatalog CreateFixtureMistsCatalog()
    {
        return new MistsCatalog(
        [
            new MistsCatalogEntry(
                "MISTS_FIXTURE",
                "MISTS_FIXTURE_POOL",
                "6",
                "FOREST")
        ]);
    }

    private static SpellCatalog CreateFixtureSpellCatalog()
    {
        return new SpellCatalog(
        [
            new SpellCatalogEntry(
                0,
                "FIRE_BOLT",
                "enemy",
                "damage",
                "@SPELLS_FIRE_BOLT",
                "@SPELLS_FIRE_BOLT_DESC")
        ]);
    }

    private sealed class ScaledProgress(
        IProgress<double>? target,
        double start,
        double length) : IProgress<double>
    {
        public void Report(double value)
        {
            target?.Report(
                start + Math.Clamp(value, 0, 100) / 100 * length);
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
}

internal sealed record DashboardChestCategoryViewModel(
    string DisplayName,
    IReadOnlyList<DashboardChestRarityViewModel> Rarities);

internal sealed record DashboardChestRarityViewModel(
    IImage IconSource,
    double IconSize,
    IImage GlowSource,
    string Last7Days,
    string Last30Days,
    string Last365Days);

internal sealed record PartyHeaderCircleViewModel(
    Guid UserGuid,
    string Name,
    string IconGlyph,
    IBrush IconBrush,
    string ToolTipText)
{
    private static readonly IBrush DefaultBrush = new ImmutableSolidColorBrush(Color.Parse("#E3E8ED"));
    private static readonly IBrush YellowBrush = new ImmutableSolidColorBrush(Color.Parse("#F2B83B"));
    private static readonly IBrush RedBrush = new ImmutableSolidColorBrush(Color.Parse("#FC6163"));
    private static readonly IBrush VanityBrush = new ImmutableSolidColorBrush(Color.Parse("#C084FC"));

    public static PartyHeaderCircleViewModel Create(Guid userGuid, string name)
    {
        return name switch
        {
            "Dicky" => new(userGuid, name, "\uF4D3", YellowBrush, "Dicky - Most luckiest bastard in game!"),
            "Triky313" => new(userGuid, name, "\uF031", RedBrush, "Aaron - Dev of this tool!"),
            "faxerix" => new(userGuid, name, "E", VanityBrush, "Emily!"),
            "Rhaegaryn" => new(userGuid, name, "\uF005", YellowBrush, "Rhaegaryn - Most dedicated contributor!"),
            _ => new(userGuid, name, "\uF2BD", DefaultBrush, name)
        };
    }
}
