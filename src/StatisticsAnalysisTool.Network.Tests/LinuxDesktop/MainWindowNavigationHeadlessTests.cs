using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.LinuxDesktop;
using StatisticsAnalysisTool.LinuxDesktop.Services;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;
using StatisticsAnalysisTool.LinuxIpc;

namespace StatisticsAnalysisTool.Network.Tests.LinuxDesktop;

[TestFixture]
public sealed class MainWindowNavigationHeadlessTests
{
    [TestCase(null, false, null, 0)]
    [TestCase(null, false, "dashboard", 0)]
    [TestCase(null, false, "item-search", 1)]
    [TestCase(null, true, null, 1)]
    [TestCase(null, false, "logging", 2)]
    [TestCase(null, false, "dungeons", 3)]
    [TestCase(null, false, "damage-meter", 4)]
    [TestCase(null, false, "trade-monitoring", 5)]
    [TestCase(null, false, "gathering", 6)]
    [TestCase(null, false, "crafting", 7)]
    [TestCase(null, false, "party", 8)]
    [TestCase(null, false, "guild", 9)]
    [TestCase(null, false, "storage-history", 10)]
    [TestCase(null, false, "map-history", 11)]
    [TestCase(null, false, "player-information", 12)]
    [TestCase(null, false, "donations", 13)]
    [TestCase(null, false, "thanks", 14)]
    [TestCase(null, false, "settings", 15)]
    [TestCase("managed", false, null, 15)]
    [TestCase(null, false, "open-world", 0)]
    public void ResolveInitialTabIndex_MatchesCurrent16TabLayout(
        string? settingsFixture,
        bool hasItemPresentationFixture,
        string? selectedTab,
        int expectedIndex)
    {
        MainWindowViewModel.ResolveInitialTabIndex(
                settingsFixture,
                hasItemPresentationFixture,
                selectedTab)
            .Should()
            .Be(expectedIndex);
    }

    [AvaloniaTest]
    public void MainWindow_ExposesExact16WindowsTabsInV10OrderWithoutOpenWorld()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var viewModel = new MainWindowViewModel(
                CreateIsolatedFixtureArgs(directory, "dashboard"));
            var window = new MainWindow { DataContext = viewModel };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            try
            {
                var tabControl = window.GetVisualDescendants()
                    .OfType<TabControl>()
                    .First(x => x.Classes.Contains("MainTabs"));
                var tabItems = tabControl.Items
                    .OfType<TabItem>()
                    .ToList();

                tabItems.Should().HaveCount(16);
                var t = viewModel.Translations;
                tabItems.Select(x => x.Header?.ToString()).Should().Equal(
                    t.Dashboard,
                    t.ItemSearch,
                    t.Logging,
                    t.Dungeons,
                    t.DamageMeter,
                    t.TradeMonitoring,
                    t.Gathering,
                    t.Crafting,
                    t.Party,
                    t.Guild,
                    t.StorageHistory,
                    t.MapHistory,
                    t.PlayerInformation,
                    t.Donations,
                    t.Thanks,
                    t.Settings);

                viewModel.Navigation.Should().NotContainKey("OpenWorld");
                viewModel.Navigation.Should().HaveCount(16);
                viewModel.SettingsPanel.NavigationOptions
                    .Select(x => x.Tab)
                    .Should()
                    .Equal(
                        FirstStartGuideNavigationTab.Dashboard,
                        FirstStartGuideNavigationTab.ItemSearch,
                        FirstStartGuideNavigationTab.Logging,
                        FirstStartGuideNavigationTab.Guild,
                        FirstStartGuideNavigationTab.Dungeons,
                        FirstStartGuideNavigationTab.DamageMeter,
                        FirstStartGuideNavigationTab.TradeMonitoring,
                        FirstStartGuideNavigationTab.Gathering,
                        FirstStartGuideNavigationTab.Crafting,
                        FirstStartGuideNavigationTab.Party,
                        FirstStartGuideNavigationTab.StorageHistory,
                        FirstStartGuideNavigationTab.MapHistory,
                        FirstStartGuideNavigationTab.PlayerInformation);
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
    [TestCase("gathering", 6)]
    [TestCase("settings", 15)]
    public void MainWindow_SelectedTabOption_SelectsExactShiftedV10Tab(
        string selectedTab,
        int expectedIndex)
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var viewModel = new MainWindowViewModel(
                CreateIsolatedFixtureArgs(directory, selectedTab));
            var window = new MainWindow { DataContext = viewModel };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            try
            {
                var tabControl = window.GetVisualDescendants()
                    .OfType<TabControl>()
                    .First(x => x.Classes.Contains("MainTabs"));

                viewModel.InitialTabIndex.Should().Be(expectedIndex);
                tabControl.SelectedIndex.Should().Be(expectedIndex);
                var selectedItem = (TabItem)tabControl.Items[expectedIndex]!;
                var expectedHeader = selectedTab == "gathering"
                    ? viewModel.Translations.Gathering
                    : viewModel.Translations.Settings;
                selectedItem.Header?.ToString().Should().Be(expectedHeader);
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
    public void MainWindow_TopBarStatsDropDown_TogglesOverlayAndTooltipStaysScopedToStatusPanel()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var viewModel = new MainWindowViewModel(
                CreateIsolatedFixtureArgs(directory, "dashboard"));
            var window = new MainWindow { DataContext = viewModel };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            try
            {
                var topBar = window.GetVisualDescendants()
                    .OfType<Border>()
                    .First(x => x.Classes.Contains("TopBar"));
                ToolTip.GetTip(topBar).Should().BeNull();

                var statusPanel = window.FindControl<StackPanel>("TopBarStatusPanel");
                statusPanel.Should().NotBeNull();
                ToolTip.GetTip(statusPanel!).Should().NotBeNull();

                var overlay = window.FindControl<Border>("StatsDropDownOverlay");
                overlay.Should().NotBeNull();
                overlay!.IsVisible.Should().BeFalse();
                viewModel.StatsDropDownChevronGlyph.Should().Be("\uF103");

                viewModel.ToggleStatsDropDownCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                overlay.IsVisible.Should().BeTrue();
                viewModel.StatsDropDownChevronGlyph.Should().Be("\uF102");

                viewModel.ToggleStatsDropDownCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                overlay.IsVisible.Should().BeFalse();
                viewModel.StatsDropDownChevronGlyph.Should().Be("\uF103");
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
    public async Task FirstStartGuideViewModel_Exposes13WpfNavigationOptionsAndIgnoresLegacyOpenWorldKey()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            await File.WriteAllTextAsync(
                settingsPath,
                """
                {
                  "CurrentCultureIetfLanguageTag": "en-US",
                  "IsOpenWorldNaviTabActive": false,
                  "IsGatheringNaviTabActive": false
                }
                """);

            var viewModel = new FirstStartGuideViewModel(
                settingsPath,
                fixtureStep: "navigation",
                cultureOverride: "en-US",
                itemCatalogService: new LinuxItemCatalogService(),
                ensureCaptureServiceAsync: _ => Task.FromResult(
                    new CaptureServiceActivationResult(
                        CaptureServiceActivationStatus.Running,
                        "Running")));

            viewModel.NavigationOptions.Select(x => x.Tab).Should().Equal(
                FirstStartGuideNavigationTab.Dashboard,
                FirstStartGuideNavigationTab.ItemSearch,
                FirstStartGuideNavigationTab.Logging,
                FirstStartGuideNavigationTab.Guild,
                FirstStartGuideNavigationTab.Dungeons,
                FirstStartGuideNavigationTab.DamageMeter,
                FirstStartGuideNavigationTab.TradeMonitoring,
                FirstStartGuideNavigationTab.Gathering,
                FirstStartGuideNavigationTab.Crafting,
                FirstStartGuideNavigationTab.Party,
                FirstStartGuideNavigationTab.StorageHistory,
                FirstStartGuideNavigationTab.MapHistory,
                FirstStartGuideNavigationTab.PlayerInformation);

            viewModel.NavigationOptions
                .Single(x => x.Tab == FirstStartGuideNavigationTab.Gathering)
                .IsSelected
                .Should()
                .BeFalse();
            viewModel.NavigationOptions
                .Single(x => x.Tab == FirstStartGuideNavigationTab.Crafting)
                .IsSelected = false;

            (await viewModel.NextAsync()).Should().BeTrue();

            var reloaded = new DashboardSettingsStore(settingsPath).Load();
            reloaded.IsGatheringNaviTabActive.Should().BeFalse();
            reloaded.IsCraftingNaviTabActive.Should().BeFalse();
            reloaded.IsDashboardNaviTabActive.Should().BeTrue();
            (await File.ReadAllTextAsync(settingsPath)).Should()
                .NotContain("IsOpenWorldNaviTabActive");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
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
            Path.Combine(directory, "player-kill-death.json")
        ];
    }

    private static string CreateTemporaryDirectory()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            $"sat-shell-nav-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        return directory;
    }
}
