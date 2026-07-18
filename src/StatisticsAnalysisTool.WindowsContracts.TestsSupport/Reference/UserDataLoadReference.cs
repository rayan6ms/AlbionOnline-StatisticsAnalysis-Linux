// Frozen complete v10.0.3 view-model user-data load body; neutral instance-owned hosts.
using StatisticsAnalysisTool.ApplicationCore.Tracking;
namespace StatisticsAnalysisTool.WindowsContracts.TestsSupport;
public sealed class UserDataLoadReference
{
    private readonly PathHost AppDataPaths;
    private readonly LogHost Log;
    private readonly SettingsHost Settings;
    private readonly FavoritesHost ItemController;
    private readonly AlertsHost AlertManager;
    private readonly ServiceHost ServiceLocator;
    private readonly PriceHost EstimatedMarketValueController;
    private readonly RefreshHost ItemsView;
    private readonly LoggingHost LoggingBindings;
    private readonly Action _reset;
    public UserDataLoadReference(UserDataLoadActions actions, UserDataLoadLabels labels)
    {
        AppDataPaths = new(actions.IsAvailable); Log = new(actions); Settings = new(labels);
        ItemController = new(actions.LoadFavorites); AlertManager = new(actions.StopAlerts, actions.LoadAlerts);
        ServiceLocator = new(actions.HasTracking, new(actions.LoadTracking));
        EstimatedMarketValueController = new(actions.BackfillPrices);
        ItemsView = new(actions.RefreshItems); LoggingBindings = new(actions.RefreshLogging); _reset = actions.ResetItems;
    }
    public async Task LoadUserDataForActiveServerAsync(
        Action<double, string> reportProgress = null,
        double progressStart = 0,
        double progressEnd = 100)
    {
        if (!AppDataPaths.IsUserDataAvailable)
        {
            Log.Debug("Skipped Albion user data load because no Albion server is active. Server={Server}, Directory={Directory}", AppDataPaths.ActiveUserDataServerLocation, AppDataPaths.UserDataDirectory);
            return;
        }

        Log.Information("Loading Albion user data. Server={Server}, Directory={Directory}", AppDataPaths.ActiveUserDataServerLocation, AppDataPaths.UserDataDirectory);

        const int totalTaskCount = 16;
        double GetProgress(int completedTaskCount) => progressStart + completedTaskCount / (double) totalTaskCount * (progressEnd - progressStart);

        ResetItemUserDataState();
        reportProgress?.Invoke(GetProgress(0), Settings.Default.FavoriteItemsFileName);
        await ItemController.SetFavoriteItemsFromLocalFileAsync();

        AlertManager.StopAllAlerts();
        reportProgress?.Invoke(GetProgress(1), Settings.Default.ActiveAlertsFileName);
        await AlertManager.LoadFromFileAsync();

        var trackingProgressStart = GetProgress(2);
        var trackingProgressEnd = GetProgress(15);
        if (ServiceLocator.IsServiceInDictionary<TrackingController>())
        {
            await ServiceLocator.Resolve<TrackingController>().LoadDataAsync(reportProgress, trackingProgressStart, trackingProgressEnd);
        }

        reportProgress?.Invoke(trackingProgressEnd, Settings.Default.EstimatedMarketValueFileName);
        await EstimatedMarketValueController.SetAllEstimatedMarketValuesToItemsAsync();
        ItemsView?.Refresh();
        LoggingBindings.RefreshLootComparatorSaves();
        Log.Information("Albion user data loaded. Server={Server}, Directory={Directory}", AppDataPaths.ActiveUserDataServerLocation, AppDataPaths.UserDataDirectory);
        reportProgress?.Invoke(progressEnd, Settings.Default.EstimatedMarketValueFileName);
    }
    private void ResetItemUserDataState() => _reset();
    private sealed class PathHost(Func<bool> available)
    { public bool IsUserDataAvailable => available(); public string ActiveUserDataServerLocation => "fixture"; public string UserDataDirectory => "fixture"; }
    private sealed class LogHost(UserDataLoadActions actions)
    {
        public void Debug(string text, params object[] values) => actions.Unavailable();
        public void Information(string text, params object[] values) { if (text.StartsWith("Loading")) actions.Loading(); else actions.Loaded(); }
    }
    private sealed class SettingsHost(UserDataLoadLabels labels)
    {
        public SettingsHost Default => this;
        public string FavoriteItemsFileName => labels.Favorites();
        public string ActiveAlertsFileName => labels.Alerts();
        public string EstimatedMarketValueFileName => labels.EstimatedMarketValue();
    }
    private sealed class FavoritesHost(Func<Task> load) { public Task SetFavoriteItemsFromLocalFileAsync() => load(); }
    private sealed class AlertsHost(Action stop, Func<Task> load) { public void StopAllAlerts() => stop(); public Task LoadFromFileAsync() => load(); }
    private sealed class TrackingController(Func<Action<double, string>, double, double, Task> load)
    { public Task LoadDataAsync(Action<double, string> report, double start, double end) => load(report, start, end); }
    private sealed class ServiceHost(Func<bool> has, TrackingController tracker)
    { public bool IsServiceInDictionary<T>() => has(); public T Resolve<T>() => (T)(object)tracker; }
    private sealed class PriceHost(Func<Task> load) { public Task SetAllEstimatedMarketValuesToItemsAsync() => load(); }
    private sealed class RefreshHost(Action refresh) { public void Refresh() => refresh(); }
    private sealed class LoggingHost(Action refresh) { public void RefreshLootComparatorSaves() => refresh(); }
}
