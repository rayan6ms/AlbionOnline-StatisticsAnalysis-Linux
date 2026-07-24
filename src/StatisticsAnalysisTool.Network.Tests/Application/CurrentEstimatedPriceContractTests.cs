using System.Collections.ObjectModel;
using System.Text.Json;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Items;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;
using StatisticsAnalysisTool.WindowsContracts.TestsSupport;
using Wpf = StatisticsAnalysisTool.EstimatedMarketValue;
using WpfQuality = StatisticsAnalysisTool.Common.ItemQuality;
using static StatisticsAnalysisTool.Network.Tests.Application.CurrentItemFavoritesContractTests;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class CurrentEstimatedPriceContractTests
{
    internal static readonly DateTime Now = new(2026, 10, 7, 12, 0, 0, DateTimeKind.Utc);
    internal static CurrentEstimatedMarketValueDto Row(string? name = "A", long value = 1_234_567) => new()
    {
        UniqueItemName = name, EstimatedMarketValueDtos = [new() { Ticks = Now.Ticks, MarketValueInternal = value, Quality = TrackingItemQuality.Unknown }]
    };
    internal static Task<List<CurrentEstimatedMarketValueDto>> Read(string path, StagedFileLoadLocks locks)
        => StagedFileLoadSequence.LoadAsync<List<CurrentEstimatedMarketValueDto>>(path, locks.Get,
            StagedFileRead.TryLoadAsync<List<CurrentEstimatedMarketValueDto>>, (_, _) => { });
    internal static CurrentEstimatedMarketValueHost Host(ServerUserDataScope scope, params string[] names)
        => new(scope, new(names.Select((name, i) => Entry(name, i + 1))));
    internal static ItemFavoritesReference Items(params string[] names)
    {
        var items = new ItemFavoritesReference(() => "unused", _ => Task.FromResult(new List<string>()));
        items.Items = new(names.Select((name, i) => new ItemFavoritesReference.Item { UniqueName = name, Index = i + 1 })); return items;
    }
    internal static List<Wpf.EstimatedMarketValueDto> Native(List<CurrentEstimatedMarketValueDto> values)
        => JsonSerializer.Deserialize<List<Wpf.EstimatedMarketValueDto>>(JsonSerializer.Serialize(values))!;
    private static string Image(CurrentEstimatedMarketValueHost host)
        => JsonSerializer.Serialize(host.Values.Select(CurrentEstimatedMarketValueMapping.Mapping));
    private static string Image(EstimatedPriceReference source)
        => JsonSerializer.Serialize(source.Values.Select(Wpf.EstimatesMarketValueMapping.Mapping));

    private static IEnumerable<TestCaseData> FixedPoints()
        => new long[] { long.MinValue, long.MinValue + 1, -20_001, -10_000, -9_999, -1, 0, 1, 9_999, 10_000, 10_001, long.MaxValue }
            .SelectMany(value => new[] { -1, 0, 4, 77 }.Select(quality => new TestCaseData(value, quality)));
    [TestCaseSource(nameof(FixedPoints))]
    public void ActualNativeMappingAndFixedPointConversionsKeepRawSignedValuesAndUndefinedQualities(long value, int quality)
    {
        var dto = Row(); dto.EstimatedMarketValueDtos![0].MarketValueInternal = value; dto.EstimatedMarketValueDtos[0].Quality = (TrackingItemQuality)quality;
        var current = CurrentEstimatedMarketValueMapping.Mapping(dto); var source = Wpf.EstimatesMarketValueMapping.Mapping(Native([dto])[0]);
        current.EstimatedMarketValues![0].IntegerValue.Should().Be(source.EstimatedMarketValues[0].MarketValue.IntegerValue);
        current.EstimatedMarketValues[0].Timestamp.Kind.Should().Be(DateTimeKind.Unspecified);
        JsonSerializer.Serialize(CurrentEstimatedMarketValueMapping.Mapping(current)).Should().Be(JsonSerializer.Serialize(Wpf.EstimatesMarketValueMapping.Mapping(source)));
        current.EstimatedMarketValues[0].Should().NotBeSameAs(dto.EstimatedMarketValueDtos[0]);
    }

    [TestCase(0L)] [TestCase(1L)] [TestCase(3155378975999999999L)]
    public void TicksMappingUsesUnspecifiedDateTimeWithoutUtcConversion(long ticks)
    {
        var dto = Row(); dto.EstimatedMarketValueDtos![0].Ticks = ticks;
        var row = CurrentEstimatedMarketValueMapping.Mapping(dto).EstimatedMarketValues![0];
        var source = Wpf.EstimatesMarketValueMapping.Mapping(Native([dto])[0]).EstimatedMarketValues[0];
        row.Timestamp.Should().Be(source.Timestamp); row.Timestamp.Kind.Should().Be(source.Timestamp.Kind);
    }

    private static IEnumerable<TestCaseData> Selections()
    {
        yield return new TestCaseData(null); yield return new TestCaseData(Array.Empty<long>());
        foreach (var values in new long[][] { [1], [19_999, 10_001], [-1, -9999], [0, 10_000, 1_000_000],
            [0, 10_000, 30_000, 1_000_000], [0, 19_999, 10_001, 100_000], [long.MinValue, -1, 0, 1, long.MaxValue],
            [long.MaxValue, long.MinValue], [99_999, 10_001, 10_009, 90_001, 91_001], [0, 10_000, 20_000, 30_000, 99_000] })
        { yield return new TestCaseData(values); yield return new TestCaseData(values.Reverse().ToArray()); }
    }
    [TestCaseSource(nameof(Selections))]
    public void SelectionMatchesFrozenSourceStableTiesTruncationTrimAndEmptyDefaults(long[]? values)
    {
        var current = values?.Select((x, i) => new CurrentEstimatedQualityValue { MarketValueInternal = x, Quality = (TrackingItemQuality)i, Timestamp = Now.AddTicks(i) }).ToList();
        var native = current?.Select(x => new Wpf.EstQualityValue { MarketValue = StatisticsAnalysisTool.Common.FixPoint.FromInternalValue(x.MarketValueInternal),
            Quality = (WpfQuality)x.Quality, Timestamp = x.Timestamp }).ToList();
        var source = EstimatedPriceReference.CalculateNearestToAverage(native!); var actual = EstimatedMarketValueSelection.CalculateNearestToAverage(current);
        actual.MarketValueInternal.Should().Be(source.MarketValue.InternalValue); actual.Timestamp.Should().Be(source.Timestamp);
        ((int)actual.Quality).Should().Be((int)source.Quality);
        if (current is { Count: > 0 }) current.IndexOf(actual).Should().Be(native!.IndexOf(source));
        else actual.Should().NotBeSameAs(EstimatedMarketValueSelection.CalculateNearestToAverage(current));
        current?.Select(x => x.MarketValueInternal).Should().Equal(values!);
    }

    [TestCase(0)] [TestCase(1)] [TestCase(2)]
    public void NullQualityRowsFailSelectionAtTheSamePhase(int length)
    {
        var current = Enumerable.Repeat<CurrentEstimatedQualityValue>(null!, length).ToList();
        var source = Enumerable.Repeat<Wpf.EstQualityValue>(null!, length).ToList();
        Exception? a = null, b = null;
        try { _ = EstimatedMarketValueSelection.CalculateNearestToAverage(current); } catch (Exception ex) { a = ex; }
        try { _ = EstimatedPriceReference.CalculateNearestToAverage(source); } catch (Exception ex) { b = ex; }
        a?.GetType().Should().Be(b?.GetType());
    }

    [Test]
    public async Task LoadKeepsOrderingAndDuplicatesSkipsNullListsAndBackfillsExactThenFirstBaseByReference()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var paths = new IsolatedServerUserDataPaths(directory.Path);
        var host = Host(paths.ForServer(AlbionServerLocation.Europe), "A@2", "A", "A@1", "A", " B "); var items = Items("A@2", "A", "A@1", "A", " B ");
        var rows = new List<CurrentEstimatedMarketValueDto> { Row("A", 10_000), Row("A@1", 20_000), new() { UniqueItemName = "ignored" },
            Row(null), Row(""), Row("unknown"), Row(" A "), Row("a"), Row(" B ", 40_000), Row("A", 30_000) };
        var source = new EstimatedPriceReference(items, () => "prices", _ => Task.FromResult(Native(rows)));
        await host.LoadAsync(() => Task.FromResult(rows)); await source.LoadFromFileAsync(); Image(host).Should().Be(Image(source));
        var assigned = new List<string>(); var nativeAssigned = new List<string>();
        foreach (var item in host.Catalog.Items) item.PropertyChanged += (_, args) => assigned.Add(item.Metadata.UniqueName + ":" + args.PropertyName);
        foreach (var item in items.Items) item.PriceChanged = name => nativeAssigned.Add(item.UniqueName + ":" + name);
        await host.BackfillAsync(); await source.SetAllEstimatedMarketValuesToItemsAsync(); assigned.Should().Equal(nativeAssigned);
        host.Catalog.Resolve("A")!.EstimatedMarketValues.Should().BeSameAs(host.Values[^1].EstimatedMarketValues);
        host.Catalog.Items[0].EstimatedMarketValues.Should().BeNull(); host.Catalog.Items[3].EstimatedMarketValues.Should().BeNull();
        host.Catalog.Items[2].AverageEstMarketValue.Should().Be(2);
        host.Values[^1].EstimatedMarketValues![0].MarketValueInternal = 999_999;
        host.Catalog.Resolve("A")!.AverageEstMarketValue.Should().Be(99); // Retained list and mutable row, no copied snapshot.
        assigned.Clear(); ItemUserDataRules.Reset(host.Catalog.Items); assigned.Should().BeEmpty();
        host.Catalog.Resolve("A")!.EstimatedMarketValues.Should().BeSameAs(host.Values[^1].EstimatedMarketValues);
    }

    [Test]
    public async Task BaseLookupUsesFirstRawAliasWhenThereIsNoExactItemAndUnknownNamesDoNotClearExistingPrices()
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var host = Host(new IsolatedServerUserDataPaths(directory.Path).ForServer(AlbionServerLocation.Asia), "A@2", "A@1", "B");
        await host.LoadAsync(() => Task.FromResult(new List<CurrentEstimatedMarketValueDto> { Row("A"), Row("B") })); await host.BackfillAsync();
        var previous = host.Catalog.Resolve("B")!.EstimatedMarketValues;
        await host.LoadAsync(() => Task.FromResult(new List<CurrentEstimatedMarketValueDto> { Row("unknown") })); await host.BackfillAsync();
        host.Catalog.Items[0].AverageEstMarketValue.Should().Be(123); host.Catalog.Items[1].EstimatedMarketValues.Should().BeNull();
        host.Catalog.Resolve("B")!.EstimatedMarketValues.Should().BeSameAs(previous);
    }

    [TestCase("reader")] [TestCase("nullroot")] [TestCase("nullrow")] [TestCase("nullquality")] [TestCase("ticksnegative")] [TestCase("ticksoverflow")]
    public async Task FailedReadOrMappingRetainsPreviousCollectionAndItemListsWithoutPublishingPrefix(string fault)
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var host = Host(new IsolatedServerUserDataPaths(directory.Path).ForServer(AlbionServerLocation.Europe), "A");
        var items = Items("A"); var rows = new List<CurrentEstimatedMarketValueDto> { Row() };
        var source = new EstimatedPriceReference(items, () => "prices", _ => fault == "reader" && rows.Count > 1 ? throw new IOException("read") : Task.FromResult(rows is null ? null! : Native(rows)));
        await host.LoadAsync(() => Task.FromResult(rows)); await source.LoadFromFileAsync(); await host.BackfillAsync(); await source.SetAllEstimatedMarketValuesToItemsAsync();
        var old = host.Values; var oldSource = source.Values; var assigned = host.Catalog.Items[0].EstimatedMarketValues;
        rows = [Row("A", 1), Row("A", 2)];
        if (fault == "nullroot") rows = null!;
        if (fault == "nullrow") rows[1] = null!;
        if (fault == "nullquality") rows[1].EstimatedMarketValueDtos = [null!];
        if (fault.StartsWith("ticks")) rows[1].EstimatedMarketValueDtos![0].Ticks = fault == "ticksnegative" ? -1 : long.MaxValue;
        Exception? a = null, b = null;
        try { await host.LoadAsync(() => fault == "reader" ? throw new IOException("read") : Task.FromResult(rows)); } catch (Exception ex) { a = ex; }
        try { await source.LoadFromFileAsync(); } catch (Exception ex) { b = ex; }
        a.Should().NotBeNull(); a!.GetType().Should().Be(b!.GetType()); host.Values.Should().BeSameAs(old); source.Values.Should().BeSameAs(oldSource);
        host.Catalog.Items[0].EstimatedMarketValues.Should().BeSameAs(assigned);
    }

    [TestCase("EstimatedMarketValues")] [TestCase("AverageEstMarketValue")] [TestCase("LastEstimatedUpdateTimeString")] [TestCase("EstimatedMarketValueStatus")]
    public async Task NotificationFailureRetainsAssignedListAndEarlierItemsAndStopsTrailingBackfill(string broken)
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var host = Host(new IsolatedServerUserDataPaths(directory.Path).ForServer(AlbionServerLocation.Europe), "A", "B", "C");
        var items = Items("A", "B", "C"); var rows = new List<CurrentEstimatedMarketValueDto> { Row("A"), Row("B"), Row("C") };
        var source = new EstimatedPriceReference(items, () => "prices", _ => Task.FromResult(Native(rows)));
        await host.LoadAsync(() => Task.FromResult(rows)); await source.LoadFromFileAsync(); var calls = new List<string>(); var nativeCalls = new List<string>();
        foreach (var item in host.Catalog.Items) item.PropertyChanged += (_, args) => { calls.Add(item.Metadata.UniqueName + ":" + args.PropertyName); if (item.Metadata.UniqueName == "B" && args.PropertyName == broken) throw new IOException("notification"); };
        foreach (var item in items.Items) item.PriceChanged = name => { nativeCalls.Add(item.UniqueName + ":" + name); if (item.UniqueName == "B" && name == broken) throw new IOException("notification"); };
        await ((Func<Task>)host.BackfillAsync).Should().ThrowAsync<IOException>(); await ((Func<Task>)source.SetAllEstimatedMarketValuesToItemsAsync).Should().ThrowAsync<IOException>();
        calls.Should().Equal(nativeCalls); host.Catalog.Items[0].EstimatedMarketValues.Should().BeSameAs(host.Values[0].EstimatedMarketValues);
        host.Catalog.Items[1].EstimatedMarketValues.Should().BeSameAs(host.Values[1].EstimatedMarketValues); host.Catalog.Items[2].EstimatedMarketValues.Should().BeNull();
    }

    [TestCase("replace")] [TestCase("append")] [TestCase("remove")] [TestCase("replaceRow")]
    public async Task AsyncEnumerationSamplesCollectionOnceAndPreservesSourceReentrantMutationSemantics(string mutation)
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var host = Host(new IsolatedServerUserDataPaths(directory.Path).ForServer(AlbionServerLocation.Europe), "A", "B", "C");
        var items = Items("A", "B", "C"); var rows = new List<CurrentEstimatedMarketValueDto> { Row("A"), Row("B") };
        var source = new EstimatedPriceReference(items, () => "prices", _ => Task.FromResult(Native(rows)));
        await host.LoadAsync(() => Task.FromResult(rows)); await source.LoadFromFileAsync();
        var observed = host.Values; var nativeObserved = source.Values; var calls = new List<string>(); var nativeCalls = new List<string>();
        var changed = false; var nativeChanged = false;
        foreach (var item in host.Catalog.Items) item.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName != "EstimatedMarketValues") return; calls.Add(item.Metadata.UniqueName);
            if (changed) return; changed = true;
            if (mutation == "replace") host.LoadAsync(() => Task.FromResult(new List<CurrentEstimatedMarketValueDto> { Row("C") })).GetAwaiter().GetResult();
            else if (mutation == "append") ((ObservableCollection<CurrentEstimatedMarketValueObject>)observed).Add(CurrentEstimatedMarketValueMapping.Mapping(Row("C")));
            else if (mutation == "remove") ((ObservableCollection<CurrentEstimatedMarketValueObject>)observed).RemoveAt(1);
            else ((ObservableCollection<CurrentEstimatedMarketValueObject>)observed)[1] = CurrentEstimatedMarketValueMapping.Mapping(Row("C"));
        };
        foreach (var item in items.Items) item.PriceChanged = name =>
        {
            if (name != "EstimatedMarketValues") return; nativeCalls.Add(item.UniqueName);
            if (nativeChanged) return; nativeChanged = true;
            if (mutation == "replace") source.Values = new([Wpf.EstimatesMarketValueMapping.Mapping(Native([Row("C")])[0])]);
            else if (mutation == "append") nativeObserved.Add(Wpf.EstimatesMarketValueMapping.Mapping(Native([Row("C")])[0]));
            else if (mutation == "remove") nativeObserved.RemoveAt(1);
            else nativeObserved[1] = Wpf.EstimatesMarketValueMapping.Mapping(Native([Row("C")])[0]);
        };
        Exception? a = null, b = null;
        try { await host.BackfillAsync(); } catch (Exception ex) { a = ex; }
        try { await source.SetAllEstimatedMarketValuesToItemsAsync(); } catch (Exception ex) { b = ex; }
        a?.GetType().Should().Be(b?.GetType()); calls.Should().Equal(nativeCalls);
        if (mutation == "replace") { calls.Should().Equal("A", "B"); host.Values.Should().NotBeSameAs(observed); }
    }

    [Test]
    public async Task MappingAndAssignmentKeepCallerSynchronizationContextAfterTheReaderAwait()
    {
        foreach (var native in new[] { false, true })
        {
            using var directory = new DashboardStorageFixtures.DirectoryScope(); var host = Host(new IsolatedServerUserDataPaths(directory.Path).ForServer(AlbionServerLocation.Europe), "A");
            var items = Items("A"); var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var context = new InlineContext(); var previous = SynchronizationContext.Current; Task loading;
            host.Catalog.Items[0].PropertyChanged += (_, _) => SynchronizationContext.Current.Should().BeSameAs(context);
            items.Items[0].PriceChanged = _ => SynchronizationContext.Current.Should().BeSameAs(context);
            var source = new EstimatedPriceReference(items, () => "prices", async _ => { await gate.Task; return Native([Row()]); });
            try
            {
                SynchronizationContext.SetSynchronizationContext(context);
                loading = native ? LoadSource() : LoadHost();
                async Task LoadSource() { await source.LoadFromFileAsync(); await source.SetAllEstimatedMarketValuesToItemsAsync(); }
                async Task LoadHost() { await host.LoadAsync(async () => { await gate.Task; return [Row()]; }); await host.BackfillAsync(); }
            }
            finally { SynchronizationContext.SetSynchronizationContext(previous); }
            gate.SetResult(); await loading.WaitAsync(TimeSpan.FromSeconds(10)); context.Posts.Should().BeGreaterThan(0);
        }
    }
    private sealed class InlineContext : SynchronizationContext
    {
        internal int Posts;
        public override void Post(SendOrPostCallback callback, object? state)
        {
            Posts++; var previous = Current;
            try { SetSynchronizationContext(this); callback(state); } finally { SetSynchronizationContext(previous); }
        }
    }

    private static IEnumerable<string> Files() => new[] { "[]", "null", "[null]", "{}", "broken", "[{\"Name\":\"A\"}]", "[{\"Name\":\"A\",\"EstValues\":null}]",
        "[{\"Name\":\"A\",\"EstValues\":[]}]", "[{\"Name\":\"A\",\"EstValues\":[{}]}]", "[{\"Name\":null,\"EstValues\":[{}]}]", "[{\"name\":\"A\",\"estValues\":[{}]}]",
        "[{\"Name\":\"A\",\"EstValues\":[{\"TS\":1,\"MV\":-1,\"Q\":77,\"ignored\":true}]}]", "[{\"EstValues\":[null]}]", "[{\"EstValues\":[{\"TS\":-1}]}]",
        "[{\"EstValues\":[{\"TS\":3155378976000000000}]}]", "[{\"EstValues\":[{\"MV\":9223372036854775808}]}]", "[{\"EstValues\":[{\"MV\":\"1\"}]}]",
        "[{\"EstValues\":[{\"Q\":\"Normal\"}]}]", "[{\"EstValues\":[{\"Q\":2147483648}]}]", "[{\"EstValues\":[{\"TS\":null}]}]", "[{\"Name\":1,\"EstValues\":[]}]",
        "[{\"Name\":\"old\",\"Name\":\"A\",\"EstValues\":[{\"MV\":1,\"MV\":2}]}]", "[{\"EstValues\":true}]", "[{\"EstValues\":[{\"MV\":1.5}]}]" };
    [TestCaseSource(nameof(Files))]
    public async Task ActualNativeSchemaAndStagedReaderAgreeOnMissingNullMalformedAndInvalidRows(string json)
    {
        using var directory = new DashboardStorageFixtures.DirectoryScope(); var path = Path.Combine(directory.Path, "prices.json"); File.WriteAllText(path, json);
        var locks = new StagedFileLoadLocks(); var current = await Read(path, locks);
        var native = await StagedFileLoadSequence.LoadAsync<List<Wpf.EstimatedMarketValueDto>>(path, locks.Get, StagedFileRead.TryLoadAsync<List<Wpf.EstimatedMarketValueDto>>, (_, _) => { });
        JsonSerializer.Serialize(current).Should().Be(JsonSerializer.Serialize(native));
        var host = Host(new IsolatedServerUserDataPaths(directory.Path).ForServer(AlbionServerLocation.Europe), "A");
        var source = new EstimatedPriceReference(Items("A"), () => path, _ => Task.FromResult(native));
        Exception? a = null, b = null;
        try { await host.LoadAsync(() => Task.FromResult(current)); } catch (Exception ex) { a = ex; }
        try { await source.LoadFromFileAsync(); } catch (Exception ex) { b = ex; }
        a?.GetType().Should().Be(b?.GetType()); if (a is null) Image(host).Should().Be(Image(source));
    }
}
