using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;
using static StatisticsAnalysisTool.Network.Tests.Application.CharacterCaptureFixtures;

namespace StatisticsAnalysisTool.Network.Tests.Application;

internal static class GatheringStorageFixtures
{
    internal static GatheringSessionRecordStore Store(DashboardStorageFixtures.DirectoryScope directory)
        => new(directory.Path, AlbionServerLocation.Europe);
    internal static GatheringSessionHost Host(IGatheringSessionRecordStore store,
        Func<int, GatheringItemContext?>? item = null, Func<string, TrackingGatheringEvent, long?>? price = null,
        Func<TrackingCharacterLifecycleEvent, bool?>? mapTrackingAllowed = null)
        => new(store, item ?? (index => new($"ITEM_{index}", index == 50 ? 7 : 11)),
            index => index == "STATIC" ? "DUNGEON_BLACK_6" : null, price, mapTrackingAllowed: mapTrackingAllowed);
    internal static GatheringSessionRow Row(long? timestamp = null, Guid? session = null) => new()
    {
        Timestamp = timestamp ?? Start.UtcTicks, SessionId = session ?? Guid.Parse("965f7bed-b59b-46f8-8a2b-11aaf607c5ca"),
        CharacterName = "Alice", UniqueItemName = "ITEM_50", GainedStandardAmount = 3,
        GainedBonusAmount = 1, GainedPremiumBonusAmount = 2, GainedFame = 7, MiningProcesses = 1,
        ClusterIndex = "1001", EstimatedMarketValueInternal = 120_000
    };
    internal static GatheringReplayStorageState State(IReadOnlyList<GatheringSessionRow> rows) => new()
    {
        Revision = Guid.NewGuid(), Server = AlbionServerLocation.Europe, NeedsReplayBaseline = rows.Count > 0,
        RowProofs = rows.Select(_ => new GatheringRowProof(Guid.NewGuid(), null, true, null, 0)).ToArray()
    };
}
