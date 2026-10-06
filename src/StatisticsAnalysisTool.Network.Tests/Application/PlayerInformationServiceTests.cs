using System.Net;
using System.Text;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameInfo;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class PlayerInformationServiceTests
{
    private static readonly DateTimeOffset Now = new(
        2026,
        8,
        9,
        12,
        0,
        0,
        TimeSpan.Zero);

    [Test]
    public void Endpoints_PreserveTheThreeCurrentAlbionServers()
    {
        AlbionGameInfoEndpoints.Resolve(AlbionServerLocation.America).Host
            .Should().Be("gameinfo.albiononline.com");
        AlbionGameInfoEndpoints.Resolve(AlbionServerLocation.Asia).Host
            .Should().Be("gameinfo-sgp.albiononline.com");
        AlbionGameInfoEndpoints.Resolve(AlbionServerLocation.Europe).Host
            .Should().Be("gameinfo-ams.albiononline.com");

        var action = () => AlbionGameInfoEndpoints.Resolve(
            AlbionServerLocation.Unknown);
        action.Should().Throw<InvalidDataException>();
    }

    [Test]
    public async Task Client_SearchPreservesSourceOrderFieldsAndEscapedQuery()
    {
        var handler = new StubHandler(request => Json(
            """
            {
              "players": [
                {
                  "Id": "first-id", "Name": "Ray An", "GuildId": "g1",
                  "GuildName": "Guild", "AllianceId": "a1",
                  "AllianceName": "Alliance", "Avatar": "avatar",
                  "AvatarRing": "ring", "KillFame": 123, "DeathFame": 45,
                  "FameRatio": 2.5, "totalKills": 9, "gvgKills": 8,
                  "gvgWon": 7
                },
                { "Id": "second-id", "Name": "PlayerOnea" }
              ]
            }
            """));
        using var client = new HttpClient(handler);
        var source = new AlbionPlayerInformationClient(client);

        var result = await source.SearchAsync(
            AlbionServerLocation.Europe,
            "Ray An+");

        handler.Requests.Should().ContainSingle();
        handler.Requests[0].Host.Should().Be("gameinfo-ams.albiononline.com");
        handler.Requests[0].Query.Should().Be("?q=Ray%20An%2B");
        result.Select(entry => entry.Id).Should().Equal("first-id", "second-id");
        result[0].Should().Be(new PlayerInformationSearchEntry(
            "first-id",
            "Ray An",
            "g1",
            "Guild",
            "a1",
            "Alliance",
            "avatar",
            "ring",
            123,
            45,
            2.5,
            9,
            8,
            7));
    }

    [Test]
    public async Task Client_DetailsMapsEveryStatisticDisplayedByWpf()
    {
        var handler = new StubHandler(_ => Json(
            """
            {
              "Id": "player/id", "Name": "PlayerOne", "GuildId": "guild-id",
              "GuildName": "Guild", "AllianceId": "alliance-id",
              "AllianceName": "Alliance", "AllianceTag": "TAG",
              "Avatar": "avatar", "AvatarRing": "ring", "KillFame": 1001,
              "DeathFame": 102, "FameRatio": 9.81,
              "LifetimeStatistics": {
                "PvE": { "Total": 100, "Royal": 10, "Outlands": 20,
                           "Hellgate": 30, "Avalon": 40 },
                "Gathering": {
                  "Fiber": { "Total": 1, "Royal": 2, "Outlands": 3 },
                  "Hide":  { "Total": 4, "Royal": 5, "Outlands": 6 },
                  "Ore":   { "Total": 7, "Royal": 8, "Outlands": 9 },
                  "Rock":  { "Total": 10, "Royal": 11, "Outlands": 12 },
                  "Wood":  { "Total": 13, "Royal": 14, "Outlands": 15 },
                  "All":   { "Total": 16, "Royal": 17, "Outlands": 18 }
                },
                "Crafting": { "Total": 19, "Royal": 20, "Outlands": 21,
                               "Avalon": 22 },
                "CrystalLeague": 23,
                "Timestamp": "2026-08-08T11:22:33Z"
              }
            }
            """));
        using var client = new HttpClient(handler);
        var source = new AlbionPlayerInformationClient(client);

        var result = await source.GetDetailsAsync(
            AlbionServerLocation.Asia,
            "player/id");

        handler.Requests.Single().Host.Should()
            .Be("gameinfo-sgp.albiononline.com");
        handler.Requests.Single().AbsolutePath.Should()
            .Be("/api/gameinfo/players/player%2Fid");
        result.Id.Should().Be("player/id");
        result.Name.Should().Be("PlayerOne");
        result.KillFame.Should().Be(1001);
        result.DeathFame.Should().Be(102);
        result.FameRatio.Should().Be(9.81);
        result.LifetimeStatistics.Pve.Should().Be(
            new PlayerInformationRegionStatistics(100, 10, 20, 30));
        result.LifetimeStatistics.Gathering.Fiber.Should().Be(
            new PlayerInformationRegionStatistics(1, 2, 3));
        result.LifetimeStatistics.Gathering.All.Should().Be(
            new PlayerInformationRegionStatistics(16, 17, 18));
        result.LifetimeStatistics.Crafting.Should().Be(
            new PlayerInformationRegionStatistics(19, 20, 21));
        result.LifetimeStatistics.CrystalLeague.Should().Be(23);
        result.LifetimeStatistics.Timestamp.Should().Be(
            new DateTimeOffset(2026, 8, 8, 11, 22, 33, TimeSpan.Zero));
    }

    [Test]
    public async Task Client_MissingLifetimeNodesProjectAsZeroInsteadOfCrashing()
    {
        using var client = new HttpClient(new StubHandler(_ => Json(
            """{"Id":"id","Name":"PlayerOne","LifetimeStatistics":{}}""")));
        var source = new AlbionPlayerInformationClient(client);

        var result = await source.GetDetailsAsync(
            AlbionServerLocation.America,
            "id");

        result.LifetimeStatistics.Pve.Should().Be(
            new PlayerInformationRegionStatistics(0, 0, 0, 0));
        result.LifetimeStatistics.Gathering.Wood.Should().Be(
            new PlayerInformationRegionStatistics(0, 0, 0, 0));
        result.LifetimeStatistics.Crafting.Should().Be(
            new PlayerInformationRegionStatistics(0, 0, 0, 0));
    }

    [Test]
    public async Task Search_UsesTheWindowsThreeCharacterGateWithoutTrimming()
    {
        var source = new FakeSource();
        var service = new PlayerInformationService(source);

        (await service.SearchAsync(AlbionServerLocation.America, null))
            .Results.Should().BeEmpty();
        (await service.SearchAsync(AlbionServerLocation.America, "ab"))
            .Results.Should().BeEmpty();
        (await service.SearchAsync(AlbionServerLocation.America, "  a"))
            .Results.Should().ContainSingle();

        source.SearchQueries.Should().Equal("  a");
    }

    [Test]
    public async Task LoadSearchedPlayer_PreservesWindowsFirstResultRule()
    {
        var source = new FakeSource
        {
            SearchResults =
            [
                Entry("first", "Different"),
                Entry("second", "PlayerOne")
            ]
        };
        var service = new PlayerInformationService(source);

        var result = await service.LoadSearchedPlayerAsync(
            AlbionServerLocation.Europe,
            "PlayerOne",
            Now);

        source.DetailIds.Should().Equal("first");
        result.Snapshot!.Timestamp.Should().Be(Now);
        result.Snapshot.SearchEntry.Name.Should().Be("Different");
    }

    [Test]
    public async Task LoadLocalPlayer_PreservesExactAndConfiguredLineRules()
    {
        var source = new FakeSource
        {
            SearchResults =
            [
                Entry("similar", "PlayerOneTwo"),
                Entry("first-exact", "PlayerOne"),
                Entry("second-exact", "PlayerOne")
            ]
        };
        var service = new PlayerInformationService(source);

        var first = await service.LoadLocalPlayerAsync(
            AlbionServerLocation.America,
            "PlayerOne",
            exactMatchLineNumber: 0,
            Now);
        var configured = await service.LoadLocalPlayerAsync(
            AlbionServerLocation.America,
            "PlayerOne",
            exactMatchLineNumber: 2,
            Now);

        first.Snapshot!.SearchEntry.Id.Should().Be("first-exact");
        configured.Snapshot!.SearchEntry.Id.Should().Be("second-exact");
        source.DetailIds.Should().Equal("first-exact", "second-exact");
    }

    [Test]
    public async Task FailuresBecomeEmptyErrorStatesButCallerCancellationEscapes()
    {
        var source = new FakeSource { Error = new HttpRequestException("offline") };
        var service = new PlayerInformationService(source);

        var search = await service.SearchAsync(
            AlbionServerLocation.America,
            "PlayerOne");
        var load = await service.LoadSearchedPlayerAsync(
            AlbionServerLocation.America,
            "PlayerOne",
            Now);

        search.Results.Should().BeEmpty();
        search.Error.Should().Be("offline");
        load.Snapshot.Should().BeNull();
        load.Error.Should().Be("offline");

        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        source.Error = new OperationCanceledException(cancellation.Token);
        var action = async () => await service.SearchAsync(
            AlbionServerLocation.America,
            "PlayerOne",
            cancellation.Token);
        await action.Should().ThrowAsync<OperationCanceledException>();
    }

    private static PlayerInformationSearchEntry Entry(string id, string name) =>
        new(
            id,
            name,
            string.Empty,
            string.Empty,
            string.Empty,
            string.Empty,
            string.Empty,
            string.Empty,
            null,
            null,
            null,
            null,
            null,
            null);

    private static PlayerInformationDetails Details(string id) =>
        new(
            id,
            "Details",
            string.Empty,
            string.Empty,
            string.Empty,
            string.Empty,
            string.Empty,
            string.Empty,
            string.Empty,
            0,
            0,
            0,
            new PlayerInformationLifetimeStatistics(
                new PlayerInformationRegionStatistics(0, 0, 0),
                new PlayerInformationGatheringStatistics(
                    new PlayerInformationRegionStatistics(0, 0, 0),
                    new PlayerInformationRegionStatistics(0, 0, 0),
                    new PlayerInformationRegionStatistics(0, 0, 0),
                    new PlayerInformationRegionStatistics(0, 0, 0),
                    new PlayerInformationRegionStatistics(0, 0, 0),
                    new PlayerInformationRegionStatistics(0, 0, 0)),
                new PlayerInformationRegionStatistics(0, 0, 0),
                0,
                null));

    private static HttpResponseMessage Json(string json) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };

    private sealed class StubHandler(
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

    private sealed class FakeSource : IPlayerInformationSource
    {
        public IReadOnlyList<PlayerInformationSearchEntry> SearchResults { get; set; } =
            [Entry("id", "PlayerOne")];

        public Exception? Error { get; set; }
        public List<string> SearchQueries { get; } = [];
        public List<string> DetailIds { get; } = [];

        public Task<IReadOnlyList<PlayerInformationSearchEntry>> SearchAsync(
            AlbionServerLocation server,
            string query,
            CancellationToken cancellationToken = default)
        {
            SearchQueries.Add(query);
            if (Error is not null)
            {
                return Task.FromException<
                    IReadOnlyList<PlayerInformationSearchEntry>>(Error);
            }

            return Task.FromResult(SearchResults);
        }

        public Task<PlayerInformationDetails> GetDetailsAsync(
            AlbionServerLocation server,
            string playerId,
            CancellationToken cancellationToken = default)
        {
            DetailIds.Add(playerId);
            if (Error is not null)
            {
                return Task.FromException<PlayerInformationDetails>(Error);
            }

            return Task.FromResult(Details(playerId));
        }
    }
}
