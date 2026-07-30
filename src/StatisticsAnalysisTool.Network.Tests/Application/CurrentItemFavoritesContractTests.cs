using System.Collections.ObjectModel;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Items;
using StatisticsAnalysisTool.WindowsContracts.TestsSupport;
using Item = StatisticsAnalysisTool.WindowsContracts.TestsSupport.ItemFavoritesReference.Item;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class CurrentItemFavoritesContractTests
{
    internal static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    internal static ItemCatalogEntry Entry(string? name, int index = 1) => new(index, name!,
        new Dictionary<string, string> { ["en-US"] = "fixture" }, 4, 0, "sprite", "ore", "ore");
    internal static Item Item(string? name = "A", int index = 1) => new()
    {
        UniqueName = name!, Index = index, EstimatedValue = 123,
        IsFavorite = true, IsAlertActive = true, IsPriceAlertActive = true, IsAvailabilityAlertActive = true,
        IsBlackMarketBuyOrderAlertActive = true, IsAlertSoundEnabled = false, AlertModeMinSellPriceIsUndercutPrice = ulong.MaxValue,
        PriceAlertMaximumPriceAgeMinutes = uint.MaxValue, AvailabilityAlertMaximumPriceAgeMinutes = uint.MaxValue,
        BlackMarketBuyOrderAlertThreshold = ulong.MaxValue, BlackMarketAlertMaximumPriceAgeMinutes = uint.MaxValue
    };
    internal static ItemFavoritesReference Source(IEnumerable<Item>? items, Func<Task<List<string>?>>? read = null, Func<string>? name = null)
        => new(name ?? (() => "favorites.json"), _ => (read ?? (() => Task.FromResult<List<string>?>([])))()!)
        { Items = items is null ? null! : new ObservableCollection<Item>(items) };
    private static string[] Fields => typeof(IItemUserDataState).GetProperties().Select(x => x.Name).ToArray();

    [Test]
    public void EveryResetFieldAndOrderedSetterMatchesFrozenSourceWithoutChangingMetadataOrPrices()
    {
        var source = Item(); var shared = Item(); source.Writes.Clear(); shared.Writes.Clear();
        Source([source]).ResetItemUserDataState(); ItemUserDataRules.Reset([shared]);
        shared.Writes.Should().Equal(source.Writes); shared.Writes.Select(x => x.Name).Should().Equal(Fields);
        shared.UniqueName.Should().Be("A"); shared.Index.Should().Be(1); shared.EstimatedValue.Should().Be(123);
        shared.IsFavorite.Should().BeFalse(); shared.IsAlertSoundEnabled.Should().BeTrue();
        shared.PriceAlertMaximumPriceAgeMinutes.Should().Be(5); shared.AvailabilityAlertMaximumPriceAgeMinutes.Should().Be(5);
        shared.BlackMarketAlertMaximumPriceAgeMinutes.Should().Be(5);
    }

    [TestCaseSource(nameof(Fields))]
    public void SetterFailurePreservesIdenticalOrderedPartialReset(string field)
    {
        var results = new List<List<(string, object)>>();
        foreach (var source in new[] { true, false })
        {
            var first = Item(); var broken = Item(); var trailing = Item();
            foreach (var item in new[] { first, broken, trailing }) item.Writes.Clear();
            broken.BeforeSet = name => { if (name == field) throw new IOException("setter"); };
            Action reset = () => { if (source) Source([first, broken, trailing]).ResetItemUserDataState(); else ItemUserDataRules.Reset([first, broken, trailing]); };
            reset.Should().Throw<IOException>(); first.Writes.Should().HaveCount(11); trailing.Writes.Should().BeEmpty();
            results.Add(broken.Writes);
        }
        results[1].Should().Equal(results[0]);
    }

    [TestCase(false)] [TestCase(true)]
    public void NullCollectionIsEmptyButNullElementRetainsSourceFailure(bool element)
    {
        foreach (var source in new[] { true, false })
        {
            var before = Item(); var after = Item(); before.Writes.Clear(); after.Writes.Clear();
            Item[]? items = element ? [before, null!, after] : null;
            Action reset = () => { if (source) Source(items).ResetItemUserDataState(); else ItemUserDataRules.Reset(items); };
            if (element) { reset.Should().Throw<NullReferenceException>(); before.Writes.Should().HaveCount(11); after.Writes.Should().BeEmpty(); }
            else reset.Should().NotThrow();
        }
    }

    [TestCase("A", 2)] [TestCase("A@1", 0)] [TestCase("A@2", 3)] [TestCase("A@9", -1)]
    [TestCase("B", 4)] [TestCase("b", -1)] [TestCase(null, -1)] [TestCase("", -1)]
    [TestCase(" ", 5)] [TestCase(" A", 6)] [TestCase("@1", 8)] [TestCase("a", -1)]
    public void ExactNameWinsAndBaseAliasUsesFirstOrderedItemWithoutCleaningTheQuery(string? query, int position)
    {
        string?[] names = ["A@1", "A@1", "A", "A@2", "B@2", " ", " A", null, "@1", ""];
        var items = names.Select((x, index) => Item(x, index % 2 == 0 ? -1 : 0)).ToArray();
        var source = Source(items); var owned = new CurrentItemUserDataCatalog(names.Select((x, i) => Entry(x, i % 2 == 0 ? -1 : 0)));
        var expected = position < 0 ? null : items[position]; source.GetItemByUniqueName(query!).Should().BeSameAs(expected);
        owned.Resolve(query).Should().BeSameAs(position < 0 ? null : owned.Items[position]);
    }

    [Test]
    public void FrozenSourceCacheRebuildsOnCollectionChangeButNameMutationAloneDoesNotInvalidateIt()
    {
        var source = Source([Item("A@1")]); var a = source.Items[0]; source.GetItemByUniqueName("A").Should().BeSameAs(a);
        a.UniqueName = "B@1"; source.GetItemByUniqueName("A").Should().BeSameAs(a); source.GetItemByUniqueName("B").Should().BeNull();
        source.Items[0] = Item("C@1"); source.GetItemByUniqueName("A").Should().BeNull(); source.GetItemByUniqueName("C").Should().BeSameAs(source.Items[0]);
        source.Items = [Item("D@1")]; source.GetItemByUniqueName("D").Should().BeSameAs(source.Items[0]);
        source.Items.Add(null!); source.GetItemByUniqueName("D").Should().BeSameAs(source.Items[0]);
    }

    [TestCase("success")] [TestCase("null")] [TestCase("read")] [TestCase("lookup")] [TestCase("setter")]
    public async Task FavoritesPreserveDuplicatesNullNamesLazinessAndPartialFailures(string outcome)
    {
        var traces = new List<List<(string, object)>>();
        foreach (var source in new[] { true, false })
        {
            var a = Item("A"); var b = Item("B@1"); var untouched = Item("C");
            foreach (var item in new[] { a, b, untouched }) item.Writes.Clear();
            var values = new List<string> { "A", "A", null!, "", "missing", "b", "B", "A" };
            Task<List<string>?> Read()
            {
                a.IsFavorite.Should().BeFalse(); b.IsFavorite.Should().BeFalse(); untouched.IsFavorite.Should().BeFalse();
                if (outcome == "read") throw new IOException("read");
                return Task.FromResult(outcome == "null" ? null : values);
            }
            var reference = Source([a, b, untouched], Read);
            IItemUserDataState? Resolve(string? name) { if (outcome == "lookup" && name == "B") throw new IOException("lookup"); return reference.GetItemByUniqueName(name!); }
            if (outcome == "setter") b.BeforeSet = name => { if (name == nameof(b.IsFavorite) && a.IsFavorite) throw new IOException("setter"); };
            // The source has no injectable lookup; fail its resolved setter at the same point.
            if (outcome == "lookup") b.BeforeSet = _ => { if (a.IsFavorite) throw new IOException("lookup"); };
            Func<Task> load = () => source ? reference.SetFavoriteItemsFromLocalFileAsync() : ItemFavoritesLoadSequence.LoadAsync([a, b, untouched], Read, Resolve);
            if (outcome is "read" or "lookup" or "setter") await load.Should().ThrowAsync<IOException>(); else await load();
            traces.Add(a.Writes.Concat(b.Writes).Concat(untouched.Writes).ToList());
            untouched.IsAlertActive.Should().BeTrue(); untouched.PriceAlertMaximumPriceAgeMinutes.Should().Be(uint.MaxValue);
        }
        traces[1].Should().Equal(traces[0]);
    }

    [Test]
    public async Task ResolverFailuresLeaveEarlierFavoritesAppliedAndSkipTrailingNames()
    {
        var a = Item("A"); var b = Item("B"); var calls = new List<string?>();
        await ((Func<Task>)(() => ItemFavoritesLoadSequence.LoadAsync([a, b], () => Task.FromResult<List<string>?>(["A", "broken", "B"]), name =>
        { calls.Add(name); if (name == "broken") throw new IOException("lookup"); return a; }))).Should().ThrowAsync<IOException>();
        a.IsFavorite.Should().BeTrue(); b.IsFavorite.Should().BeFalse(); calls.Should().Equal("A", "broken");
    }

    [TestCase(false)] [TestCase(true)]
    public async Task FavoritesNullCollectionStillReadsButNullElementFailsBeforeFilenameOrRead(bool element)
    {
        foreach (var source in new[] { true, false })
        {
            var reads = 0; Item[]? items = element ? [null!] : null;
            Task<List<string>?> Read() { reads++; return Task.FromResult<List<string>?>(["missing"]); }
            var reference = Source(items, Read);
            Func<Task> load = () => source ? reference.SetFavoriteItemsFromLocalFileAsync()
                : ItemFavoritesLoadSequence.LoadAsync(items, Read, _ => null);
            if (element) await load.Should().ThrowAsync<NullReferenceException>(); else await load();
            reads.Should().Be(element ? 0 : 1);
        }
    }

    [Test]
    public async Task FavoritesKeepsTheCallerSynchronizationContextAfterTheFileAwaitLikeSource()
    {
        foreach (var source in new[] { true, false })
        {
            var item = Item(); var gate = new TaskCompletionSource<List<string>?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var context = new InlineContext(); var previous = SynchronizationContext.Current;
            item.BeforeSet = _ => SynchronizationContext.Current.Should().BeSameAs(context);
            var reference = Source([item], () => gate.Task); Task pending;
            try
            {
                SynchronizationContext.SetSynchronizationContext(context);
                pending = source ? reference.SetFavoriteItemsFromLocalFileAsync()
                    : ItemFavoritesLoadSequence.LoadAsync([item], () => gate.Task, _ => item);
            }
            finally { SynchronizationContext.SetSynchronizationContext(previous); }
            gate.SetResult(["A"]); await pending.WaitAsync(Timeout); item.IsFavorite.Should().BeTrue(); context.Posts.Should().BeGreaterThan(0);
        }
    }

    private sealed class InlineContext : SynchronizationContext
    {
        internal int Posts;
        public override void Post(SendOrPostCallback callback, object? state)
        {
            Interlocked.Increment(ref Posts); var previous = Current;
            try { SetSynchronizationContext(this); callback(state); } finally { SetSynchronizationContext(previous); }
        }
    }

    [Test]
    public async Task FilenameAndPathAreSampledAfterClearAndPostReadCatalogReplacementIsUsedByTheSharedSequence()
    {
        foreach (var source in new[] { true, false })
        {
            var old = Item(); var fresh = Item(); fresh.IsFavorite = false;
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource<List<string>?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var nameReads = 0; var reference = Source([old], () => { entered.SetResult(); return release.Task; }, () =>
            { old.IsFavorite.Should().BeFalse(); nameReads++; return "late.json"; });
            var pending = source ? reference.SetFavoriteItemsFromLocalFileAsync() : ItemFavoritesLoadSequence.LoadAsync(reference.Items,
                () => { old.IsFavorite.Should().BeFalse(); nameReads++; entered.SetResult(); return release.Task; }, x => reference.GetItemByUniqueName(x!));
            await entered.Task.WaitAsync(Timeout); reference.Items = [fresh]; release.SetResult(["A"]); await pending.WaitAsync(Timeout);
            nameReads.Should().Be(1); old.IsFavorite.Should().BeFalse(); fresh.IsFavorite.Should().BeTrue();
        }
    }

    [Test]
    public async Task SameOwnerOverlappingLoadsRetainSourceInterleavingInsteadOfLastLoadReplacement()
    {
        foreach (var source in new[] { true, false })
        {
            var a = Item("A"); var b = Item("B");
            var releases = new[] { new TaskCompletionSource<List<string>?>(TaskCreationOptions.RunContinuationsAsynchronously), new TaskCompletionSource<List<string>?>(TaskCreationOptions.RunContinuationsAsynchronously) };
            var reads = 0; var reference = Source([a, b], () => releases[reads++].Task);
            Task Load() => source ? reference.SetFavoriteItemsFromLocalFileAsync() : ItemFavoritesLoadSequence.LoadAsync([a, b], () => releases[reads++].Task, x => reference.GetItemByUniqueName(x!));
            var first = Load(); var second = Load(); releases[1].SetResult(["B"]); await second.WaitAsync(Timeout);
            releases[0].SetResult(["A"]); await first.WaitAsync(Timeout); a.IsFavorite.Should().BeTrue(); b.IsFavorite.Should().BeTrue();
        }
    }

    [Test]
    public void OwnedCatalogClonesMetadataAndCannotMutateAnotherOwnersUserState()
    {
        var names = new Dictionary<string, string> { ["en-US"] = "before" }; var entry = Entry("A") with { LocalizedNames = names };
        var first = new CurrentItemUserDataCatalog([entry]); var second = new CurrentItemUserDataCatalog([entry]); names["en-US"] = "after";
        first.Items[0].Metadata.LocalizedNames["en-US"].Should().Be("before"); first.Items[0].IsFavorite = true; second.Items[0].IsFavorite.Should().BeFalse();
        ((IDictionary<string, string>)first.Items[0].Metadata.LocalizedNames).Invoking(x => x.Add("pt-BR", "changed")).Should().Throw<NotSupportedException>();
        first.Items[0].IsAlertSoundEnabled.Should().BeTrue(); first.Items[0].PriceAlertMaximumPriceAgeMinutes.Should().Be(5);
    }
}
