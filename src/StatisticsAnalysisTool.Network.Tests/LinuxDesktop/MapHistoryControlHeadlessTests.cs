using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Dungeons;
using StatisticsAnalysisTool.ApplicationCore.MapHistory;
using StatisticsAnalysisTool.LinuxDesktop;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.LinuxDesktop;

[TestFixture]
public sealed class MapHistoryControlHeadlessTests
{
    [AvaloniaTest]
    public void MapHistoryTab_RendersExactHeaderColumnsAndDisabledCopyButtonInitially()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var viewModel = new MainWindowViewModel(
                CreateIsolatedFixtureArgs(directory, "map-history"));
            var window = new MainWindow { DataContext = viewModel };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            try
            {
                var tabControl = window.GetVisualDescendants()
                    .OfType<TabControl>()
                    .First(x => x.Classes.Contains("MainTabs"));
                tabControl.SelectedIndex.Should().Be(11);

                var mapHistoryControl = window.GetVisualDescendants()
                    .OfType<MapHistoryControl>()
                    .Single();

                var copyButton = mapHistoryControl.FindControl<Button>("BtnCopySelectedMapHistoryToClipboard");
                var deleteAllButton = mapHistoryControl.FindControl<Button>("BtnDeleteAllMapHistoryEntries");
                copyButton.Should().NotBeNull();
                deleteAllButton.Should().NotBeNull();
                copyButton!.IsEnabled.Should().BeFalse();

                var headerTexts = mapHistoryControl.GetVisualDescendants()
                    .OfType<TextBlock>()
                    .Select(x => x.Text)
                    .Where(x => !string.IsNullOrWhiteSpace(x))
                    .ToList();

                headerTexts.Should().Contain(viewModel.Translations.Time);
                headerTexts.Should().Contain(viewModel.Translations.Tier);
                headerTexts.Should().Contain(viewModel.Translations.Zone);
                headerTexts.Should().Contain(viewModel.Translations.Name);
                headerTexts.Should().Contain(viewModel.Translations.Type);
                headerTexts.Should().Contain(viewModel.Translations.Note);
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
    public void MapHistoryTab_SelectionNotesAndClipboardFormatChronologicalRoute()
    {
        var translations = DashboardTranslations.Load("en-US");
        var worldLookup = CreateTestWorldLookup();
        var panel = new MapHistoryPanelViewModel(
            translations,
            resolveWorld: worldLookup,
            isTrackingAllowed: () => true);

        var t1 = new DateTime(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc);
        var t2 = new DateTime(2026, 11, 26, 10, 10, 0, DateTimeKind.Utc);
        var t3 = new DateTime(2026, 11, 26, 10, 20, 0, DateTimeKind.Utc);

        panel.Service.SetJoinClusterInformation(
            "3005",
            null,
            null,
            CurrentDungeonMapType.Unknown,
            isTrackingAllowed: true,
            resolveWorld: worldLookup,
            localization: panel.Localization,
            observedUtc: t1);
        panel.Service.SetJoinClusterInformation(
            "2004",
            null,
            null,
            CurrentDungeonMapType.Unknown,
            isTrackingAllowed: true,
            resolveWorld: worldLookup,
            localization: panel.Localization,
            observedUtc: t2);
        var dungeonGuid = Guid.NewGuid();
        panel.Service.SetJoinClusterInformation(
            $"@RANDOMDUNGEON@{dungeonGuid}",
            "2004",
            dungeonGuid,
            CurrentDungeonMapType.RandomDungeon,
            isTrackingAllowed: true,
            resolveWorld: worldLookup,
            localization: panel.Localization,
            observedUtc: t3);
        panel.Service.UpdateCurrentRandomDungeonInformation(CurrentDungeonTier.T7, 3);
        panel.Refresh();

        panel.Entries.Should().HaveCount(3);
        panel.CanCopySelected.Should().BeFalse();

        // Entries are newest-first: [0]=RandomDungeon, [1]=Red Zone (2004), [2]=SafeArea (3005)
        var dungeonRow = panel.Entries[0];
        dungeonRow.HasRandomDungeonLevelIcon.Should().BeTrue();
        dungeonRow.RandomDungeonTierLevelToolTip.Should().Be("T7.3");
        dungeonRow.RandomDungeonLevelIcon.Should().NotBeNull();

        var redRow = panel.Entries[1];
        redRow.TierRomanString.Should().Be("VII");
        redRow.ClusterMode.Should().Be(CurrentClusterMode.Red);
        redRow.ClusterModeIcon.Should().NotBeNull();

        var safeRow = panel.Entries[2];
        safeRow.ClusterMode.Should().Be(CurrentClusterMode.SafeArea);
        safeRow.SelectionBorderThickness.Should().Be(new Thickness(0));

        // Select newest and oldest, attach notes, verify chronological order in clipboard string
        dungeonRow.MapHistoryNote = "epic chest";
        safeRow.MapHistoryNote = "start";
        dungeonRow.ToggleSelection();
        safeRow.ToggleSelection();

        safeRow.SelectionBorderThickness.Should().Be(new Thickness(1));
        panel.CanCopySelected.Should().BeTrue();
        panel.FormatSelectedForClipboard()
            .Should().Be("Martlock [start] -> Redvale (T7.3 Dungeon) [epic chest]");
    }

    [AvaloniaTest]
    public void MapHistoryTab_IpcCaptureReplay_PopulatesEntriesAndIsIdempotent()
    {
        var translations = DashboardTranslations.Load("en-US");
        var worldLookup = CreateTestWorldLookup();
        var panel = new MapHistoryPanelViewModel(
            translations,
            resolveWorld: worldLookup,
            isTrackingAllowed: () => true);

        var captureStart = new DateTimeOffset(2026, 11, 26, 12, 0, 0, TimeSpan.Zero);
        var t1 = new DateTimeOffset(2026, 11, 26, 12, 1, 0, TimeSpan.Zero);
        var t2 = new DateTimeOffset(2026, 11, 26, 12, 5, 0, TimeSpan.Zero);

        var snapshot = new TrackingPacketSnapshot(
            t2,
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
            LatestSessionEventSequence = 2,
            SessionEvents =
            [
                new TrackingSessionEvent(
                    1,
                    t1,
                    TrackingSessionEventKind.MapChanged)
                {
                    Zone = new TrackingZoneIdentity("3005", string.Empty)
                    {
                        WorldMapDataType = "SAFEAREA"
                    }
                },
                new TrackingSessionEvent(
                    2,
                    t2,
                    TrackingSessionEventKind.MapChanged)
                {
                    Zone = new TrackingZoneIdentity("4002", string.Empty)
                    {
                        WorldMapDataType = "BLACK"
                    }
                }
            ]
        };

        var replay1 = panel.ApplyCaptureSnapshot(snapshot);
        replay1.ProcessedMapTransitionCount.Should().Be(2);
        panel.Entries.Should().HaveCount(2);
        panel.Entries[0].ClusterHistoryString2.Should().Be("Sunfang Wasteland");
        panel.Entries[0].TierRomanString.Should().Be("VIII");
        panel.Entries[1].ClusterHistoryString2.Should().Be("Martlock");

        // Replaying the same snapshot must be idempotent
        var replay2 = panel.ApplyCaptureSnapshot(snapshot);
        replay2.ProcessedMapTransitionCount.Should().Be(0);
        panel.Entries.Should().HaveCount(2);
    }

    [AvaloniaTest]
    public async Task MapHistoryTab_ConfirmedDeleteAllClearsAndPersistsAtomically()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var storePath = Path.Combine(directory, "Maphistory.json");
            var translations = DashboardTranslations.Load("en-US");
            var worldLookup = CreateTestWorldLookup();
            var panel = new MapHistoryPanelViewModel(
                translations,
                storeFilePath: storePath,
                resolveWorld: worldLookup,
                isTrackingAllowed: () => true);

            panel.Service.SetJoinClusterInformation(
                "3005",
                null,
                null,
                CurrentDungeonMapType.Unknown,
                isTrackingAllowed: true,
                resolveWorld: worldLookup,
                localization: panel.Localization,
                observedUtc: new DateTime(2026, 11, 26, 13, 0, 0, DateTimeKind.Utc));
            panel.Refresh();
            (await panel.SaveToStoreAsync()).Should().BeTrue();
            File.Exists(storePath).Should().BeTrue();

            // Reload into a fresh panel
            var reloaded = new MapHistoryPanelViewModel(
                translations,
                storeFilePath: storePath,
                resolveWorld: worldLookup);
            await reloaded.LoadFromStoreAsync();
            reloaded.Entries.Should().HaveCount(1);
            reloaded.Entries[0].ClusterHistoryString2.Should().Be("Martlock");

            // Canceled delete keeps entries
            (await reloaded.DeleteAllEntriesAsync((_, _) => Task.FromResult(false)))
                .Should().BeFalse();
            reloaded.Entries.Should().HaveCount(1);

            // Confirmed delete clears and persists empty history
            (await reloaded.DeleteAllEntriesAsync((title, message) =>
            {
                title.Should().Be(translations.DeleteAllMapHistoryEntries);
                message.Should().Be(translations.SureDeleteAllMapHistoryEntries);
                return Task.FromResult(true);
            })).Should().BeTrue();
            reloaded.Entries.Should().BeEmpty();

            var afterDelete = new MapHistoryPanelViewModel(
                translations,
                storeFilePath: storePath,
                resolveWorld: worldLookup);
            await afterDelete.LoadFromStoreAsync();
            afterDelete.Entries.Should().BeEmpty();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [AvaloniaTest]
    public void MapHistoryEntryViewModel_ResolvesAllClusterModeGradientsIconsAndButterflies()
    {
        foreach (var mode in Enum.GetValues<CurrentClusterMode>())
        {
            var brush = MapHistoryEntryViewModel.GetRowBackground(mode);
            brush.Should().BeAssignableTo<ILinearGradientBrush>();

            var iconUri = new Uri(
                $"avares://StatisticsAnalysisTool.LinuxDesktop/Assets/{MapHistoryEntryViewModel.GetClusterModeIconFileName(mode)}");
            Avalonia.Platform.AssetLoader.Exists(iconUri).Should().BeTrue();
        }

        for (var level = 0; level <= 4; level++)
        {
            var fileName = MapHistoryEntryViewModel.GetButterflyIconFileName(level);
            fileName.Should().NotBeNullOrWhiteSpace();
            var uri = new Uri($"avares://StatisticsAnalysisTool.LinuxDesktop/Assets/{fileName}");
            Avalonia.Platform.AssetLoader.Exists(uri).Should().BeTrue();
        }
    }

    private static Func<string, CurrentWorldClusterMetadata?> CreateTestWorldLookup()
    {
        var map = new Dictionary<string, CurrentWorldClusterMetadata>(StringComparer.OrdinalIgnoreCase)
        {
            ["3005"] = new("Martlock", "Martlock", "SAFEAREA", "SAFEAREA_T4_MARTLOCK"),
            ["2004"] = new("Redvale", "Redvale", "OPENPVP_RED", "OPENPVP_T7_REDVALE"),
            ["4002"] = new("Sunfang Wasteland", "Sunfang Wasteland", "OPENPVP_BLACK", "OPENPVP_T8_SUNFANG")
        };

        return index => map.TryGetValue(index, out var value) ? value : null;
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
            Path.Combine(directory, "Maphistory.json")
        ];
    }

    private static string CreateTemporaryDirectory()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            $"sat-maphistory-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        return directory;
    }
}
