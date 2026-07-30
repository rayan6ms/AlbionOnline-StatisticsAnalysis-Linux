using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameInfo;
using StatisticsAnalysisTool.Network.Tracking;
using WpfEnums = StatisticsAnalysisTool.Enumerations;
using WpfModels = StatisticsAnalysisTool.Models;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class CurrentPlayerInformationV10HostTests
{
    [Test]
    public void V10Rules_ResolveInitialServer_AvatarUrls_AndServerOptionContract()
    {
        CurrentPlayerInformationV10Rules.ResolveInitialSearchServer(
                AlbionServerLocation.Asia,
                AlbionServerLocation.America)
            .Should().Be(AlbionServerLocation.Asia);

        CurrentPlayerInformationV10Rules.ResolveInitialSearchServer(
                AlbionServerLocation.Unknown,
                AlbionServerLocation.America)
            .Should().Be(AlbionServerLocation.America);

        CurrentPlayerInformationV10Rules.ResolveInitialSearchServer(
                AlbionServerLocation.Unknown,
                AlbionServerLocation.Unknown)
            .Should().Be(AlbionServerLocation.Europe);

        CurrentPlayerInformationV10Rules.GetAvatarAssetUrl(null).Should().BeEmpty();
        CurrentPlayerInformationV10Rules.GetAvatarAssetUrl("AVATAR 01")
            .Should().Be("https://www.albiondatabase.com/icons/avatars/AVATAR%2001.png");

        var wpfOption = new WpfModels.PlayerInformationServerOption(WpfEnums.ServerLocation.Europe, "Europe");
        var portableOption = new CurrentPlayerInformationServerOption(AlbionServerLocation.Europe, "Europe");
        ((int)portableOption.ServerLocation).Should().Be((int)wpfOption.ServerLocation);
        portableOption.DisplayName.Should().Be(wpfOption.DisplayName);
    }

    [Test]
    public async Task Host_SearchesWithTrimming_LoadsDirectly_AndBackfillsAvatarsFromDeathsThenKills()
    {
        var now = new DateTimeOffset(2026, 11, 26, 14, 30, 0, TimeSpan.Zero);
        var entry = CreateSearchEntry("p-1", "RangerOne", avatar: "", avatarRing: "");
        var source = new FakePlayerSource(
            searchResults: [entry],
            detailsById: new Dictionary<string, PlayerInformationDetails>
            {
                ["p-1"] = CreateDetails("p-1", "RangerOne", avatar: "", avatarRing: "")
            });
        var avatarSource = new FakeAvatarSource(
            deathAvatar: new CurrentPlayerInformationAvatarFallback("AVATAR_FROM_DEATH", ""),
            killAvatar: new CurrentPlayerInformationAvatarFallback("AVATAR_FROM_KILL", "RING_FROM_KILL"));

        using var host = new CurrentPlayerInformationHost(
            source,
            avatarSource,
            currentDetectedServer: AlbionServerLocation.America,
            utcNow: () => now,
            searchDelay: TimeSpan.Zero);

        // Trimmed < 3 chars does not query API
        var shortState = await host.UpdateSearchSuggestionsAsync("  ab  ");
        shortState.SearchSuggestions.Should().BeEmpty();
        source.SearchCalls.Should().Be(0);

        // Trimmed >= 3 chars queries API with trimmed query
        var found = await host.UpdateSearchSuggestionsAsync("  Ran  ");
        found.IsSearchResultOpen.Should().BeTrue();
        found.SearchSuggestions.Should().ContainSingle(x => x.Id == "p-1");
        source.LastQuery.Should().Be("Ran");

        // Direct player load pulls avatar from death and missing ring from kill
        var loaded = await host.LoadSearchedPlayerAsync(entry);
        loaded.IsSearchResultOpen.Should().BeFalse();
        loaded.SearchedProfile.Should().NotBeNull();
        loaded.SearchedProfile!.HasData.Should().BeTrue();
        loaded.SearchedProfile.ServerLocation.Should().Be(AlbionServerLocation.America);
        loaded.SearchedProfile.ServerName.Should().Be("America");
        loaded.SearchedProfile.Details.Avatar.Should().Be("AVATAR_FROM_DEATH");
        loaded.SearchedProfile.Details.AvatarRing.Should().Be("RING_FROM_KILL");
        loaded.SearchedProfile.AvatarImageUrl
            .Should().Be("https://www.albiondatabase.com/icons/avatars/AVATAR_FROM_DEATH.png");
        avatarSource.DeathCalls.Should().Be(1);
        avatarSource.KillCalls.Should().Be(1);

        // Switching search server clears suggestions & searched profile
        var switched = host.SelectSearchServer(AlbionServerLocation.Asia);
        switched.SelectedSearchServer.Should().Be(AlbionServerLocation.Asia);
        switched.SearchSuggestions.Should().BeEmpty();
        switched.SearchedProfile.Should().BeNull();

        // Switching to Local tab disables search input
        var localTab = host.SelectTab(1);
        localTab.IsLocalPlayerTabSelected.Should().BeTrue();
        localTab.IsSearchInputEnabled.Should().BeFalse();
    }

    [Test]
    public async Task Host_LoadsLocalPlayer_DeduplicatesSameServer_AndReloadsOnServerChange()
    {
        var now = new DateTimeOffset(2026, 11, 26, 15, 0, 0, TimeSpan.Zero);
        var localEntry = CreateSearchEntry("local-1", "MyHero", avatar: "AV1", avatarRing: "RG1");
        var source = new FakePlayerSource(
            searchResults: [localEntry],
            detailsById: new Dictionary<string, PlayerInformationDetails>
            {
                ["local-1"] = CreateDetails("local-1", "MyHero", avatar: "", avatarRing: "")
            });
        var avatarSource = new FakeAvatarSource(null, null);

        using var host = new CurrentPlayerInformationHost(
            source,
            avatarSource,
            currentDetectedServer: AlbionServerLocation.Europe,
            utcNow: () => now,
            searchDelay: TimeSpan.Zero);

        var firstLoad = await host.LoadLocalPlayerAsync("  MyHero  ");
        firstLoad.LocalProfile.Should().NotBeNull();
        firstLoad.LocalProfile!.ServerLocation.Should().Be(AlbionServerLocation.Europe);
        // Avatar backfilled from SearchEntry -> no death/kill calls needed!
        firstLoad.LocalProfile.Details.Avatar.Should().Be("AV1");
        firstLoad.LocalProfile.Details.AvatarRing.Should().Be("RG1");
        avatarSource.DeathCalls.Should().Be(0);
        avatarSource.KillCalls.Should().Be(0);
        source.SearchCalls.Should().Be(1);

        // Same name + same server is skipped
        await host.LoadLocalPlayerAsync("MyHero");
        source.SearchCalls.Should().Be(1);

        // Detected server change triggers automatic reload on new server
        var changed = await host.OnDetectedServerChangedAsync(AlbionServerLocation.America);
        changed.LocalProfile.Should().NotBeNull();
        changed.LocalProfile!.ServerLocation.Should().Be(AlbionServerLocation.America);
        source.SearchCalls.Should().Be(2);

        // Unknown server clears LocalProfile
        var unknown = await host.OnDetectedServerChangedAsync(AlbionServerLocation.Unknown);
        unknown.LocalProfile.Should().BeNull();
    }

    private static PlayerInformationSearchEntry CreateSearchEntry(
        string id,
        string name,
        string avatar,
        string avatarRing) =>
        new(id, name, "g1", "Guild", "a1", "Ally", avatar, avatarRing, 1000, 500, 2.0, 5, 0, 0);

    private static PlayerInformationDetails CreateDetails(
        string id,
        string name,
        string avatar,
        string avatarRing)
    {
        var emptyRegion = new PlayerInformationRegionStatistics(0, 0, 0);
        var gathering = new PlayerInformationGatheringStatistics(
            emptyRegion, emptyRegion, emptyRegion, emptyRegion, emptyRegion, emptyRegion);
        return new PlayerInformationDetails(
            id, name, "g1", "Guild", "a1", "Ally", "ALY", avatar, avatarRing,
            1000, 500, 2.0,
            new PlayerInformationLifetimeStatistics(emptyRegion, gathering, emptyRegion, 0, null));
    }

    private sealed class FakePlayerSource(
        IReadOnlyList<PlayerInformationSearchEntry> searchResults,
        IReadOnlyDictionary<string, PlayerInformationDetails> detailsById) : IPlayerInformationSource
    {
        public int SearchCalls { get; private set; }
        public string? LastQuery { get; private set; }

        public Task<IReadOnlyList<PlayerInformationSearchEntry>> SearchAsync(
            AlbionServerLocation server,
            string query,
            CancellationToken cancellationToken = default)
        {
            SearchCalls++;
            LastQuery = query;
            return Task.FromResult(searchResults);
        }

        public Task<PlayerInformationDetails> GetDetailsAsync(
            AlbionServerLocation server,
            string playerId,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(detailsById[playerId]);
        }
    }

    private sealed class FakeAvatarSource(
        CurrentPlayerInformationAvatarFallback? deathAvatar,
        CurrentPlayerInformationAvatarFallback? killAvatar) : ICurrentPlayerInformationAvatarSource
    {
        public int DeathCalls { get; private set; }
        public int KillCalls { get; private set; }

        public Task<CurrentPlayerInformationAvatarFallback?> GetLatestDeathAvatarAsync(
            AlbionServerLocation server,
            string playerId,
            CancellationToken cancellationToken = default)
        {
            DeathCalls++;
            return Task.FromResult(deathAvatar);
        }

        public Task<CurrentPlayerInformationAvatarFallback?> GetLatestKillAvatarAsync(
            AlbionServerLocation server,
            string playerId,
            CancellationToken cancellationToken = default)
        {
            KillCalls++;
            return Task.FromResult(killAvatar);
        }
    }
}
