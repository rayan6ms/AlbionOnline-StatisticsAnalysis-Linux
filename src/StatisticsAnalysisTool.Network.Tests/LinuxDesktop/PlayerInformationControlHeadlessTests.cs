using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameInfo;
using StatisticsAnalysisTool.LinuxDesktop;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.LinuxDesktop;

[TestFixture]
public sealed class PlayerInformationControlHeadlessTests
{
    [AvaloniaTest]
    public void PlayerInformationTab_RendersSearchBarServerSelectorAndTwoProfileTabs()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var viewModel = new MainWindowViewModel(
                CreateIsolatedFixtureArgs(directory, "player-information"));
            var window = new MainWindow { DataContext = viewModel };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            try
            {
                var tabControl = window.GetVisualDescendants()
                    .OfType<TabControl>()
                    .First(x => x.Classes.Contains("MainTabs"));
                tabControl.SelectedIndex.Should().Be(12);

                var control = window.GetVisualDescendants()
                    .OfType<PlayerInformationControl>()
                    .Single();

                control.FindControl<TextBox>("PlayerSearchTextBox").Should().NotBeNull();
                control.FindControl<ComboBox>("SearchServerComboBox").Should().NotBeNull();
                control.FindControl<Button>("CancelPlayerSearchButton")!.IsVisible
                    .Should().BeFalse();
                control.FindControl<Border>("SearchResultsDropdown")!.IsVisible
                    .Should().BeFalse();

                var profileTabs = control.FindControl<TabControl>("PlayerProfileTabControl");
                profileTabs.Should().NotBeNull();
                profileTabs!.ItemCount.Should().Be(2);
                profileTabs.SelectedIndex.Should().Be(0);

                viewModel.PlayerInformationPanel.SearchServers
                    .Select(x => x.ServerLocation)
                    .Should().Equal(
                        AlbionServerLocation.America,
                        AlbionServerLocation.Asia,
                        AlbionServerLocation.Europe);

                Avalonia.Platform.AssetLoader.Exists(
                    new Uri("avares://StatisticsAnalysisTool.LinuxDesktop/Assets/pickaxe.png"))
                    .Should().BeTrue();
            }
            finally
            {
                window.Close();
                Dispatcher.UIThread.RunJobs();
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [AvaloniaTest]
    public async Task PlayerInformation_SearchSelectAndProfileRendering_PopulatesHeroKpiPvpPveGatheringAndApiCards()
    {
        var translations = DashboardTranslations.Load("en-US");
        var source = new FakePlayerInformationSource();
        using var panel = new PlayerInformationPanelViewModel(
            translations,
            source,
            currentDetectedServer: AlbionServerLocation.Europe,
            startupServer: AlbionServerLocation.Europe,
            searchDelay: TimeSpan.Zero,
            utcNow: () => new DateTimeOffset(2026, 11, 26, 15, 0, 0, TimeSpan.Zero));

        var control = new PlayerInformationControl { DataContext = panel };
        var window = new Window { Content = control };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            await panel.UpdateSearchTextAsync("Triky");
            Dispatcher.UIThread.RunJobs();

            panel.IsSearchResultOpen.Should().BeTrue();
            panel.SearchSuggestions.Should().HaveCount(1);
            panel.SearchSuggestions[0].Name.Should().Be("Triky313");

            await panel.SelectSearchSuggestionAsync(panel.SearchSuggestions[0]);
            Dispatcher.UIThread.RunJobs();

            panel.IsSearchResultOpen.Should().BeFalse();
            panel.SearchedProfile.HasData.Should().BeTrue();
            panel.SearchedProfile.Name.Should().Be("Triky313");
            panel.SearchedProfile.GuildName.Should().Be("Albion Guild");
            panel.SearchedProfile.AllianceName.Should().Be("ALLY");
            panel.SearchedProfile.ServerName.Should().Be(translations.EuropeServer);
            panel.SearchedProfile.TotalKillsText.Should().Be("321");
            panel.SearchedProfile.GvgKillsText.Should().Be("12");
            panel.SearchedProfile.GvgWonText.Should().Be("5");
            panel.SearchedProfile.FameRatioText.Should().Be("4.25");
            panel.SearchedProfile.Avatar.Should().Be("AVATAR_01");
            panel.SearchedProfile.AvatarRing.Should().Be("RING_02");

            var renderedTexts = control.GetVisualDescendants()
                .OfType<TextBlock>()
                .Select(x => x.Text)
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .ToList();
            renderedTexts.Should().Contain("Triky313");
            renderedTexts.Should().Contain("Albion Guild");
            renderedTexts.Should().Contain("ALLY");
            renderedTexts.Should().Contain("AVATAR_01");
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaTest]
    public async Task PlayerInformation_ServerSwitchClearsSearchAndLocalTabLoadsLocalPlayer()
    {
        var translations = DashboardTranslations.Load("en-US");
        var source = new FakePlayerInformationSource();
        using var panel = new PlayerInformationPanelViewModel(
            translations,
            source,
            currentDetectedServer: AlbionServerLocation.Europe,
            startupServer: AlbionServerLocation.Europe,
            searchDelay: TimeSpan.Zero);

        await panel.UpdateSearchTextAsync("Triky");
        await panel.SelectSearchSuggestionAsync(panel.SearchSuggestions[0]);
        panel.SearchedProfile.HasData.Should().BeTrue();

        // Switching search server clears suggestions & searched profile
        panel.SelectedSearchServer = panel.SearchServers.Single(
            x => x.ServerLocation == AlbionServerLocation.America);
        panel.SearchedProfile.HasData.Should().BeFalse();
        panel.SearchSuggestions.Should().BeEmpty();

        // Loading local player populates LocalProfile independently
        await panel.LoadLocalPlayerAsync("Triky313");
        panel.SelectedPlayerTabIndex = 1;
        panel.IsLocalPlayerTabSelected.Should().BeTrue();
        panel.IsSearchedPlayerTabSelected.Should().BeFalse();
        panel.IsSearchInputEnabled.Should().BeFalse();
        panel.LocalProfile.HasData.Should().BeTrue();
        panel.LocalProfile.Name.Should().Be("Triky313");
    }

    [AvaloniaTest]
    public async Task PlayerInformation_MinimumLengthGateAndCancelSearch_PreserveStateCleanly()
    {
        var translations = DashboardTranslations.Load("en-US");
        var source = new FakePlayerInformationSource();
        using var panel = new PlayerInformationPanelViewModel(
            translations,
            source,
            currentDetectedServer: AlbionServerLocation.Europe,
            startupServer: AlbionServerLocation.Europe,
            searchDelay: TimeSpan.Zero);

        await panel.UpdateSearchTextAsync("ab");
        panel.SearchSuggestions.Should().BeEmpty();
        panel.IsSearchResultOpen.Should().BeFalse();
        source.SearchCallCount.Should().Be(0);

        await panel.UpdateSearchTextAsync("Triky");
        panel.IsSearchResultOpen.Should().BeTrue();
        source.SearchCallCount.Should().Be(1);

        panel.CancelSearch();
        panel.IsSearchResultOpen.Should().BeFalse();
        panel.IsSearchInProgress.Should().BeFalse();
    }

    private sealed class FakePlayerInformationSource : IPlayerInformationSource
    {
        public int SearchCallCount { get; private set; }

        public Task<IReadOnlyList<PlayerInformationSearchEntry>> SearchAsync(
            AlbionServerLocation server,
            string query,
            CancellationToken cancellationToken = default)
        {
            SearchCallCount++;
            IReadOnlyList<PlayerInformationSearchEntry> results =
            [
                new PlayerInformationSearchEntry(
                    Id: "player-313",
                    Name: "Triky313",
                    GuildId: "guild-1",
                    GuildName: "Albion Guild",
                    AllianceId: "ally-1",
                    AllianceName: "ALLY",
                    Avatar: "AVATAR_01",
                    AvatarRing: "RING_02",
                    KillFame: 12_500_000,
                    DeathFame: 2_940_000,
                    FameRatio: 4.25,
                    TotalKills: 321,
                    GvgKills: 12,
                    GvgWon: 5)
            ];
            return Task.FromResult(results);
        }

        public Task<PlayerInformationDetails> GetDetailsAsync(
            AlbionServerLocation server,
            string playerId,
            CancellationToken cancellationToken = default)
        {
            var stats = new PlayerInformationLifetimeStatistics(
                Pve: new PlayerInformationRegionStatistics(85_000_000, 15_000_000, 65_000_000, 5_000_000),
                Gathering: new PlayerInformationGatheringStatistics(
                    Fiber: new PlayerInformationRegionStatistics(4_000_000, 1_000_000, 3_000_000),
                    Hide: new PlayerInformationRegionStatistics(2_000_000, 500_000, 1_500_000),
                    Ore: new PlayerInformationRegionStatistics(3_000_000, 1_000_000, 2_000_000),
                    Rock: new PlayerInformationRegionStatistics(1_000_000, 250_000, 750_000),
                    Wood: new PlayerInformationRegionStatistics(5_000_000, 2_000_000, 3_000_000),
                    All: new PlayerInformationRegionStatistics(15_000_000, 4_750_000, 10_250_000)),
                Crafting: new PlayerInformationRegionStatistics(6_000_000, 4_000_000, 2_000_000),
                CrystalLeague: 250_000,
                Timestamp: new DateTimeOffset(2026, 11, 26, 14, 55, 0, TimeSpan.Zero));

            return Task.FromResult(new PlayerInformationDetails(
                Id: playerId,
                Name: "Triky313",
                GuildId: "guild-1",
                GuildName: "Albion Guild",
                AllianceId: "ally-1",
                AllianceName: "ALLY",
                AllianceTag: "AL",
                Avatar: "AVATAR_01",
                AvatarRing: "RING_02",
                KillFame: 12_500_000,
                DeathFame: 2_940_000,
                FameRatio: 4.25,
                LifetimeStatistics: stats));
        }
    }

    private static string[] CreateIsolatedFixtureArgs(
        string directory,
        string selectedTab)
    {
        return
        [
            "--dashboard-fixture", "empty",
            "--culture", "en-US",
            "--selected-tab", selectedTab,
            "--settings", Path.Combine(directory, "settings.json"),
            "--dashboard-statistics",
            Path.Combine(directory, "dashboard-statistics.json"),
            "--gathering-history",
            Path.Combine(directory, "gathering.json"),
            "--estimated-market-values",
            Path.Combine(directory, "EstimatedMarketValues.json"),
            "--chest-history",
            Path.Combine(directory, "chest-history.json"),
            "--player-kill-death-cache",
            Path.Combine(directory, "player-kill-death.json"),
            "--guild-history",
            Path.Combine(directory, "Guild.json"),
            "--map-history",
            Path.Combine(directory, "Maphistory.json"),
            "--storage-history",
            Path.Combine(directory, "Vaults.json")
        ];
    }

    private static string CreateTemporaryDirectory()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            $"sat-playerinfo-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        return directory;
    }
}
