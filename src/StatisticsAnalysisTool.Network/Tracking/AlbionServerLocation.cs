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
    public static AlbionServerLocation FromIPv4Bytes(ReadOnlySpan<byte> ipv4)
    {
        if (ipv4.Length < 4)
        {
            return AlbionServerLocation.Unknown;
        }

        if ((ipv4[0] == 5 && ipv4[1] == 188 && ipv4[2] == 125)
            || (ipv4[0] == 85 && ipv4[1] == 234 && ipv4[2] == 70))
        {
            return AlbionServerLocation.America;
        }

        if (ipv4[0] == 5 && ipv4[1] == 45 && ipv4[2] == 187)
        {
            return AlbionServerLocation.Asia;
        }

        return ipv4[0] == 193 && ipv4[1] == 169 && ipv4[2] == 238
            ? AlbionServerLocation.Europe
            : AlbionServerLocation.Unknown;
    }

    public static AlbionServerLocation FromSourceIp(string sourceIp)
    {
        if (string.IsNullOrWhiteSpace(sourceIp))
        {
            return AlbionServerLocation.Unknown;
        }

        if (sourceIp.StartsWith("5.188.125.", StringComparison.Ordinal)
            || sourceIp.StartsWith("85.234.70.", StringComparison.Ordinal))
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
