namespace StatisticsAnalysisTool.Network.Tracking;

/// <summary>
/// Successful cast completion, including an empty batch. Context is ownership/time/location
/// evidence only; its ItemIndex and Sequence are zero and it is never a Gathering row.
/// The legacy Gathering stream retains actual confirmed items exactly once.
/// </summary>
public sealed record TrackingFishingCompletion(long Sequence, long FirstGatheringSequence,
    int ItemCount, TrackingGatheringEvent Context);
