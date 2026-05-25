namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public enum TrackingLoadFeature
{
    EstimatedMarketValue, Dashboard, Trade, Treasure, Dungeons, Gathering,
    Vault, Guild, Combat, Market, Cluster, Crafting
}
public sealed record TrackingLoadTask(string Name, Func<Task> Load);

/// <summary>Current WPF load order, concurrent completion and finally progress. Preserve the caller's synchronization context.</summary>
public static class TrackingLoadFanOut
{
    public static IReadOnlyList<TrackingLoadFeature> Order { get; } = Array.AsReadOnly(Enum.GetValues<TrackingLoadFeature>());
    internal static void RequireComplete<T>(IReadOnlyDictionary<TrackingLoadFeature, T> participants)
    {
        ArgumentNullException.ThrowIfNull(participants);
        if (participants.Count != Order.Count || Order.Any(x => !participants.ContainsKey(x) || participants[x] is null))
            throw new ArgumentException("Supply every current tracking load participant explicitly.", nameof(participants));
    }
    public static async Task LoadAsync(IReadOnlyDictionary<TrackingLoadFeature, TrackingLoadTask> participants,
        Action<double, string>? reportProgress = null, double progressStart = 0, double progressEnd = 100)
    {
        RequireComplete(participants);
        var factories = Order.Select(x => participants[x]).ToArray();
        var active = factories.Select(x => x.Name).ToList();
        var completed = 0; var sync = new object();
        reportProgress?.Invoke(progressStart, active[0]);
        async Task LoadAndReport(TrackingLoadTask task)
        {
            try { await task.Load(); }
            finally
            {
                string name; double progress;
                lock (sync)
                {
                    active.Remove(task.Name); completed++;
                    name = active.FirstOrDefault() ?? task.Name;
                    progress = progressStart + completed / (double)factories.Length * (progressEnd - progressStart);
                }
                reportProgress?.Invoke(progress, name);
            }
        }
        // Synchronous factory exceptions become faults of the async wrapper;
        // every later wrapper still starts. Progress callbacks run outside the lock.
        await Task.WhenAll(factories.Select(LoadAndReport));
    }
}

public sealed record UserDataLoadLabels(Func<string> Favorites, Func<string> Alerts, Func<string> EstimatedMarketValue);
public sealed record UserDataLoadActions(
    Func<bool> IsAvailable, Action Unavailable, Action Loading,
    Action ResetItems, Func<Task> LoadFavorites, Action StopAlerts, Func<Task> LoadAlerts,
    Func<bool> HasTracking, Func<Action<double, string>?, double, double, Task> LoadTracking,
    Func<Task> BackfillPrices, Action RefreshItems, Action RefreshLogging, Action Loaded);

/// <summary>Current sixteen-step WPF workflow. Exceptions propagate; completed phases are not rolled back.</summary>
public static class UserDataLoadSequence
{
    public static async Task<bool> LoadAsync(UserDataLoadActions actions, UserDataLoadLabels labels,
        Action<double, string>? reportProgress = null, double progressStart = 0, double progressEnd = 100)
    {
        if (!actions.IsAvailable()) { actions.Unavailable(); return false; }
        actions.Loading();
        double Progress(int count) => progressStart + count / 16d * (progressEnd - progressStart);
        actions.ResetItems(); reportProgress?.Invoke(Progress(0), labels.Favorites());
        await actions.LoadFavorites();
        actions.StopAlerts(); reportProgress?.Invoke(Progress(1), labels.Alerts());
        await actions.LoadAlerts();
        if (actions.HasTracking()) await actions.LoadTracking(reportProgress, Progress(2), Progress(15));
        reportProgress?.Invoke(Progress(15), labels.EstimatedMarketValue());
        await actions.BackfillPrices(); actions.RefreshItems(); actions.RefreshLogging(); actions.Loaded();
        reportProgress?.Invoke(progressEnd, labels.EstimatedMarketValue());
        return true;
    }
}
