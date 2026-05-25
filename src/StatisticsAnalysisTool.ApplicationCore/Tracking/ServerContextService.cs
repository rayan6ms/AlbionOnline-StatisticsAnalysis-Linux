using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.Tracking;

public sealed record ServerContext(
    AlbionServerLocation StartupDataServer,
    AlbionServerLocation DetectedServer,
    AlbionServerLocation ActiveDataServer);

public sealed record ServerContextTransition(
    ServerContext Previous,
    ServerContext Current)
{
    public bool DetectedServerChanged =>
        Previous.DetectedServer != Current.DetectedServer;

    public bool ActiveDataServerChanged =>
        Previous.ActiveDataServer != Current.ActiveDataServer;

    public bool ShouldRefreshServerBoundFeatures => DetectedServerChanged;
}

public sealed class ServerContextService
{
    public ServerContextService(AlbionServerLocation startupDataServer)
    {
        var normalized = NormalizeStartupServer(startupDataServer);
        Current = new ServerContext(
            normalized,
            AlbionServerLocation.Unknown,
            normalized);
    }

    public ServerContext Current { get; private set; }

    public ServerContextTransition? SelectStartupDataServer(
        AlbionServerLocation server)
    {
        if (!AlbionServerDetectionStateMachine.IsKnown(server))
        {
            throw new ArgumentOutOfRangeException(nameof(server));
        }

        var previous = Current;
        var active = Current.DetectedServer
            == AlbionServerLocation.Unknown
            ? server
            : Current.ActiveDataServer;
        Current = Current with
        {
            StartupDataServer = server,
            ActiveDataServer = active
        };
        return previous == Current
            ? null
            : new ServerContextTransition(previous, Current);
    }

    public ServerContextTransition? ObserveDetectedServer(
        AlbionServerLocation detected)
    {
        if (detected != AlbionServerLocation.Unknown
            && !AlbionServerDetectionStateMachine.IsKnown(detected))
        {
            throw new ArgumentOutOfRangeException(nameof(detected));
        }

        if (Current.DetectedServer == detected)
        {
            return null;
        }

        var previous = Current;
        Current = Current with
        {
            DetectedServer = detected,
            ActiveDataServer = detected
        };
        return new ServerContextTransition(previous, Current);
    }

    public static AlbionServerLocation NormalizeStartupServer(
        AlbionServerLocation server)
    {
        return AlbionServerDetectionStateMachine.IsKnown(server)
            ? server
            : AlbionServerLocation.Europe;
    }
}
