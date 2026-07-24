using System.Text.Json;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Items;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Models.NetworkModel;
using StatisticsAnalysisTool.Network.Tracking;
using StatisticsAnalysisTool.WindowsContracts.TestsSupport;
using static StatisticsAnalysisTool.Network.Tests.Application.CurrentEstimatedPriceIngressTests;
using static StatisticsAnalysisTool.Network.Tests.Application.CurrentEstimatedPriceReplayTests;
using static StatisticsAnalysisTool.Network.Tests.Application.CurrentItemFavoritesContractTests;
using static StatisticsAnalysisTool.Network.Tests.Application.CurrentEstimatedPriceContractTests;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class CurrentEstimatedPriceAcquisitionTests
{
    internal static readonly DateTimeOffset Target = new(Now.AddDays(1));
    internal sealed class Fixture : IDisposable
    {
        private readonly DashboardStorageFixtures.DirectoryScope _directory = new();
        internal readonly IsolatedServerUserDataPaths Paths;
        internal readonly CurrentEstimatedPriceAcquisition Owner;
        internal readonly CurrentPriceHandlerReference Hosts = new();
        internal readonly List<string> Trace = [];
        internal bool Ready = true, Allowed = true;
        internal string? Fault;
        internal DateTime Clock = Now;
        internal int ClockReads;
        internal Action? BeforeClock;
        internal Fixture(params (string? Name, int Index)[] entries)
        {
            Paths = new(_directory.Path);
            Owner = new(Paths, AlbionServerLocation.Europe, (entries.Length == 0 ? [("A", 1)] : entries).Select(x => Entry(x.Name, x.Index)),
                () => Ready, new(_ => { Trace.Add("policy"); Fail("policy"); return Allowed; },
                    (_, item) => { Trace.Add("vault"); Fail("vault"); Hosts.trackingController.VaultController.AddDiscoveredItem(Native(item)); },
                    (_, index, spells) => { Trace.Add("equipment"); Fail("equipment"); index.Should().Be(1); },
                    () => { Trace.Add("clock"); ClockReads++; BeforeClock?.Invoke(); Fail("clock"); return Clock; }));
        }
        internal void Fail(string phase) { if (Fault == phase) throw new IOException(phase); }
        internal static DiscoveredItem? Native(CurrentPriceDiscoveredItem? item) => item is null ? null : new()
        { ObjectId = item.ObjectId, ItemIndex = item.ItemIndex, EstimatedMarketValueInternal = item.MarketValueInternal,
            Quantity = item.Quantity, Quality = (StatisticsAnalysisTool.Common.ItemQuality)item.Quality,
            SpellDictionary = item.Spells?.ToDictionary() };
        public void Dispose() => _directory.Dispose();
    }
    private static IEnumerable<TestCaseData> NativePhases()
        => Families.SelectMany(f => new[] { true, false }.Select(allowed => new TestCaseData(f, allowed)));
    [TestCaseSource(nameof(NativePhases))]
    public async Task AcquisitionMatchesFrozenHandlerPrefixAddClockValuesAndNotifications(EventCodes family, bool allowed)
    {
        using var f = new Fixture(); f.Allowed = allowed;
        var items = CurrentEstimatedPriceContractTests.Items("A"); var native = new EstimatedPriceReference(items, () => "unused",
            _ => Task.FromResult(new List<StatisticsAnalysisTool.EstimatedMarketValue.EstimatedMarketValueDto>()));
        var sourceTrace = new List<string>(); native.UtcNow = () => { sourceTrace.Add("clock"); return Now; };
        var handler = new CurrentPriceHandlerReference(); handler.trackingController.Policy = () => { sourceTrace.Add("policy"); return allowed; };
        handler.trackingController.VaultController.Before = () => sourceTrace.Add("vault");
        handler.trackingController.EntityController.Before = () => sourceTrace.Add("equipment");
        handler.Add = native.Add;
        var changes = new List<string>(); var nativeChanges = new List<string>();
        f.Owner.Items[0].PropertyChanged += (_, args) => changes.Add(args.PropertyName!); items.Items[0].PriceChanged = nativeChanges.Add;
        await Handler(handler, family, Parameters());
        var result = await f.Owner.AcquireAsync(Snapshot(Event(family: family, proof: false)));
        result.Observed.Should().Be(1); result.Checkpoint.Gaps.Should().Be(CurrentPriceReplayGap.None);
        f.Trace.Should().Equal(sourceTrace); changes.Should().Equal(nativeChanges);
        var image = await f.Owner.CaptureRecoveryAsync();
        JsonSerializer.Serialize(image.Values.Select(x => new CurrentEstimatedMarketValueDto { UniqueItemName = x.UniqueName,
            EstimatedMarketValueDtos = x.Values.Select(v => new CurrentEstimatedQualityValueDto { Ticks = v.Timestamp.Ticks, MarketValueInternal = v.MarketValueInternal, Quality = v.Quality }).ToList() }))
            .Should().Be(JsonSerializer.Serialize(native.Values.Select(StatisticsAnalysisTool.EstimatedMarketValue.EstimatesMarketValueMapping.Mapping)));
        var attempt = f.Owner.Attempts.Single(); attempt.Outcome.Should().Be(CurrentPriceAcquiredOutcome.Succeeded);
        CurrentEstimatedPriceIngress.Eligibility(family, attempt.Event.HandlerEvidence).Should().Be(CurrentPriceHandlerEligibility.Reached);
        attempt.Event.HandlerEvidence!.PriceAddUtc.Should().Be(new DateTimeOffset(Now));
        (await f.Owner.AcquireAsync(Snapshot(Event(family: family)))).Consumed.Should().Be(0); f.ClockReads.Should().Be(1);
    }
    [TestCase("policy")] [TestCase("vault")] [TestCase("equipment")]
    public async Task ActualPrerequisiteFailurePropagatesRetainsItsConsumedPrefixAndCanFinishWithoutReexecutingIt(string phase)
    {
        using var f = new Fixture(); f.Fault = phase; var entry = Event(family: EventCodes.NewEquipmentItem);
        Func<Task> run = () => f.Owner.AcquireAsync(Snapshot(entry)); await run.Should().ThrowAsync<IOException>();
        f.Owner.Checkpoint.LastSequence.Should().Be(1); f.Owner.Checkpoint.LastSnapshotCaptureSequence.Should().Be(0);
        f.Owner.Checkpoint.RequiresRecovery.Should().BeFalse(); f.ClockReads.Should().Be(0);
        var attempt = f.Owner.Attempts.Single(); attempt.Outcome.Should().Be(CurrentPriceAcquiredOutcome.NotCalled); attempt.FailedPhase.Should().Be(phase);
        CurrentEstimatedPriceIngress.Eligibility(entry.Input.Family, attempt.Event.HandlerEvidence).Should().Be(CurrentPriceHandlerEligibility.Blocked);
        Func<Task> seal = () => f.Owner.SealForCaptureAsync(Target); await seal.Should().ThrowAsync<InvalidOperationException>();
        f.Fault = null; (await f.Owner.AcquireAsync(Snapshot(entry))).Consumed.Should().Be(0); f.Owner.Attempts.Should().ContainSingle();
        (await f.Owner.SealForCaptureAsync(Target)).Baseline.Values.Should().BeEmpty();
    }
    [TestCaseSource(typeof(CurrentEstimatedPriceIngressTests), nameof(Families))]
    public async Task NullNativeItemRunsTheActualVaultPhaseAndThenDereferencesOrBannerReturns(EventCodes family)
    {
        using var f = new Fixture(); var e = Event(family: family); e = e with { Input = e.Input with { Item = null, Outcome = CurrentPriceDiscoveryOutcome.MissingObjectIdentity } };
        Func<Task> run = () => f.Owner.AcquireAsync(Snapshot(e));
        if (family == EventCodes.NewSiegeBannerItem) { await run(); f.Trace.Should().BeEmpty(); }
        else
        {
            await run.Should().ThrowAsync<NullReferenceException>(); f.Trace.Should().Equal("policy", "vault");
            f.Hosts.trackingController.VaultController.Items.Should().ContainSingle().Which.Should().BeNull();
            f.Owner.Attempts.Single().FailedPhase.Should().Be("item-dereference");
            // A retained null Vault row blocks the next actual source prerequisite even for a valid Item.
            run = () => f.Owner.AcquireAsync(Snapshot(e, Event(2, family))); await run.Should().ThrowAsync<NullReferenceException>();
            f.Owner.Attempts.Last().FailedPhase.Should().Be("vault");
        }
        f.ClockReads.Should().Be(0);
    }
    [TestCase(0, 1L)] [TestCase(1, 0L)] [TestCase(99, 1L)]
    public async Task AddGuardsRunAfterPrerequisitesAndDoNotSampleTheProcessingClock(int index, long price)
    {
        using var f = new Fixture(); var e = Event(family: EventCodes.NewEquipmentItem, value: price); e = e with { Input = e.Input with { Item = e.Input.Item! with { ItemIndex = index } } };
        // The Equipment fixture checks fields separately; use Simple for a guarded non-one index.
        e = e with { Input = e.Input with { Family = EventCodes.NewSimpleItem, Item = e.Input.Item! with { Quality = TrackingItemQuality.Unknown } } };
        var result = await f.Owner.AcquireAsync(Snapshot(e)); result.Rejected.Should().Be(1); f.Trace.Should().Equal("policy", "vault");
        f.Owner.Attempts.Single().Outcome.Should().Be(CurrentPriceAcquiredOutcome.Rejected); f.ClockReads.Should().Be(0);
        (await f.Owner.SealForCaptureAsync(Target)).Baseline.Values.Should().BeEmpty();
    }
    [TestCase("clock")] [TestCase("notification")] [TestCase("local")] [TestCase("unspecified")]
    public async Task AddClockAndObserverFailuresBlockAutomaticRetryAndCertification(string fault)
    {
        using var f = new Fixture(); if (fault == "clock") f.Fault = "clock";
        if (fault == "local") f.Clock = DateTime.SpecifyKind(Now, DateTimeKind.Local);
        if (fault == "unspecified") f.Clock = DateTime.SpecifyKind(Now, DateTimeKind.Unspecified);
        if (fault == "notification") f.Owner.Items[0].PropertyChanged += (_, _) => throw new IOException("observer");
        Func<Task> run = () => f.Owner.AcquireAsync(Snapshot(Event())); await run.Should().ThrowAsync<Exception>();
        f.Owner.Checkpoint.RequiresRecovery.Should().BeTrue(); f.Owner.Attempts.Single().Outcome.Should().Be(CurrentPriceAcquiredOutcome.Failed);
        f.Owner.Attempts.Single().Event.HandlerEvidence!.PriceAddUtc.HasValue.Should().Be(fault == "notification");
        (await f.Owner.AcquireAsync(Snapshot(Event()))).Disposition.Should().Be(CurrentPriceReplayDisposition.RequiresRecovery);
        run = () => f.Owner.SealForCaptureAsync(Target); await run.Should().ThrowAsync<InvalidOperationException>();
    }
    [Test]
    public async Task RawAttachedProofIsIgnoredReadinessAndCancellationDoNotWitnessUnadmittedEvents()
    {
        using var f = new Fixture(); f.Ready = false;
        (await f.Owner.AcquireAsync(Snapshot(Event()))).Disposition.Should().Be(CurrentPriceReplayDisposition.NotReady); f.Owner.Attempts.Should().BeEmpty();
        f.Ready = true; using var canceled = new CancellationTokenSource(); canceled.Cancel();
        Func<Task> run = () => f.Owner.AcquireAsync(Snapshot(Event()), canceled.Token); await run.Should().ThrowAsync<OperationCanceledException>();
        f.Trace.Should().BeEmpty();
        using var during = new CancellationTokenSource(); f.BeforeClock = during.Cancel;
        run = () => f.Owner.AcquireAsync(Snapshot(Event(), Event(2)), during.Token); await run.Should().ThrowAsync<OperationCanceledException>();
        f.Owner.Checkpoint.LastSequence.Should().Be(1); f.Owner.Attempts.Single().Outcome.Should().Be(CurrentPriceAcquiredOutcome.Succeeded);
        f.Owner.Attempts.Single().Event.HandlerEvidence!.PriceAddUtc.Should().Be(new DateTimeOffset(Now));
        f.BeforeClock = null; (await f.Owner.AcquireAsync(Snapshot(Event(), Event(2)))).Observed.Should().Be(1);
    }
    [Test]
    public async Task ConcurrentAcquisitionAndSealingUseOneOwnerAndCertifiedImageIsDetached()
    {
        using var f = new Fixture(); var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => f.Owner.AcquireAsync(Snapshot(Event()))));
        results.Sum(x => x.Observed).Should().Be(1); f.ClockReads.Should().Be(1);
        var certificate = await f.Owner.SealForCaptureAsync(Target);
        certificate.Source.ItemAssignments!.Single().ValueOrdinal.Should().Be(0);
        f.Owner.Items[0].EstimatedMarketValues![0].MarketValueInternal = 99;
        certificate.Baseline.Values.Single().MarketValueInternal.Should().Be(1_234_567);
        certificate.Source.Values.Single().Values.Single().MarketValueInternal.Should().Be(1_234_567);
        Func<Task> run = () => f.Owner.AcquireAsync(Snapshot(Event(2))); await run.Should().ThrowAsync<InvalidOperationException>();
        run = () => f.Owner.RestoreRecoveryAsync(certificate.Source); await run.Should().ThrowAsync<InvalidOperationException>();
    }
    [Test]
    public async Task CertifiedPairedRecoveryPreservesActualAssignmentsAndRetainsPreloadedUncertifiedState()
    {
        using var f = new Fixture(); await f.Owner.AcquireAsync(Snapshot(Event())); var image = await f.Owner.CaptureRecoveryAsync();
        image = JsonSerializer.Deserialize<CurrentPriceReplayRecovery>(JsonSerializer.Serialize(image))!;
        // Paired recovery requires the same explicit scope and ordered catalog.
        var owner = new CurrentEstimatedPriceAcquisition(f.Paths, AlbionServerLocation.Europe, [Entry("A")], () => true,
            new(_ => false, (_, _) => { }, (_, _, _) => { }, () => Now));
        await owner.RestoreRecoveryAsync(image); (await owner.SealForCaptureAsync(Target)).Baseline.Values.Single().MarketValueInternal.Should().Be(1_234_567);
        var missing = image with { ItemAssignments = null };
        var old = new CurrentEstimatedPriceAcquisition(f.Paths, AlbionServerLocation.Europe, [Entry("A")], () => true,
            new(_ => false, (_, _) => { }, (_, _, _) => { }, () => Now));
        await old.RestoreRecoveryAsync(missing); old.Checkpoint.Gaps.Should().HaveFlag(CurrentPriceReplayGap.AssignmentProvenance);
        Func<Task> run = () => old.SealForCaptureAsync(Target); await run.Should().ThrowAsync<InvalidOperationException>();
        image = image with { Checkpoint = image.Checkpoint with { Gaps = CurrentPriceReplayGap.InitialPricesUncertified } };
        var unproven = new CurrentEstimatedPriceAcquisition(f.Paths, AlbionServerLocation.Europe, [Entry("A")], () => true,
            new(_ => false, (_, _) => { }, (_, _, _) => { }, () => Now));
        await unproven.RestoreRecoveryAsync(image); run = () => unproven.SealForCaptureAsync(Target); await run.Should().ThrowAsync<InvalidOperationException>();
    }
    [TestCase("missing")] [TestCase("ordinal")] [TestCase("negative")] [TestCase("outside")]
    public async Task InvalidRecoveryAssignmentsRejectBeforeChangingTheFreshOwner(string fault)
    {
        using var f = new Fixture(); await f.Owner.AcquireAsync(Snapshot(Event())); var image = await f.Owner.CaptureRecoveryAsync();
        image = image with { ItemAssignments = fault switch
        {
            "missing" => [], "ordinal" => [new(1, 0)], "negative" => [new(0, -1)], _ => [new(0, 99)]
        } };
        var owner = new CurrentEstimatedPriceAcquisition(f.Paths, AlbionServerLocation.Europe, [Entry("A")], () => true,
            new(_ => false, (_, _) => { }, (_, _, _) => { }, () => Now));
        Func<Task> restore = () => owner.RestoreRecoveryAsync(image); await restore.Should().ThrowAsync<ArgumentException>();
        owner.Items[0].EstimatedMarketValues.Should().BeNull(); owner.Checkpoint.CaptureStartedAt.Should().BeNull();
    }
    [Test]
    public async Task NullAssignmentRemainsNullAcrossPairedRecoveryInsteadOfInventingABackfill()
    {
        using var f = new Fixture(); await f.Owner.AcquireAsync(Snapshot(Event())); var image = await f.Owner.CaptureRecoveryAsync();
        image = image with { ItemAssignments = [new(0, null)] };
        var owner = new CurrentEstimatedPriceAcquisition(f.Paths, AlbionServerLocation.Europe, [Entry("A")], () => true,
            new(_ => false, (_, _) => { }, (_, _, _) => { }, () => Now));
        await owner.RestoreRecoveryAsync(image); owner.Items[0].EstimatedMarketValues.Should().BeNull();
        var result = await owner.SealForCaptureAsync(Target); result.Source.Values.Should().ContainSingle(); result.Baseline.Values.Should().BeEmpty();
    }
    [Test]
    public async Task PairedRestoreRejectsExistingCatalogAssignmentsEvenWhenThePriceCollectionIsEmpty()
    {
        using var f = new Fixture(); await f.Owner.AcquireAsync(Snapshot(Event())); var image = await f.Owner.CaptureRecoveryAsync();
        var owner = new CurrentEstimatedPriceAcquisition(f.Paths, AlbionServerLocation.Europe, [Entry("A")], () => true,
            new(_ => false, (_, _) => { }, (_, _, _) => { }, () => Now));
        owner.Items[0].EstimatedMarketValues = [];
        Func<Task> restore = () => owner.RestoreRecoveryAsync(image); await restore.Should().ThrowAsync<InvalidOperationException>();
        owner.Checkpoint.CaptureStartedAt.Should().BeNull(); owner.Items[0].EstimatedMarketValues.Should().BeEmpty();
    }
    [Test]
    public async Task SealWaitsForAnAdmittedPriceCallAndRejectsLaterAcquisition()
    {
        using var f = new Fixture(); using var release = new SemaphoreSlim(0, 1);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        f.BeforeClock = () => { entered.TrySetResult(); if (!release.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException("fixture release"); };
        var acquisition = Task.Run(() => f.Owner.AcquireAsync(Snapshot(Event())));
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var seal = f.Owner.SealForCaptureAsync(Target); seal.IsCompleted.Should().BeFalse(); release.Release();
            (await acquisition.WaitAsync(TimeSpan.FromSeconds(5))).Observed.Should().Be(1);
            (await seal.WaitAsync(TimeSpan.FromSeconds(5))).Baseline.Values.Should().ContainSingle();
        }
        finally { if (!acquisition.IsCompleted) { release.Release(); await acquisition; } }
        Func<Task> run = () => f.Owner.AcquireAsync(Snapshot(Event(2))); await run.Should().ThrowAsync<InvalidOperationException>();
    }
}
