using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Items;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class ItemWindowRuntimeServiceTests
{
    private static readonly DateTimeOffset Now = new(
        2026,
        8,
        7,
        12,
        0,
        0,
        TimeSpan.Zero);

    [Test]
    public void RealMoney_PreservesIntegerGoldDivisionAndWindowsFormatting()
    {
        ItemWindowRealMoneyService.Format(0, 3000, "en-US").Should().Be("0");
        ItemWindowRealMoneyService.Format(2999, 3000, "en-US").Should()
            .Be("0.00 - 0.00 $");
        ItemWindowRealMoneyService.Format(300_000, 3000, "en-US").Should()
            .Be("0.53 - 0.62 $");
        ItemWindowRealMoneyService.Format(300_000, 3000, "de-DE").Should()
            .Be("0,53 - 0,62 $");
    }

    [Test]
    public void ClipboardIntent_PreservesStringOnlyCommandParameterQuirk()
    {
        ItemWindowRuntimeService.CreateClipboardIntent("Caerleon").Text
            .Should().Be("Caerleon");
        ItemWindowRuntimeService.CreateClipboardIntent(123UL).Text.Should()
            .BeEmpty("the WPF command uses 'as string' for numeric cells");
        ItemWindowRuntimeService.CreateClipboardIntent(null).Text.Should()
            .BeEmpty();
    }

    [Test]
    public async Task Initialize_UsesExactSourceOrderAndStartsTimerAfterMarket()
    {
        var source = new FakeSource
        {
            LocalPrices = ItemWindowSourceResult<
                IReadOnlyList<ItemWindowMarketPrice>>.Success(
                [Price("Caerleon", 300_000)]),
            ApiPrices = ItemWindowSourceResult<
                IReadOnlyList<ItemWindowMarketPrice>>.Success([]),
            History = ItemWindowSourceResult<
                IReadOnlyList<ItemWindowMarketHistory>>.Success(
                [History("Caerleon")]),
            GoldPrice = ItemWindowSourceResult<int>.Success(6000)
        };
        var service = Create(source);

        var state = await service.InitializeAsync(Now);

        source.Calls.Should().Equal("local", "api", "gold", "history");
        state.IsInitialMarketRefreshComplete.Should().BeTrue();
        state.IsAutomaticRefreshActive.Should().BeTrue();
        state.NextMarketRefresh.Should().Be(Now.AddSeconds(10));
        state.Error.Should().Be(ItemWindowRuntimeError.None);
        state.Prices.MainPrices.Should().ContainSingle();
        state.History!.Series.Should().ContainSingle();
        state.RealMoneyPrices.Single().Prices[ItemWindowQuality.Normal]
            .Should().Be("0.53 - 0.62 $",
                "the first projection uses the cached Windows default");

        state = await service.RefreshMarketAsync(Now.AddSeconds(1));
        state.RealMoneyPrices.Single().Prices[ItemWindowQuality.Normal]
            .Should().Be("0.26 - 0.31 $",
                "the fetched gold value applies on the next price projection");
        source.Calls.Count(call => call == "gold").Should().Be(1);
    }

    [Test]
    public async Task MarketFailure_RetainsPriorDataAndProjectsExactErrorKinds()
    {
        var source = new FakeSource();
        source.LocalPrices = Success([Price("Caerleon", 100)]);
        var service = Create(source);
        var initial = await service.InitializeAsync(Now);

        source.ApiPrices = ItemWindowSourceResult<
            IReadOnlyList<ItemWindowMarketPrice>>.TooManyRequests("429");
        var limited = await service.RefreshMarketAsync(Now.AddMinutes(1));

        limited.Error.Should().Be(ItemWindowRuntimeError.TooManyRequests);
        limited.ErrorDetail.Should().Be("429");
        limited.Prices.Should().BeSameAs(initial.Prices);
        limited.LastMarketRefresh.Should().Be(initial.LastMarketRefresh);
        limited.IsRefreshInProgress.Should().BeFalse();

        source.ApiPrices = ItemWindowSourceResult<
            IReadOnlyList<ItemWindowMarketPrice>>.Failure("offline");
        var failed = await service.RefreshMarketAsync(Now.AddMinutes(2));
        failed.Error.Should().Be(ItemWindowRuntimeError.GeneralError);
        failed.Prices.Should().BeSameAs(initial.Prices);
    }

    [Test]
    public async Task HistoryFailure_RetainsChartAndDoesNotReplaceMarketError()
    {
        var source = new FakeSource
        {
            History = ItemWindowSourceResult<
                IReadOnlyList<ItemWindowMarketHistory>>.Success(
                [History("Martlock")])
        };
        var service = Create(source);
        var initial = await service.InitializeAsync(Now);
        source.History = ItemWindowSourceResult<
            IReadOnlyList<ItemWindowMarketHistory>>.TooManyRequests();

        var state = await service.SetHistoryQualityAsync(
            ItemWindowQuality.Masterpiece,
            Now.AddMinutes(1));

        state.History.Should().BeSameAs(initial.History);
        state.HistoryQuality.Should().Be(ItemWindowQuality.Masterpiece);
        state.Error.Should().Be(ItemWindowRuntimeError.None,
            "Windows history failures are logged and leave the chart alone");
    }

    [Test]
    public async Task DueRefresh_UsesOldTickAndThenAdoptsConfiguredInterval()
    {
        var source = new FakeSource();
        var service = Create(source);
        await service.InitializeAsync(Now);
        source.Calls.Clear();

        var early = await service.RefreshIfDueAsync(
            TimeSpan.FromSeconds(20),
            Now.AddSeconds(9));
        early.NextMarketRefresh.Should().Be(Now.AddSeconds(29));
        source.Calls.Should().BeEmpty();

        var notDue = await service.RefreshIfDueAsync(
            TimeSpan.FromSeconds(20),
            Now.AddSeconds(10));
        source.Calls.Should().BeEmpty(
            "the interval changed before the old timer became due");

        var due = await service.RefreshIfDueAsync(
            TimeSpan.FromSeconds(20),
            Now.AddSeconds(29));
        source.Calls.Should().Equal("local", "api");
        due.NextMarketRefresh.Should().Be(Now.AddSeconds(49));
    }

    [Test]
    public async Task ConcurrentRefreshes_AreSerializedAndCancellationClearsBusy()
    {
        var source = new FakeSource { Delay = TimeSpan.FromMilliseconds(25) };
        var service = Create(source);
        await service.InitializeAsync(Now);
        source.MaximumConcurrentCalls = 0;

        await Task.WhenAll(
            service.RefreshMarketAsync(Now.AddMinutes(1)),
            service.RefreshMarketAsync(Now.AddMinutes(2)));

        source.MaximumConcurrentCalls.Should().Be(1);

        source.Delay = TimeSpan.FromSeconds(5);
        using var cancellation = new CancellationTokenSource(
            TimeSpan.FromMilliseconds(25));
        var action = async () => await service.RefreshMarketAsync(
            Now.AddMinutes(3),
            cancellation.Token);
        await action.Should().ThrowAsync<OperationCanceledException>();
        service.Current.IsRefreshInProgress.Should().BeFalse();
    }

    [Test]
    public async Task InvalidItem_DoesNotContactSourcesOrStartAutomaticRefresh()
    {
        var source = new FakeSource();
        var service = new ItemWindowRuntimeService(
            "T4_MAIN_SWORD",
            null,
            null,
            source,
            TimeSpan.FromSeconds(10),
            "en-US",
            Now);

        var state = await service.InitializeAsync(Now);

        state.Error.Should().Be(ItemWindowRuntimeError.NoItemInformation);
        state.IsInitialMarketRefreshComplete.Should().BeFalse();
        state.IsAutomaticRefreshActive.Should().BeFalse();
        source.Calls.Should().BeEmpty();
    }

    private static ItemWindowRuntimeService Create(FakeSource source)
    {
        var item = new ItemCatalogEntry(
            1,
            "T4_MAIN_SWORD",
            new Dictionary<string, string> { ["en-US"] = "Sword" },
            4,
            0,
            string.Empty,
            string.Empty,
            string.Empty)
        {
            ItemType = ItemCatalogType.Weapon,
            ItemWindowInformation = new ItemWindowInformationMetadata(
                "weapon",
                "sword",
                "1.5",
                100,
                true,
                true)
        };
        return new ItemWindowRuntimeService(
            item.UniqueName,
            item,
            null,
            source,
            TimeSpan.FromSeconds(10),
            "en-US",
            Now);
    }

    private static ItemWindowSourceResult<
        IReadOnlyList<ItemWindowMarketPrice>> Success(
            IReadOnlyList<ItemWindowMarketPrice> prices) =>
        ItemWindowSourceResult<IReadOnlyList<ItemWindowMarketPrice>>
            .Success(prices);

    private static ItemWindowMarketPrice Price(string city, ulong sellMin) =>
        new(
            "T4_MAIN_SWORD",
            city,
            1,
            sellMin,
            Now.UtcDateTime,
            0,
            DateTime.MinValue,
            0,
            DateTime.MinValue,
            0,
            DateTime.MinValue);

    private static ItemWindowMarketHistory History(string city) => new(
        city,
        "T4_MAIN_SWORD",
        1,
        [new ItemWindowMarketHistoryPoint(1, 100, Now.UtcDateTime)]);

    private sealed class FakeSource : IItemWindowRuntimeSource
    {
        private int _concurrentCalls;

        public ItemWindowSourceResult<IReadOnlyList<ItemWindowMarketPrice>>
            LocalPrices { get; set; } = Success([]);

        public ItemWindowSourceResult<IReadOnlyList<ItemWindowMarketPrice>>
            ApiPrices { get; set; } = Success([]);

        public ItemWindowSourceResult<IReadOnlyList<ItemWindowMarketHistory>>
            History { get; set; } = ItemWindowSourceResult<
                IReadOnlyList<ItemWindowMarketHistory>>.Success([]);

        public ItemWindowSourceResult<int> GoldPrice { get; set; } =
            ItemWindowSourceResult<int>.Success(3000);

        public List<string> Calls { get; } = [];
        public TimeSpan Delay { get; set; }
        public int MaximumConcurrentCalls { get; set; }

        public Task<ItemWindowSourceResult<IReadOnlyList<ItemWindowMarketPrice>>>
            GetLocalPricesAsync(
                string itemUniqueName,
                CancellationToken cancellationToken) =>
            ExecuteAsync("local", LocalPrices, cancellationToken);

        public Task<ItemWindowSourceResult<IReadOnlyList<ItemWindowMarketPrice>>>
            GetApiPricesAsync(
                string itemUniqueName,
                IReadOnlyList<string> locations,
                CancellationToken cancellationToken) =>
            ExecuteAsync("api", ApiPrices, cancellationToken);

        public Task<ItemWindowSourceResult<IReadOnlyList<ItemWindowMarketHistory>>>
            GetHistoryAsync(
                ItemWindowHistoryRequest request,
                CancellationToken cancellationToken) =>
            ExecuteAsync("history", History, cancellationToken);

        public Task<ItemWindowSourceResult<int>> GetGoldPriceAsync(
            CancellationToken cancellationToken) =>
            ExecuteAsync("gold", GoldPrice, cancellationToken);

        private async Task<T> ExecuteAsync<T>(
            string name,
            T value,
            CancellationToken cancellationToken)
        {
            Calls.Add(name);
            var concurrent = Interlocked.Increment(ref _concurrentCalls);
            MaximumConcurrentCalls = Math.Max(
                MaximumConcurrentCalls,
                concurrent);
            try
            {
                if (Delay > TimeSpan.Zero)
                {
                    await Task.Delay(Delay, cancellationToken);
                }

                return value;
            }
            finally
            {
                Interlocked.Decrement(ref _concurrentCalls);
            }
        }
    }
}
