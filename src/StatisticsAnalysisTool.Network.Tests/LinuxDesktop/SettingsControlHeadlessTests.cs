using System.IO.Compression;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Settings;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.LinuxDesktop;
using StatisticsAnalysisTool.LinuxDesktop.Services;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.LinuxDesktop;

[TestFixture]
public sealed class SettingsControlHeadlessTests
{
    [AvaloniaTest]
    public void SettingsTab_RendersAllV10SettingsCardsAndControls()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var viewModel = new MainWindowViewModel(
                CreateIsolatedFixtureArgs(directory, "settings"));
            var window = new MainWindow { DataContext = viewModel };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            try
            {
                var tabControl = window.GetVisualDescendants()
                    .OfType<TabControl>()
                    .First(x => x.Classes.Contains("MainTabs"));
                tabControl.SelectedIndex.Should().Be(15);

                var settingsControl = window.GetVisualDescendants()
                    .OfType<SettingsControl>()
                    .Single();

                settingsControl.FindControl<Button>("CheckForUpdateButton").Should().NotBeNull();
                settingsControl.FindControl<ComboBox>("LanguageComboBox").Should().NotBeNull();
                settingsControl.FindControl<ComboBox>("NavigationVisibilityComboBox").Should().NotBeNull();
                settingsControl.FindControl<ComboBox>("NotificationsComboBox").Should().NotBeNull();
                settingsControl.FindControl<TextBox>("ProxyUrlTextBox").Should().NotBeNull();
                settingsControl.FindControl<CheckBox>("SuggestPreReleaseCheckBox").Should().NotBeNull();
                settingsControl.FindControl<TextBox>("MainGameFolderTextBox").Should().NotBeNull();
                settingsControl.FindControl<Button>("PrepareGameDataButton").Should().NotBeNull();
                settingsControl.FindControl<CheckBox>("StartWithWindowsCheckBox").Should().NotBeNull();
                settingsControl.FindControl<ComboBox>("StartupServerComboBox").Should().NotBeNull();
                settingsControl.FindControl<ComboBox>("ServerTypeComboBox").Should().NotBeNull();
                settingsControl.FindControl<TextBox>("AlbionDataWestUrlTextBox").Should().NotBeNull();
                settingsControl.FindControl<ComboBox>("CaptureModeComboBox").Should().NotBeNull();
                settingsControl.FindControl<TextBox>("PacketFilterTextBox")!.Text.Should().Be(CurrentSettingsObject.DefaultPacketFilter);
                settingsControl.FindControl<TextBox>("MainTrackingCharacterNameTextBox").Should().NotBeNull();
                settingsControl.FindControl<ComboBox>("AlertSoundComboBox").Should().NotBeNull();
                settingsControl.FindControl<ComboBox>("DeathAlertSoundComboBox").Should().NotBeNull();
                settingsControl.FindControl<TextBox>("DebugConsoleFilterTextBox").Should().NotBeNull();
                settingsControl.FindControl<ComboBox>("BackupIntervalComboBox").Should().NotBeNull();
                settingsControl.FindControl<ComboBox>("MaximumBackupsComboBox").Should().NotBeNull();
                settingsControl.FindControl<TextBox>("BackupStorageDirectoryTextBox").Should().NotBeNull();
                settingsControl.FindControl<Button>("BackupNowButton").Should().NotBeNull();
                settingsControl.FindControl<Button>("SaveSettingsButton").Should().NotBeNull();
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
    public void SettingsPanel_RoundTripsAllV10FieldsResetsPreviewsSoundAndCreatesPrunedZipBackups()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var settingsPath = Path.Combine(directory, "settings.json");
            var dataDir = Path.Combine(directory, "data");
            var defaultBackupDir = Path.Combine(directory, "default-backups");
            var customBackupDir = Path.Combine(directory, "custom-backups");
            Directory.CreateDirectory(dataDir);
            File.WriteAllText(Path.Combine(dataDir, "sample.json"), "{\"ok\":true}");

            var playedSounds = new List<string>();
            var translations = DashboardTranslations.Load("en-US");
            var baseline = new DashboardSettings();
            var vm = new LinuxSettingsViewModel(
                translations,
                baseline,
                defaultBackupDirectory: defaultBackupDir,
                soundPlayer: path =>
                {
                    playedSounds.Add(path);
                    return AlertSoundPlaybackStatus.Played;
                });

            vm.ProxyUrlWithPort = "http://127.0.0.1:8888";
            vm.IsSuggestPreReleaseUpdatesActive = true;
            vm.AnotherAppToStartPath = "/usr/bin/obs";
            vm.NotificationOptions[0].IsChecked = true;
            vm.NotificationOptions[1].IsChecked = true;
            vm.IsStartWithWindowsActive = true;
            vm.IsStartInSystemTrayActive = true;
            vm.IsMinimizeToSystemTrayActive = true;
            vm.IsOpenWithGameActive = true;
            vm.IsHideWithGameActive = true;
            vm.IsStartTrackingWithGameActive = true;
            vm.IsStopTrackingWithGameActive = true;
            vm.SelectedServerType = vm.ServerTypeOptions.Single(x => x.ServerType == CurrentServerType.Staging);
            vm.AlbionDataProjectBaseUrlWest = "https://west.custom.test/api/v2/";
            vm.AlbionDataProjectBaseUrlEast = "https://east.custom.test/api/v2/";
            vm.AlbionDataProjectBaseUrlEurope = "https://europe.custom.test/api/v2/";
            vm.PacketFilter = "udp and port 5056";
            vm.MainTrackingCharacterName = "ScoutMain";
            vm.PlayerSelectionWithSameNameInDbText = "3";
            vm.AlertSoundVolumePercentage = 72;
            vm.DeathAlertSoundVolumePercentage = 85;
            vm.DebugConsoleFilter = "EVENT:123";
            vm.IsOpenDebugConsoleWhenStartingTheToolChecked = true;
            vm.SelectedBackupInterval = vm.BackupIntervalOptions.Single(x => x.Value == 7);
            vm.SelectedMaximumNumberOfBackups = vm.MaximumNumberOfBackupsOptions.Single(x => x.Value == 2);
            vm.BackupStorageDirectoryPath = customBackupDir;

            // Test sound preview with a playable sound if present, or synthetic option
            var syntheticSound = new SettingsSoundOption("alert1.wav", "alert1", Path.Combine(directory, "alert1.wav"));
            vm.PreviewSound(syntheticSound).Should().Be(AlertSoundPlaybackStatus.Played);
            playedSounds.Should().ContainSingle();

            // Test real backup creation + max-backup pruning (keep 2 of 3)
            vm.CreateBackupNow(dataDir, out var zip1).Should().BeTrue();
            File.SetLastWriteTimeUtc(zip1!, new DateTime(2026, 11, 26, 10, 0, 0, DateTimeKind.Utc));
            vm.CreateBackupNow(dataDir, out var zip2).Should().BeTrue();
            File.SetLastWriteTimeUtc(zip2!, new DateTime(2026, 11, 26, 11, 0, 0, DateTimeKind.Utc));
            vm.CreateBackupNow(dataDir, out var zip3).Should().BeTrue();
            File.SetLastWriteTimeUtc(zip3!, new DateTime(2026, 11, 26, 12, 0, 0, DateTimeKind.Utc));

            Directory.GetFiles(customBackupDir, "sat-backup-*.zip").Should().HaveCount(2);
            using (var archive = ZipFile.OpenRead(zip3!))
            {
                archive.Entries.Select(e => e.FullName).Should().Contain("sample.json");
            }

            // Build & persist via atomic DashboardSettingsStore
            var built = vm.BuildSettings(baseline);
            var store = new DashboardSettingsStore(settingsPath);
            store.Save(built).Should().BeTrue();
            var loaded = store.Load();

            loaded.ProxyUrlWithPort.Should().Be("http://127.0.0.1:8888");
            loaded.IsSuggestPreReleaseUpdatesActive.Should().BeTrue();
            loaded.AnotherAppToStartPath.Should().Be("/usr/bin/obs");
            loaded.IsNotificationFilterTradeActive.Should().BeTrue();
            loaded.IsNotificationTrackingStatusActive.Should().BeTrue();
            loaded.IsStartWithWindowsActive.Should().BeTrue();
            loaded.IsStartInSystemTrayActive.Should().BeTrue();
            loaded.IsMinimizeToSystemTrayActive.Should().BeTrue();
            loaded.IsOpenWithGameActive.Should().BeTrue();
            loaded.IsHideWithGameActive.Should().BeTrue();
            loaded.IsStartTrackingWithGameActive.Should().BeTrue();
            loaded.IsStopTrackingWithGameActive.Should().BeTrue();
            loaded.ServerType.Should().Be(CurrentServerType.Staging);
            loaded.AlbionDataProjectBaseUrlWest.Should().Be("https://west.custom.test/api/v2/");
            loaded.AlbionDataProjectBaseUrlEast.Should().Be("https://east.custom.test/api/v2/");
            loaded.AlbionDataProjectBaseUrlEurope.Should().Be("https://europe.custom.test/api/v2/");
            loaded.PacketFilter.Should().Be("udp and port 5056");
            loaded.MainTrackingCharacterName.Should().Be("ScoutMain");
            loaded.ExactMatchPlayerNamesLineNumber.Should().Be(3);
            loaded.AlertSoundVolumePercentage.Should().Be(72);
            loaded.DeathAlertSoundVolumePercentage.Should().Be(85);
            loaded.DebugConsoleFilter.Should().Be("EVENT:123");
            loaded.IsOpenDebugConsoleWhenStartingTheToolChecked.Should().BeTrue();
            loaded.BackupIntervalByDays.Should().Be(7);
            loaded.MaximumNumberOfBackups.Should().Be(2);
            loaded.BackupStorageDirectoryPath.Should().Be(customBackupDir);

            // Reset helpers restore exact WPF defaults
            vm.ResetPacketFilter();
            vm.PacketFilter.Should().Be(CurrentSettingsObject.DefaultPacketFilter);
            vm.ResetPlayerSelectionLineNumber();
            vm.PlayerSelectionWithSameNameInDbText.Should().Be("0");
            vm.ResetBackupStorageDirectory();
            vm.BackupStorageDirectoryPath.Should().Be(defaultBackupDir);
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
            "--dashboard-statistics", Path.Combine(directory, "dashboard-statistics.json"),
            "--gathering-history", Path.Combine(directory, "gathering.json"),
            "--estimated-market-values", Path.Combine(directory, "EstimatedMarketValues.json"),
            "--chest-history", Path.Combine(directory, "chest-history.json"),
            "--player-kill-death-cache", Path.Combine(directory, "player-kill-death.json"),
            "--guild-history", Path.Combine(directory, "Guild.json"),
            "--map-history", Path.Combine(directory, "Maphistory.json"),
            "--storage-history", Path.Combine(directory, "Vaults.json"),
            "--crafting-store", Path.Combine(directory, "Craftings.json"),
            "--black-market-history", Path.Combine(directory, "BlackMarketHistory.json")
        ];
    }

    private static string CreateTemporaryDirectory()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            $"sat-settings-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        return directory;
    }
}
