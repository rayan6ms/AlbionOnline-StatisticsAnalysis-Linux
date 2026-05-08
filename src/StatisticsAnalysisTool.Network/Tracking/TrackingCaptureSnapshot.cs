namespace StatisticsAnalysisTool.Network.Tracking;

public sealed record TrackingCaptureSnapshot(
    long Packets,
    long UdpPackets,
    long PhotonCandidates,
    long ParserErrors);
