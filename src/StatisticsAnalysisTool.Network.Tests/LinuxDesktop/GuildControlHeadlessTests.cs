using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Guild;
using StatisticsAnalysisTool.LinuxDesktop;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.LinuxDesktop;

[TestFixture]
public sealed class GuildControlHeadlessTests
{
    [AvaloniaTest]
    public void GuildTab_RendersManualFormFiltersActionButtonsAndInfoPopupToggle()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var viewModel = new MainWindowViewModel(
                CreateIsolatedFixtureArgs(directory, "guild"));
            var window = new MainWindow { DataContext = viewModel };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            try
            {
                var tabControl = window.GetVisualDescendants()
                    .OfType<TabControl>()
                    .First(x => x.Classes.Contains("MainTabs"));
                tabControl.SelectedIndex.Should().Be(9);

                var guildControl = window.GetVisualDescendants()
                    .OfType<GuildControl>()
                    .Single();

                guildControl.FindControl<TextBox>("ManualCharacterNameBox").Should().NotBeNull();
                guildControl.FindControl<ComboBox>("ManualOperatorComboBox").Should().NotBeNull();
                guildControl.FindControl<TextBox>("ManualQuantityBox").Should().NotBeNull();
                guildControl.FindControl<Button>("AddManualEntryButton").Should().NotBeNull();
                guildControl.FindControl<Button>("ExportCsvButton").Should().NotBeNull();
                guildControl.FindControl<TextBox>("OverviewNameFilter").Should().NotBeNull();
                guildControl.FindControl<TextBox>("DetailsNameFilter").Should().NotBeNull();
                guildControl.FindControl<Button>("ResetOverviewNameFilterButton").Should().NotBeNull();
                guildControl.FindControl<Button>("ResetDetailsNameFilterButton").Should().NotBeNull();
                guildControl.FindControl<Button>("DeleteSelectedEntriesButton").Should().NotBeNull();
                guildControl.FindControl<Button>("SelectDeselectAllButton").Should().NotBeNull();

                var popup = guildControl.FindControl<Grid>("GuildInfoPopup");
                popup.Should().NotBeNull();
                popup!.IsVisible.Should().BeFalse();

                viewModel.GuildPanel.IsInfoPopupVisible = true;
                Dispatcher.UIThread.RunJobs();
                popup.IsVisible.Should().BeTrue();

                viewModel.GuildPanel.IsInfoPopupVisible = false;
                Dispatcher.UIThread.RunJobs();
                popup.IsVisible.Should().BeFalse();

                Avalonia.Platform.AssetLoader.Exists(
                    new Uri("avares://StatisticsAnalysisTool.LinuxDesktop/Assets/siphoned_energy_description01.jpg"))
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
    public void GuildTab_ManualEntryAndDisableToggle_UpdateOverviewTotalsAndDepositColors()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var viewModel = new MainWindowViewModel(
                CreateIsolatedFixtureArgs(directory, "guild"));
            var window = new MainWindow { DataContext = viewModel };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            try
            {
                var panel = viewModel.GuildPanel;
                panel.ManualCharacterName = "Alice";
                panel.ManualQuantityText = "250";
                panel.SelectedOperator = panel.OperatorOptions[0]; // Deposit (+250)
                panel.AddManualEntry(new DateTime(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc))
                    .Should().BeTrue();

                panel.ManualCharacterName = "Bob";
                panel.ManualQuantityText = "100";
                panel.SelectedOperator = panel.OperatorOptions[1]; // Withdraw (-100)
                panel.AddManualEntry(new DateTime(2026, 11, 26, 10, 5, 0, DateTimeKind.Utc))
                    .Should().BeTrue();

                Dispatcher.UIThread.RunJobs();

                panel.HasLastUpdate.Should().BeTrue();
                panel.TotalSiphonedEnergyQuantity.Should().Be(150);
                panel.OverviewEntries.Select(x => (x.CharacterName, x.Quantity))
                    .Should().Equal(("Alice", 250L), ("Bob", -100L));

                // WPF SiphonedEnergyItem semantics: negative (IsDeposit=true) is Accent.Red.3 (#FFFA494C), positive is Accent.Green.3 (#FF35DB6C)
                var bobRow = panel.Entries.Single(x => x.CharacterName == "Bob");
                var aliceRow = panel.Entries.Single(x => x.CharacterName == "Alice");
                ((ISolidColorBrush)bobRow.QuantityForeground).Color.Should().Be(Color.Parse("#FFFA494C"));
                ((ISolidColorBrush)aliceRow.QuantityForeground).Color.Should().Be(Color.Parse("#FF35DB6C"));

                // Disabling Alice excludes her from overview & total and dims row text to Accent.Blue.Transparent.2 (#3378C2EE)
                aliceRow.IsDisabled = true;
                Dispatcher.UIThread.RunJobs();

                ((ISolidColorBrush)aliceRow.AccentForeground).Color.Should().Be(Color.Parse("#3378C2EE"));
                ((ISolidColorBrush)aliceRow.QuantityForeground).Color.Should().Be(Color.Parse("#3378C2EE"));
                panel.OverviewEntries.Select(x => x.CharacterName).Should().Equal("Bob");
                panel.TotalSiphonedEnergyQuantity.Should().Be(-100);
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
    public void GuildTab_OverviewAndDetailsNameFilters_FilterIndependentlyAndResetCleanly()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var viewModel = new MainWindowViewModel(
                CreateIsolatedFixtureArgs(directory, "guild"));
            var panel = viewModel.GuildPanel;
            panel.ManualCharacterName = "DragonKnight";
            panel.ManualQuantityText = "500";
            panel.AddManualEntry(new DateTime(2026, 11, 26, 11, 0, 0, DateTimeKind.Utc));

            panel.ManualCharacterName = "ShadowMage";
            panel.ManualQuantityText = "300";
            panel.AddManualEntry(new DateTime(2026, 11, 26, 11, 1, 0, DateTimeKind.Utc));

            var window = new MainWindow { DataContext = viewModel };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            try
            {
                var guildControl = window.GetVisualDescendants()
                    .OfType<GuildControl>()
                    .Single();

                panel.OverviewNameFilter = "dragon";
                panel.DetailsNameFilter = "shadow";
                Dispatcher.UIThread.RunJobs();

                panel.OverviewEntries.Select(x => x.CharacterName).Should().Equal("DragonKnight");
                panel.Entries.Select(x => x.CharacterName).Should().Equal("ShadowMage");

                guildControl.FindControl<Button>("ResetOverviewNameFilterButton")!
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                guildControl.FindControl<Button>("ResetDetailsNameFilterButton")!
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();

                panel.OverviewNameFilter.Should().BeEmpty();
                panel.DetailsNameFilter.Should().BeEmpty();
                panel.OverviewEntries.Should().HaveCount(2);
                panel.Entries.Should().HaveCount(2);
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
    public void GuildTab_IpcCaptureReplay_PopulatesEntriesDeduplicatesAndExportsCsv()
    {
        var translations = DashboardTranslations.Load("en-US");
        var panel = new GuildPanelViewModel(
            translations,
            resolveGuildName: () => "Iron Vanguard",
            isTrackingActive: () => true);

        var t1 = new DateTime(2026, 11, 26, 12, 0, 0, DateTimeKind.Utc);
        var t2 = new DateTime(2026, 11, 26, 12, 5, 0, DateTimeKind.Utc);
        var captureStart = new DateTimeOffset(2026, 11, 26, 11, 55, 0, TimeSpan.Zero);

        var snapshot = new TrackingPacketSnapshot(
            new DateTimeOffset(t2),
            2,
            2,
            0,
            [],
            [],
            [],
            [],
            [])
        {
            CaptureStartedAt = captureStart,
            LatestGuildLogEventSequence = 2,
            GuildLogEvents =
            [
                new TrackingGuildLogEvent(
                    1,
                    1,
                    new DateTimeOffset(t1),
                    new DateTimeOffset(t1),
                    TrackingGuildLogEventKind.AccountLogsRequest)
                {
                    TabId = CurrentGuildService.SiphonedEnergyTabId
                },
                new TrackingGuildLogEvent(
                    2,
                    2,
                    new DateTimeOffset(t2),
                    new DateTimeOffset(t2),
                    TrackingGuildLogEventKind.AccountLogsResponse)
                {
                    Usernames = ["Vanguard1", "Vanguard2"],
                    QuantitiesInternal = [400 * CurrentSiphonedEnergyEntry.FixPointFactor, -150 * CurrentSiphonedEnergyEntry.FixPointFactor],
                    Timestamps = [t1.Ticks, t2.Ticks]
                }
            ]
        };

        var replay1 = panel.ApplyCaptureSnapshot(snapshot);
        replay1.ProcessedEventCount.Should().Be(2);
        replay1.AddedEntryCount.Should().Be(2);

        // Replaying the same snapshot must be idempotent
        var replay2 = panel.ApplyCaptureSnapshot(snapshot);
        replay2.ProcessedEventCount.Should().Be(0);
        replay2.AddedEntryCount.Should().Be(0);

        panel.Entries.Should().HaveCount(2);
        panel.TotalSiphonedEnergyQuantity.Should().Be(250);

        var csv = panel.ExportAsCsv();
        csv.Should().StartWith(CurrentGuildService.CsvHeader);
        csv.Should().Contain($"{new DateTime(t1.Ticks).ToUniversalTime():yyyy-MM-dd HH:mm:ss};Iron Vanguard;Vanguard1;400");
        csv.Should().Contain($"{new DateTime(t2.Ticks).ToUniversalTime():yyyy-MM-dd HH:mm:ss};Iron Vanguard;Vanguard2;-150");
    }

    [AvaloniaTest]
    public async Task GuildTab_SelectAllAndConfirmedDelete_RemovesSelectedAndPersistsAtomically()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var storePath = Path.Combine(directory, "Guild.json");
            var translations = DashboardTranslations.Load("en-US");
            var panel = new GuildPanelViewModel(
                translations,
                storeFilePath: storePath,
                resolveGuildName: () => "Stormwatch");

            panel.ManualCharacterName = "KeepMe";
            panel.ManualQuantityText = "120";
            panel.AddManualEntry(new DateTime(2026, 11, 26, 14, 0, 0, DateTimeKind.Utc));

            panel.ManualCharacterName = "DeleteMe";
            panel.ManualQuantityText = "80";
            panel.AddManualEntry(new DateTime(2026, 11, 26, 14, 1, 0, DateTimeKind.Utc));

            // Cancel confirmation must keep entries untouched
            panel.ToggleSelectAllEntries();
            panel.Entries.Should().AllSatisfy(x => x.IsSelectedForDeletion.Should().BeTrue());
            var canceledRemoved = await panel.DeleteSelectedEntriesAsync((_, _) => Task.FromResult(false));
            canceledRemoved.Should().Be(0);
            panel.Entries.Should().HaveCount(2);

            // Deselect all, then select only DeleteMe and confirm deletion
            panel.ToggleSelectAllEntries();
            panel.Entries.Single(x => x.CharacterName == "DeleteMe").IsSelectedForDeletion = true;
            var confirmedRemoved = await panel.DeleteSelectedEntriesAsync((title, message) =>
            {
                title.Should().Be(translations.DeleteSelectedEntries);
                message.Should().Be(translations.SureDeleteSelectedEntries);
                return Task.FromResult(true);
            });

            confirmedRemoved.Should().Be(1);
            panel.Entries.Select(x => x.CharacterName).Should().Equal("KeepMe");
            File.Exists(storePath).Should().BeTrue();

            var reloaded = new GuildPanelViewModel(translations, storeFilePath: storePath);
            await reloaded.LoadFromStoreAsync();
            reloaded.Entries.Select(x => x.CharacterName).Should().Equal("KeepMe");
            reloaded.TotalSiphonedEnergyQuantity.Should().Be(120);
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
            Path.Combine(directory, "player-kill-death.json"),
            "--guild-history",
            Path.Combine(directory, "Guild.json")
        ];
    }

    private static string CreateTemporaryDirectory()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            $"sat-guild-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        return directory;
    }
}
