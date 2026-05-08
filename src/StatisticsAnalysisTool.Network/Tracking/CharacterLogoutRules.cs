namespace StatisticsAnalysisTool.Network.Tracking;

/// <summary>Current WPF confirmation thresholds; clocks and cancellation belong to the host.</summary>
public static class CharacterLogoutRules
{
    public static readonly TimeSpan MinimumDuration = TimeSpan.FromSeconds(8);
    public static readonly TimeSpan ServerSilenceDuration = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan MaximumWaitDuration = TimeSpan.FromSeconds(35);

    public static bool IsConfirmed(DateTime nowUtc, DateTime startedAtUtc, DateTime lastServerPacketUtc)
    {
        var elapsed = nowUtc - startedAtUtc;
        return elapsed >= MaximumWaitDuration
               || elapsed >= MinimumDuration
               && (lastServerPacketUtc <= startedAtUtc || nowUtc - lastServerPacketUtc >= ServerSilenceDuration);
    }
}
