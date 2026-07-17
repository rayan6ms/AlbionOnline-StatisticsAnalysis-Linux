// Complete frozen v10.0.3 Dashboard load/start bodies; neutral instance-owned hosts and explicit clock.
using StatisticsAnalysisTool.Models;
using StatisticsAnalysisTool.Enumerations;
namespace StatisticsAnalysisTool.WindowsContracts.TestsSupport;
public sealed class DashboardUserDataLoadReference
{
    private readonly object _syncRoot = new();
    private readonly StorageHost _sessionStorage = new();
    private readonly MainHost _mainWindowViewModel = new();
    private readonly TrackingHost _trackingController = new();
    private readonly PathHost AppDataPaths = new();
    private readonly ClockHost DateTime = new();
    private readonly LogHost Log = new();
    private DashboardStatistics _dashboardStatistics = new();
    private DashboardStatisticsAggregator _statisticsAggregator;
    private readonly Dictionary<Guid,long> _dirtySessionVersions = [];
    public Func<System.DateTime, Task<DashboardStatistics>> Load { set => _sessionStorage.Load = value; }
    public bool InGame { get => _mainWindowViewModel.MainStatusBindings.IsInGame; set => _mainWindowViewModel.MainStatusBindings.IsInGame = value; }
    public string Username { set => _trackingController.EntityController.LocalUserData.Username = value; }
    public ServerLocation Server { set => AppDataPaths.ActiveUserDataServerLocation = value; }
    public System.DateTime Now { set => DateTime.UtcNow = value; }
    public DashboardStatistics Statistics => _dashboardStatistics;
    public int LiveRestarts => _trackingController.LiveStatsTracker.Starts;
    public Action<string> Trace { get; set; } = _ => { };
    public async System.Threading.Tasks.Task LoadFromFileAsync()
    {
        var loadedStatistics = await _sessionStorage.LoadAsync(DateTime.UtcNow);

        lock (_syncRoot)
        {
            _dashboardStatistics = loadedStatistics;
            _statisticsAggregator = new DashboardStatisticsAggregator(loadedStatistics);
            _dirtySessionVersions.Clear();
        }

        if (_mainWindowViewModel.MainStatusBindings.IsInGame)
        {
            StartSession(_trackingController.EntityController.LocalUserData.Username ?? string.Empty);
        }
        else
        {
            RefreshDashboardSessionFilters();
        }

        UpdateRepairCostsUi();
        UpdateDailyChart(true);
    }
    public void StartSession(string characterName)
    {
        if (string.IsNullOrWhiteSpace(characterName) || !AppDataPaths.IsUserDataAvailable)
        {
            Log.Warning("Statistics session was not started because login metadata is incomplete. Character={Character}, Server={Server}", characterName, AppDataPaths.ActiveUserDataServerLocation);
            return;
        }

        var nowUtc = DateTime.UtcNow;
        var isNewSession = false;

        lock (_syncRoot)
        {
            var previousSessionId = _dashboardStatistics.GetActiveSession()?.Id;
            var session = _dashboardStatistics.StartSession(
                characterName,
                AppDataPaths.ActiveUserDataServerLocation,
                nowUtc);
            isNewSession = previousSessionId != session.Id;

            if (isNewSession)
            {
                MarkSessionDirtyInternal(session.Id);
            }
        }

        if (isNewSession)
        {
            _trackingController.LiveStatsTracker?.Reset();
            _trackingController.LiveStatsTracker?.Start();
            Log.Information("Statistics session started. Character={Character}, Server={Server}", characterName, AppDataPaths.ActiveUserDataServerLocation);
        }

        RefreshDashboardSessionFilters();
    }
    private void MarkSessionDirtyInternal(Guid id) => _dirtySessionVersions[id] = 1;
    private void RefreshDashboardSessionFilters() => Trace("filters");
    private void UpdateRepairCostsUi() => Trace("repair");
    private void UpdateDailyChart(bool force) => Trace("chart");
    private sealed class StorageHost { public Func<System.DateTime,Task<DashboardStatistics>> Load; public Task<DashboardStatistics> LoadAsync(System.DateTime now) => Load(now); }
    private sealed class MainHost { public readonly StatusHost MainStatusBindings = new(); }
    private sealed class StatusHost { public bool IsInGame; }
    private sealed class TrackingHost { public readonly EntityHost EntityController = new(); public readonly LiveHost LiveStatsTracker = new(); }
    private sealed class EntityHost { public readonly UserHost LocalUserData = new(); }
    private sealed class UserHost { public string Username; }
    private sealed class LiveHost { public int Starts; public void Reset() { } public void Start() => Starts++; }
    private sealed class PathHost { public bool IsUserDataAvailable => true; public ServerLocation ActiveUserDataServerLocation; }
    private sealed class ClockHost { public System.DateTime UtcNow; }
    private sealed class LogHost { public void Warning(string text, params object[] values) { } public void Information(string text, params object[] values) { } }
}
