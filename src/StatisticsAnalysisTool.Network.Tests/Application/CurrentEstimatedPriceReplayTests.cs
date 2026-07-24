using System.Text.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Items;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.LinuxIpc;
using StatisticsAnalysisTool.Network.Tracking;
using StatisticsAnalysisTool.WindowsContracts.TestsSupport;
using static StatisticsAnalysisTool.Network.Tests.Application.CurrentEstimatedPriceIngressTests;
using static StatisticsAnalysisTool.Network.Tests.Application.CurrentEstimatedPriceContractTests;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class CurrentEstimatedPriceReplayTests
{
    private static readonly DateTimeOffset Start = new(Now.AddHours(-1));
    private sealed class Fixture : IDisposable
    {
        internal readonly DashboardStorageFixtures.DirectoryScope Directory = new();
        internal readonly IsolatedServerUserDataPaths Paths;
        internal readonly CurrentEstimatedMarketValueHost Host;
        internal readonly CurrentEstimatedPriceReplay Replay;
        internal bool Ready = true;
        internal Fixture(AlbionServerLocation server = AlbionServerLocation.Europe, params string[] names)
        {
            Paths = new(Directory.Path); Host = CurrentEstimatedPriceContractTests.Host(Paths.ForServer(server), names.Length == 0 ? ["A"] : names);
            Replay = new(Paths, Host, () => Ready);
        }
        internal CurrentEstimatedMarketValueHost NewHost(params string[] names)
            => CurrentEstimatedPriceContractTests.Host(Host.Scope, names.Length == 0 ? ["A"] : names);
        public void Dispose() => Directory.Dispose();
    }
    internal static TrackingCurrentEstimatedPriceEvent Event(long sequence = 1, EventCodes family = EventCodes.NewSimpleItem,
        long value = 1_234_567, AlbionServerLocation server = AlbionServerLocation.Europe, bool proof = true)
    {
        var p = Parameters(); p[4] = value;
        return new(sequence, sequence * 2, Start.AddMinutes(1), Start.AddMinutes(2), server,
            CurrentEstimatedPriceIngress.Parse(new((short)family, p))!, proof ? Proof(family, new(Now.AddSeconds(sequence))) : null) { ContractVersion = 10 };
    }
    internal static TrackingPacketSnapshot Snapshot(params TrackingCurrentEstimatedPriceEvent[] events)
        => new(Start.AddHours(1), 0, 0, 0, [], [], [], [], [])
        {
            CaptureStartedAt = Start, LatestCaptureSequence = events.Length == 0 ? 0 : events.Max(x => x.CaptureSequence),
            CurrentEstimatedPriceContractVersion = 10, LatestCurrentEstimatedPriceSequence = events.Length == 0 ? 0 : events.Max(x => x.Sequence),
            CurrentEstimatedPriceEvents = events, DetectedServer = AlbionServerLocation.Asia
        };
    [TestCaseSource(typeof(CurrentEstimatedPriceIngressTests), nameof(Families))]
    public async Task CertifiedHandlerAndClockReplayMatchesFrozenAddAndNativeNotifications(EventCodes family)
    {
        using var f = new Fixture(); var items = Items("A"); var native = new EstimatedPriceReference(items, () => "prices", _ => Task.FromResult(new List<StatisticsAnalysisTool.EstimatedMarketValue.EstimatedMarketValueDto>()));
        var changes = new List<string>(); var sourceChanges = new List<string>();
        f.Host.Catalog.Items[0].PropertyChanged += (_, args) => changes.Add(args.PropertyName!);
        items.Items[0].PriceChanged = sourceChanges.Add;
        var source = new CurrentPriceHandlerReference();
        source.Add = (index, value, quality) => native.Add(index, value, quality);
        var entry = Event(family: family); native.UtcNow = () => entry.HandlerEvidence!.PriceAddUtc!.Value.UtcDateTime;
        await Handler(source, family, Parameters());
        var result = await f.Replay.ApplyAsync(Snapshot(entry));
        result.Observed.Should().Be(1); result.Checkpoint.Gaps.Should().Be(CurrentPriceReplayGap.None);
        JsonSerializer.Serialize(f.Host.Values.Select(CurrentEstimatedMarketValueMapping.Mapping)).Should()
            .Be(JsonSerializer.Serialize(native.Values.Select(StatisticsAnalysisTool.EstimatedMarketValue.EstimatesMarketValueMapping.Mapping)));
        changes.Should().Equal(sourceChanges); var row = f.Host.Values[0].EstimatedMarketValues![0];
        row.Timestamp.Should().Be(entry.HandlerEvidence!.PriceAddUtc!.Value.UtcDateTime); row.Timestamp.Kind.Should().Be(DateTimeKind.Utc);
        (await f.Replay.ApplyAsync(Snapshot(entry))).Consumed.Should().Be(0); changes.Should().HaveCount(4);
    }
    [Test]
    public async Task OwnedServerUsesFrozenEventServerAcrossMixedHistoryRegardlessOfLatestSnapshot()
    {
        using var f = new Fixture();
        var result = await f.Replay.ApplyAsync(Snapshot(Event(), Event(2, value: 10, server: AlbionServerLocation.Asia), Event(3, value: 20)));
        result.Consumed.Should().Be(3); result.Observed.Should().Be(2); result.Checkpoint.Gaps.Should().Be(CurrentPriceReplayGap.None);
        f.Host.Values[0].EstimatedMarketValues![0].MarketValueInternal.Should().Be(20);
        var unknown = await f.Replay.ApplyAsync(Snapshot(Event(4, server: AlbionServerLocation.Unknown)));
        unknown.Checkpoint.Gaps.Should().HaveFlag(CurrentPriceReplayGap.UnknownServer);
    }
    [TestCaseSource(typeof(CurrentEstimatedPriceIngressTests), nameof(Families))]
    public async Task RawHelperEvidenceNeverInventsSourcePhaseOrProcessingClock(EventCodes family)
    {
        using var f = new Fixture(); var result = await f.Replay.ApplyAsync(Snapshot(Event(family: family, proof: false)));
        result.Observed.Should().Be(0); f.Host.Values.Should().BeEmpty();
        result.Checkpoint.Gaps.Should().Be(family == EventCodes.NewSiegeBannerItem ? CurrentPriceReplayGap.ProcessingClock : CurrentPriceReplayGap.HandlerPhase);
    }
    [TestCase("missing")] [TestCase("offset")] [TestCase("policy")] [TestCase("vault")] [TestCase("equipment")]
    [TestCase("invalid-policy")] [TestCase("invalid-vault")] [TestCase("invalid-equipment")] [TestCase("future-contract")]
    public async Task MissingOrContradictoryProofAndFutureVersionsBecomeGaps(string fault)
    {
        using var f = new Fixture(); var e = Event(family: EventCodes.NewEquipmentItem); var proof = e.HandlerEvidence!;
        proof = fault switch
        {
            "missing" => proof with { PriceAddUtc = null }, "offset" => proof with { PriceAddUtc = proof.PriceAddUtc!.Value.ToOffset(TimeSpan.FromHours(2)) },
            "policy" => proof with { CharacterPolicy = CurrentPricePhaseOutcome.Unknown },
            "vault" => proof with { Vault = CurrentPricePhaseOutcome.Unknown }, "equipment" => proof with { Equipment = CurrentPricePhaseOutcome.Unknown },
            "invalid-policy" => proof with { MainCharacterAllowed = null }, "invalid-vault" => proof with { MainCharacterAllowed = false },
            "invalid-equipment" => proof with { Equipment = (CurrentPricePhaseOutcome)99 }, _ => proof
        };
        e = e with { HandlerEvidence = proof, ContractVersion = fault == "future-contract" ? 11 : 10 };
        var result = await f.Replay.ApplyAsync(Snapshot(e)); result.Observed.Should().Be(0); result.Checkpoint.Gaps.Should().NotBe(CurrentPriceReplayGap.None);
        f.Host.Values.Should().BeEmpty();
    }
    [Test]
    public async Task KnownBlockedNullInputsAndNativeAddGuardsDoNotMutateOrRequireAClock()
    {
        using var f = new Fixture(); var blocked = Event() with { HandlerEvidence = Proof(EventCodes.NewSimpleItem, null) with
            { Vault = CurrentPricePhaseOutcome.Failed } };
        var missing = Event(2); missing = missing with { Input = missing.Input with { Item = null, Outcome = CurrentPriceDiscoveryOutcome.MissingObjectIdentity }, HandlerEvidence = null };
        var invalid = Event(3, value: 0) with { HandlerEvidence = Proof(EventCodes.NewSimpleItem, null) };
        var notInCatalog = Event(4); notInCatalog = notInCatalog with { Input = notInCatalog.Input with { Item = notInCatalog.Input.Item! with { ItemIndex = int.MaxValue } }, HandlerEvidence = Proof(EventCodes.NewSimpleItem, null) };
        var result = await f.Replay.ApplyAsync(Snapshot(blocked, missing, invalid, notInCatalog));
        result.Blocked.Should().Be(1); result.NoItem.Should().Be(1); result.Rejected.Should().Be(2);
        result.Checkpoint.Gaps.Should().Be(CurrentPriceReplayGap.None); f.Host.Values.Should().BeEmpty();
    }
    [TestCase("duplicate")] [TestCase("reversed")] [TestCase("capture-order")] [TestCase("beyond-latest")]
    [TestCase("null-event")] [TestCase("null-input")] [TestCase("stream-after-global")]
    public async Task MalformedOrderingRejectsTheEntireBatchBeforeAnyMutation(string fault)
    {
        using var f = new Fixture(); var events = new[] { Event(), Event(2) };
        events = fault switch
        {
            "duplicate" => [events[0], events[0]], "reversed" => [events[1], events[0]],
            "capture-order" => [events[0], events[1] with { CaptureSequence = 1 }],
            "stream-after-global" => [events[0], events[1] with { Sequence = 4, CaptureSequence = 3 }],
            "null-event" => [events[0], null!], "null-input" => [events[0], events[1] with { Input = null! }], _ => events
        };
        var snapshot = Snapshot(Event(), Event(2)) with { CurrentEstimatedPriceEvents = events };
        if (fault == "stream-after-global") snapshot = snapshot with { LatestCurrentEstimatedPriceSequence = 4 };
        if (fault == "beyond-latest") snapshot = snapshot with { LatestCurrentEstimatedPriceSequence = 1 };
        var result = await f.Replay.ApplyAsync(snapshot); result.Disposition.Should().Be(CurrentPriceReplayDisposition.Invalid);
        f.Host.Values.Should().BeEmpty(); f.Replay.Checkpoint.CaptureStartedAt.Should().BeNull();
        (await f.Replay.ApplyAsync(Snapshot(Event()))).Observed.Should().Be(1);
    }
    [Test]
    public async Task LegacySnapshotsGapsRetentionMissingTailAndRestartRemainExplicit()
    {
        using var f = new Fixture(); var legacy = Snapshot() with { CurrentEstimatedPriceContractVersion = null, LatestCurrentEstimatedPriceSequence = null,
            EstimatedMarketValueEvents = [new(1, Start, 1, 99_000, TrackingItemQuality.Normal, AlbionServerLocation.Europe)] };
        (await f.Replay.ApplyAsync(legacy)).Checkpoint.Gaps.Should().HaveFlag(CurrentPriceReplayGap.MissingStream);
        f.Host.Values.Should().BeEmpty();
        var lost = await f.Replay.ApplyAsync(Snapshot(Event(3), Event(4)) with { LatestCurrentEstimatedPriceSequence = 5 });
        lost.Checkpoint.Gaps.Should().HaveFlag(CurrentPriceReplayGap.LostEvents); lost.Checkpoint.LastSequence.Should().Be(5);
        var before = f.Replay.Checkpoint;
        (await f.Replay.ApplyAsync(Snapshot(Event()))).Disposition.Should().Be(CurrentPriceReplayDisposition.Stale);
        f.Replay.Checkpoint.Should().Be(before);
        var fresh = Snapshot(Event()) with { CaptureStartedAt = Start.AddDays(1) };
        var restart = await f.Replay.ApplyAsync(fresh); restart.Checkpoint.Gaps.Should().HaveFlag(CurrentPriceReplayGap.CaptureRestart);
        restart.Observed.Should().Be(1); restart.Checkpoint.LastSequence.Should().Be(1);
        (await f.Replay.ApplyAsync(Snapshot(Event(10)))).Disposition.Should().Be(CurrentPriceReplayDisposition.Stale);
    }
    [Test]
    public async Task ReadinessAndCancellationKeepUnadmittedStateWhileAdmittedMutationCompletes()
    {
        using var f = new Fixture(); f.Ready = false;
        (await f.Replay.ApplyAsync(Snapshot(Event()))).Disposition.Should().Be(CurrentPriceReplayDisposition.NotReady);
        f.Replay.Checkpoint.LastSequence.Should().Be(0); f.Ready = true;
        using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        Func<Task> run = () => f.Replay.ApplyAsync(Snapshot(Event()), cancellation.Token); await run.Should().ThrowAsync<OperationCanceledException>();
        f.Replay.Checkpoint.LastSequence.Should().Be(0);
        using var during = new CancellationTokenSource(); var notifications = 0;
        f.Host.Catalog.Items[0].PropertyChanged += (_, _) => { notifications++; during.Cancel(); };
        run = () => f.Replay.ApplyAsync(Snapshot(Event(), Event(2)), during.Token); await run.Should().ThrowAsync<OperationCanceledException>();
        notifications.Should().Be(4); f.Replay.Checkpoint.LastSequence.Should().Be(1); f.Replay.Checkpoint.RequiresRecovery.Should().BeFalse();
        (await f.Replay.ApplyAsync(Snapshot(Event(), Event(2)))).Observed.Should().Be(1); notifications.Should().Be(8);
    }
    [Test]
    public async Task NotificationFailureRetainsSourceMutationAndBlocksAutomaticRetryIncludingRecovery()
    {
        using var f = new Fixture(); f.Host.Catalog.Items[0].PropertyChanged += (_, _) => throw new IOException("observer");
        Func<Task> run = () => f.Replay.ApplyAsync(Snapshot(Event(), Event(2))); await run.Should().ThrowAsync<IOException>();
        f.Host.Values.Should().ContainSingle(); f.Replay.Checkpoint.LastSequence.Should().Be(1);
        f.Replay.Checkpoint.Gaps.Should().HaveFlag(CurrentPriceReplayGap.PartialMutation);
        (await f.Replay.ApplyAsync(Snapshot(Event(), Event(2)))).Disposition.Should().Be(CurrentPriceReplayDisposition.RequiresRecovery);
        var image = await f.Replay.CaptureRecoveryAsync(); var owner = f.NewHost(); var resumed = new CurrentEstimatedPriceReplay(f.Paths, owner, () => true);
        await resumed.RestoreRecoveryAsync(image); (await resumed.ApplyAsync(Snapshot(Event(), Event(2)))).Disposition.Should().Be(CurrentPriceReplayDisposition.RequiresRecovery);
        // An independently retained certified pre-failure image can be restored into a fresh owner and replayed explicitly.
        var clean = new CurrentEstimatedPriceReplay(f.Paths, f.NewHost(), () => true);
        (await clean.ApplyAsync(Snapshot(Event(), Event(2)))).Observed.Should().Be(2);
    }
    [Test]
    public async Task RecoveryPinsScopeCatalogOrderedValuesTimestampKindReferencesAndCursors()
    {
        using var f = new Fixture(); await f.Host.LoadAsync(() => Task.FromResult(new List<CurrentEstimatedMarketValueDto> { Row("A"), Row("A", 20) }));
        await f.Replay.ApplyAsync(Snapshot(Event())); var image = await f.Replay.CaptureRecoveryAsync();
        var serialized = JsonSerializer.Serialize(image); image = JsonSerializer.Deserialize<CurrentPriceReplayRecovery>(serialized)!;
        var owner = f.NewHost(); var resumed = new CurrentEstimatedPriceReplay(f.Paths, owner, () => true);
        await resumed.RestoreRecoveryAsync(image);
        owner.Values.Should().HaveCount(2); owner.Values[0].EstimatedMarketValues![0].Timestamp.Kind.Should().Be(DateTimeKind.Utc);
        owner.Values[1].EstimatedMarketValues![0].Timestamp.Kind.Should().Be(DateTimeKind.Unspecified);
        owner.Catalog.Items[0].EstimatedMarketValues.Should().BeSameAs(owner.Values[0].EstimatedMarketValues);
        // The paired replay image now preserves the actual first-object assignment made by Add.
        (await resumed.ApplyAsync(Snapshot(Event(), Event(2, value: 30)))).Observed.Should().Be(1);
        owner.Catalog.Items[0].EstimatedMarketValues.Should().BeSameAs(owner.Values[0].EstimatedMarketValues);
        f.Host.Values[0].EstimatedMarketValues![0].MarketValueInternal = 999;
        owner.Values[0].EstimatedMarketValues![0].MarketValueInternal.Should().Be(30);
        var wrongCatalog = new CurrentEstimatedPriceReplay(f.Paths, f.NewHost("different"), () => true);
        Func<Task> run = () => wrongCatalog.RestoreRecoveryAsync(image); await run.Should().ThrowAsync<ArgumentException>();
        using var other = new Fixture(AlbionServerLocation.Asia);
        run = () => other.Replay.RestoreRecoveryAsync(image); await run.Should().ThrowAsync<ArgumentException>();
        run = () => resumed.RestoreRecoveryAsync(image); await run.Should().ThrowAsync<InvalidOperationException>();
    }
    [Test]
    public async Task ConcurrentSnapshotsSerializeWithoutDuplicatingSourceNotifications()
    {
        using var f = new Fixture(); var notifications = 0; f.Host.Catalog.Items[0].PropertyChanged += (_, _) => notifications++;
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => f.Replay.ApplyAsync(Snapshot(Event(), Event(2)))));
        results.Sum(x => x.Observed).Should().Be(2); notifications.Should().Be(8);
    }
    [Test]
    public async Task EmptyRetainedWindowAcknowledgesAnExplicitHoleAndCanRecoverWithoutAnInventedEventCursor()
    {
        using var f = new Fixture(); var snapshot = Snapshot() with { LatestCurrentEstimatedPriceSequence = 100, LatestCaptureSequence = 200 };
        var result = await f.Replay.ApplyAsync(snapshot); result.Checkpoint.Gaps.Should().HaveFlag(CurrentPriceReplayGap.LostEvents);
        result.Checkpoint.LastSequence.Should().Be(100); result.Checkpoint.LastEventCaptureSequence.Should().Be(0);
        var image = await f.Replay.CaptureRecoveryAsync(); var resumed = new CurrentEstimatedPriceReplay(f.Paths, f.NewHost(), () => true);
        await resumed.RestoreRecoveryAsync(image); resumed.Checkpoint.Should().Be(result.Checkpoint);
        (await resumed.ApplyAsync(Snapshot(Event(101)))).Observed.Should().Be(1);
    }
    [Test]
    public async Task PartialCancellationCanRecoverAndOlderGlobalOrderIsStale()
    {
        using var f = new Fixture(); using var cancellation = new CancellationTokenSource();
        f.Host.Catalog.Items[0].PropertyChanged += (_, _) => cancellation.Cancel();
        Func<Task> run = () => f.Replay.ApplyAsync(Snapshot(Event(), Event(2)), cancellation.Token);
        await run.Should().ThrowAsync<OperationCanceledException>();
        var image = await f.Replay.CaptureRecoveryAsync(); image.Checkpoint.LastSnapshotCaptureSequence.Should().Be(0);
        var resumed = new CurrentEstimatedPriceReplay(f.Paths, f.NewHost(), () => true); await resumed.RestoreRecoveryAsync(image);
        (await resumed.ApplyAsync(Snapshot() with { LatestCurrentEstimatedPriceSequence = 1, LatestCaptureSequence = 1 })).Disposition.Should().Be(CurrentPriceReplayDisposition.Stale);
        (await resumed.ApplyAsync(Snapshot(Event(), Event(2)))).Observed.Should().Be(1);
    }
    [TestCase("scope")] [TestCase("catalog")] [TestCase("version")] [TestCase("missing-version")]
    [TestCase("negative-cursor")] [TestCase("impossible-cursor")] [TestCase("unowned-capture")]
    public async Task RecoveryRejectsMismatchedAndImpossibleEvidenceWithoutChangingTheFreshOwner(string fault)
    {
        using var f = new Fixture(); await f.Replay.ApplyAsync(Snapshot(Event())); var image = await f.Replay.CaptureRecoveryAsync();
        image = fault switch
        {
            "scope" => image with { Scope = image.Scope with { Directory = image.Scope.Directory + "-other" } },
            "catalog" => image with { CatalogFingerprint = "other" }, "version" => image with { ContractVersion = 11 },
            "missing-version" => image with { ContractVersion = null },
            "negative-cursor" => image with { Checkpoint = image.Checkpoint with { LastSequence = -1 } },
            "impossible-cursor" => image with { Checkpoint = image.Checkpoint with { LastSequence = 20 } },
            _ => image with { Checkpoint = image.Checkpoint with { CaptureStartedAt = null } }
        };
        var owner = f.NewHost(); var resumed = new CurrentEstimatedPriceReplay(f.Paths, owner, () => true);
        Func<Task> run = () => resumed.RestoreRecoveryAsync(image); await run.Should().ThrowAsync<ArgumentException>();
        owner.Values.Should().BeEmpty(); resumed.Checkpoint.CaptureStartedAt.Should().BeNull();
    }
    [Test]
    public async Task LoadedBaselineIsExplicitlyUncertifiedAndRestoreNotificationFailuresRemainTerminal()
    {
        using var f = new Fixture(); await f.Host.LoadAsync(() => Task.FromResult(new List<CurrentEstimatedMarketValueDto> { Row() }));
        await f.Host.BackfillAsync();
        var replay = new CurrentEstimatedPriceReplay(f.Paths, f.Host, () => true);
        replay.Checkpoint.Gaps.Should().HaveFlag(CurrentPriceReplayGap.InitialPricesUncertified);
        var image = await replay.CaptureRecoveryAsync(); var owner = f.NewHost();
        owner.Catalog.Items[0].PropertyChanged += (_, _) => throw new IOException("restore observer");
        var resumed = new CurrentEstimatedPriceReplay(f.Paths, owner, () => true);
        Func<Task> run = () => resumed.RestoreRecoveryAsync(image); await run.Should().ThrowAsync<IOException>();
        owner.Values.Should().ContainSingle(); resumed.Checkpoint.RequiresRecovery.Should().BeTrue();
        (await resumed.ApplyAsync(Snapshot(Event()))).Disposition.Should().Be(CurrentPriceReplayDisposition.RequiresRecovery);
    }
    [Test]
    public void IpcV2RoundTripsCurrentInputsPhasesClockAndOldAbsentFieldsRemainUnattested()
    {
        var capture = new TrackingPacketAccumulator(); capture.SetCurrentServer(AlbionServerLocation.Europe);
        var p = Parameters(); p[6] = "shift"; p[7] = 5; p[9] = new int[] { 10, 20 };
        capture.Add(new EventPacket((short)EventCodes.NewEquipmentItem, p), Start.AddSeconds(1), Start.AddSeconds(2), Proof(EventCodes.NewEquipmentItem, new(Now)));
        capture.Add(new EventPacket((short)EventCodes.NewSiegeBannerItem, []), Start.AddSeconds(3));
        var snapshot = capture.CreateSnapshot() with { CaptureStartedAt = Start };
        var update = new TrackingSessionUpdate(Start, TrackingSessionStatus.Capturing, snapshot);
        var json = CaptureIpcProtocol.SerializeUpdate(1, update); var current = CaptureIpcProtocol.Deserialize(json);
        current.ProtocolVersion.Should().Be(2); current.Update!.Snapshot.Should().BeEquivalentTo(snapshot);
        var node = JsonNode.Parse(json)!; var wire = node["Update"]!["Snapshot"]!.AsObject();
        wire.Remove("CurrentEstimatedPriceContractVersion"); wire.Remove("CurrentEstimatedPriceEvents"); wire.Remove("LatestCurrentEstimatedPriceSequence");
        var old = CaptureIpcProtocol.Deserialize(node.ToJsonString()).Update!.Snapshot!;
        old.CurrentEstimatedPriceContractVersion.Should().BeNull(); old.LatestCurrentEstimatedPriceSequence.Should().BeNull(); old.CurrentEstimatedPriceEvents.Should().BeEmpty();
        wire["CurrentEstimatedPriceContractVersion"] = 11;
        CaptureIpcProtocol.Deserialize(node.ToJsonString()).Update!.Snapshot!.CurrentEstimatedPriceContractVersion.Should().Be(11);
    }
}
