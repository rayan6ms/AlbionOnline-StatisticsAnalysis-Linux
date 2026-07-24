using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Items;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;
using static StatisticsAnalysisTool.Network.Tests.Application.CurrentEstimatedPriceAcquisitionTests;
using static StatisticsAnalysisTool.Network.Tests.Application.CurrentEstimatedPriceReplayTests;
using static StatisticsAnalysisTool.Network.Tests.Application.CurrentEstimatedPriceContractTests;
using static StatisticsAnalysisTool.Network.Tests.Application.CurrentItemFavoritesContractTests;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class CurrentGatheringPriceBaselineTests
{
    [TestCase(false)] [TestCase(true)]
    public async Task CertifiedSeedValuesRealHarvestAndFishingBeforeAnyLaterLegacyObservation(bool encoded)
    {
        using var prices = new Fixture(("WOOD", 50), ("FISH", 51));
        var wood = Event(); wood = wood with { Input = wood.Input with { Item = wood.Input.Item! with { ItemIndex = 50 } } };
        var fish = Event(2, value: 456_789); fish = fish with { Input = fish.Input with { Item = fish.Input.Item! with { ItemIndex = 51 } } };
        await prices.Owner.AcquireAsync(Snapshot(wood, fish)); var certificate = await prices.Owner.SealForCaptureAsync(Target);
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var store = GatheringStorageFixtures.Store(directory);
        var host = GatheringStorageFixtures.Host(store, index => new(index == 50 ? "WOOD" : "FISH", 7));
        await host.LoadAsync(Target.UtcDateTime);
        (await CurrentGatheringPriceBaselineAdapter.SeedAsync(host, certificate, certificate.Catalog)).Should().BeTrue();
        var capture = new CharacterCaptureFixtures(encoded: encoded) { CaptureStartedAt = Target };
        capture.Join(at: Target.AddSeconds(1)); capture.Harvest(at: Target.AddSeconds(2));
        capture.Add(2, (short)OperationCodes.FishingStart, new() { [0] = 700L, [2] = 99 }, Target.AddSeconds(3), Target.AddSeconds(3));
        capture.Add(2, (short)OperationCodes.FishingCatch, new() { [0] = 900L }, Target.AddSeconds(4), Target.AddSeconds(4));
        capture.Add(4, (short)EventCodes.NewSimpleItem, new() { [0] = 600L, [1] = 51, [4] = 0L }, Target.AddSeconds(5), Target.AddSeconds(5));
        capture.Add(4, (short)EventCodes.RewardGranted, new() { [1] = 51, [3] = 2 }, Target.AddSeconds(6), Target.AddSeconds(6));
        capture.Add(2, (short)OperationCodes.FishingFinish, new() { [1] = true }, Target.AddSeconds(7), Target.AddSeconds(7));
        capture.Add(2, (short)OperationCodes.FishingCancel, [], Target.AddSeconds(8), Target.AddSeconds(8));
        await host.ApplyAsync(capture.Snapshot());
        host.Current.Rows.Should().HaveCount(2); host.Current.HasIncompleteContext.Should().BeFalse();
        host.Current.Rows.Single(x => !x.HasBeenFished).EstimatedMarketValueInternal.Should().Be(1_234_567);
        host.Current.Rows.Single(x => x.HasBeenFished).EstimatedMarketValueInternal.Should().Be(456_789);
        // A late observation cannot leak into already materialized rows from the seed.
        capture.Add(4, (short)EventCodes.NewSimpleItem, new() { [0] = 900L, [1] = 50, [4] = 9_999_999L }, Target.AddSeconds(9), Target.AddSeconds(9));
        await host.ApplyAsync(capture.Snapshot()); host.Current.Rows.Single(x => !x.HasBeenFished).EstimatedMarketValueInternal.Should().Be(1_234_567);
        var state = (await store.LoadAsync()).State!; state.Prices.BaselineCaptureStartedAt.Should().Be(Target);
        state.Prices.Values.Single(x => x.UniqueName == "WOOD").MarketValueInternal.Should().Be(9_999_999);
        certificate.Baseline.Values.Single(x => x.UniqueName == "WOOD").MarketValueInternal.Should().Be(1_234_567);
    }
    [TestCase(1)] [TestCase(2)] [TestCase(3)] [TestCase(4)] [TestCase(5)] [TestCase(6)]
    public async Task OrderedQualitiesAndTrimmedNearestAverageMatchCurrentAssignedLists(int count)
    {
        using var f = new Fixture(); var values = new long[] { 0, 19_999, 10_001, 10_009, 9_000_001, 11_111 };
        var events = Enumerable.Range(0, count).Select(i =>
        {
            var entry = Event(i + 1, EventCodes.NewEquipmentItem, value: values[i] + 1);
            return entry with { Input = entry.Input with { Item = entry.Input.Item! with { Quality = (TrackingItemQuality)(i - 1) } } };
        }).ToArray();
        await f.Owner.AcquireAsync(Snapshot(events));
        var expected = EstimatedMarketValueSelection.CalculateNearestToAverage(f.Owner.Items[0].EstimatedMarketValues).MarketValueInternal;
        var certificate = await f.Owner.SealForCaptureAsync(Target);
        certificate.Baseline.Values.Select(x => x.Quality).Should().Equal(Enumerable.Range(0, count).Select(i => (TrackingItemQuality)(i - 1)));
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var host = GatheringStorageFixtures.Host(GatheringStorageFixtures.Store(directory), _ => new("A", 7));
        await host.LoadAsync(Target.UtcDateTime); await CurrentGatheringPriceBaselineAdapter.SeedAsync(host, certificate, certificate.Catalog);
        var capture = new CharacterCaptureFixtures { CaptureStartedAt = Target }; capture.Join(at: Target.AddSeconds(1)); capture.Harvest(at: Target.AddSeconds(2));
        await host.ApplyAsync(capture.Snapshot()); host.Current.Rows.Single().EstimatedMarketValueInternal.Should().Be(expected);
    }
    [TestCase(CurrentPriceReplayGap.LostEvents)] [TestCase(CurrentPriceReplayGap.HandlerPhase)] [TestCase(CurrentPriceReplayGap.ProcessingClock)]
    [TestCase(CurrentPriceReplayGap.UnknownServer)] [TestCase(CurrentPriceReplayGap.Contract)] [TestCase(CurrentPriceReplayGap.CaptureRestart)]
    [TestCase(CurrentPriceReplayGap.InitialPricesUncertified)] [TestCase(CurrentPriceReplayGap.AssignmentProvenance)] [TestCase(CurrentPriceReplayGap.MissingStream)]
    public async Task AnyRetainedGapPreventsBaselineCertification(CurrentPriceReplayGap gap)
    {
        using var f = new Fixture(); await f.Owner.AcquireAsync(Snapshot(Event())); var image = await f.Owner.CaptureRecoveryAsync();
        image = image with { Checkpoint = image.Checkpoint with { Gaps = gap } };
        var owner = new CurrentEstimatedPriceAcquisition(f.Paths, AlbionServerLocation.Europe, [Entry("A")], () => true,
            new(_ => false, (_, _) => { }, (_, _, _) => { }, () => Now));
        await owner.RestoreRecoveryAsync(image); Func<Task> seal = () => owner.SealForCaptureAsync(Target);
        await seal.Should().ThrowAsync<InvalidOperationException>();
    }
    [TestCase("duplicate-quality")] [TestCase("undefined-quality")] [TestCase("negative")] [TestCase("zero")]
    [TestCase("local")] [TestCase("unspecified")] [TestCase("future-clock")]
    public async Task GatheringFormatCannotNormalizeUnrepresentableAssignedPriceRows(string fault)
    {
        using var f = new Fixture(); await f.Owner.AcquireAsync(Snapshot(Event())); var image = await f.Owner.CaptureRecoveryAsync();
        var row = image.Values[0].Values[0]; var rows = fault == "duplicate-quality" ? new[] { row, row } : new[] { fault switch
        {
            "undefined-quality" => row with { Quality = (TrackingItemQuality)99 }, "negative" => row with { MarketValueInternal = -1 },
            "zero" => row with { MarketValueInternal = 0 }, "local" => row with { Timestamp = DateTime.SpecifyKind(row.Timestamp, DateTimeKind.Local) },
            "unspecified" => row with { Timestamp = DateTime.SpecifyKind(row.Timestamp, DateTimeKind.Unspecified) },
            _ => row with { Timestamp = Target.AddSeconds(1).UtcDateTime }
        } };
        image = image with { Values = [image.Values[0] with { Values = rows }] };
        var owner = new CurrentEstimatedPriceAcquisition(f.Paths, AlbionServerLocation.Europe, [Entry("A")], () => true,
            new(_ => false, (_, _) => { }, (_, _, _) => { }, () => Now));
        await owner.RestoreRecoveryAsync(image); Func<Task> seal = () => owner.SealForCaptureAsync(Target); await seal.Should().ThrowAsync<InvalidOperationException>();
    }
    [TestCase(null)] [TestCase("")] [TestCase(" ")]
    public async Task BlankCatalogNamesCannotBeSilentlyDroppedFromCertifiedGatheringKeys(string? name)
    {
        using var f = new Fixture((name, 1)); await f.Owner.AcquireAsync(Snapshot(Event()));
        Func<Task> seal = () => f.Owner.SealForCaptureAsync(Target); await seal.Should().ThrowAsync<InvalidOperationException>();
    }
    [Test]
    public async Task DuplicateNameDifferentItemAssignmentsAreRejectedAndDuplicatesThatCannotChangeLookupsRemainOrdered()
    {
        using var ambiguous = new Fixture(("A", 1), ("A", 2)); await ambiguous.Owner.AcquireAsync(Snapshot(Event()));
        var image = await ambiguous.Owner.CaptureRecoveryAsync(); image.ItemAssignments!.Select(x => x.ValueOrdinal).Should().Equal(0, null);
        Func<Task> seal = () => ambiguous.Owner.SealForCaptureAsync(Target); await seal.Should().ThrowAsync<InvalidOperationException>();
        using var exact = new Fixture(("A", 1), ("B", 1)); await exact.Owner.AcquireAsync(Snapshot(Event()));
        var certificate = await exact.Owner.SealForCaptureAsync(Target); certificate.Catalog.Select(x => x.Index).Should().Equal(1, 1);
        certificate.Baseline.Values.Should().ContainSingle().Which.UniqueName.Should().Be("A");
    }
    [Test]
    public async Task BaseAliasAndEnchantmentsUseExactAssignedListsInTheCertifiedImage()
    {
        using var f = new Fixture(("A@2", 1), ("A@1", 2), ("A", 3));
        var e2 = Event(2, value: 20); e2 = e2 with { Input = e2.Input with { Item = e2.Input.Item! with { ItemIndex = 2 } } };
        var e3 = Event(3, value: 30); e3 = e3 with { Input = e3.Input with { Item = e3.Input.Item! with { ItemIndex = 3 } } };
        await f.Owner.AcquireAsync(Snapshot(Event(), e2, e3)); var certificate = await f.Owner.SealForCaptureAsync(Target);
        certificate.Baseline.Values.Select(x => (x.UniqueName, x.MarketValueInternal)).Should().Equal(("A@2", 1_234_567L), ("A@1", 20L), ("A", 30L));
    }
    [Test]
    public async Task IncompletePrefixSameCaptureAndRestartCannotBecomeAPreCaptureSeed()
    {
        using var f = new Fixture(); await f.Owner.AcquireAsync(Snapshot(Event()));
        Func<Task> seal = () => f.Owner.SealForCaptureAsync(f.Owner.Checkpoint.CaptureStartedAt!.Value); await seal.Should().ThrowAsync<InvalidOperationException>();
        var restarted = Snapshot(Event()) with { CaptureStartedAt = Target.AddHours(-1) };
        await f.Owner.AcquireAsync(restarted); f.Owner.Checkpoint.Gaps.Should().HaveFlag(CurrentPriceReplayGap.CaptureRestart);
        seal = () => f.Owner.SealForCaptureAsync(Target); await seal.Should().ThrowAsync<InvalidOperationException>();
        using var lost = new Fixture(); await lost.Owner.AcquireAsync(Snapshot(Event(2)));
        seal = () => lost.Owner.SealForCaptureAsync(Target); await seal.Should().ThrowAsync<InvalidOperationException>();
    }
    [Test]
    public async Task SeedRejectsWrongGatheringCatalogServerAndPriorCaptureConsumptionWithoutChangingStorage()
    {
        using var f = new Fixture(); await f.Owner.AcquireAsync(Snapshot(Event())); var certificate = await f.Owner.SealForCaptureAsync(Target);
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var store = GatheringStorageFixtures.Store(directory); var host = GatheringStorageFixtures.Host(store);
        await host.LoadAsync(Target.UtcDateTime); var revision = (await store.LoadAsync()).State!.Revision;
        Func<Task> seed = () => CurrentGatheringPriceBaselineAdapter.SeedAsync(host, certificate, [new(1, "OTHER")]);
        await seed.Should().ThrowAsync<ArgumentException>(); (await store.LoadAsync()).State!.Revision.Should().Be(revision);
        var wrong = new GatheringSessionHost(new GatheringSessionRecordStore(directory.Path, AlbionServerLocation.Asia), _ => new("A", 7), _ => null);
        await wrong.LoadAsync(Target.UtcDateTime); seed = () => CurrentGatheringPriceBaselineAdapter.SeedAsync(wrong, certificate, certificate.Catalog);
        await seed.Should().ThrowAsync<InvalidOperationException>();
        var capture = new CharacterCaptureFixtures { CaptureStartedAt = Target }; capture.Join(at: Target.AddSeconds(1)); await host.ApplyAsync(capture.Snapshot());
        seed = () => CurrentGatheringPriceBaselineAdapter.SeedAsync(host, certificate, certificate.Catalog); await seed.Should().ThrowAsync<InvalidOperationException>();
    }
    [Test]
    public async Task KnownEmptyCompletedPrefixCanSeedZeroPricesAndSealingCancellationDoesNotStopTheOwner()
    {
        using var f = new Fixture(); await f.Owner.AcquireAsync(Snapshot());
        using var cancel = new CancellationTokenSource(); cancel.Cancel(); Func<Task> seal = () => f.Owner.SealForCaptureAsync(Target, cancel.Token);
        await seal.Should().ThrowAsync<OperationCanceledException>();
        (await f.Owner.AcquireAsync(Snapshot(Event()))).Observed.Should().Be(1);
        using var empty = new Fixture(); await empty.Owner.AcquireAsync(Snapshot());
        (await empty.Owner.SealForCaptureAsync(Target)).Baseline.Values.Should().BeEmpty();
    }
    [Test]
    public async Task SealingRequiresThePinnedCatalogOwnerToRemainReady()
    {
        using var f = new Fixture(); await f.Owner.AcquireAsync(Snapshot(Event())); f.Ready = false;
        Func<Task> seal = () => f.Owner.SealForCaptureAsync(Target); await seal.Should().ThrowAsync<InvalidOperationException>();
        f.Ready = true; (await f.Owner.SealForCaptureAsync(Target)).Baseline.Values.Should().ContainSingle();
    }
}
