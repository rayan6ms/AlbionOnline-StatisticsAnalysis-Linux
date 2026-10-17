using System.Net;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Items;
using StatisticsAnalysisTool.ApplicationCore.Trade;
using StatisticsAnalysisTool.LinuxDesktop.Services;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.LinuxDesktop;

[TestFixture]
public sealed class ItemWindowFeatureAdapterTests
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
    public async Task OpenNewShowsBeforeRefreshAndReuseActivatesFirstWindow()
    {
        var directory = CreateDirectory();
        try
        {
            var sequence = new List<string>();
            var handler = new RoutingHandler(request =>
            {
                sequence.Add(request.RequestUri!.AbsolutePath);
                return Response(request);
            });
            var presentation = new RecordingPresentationHost(sequence);
            using var client = new HttpClient(handler);
            using var adapter = await CreateAdapter(
                directory,
                client,
                presentation: presentation);

            var first = await adapter.OpenAsync(Request(
                1,
                "T4_MAIN_SWORD",
                ItemWindowOpenMode.OpenNewWindow), Now);
            var reused = await adapter.OpenAsync(Request(
                2,
                "T4_BAG",
                ItemWindowOpenMode.ReuseExistingWindow),
                Now.AddSeconds(1));
            var second = await adapter.OpenAsync(Request(
                2,
                "T4_BAG",
                ItemWindowOpenMode.OpenNewWindow),
                Now.AddSeconds(2));

            first.Status.Should().Be(ItemWindowOpenStatus.Opened);
            sequence[0].Should().StartWith("show:T4_MAIN_SWORD");
            sequence[1].Should().Contain("/stats/prices/");
            reused.Status.Should().Be(
                ItemWindowOpenStatus.ActivatedExisting);
            reused.Session.Should().BeSameAs(first.Session);
            presentation.Activated.Should().Equal(first.Session!.Id);
            second.Status.Should().Be(ItemWindowOpenStatus.Opened);
            adapter.Current.Sessions.Should().HaveCount(2);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task InvalidRequestIsIgnoredAndClosePersistsCurrentPreferences()
    {
        var directory = CreateDirectory();
        try
        {
            ItemWindowPreferences? saved = null;
            using var client = new HttpClient(new RoutingHandler(Response));
            using var adapter = await CreateAdapter(
                directory,
                client,
                savePreferences: preferences =>
                {
                    saved = preferences;
                    return true;
                });

            var rejected = await adapter.OpenAsync(Request(
                999,
                "UNKNOWN",
                ItemWindowOpenMode.OpenNewWindow));
            var opened = await adapter.OpenAsync(Request(
                1,
                "T4_MAIN_SWORD",
                ItemWindowOpenMode.OpenNewWindow));
            await opened.Session!.Runtime.SetMainQualityAsync(
                ItemWindowQuality.Excellent);
            var closed = await adapter.CloseAsync(opened.Session.Id);

            rejected.Status.Should().Be(ItemWindowOpenStatus.Rejected);
            closed.Sessions.Should().BeEmpty();
            saved.Should().NotBeNull();
            saved!.MainQualitySelection.Should().Be(4);
            saved.LocationFilters.Should().HaveCount(14);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task ServerSwitchIsTransactionalAndRebindsExistingRuntime()
    {
        var directory = CreateDirectory();
        try
        {
            var handler = new RoutingHandler(Response);
            using var client = new HttpClient(handler);
            using var adapter = await CreateAdapter(directory, client);
            var opened = await adapter.OpenAsync(Request(
                1,
                "T4_MAIN_SWORD",
                ItemWindowOpenMode.OpenNewWindow), Now);
            handler.Requests.Clear();

            var switched = await adapter.SwitchServerAsync(
                AlbionServerLocation.Asia,
                Now.AddMinutes(1));
            await opened.Session!.Runtime.RefreshMarketAsync(
                Now.AddMinutes(2));

            switched.WasSwitched.Should().BeTrue();
            switched.SourceSaveStatus.Should().Be(
                ItemWindowLocalMarketSaveStatus.Saved);
            switched.TargetLoadStatus.Should().Be(
                ItemWindowLocalMarketLoadStatus.Missing);
            adapter.Current.ActiveServer.Should().Be(
                AlbionServerLocation.Asia);
            handler.Requests.Where(uri =>
                    uri.AbsolutePath.Contains("/stats/prices/"))
                .Should().OnlyContain(uri => uri.Host == "east.example");
            File.Exists(Path.Combine(directory, "america", "Market.json"))
                .Should().BeTrue();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task SnapshotSwitchesServerAndFeedsCapturedLocalPriceSource()
    {
        var directory = CreateDirectory();
        try
        {
            using var client = new HttpClient(new RoutingHandler(Response));
            using var adapter = await CreateAdapter(directory, client);
            var opened = await adapter.OpenAsync(Request(
                1,
                "T4_MAIN_SWORD",
                ItemWindowOpenMode.OpenNewWindow), Now);
            var expires = Now.UtcDateTime.AddDays(30);
            var marketEvent = new TrackingMarketEvent(
                1,
                Now,
                TrackingMarketEventKind.OffersSnapshot)
            {
                ClusterIndex = "1002",
                AuctionEntriesJson =
                [Auction("T4_MAIN_SWORD", 1, 777, expires)]
            };

            await adapter.ApplySnapshotAsync(
                Snapshot(marketEvent),
                AlbionServerLocation.Europe,
                Now.AddMinutes(1));
            var state = await opened.Session!.Runtime.RefreshMarketAsync(
                Now.AddMinutes(2));

            adapter.Current.ActiveServer.Should().Be(
                AlbionServerLocation.Europe);
            state.Prices.MainPrices.Should().ContainSingle().Which.Price
                .SellPriceMin.Should().Be(777);
            adapter.Current.LocalMarket.LatestEventSequence.Should().Be(1);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task ClipboardExecutesExactIntentAndContainsHostFailure()
    {
        var directory = CreateDirectory();
        try
        {
            var clipboard = new RecordingClipboardHost();
            using var client = new HttpClient(new RoutingHandler(Response));
            using var adapter = await CreateAdapter(
                directory,
                client,
                clipboard: clipboard);

            var text = await adapter.CopyAsync("Caerleon");
            var number = await adapter.CopyAsync(123UL);
            clipboard.Throw = true;
            var failed = await adapter.CopyAsync("Martlock");

            text.Succeeded.Should().BeTrue();
            number.Intent.Text.Should().BeEmpty();
            clipboard.Values.Should().Equal("Caerleon", string.Empty);
            failed.Succeeded.Should().BeFalse();
            failed.ErrorMessage.Should().Be("clipboard failed");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void LinuxPathUsesPrivateServerScopedWindowsFilename()
    {
        var root = Path.Combine("tmp", "item-window-path-test");

        LinuxDesktopPaths.GetLocalMarketPricesPath(
                root,
                AlbionServerLocation.America)
            .Should().Be(Path.Combine(
                root,
                "server-data",
                "america",
                "Market.json"));
        var action = () => LinuxDesktopPaths.GetLocalMarketPricesPath(
            root,
            AlbionServerLocation.Unknown);
        action.Should().Throw<ArgumentOutOfRangeException>();
    }

    private static async Task<ItemWindowFeatureAdapter> CreateAdapter(
        string directory,
        HttpClient client,
        RecordingPresentationHost? presentation = null,
        RecordingClipboardHost? clipboard = null,
        Func<ItemWindowPreferences, bool>? savePreferences = null) =>
        await ItemWindowFeatureAdapter.CreateAsync(
            AlbionServerLocation.America,
            Catalog(),
            new ItemWindowPreferences([], 1, 1),
            TimeSpan.FromSeconds(10),
            "en-US",
            client,
            server => new ItemWindowLocalMarketStore(Path.Combine(
                directory,
                server.ToString().ToLowerInvariant(),
                "Market.json")),
            server => new Uri(server switch
            {
                AlbionServerLocation.America =>
                    "https://west.example/api/v2/",
                AlbionServerLocation.Asia =>
                    "https://east.example/api/v2/",
                AlbionServerLocation.Europe =>
                    "https://europe.example/api/v2/",
                _ => throw new ArgumentOutOfRangeException(nameof(server))
            }),
            savePreferences,
            presentation ?? new RecordingPresentationHost([]),
            clipboard ?? new RecordingClipboardHost(),
            Now);

    private static ItemCatalog Catalog() => new(
    [
        Item(1, "T4_MAIN_SWORD"),
        Item(2, "T4_BAG")
    ]);

    private static ItemCatalogEntry Item(int index, string name) => new(
        index,
        name,
        new Dictionary<string, string> { ["en-US"] = name },
        4,
        0,
        string.Empty,
        string.Empty,
        string.Empty)
    {
        ItemType = ItemCatalogType.Simple,
        ItemWindowInformation = new ItemWindowInformationMetadata(
            "items",
            "other",
            "1",
            0,
            false,
            true)
    };

    private static ItemWindowOpenRequest Request(
        int index,
        string name,
        ItemWindowOpenMode mode) => new(
        new ItemReference(index, name),
        mode);

    private static HttpResponseMessage Response(
        HttpRequestMessage request)
    {
        var json = request.RequestUri!.AbsolutePath.EndsWith(
            "/stats/gold",
            StringComparison.Ordinal)
            ? "[{\"price\":3000}]"
            : "[]";
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
    }

    private static TrackingPacketSnapshot Snapshot(
        TrackingMarketEvent marketEvent) => new(
        Now,
        0,
        0,
        0,
        [],
        [],
        [],
        [],
        [])
    {
        CaptureStartedAt = Now,
        MarketEvents = [marketEvent],
        LatestMarketEventSequence = marketEvent.Sequence
    };

    private static string Auction(
        string item,
        int quality,
        long silver,
        DateTime expires) =>
        JsonSerializer.Serialize(new TradeAuctionEntry
        {
            ItemTypeId = item,
            QualityLevel = quality,
            UnitPriceSilver = silver * 10_000,
            Expires = expires
        });

    private static string CreateDirectory()
    {
        var path = Path.Combine(
            Path.GetTempPath(),
            "sat-item-feature-tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private sealed class RoutingHandler(
        Func<HttpRequestMessage, HttpResponseMessage> responseFactory)
        : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!);
            return Task.FromResult(responseFactory(request));
        }
    }

    private sealed class RecordingPresentationHost(List<string> sequence)
        : IItemWindowPresentationHost
    {
        public List<Guid> Activated { get; } = [];

        public Task ShowAsync(
            ItemWindowDesktopSession session,
            CancellationToken cancellationToken)
        {
            sequence.Add($"show:{session.Item.UniqueName}");
            return Task.CompletedTask;
        }

        public Task ActivateAsync(
            ItemWindowDesktopSession session,
            CancellationToken cancellationToken)
        {
            Activated.Add(session.Id);
            sequence.Add($"activate:{session.Item.UniqueName}");
            return Task.CompletedTask;
        }

        public Task RefreshAsync(
            ItemWindowDesktopSession session,
            CancellationToken cancellationToken)
        {
            sequence.Add($"refresh:{session.Item.UniqueName}");
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingClipboardHost : IItemWindowClipboardHost
    {
        public List<string> Values { get; } = [];
        public bool Throw { get; set; }

        public Task SetTextAsync(
            string text,
            CancellationToken cancellationToken)
        {
            if (Throw)
            {
                throw new InvalidOperationException("clipboard failed");
            }

            Values.Add(text);
            return Task.CompletedTask;
        }
    }
}
