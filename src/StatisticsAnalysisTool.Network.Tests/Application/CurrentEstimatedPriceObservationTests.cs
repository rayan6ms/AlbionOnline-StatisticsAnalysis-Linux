using System.Collections.ObjectModel;
using System.Text.Json;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Items;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;
using StatisticsAnalysisTool.WindowsContracts.TestsSupport;
using Native = StatisticsAnalysisTool.EstimatedMarketValue;
using NativeQuality = StatisticsAnalysisTool.Common.ItemQuality;
using static StatisticsAnalysisTool.Network.Tests.Application.CurrentEstimatedPriceContractTests;
using static StatisticsAnalysisTool.Network.Tests.Application.CurrentItemFavoritesContractTests;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class CurrentEstimatedPriceObservationTests
{
    private sealed class Fixture : IDisposable
    {
        private readonly DashboardStorageFixtures.DirectoryScope _directory = new();
        internal readonly CurrentEstimatedMarketValueHost Host;
        internal readonly ItemFavoritesReference Items;
        internal readonly EstimatedPriceReference Source;
        internal int CurrentClockReads, SourceClockReads;
        internal DateTime Clock = Now;
        internal readonly List<string> Changes = [], NativeChanges = [];
        internal Fixture(params (string Name, int Index)[] entries)
        {
            Host = new(new IsolatedServerUserDataPaths(_directory.Path).ForServer(AlbionServerLocation.Europe),
                new(entries.Select(x => Entry(x.Name, x.Index))));
            Items = CurrentEstimatedPriceContractTests.Items();
            Items.Items = new(entries.Select(x => new ItemFavoritesReference.Item { UniqueName = x.Name, Index = x.Index }));
            Source = new(Items, () => "prices", _ => Task.FromResult(new List<Native.EstimatedMarketValueDto>()))
            { UtcNow = () => { SourceClockReads++; return Clock; } };
            foreach (var item in Host.Catalog.Items) item.PropertyChanged += (_, args) => Changes.Add(item.Metadata.Index + ":" + args.PropertyName);
            foreach (var item in Items.Items) item.PriceChanged = name => NativeChanges.Add(item.Index + ":" + name);
        }
        internal void Observe(int id, long value, TrackingItemQuality quality = TrackingItemQuality.Unknown)
        {
            Host.Observe(id, value, () => { CurrentClockReads++; return Clock; }, quality);
            Source.Add(id, value, (NativeQuality)quality); Compare();
        }
        internal void Compare()
        {
            JsonSerializer.Serialize(Host.Values.Select(CurrentEstimatedMarketValueMapping.Mapping))
                .Should().Be(JsonSerializer.Serialize(Source.Values.Select(Native.EstimatesMarketValueMapping.Mapping)));
            Changes.Should().Equal(NativeChanges); CurrentClockReads.Should().Be(SourceClockReads);
            Host.Catalog.Items.Select(x => x.AverageEstMarketValue).Should().Equal(Items.Items.Select(x => x.AverageEstMarketValue));
        }
        internal async Task Load(List<CurrentEstimatedMarketValueDto> values)
        {
            await Host.LoadAsync(() => Task.FromResult(values));
            Source.Values = new(CurrentEstimatedPriceContractTests.Native(values).Where(x => x.EstimatedMarketValueDtos is not null).Select(Native.EstimatesMarketValueMapping.Mapping));
        }
        public void Dispose() => _directory.Dispose();
    }

    [TestCase(0, 1L)] [TestCase(-1, 1L)] [TestCase(int.MaxValue, 1L)] [TestCase(1, 0L)] [TestCase(1, -1L)] [TestCase(1, long.MinValue)]
    public void RejectedIndexValueAndMissingCatalogItemDoNotReadClockOrMutate(int id, long value)
    {
        using var fixture = new Fixture(("A", 1)); fixture.Observe(id, value); fixture.CurrentClockReads.Should().Be(0); fixture.Host.Values.Should().BeEmpty();
    }

    [TestCase(-1)] [TestCase(0)] [TestCase(1)] [TestCase(2)] [TestCase(3)] [TestCase(4)] [TestCase(77)]
    public async Task NewUpdateAndAppendKeepNativeClockQualityRowOrderAndListReferences(int quality)
    {
        using var fixture = new Fixture(("A", 1)); var dto = Row(); dto.EstimatedMarketValueDtos!.Add(new() { Ticks = Now.AddTicks(-1).Ticks, MarketValueInternal = 17, Quality = TrackingItemQuality.Unknown });
        await fixture.Load([dto]); var list = fixture.Host.Values[0].EstimatedMarketValues; var first = list![0]; var second = list[1];
        fixture.Clock = Now.AddSeconds(1); fixture.Observe(1, long.MaxValue, (TrackingItemQuality)quality);
        fixture.Host.Catalog.Items[0].EstimatedMarketValues.Should().BeSameAs(list); list[1].Should().BeSameAs(second); second.MarketValueInternal.Should().Be(17);
        if (quality == -1) { list[0].Should().BeSameAs(first); first.Timestamp.Kind.Should().Be(DateTimeKind.Utc); }
        else { list.Should().HaveCount(3); list[0].Should().BeSameAs(first); first.Timestamp.Kind.Should().Be(DateTimeKind.Unspecified); }
        fixture.Clock = Now.AddSeconds(2); fixture.Observe(1, 19_999, (TrackingItemQuality)quality);
        fixture.Observe(1, 10_001, TrackingItemQuality.Excellent); fixture.Host.Catalog.Items[0].EstimatedMarketValues.Should().BeSameAs(list);
    }

    [TestCase(null)] [TestCase("")] [TestCase(" ")] [TestCase("A")]
    public void NumericIndexIncludesRawBlankNamesAndNameAssignmentResolvesFirstDuplicate(string? name)
    {
        using var fixture = new Fixture((name!, 2), ("other", 2), (name!, 3)); fixture.Observe(3, 1_234_567);
        fixture.Host.Values.Should().ContainSingle(); fixture.Host.Values[0].UniqueItemName.Should().Be(name);
        fixture.Host.Catalog.ResolveIndex(2).Should().BeSameAs(fixture.Host.Catalog.Items[0]);
        fixture.Host.Catalog.ResolveIndex(null).Should().BeNull();
        fixture.Host.Catalog.Items[2].EstimatedMarketValues.Should().BeNull();
        if (name is null or "") fixture.Host.Catalog.Items[0].EstimatedMarketValues.Should().BeNull();
        else fixture.Host.Catalog.Items[0].EstimatedMarketValues.Should().BeSameAs(fixture.Host.Values[0].EstimatedMarketValues);
        fixture.Observe(2, 25_000);
    }

    [Test]
    public async Task FirstDuplicateItemAndQualityWinAndEnchantmentsRemainDistinct()
    {
        using var fixture = new Fixture(("A@2", 1), ("A@1", 2), ("A", 3));
        await fixture.Load([Row("A@2", 1), Row("A@2", 2), Row("A", 3)]); var duplicate = fixture.Host.Values[1].EstimatedMarketValues![0];
        fixture.Observe(1, 100_000); fixture.Host.Values[1].EstimatedMarketValues![0].Should().BeSameAs(duplicate); duplicate.MarketValueInternal.Should().Be(2);
        fixture.Observe(2, 200_000); fixture.Host.Values.Select(x => x.UniqueItemName).Should().Equal("A@2", "A@2", "A", "A@1");
    }

    [TestCase("nullrow")] [TestCase("nulllist")] [TestCase("nullquality")]
    public async Task InvalidExistingStateFailsAfterTheClockWithoutCreatingOrAssigningANewRow(string fault)
    {
        using var fixture = new Fixture(("A", 1)); await fixture.Load([Row()]);
        if (fault == "nullrow") { ((ObservableCollection<CurrentEstimatedMarketValueObject>)fixture.Host.Values).Insert(0, null!); fixture.Source.Values.Insert(0, null!); }
        else if (fault == "nulllist") { fixture.Host.Values[0].EstimatedMarketValues = null; fixture.Source.Values[0].EstimatedMarketValues = null; }
        else { fixture.Host.Values[0].EstimatedMarketValues!.Insert(0, null!); fixture.Source.Values[0].EstimatedMarketValues.Insert(0, null!); }
        Exception? a = null, b = null;
        try { fixture.Host.Observe(1, 1, () => Now); } catch (Exception ex) { a = ex; }
        try { fixture.Source.Add(1, 1); } catch (Exception ex) { b = ex; }
        a.Should().NotBeNull(); a!.GetType().Should().Be(b!.GetType()); fixture.Changes.Should().BeEmpty();
    }

    [TestCase("new")] [TestCase("update")] [TestCase("append")]
    public async Task NotificationFailureRetainsCollectionAndQualityMutationBeforeItPropagates(string kind)
    {
        using var fixture = new Fixture(("A", 1)); if (kind != "new") await fixture.Load([Row()]);
        fixture.Host.Catalog.Items[0].PropertyChanged += (_, _) => throw new IOException("observer"); fixture.Items.Items[0].PriceChanged += _ => throw new IOException("observer");
        var quality = kind == "append" ? TrackingItemQuality.Normal : TrackingItemQuality.Unknown;
        fixture.Host.Invoking(x => x.Observe(1, 100_001, () => Now, quality)).Should().Throw<IOException>();
        fixture.Source.Invoking(x => x.Add(1, 100_001, (NativeQuality)quality)).Should().Throw<IOException>();
        JsonSerializer.Serialize(fixture.Host.Values.Select(CurrentEstimatedMarketValueMapping.Mapping)).Should().Be(JsonSerializer.Serialize(fixture.Source.Values.Select(Native.EstimatesMarketValueMapping.Mapping)));
        fixture.Host.Catalog.Items[0].EstimatedMarketValues.Should().BeSameAs(fixture.Host.Values[0].EstimatedMarketValues); fixture.Changes.Should().Equal(fixture.NativeChanges);
    }

    [TestCase(DateTimeKind.Local)] [TestCase(DateTimeKind.Unspecified)]
    public void NonUtcCallerClockIsRejectedBeforeAnyObservationMutation(DateTimeKind kind)
    {
        using var fixture = new Fixture(("A", 1)); fixture.Host.Invoking(x => x.Observe(1, 1, () => DateTime.SpecifyKind(Now, kind))).Should().Throw<ArgumentException>();
        fixture.Host.Values.Should().BeEmpty(); fixture.Host.Catalog.Items[0].EstimatedMarketValues.Should().BeNull();
    }
}
