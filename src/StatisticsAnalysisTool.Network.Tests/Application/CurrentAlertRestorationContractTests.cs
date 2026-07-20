using System.Text.Json;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Items;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.WindowsContracts.TestsSupport;
using Item = StatisticsAnalysisTool.WindowsContracts.TestsSupport.ItemFavoritesReference.Item;
using SlotType = StatisticsAnalysisTool.Enumerations.SlotType;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class CurrentAlertRestorationContractTests
{
    internal static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    internal static CurrentAlertSaveObject Row(string name = "A") => new() { UniqueName = name, MinSellUndercutPrice = 100 };
    private static IEnumerable<TestCaseData> Flags() => new bool?[] { null, false, true }.SelectMany(price => new[] { false, true }.SelectMany(availability =>
        new[] { false, true }.SelectMany(black => new ulong[] { 0, 100 }.SelectMany(sell => new ulong[] { 0, 200 }.SelectMany(buy =>
            new[] { false, true }.Select(eligible => new TestCaseData(price, availability, black, sell, buy, eligible)))))));

    [TestCaseSource(nameof(Flags))]
    public async Task LegacyAndThreeKindActivationFlagsMatchFrozenSource(bool? price, bool availability, bool black, ulong sell, ulong buy, bool eligible)
    {
        var images = new List<string>();
        foreach (var source in new[] { true, false })
        {
            var f = new Harness(source) { Eligible = eligible, Rows = [Row() with { IsPriceAlertActive = price, IsAvailabilityAlertActive = availability,
                IsBlackMarketBuyOrderAlertActive = black, MinSellUndercutPrice = sell, BlackMarketMinimumBuyOrderPrice = buy }] };
            await f.Load(); images.Add(f.Image());
        }
        images[1].Should().Be(images[0]);
    }

    [TestCase(null, null, null, null)] [TestCase(0U, 0U, 0U, 0U)] [TestCase(30U, null, null, null)]
    [TestCase(30U, 2U, 7U, 90U)] [TestCase(uint.MaxValue, 0U, null, uint.MaxValue)]
    public async Task IndependentAgesUseLegacyFallbackExceptBlackMarketWhichUsesFive(uint? legacy, uint? price, uint? availability, uint? black)
    {
        var images = new List<string>();
        foreach (var source in new[] { true, false })
        {
            var f = new Harness(source) { Eligible = true, Rows = [Row() with { MaximumPriceAgeMinutes = legacy, PriceMaximumPriceAgeMinutes = price,
                AvailabilityMaximumPriceAgeMinutes = availability, BlackMarketMaximumPriceAgeMinutes = black, IsAvailabilityAlertActive = true,
                IsBlackMarketBuyOrderAlertActive = true, BlackMarketMinimumBuyOrderPrice = 200, PlaySound = false }] };
            await f.Load(); f.Items[0].PriceAlertMaximumPriceAgeMinutes.Should().Be(price is > 0 ? price.Value : legacy is > 0 ? legacy.Value : 5);
            f.Items[0].BlackMarketAlertMaximumPriceAgeMinutes.Should().Be(black is > 0 ? black.Value : 5); images.Add(f.Image());
        }
        images[1].Should().Be(images[0]);
    }

    [TestCase(null)] [TestCase("")] [TestCase(" ")] [TestCase("a")] [TestCase("A")] [TestCase("A@1")] [TestCase(" A ")]
    public async Task AlertViewUsesExactFirstNamesAndRejectsWhitespaceWithoutFavoritesBaseAlias(string? name)
    {
        var images = new List<string>();
        foreach (var source in new[] { true, false })
        {
            var f = new Harness(source, ["A@1", " A ", "A@1", " "]) { Rows = [Row(name!)] };
            await f.Load(); f.Alerts.Count.Should().Be(name is "A@1" or " A " ? 1 : 0); images.Add(f.Image());
        }
        images[1].Should().Be(images[0]);
    }

    [TestCase(false)] [TestCase(true)]
    public async Task DuplicateRowsFailAfterRewritingItemFieldsButDoNotReplaceOrStartTheNewMonitor(bool atCapacity)
    {
        foreach (var source in new[] { true, false })
        {
            var names = Enumerable.Range(0, 10).Select(x => "A" + x).ToArray(); var f = new Harness(source, names);
            f.Rows = names.Take(atCapacity ? 10 : 1).Select(x => Row(x)).Append(Row("A0") with
                { IsPriceAlertActive = false, IsAvailabilityAlertActive = true, PlaySound = false }).ToList();
            if (atCapacity) { await f.Load(); f.Items[0].IsAvailabilityAlertActive.Should().BeFalse(); f.Alerts.Count.Should().Be(10); }
            else
            {
                await ((Func<Task>)(() => f.Load())).Should().ThrowAsync<ArgumentException>();
                f.Items[0].IsPriceAlertActive.Should().BeFalse(); f.Items[0].IsAvailabilityAlertActive.Should().BeTrue();
                f.Alerts.Single().IsPriceAlertActive.Should().BeTrue(); f.Alerts.Single().IsAvailabilityAlertActive.Should().BeFalse();
                f.Scheduled.Should().HaveCount(1); f.Trace.Should().NotContain("refresh");
            }
        }
    }

    [Test]
    public async Task CapacityIsCheckedBeforeEligibilityAndSkippedRowsDoNotConsumeIt()
    {
        var images = new List<string>();
        foreach (var source in new[] { true, false })
        {
            var names = Enumerable.Range(0, 11).Select(x => "A" + x).ToArray(); var f = new Harness(source, names) { Eligible = false };
            f.Rows = [Row("missing"), Row("A0") with { IsPriceAlertActive = false }, Row("A0") with
                { IsPriceAlertActive = false, IsBlackMarketBuyOrderAlertActive = true, BlackMarketMinimumBuyOrderPrice = 200 }];
            f.Rows.AddRange(names.Select(x => Row(x))); f.Rows.Add(Row("A0") with { IsBlackMarketBuyOrderAlertActive = true, BlackMarketMinimumBuyOrderPrice = 200 });
            await f.Load(); f.Alerts.Should().HaveCount(10); f.EligibilityReads.Should().Be(1); images.Add(f.Image());
        }
        images[1].Should().Be(images[0]);
    }

    [TestCase("AlertModeMinSellPriceIsUndercutPrice")] [TestCase("PriceAlertMaximumPriceAgeMinutes")]
    [TestCase("AvailabilityAlertMaximumPriceAgeMinutes")] [TestCase("BlackMarketBuyOrderAlertThreshold")]
    [TestCase("BlackMarketAlertMaximumPriceAgeMinutes")] [TestCase("IsPriceAlertActive")]
    [TestCase("IsAvailabilityAlertActive")] [TestCase("IsBlackMarketBuyOrderAlertActive")]
    [TestCase("IsAlertSoundEnabled")] [TestCase("IsAlertActive")]
    public async Task EveryRestoreSetterFailureRetainsIdenticalPartialStateAndSkipsTrailingRows(string field)
    {
        var images = new List<string>();
        foreach (var source in new[] { true, false })
        {
            var f = new Harness(source, ["A", "B", "C"]) { Rows = [Row("A"), Row("B"), Row("C")], FailItem = "B", FailField = field };
            await ((Func<Task>)(() => f.Load())).Should().ThrowAsync<IOException>(); f.Alerts.Should().ContainSingle(); images.Add(f.Image());
        }
        images[1].Should().Be(images[0]);
    }

    [TestCase("read")] [TestCase("changed")] [TestCase("refresh")]
    public async Task ReaderObserverOrRefreshFailurePreservesCompletedEffects(string failure)
    {
        var images = new List<string>();
        foreach (var source in new[] { true, false })
        {
            var f = new Harness(source, ["A", "B"]) { Rows = [Row("A"), Row("B")], Failure = failure };
            await ((Func<Task>)(() => f.Load())).Should().ThrowAsync<IOException>(); images.Add(f.Image());
        }
        images[1].Should().Be(images[0]);
    }

    [TestCase(false)] [TestCase(true)]
    public async Task NullReaderReturnsBeforeRefreshButEmptyListStillRefreshes(bool nullList)
    {
        var images = new List<string>();
        foreach (var source in new[] { true, false })
        {
            var f = new Harness(source) { Rows = nullList ? null : [] }; await f.Load(); images.Add(f.Image());
            f.Trace.Contains("refresh").Should().Be(!nullList);
        }
        images[1].Should().Be(images[0]);
    }

    [TestCase(false, false)] [TestCase(false, true)] [TestCase(true, false)] [TestCase(true, true)]
    public async Task RefreshPreservesNullableApplicationAndDispatcherBehavior(bool app, bool dispatcher)
    {
        foreach (var source in new[] { true, false })
        {
            var f = new Harness(source) { HasApplication = app, HasDispatcher = dispatcher }; await f.Load();
            f.Trace.Contains("refresh").Should().Be(app && dispatcher);
        }
    }

    [TestCase(false)] [TestCase(true)]
    public async Task PostReadViewReplacementAndInvalidViewKeepSourceLookupBehavior(bool invalid)
    {
        foreach (var source in new[] { true, false })
        {
            var f = new Harness(source); var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); f.BeforeRead = () => gate.Task;
            var pending = f.Load(); f.View = invalid ? new object() : new[] { CurrentItemFavoritesContractTests.Item("A") };
            gate.SetResult(); await pending.WaitAsync(Timeout); f.Alerts.Count.Should().Be(invalid ? 0 : 1);
            if (!invalid) f.Alerts.Single().Item.Should().NotBeSameAs(f.Items[0]);
        }
    }

    [TestCase("IsPriceAlertActive")] [TestCase("IsAvailabilityAlertActive")] [TestCase("IsBlackMarketBuyOrderAlertActive")]
    [TestCase("IsAlertActive")] [TestCase("changed")] [TestCase("cancel")]
    public async Task RetirementFailuresRetainSnapshotOrderEarlierEffectsAndRegistryUntilRetry(string field)
    {
        var images = new List<string>();
        foreach (var source in new[] { true, false })
        {
            var f = new Harness(source, ["A", "B"]) { Rows = [Row("A"), Row("B")] }; await f.Load(); f.Trace.Clear();
            var alerts = f.Alerts.ToArray();
            if (field == "cancel") f.Tokens[1].Register(() => throw new IOException("cancel"));
            else if (field == "changed") f.Failure = "changed-B";
            else { f.FailItem = "B"; f.FailField = field; }
            f.Invoking(x => x.Stop()).Should().Throw<Exception>(); f.Alerts.Should().HaveCount(2); images.Add(f.Image());
            f.FailField = f.Failure = null; f.Stop(); f.Alerts.Should().BeEmpty(); alerts.Should().OnlyContain(x => !x.HasActiveAlert);
            f.Items[0].AlertModeMinSellPriceIsUndercutPrice.Should().Be(100); f.Items[0].IsFavorite.Should().BeTrue();
        }
        images[1].Should().Be(images[0]);
    }

    [Test]
    public async Task SuccessfulRetirementOnlyNotifiesAndClearsAfterStoppingAllKindsWithoutRefreshOrSave()
    {
        var images = new List<string>();
        foreach (var source in new[] { true, false })
        {
            var f = new Harness(source, ["A", "B"]) { Rows = [Row("A") with { IsAvailabilityAlertActive = true }, Row("B")] };
            await f.Load(); f.Trace.Clear(); f.Stop(); f.Alerts.Should().BeEmpty(); f.Tokens.Should().OnlyContain(x => x.IsCancellationRequested);
            f.Trace.Should().NotContain("refresh"); images.Add(f.Image());
        }
        images[1].Should().Be(images[0]);
    }

    [Test]
    public async Task ConcurrentReadCompletionsAndStopDuringAwaitPreserveSourceInterleaving()
    {
        foreach (var source in new[] { true, false })
        {
            var f = new Harness(source, ["A", "B"]); var gates = new[] { new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously), new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) };
            var reads = 0; f.BeforeRead = () => gates[reads++].Task;
            f.Rows = [Row("A")]; var first = f.Load(); f.Stop(); f.Rows = [Row("B")]; var second = f.Load();
            // The reader freezes its explicit rows before awaiting, like independent file deserialization results.
            gates[1].SetResult(); await second.WaitAsync(Timeout); gates[0].SetResult(); await first.WaitAsync(Timeout);
            f.Alerts.Select(x => x.Item.UniqueName).Should().Equal("B", "A");
        }
    }

    [Test]
    public async Task RetirementUsesAnAlertSnapshotAndClearsEvenReentrantAdditionsWithoutStoppingThem()
    {
        foreach (var source in new[] { true, false })
        {
            var f = new Harness(source, ["A", "B", "C"]) { Rows = [Row("A"), Row("B")] }; await f.Load();
            ICurrentItemAlert<Item>? inserted = null;
            f.OnChanged = name =>
            {
                if (name != "A") return; f.Rows = [Row("C")]; var reentrant = f.Load(); reentrant.IsCompletedSuccessfully.Should().BeTrue();
                inserted = f.Alerts.Single(x => x.Item.UniqueName == "C");
            };
            f.Stop(); f.Alerts.Should().BeEmpty(); inserted!.HasActiveAlert.Should().BeTrue(); f.Tokens[2].IsCancellationRequested.Should().BeFalse();
        }
    }

    [Test]
    public async Task RestoreNotificationsKeepCallerSynchronizationContextAfterRead()
    {
        foreach (var source in new[] { true, false })
        {
            var f = new Harness(source); var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); f.BeforeRead = () => gate.Task;
            var context = new InlineContext(); f.OnChanged = _ => SynchronizationContext.Current.Should().BeSameAs(context);
            var previous = SynchronizationContext.Current; Task pending;
            try { SynchronizationContext.SetSynchronizationContext(context); pending = f.Load(); }
            finally { SynchronizationContext.SetSynchronizationContext(previous); }
            gate.SetResult(); await pending.WaitAsync(Timeout); context.Posts.Should().BeGreaterThan(0);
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
    public async Task RetirementCancelsButDoesNotAwaitAnInFlightMonitoringCallback()
    {
        foreach (var source in new[] { true, false })
        {
            var f = new Harness(source); var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); f.MonitorWork = () => gate.Task;
            await f.Load().WaitAsync(Timeout); var alert = f.Alerts.Single();
            var monitor = source ? ((AlertRestoreReference.Alert)alert).MonitoringTask : ((CurrentAlertMonitor<Item>)alert).MonitoringTask!;
            monitor.IsCompleted.Should().BeFalse(); f.Stop(); f.Tokens[0].IsCancellationRequested.Should().BeTrue(); monitor.IsCompleted.Should().BeFalse();
            gate.SetResult(); await monitor.WaitAsync(Timeout);
        }
    }

    [TestCase(false)] [TestCase(true)]
    public async Task NullViewSkipsLookupButNullElementsFailAtTheSourcePredicate(bool element)
    {
        foreach (var source in new[] { true, false })
        {
            var f = new Harness(source); f.View = element ? new Item[] { null!, f.Items[0] } : null!;
            if (element) await ((Func<Task>)(() => f.Load())).Should().ThrowAsync<NullReferenceException>(); else await f.Load();
            f.Alerts.Should().BeEmpty();
        }
    }

    private static IEnumerable<TestCaseData> EligibilityCases() => Enum.GetValues<SlotType>().SelectMany(slot =>
        new[] { "weapon-null", "weapon-value", "transformation", "equipment", "other" }.Select(kind => new TestCaseData(slot, kind)));
    [TestCaseSource(nameof(EligibilityCases))]
    public void FullItemFamilySlotAndCanHarvestNullnessMatchFrozenEligibility(SlotType slot, string kind)
    {
        var item = CurrentItemFavoritesContractTests.Item(); item.FullItemInformation = kind switch
        { "weapon-null" => new CurrentAlertTestItemModels.Weapon { SlotTypeEnum = slot },
            "weapon-value" => new CurrentAlertTestItemModels.Weapon { SlotTypeEnum = slot, CanHarvest = false },
            "transformation" => new CurrentAlertTestItemModels.TransformationWeapon { SlotTypeEnum = slot },
            "equipment" => new CurrentAlertTestItemModels.EquipmentItem { SlotTypeEnum = slot }, _ => new object() };
        var facts = new CurrentBlackMarketItemFacts(kind.StartsWith("weapon") ? CurrentBlackMarketItemKind.Weapon : kind == "transformation" ? CurrentBlackMarketItemKind.TransformationWeapon
            : kind == "equipment" ? CurrentBlackMarketItemKind.Equipment : CurrentBlackMarketItemKind.Other,
            slot == SlotType.MainHand, slot is SlotType.OffHand or SlotType.Armor or SlotType.Head or SlotType.Shoes or SlotType.Cape or SlotType.Bag, kind == "weapon-value");
        CurrentBlackMarketEligibility.IsEligible(facts).Should().Be(AlertRestoreReference.BlackMarketItemEligibility.IsEligible(item));
    }

    [TestCase("price")] [TestCase("availability")] [TestCase("black")]
    public void AgeSetterFailureStillAssignsActiveFlagAndThresholdAndInactiveZeroRetainsCurrentAge(string kind)
    {
        var images = new List<string>();
        foreach (var source in new[] { true, false })
        {
            var f = new Harness(source); var alert = f.Create();
            void Set(bool active, uint age)
            { if (kind == "price") alert.SetPriceAlert(active, 100, age); else if (kind == "availability") alert.SetAvailabilityAlert(active, age); else alert.SetBlackMarketBuyOrderAlert(active, 200, age); }
            Set(true, 30); Set(false, 0); ((Action)(() => Set(true, 0))).Should().Throw<ArgumentOutOfRangeException>();
            images.Add(Harness.Configuration(alert));
        }
        images[1].Should().Be(images[0]);
    }

    [Test]
    public async Task MonitorStartStopRetainsOneShotCancellationAndDoesNotAwaitOrPropagateSchedulingFailures()
    {
        foreach (var source in new[] { true, false })
        {
            var f = new Harness(source) { Failure = "schedule" }; var alert = f.Create(); alert.Start(); f.Scheduled.Should().BeEmpty();
            alert.Stop(); alert.SetAvailabilityAlert(true, 5); alert.Start(); alert.Start(); f.Scheduled.Should().HaveCount(1);
            var task = source ? ((AlertRestoreReference.Alert)alert).MonitoringTask : ((CurrentAlertMonitor<Item>)alert).MonitoringTask!;
            await ((Func<Task>)(() => task)).Should().ThrowAsync<IOException>(); alert.Stop(); f.Tokens[0].IsCancellationRequested.Should().BeTrue();
            alert.Start(); f.Scheduled.Should().HaveCount(1); // Source never recreates the cancellation source.
        }
        CurrentAlertSchedulingPolicy.PollInterval.Should().Be(TimeSpan.FromSeconds(25));
        CurrentAlertSchedulingPolicy.RateLimitRetryDelay.Should().Be(TimeSpan.FromMinutes(1));
    }

    internal sealed class Harness
    {
        private readonly bool _source;
        private readonly AlertRestoreReference _reference;
        private readonly Dictionary<string, ICurrentItemAlert<Item>> _alerts = new(StringComparer.Ordinal);
        internal readonly Item[] Items;
        private object _view = null!;
        internal object View { get => _view; set { _view = value; if (_reference is not null) _reference.SourceCollection = value; } }
        internal readonly List<string> Trace = [], Scheduled = [];
        internal readonly List<CancellationToken> Tokens = [];
        internal List<CurrentAlertSaveObject>? Rows = [Row()];
        internal Func<Task> BeforeRead = () => Task.CompletedTask;
        internal Func<Task> MonitorWork = () => Task.CompletedTask;
        internal string? Failure, FailField, FailItem;
        internal Action<string> OnChanged = _ => { };
        internal bool Eligible, HasApplication = true, HasDispatcher = true;
        internal int EligibilityReads;
        internal IReadOnlyList<ICurrentItemAlert<Item>> Alerts => _source ? _reference.Alerts.Values.Cast<ICurrentItemAlert<Item>>().ToArray() : _alerts.Values.ToArray();
        internal Harness(bool source, string[]? names = null)
        {
            _source = source; Items = (names ?? ["A"]).Select(x => CurrentItemFavoritesContractTests.Item(x)).ToArray(); View = Items;
            foreach (var item in Items)
            {
                item.BeforeSet = field => { Trace.Add(item.UniqueName + ":" + field); if (item.UniqueName == FailItem && field == FailField) throw new IOException("setter"); };
                item.Writes.Clear();
                item.FullItemInformationProvider = () => { EligibilityReads++; return Eligible ? new CurrentAlertTestItemModels.Weapon { SlotTypeEnum = SlotType.MainHand } : null!; };
            }
            _reference = new(View, async _ => { var values = await Read(); return values is null ? null! : JsonSerializer.Deserialize<List<AlertRestoreReference.AlertSaveObject>>(JsonSerializer.Serialize(values))!; },
                () => { Trace.Add("filename"); return "alerts.json"; }, (alert, token) => Schedule(alert, token), Changed, Refresh);
        }
        private async Task<List<CurrentAlertSaveObject>?> Read()
        { Trace.Add("read"); var rows = Rows; await BeforeRead(); if (Failure == "read") throw new IOException("read"); return rows; }
        private Task Schedule(ICurrentItemAlert<Item> alert, CancellationToken token)
        {
            Trace.Add("schedule:" + alert.Item.UniqueName); Scheduled.Add(Configuration(alert)); Tokens.Add(token);
            return Failure == "schedule" ? Task.FromException(new IOException("schedule")) : MonitorWork();
        }
        private void Changed(string name) { Trace.Add("changed:" + name); if (Failure == "changed" || Failure == "changed-" + name) throw new IOException("changed"); OnChanged(name); }
        private void Refresh() { Trace.Add("refresh"); if (Failure == "refresh") throw new IOException("refresh"); }
        internal Task Load()
        {
            if (_source)
            {
                _reference.SourceCollection = View;
                _reference.HasApplication = HasApplication; _reference.HasDispatcher = HasDispatcher; return _reference.LoadFromFileAsync();
            }
            return CurrentAlertUserDataSequence.LoadAsync(async () => { Trace.Add("filename"); return await Read(); }, _alerts,
                name => string.IsNullOrWhiteSpace(name) || View is not IEnumerable<Item> items ? null : items.FirstOrDefault(x => string.Equals(x.UniqueName, name, StringComparison.Ordinal)),
                _ => { EligibilityReads++; return Eligible; }, item => item.UniqueName,
                item => new CurrentAlertMonitor<Item>(item, (alert, token) => Schedule(alert, token)), Changed,
                () => { if (HasApplication && HasDispatcher) Refresh(); });
        }
        internal void Stop() { if (_source) _reference.StopAllAlerts(); else CurrentAlertUserDataSequence.StopAll<Item, ICurrentItemAlert<Item>>(_alerts, item => item.UniqueName, Changed); }
        internal ICurrentItemAlert<Item> Create() => _source ? new AlertRestoreReference.Alert(_reference, Items[0]) : new CurrentAlertMonitor<Item>(Items[0], (alert, token) => Schedule(alert, token));
        internal static string Configuration(ICurrentItemAlert<Item> a) => JsonSerializer.Serialize(new { a.Item.UniqueName, a.PriceThreshold, a.PriceMaximumAgeMinutes, a.AvailabilityMaximumAgeMinutes,
            a.BlackMarketBuyOrderThreshold, a.BlackMarketMaximumAgeMinutes, a.IsPriceAlertActive, a.IsAvailabilityAlertActive, a.IsBlackMarketBuyOrderAlertActive, a.PlaySound });
        internal string Image() => JsonSerializer.Serialize(new { Trace, Scheduled, Items = Items.Select(item => new { item.UniqueName, item.IsFavorite, item.EstimatedValue,
            Fields = typeof(IItemUserDataState).GetProperties().Select(p => p.GetValue(item)).ToArray() }).ToArray(), Alerts = Alerts.Select(Configuration).ToArray() });
    }
}
