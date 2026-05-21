namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public enum TrackingSaveFeature
{
    Vault, Trade, Treasure, Dashboard, Dungeons, Gathering, Guild, Combat,
    Market, Crafting, Cluster, EstimatedMarketValue
}

/// <summary>Current WPF invocation order, followed by concurrent completion. No transaction or write guarantee.</summary>
public static class GlobalSaveFanOut
{
    public static IReadOnlyList<TrackingSaveFeature> TrackingOrder { get; } = Array.AsReadOnly(new[]
    {
        TrackingSaveFeature.Vault, TrackingSaveFeature.Trade, TrackingSaveFeature.Treasure,
        TrackingSaveFeature.Dashboard, TrackingSaveFeature.Dungeons, TrackingSaveFeature.Gathering,
        TrackingSaveFeature.Guild, TrackingSaveFeature.Combat, TrackingSaveFeature.Market,
        TrackingSaveFeature.Crafting, TrackingSaveFeature.Cluster, TrackingSaveFeature.EstimatedMarketValue
    });

    public static Task SaveTrackingAsync(IReadOnlyDictionary<TrackingSaveFeature, Func<Task>> saves)
    {
        RequireComplete(saves);
        return RunAsync(TrackingOrder.Select(feature => saves[feature]).ToArray());
    }

    internal static void RequireComplete<T>(IReadOnlyDictionary<TrackingSaveFeature, T> participants)
    {
        ArgumentNullException.ThrowIfNull(participants);
        if (participants.Count != TrackingOrder.Count || TrackingOrder.Any(x => !participants.ContainsKey(x) || participants[x] is null))
            throw new ArgumentException("Supply every current tracking save participant explicitly.", nameof(participants));
    }

    public static async Task RunAsync(params Func<Task>[] factories)
    {
        var tasks = new Task[factories.Length];
        // A synchronous invocation failure deliberately prevents later calls, just
        // as argument evaluation does in WPF. A faulted task does not stop invocation.
        for (var index = 0; index < factories.Length; index++) tasks[index] = factories[index]();
        await Task.WhenAll(tasks);
    }
}
