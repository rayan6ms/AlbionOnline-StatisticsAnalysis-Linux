// Frozen v10.0.3 caller, switch, dispatcher and party method bodies.
// Only the async-void event entry signature becomes Task for bounded fixtures;
// service/path/directory/dispatcher/logger hosts are neutral and instance-owned.
using StatisticsAnalysisTool.Enumerations;
namespace StatisticsAnalysisTool.WindowsContracts.TestsSupport;
public sealed class ServerUserDataCoordinatorReference
{
    private readonly SemaphoreSlim _syncLock = new(1, 1);
    private readonly DetectionHost _albionServerDetectionService = new();
    private readonly ViewHost _mainWindowViewModel = new();
    private readonly TrackingHost _trackingController = new();
    private readonly PathHost AppDataPaths = new();
    private readonly SaveHost CriticalData = new();
    private readonly DirectoryHost Directory = new();
    private readonly ApplicationHost Application = new();
    private readonly LogHost Log = new();
    public ServerLocation Active { get => AppDataPaths.ActiveUserDataServerLocation; set => AppDataPaths.ActiveUserDataServerLocation = value; }
    public Func<ServerLocation> Detected { set => _albionServerDetectionService.Detected = value; }
    public Action<ServerLocation> Select { set => AppDataPaths.OnSelect = value; }
    public Func<Task> Save { set => CriticalData.Save = value; }
    public Func<Task> Load { set => _mainWindowViewModel.Load = value; }
    public Func<Task> Reset { set => _trackingController.EntityController.Reset = value; }
    public Func<Task> AddLocal { set => _trackingController.EntityController.Add = value; }
    public Action Ensure { set => Directory.Ensure = value; }
    public Action<Exception> Failed { set => Log.Failed = value; }
    public Action Unavailable { set => Log.Unavailable = value; }
    public void Dispatcher(Func<Func<Task>, Task<Task>> dispatch) => Application.Current = new() { Dispatcher = new(dispatch) };
    public Task ApplyAsync(ServerLocation previous, ServerLocation current, bool force = false, bool party = false)
        => ApplyServerChangeAsync(previous, current, force, party);
    public Task DetectAsync(ServerLocation current) => AlbionServerDetectionService_ServerChanged(this, new() { CurrentServer = new() { ServerLocation = current } });
public async Task SyncCurrentServerAsync()
    {
        if (_albionServerDetectionService.CurrentServerLocation is not (ServerLocation.America or ServerLocation.Asia or ServerLocation.Europe))
        {
            return;
        }

        await ApplyServerChangeAsync(AppDataPaths.ActiveUserDataServerLocation, _albionServerDetectionService.CurrentServerLocation, true).ConfigureAwait(false);
    }

private async Task AlbionServerDetectionService_ServerChanged(object sender, AlbionServerChangedEventArgs e)
    {
        var previousServerLocation = AppDataPaths.ActiveUserDataServerLocation;
        var currentServerLocation = e.CurrentServer.ServerLocation;
        await ApplyServerChangeAsync(
            previousServerLocation,
            currentServerLocation,
            resetPartyAfterConfirmedServerDetection: IsServerSwitch(previousServerLocation, currentServerLocation)).ConfigureAwait(false);
    }

private async Task ApplyServerChangeAsync(
        ServerLocation previousServerLocation,
        ServerLocation currentServerLocation,
        bool forceLoadCurrentServer = false,
        bool resetPartyAfterConfirmedServerDetection = false)
    {
        await _syncLock.WaitAsync().ConfigureAwait(false);

        try
        {
            if (!IsKnownServerLocation(currentServerLocation))
            {
                Log.Debug(
                    "Keeping the active user data server while Albion server detection is unavailable. Active={ActiveServer}",
                    AppDataPaths.ActiveUserDataServerLocation);
                return;
            }

            if (previousServerLocation is ServerLocation.America or ServerLocation.Asia or ServerLocation.Europe
                && previousServerLocation != currentServerLocation)
            {
                AppDataPaths.SetActiveUserDataServer(previousServerLocation);
                Log.Information("Saving Albion user data before server switch. Server={Server}, Directory={Directory}", previousServerLocation, AppDataPaths.UserDataDirectory);
                await CriticalData.SaveUserDataAsync().ConfigureAwait(false);
            }

            AppDataPaths.SetActiveUserDataServer(currentServerLocation);

            Directory.CreateDirectory(AppDataPaths.UserDataDirectory);
            if (forceLoadCurrentServer || previousServerLocation != currentServerLocation)
            {
                await LoadCurrentServerUserDataAsync().ConfigureAwait(false);
            }

            if (resetPartyAfterConfirmedServerDetection)
            {
                await ResetPartyAfterConfirmedServerDetectionAsync(currentServerLocation).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Server user data switch failed. Previous={PreviousServer}, Current={CurrentServer}", previousServerLocation, currentServerLocation);
        }
        finally
        {
            _syncLock.Release();
        }
    }

private async Task LoadCurrentServerUserDataAsync()
    {
        if (Application.Current?.Dispatcher == null)
        {
            await _mainWindowViewModel.LoadUserDataForActiveServerAsync().ConfigureAwait(false);
            return;
        }

        var operation = Application.Current.Dispatcher.InvokeAsync(() => _mainWindowViewModel.LoadUserDataForActiveServerAsync());
        await operation.Task.Unwrap().ConfigureAwait(false);
    }

private async Task ResetPartyAfterConfirmedServerDetectionAsync(ServerLocation currentServerLocation)
    {
        if (!IsKnownServerLocation(currentServerLocation))
        {
            Log.Debug("Skipped party reset after Albion server update. Current={CurrentServer}", currentServerLocation);
            return;
        }

        Log.Information("Resetting party after confirmed Albion server detection. Current={CurrentServer}", currentServerLocation);
        await _trackingController.EntityController.ResetPartyMemberAsync().ConfigureAwait(false);
        await _trackingController.EntityController.AddLocalEntityToPartyAsync().ConfigureAwait(false);
    }

private static bool IsKnownServerLocation(ServerLocation serverLocation)
    {
        return serverLocation is ServerLocation.America or ServerLocation.Asia or ServerLocation.Europe;
    }

internal static bool IsServerSwitch(ServerLocation previousServerLocation, ServerLocation currentServerLocation)
    {
        return IsKnownServerLocation(previousServerLocation) && IsKnownServerLocation(currentServerLocation) && previousServerLocation != currentServerLocation;
    }
    private sealed class PathHost
    {
        public ServerLocation ActiveUserDataServerLocation;
        public string UserDataDirectory => ActiveUserDataServerLocation.ToString();
        public Action<ServerLocation> OnSelect = _ => { };
        public void SetActiveUserDataServer(ServerLocation server) { ActiveUserDataServerLocation = server; OnSelect(server); }
    }
    private sealed class DetectionHost { public Func<ServerLocation> Detected = () => ServerLocation.Unknown; public ServerLocation CurrentServerLocation => Detected(); }
    private sealed class AlbionServerInfo { public ServerLocation ServerLocation; }
    private sealed class AlbionServerChangedEventArgs { public AlbionServerInfo CurrentServer; }
    private sealed class SaveHost { public Func<Task> Save = () => Task.CompletedTask; public Task SaveUserDataAsync() => Save(); }
    private sealed class ViewHost { public Func<Task> Load = () => Task.CompletedTask; public Task LoadUserDataForActiveServerAsync() => Load(); }
    private sealed class TrackingHost { public readonly PartyHost EntityController = new(); }
    private sealed class PartyHost
    {
        public Func<Task> Reset = () => Task.CompletedTask, Add = () => Task.CompletedTask;
        public Task ResetPartyMemberAsync() => Reset();
        public Task AddLocalEntityToPartyAsync() => Add();
    }
    private sealed class DirectoryHost { public Action Ensure = () => { }; public void CreateDirectory(string path) => Ensure(); }
    private sealed class ApplicationHost { public CurrentApplication Current; }
    private sealed class CurrentApplication { public DispatcherHost Dispatcher; }
    private sealed class DispatcherHost(Func<Func<Task>, Task<Task>> dispatch)
    { public OperationHost InvokeAsync(Func<Task> callback) => new() { Task = dispatch(callback) }; }
    private sealed class OperationHost { public Task<Task> Task; }
    private sealed class LogHost
    {
        public Action<Exception> Failed = _ => { }; public Action Unavailable = () => { };
        public void Debug(string message, params object[] values) => Unavailable();
        public void Information(string message, params object[] values) { }
        public void Error(Exception ex, string message, params object[] values) => Failed(ex);
    }
}
