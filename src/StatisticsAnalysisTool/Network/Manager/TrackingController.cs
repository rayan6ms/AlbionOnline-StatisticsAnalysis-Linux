using Serilog;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Cluster;
using StatisticsAnalysisTool.Common;
using StatisticsAnalysisTool.Common.UserSettings;
using StatisticsAnalysisTool.Core;
using StatisticsAnalysisTool.Crafting;
using StatisticsAnalysisTool.Dungeon;
using StatisticsAnalysisTool.EstimatedMarketValue;
using StatisticsAnalysisTool.EventLogging;
using StatisticsAnalysisTool.EventLogging.Notification;
using StatisticsAnalysisTool.Exceptions;
using StatisticsAnalysisTool.Gathering;
using StatisticsAnalysisTool.Guild;
using StatisticsAnalysisTool.Localization;
using StatisticsAnalysisTool.Models.NetworkModel;
using StatisticsAnalysisTool.Network.PacketProviders;
using StatisticsAnalysisTool.Network.Tracking;
using StatisticsAnalysisTool.Party;
using StatisticsAnalysisTool.Properties;
using StatisticsAnalysisTool.StorageHistory;
using StatisticsAnalysisTool.Trade;
using StatisticsAnalysisTool.Trade.Mails;
using StatisticsAnalysisTool.Trade.Market;
using StatisticsAnalysisTool.ViewModels;
using StatisticsAnalysisTool.Views;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Data;
using ValueType = StatisticsAnalysisTool.Enumerations.ValueType;

namespace StatisticsAnalysisTool.Network.Manager;

public class TrackingController : ITrackingController
{
    private const int MaxNotifications = 4000;

    private NetworkManager _networkManager;
    private readonly MainWindowViewModel _mainWindowViewModel;
    private string _currentNotificationSearchText = string.Empty;
    private CancellationTokenSource _logoutDetectionCancellationTokenSource;

    public readonly LiveStatsTracker LiveStatsTracker;
    public readonly CombatController CombatController;
    public readonly DungeonController DungeonController;
    public readonly ClusterController ClusterController;
    public readonly EntityController EntityController;
    public readonly LootController LootController;
    public readonly StatisticController StatisticController;
    public readonly TreasureController TreasureController;
    public readonly MailController MailController;
    public readonly MarketController MarketController;
    public readonly TradeController TradeController;
    public readonly VaultController VaultController;
    public readonly GatheringController GatheringController;
    public readonly MobKillController MobKillController;
    public readonly PartyController PartyController;
    public readonly GuildController GuildController;
    public readonly CraftingController CraftingController;
    private readonly List<LoggingFilterType> _notificationTypesFilters = [];

    public TrackingController(MainWindowViewModel mainWindowViewModel)
    {
        _mainWindowViewModel = mainWindowViewModel;
        ClusterController = new ClusterController(this, mainWindowViewModel);
        EntityController = new EntityController(this, mainWindowViewModel);
        DungeonController = new DungeonController(this, mainWindowViewModel);
        CombatController = new CombatController(this, mainWindowViewModel);
        LootController = new LootController(this, mainWindowViewModel);
        StatisticController = new StatisticController(this, mainWindowViewModel);
        TreasureController = new TreasureController(this, mainWindowViewModel);
        MailController = new MailController(this, mainWindowViewModel);
        MarketController = new MarketController(this, mainWindowViewModel);
        TradeController = new TradeController(this, mainWindowViewModel);
        VaultController = new VaultController(mainWindowViewModel);
        GatheringController = new GatheringController(this, mainWindowViewModel);
        MobKillController = new MobKillController(this);
        PartyController = new PartyController(this, mainWindowViewModel);
        GuildController = new GuildController(this, mainWindowViewModel);
        CraftingController = new CraftingController(this, mainWindowViewModel);
        LiveStatsTracker = new LiveStatsTracker(this, mainWindowViewModel);
    }

    #region Tracking

    public async Task InitTrackingAsync()
    {
        await StartTrackingAsync();

        _mainWindowViewModel.IsDamageMeterTrackingActive = SettingsController.CurrentSettings.IsDamageMeterTrackingActive;
        _mainWindowViewModel.LoggingBindings.IsTrackingPartyLootOnly = SettingsController.CurrentSettings.IsTrackingPartyLootOnly;
        _mainWindowViewModel.LoggingBindings.IsTrackingSilver = SettingsController.CurrentSettings.IsTrackingSilver;
        _mainWindowViewModel.LoggingBindings.IsTrackingFame = SettingsController.CurrentSettings.IsTrackingFame;
        _mainWindowViewModel.LoggingBindings.IsTrackingMobLoot = SettingsController.CurrentSettings.IsTrackingMobLoot;
        _mainWindowViewModel.LoggingBindings.IsTrackingPlayerLoot = SettingsController.CurrentSettings.IsTrackingPlayerLoot;
        _mainWindowViewModel.LoggingBindings.IsTrackingKill = SettingsController.CurrentSettings.IsTrackingKill;

        _mainWindowViewModel.LoggingBindings.GameLoggingCollectionView = CollectionViewSource.GetDefaultView(_mainWindowViewModel.LoggingBindings.TrackingNotifications) as ListCollectionView;
        if (_mainWindowViewModel.LoggingBindings?.GameLoggingCollectionView != null)
        {
            _mainWindowViewModel.LoggingBindings.GameLoggingCollectionView.Filter = IsNotificationVisible;
            _mainWindowViewModel.LoggingBindings.GameLoggingCollectionView.SortDescriptions.Add(new SortDescription(nameof(TrackingNotification.DateTime), ListSortDirection.Descending));
        }
    }

    public async Task StartTrackingAsync()
    {
        if (_networkManager?.IsAnySocketActive() ?? false)
        {
            return;
        }

        _networkManager = new NetworkManager(this);

        var provider = SettingsController.CurrentSettings.PacketProvider;

        if (provider == PacketProviderKind.Sockets
            && !global::StatisticsAnalysisTool.Core.ApplicationCore.IsAppStartedAsAdministrator())
        {
            _mainWindowViewModel.SetErrorBar(Visibility.Visible, LocalizationController.Translation("START_APPLICATION_AS_ADMINISTRATOR"));
            return;
        }

        try
        {
            _mainWindowViewModel.MainStatusBindings.SetGameDataDetected(false);

            ClusterController?.RegisterEvents();
            LootController?.RegisterEvents();
            TreasureController?.RegisterEvents();

            LiveStatsTracker.Start();

            var startResult = _networkManager.Start();
            if (!startResult.IsSuccessful)
            {
                var userMsg = LocalizationController.Translation("NO_LISTENING_ADAPTERS");
                Log.Warning("StartTracking failed | provider={Provider} | admin={IsAdmin} | msg={UserMsg}", provider, global::StatisticsAnalysisTool.Core.ApplicationCore.IsAppStartedAsAdministrator(), userMsg);
                _mainWindowViewModel.SetErrorBar(Visibility.Visible, userMsg);
                StopTracking();
                return;
            }

            _mainWindowViewModel.IsTrackingActive = true;
        }
        catch (Exception ex)
        {
            string userMsg = GetTrackingStartErrorMessage(ex);

            Log.Error(
                ex,
                "StartTracking failed | provider={Provider} | admin={IsAdmin} | msg={UserMsg}",
                provider,
                global::StatisticsAnalysisTool.Core.ApplicationCore.IsAppStartedAsAdministrator(),
                userMsg);

            _mainWindowViewModel.SetErrorBar(Visibility.Visible, userMsg, ex);

            try
            {
                StopTracking();
            }
            catch
            {
                // ignored
            }

            _mainWindowViewModel.IsTrackingActive = false;
        }
    }

    internal void NotifyGameDataDetected()
    {
        if (Application.Current?.Dispatcher?.CheckAccess() == true)
        {
            SetGameDataDetectedStatus();
            return;
        }

        _ = Application.Current?.Dispatcher?.BeginInvoke(SetGameDataDetectedStatus);
    }

    private void SetGameDataDetectedStatus()
    {
        if (!(_networkManager?.IsAnySocketActive() ?? false))
        {
            return;
        }

        _mainWindowViewModel.MainStatusBindings.SetGameDataDetected(true);
    }

    private static string GetTrackingStartErrorMessage(Exception ex)
    {
        if (ex is NoListeningAdaptersException)
        {
            return LocalizationController.Translation("NO_LISTENING_ADAPTERS");
        }

        if (ex is SocketException se)
        {
            return LocalizationController.FormatTranslation("ERR_SOCKET_FAILED_WITH_CODE", se.SocketErrorCode);
        }

        if (ex is UnauthorizedAccessException)
        {
            return LocalizationController.Translation("START_APPLICATION_AS_ADMINISTRATOR");
        }

        if (ex is DllNotFoundException d && (d.Message.Contains("wpcap", StringComparison.OrdinalIgnoreCase) || d.Message.Contains("npcap", StringComparison.OrdinalIgnoreCase)))
        {
            return LocalizationController.Translation("ERR_NPCAP_DLL_MISSING");
        }

        if (ex is TypeInitializationException { InnerException: DllNotFoundException inner } &&
            (inner.Message.Contains("wpcap", StringComparison.OrdinalIgnoreCase) ||
             inner.Message.Contains("npcap", StringComparison.OrdinalIgnoreCase)))
        {
            return LocalizationController.Translation("ERR_NPCAP_DLL_MISSING");
        }

        if (ex.GetType().Name.Equals("PcapException", StringComparison.OrdinalIgnoreCase))
        {
            return LocalizationController.Translation("ERR_NPCAP_OPEN_FAILED");
        }

        if (ex is InvalidOperationException)
        {
            return LocalizationController.Translation("ERR_CAPTURE_START_INVALID_OPERATION");
        }

        return LocalizationController.Translation("PACKET_HANDLER_ERROR_MESSAGE");
    }

    public void StopTracking()
    {
        if (!_mainWindowViewModel.IsTrackingActive && _networkManager is null)
        {
            return;
        }

        _networkManager?.Stop();
        _networkManager = null;

        LiveStatsTracker?.Stop();

        TreasureController.UnregisterEvents();
        LootController.UnregisterEvents();
        ClusterController.UnregisterEvents();

        _mainWindowViewModel.IsTrackingActive = false;

        Debug.Print("Stopped tracking");
    }

    public void PrepareForShutdown()
    {
        CancelLogoutDetection();
        StopTracking();
        DungeonController.PrepareShutdownSaveSnapshot();
    }

    public void BeginLogoutDetection()
    {
        CancelLogoutDetection();

        var cancellationTokenSource = new CancellationTokenSource();
        _logoutDetectionCancellationTokenSource = cancellationTokenSource;

        _ = DetectLogoutAsync(DateTime.UtcNow, cancellationTokenSource);
    }

    public void CancelLogoutDetection()
    {
        var cancellationTokenSource = _logoutDetectionCancellationTokenSource;
        _logoutDetectionCancellationTokenSource = null;

        if (cancellationTokenSource is null)
        {
            return;
        }

        cancellationTokenSource.Cancel();
    }

    private async Task DetectLogoutAsync(DateTime logoutStartUtc, CancellationTokenSource cancellationTokenSource)
    {
        var cancellationToken = cancellationTokenSource.Token;

        while (!cancellationToken.IsCancellationRequested)
        {
            var now = DateTime.UtcNow;
            if (CharacterLogoutRules.IsConfirmed(now, logoutStartUtc, GetLastServerPacketReceivedUtc()))
            {
                _mainWindowViewModel.MainStatusBindings.SetGameDataDetected(false);
                _mainWindowViewModel.MainStatusBindings.SetInGame(false);
                var statisticsSessionEnded = StatisticController.EndSession(now);
                await GatheringController.EndSessionAsync();
                if (ReferenceEquals(_logoutDetectionCancellationTokenSource, cancellationTokenSource))
                {
                    _logoutDetectionCancellationTokenSource = null;
                }

                if (statisticsSessionEnded)
                {
                    await StatisticController.SaveInFileAsync();
                }

                return;
            }

            await Task.Delay(TimeSpan.FromSeconds(1));
        }
    }

    private static DateTime GetLastServerPacketReceivedUtc()
    {
        if (!ServiceLocator.IsServiceInDictionary<AlbionServerDetectionService>())
        {
            return DateTime.MinValue;
        }

        return ServiceLocator.Resolve<AlbionServerDetectionService>().LastServerPacketReceivedUtc;
    }

    public async Task RestartTrackingAsync()
    {
        var wasTrackingActive = _mainWindowViewModel.IsTrackingActive;

        StopTracking();

        if (!wasTrackingActive)
        {
            return;
        }

        await StartTrackingAsync();
    }

    public async Task SaveDataAsync()
    {
        await GlobalSaveFanOut.SaveTrackingAsync(
            new Dictionary<TrackingSaveFeature, Func<Task>>
            {
                [TrackingSaveFeature.Vault] = () => VaultController.SaveInFileAsync(),
                [TrackingSaveFeature.Trade] = () => TradeController.SaveInFileAsync(),
                [TrackingSaveFeature.Treasure] = () => TreasureController.SaveInFileAsync(),
                [TrackingSaveFeature.Dashboard] = () => StatisticController.SaveInFileAsync(),
                [TrackingSaveFeature.Dungeons] = () => DungeonController.SaveInFileAsync(),
                [TrackingSaveFeature.Gathering] = () => GatheringController.SaveInFileAsync(),
                [TrackingSaveFeature.Guild] = () => GuildController.SaveInFileAsync(),
                [TrackingSaveFeature.Combat] = () => CombatController.SaveInFileAsync(),
                [TrackingSaveFeature.Market] = () => MarketController.SaveInFileAsync(),
                [TrackingSaveFeature.Crafting] = () => CraftingController.SaveInFileAsync(),
                [TrackingSaveFeature.Cluster] = () => ClusterController.SaveInFileAsync(),
                [TrackingSaveFeature.EstimatedMarketValue] = () => EstimatedMarketValueController.SaveInFileAsync()
            });
    }

    public async Task LoadDataAsync(
        Action<double, string> reportProgress = null,
        double progressStart = 0,
        double progressEnd = 100)
    {
        await TrackingLoadFanOut.LoadAsync(
            new Dictionary<TrackingLoadFeature, TrackingLoadTask>
            {
                [TrackingLoadFeature.EstimatedMarketValue] = new(Settings.Default.EstimatedMarketValueFileName, EstimatedMarketValueController.LoadFromFileAsync),
                [TrackingLoadFeature.Dashboard] = new("statistics-*.json", StatisticController.LoadFromFileAsync),
                [TrackingLoadFeature.Trade] = new(Settings.Default.TradesFileName, TradeController.LoadFromFileAsync),
                [TrackingLoadFeature.Treasure] = new(Settings.Default.TreasureStatsFileName, TreasureController.LoadFromFileAsync),
                [TrackingLoadFeature.Dungeons] = new(Settings.Default.DungeonRunsFileName, DungeonController.LoadDungeonFromFileAsync),
                [TrackingLoadFeature.Gathering] = new(Settings.Default.GatheringFileName, GatheringController.LoadFromFileAsync),
                [TrackingLoadFeature.Vault] = new(Settings.Default.VaultsFileName, VaultController.LoadFromFileAsync),
                [TrackingLoadFeature.Guild] = new(Settings.Default.GuildFileName, GuildController.LoadFromFileAsync),
                [TrackingLoadFeature.Combat] = new(Settings.Default.DamageMeterSnapshotsFileName, CombatController.LoadFromFileAsync),
                [TrackingLoadFeature.Market] = new(Settings.Default.MarketFileName, MarketController.LoadFromFileAsync),
                [TrackingLoadFeature.Cluster] = new(Settings.Default.MapHistoryFileName, ClusterController.LoadMapHistoryFromFileAsync),
                [TrackingLoadFeature.Crafting] = new("Craftings.json", CraftingController.LoadFromFileAsync)
            }, reportProgress, progressStart, progressEnd);
    }

    public bool ExistIndispensableInfos => ClusterController.CurrentCluster != null && EntityController.ExistLocalEntity();

    #endregion

    #region Notifications

    public async Task AddNotificationAsync(TrackingNotification item)
    {
        if (_mainWindowViewModel?.LoggingBindings?.IsLoggingTrackingActive != true)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(item.ClusterName))
        {
            item.SetClusterName(ClusterController.GetCurrentClusterDisplayName());
        }

        item.SetType();

        if (!IsTrackingAllowedByMainCharacter() && item.Type is LoggingFilterType.Fame or LoggingFilterType.Silver or LoggingFilterType.Faction)
        {
            return;
        }

        if (_mainWindowViewModel?.LoggingBindings?.TrackingNotifications == null)
        {
            return;
        }

        if (!_mainWindowViewModel.LoggingBindings.IsTrackingFame && item.Type == LoggingFilterType.Fame)
        {
            return;
        }

        if (!_mainWindowViewModel.LoggingBindings.IsTrackingSilver && item.Type == LoggingFilterType.Silver)
        {
            return;
        }

        if (!_mainWindowViewModel.LoggingBindings.IsTrackingKill && item.Type == LoggingFilterType.Kill)
        {
            return;
        }

        if (!_mainWindowViewModel.LoggingBindings.IsTrackingMobLoot && item.Fragment is OtherGrabbedLootNotificationFragment { IsLootedPlayerMob: true })
        {
            return;
        }

        await Application.Current.Dispatcher.InvokeAsync(delegate
        {
            _mainWindowViewModel?.LoggingBindings?.TrackingNotifications.Add(item);
        });

        _mainWindowViewModel?.LoggingBindings?.LootLoggerStats?.RecordNotification(item);

        await RemovesUnnecessaryNotificationsAsync();
    }

    private async Task RemovesUnnecessaryNotificationsAsync()
    {
        if (!IsRemovesUnnecessaryNotificationsActiveAllowed())
        {
            return;
        }

        _isRemovesUnnecessaryNotificationsActive = true;

        await Application.Current.Dispatcher.InvokeAsync(() =>
        {
            var notifications = _mainWindowViewModel?.LoggingBindings?.TrackingNotifications;
            if (notifications == null)
            {
                return;
            }

            while (notifications.Count > MaxNotifications)
            {
                notifications.RemoveAt(0);
            }
        });

        _isRemovesUnnecessaryNotificationsActive = false;
    }

    public async Task ClearNotificationsAsync()
    {
        await Application.Current.Dispatcher.InvokeAsync(() =>
        {
            _mainWindowViewModel?.LoggingBindings?.TrackingNotifications.Clear();
        });
    }

    public async Task NotificationUiFilteringAsync(string text = null)
    {
        try
        {
            _currentNotificationSearchText = text?.Trim() ?? string.Empty;

            await Application.Current.Dispatcher.InvokeAsync(() =>
            {
                var view = _mainWindowViewModel?.LoggingBindings?.GameLoggingCollectionView;
                if (view == null)
                {
                    return;
                }

                view.Refresh();
                _mainWindowViewModel?.LoggingBindings?.LootLoggerStats?.Refresh();
            });
        }
        catch (Exception)
        {
            // ignore
        }
    }

    private bool IsNotificationVisible(object item)
    {
        if (item is not TrackingNotification notification)
        {
            return false;
        }

        return MatchesNotificationFilters(notification)
               && (string.IsNullOrWhiteSpace(_currentNotificationSearchText)
                   || MatchesNotificationSearch(notification, _currentNotificationSearchText));
    }

    private bool MatchesNotificationFilters(TrackingNotification notification)
    {
        if (notification == null)
        {
            return false;
        }

        var isAllFilterSelected = _mainWindowViewModel?.LoggingBindings?.IsAllNotificationFilterSelected == true;

        return (isAllFilterSelected || (_notificationTypesFilters?.Contains(notification.Type) ?? false))
               && (isAllFilterSelected
                   || IsLootFromMobShown
                   || notification.Fragment is OtherGrabbedLootNotificationFragment { IsLootedPlayerMob: false } or not OtherGrabbedLootNotificationFragment);
    }

    private static bool MatchesNotificationSearch(TrackingNotification notification, string searchText)
    {
        if (notification?.Fragment == null || string.IsNullOrWhiteSpace(searchText))
        {
            return false;
        }

        return notification.Fragment switch
        {
            OtherGrabbedLootNotificationFragment fragment =>
                ContainsIgnoreCase(fragment.LootedByName, searchText)
                || ContainsIgnoreCase(fragment.LocalizedName, searchText)
                || ContainsIgnoreCase(fragment.LootedFromName, searchText),
            KillNotificationFragment fragment =>
                ContainsIgnoreCase(fragment.Died, searchText)
                || ContainsIgnoreCase(fragment.KilledBy, searchText),
            _ => false
        };
    }

    private static bool ContainsIgnoreCase(string source, string value)
    {
        return !string.IsNullOrEmpty(source)
               && !string.IsNullOrEmpty(value)
               && source.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    public void UpdateFilterType(LoggingFilterType notificationType, bool isSelected)
    {
        if (notificationType == LoggingFilterType.ShowLootFromMob)
        {
            IsLootFromMobShown = isSelected;
            SettingsController.CurrentSettings.IsLootFromMobShown = isSelected;
        }
        else if (isSelected && !_notificationTypesFilters.Exists(x => x == notificationType))
        {
            _notificationTypesFilters.Add(notificationType);
        }
        else if (!isSelected && _notificationTypesFilters.Exists(x => x == notificationType))
        {
            _notificationTypesFilters.Remove(notificationType);
        }

        UpdateLoggingFilterSettings(notificationType, isSelected);
        _ = NotificationUiFilteringAsync(_currentNotificationSearchText);
    }

    private static void UpdateLoggingFilterSettings(LoggingFilterType notificationType, bool isSelected)
    {
        switch (notificationType)
        {
            case LoggingFilterType.Fame:
                SettingsController.CurrentSettings.IsMainTrackerFilterFame = isSelected;
                break;
            case LoggingFilterType.Silver:
                SettingsController.CurrentSettings.IsMainTrackerFilterSilver = isSelected;
                break;
            case LoggingFilterType.Faction:
                SettingsController.CurrentSettings.IsMainTrackerFilterFaction = isSelected;
                break;
            case LoggingFilterType.EquipmentLoot:
                SettingsController.CurrentSettings.IsMainTrackerFilterEquipmentLoot = isSelected;
                break;
            case LoggingFilterType.ConsumableLoot:
                SettingsController.CurrentSettings.IsMainTrackerFilterConsumableLoot = isSelected;
                break;
            case LoggingFilterType.SimpleLoot:
                SettingsController.CurrentSettings.IsMainTrackerFilterSimpleLoot = isSelected;
                break;
            case LoggingFilterType.UnknownLoot:
                SettingsController.CurrentSettings.IsMainTrackerFilterUnknownLoot = isSelected;
                break;
            case LoggingFilterType.SeasonPoints:
                SettingsController.CurrentSettings.IsMainTrackerFilterSeasonPoints = isSelected;
                break;
            case LoggingFilterType.ShowLootFromMob:
                SettingsController.CurrentSettings.IsLootFromMobShown = isSelected;
                break;
            case LoggingFilterType.Kill:
                SettingsController.CurrentSettings.IsMainTrackerFilterKill = isSelected;
                break;
        }
    }

    public bool IsLootFromMobShown { get; set; }

    public bool IsKillTrackingEnabled => _mainWindowViewModel?.LoggingBindings?.IsTrackingKill ?? false;

    public bool IsLocalOrPartyEntity(long objectId)
    {
        var localEntity = EntityController.GetLocalEntity();
        if (localEntity?.Value?.ObjectId == objectId)
        {
            return true;
        }

        return EntityController.IsEntityInParty(objectId);
    }

    private static bool _isRemovesUnnecessaryNotificationsActive;
    private DateTime _lastRemovesUnnecessaryNotifications;

    private bool IsRemovesUnnecessaryNotificationsActiveAllowed(int waitTimeInSeconds = 1)
    {
        var currentDateTime = DateTime.UtcNow;
        var difference = currentDateTime.Subtract(_lastRemovesUnnecessaryNotifications);
        if (difference.Seconds >= waitTimeInSeconds && !_isRemovesUnnecessaryNotificationsActive)
        {
            _lastRemovesUnnecessaryNotifications = currentDateTime;
            return true;
        }

        return false;
    }

    public async Task ResetTrackingNotificationsAsync()
    {
        var dialog = new DialogWindow(LocalizationController.Translation("RESET_TRACKING_NOTIFICATIONS"), LocalizationController.Translation("SURE_YOU_WANT_TO_RESET_TRACKING_NOTIFICATIONS"));
        var dialogResult = dialog.ShowDialog();

        if (dialogResult is true)
        {
            await ClearNotificationsAsync()!;
            Application.Current.Dispatcher.Invoke(() => _mainWindowViewModel?.LoggingBindings?.TopLooters?.Clear());
            LootController?.ClearLootLogger();
        }
    }

    #endregion

    #region Specific character name tracking

    public bool IsTrackingAllowedByMainCharacter()
    {
        var localEntity = EntityController.GetLocalEntity();

        return StatisticsAnalysisTool.Network.Tracking.CharacterTrackingRules.IsAllowedByMainCharacter(
            localEntity?.Value?.Name, SettingsController.CurrentSettings.MainTrackingCharacterName);
    }

    #endregion

    #region Economy correlation

    private readonly DashboardEconomyCorrelator _economyCorrelation = new();

    public void SetUpcomingAwakenedWeaponAction(long buildingObjectId, long actionTicks, long costs)
        => _economyCorrelation.SetUpcomingAwakenedWeaponAction(buildingObjectId, actionTicks, costs);

    public void RerollItemTraitValueFinished(long userObjectId, long buildingObjectId, bool isProc)
        => _economyCorrelation.RerollItemTraitValueFinished(userObjectId, buildingObjectId, isProc);

    public void AwakenedWeaponActionFinished(long userObjectId, long buildingObjectId)
    {
        var result = _economyCorrelation.AwakenedWeaponActionFinished(userObjectId, buildingObjectId);
        if (result is null) return;
        StatisticController.AddAwakenedWeaponAction(result.Entries[0].Value,
            result.Entries.Any(x => x.ValueType == 16), result.Entries.Any(x => x.ValueType == 17));
    }

    public void SetUpcomingQualityReroll(IReadOnlyList<long> itemObjectIds, IReadOnlyList<int> itemQuantities,
        IReadOnlyList<ItemQuality> itemQualities, long costs)
        => _economyCorrelation.SetUpcomingQualityReroll(itemObjectIds, itemQuantities,
            itemQualities.Select(x => (int) x).ToArray(), costs);

    public void TrackEquipmentItem(DiscoveredItem item)
    {
        if (item is not null) _economyCorrelation.TrackEquipmentItem(new(item.ObjectId, item.Quantity, (int) item.Quality));
    }

    public void RemoveEquipmentItem(long itemObjectId) => _economyCorrelation.RemoveEquipmentItem(itemObjectId);

    public void QualityRerollFinished(IReadOnlyCollection<long> resultItemObjectIds, IReadOnlyCollection<long> sourceItemObjectIds)
    {
        var result = _economyCorrelation.QualityRerollFinished(resultItemObjectIds, sourceItemObjectIds);
        if (result is null) return;
        StatisticController.AddItemQualityReroll(result.Entries[0].Value,
            result.Entries.Where(x => x.ValueType == 13).ToDictionary(x => (ItemQuality) x.ItemQuality, x => x.ItemQuantity),
            result.Entries.Where(x => x.ValueType == 14).ToDictionary(x => (ItemQuality) x.ItemQuality, x => x.ItemQuantity));
    }

    #endregion

    #region Gear repairing

    private long _buildingObjectId = -1;
    private long _upcomingRepairCosts;

    public void RegisterBuilding(long buildingObjectId)
    {
        _buildingObjectId = buildingObjectId;
    }

    public void UnregisterBuilding(long buildingObjectId)
    {
        if (buildingObjectId != _buildingObjectId)
        {
            return;
        }

        _buildingObjectId = -1;
        _upcomingRepairCosts = 0;
    }

    public void SetUpcomingRepair(long buildingObjectId, long costs)
    {
        if (_buildingObjectId != buildingObjectId)
        {
            return;
        }

        _upcomingRepairCosts = costs;
    }

    public void RepairFinished(long userObjectId, long buildingObjectId)
    {
        if (EntityController.LocalUserData.UserObjectId != userObjectId || _upcomingRepairCosts <= 0 || _buildingObjectId != buildingObjectId)
        {
            return;
        }

        StatisticController?.AddValue(ValueType.RepairCosts, FixPoint.FromInternalValue(_upcomingRepairCosts).DoubleValue);
    }

    #endregion
}
