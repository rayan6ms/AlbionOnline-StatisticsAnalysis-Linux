using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Items;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class ItemAlertRuntimeServiceTests
{
    private static readonly DateTimeOffset Now =
        new(2026, 8, 9, 12, 0, 0, TimeSpan.Zero);

    [Test]
    public void Evaluator_PreservesWindowsBoundariesAndFirstSourceMatch()
    {
        var alert = new ItemAlertDefinition("T4_MAIN_SWORD", 100);
        var prices = new[]
        {
            Price("Black Market", 1, Now.UtcDateTime),
            Price("Caerleon", 2, Now.UtcDateTime.AddMinutes(-5).AddTicks(-1)),
            Price("Thetford", 101, Now.UtcDateTime),
            Price("Lymhurst", 100, Now.UtcDateTime.AddMinutes(-5)),
            Price("Bridgewatch", 50, Now.UtcDateTime)
        };

        var match = ItemAlertEvaluationService.FindFirstMatch(
            alert,
            prices,
            Now);

        match.Should().NotBeNull();
        match!.MarketPrice.City.Should().Be("Lymhurst");
        match.MarketPrice.SellPriceMin.Should().Be(100);
    }

    [TestCase(0)]
    [TestCase(-1)]
    public void Evaluator_RejectsNonPositiveThreshold(int threshold)
    {
        ItemAlertEvaluationService.FindFirstMatch(
                new ItemAlertDefinition("T4_MAIN_SWORD", threshold),
                [Price("Caerleon", 0, Now.UtcDateTime)],
                Now)
            .Should().BeNull();
    }

    [Test]
    public async Task Runtime_TriggersOnceInExactEffectOrderAndRemovesEntry()
    {
        var source = new FakeSource(
            Success([Price("Caerleon", 99, Now.UtcDateTime)]));
        var host = new RecordingHost();
        var runtime = new ItemAlertRuntimeService(source, host);
        await runtime.SynchronizeAsync(
            [new ItemAlertDefinition("T4_MAIN_SWORD", 100)],
            Now);

        var triggered = await runtime.TickAsync(Now);
        await runtime.TickAsync(Now.AddMinutes(1));

        triggered.Entries.Should().BeEmpty();
        source.Calls.Should().Be(1);
        host.Events.Should().Equal(
            "sound:T4_MAIN_SWORD",
            "deactivate:T4_MAIN_SWORD",
            "window:Caerleon");
    }

    [Test]
    public async Task Runtime_WaitsExactlyTwentyFiveSecondsAfterNormalScan()
    {
        var source = new FakeSource(Success([]), Success([]));
        var runtime = new ItemAlertRuntimeService(
            source,
            new RecordingHost());
        await runtime.SynchronizeAsync(
            [new ItemAlertDefinition("T4_MAIN_SWORD", 100)],
            Now);

        await runtime.TickAsync(Now);
        await runtime.TickAsync(Now.AddSeconds(24.999));
        source.Calls.Should().Be(1);

        var second = await runtime.TickAsync(Now.AddSeconds(25));

        source.Calls.Should().Be(2);
        second.Entries.Single().NextEvaluationAt.Should()
            .Be(Now.AddSeconds(50));
    }

    [Test]
    public async Task Runtime_TreatsOrdinaryFailureAsEmptyScanAndRetriesLater()
    {
        var source = new FakeSource(
            ItemWindowSourceResult<IReadOnlyList<ItemWindowMarketPrice>>
                .Failure("offline"),
            Success([]));
        var runtime = new ItemAlertRuntimeService(source, new RecordingHost());
        await runtime.SynchronizeAsync(
            [new ItemAlertDefinition("T4_MAIN_SWORD", 100)],
            Now);

        var failed = await runtime.TickAsync(Now);
        await runtime.TickAsync(Now.AddSeconds(25));

        failed.Entries.Single().ErrorDetail.Should().Be("offline");
        source.Calls.Should().Be(2);
    }

    [Test]
    public async Task Runtime_RateLimitSuspendsPollingButKeepsAlertActive()
    {
        var source = new FakeSource(
            ItemWindowSourceResult<IReadOnlyList<ItemWindowMarketPrice>>
                .TooManyRequests("429"));
        var runtime = new ItemAlertRuntimeService(source, new RecordingHost());
        await runtime.SynchronizeAsync(
            [new ItemAlertDefinition("T4_MAIN_SWORD", 100)],
            Now);

        var suspended = await runtime.TickAsync(Now);
        await runtime.TickAsync(Now.AddDays(1));

        suspended.Entries.Should().ContainSingle().Which.Status.Should()
            .Be(ItemAlertPollingStatus.SuspendedByRateLimit);
        suspended.Entries.Single().NextEvaluationAt.Should().BeNull();
        source.Calls.Should().Be(1);
    }

    [Test]
    public async Task Synchronize_AddsUpdatesRemovesAndEnforcesTenAlertBoundary()
    {
        var runtime = new ItemAlertRuntimeService(
            new FakeSource(),
            new RecordingHost());
        var initial = Enumerable.Range(0, 11)
            .Select(index => new ItemAlertDefinition($"ITEM_{index}", index + 1));

        (await runtime.SynchronizeAsync(initial, Now)).Entries.Should()
            .HaveCount(10);
        var updated = await runtime.SynchronizeAsync(
            [new ItemAlertDefinition("ITEM_0", 999)],
            Now.AddSeconds(1));

        updated.Entries.Should().ContainSingle();
        updated.Entries.Single().Alert.MinSellUndercutPrice.Should().Be(999);
        updated.Entries.Single().NextEvaluationAt.Should().Be(Now.AddSeconds(1));
    }

    private static ItemWindowMarketPrice Price(
        string city,
        ulong sellMin,
        DateTime sellDate) => new(
        "T4_MAIN_SWORD",
        city,
        1,
        sellMin,
        sellDate,
        0,
        default,
        0,
        default,
        0,
        default);

    private static ItemWindowSourceResult<
        IReadOnlyList<ItemWindowMarketPrice>> Success(
        IReadOnlyList<ItemWindowMarketPrice> prices) =>
        ItemWindowSourceResult<IReadOnlyList<ItemWindowMarketPrice>>
            .Success(prices);

    private sealed class FakeSource(
        params ItemWindowSourceResult<
            IReadOnlyList<ItemWindowMarketPrice>>[] results)
        : IItemAlertPriceSource
    {
        private readonly Queue<ItemWindowSourceResult<
            IReadOnlyList<ItemWindowMarketPrice>>> _results = new(results);

        public int Calls { get; private set; }

        public Task<ItemWindowSourceResult<IReadOnlyList<ItemWindowMarketPrice>>>
            GetAlertPricesAsync(
                string itemUniqueName,
                CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(_results.Count == 0
                ? Success([])
                : _results.Dequeue());
        }
    }

    private sealed class RecordingHost : IItemAlertLifecycleHost
    {
        public List<string> Events { get; } = [];

        public Task PlaySoundAsync(
            ItemAlertMatch match,
            CancellationToken cancellationToken)
        {
            Events.Add($"sound:{match.Alert.UniqueName}");
            return Task.CompletedTask;
        }

        public Task DeactivateAsync(
            ItemAlertDefinition alert,
            CancellationToken cancellationToken)
        {
            Events.Add($"deactivate:{alert.UniqueName}");
            return Task.CompletedTask;
        }

        public Task ShowWindowAsync(
            ItemAlertMatch match,
            CancellationToken cancellationToken)
        {
            Events.Add($"window:{match.MarketPrice.City}");
            return Task.CompletedTask;
        }
    }
}
