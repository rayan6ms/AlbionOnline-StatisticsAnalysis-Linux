namespace StatisticsAnalysisTool.Network.Tracking;

public enum AlbionServerLocation
{
    Unknown = 0,
    America = 1,
    Asia = 2,
    Europe = 3
}

public static class AlbionServerLocationResolver
{
    public static AlbionServerLocation FromSourceIp(string sourceIp)
    {
        if (string.IsNullOrWhiteSpace(sourceIp))
        {
            return AlbionServerLocation.Unknown;
        }

        if (sourceIp.StartsWith("5.188.125.", StringComparison.Ordinal))
        {
            return AlbionServerLocation.America;
        }

        if (sourceIp.StartsWith("5.45.187.", StringComparison.Ordinal))
        {
            return AlbionServerLocation.Asia;
        }

        return sourceIp.StartsWith("193.169.238.", StringComparison.Ordinal)
            ? AlbionServerLocation.Europe
            : AlbionServerLocation.Unknown;
    }
}

public sealed record TrackingPlayerIdentity(
    string CharacterName,
    AlbionServerLocation Server)
{
    public Guid? CharacterGuid { get; init; }
    public long? ObjectId { get; init; }
}
