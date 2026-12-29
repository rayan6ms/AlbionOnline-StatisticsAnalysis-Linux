using System.Net;
using System.Text;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public class DashboardKillDeathTests
{
    private string _tempDirectory = null!;

    [SetUp]
    public void SetUp()
    {
        _tempDirectory = Path.Combine(
            Path.GetTempPath(),
            $"albion-kill-death-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDirectory);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_tempDirectory))
        {
            Directory.Delete(_tempDirectory, recursive: true);
        }
    }

    [Test]
    public void Calculate_MatchesWindowsUtcDateWindowsAndDetailRows()
    {
        var now = new DateTimeOffset(2026, 7, 29, 18, 0, 0, TimeSpan.Zero);
        var player = new TrackingPlayerIdentity("PlayerOne", AlbionServerLocation.America);
        var events = new[]
        {
            Event(PlayerKillDeathEventKind.Kill, 1, now, "PlayerOne", 1_200, "Enemy A", 900),
            Event(PlayerKillDeathEventKind.SoloKill, 1, now, "PlayerOne", 1_200, "Enemy A", 900),
            Event(PlayerKillDeathEventKind.Kill, 2, now.AddDays(-6), "PlayerOne", 1_000, "Enemy B", 800),
            Event(PlayerKillDeathEventKind.Death, 3, now.AddDays(-29), "Enemy C", 1_100, "PlayerOne", 700),
            Event(PlayerKillDeathEventKind.Kill, 4, now.AddDays(-7), "PlayerOne", 2_000, "Excluded", 2_000),
            Event(PlayerKillDeathEventKind.Death, 5, now.AddDays(-30), "Excluded", 2_000, "PlayerOne", 2_000),
            Event(PlayerKillDeathEventKind.Kill, 6, now, "Other", 2_000, "Excluded", 2_000)
        };

        var result = DashboardKillDeathCalculator.Calculate(player, events, now);

        result.KillsToday.Should().Be(1);
        result.KillsThisWeek.Should().Be(2);
        result.KillsThisMonth.Should().Be(3);
        result.SoloKillsToday.Should().Be(1);
        result.SoloKillsThisWeek.Should().Be(1);
        result.SoloKillsThisMonth.Should().Be(1);
        result.DeathsToday.Should().Be(0);
        result.DeathsThisWeek.Should().Be(0);
        result.DeathsThisMonth.Should().Be(1);
        result.AverageItemPowerWhenKilling.Should().Be(1_350);
        result.AverageItemPowerOfKilledEnemies.Should().Be(1_150);
        result.AverageItemPowerWhenDying.Should().Be(1_350);
    }

    [Test]
    public void CaptureIdentity_CombinesJoinCharacterWithDetectedServer()
    {
        var accumulator = new TrackingPacketAccumulator();
        accumulator.SetCurrentServer(AlbionServerLocation.Europe);
        accumulator.Add(new ResponsePacket((short) OperationCodes.Join, new Dictionary<byte, object>
        {
            { 2, "PlayerOne" },
            { 8, "T5_FOREST_RED" },
            { 65, "1001" }
        }));

        var snapshot = accumulator.CreateSnapshot();

        snapshot.CurrentPlayer.Should().Be(
            new TrackingPlayerIdentity("PlayerOne", AlbionServerLocation.Europe));
        AlbionServerLocationResolver.FromSourceIp("5.188.125.42")
            .Should().Be(AlbionServerLocation.America);
        AlbionServerLocationResolver.FromSourceIp("85.234.70.71")
            .Should().Be(AlbionServerLocation.America);
        AlbionServerLocationResolver.FromIPv4Bytes([85, 234, 70, 71])
            .Should().Be(AlbionServerLocation.America);
        AlbionServerLocationResolver.FromSourceIp("85.234.69.255")
            .Should().Be(AlbionServerLocation.Unknown);
        AlbionServerLocationResolver.FromSourceIp("85.234.71.0")
            .Should().Be(AlbionServerLocation.Unknown);
        AlbionServerLocationResolver.FromSourceIp("5.45.187.9")
            .Should().Be(AlbionServerLocation.Asia);
        AlbionServerLocationResolver.FromSourceIp("193.169.238.4")
            .Should().Be(AlbionServerLocation.Europe);
        AlbionServerLocationResolver.FromSourceIp("127.0.0.1")
            .Should().Be(AlbionServerLocation.Unknown);
    }

    [Test]
    public async Task Client_FetchesCurrentServerEndpointsAndCachesTheMergedRows()
    {
        var handler = new StubHandler(request =>
        {
            var path = request.RequestUri!.PathAndQuery;
            return path switch
            {
                "/api/gameinfo/search?q=PlayerOne" => Json(
                    """{"players":[{"Id":"player-id","Name":"PlayerOne"}]}"""),
                "/api/gameinfo/players/player-id/deaths" => Json(
                    """[{"EventId":1,"TimeStamp":"2026-07-29T12:00:00Z","Killer":{"Name":"Enemy","AverageItemPower":800},"Victim":{"Name":"PlayerOne","AverageItemPower":700}}]"""),
                "/api/gameinfo/players/player-id/topkills?range=month&offset=0" => Json(
                    """[{"EventId":2,"TimeStamp":"2026-07-29T13:00:00Z","Killer":{"Name":"PlayerOne","AverageItemPower":1100},"Victim":{"Name":"Enemy","AverageItemPower":900}}]"""),
                "/api/gameinfo/players/player-id/solokills?range=month&offset=0" => Json(
                    """[{"EventId":2,"TimeStamp":"2026-07-29T13:00:00Z","Killer":{"Name":"PlayerOne","AverageItemPower":1100},"Victim":{"Name":"Enemy","AverageItemPower":900}}]"""),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound)
            };
        });
        using var httpClient = new HttpClient(handler);
        var store = new PlayerKillDeathCacheStore(
            Path.Combine(_tempDirectory, "player-kills-deaths.json"));
        var client = new AlbionKillDeathClient(httpClient, store);
        var player = new TrackingPlayerIdentity("PlayerOne", AlbionServerLocation.Europe);
        var now = new DateTimeOffset(2026, 7, 29, 18, 0, 0, TimeSpan.Zero);

        var result = await client.GetAsync(player, now);

        handler.Requests.Should().HaveCount(4);
        handler.Requests.Should().OnlyContain(x =>
            x.Host == "gameinfo-ams.albiononline.com");
        result.KillsToday.Should().Be(1);
        result.SoloKillsToday.Should().Be(1);
        result.DeathsToday.Should().Be(1);
        result.AverageItemPowerWhenKilling.Should().Be(1_100);
        result.AverageItemPowerOfKilledEnemies.Should().Be(900);
        result.AverageItemPowerWhenDying.Should().Be(700);
        result.IsCached.Should().BeFalse();
        result.Error.Should().BeNull();
        store.Load(player)!.Events.Should().HaveCount(3);

        var cached = await client.GetAsync(player, now.AddMinutes(1));

        handler.Requests.Should().HaveCount(4);
        cached.IsCached.Should().BeTrue();
        cached.KillsToday.Should().Be(1);
    }

    [Test]
    public async Task Client_WhenRefreshFails_PreservesStaleCachedStatistics()
    {
        var player = new TrackingPlayerIdentity("PlayerOne", AlbionServerLocation.America);
        var lastUpdate = new DateTimeOffset(2026, 7, 29, 12, 0, 0, TimeSpan.Zero);
        var store = new PlayerKillDeathCacheStore(
            Path.Combine(_tempDirectory, "player-kills-deaths.json"));
        store.Save(new PlayerKillDeathCache(
            player,
            lastUpdate,
            [Event(PlayerKillDeathEventKind.Kill, 1, lastUpdate, "PlayerOne", 1_100, "Enemy", 900)]));
        using var httpClient = new HttpClient(new StubHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)));
        var client = new AlbionKillDeathClient(httpClient, store);

        var result = await client.GetAsync(player, lastUpdate.AddMinutes(6));

        result.KillsToday.Should().Be(1);
        result.IsCached.Should().BeTrue();
        result.LastUpdate.Should().Be(lastUpdate);
        result.Error.Should().NotBeNullOrWhiteSpace();
    }

    [Test]
    public void CacheStore_PreservesSeparateCharacterAndServerHistories()
    {
        var store = new PlayerKillDeathCacheStore(
            Path.Combine(_tempDirectory, "player-kills-deaths.json"));
        var america = new TrackingPlayerIdentity("PlayerOne", AlbionServerLocation.America);
        var europe = new TrackingPlayerIdentity("PlayerOne", AlbionServerLocation.Europe);
        var now = DateTimeOffset.UtcNow;

        store.Save(new PlayerKillDeathCache(
            america,
            now,
            [Event(PlayerKillDeathEventKind.Kill, 1, now, "PlayerOne", 1_000, "A", 900)]));
        store.Save(new PlayerKillDeathCache(
            europe,
            now,
            [Event(PlayerKillDeathEventKind.Death, 2, now, "B", 1_000, "PlayerOne", 900)]));

        store.LoadAll().Should().HaveCount(2);
        store.Load(america)!.Events.Should().ContainSingle(x => x.EventId == 1);
        store.Load(europe)!.Events.Should().ContainSingle(x => x.EventId == 2);
    }

    private static PlayerKillDeathEvent Event(
        PlayerKillDeathEventKind kind,
        int id,
        DateTimeOffset timestamp,
        string killer,
        double killerItemPower,
        string victim,
        double victimItemPower)
    {
        return new PlayerKillDeathEvent(
            kind,
            id,
            timestamp,
            new PlayerKillDeathParticipant(killer, killerItemPower),
            new PlayerKillDeathParticipant(victim, victimItemPower));
    }

    private static HttpResponseMessage Json(string json)
    {
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
    }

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
}
