using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public sealed record ServerUserDataSwitchRequest(AlbionServerLocation Previous, AlbionServerLocation Current,
    bool ForceLoad = false, bool ResetParty = false);

public sealed record ServerUserDataSwitchActions(
    Action<AlbionServerLocation> SelectServer,
    Action<AlbionServerLocation> EnsureDirectory,
    Func<AlbionServerLocation, Task> SaveUserData,
    Func<AlbionServerLocation, Task> LoadUserData,
    Func<AlbionServerLocation, Task> ResetParty,
    Action DetectionUnavailable,
    Action<AlbionServerLocation> BeforePreviousSave);

/// <summary>Current WPF save/select/load/party sequence. The caller owns the switch lock, failure logging and source phases.</summary>
public static class ServerUserDataSwitchSequence
{
    public static bool IsKnown(AlbionServerLocation server)
        => server is AlbionServerLocation.America or AlbionServerLocation.Asia or AlbionServerLocation.Europe;
    public static bool IsSwitch(AlbionServerLocation previous, AlbionServerLocation current)
        => IsKnown(previous) && IsKnown(current) && previous != current;

    public static async Task<bool> ApplyAsync(ServerUserDataSwitchRequest request, ServerUserDataSwitchActions actions)
    {
        if (!IsKnown(request.Current)) { actions.DetectionUnavailable(); return false; }
        if (IsKnown(request.Previous) && request.Previous != request.Current)
        {
            actions.SelectServer(request.Previous);
            actions.BeforePreviousSave(request.Previous);
            await actions.SaveUserData(request.Previous).ConfigureAwait(false);
        }
        actions.SelectServer(request.Current);
        actions.EnsureDirectory(request.Current);
        if (request.ForceLoad || request.Previous != request.Current)
            await actions.LoadUserData(request.Current).ConfigureAwait(false);
        if (request.ResetParty) await actions.ResetParty(request.Current).ConfigureAwait(false);
        return true;
    }
}
