using System.Text.Json;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Items;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network;
using StatisticsAnalysisTool.Network.Tracking;
using static StatisticsAnalysisTool.Network.Tests.Application.CurrentEstimatedPriceAcquisitionTests;
using static StatisticsAnalysisTool.Network.Tests.Application.CurrentEstimatedPriceContractTests;
using static StatisticsAnalysisTool.Network.Tests.Application.CurrentEstimatedPriceIngressTests;
using static StatisticsAnalysisTool.Network.Tests.Application.CurrentEstimatedPriceReplayTests;
using static StatisticsAnalysisTool.Network.Tests.Application.CurrentItemFavoritesContractTests;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class CurrentGatheringPriceTimelineTests
{
    private sealed class TimelineFixture : IDisposable
    {
        private readonly DashboardStorageFixtures.DirectoryScope _directory = new();
        internal readonly IsolatedServerUserDataPaths Paths;
        internal readonly ItemCatalogEntry[] Entries;
        internal readonly CurrentGatheringPriceTimeline Timeline;
        internal readonly List<string> Trace = [];
        internal bool Ready = true, Allowed = true;
        internal Func<TrackingCurrentEstimatedPriceEvent, string?>? FaultFor;
        internal DateTime Clock = Now;
        internal int ClockReads;

        internal TimelineFixture(params (string? Name, int Index)[] entries)
            : this(null, CurrentGatheringPriceTimeline.DefaultMaximumRetainedMutations, entries) { }

        internal TimelineFixture(int maxRetainedMutations, params (string? Name, int Index)[] entries)
            : this(null, maxRetainedMutations, entries) { }

        internal TimelineFixture(IsolatedServerUserDataPaths? paths, int maxRetainedMutations, params (string? Name, int Index)[] entries)
        {
            Paths = paths ?? new(_directory.Path);
            Entries = (entries.Length == 0 ? [("WOOD", 50), ("FISH", 51)] : entries).Select(x => Entry(x.Name, x.Index)).ToArray();
            Timeline = new(Paths, AlbionServerLocation.Europe, Entries, () => Ready, Phases(), maxRetainedMutations);
        }

        internal CurrentPriceAcquisitionPhases Phases() => new(
            e => { Trace.Add($"policy:{e.Sequence}"); Fail(e, "policy"); return Allowed; },
            (e, _) => { Trace.Add($"vault:{e.Sequence}"); Fail(e, "vault"); },
            (e, _, _) => { Trace.Add($"equipment:{e.Sequence}"); Fail(e, "equipment"); },
            () => { Trace.Add("clock"); ClockReads++; if (FaultFor?.Invoke(null!) == "clock") throw new IOException("clock"); return Clock; });

        private void Fail(TrackingCurrentEstimatedPriceEvent e, string phase)
        {
            if (FaultFor?.Invoke(e) == phase) throw new IOException(phase);
        }

        public void Dispose() => _directory.Dispose();
    }

    private static void AddHarvest(CharacterCaptureFixtures capture, long resource = 20, int item = 50, DateTimeOffset? at = null)
    {
        var t = at ?? capture.Next();
        capture.Add(4, (short)EventCodes.HarvestFinished,
            new() { [0] = 100L, [3] = resource, [4] = item, [5] = 3 }, t, t);
    }

    private static void AddPrice(CharacterCaptureFixtures capture, int index, long value, EventCodes family = EventCodes.NewSimpleItem,
        int? quality = null, bool shiftedEquipment = false, DateTimeOffset? at = null)
    {
        var p = new Dictionary<byte, object> { [0] = 800L, [1] = index, [4] = value };
        if (family == EventCodes.NewEquipmentItem)
        {
            if (shiftedEquipment) { p[6] = "Crafter"; p[7] = quality ?? 1; }
            else p[6] = quality ?? 1;
        }
        var t = at ?? capture.Next();
        capture.Add(4, (short)family, p, t, t);
    }

    private static void AddFishCatch(CharacterCaptureFixtures capture, int fishIndex, long? priceOnDiscover, int qty = 2,
        bool emitCancel = true, bool succeed = true)
    {
        var t1 = capture.Next(); capture.Add(2, (short)OperationCodes.FishingStart, new() { [0] = 700L, [2] = 99 }, t1, t1);
        var t2 = capture.Next(); capture.Add(2, (short)OperationCodes.FishingCatch, new() { [0] = 900L }, t2, t2);
        if (fishIndex > 0)
        {
            var t3 = capture.Next();
            capture.Add(4, (short)EventCodes.NewSimpleItem, new() { [0] = 600L, [1] = fishIndex, [4] = priceOnDiscover ?? 0L }, t3, t3);
            var t4 = capture.Next();
            capture.Add(4, (short)EventCodes.RewardGranted, new() { [1] = fishIndex, [3] = qty }, t4, t4);
        }
        var t5 = capture.Next(); capture.Add(2, (short)OperationCodes.FishingFinish, new() { [1] = succeed }, t5, t5);
        if (emitCancel) { var t6 = capture.Next(); capture.Add(2, (short)OperationCodes.FishingCancel, [], t6, t6); }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task SameSnapshotInterleaving_EnforcesPreCaptureSeedHarvestAndFishingCompletionBarriers(bool encoded)
    {
        using var pre = new Fixture(("WOOD", 50), ("FISH", 51));
        var seedWood = Event() with { Input = Event().Input with { Item = Event().Input.Item! with { ItemIndex = 50, MarketValueInternal = 111_111 } } };
        await pre.Owner.AcquireAsync(Snapshot(seedWood));
        var seed = await pre.Owner.SealForTimelineAsync(Target);

        using var f = new TimelineFixture(pre.Paths, CurrentGatheringPriceTimeline.DefaultMaximumRetainedMutations, ("WOOD", 50), ("FISH", 51));
        var timeline = await CurrentGatheringPriceTimeline.FromSeedAsync(f.Paths, f.Entries, () => f.Ready, f.Phases(), seed);
        using var dir = new DashboardStorageFixtures.DirectoryScope();
        var store = GatheringStorageFixtures.Store(dir);
        var host = new GatheringSessionHost(store, index => new(index == 50 ? "WOOD" : "FISH", 7), _ => null, currentPriceProvider: timeline);
        await host.LoadAsync(Target.UtcDateTime);

        var capture = new CharacterCaptureFixtures(encoded: encoded) { CaptureStartedAt = Target };
        capture.Join(at: Target.AddSeconds(1));
        // Harvest #1 before any within-capture price update -> uses sealed pre-capture seed (111_111).
        AddHarvest(capture, at: Target.AddSeconds(2), resource: 20, item: 50);
        // Within-capture price update for WOOD -> 222_222.
        AddPrice(capture, 50, 222_222, at: Target.AddSeconds(3));
        // Harvest #2 (new resource object) -> sees 222_222; Harvest #1 remains frozen at 111_111.
        AddHarvest(capture, at: Target.AddSeconds(4), resource: 21, item: 50);
        // Later price update for WOOD -> 999_999 (after Harvest #2 -> must NOT leak backwards).
        AddPrice(capture, 50, 999_999, at: Target.AddSeconds(5));
        // Fishing cast discovers FISH at 456_789 before FishingCancel completion barrier, then FISH updates to 888_888 afterwards.
        AddFishCatch(capture, 51, 456_789);
        AddPrice(capture, 51, 888_888, at: Target.AddSeconds(20));

        var snapshot = capture.Snapshot();
        var acquire = await timeline.AcquireAsync(snapshot);
        acquire.Disposition.Should().Be(CurrentPriceReplayDisposition.Applied);
        acquire.Observed.Should().Be(4);
        acquire.Checkpoint.Gaps.Should().Be(CurrentPriceReplayGap.None);

        await host.ApplyAsync(snapshot);
        host.Current.HasIncompleteContext.Should().BeFalse();
        host.Current.Rows.Should().HaveCount(3);
        host.Current.Rows[0].EstimatedMarketValueInternal.Should().Be(111_111);
        host.Current.Rows[1].EstimatedMarketValueInternal.Should().Be(222_222);
        host.Current.Rows[2].HasBeenFished.Should().BeTrue();
        host.Current.Rows[2].EstimatedMarketValueInternal.Should().Be(456_789);

        // Legacy price checkpoint remains untouched when bound to the current witnessed timeline.
        var stored = (await store.LoadAsync()).State!;
        stored.Prices.Values.Should().BeEmpty();
        stored.Prices.LastSequence.Should().Be(0);
    }

    [TestCaseSource(typeof(CurrentEstimatedPriceIngressTests), nameof(Families))]
    public async Task AllSevenCurrentFamilies_IncludingSiegeBannerAndShiftedEquipment_ValueSubsequentHarvests(EventCodes family)
    {
        using var f = new TimelineFixture(("ITEM", 50));
        using var dir = new DashboardStorageFixtures.DirectoryScope();
        var host = new GatheringSessionHost(GatheringStorageFixtures.Store(dir), _ => new("ITEM", 7), _ => null, currentPriceProvider: f.Timeline);
        await host.LoadAsync(Target.UtcDateTime);

        var capture = new CharacterCaptureFixtures { CaptureStartedAt = Target };
        capture.Join(at: Target.AddSeconds(1));
        AddPrice(capture, 50, 345_678, family: family, quality: family == EventCodes.NewEquipmentItem ? 2 : null,
            shiftedEquipment: family == EventCodes.NewEquipmentItem, at: Target.AddSeconds(2));
        AddHarvest(capture, at: Target.AddSeconds(3), resource: 20, item: 50);

        var snapshot = capture.Snapshot();
        var result = await f.Timeline.AcquireAsync(snapshot);
        result.Observed.Should().Be(1);
        await host.ApplyAsync(snapshot);
        host.Current.HasIncompleteContext.Should().BeFalse();
        host.Current.Rows.Single().EstimatedMarketValueInternal.Should().Be(345_678);
    }

    [Test]
    public async Task DuplicateNameAssignments_MatchExactWpfIndexVsUniqueNameBackfillAndNeverLeakLegacyHelperPrices()
    {
        // ("DUP", 50) is ordinal 0; ("DUP", 51) is ordinal 1.
        // Native Observe(51) assigns Resolve("DUP") -> ordinal 0, leaving ordinal 1 with null EstimatedMarketValues.
        using var f = new TimelineFixture(("DUP", 50), ("DUP", 51));
        using var dir = new DashboardStorageFixtures.DirectoryScope();
        var host = new GatheringSessionHost(GatheringStorageFixtures.Store(dir), _ => new("DUP", 7), _ => null, currentPriceProvider: f.Timeline);
        await host.LoadAsync(Target.UtcDateTime);

        var capture = new CharacterCaptureFixtures { CaptureStartedAt = Target };
        capture.Join(at: Target.AddSeconds(1));
        AddPrice(capture, 51, 250_000, at: Target.AddSeconds(2));
        // New harvest of index 51 -> GetItemByIndex(51) is ordinal 1 -> unassigned -> 0!
        // Note: legacy helper ALSO saw item 51 = 250_000 and stamped evt.EstimatedMarketValueInternal = 250_000,
        // proving the timeline-bound host does NOT leak legacy helper prices!
        AddHarvest(capture, at: Target.AddSeconds(3), resource: 20, item: 51);
        var snap1 = capture.Snapshot();
        snap1.GatheringEvents.Single().EstimatedMarketValueInternal.Should().Be(250_000);
        await f.Timeline.AcquireAsync(snap1);
        await host.ApplyAsync(snap1);
        host.Current.HasIncompleteContext.Should().BeFalse();
        host.Current.Rows.Single().EstimatedMarketValueInternal.Should().Be(0);

        // Second harvest of the SAME open object (price / 10_000 <= 0) -> backfill via GetItemByUniqueName("DUP")
        // resolves ordinal 0, which HAS the assigned list -> backfills 250_000!
        AddHarvest(capture, at: Target.AddSeconds(4), resource: 20, item: 51);
        // Third harvest after a later price update -> already positive (> 0 integer), stays frozen at 250_000!
        AddPrice(capture, 51, 900_000, at: Target.AddSeconds(5));
        AddHarvest(capture, at: Target.AddSeconds(6), resource: 20, item: 51);
        var snap2 = capture.Snapshot();
        await f.Timeline.AcquireAsync(snap2);
        await host.ApplyAsync(snap2);
        host.Current.HasIncompleteContext.Should().BeFalse();
        var row = host.Current.Rows.Single();
        row.EstimatedMarketValueInternal.Should().Be(250_000);
        row.MiningProcesses.Should().Be(3);
    }

    [Test]
    public async Task FractionalZeroIntegerValueTriggersBackfillWhileExactBaseAliasPrecedenceMatchesWpf()
    {
        // ("RES@1", 50) first, ("RES", 51) second -> Resolve("RES") prefers exact ("RES", 51).
        using var exact = new TimelineFixture(("RES@1", 50), ("RES", 51));
        using var dir1 = new DashboardStorageFixtures.DirectoryScope();
        var host1 = new GatheringSessionHost(GatheringStorageFixtures.Store(dir1),
            i => new(i == 50 ? "RES@1" : "RES", 7), _ => null, currentPriceProvider: exact.Timeline);
        await host1.LoadAsync(Target.UtcDateTime);
        var c1 = new CharacterCaptureFixtures { CaptureStartedAt = Target };
        c1.Join(at: Target.AddSeconds(1));
        AddPrice(c1, 50, 777_000, at: Target.AddSeconds(2));
        AddPrice(c1, 51, 9_999, at: Target.AddSeconds(3)); // fractional (< 10_000 => IntegerValue == 0)
        AddHarvest(c1, at: Target.AddSeconds(4), resource: 20, item: 51);
        AddPrice(c1, 51, 10_000, at: Target.AddSeconds(5)); // integer == 1
        AddHarvest(c1, at: Target.AddSeconds(6), resource: 20, item: 51); // backfills from exact ("RES", 51) -> 10_000
        AddPrice(c1, 51, 555_000, at: Target.AddSeconds(7));
        AddHarvest(c1, at: Target.AddSeconds(8), resource: 20, item: 51); // 10_000 / 10_000 == 1 > 0 -> stays frozen!
        var s1 = c1.Snapshot();
        await exact.Timeline.AcquireAsync(s1);
        await host1.ApplyAsync(s1);
        host1.Current.Rows.Single().EstimatedMarketValueInternal.Should().Be(10_000);

        // Without exact "RES", ("RES@1", 50) is matched by base-name alias for backfill of a "RES" row.
        using var alias = new TimelineFixture(("RES@1", 50), ("RES@2", 51));
        using var dir2 = new DashboardStorageFixtures.DirectoryScope();
        var host2 = new GatheringSessionHost(GatheringStorageFixtures.Store(dir2),
            i => new(i == 50 ? "RES@1" : "RES", 7), _ => null, currentPriceProvider: alias.Timeline);
        await host2.LoadAsync(Target.UtcDateTime);
        var c2 = new CharacterCaptureFixtures { CaptureStartedAt = Target };
        c2.Join(at: Target.AddSeconds(1));
        AddHarvest(c2, at: Target.AddSeconds(2), resource: 20, item: 52); // index 52 not in price catalog -> incomplete & 0
        var s2a = c2.Snapshot();
        await alias.Timeline.AcquireAsync(s2a);
        await host2.ApplyAsync(s2a);
        host2.Current.HasIncompleteContext.Should().BeTrue();
        host2.Current.Rows.Single().EstimatedMarketValueInternal.Should().Be(0);

        AddPrice(c2, 50, 333_000, at: Target.AddSeconds(3));
        AddHarvest(c2, at: Target.AddSeconds(4), resource: 20, item: 52); // backfill Resolve("RES") -> base alias ordinal 0 ("RES@1")!
        var s2b = c2.Snapshot();
        await alias.Timeline.AcquireAsync(s2b);
        await host2.ApplyAsync(s2b);
        host2.Current.Rows.Single().EstimatedMarketValueInternal.Should().Be(333_000);
    }

    [Test]
    public async Task TimelineSeedPreservesDistinctDuplicateNameAssignmentsAndSharedReferenceMutationsAcrossCapture()
    {
        // Prefix capture has duplicate names ("DUP", 50) and ("DUP", 51) with distinct assignments (0 and null).
        using var pre = new Fixture(("DUP", 50), ("DUP", 51));
        var e = Event() with { Input = Event().Input with { Item = Event().Input.Item! with { ItemIndex = 50, MarketValueInternal = 123_000 } } };
        await pre.Owner.AcquireAsync(Snapshot(e));
        // Legacy name-keyed baseline rejects this, whereas SealForTimelineAsync preserves per-ordinal assignments!
        var seed = await pre.Owner.SealForTimelineAsync(Target);
        seed.Source.ItemAssignments!.Select(x => x.ValueOrdinal).Should().Equal(0, null);

        using var f = new TimelineFixture(pre.Paths, CurrentGatheringPriceTimeline.DefaultMaximumRetainedMutations, ("DUP", 50), ("DUP", 51));
        var timeline = await CurrentGatheringPriceTimeline.FromSeedAsync(f.Paths, f.Entries, () => f.Ready, f.Phases(), seed);
        var capture = new CharacterCaptureFixtures { CaptureStartedAt = Target };
        capture.Join(at: Target.AddSeconds(1));
        var snap = capture.Snapshot();
        await timeline.AcquireAsync(snap);
        timeline.ResolveForNewItem(Target, snap.LatestCaptureSequence!.Value, 50).Should().Be(123_000);
        timeline.ResolveForNewItem(Target, snap.LatestCaptureSequence.Value, 51).Should().Be(0);
        timeline.ResolveForBackfill(Target, snap.LatestCaptureSequence.Value, "DUP").Should().Be(123_000);

        // Shared list reference restored via paired recovery: an in-place update to ValueOrdinal 0 updates BOTH ordinals!
        var rec = await timeline.CaptureRecoveryAsync();
        rec = rec with { BaseItemAssignments = [new(0, 0), new(1, 0)] };
        using var shared = new TimelineFixture(pre.Paths, CurrentGatheringPriceTimeline.DefaultMaximumRetainedMutations, ("DUP", 50), ("DUP", 51));
        await shared.Timeline.RestoreRecoveryAsync(rec);
        AddPrice(capture, 50, 444_000, at: Target.AddSeconds(2));
        var snap2 = capture.Snapshot();
        await shared.Timeline.AcquireAsync(snap2);
        shared.Timeline.ResolveForNewItem(Target, snap2.LatestCaptureSequence!.Value, 50).Should().Be(444_000);
        shared.Timeline.ResolveForNewItem(Target, snap2.LatestCaptureSequence.Value, 51).Should().Be(444_000);
    }

    [Test]
    public async Task PrerequisiteFailureMidSnapshot_GatesUnwitnessedBarriersUntilRetryWithoutReexecutingFailedAttempt()
    {
        using var f = new TimelineFixture(("WOOD", 50));
        f.FaultFor = e => e?.Sequence == 2 ? "vault" : null;
        var capture = new CharacterCaptureFixtures { CaptureStartedAt = Target };
        capture.Join(at: Target.AddSeconds(1));
        AddPrice(capture, 50, 100_000, at: Target.AddSeconds(2)); // seq 1, cap 2
        AddHarvest(capture, at: Target.AddSeconds(3), resource: 20, item: 50); // cap 3
        AddPrice(capture, 50, 500_000, at: Target.AddSeconds(4)); // seq 2, cap 4 -> vault throws!
        AddHarvest(capture, at: Target.AddSeconds(5), resource: 21, item: 50); // cap 5
        AddPrice(capture, 50, 700_000, at: Target.AddSeconds(6)); // seq 3, cap 6

        var snapshot = capture.Snapshot();
        var capH1 = snapshot.GatheringEvents[0].CaptureSequence!.Value;
        var capP2 = snapshot.CurrentEstimatedPriceEvents[1].CaptureSequence;
        var capH2 = snapshot.GatheringEvents[1].CaptureSequence!.Value;

        Func<Task> run = () => f.Timeline.AcquireAsync(snapshot);
        await run.Should().ThrowAsync<IOException>();
        f.Timeline.WitnessedThroughCaptureSequence.Should().Be(capP2);
        // Before retry: H1 (<= capP2) is certified; H2 (> capP2) is not yet witnessed!
        f.Timeline.ResolveForNewItem(Target, capH1, 50).Should().Be(100_000);
        f.Timeline.ResolveForNewItem(Target, capH2, 50).Should().BeNull();
        f.Timeline.IsIncompleteFor(Target, capH2).Should().BeTrue();

        // Retry completes remaining snapshot without re-executing failed seq 2 (which stays NotCalled).
        f.FaultFor = null;
        var retry = await f.Timeline.AcquireAsync(snapshot);
        retry.Disposition.Should().Be(CurrentPriceReplayDisposition.Applied);
        retry.Observed.Should().Be(1); // only seq 3
        f.Timeline.Attempts.Count(x => x.Event.Sequence == 2).Should().Be(1);
        f.Timeline.Attempts.Single(x => x.Event.Sequence == 2).Outcome.Should().Be(CurrentPriceAcquiredOutcome.NotCalled);
        // Now H2 resolves cleanly to 100_000 (seq 2 failed and did NOT mutate; seq 3 is AFTER H2!).
        f.Timeline.ResolveForNewItem(Target, capH2, 50).Should().Be(100_000);
        f.Timeline.ResolveForNewItem(Target, snapshot.LatestCaptureSequence!.Value, 50).Should().Be(700_000);
    }

    [TestCase(1)] [TestCase(2)] [TestCase(3)] [TestCase(4)] [TestCase(5)] [TestCase(6)]
    public async Task WithinCaptureQualityTrimming_MatchesExactNearestToAverageAtEveryIntermediateBarrier(int count)
    {
        using var f = new TimelineFixture(("EQ", 50));
        var values = new long[] { 10_001, 20_002, 15_003, 999_999, 14_004, 16_005 };
        var capture = new CharacterCaptureFixtures { CaptureStartedAt = Target };
        capture.Join(at: Target.AddSeconds(1));
        var barriers = new List<(long Cap, long Expected)>();
        var list = new List<CurrentEstimatedQualityValue>();
        for (var i = 0; i < count; i++)
        {
            var wireQuality = i; // wire 0 -> Unknown (-1), 1..5 -> Normal (0)..Masterpiece (4)
            var q = (TrackingItemQuality)(i - 1);
            AddPrice(capture, 50, values[i], EventCodes.NewEquipmentItem, quality: wireQuality, at: Target.AddSeconds(2 + i));
            list.Add(new() { Timestamp = Now, MarketValueInternal = values[i], Quality = q });
            var expected = EstimatedMarketValueSelection.CalculateNearestToAverage(list).MarketValueInternal;
            barriers.Add((capture.Snapshot().LatestCaptureSequence!.Value, expected));
        }

        var snapshot = capture.Snapshot();
        await f.Timeline.AcquireAsync(snapshot);
        foreach (var (cap, expected) in barriers)
            f.Timeline.ResolveForNewItem(Target, cap, 50).Should().Be(expected);
    }

    [TestCase("lost")]
    [TestCase("missing-stream")]
    [TestCase("contract")]
    [TestCase("unknown-server")]
    [TestCase("partial-mutation")]
    public async Task ReplayGaps_PreserveEarlierCertifiedBarriersAndBlockEverythingAtOrAfterGap(string kind)
    {
        using var f = new TimelineFixture(("WOOD", 50));
        var capture = new CharacterCaptureFixtures { CaptureStartedAt = Target };
        capture.Join(at: Target.AddSeconds(1));
        AddPrice(capture, 50, 120_000, at: Target.AddSeconds(2));
        AddHarvest(capture, at: Target.AddSeconds(3), resource: 20, item: 50);
        var cleanSnap = capture.Snapshot();
        var cleanCap = cleanSnap.LatestCaptureSequence!.Value;
        await f.Timeline.AcquireAsync(cleanSnap);
        f.Timeline.ResolveForNewItem(Target, cleanCap, 50).Should().Be(120_000);

        AddPrice(capture, 50, 220_000, at: Target.AddSeconds(4));
        AddPrice(capture, 50, 320_000, at: Target.AddSeconds(5));
        AddHarvest(capture, at: Target.AddSeconds(6), resource: 21, item: 50);
        var next = capture.Snapshot();
        var secondHarvestCap = next.GatheringEvents[1].CaptureSequence!.Value;

        if (kind == "lost")
            next = next with { CurrentEstimatedPriceEvents = [next.CurrentEstimatedPriceEvents[0], next.CurrentEstimatedPriceEvents[2]] };
        else if (kind == "missing-stream")
            next = next with { CurrentEstimatedPriceContractVersion = null };
        else if (kind == "contract")
            next = next with { CurrentEstimatedPriceEvents = [next.CurrentEstimatedPriceEvents[0], next.CurrentEstimatedPriceEvents[1] with { ContractVersion = 99 }, next.CurrentEstimatedPriceEvents[2]] };
        else if (kind == "unknown-server")
            next = next with { CurrentEstimatedPriceEvents = [next.CurrentEstimatedPriceEvents[0], next.CurrentEstimatedPriceEvents[1] with { Server = AlbionServerLocation.Unknown }, next.CurrentEstimatedPriceEvents[2]] };
        else if (kind == "partial-mutation")
            f.FaultFor = _ => "clock";

        if (kind == "partial-mutation")
        {
            Func<Task> run = () => f.Timeline.AcquireAsync(next);
            await run.Should().ThrowAsync<IOException>();
            f.Timeline.Checkpoint.RequiresRecovery.Should().BeTrue();
        }
        else
        {
            await f.Timeline.AcquireAsync(next);
        }

        f.Timeline.FirstGapCaptureSequence.Should().NotBeNull();
        f.Timeline.FirstGapCaptureSequence!.Value.Should().BeGreaterThan(cleanCap);
        // Earlier certified barrier stays intact; barrier at/after gap returns null!
        f.Timeline.ResolveForNewItem(Target, cleanCap, 50).Should().Be(120_000);
        f.Timeline.ResolveForNewItem(Target, secondHarvestCap, 50).Should().BeNull();
        f.Timeline.IsIncompleteFor(Target, secondHarvestCap).Should().BeTrue();

        // GatheringSessionHost marks HasIncompleteContext and never leaks legacy helper values on the gapped row.
        using var dir = new DashboardStorageFixtures.DirectoryScope();
        var host = new GatheringSessionHost(GatheringStorageFixtures.Store(dir), _ => new("WOOD", 7), _ => null, currentPriceProvider: f.Timeline);
        await host.LoadAsync(Target.UtcDateTime);
        await host.ApplyAsync(next);
        host.Current.HasIncompleteContext.Should().BeTrue();
        host.Current.Rows[0].EstimatedMarketValueInternal.Should().Be(120_000);
        host.Current.Rows[1].EstimatedMarketValueInternal.Should().Be(0);
    }

    [Test]
    public async Task CaptureRestart_MarksNewCaptureIncompleteWhileSealedTransitionRemainsClean()
    {
        using var f = new TimelineFixture(("WOOD", 50));
        var c1 = new CharacterCaptureFixtures { CaptureStartedAt = Target };
        c1.Join(at: Target.AddSeconds(1));
        AddPrice(c1, 50, 150_000, at: Target.AddSeconds(2));
        await f.Timeline.AcquireAsync(c1.Snapshot());

        // Unsealed restart into Target + 1h -> CaptureRestart gap at barrier 0!
        var t2 = Target.AddHours(1);
        var c2 = new CharacterCaptureFixtures { CaptureStartedAt = t2 };
        c2.Join(at: t2.AddSeconds(1));
        AddHarvest(c2, at: t2.AddSeconds(2), resource: 20, item: 50);
        var s2 = c2.Snapshot();
        await f.Timeline.AcquireAsync(s2);
        f.Timeline.Checkpoint.Gaps.Should().HaveFlag(CurrentPriceReplayGap.CaptureRestart);
        f.Timeline.FirstGapCaptureSequence.Should().Be(0);
        f.Timeline.ResolveForNewItem(t2, s2.LatestCaptureSequence!.Value, 50).Should().BeNull();

        // Sealed transition from a clean timeline into t2 stays completely gap-free!
        using var clean = new TimelineFixture(("WOOD", 50));
        await clean.Timeline.AcquireAsync(c1.Snapshot());
        var seed = await clean.Timeline.SealForTimelineAsync(t2);
        Func<Task> afterSeal = () => clean.Timeline.AcquireAsync(c1.Snapshot());
        await afterSeal.Should().ThrowAsync<InvalidOperationException>();

        using var f2 = new TimelineFixture(clean.Paths, CurrentGatheringPriceTimeline.DefaultMaximumRetainedMutations, ("WOOD", 50));
        var next = await CurrentGatheringPriceTimeline.FromSeedAsync(f2.Paths, f2.Entries, () => f2.Ready, f2.Phases(), seed);
        // Older capture before seed target is Stale; wrong newer capture after seed target triggers CaptureRestart.
        (await next.AcquireAsync(c1.Snapshot())).Disposition.Should().Be(CurrentPriceReplayDisposition.Stale);
        await next.AcquireAsync(s2);
        next.Checkpoint.Gaps.Should().Be(CurrentPriceReplayGap.None);
        next.ResolveForNewItem(t2, s2.LatestCaptureSequence.Value, 50).Should().Be(150_000);

        using var wrongStart = new TimelineFixture(clean.Paths, CurrentGatheringPriceTimeline.DefaultMaximumRetainedMutations, ("WOOD", 50));
        var mismatched = await CurrentGatheringPriceTimeline.FromSeedAsync(wrongStart.Paths, wrongStart.Entries, () => wrongStart.Ready, wrongStart.Phases(), seed);
        var t3 = t2.AddHours(1);
        var c3 = new CharacterCaptureFixtures { CaptureStartedAt = t3 }; c3.Join(at: t3.AddSeconds(1));
        await mismatched.AcquireAsync(c3.Snapshot());
        mismatched.Checkpoint.Gaps.Should().HaveFlag(CurrentPriceReplayGap.CaptureRestart);
        mismatched.FirstGapCaptureSequence.Should().Be(0);
    }

    [Test]
    public async Task PairedRecoveryRoundTrip_PreservesMidCaptureTimelineHistoryAssignmentsAndSurvivesHostWriteRetry()
    {
        using var f = new TimelineFixture(("WOOD", 50), ("FISH", 51));
        var capture = new CharacterCaptureFixtures { CaptureStartedAt = Target };
        capture.Join(at: Target.AddSeconds(1));
        AddPrice(capture, 50, 100_000, at: Target.AddSeconds(2));
        AddHarvest(capture, at: Target.AddSeconds(3), resource: 20, item: 50);
        AddPrice(capture, 50, 200_000, at: Target.AddSeconds(4));
        AddHarvest(capture, at: Target.AddSeconds(5), resource: 21, item: 50);
        var snap1 = capture.Snapshot();
        await f.Timeline.AcquireAsync(snap1);

        var recovery = await f.Timeline.CaptureRecoveryAsync();
        var roundTripped = JsonSerializer.Deserialize<CurrentGatheringPriceTimelineRecovery>(JsonSerializer.Serialize(recovery))!;

        using var restored = new TimelineFixture(f.Paths, CurrentGatheringPriceTimeline.DefaultMaximumRetainedMutations, ("WOOD", 50), ("FISH", 51));
        await restored.Timeline.RestoreRecoveryAsync(roundTripped);
        // Add a third price update AFTER restore, then apply snap1/snap2 to GatheringSessionHost (simulating a disk-retry).
        AddPrice(capture, 50, 999_000, at: Target.AddSeconds(6));
        AddHarvest(capture, at: Target.AddSeconds(7), resource: 22, item: 50);
        var snap2 = capture.Snapshot();
        await restored.Timeline.AcquireAsync(snap2);

        using var dir = new DashboardStorageFixtures.DirectoryScope();
        var failWrite = true;
        var store = new GatheringSessionRecordStore(dir.Path, AlbionServerLocation.Europe, _ => { if (failWrite) throw new IOException("disk"); });
        var host = new GatheringSessionHost(store, _ => new("WOOD", 7), _ => null, currentPriceProvider: restored.Timeline);
        failWrite = false;
        await host.LoadAsync(Target.UtcDateTime);
        failWrite = true;
        await host.ApplyAsync(snap1);
        host.Current.Rows.Should().BeEmpty();
        host.Current.Error.Should().Contain("disk");

        // Retry with snap2 (which includes 999_000 at seq 3) -> earlier rows STILL get their exact historical barriers!
        failWrite = false;
        await host.ApplyAsync(snap2);
        host.Current.HasIncompleteContext.Should().BeFalse();
        host.Current.Rows.Select(x => x.EstimatedMarketValueInternal).Should().Equal(100_000L, 200_000L, 999_000L);
    }

    [Test]
    public async Task BoundedMutationEviction_FoldsOldMutationsIntoBaseAndRejectsEvictedHistoricalBarriers()
    {
        using var f = new TimelineFixture(maxRetainedMutations: 2, ("WOOD", 50));
        var capture = new CharacterCaptureFixtures { CaptureStartedAt = Target };
        capture.Join(at: Target.AddSeconds(1));
        AddPrice(capture, 50, 100_000, at: Target.AddSeconds(2));
        var cap1 = capture.Snapshot().LatestCaptureSequence!.Value;
        AddPrice(capture, 50, 200_000, at: Target.AddSeconds(3));
        var cap2 = capture.Snapshot().LatestCaptureSequence!.Value;
        AddPrice(capture, 50, 300_000, at: Target.AddSeconds(4));
        var cap3 = capture.Snapshot().LatestCaptureSequence!.Value;
        AddPrice(capture, 50, 400_000, at: Target.AddSeconds(5));
        var cap4 = capture.Snapshot().LatestCaptureSequence!.Value;

        await f.Timeline.AcquireAsync(capture.Snapshot());
        f.Timeline.RetainedHistoryFromCaptureSequence.Should().Be(cap2 + 1);
        // Evicted historical barriers return null instead of leaking future prices.
        f.Timeline.ResolveForNewItem(Target, cap1, 50).Should().BeNull();
        f.Timeline.ResolveForNewItem(Target, cap2, 50).Should().BeNull();
        // Retained barriers stay exact.
        f.Timeline.ResolveForNewItem(Target, cap3, 50).Should().Be(300_000);
        f.Timeline.ResolveForNewItem(Target, cap4, 50).Should().Be(400_000);

        // Recovery preserves the folded base and retained-history watermark.
        var rec = await f.Timeline.CaptureRecoveryAsync();
        rec.Mutations.Should().HaveCount(2);
        rec.RetainedHistoryFromCaptureSequence.Should().Be(cap2 + 1);
        using var restored = new TimelineFixture(f.Paths, maxRetainedMutations: 2, ("WOOD", 50));
        await restored.Timeline.RestoreRecoveryAsync(rec);
        restored.Timeline.ResolveForNewItem(Target, cap2, 50).Should().BeNull();
        restored.Timeline.ResolveForNewItem(Target, cap3, 50).Should().Be(300_000);
        restored.Timeline.ResolveForNewItem(Target, cap4, 50).Should().Be(400_000);
    }

    [Test]
    public async Task Guards_RejectWrongCatalogServerLegacyMixingReadinessLossEmptyFishingGapAndMalformedRecovery()
    {
        using var f = new TimelineFixture(("WOOD", 50));
        f.Timeline.Invoking(t => t.ValidateCatalog([new(50, "OTHER")])).Should().Throw<ArgumentException>();
        using var dir = new DashboardStorageFixtures.DirectoryScope();
        var asiaStore = new GatheringSessionRecordStore(dir.Path, AlbionServerLocation.Asia);
        Action wrongServer = () => _ = new GatheringSessionHost(asiaStore, _ => new("WOOD", 7), _ => null, currentPriceProvider: f.Timeline);
        wrongServer.Should().Throw<ArgumentException>();
        var euStore = GatheringStorageFixtures.Store(dir);
        Action mixed = () => _ = new GatheringSessionHost(euStore, _ => new("WOOD", 7), _ => null,
            priceAtEvent: (_, _) => 1, currentPriceProvider: f.Timeline);
        mixed.Should().Throw<ArgumentException>();

        var host = new GatheringSessionHost(euStore, _ => new("WOOD", 7), _ => null, currentPriceProvider: f.Timeline);
        await host.LoadAsync(Target.UtcDateTime);
        Func<Task> legacySeed = () => host.SeedPricesAsync(new(AlbionServerLocation.Europe, Target, []));
        await legacySeed.Should().ThrowAsync<InvalidOperationException>();

        // Empty successful fishing completion still surfaces a timeline gap via IsIncompleteFor.
        var capture = new CharacterCaptureFixtures { CaptureStartedAt = Target };
        capture.Join(at: Target.AddSeconds(1));
        AddFishCatch(capture, fishIndex: 0, priceOnDiscover: null); // empty successful cast
        var emptyFishSnap = capture.Snapshot();
        // Do NOT acquire into timeline -> IsIncompleteFor is true!
        await host.ApplyAsync(emptyFishSnap);
        host.Current.HasIncompleteContext.Should().BeTrue();
        host.Current.Rows.Should().BeEmpty();

        // Not-ready timeline returns null / incomplete.
        await f.Timeline.AcquireAsync(emptyFishSnap);
        f.Timeline.IsIncompleteFor(Target, emptyFishSnap.LatestCaptureSequence!.Value).Should().BeFalse();
        f.Ready = false;
        f.Timeline.IsIncompleteFor(Target, emptyFishSnap.LatestCaptureSequence.Value).Should().BeTrue();
        f.Timeline.ResolveForNewItem(Target, emptyFishSnap.LatestCaptureSequence.Value, 50).Should().BeNull();
        f.Ready = true;

        // Malformed recovery (including cross-scope recovery) rejected without mutating a fresh owner.
        var valid = await f.Timeline.CaptureRecoveryAsync();
        using var otherScope = new TimelineFixture(("WOOD", 50));
        Func<Task> badScope = () => otherScope.Timeline.RestoreRecoveryAsync(valid);
        await badScope.Should().ThrowAsync<ArgumentException>();
        using var target = new TimelineFixture(f.Paths, CurrentGatheringPriceTimeline.DefaultMaximumRetainedMutations, ("WOOD", 50));
        Func<Task> badVersion = () => target.Timeline.RestoreRecoveryAsync(valid with { ContractVersion = 9 });
        await badVersion.Should().ThrowAsync<ArgumentException>();
        Func<Task> badGap = () => target.Timeline.RestoreRecoveryAsync(valid with { FirstGapCaptureSequence = 1 });
        await badGap.Should().ThrowAsync<ArgumentException>();
        Func<Task> badOrder = () => target.Timeline.RestoreRecoveryAsync(valid with
        {
            Mutations = [new(1, 99, 0, "WOOD", [], 0)]
        });
        await badOrder.Should().ThrowAsync<ArgumentException>();
        target.Timeline.Checkpoint.CaptureStartedAt.Should().BeNull();
    }

    [Test]
    public async Task FromBaselineAsync_StartsCleanlyFromLegacyCertifiedBaselineCertificate()
    {
        using var pre = new Fixture(("WOOD", 50));
        var e = Event() with { Input = Event().Input with { Item = Event().Input.Item! with { ItemIndex = 50, MarketValueInternal = 210_000 } } };
        await pre.Owner.AcquireAsync(Snapshot(e));
        var certificate = await pre.Owner.SealForCaptureAsync(Target);

        using var f = new TimelineFixture(pre.Paths, CurrentGatheringPriceTimeline.DefaultMaximumRetainedMutations, ("WOOD", 50));
        var timeline = await CurrentGatheringPriceTimeline.FromBaselineAsync(f.Paths, f.Entries, () => f.Ready, f.Phases(), certificate);
        var capture = new CharacterCaptureFixtures { CaptureStartedAt = Target };
        capture.Join(at: Target.AddSeconds(1));
        AddHarvest(capture, at: Target.AddSeconds(2), resource: 20, item: 50);
        var snap = capture.Snapshot();
        await timeline.AcquireAsync(snap);
        timeline.Checkpoint.Gaps.Should().Be(CurrentPriceReplayGap.None);
        timeline.ResolveForNewItem(Target, snap.LatestCaptureSequence!.Value, 50).Should().Be(210_000);
    }
}
