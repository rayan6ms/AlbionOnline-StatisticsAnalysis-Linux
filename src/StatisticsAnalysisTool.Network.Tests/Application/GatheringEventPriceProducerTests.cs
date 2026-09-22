using FluentAssertions;
using NUnit.Framework;
using System.Globalization;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network;
using StatisticsAnalysisTool.Network.Tracking;
using static StatisticsAnalysisTool.Network.Tests.Application.CharacterCaptureFixtures;
using static StatisticsAnalysisTool.Network.Tests.Application.GatheringStorageFixtures;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class GatheringEventPriceProducerTests
{
    private static void Price(CharacterCaptureFixtures fixture, int index, long price, int? quality = null,
        DateTimeOffset? packetTime = null)
    {
        var parameters = new Dictionary<byte, object> { [0] = 800L, [1] = index, [4] = price };
        if (quality.HasValue) parameters[6] = quality.Value;
        fixture.Accumulator.Add(new EventPacket((short) (quality.HasValue ? EventCodes.NewEquipmentItem : EventCodes.NewSimpleItem), parameters),
            packetTime ?? fixture.Next());
    }
    private static void Harvest(CharacterCaptureFixtures fixture, int index = 50, long resource = 20)
        => fixture.Accumulator.Add(new EventPacket((short) EventCodes.HarvestFinished,
            new() { [0] = 100L, [3] = resource, [4] = index, [5] = 3 }), fixture.Next());

    [Test]
    public async Task Backfill_UsesOriginalNameAtEventAndNeverLaterObservationInTheSameSnapshot()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var fixture = new CharacterCaptureFixtures(); fixture.Join();
        Harvest(fixture); Price(fixture, 50, 125_678); Price(fixture, 51, 999_000); Harvest(fixture, 51);
        Price(fixture, 50, 9_999_999); Harvest(fixture, 51);
        var host = Host(Store(directory)); await host.LoadAsync(Start.UtcDateTime); await host.ApplyAsync(fixture.Snapshot());
        var row = host.Current.Rows.Should().ContainSingle().Subject;
        row.UniqueItemName.Should().Be("ITEM_50"); row.EstimatedMarketValueInternal.Should().Be(125_678);
        row.GainedStandardAmount.Should().Be(9); host.Current.HasIncompleteContext.Should().BeFalse();
        (await Store(directory).LoadAsync()).State!.Prices.Values.Single(x => x.UniqueName == "ITEM_50")
            .MarketValueInternal.Should().Be(9_999_999);
    }

    [Test]
    public async Task Prices_AreKeyedByUniqueNameAcrossIndexesAndByServer()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var fixture = new CharacterCaptureFixtures(); fixture.Join();
        Price(fixture, 150, 345_678); fixture.Accumulator.SetCurrentServer(AlbionServerLocation.Asia); Price(fixture, 150, 8_000_000);
        fixture.Accumulator.SetCurrentServer(AlbionServerLocation.Europe); Harvest(fixture);
        var host = Host(Store(directory), index => new(index is 50 or 150 ? "SAME" : $"ITEM_{index}", 7));
        await host.LoadAsync(Start.UtcDateTime); await host.ApplyAsync(fixture.Snapshot());
        host.Current.Rows.Should().ContainSingle().Which.EstimatedMarketValueInternal.Should().Be(345_678);
        (await Store(directory).LoadAsync()).State!.Prices.Values.Should().ContainSingle();
    }

    [Test]
    public async Task OriginalNameBackfill_ResolvesTheSameCleanFallbackQueryAgainstTheCatalogAtTheEvent()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var fixture = new CharacterCaptureFixtures(); fixture.Join();
        var catalog = new GatheringItemCatalog(new([new ItemCatalogEntry(150, "RESOURCE@1", new Dictionary<string, string>(),
            4, 1, "", "wood", "") { GatheringMetadata = new("wood", "7"), ItemType = ItemCatalogType.Simple }]), CultureInfo.InvariantCulture);
        var host = new GatheringSessionHost(Store(directory), index => new(index == 50 ? "RESOURCE" : index == 150 ? "RESOURCE@1" : "OTHER", 7),
            _ => null, resolveOriginalItemName: name => catalog.Resolve(name)?.UniqueName);
        await host.LoadAsync(Start.UtcDateTime); Harvest(fixture); await host.ApplyAsync(fixture.Snapshot());
        Price(fixture, 150, 120_789); Harvest(fixture, 51); await host.ApplyAsync(fixture.Snapshot());
        var row = host.Current.Rows.Should().ContainSingle().Subject;
        row.UniqueItemName.Should().Be("RESOURCE"); row.EstimatedMarketValueInternal.Should().Be(120_789);
    }

    [Test]
    public async Task CatalogConstructor_UsesValidatedSimpleItemFameOncePerRowAndCanonicalPrices()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var fixture = new CharacterCaptureFixtures(); fixture.Join();
        var catalog = new GatheringItemCatalog(new([new ItemCatalogEntry(50, "RESOURCE", new Dictionary<string, string>(),
            4, 0, "", "wood", "") { GatheringMetadata = new("wood", "17"), ItemType = ItemCatalogType.Simple }]), CultureInfo.InvariantCulture);
        var host = new GatheringSessionHost(Store(directory), catalog, _ => null);
        await host.LoadAsync(Start.UtcDateTime); Price(fixture, 50, 120_000); Harvest(fixture); Harvest(fixture);
        await host.ApplyAsync(fixture.Snapshot()); var row = host.Current.Rows.Should().ContainSingle().Subject;
        row.GainedFame.Should().Be(17); row.GainedStandardAmount.Should().Be(6); row.EstimatedMarketValueInternal.Should().Be(120_000);
    }

    [TestCase(1, 100_111)]
    [TestCase(2, 100_111)]
    [TestCase(3, 200_222)]
    [TestCase(4, 200_222)]
    [TestCase(5, 300_333)]
    public async Task QualitySelection_UsesIntegerTrimmingAndFirstSortedTieWithCaptureOrder(int count, long expected)
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var fixture = new CharacterCaptureFixtures(); fixture.Join();
        var values = new long[] { 100_111, 200_222, 300_333, 400_444, 1_000_555 };
        for (var i = 0; i < count; i++) Price(fixture, 50, values[i], i + 1, Start.AddHours(-i - 1));
        Harvest(fixture);
        var host = Host(Store(directory)); await host.LoadAsync(Start.UtcDateTime); await host.ApplyAsync(fixture.Snapshot());
        host.Current.Rows.Single().EstimatedMarketValueInternal.Should().Be(expected);
    }

    [Test]
    public async Task FuturePrice_DoesNotBackfillEarlierZeroPriceEvenWhenPacketTimestampIsOlder()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var fixture = new CharacterCaptureFixtures(); fixture.Join();
        Harvest(fixture); Harvest(fixture, 51); Price(fixture, 50, 200_000, packetTime: Start.AddDays(-1));
        var host = Host(Store(directory)); await host.LoadAsync(Start.UtcDateTime); await host.ApplyAsync(fixture.Snapshot());
        host.Current.Rows.Single().EstimatedMarketValueInternal.Should().Be(0);
        Harvest(fixture, 51); await host.ApplyAsync(fixture.Snapshot());
        host.Current.Rows.Single().EstimatedMarketValueInternal.Should().Be(200_000);
    }

    [Test]
    public async Task Restart_PersistsPricesAndCursorsWithoutNeedingOldStreamRows()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var fixture = new CharacterCaptureFixtures(); fixture.Join();
        Price(fixture, 50, 120_001, 1); Price(fixture, 50, 240_002, 2); Price(fixture, 50, 360_003, 3); Harvest(fixture);
        var host = Host(Store(directory)); await host.LoadAsync(Start.UtcDateTime); await host.ApplyAsync(fixture.Snapshot());
        var restarted = Host(Store(directory)); await restarted.LoadAsync(Start.UtcDateTime); Harvest(fixture, resource: 21);
        await restarted.ApplyAsync(fixture.Snapshot() with { EstimatedMarketValueEvents = [] });
        restarted.Current.Rows.Should().HaveCount(2).And.OnlyContain(x => x.EstimatedMarketValueInternal == 240_002);
        restarted.Current.HasIncompleteContext.Should().BeFalse();
        (await Store(directory).LoadAsync()).State!.Prices.LastSequence.Should().Be(3);
    }

    [TestCase("gap")]
    [TestCase("order")]
    [TestCase("metadata")]
    public async Task MissingPriceProof_IsExplicitAndCannotBackfillOriginalNameFromAnIncompleteSelection(string missing)
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var fixture = new CharacterCaptureFixtures(); fixture.Join(); Harvest(fixture);
        Price(fixture, 50, 100_000, 1); Price(fixture, 50, 900_000, 2); Harvest(fixture, 51);
        var snapshot = fixture.Snapshot();
        if (missing == "gap") snapshot = snapshot with { EstimatedMarketValueEvents = [snapshot.EstimatedMarketValueEvents[1]] };
        if (missing == "order") snapshot = snapshot with { EstimatedMarketValueEvents = snapshot.EstimatedMarketValueEvents
            .Select(x => x with { CaptureSequence = null }).ToArray() };
        var host = Host(Store(directory), missing == "metadata" ? index => index == 50 ? null : new($"ITEM_{index}", 7) : null);
        await host.LoadAsync(Start.UtcDateTime);
        if (missing == "metadata")
        {
            // Seed the original row using a ready adapter, then lose catalog resolution for the price event.
            var seed = Host(Store(directory)); await seed.LoadAsync(Start.UtcDateTime);
            await seed.ApplyAsync(snapshot with { GatheringEvents = [snapshot.GatheringEvents[0]], LatestGatheringEventSequence = 1,
                EstimatedMarketValueEvents = [], LatestEstimatedMarketValueEventSequence = null,
                LatestCaptureSequence = snapshot.GatheringEvents[0].CaptureSequence });
            host = Host(Store(directory), index => index == 50 ? null : new($"ITEM_{index}", 7));
            await host.LoadAsync(Start.UtcDateTime); // recovery closes row; the price proof is still explicitly incomplete
        }
        await host.ApplyAsync(snapshot); host.Current.HasIncompleteContext.Should().BeTrue();
        host.Current.Rows.First().EstimatedMarketValueInternal.Should().Be(0);
        (await Store(directory).LoadAsync()).State!.Prices.IsIncomplete.Should().BeTrue();
    }

    [Test]
    public async Task OlderCapture_CannotReplaceCommittedPricesOrAdvanceCursors()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var first = new CharacterCaptureFixtures(); first.Join(); Price(first, 50, 100_000);
        var host = Host(Store(directory)); await host.LoadAsync(Start.UtcDateTime); await host.ApplyAsync(first.Snapshot());
        var next = new CharacterCaptureFixtures { CaptureStartedAt = Start.AddMinutes(2) }; next.Join(); Price(next, 50, 300_000); Harvest(next);
        await host.ApplyAsync(next.Snapshot()); var committed = (await Store(directory).LoadAsync()).State!;
        await host.ApplyAsync(first.Snapshot()); var actual = (await Store(directory).LoadAsync()).State!;
        actual.Revision.Should().Be(committed.Revision); actual.Prices.Should().BeEquivalentTo(committed.Prices);
    }

    [TestCase("cursor")]
    [TestCase("duplicate")]
    [TestCase("quality")]
    [TestCase("capture")]
    [TestCase("evidence")]
    public async Task Store_RejectsMalformedPriceMetadataWithoutWriting(string invalid)
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope();
        var observation = new GatheringPriceObservation("ITEM", TrackingItemQuality.Normal, 100_000, Start);
        var prices = invalid switch
        {
            "cursor" => new GatheringPriceCheckpoint { LastSequence = -1 },
            "duplicate" => new GatheringPriceCheckpoint { Values = [observation, observation] },
            "quality" => new GatheringPriceCheckpoint { Values = [observation with { Quality = (TrackingItemQuality) 99 }] },
            "capture" => new GatheringPriceCheckpoint { CaptureStartedAt = Start },
            _ => new GatheringPriceCheckpoint { IsIncomplete = true }
        };
        var store = Store(directory); var result = await store.CommitAsync([], State([]) with { Prices = prices }, Guid.Empty);
        result.Succeeded.Should().BeFalse(); result.Error.Should().Contain("price metadata");
        (await store.LoadAsync()).State.Should().BeNull();
    }
}
