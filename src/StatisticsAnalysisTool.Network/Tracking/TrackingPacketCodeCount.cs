namespace StatisticsAnalysisTool.Network.Tracking;

public sealed record TrackingPacketCodeCount(short Code, long Count, string Name = null);
