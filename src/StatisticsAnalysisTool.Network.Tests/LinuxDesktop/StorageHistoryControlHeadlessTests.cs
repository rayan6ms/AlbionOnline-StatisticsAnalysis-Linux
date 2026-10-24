using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Dungeons;
using StatisticsAnalysisTool.ApplicationCore.StorageHistory;
using StatisticsAnalysisTool.LinuxDesktop;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.LinuxDesktop;

[TestFixture]
public sealed class StorageHistoryControlHeadlessTests
{
    [AvaloniaTest]
    public void StorageHistoryTab_RendersVaultSelectorsStatsOverlayToggleAndSearchPane()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var viewModel = new MainWindowViewModel(
                CreateIsolatedFixtureArgs(directory, "storage-history"));
            var window = new MainWindow { DataContext = viewModel };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            try
            {
                var tabControl = window.GetVisualDescendants()
                    .OfType<TabControl>()
                    .First(x => x.Classes.Contains("MainTabs"));
                tabControl.SelectedIndex.Should().Be(10);

                var storageControl = window.GetVisualDescendants()
                    .OfType<StorageHistoryControl>()
                    .Single();

                storageControl.FindControl<ComboBox>("VaultSelectorComboBox").Should().NotBeNull();
                storageControl.FindControl<ComboBox>("VaultContainerComboBox").Should().NotBeNull();
                storageControl.FindControl<Button>("DeleteCurrentStorageButton")!.IsEnabled
                    .Should().BeFalse();
                storageControl.FindControl<CheckBox>("ShowAveragePricesCheckBox").Should().NotBeNull();
                storageControl.FindControl<TextBox>("StorageSearchTextBox").Should().NotBeNull();
                storageControl.FindControl<StackPanel>("LastUpdatePanel")!.IsVisible
                    .Should().BeFalse();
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
    public void StorageHistoryTab_IpcReplayPopulatesVaultsMetricsOverlaysAndTwoCharSearch()
    {
        var translations = DashboardTranslations.Load("en-US");
        var metadata = new Dictionary<int, CurrentVaultItemMetadata>
        {
            [101] = new("Adept's Broadsword", 4, 2, 1_000, 100, 3.5, 25_000),
            [202] = new("Expert's Bag", 5, 0, 2_000, 100, 2.0, 12_000)
        };

        var panel = new StorageHistoryPanelViewModel(
            translations,
            resolveZone: _ => new CurrentStorageZoneMetadata("Martlock", "3005", CurrentDungeonMapType.Unknown),
            resolveItemMetadata: id => metadata.TryGetValue(id, out var m) ? m : null,
            resolveMainLocation: _ => "Martlock",
            isTrackingAllowed: () => true);

        var captureStart = new DateTimeOffset(2026, 11, 26, 14, 0, 0, TimeSpan.Zero);
        var t1 = new DateTimeOffset(2026, 11, 26, 14, 1, 0, TimeSpan.Zero);
        var t2 = new DateTimeOffset(2026, 11, 26, 14, 2, 0, TimeSpan.Zero);
        var container1 = Guid.NewGuid();
        var container2 = Guid.NewGuid();

        var snapshot = new TrackingPacketSnapshot(t2, 5, 5, 0, [], [], [], [], [])
        {
            CaptureStartedAt = captureStart,
            LatestStorageVaultEventSequence = 5,
            StorageVaultEvents =
            [
                new TrackingStorageVaultEvent(1, 1, t1, t1, TrackingStorageVaultEventKind.BankVaultInfo)
                {
                    LocationGuidString = "0@0@0@3005",
                    VaultGuidList = [container1, container2],
                    VaultNames = ["Gear Tab", "Loot Tab"],
                    IconTags = ["", ""],
                    VaultColors = [0, 0],
                    Zone = new TrackingZoneIdentity("3005", string.Empty)
                },
                new TrackingStorageVaultEvent(2, 2, t1, t1, TrackingStorageVaultEventKind.ItemDiscovered)
                {
                    ObjectId = 1001,
                    ItemIndex = 101,
                    Quantity = 2,
                    CurrentDurabilityInternal = 80
                },
                new TrackingStorageVaultEvent(3, 3, t1, t1, TrackingStorageVaultEventKind.ItemDiscovered)
                {
                    ObjectId = 1002,
                    ItemIndex = 202,
                    Quantity = 5,
                    CurrentDurabilityInternal = 100
                },
                new TrackingStorageVaultEvent(4, 4, t2, t2, TrackingStorageVaultEventKind.AttachItemContainer)
                {
                    ContainerGuid = container1,
                    SlotItemIds = [1001, 0]
                },
                new TrackingStorageVaultEvent(5, 5, t2, t2, TrackingStorageVaultEventKind.AttachItemContainer)
                {
                    ContainerGuid = container2,
                    SlotItemIds = [1002]
                }
            ]
        };

        var replay1 = panel.ApplyCaptureSnapshot(snapshot);
        replay1.ProcessedEventCount.Should().Be(5);
        // Replaying the same snapshot is idempotent
        panel.ApplyCaptureSnapshot(snapshot).ProcessedEventCount.Should().Be(0);

        panel.Vaults.Should().HaveCount(1);
        panel.Vaults[0].LocationDisplayString.Should().Be("Martlock");
        panel.Containers.Select(x => x.Name).Should().Equal("Gear Tab", "Loot Tab");
        panel.SelectedContainer!.Name.Should().Be("Gear Tab");
        panel.HasLastUpdate.Should().BeTrue();

        // Metrics: Gear Tab = 2 * 25,000 = 50,000; Loot Tab = 5 * 12,000 = 60,000; Total Bank = 110,000
        panel.TotalContainerValue.Should().Be(50_000);
        panel.TotalVaultValue.Should().Be(110_000);
        panel.TotalWeight.Should().Be(7.0);
        panel.CurrentRepairCosts.Should().BeGreaterThan(0);

        // Average price overlay toggles cleanly
        panel.ContainerItems.Should().HaveCount(2);
        panel.ContainerItems[0].ShowAveragePriceOverlay.Should().BeFalse();
        panel.ContainerItems[1].ShowQuantity.Should().BeFalse();

        panel.IsAveragePricesDisplayedOnItem = true;
        panel.ContainerItems[0].ShowAveragePriceOverlay.Should().BeTrue();
        panel.ContainerItems[1].ShowAveragePriceOverlay.Should().BeFalse();

        // Search results: < 2 chars returns all, >= 2 chars filters by name, tier.level, or location
        panel.SearchResults.Should().HaveCount(2);
        panel.SearchText = "b";
        panel.SearchResults.Should().HaveCount(2);
        panel.SearchText = "t4.2";
        panel.SearchResults.Select(x => x.ItemLocalizedName).Should().Equal("Adept's Broadsword");
        panel.SearchText = "bag";
        panel.SearchResults.Select(x => x.ItemLocalizedName).Should().Equal("Expert's Bag");
    }

    [AvaloniaTest]
    public async Task StorageHistoryTab_ConfirmedDeleteVaultPersistsAtomically()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var storePath = Path.Combine(directory, "Vaults.json");
            var translations = DashboardTranslations.Load("en-US");
            var panel = new StorageHistoryPanelViewModel(
                translations,
                resolveZone: _ => new CurrentStorageZoneMetadata("Lymhurst", "1002", CurrentDungeonMapType.Unknown),
                storeFilePath: storePath);

            var containerGuid = Guid.NewGuid();
            panel.Service.LoadFromDtos(
            [
                new CurrentVaultDto
                {
                    Location = "Lymhurst",
                    MainLocationIndex = "1002",
                    MapType = CurrentDungeonMapType.Unknown,
                    VaultContainer =
                    [
                        new CurrentVaultContainerDto
                        {
                            Guid = containerGuid,
                            Name = "Main Chest",
                            LastUpdate = new DateTime(2026, 11, 26, 15, 0, 0, DateTimeKind.Utc),
                            Items = [new CurrentContainerItemDto { ItemIndex = 101, Quantity = 3 }]
                        }
                    ]
                }
            ]);
            panel.Refresh();
            (await panel.SaveToStoreAsync()).Should().BeTrue();
            File.Exists(storePath).Should().BeTrue();

            var reloaded = new StorageHistoryPanelViewModel(
                translations,
                resolveZone: _ => null,
                storeFilePath: storePath);
            await reloaded.LoadFromStoreAsync();
            reloaded.Vaults.Should().HaveCount(1);
            reloaded.HasSelectedVault.Should().BeTrue();

            // Cancel preserves vault
            (await reloaded.DeleteSelectedVaultAsync((_, _) => Task.FromResult(false)))
                .Should().BeFalse();
            reloaded.Vaults.Should().HaveCount(1);

            // Confirm removes vault and saves empty store
            (await reloaded.DeleteSelectedVaultAsync((title, message) =>
            {
                title.Should().Be(translations.DeleteCurrentStorage);
                message.Should().Be(translations.SureDeleteSelectedStorage);
                return Task.FromResult(true);
            })).Should().BeTrue();
            reloaded.Vaults.Should().BeEmpty();
            reloaded.HasSelectedVault.Should().BeFalse();

            var afterDelete = new StorageHistoryPanelViewModel(
                translations,
                resolveZone: _ => null,
                storeFilePath: storePath);
            await afterDelete.LoadFromStoreAsync();
            afterDelete.Vaults.Should().BeEmpty();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [AvaloniaTest]
    public void StorageSearchItemViewModel_MatchesWpfCityLocationColors()
    {
        ((ISolidColorBrush)StorageSearchItemViewModel.ResolveLocationBrush("Caerleon")).Color
            .Should().Be(Color.Parse("#FFDE2643"));
        ((ISolidColorBrush)StorageSearchItemViewModel.ResolveLocationBrush("Bank of Thetford")).Color
            .Should().Be(Color.Parse("#FF873FD4"));
        ((ISolidColorBrush)StorageSearchItemViewModel.ResolveLocationBrush("Bridgewatch Portal")).Color
            .Should().Be(Color.Parse("#FFFFA64D"));
        ((ISolidColorBrush)StorageSearchItemViewModel.ResolveLocationBrush("Martlock")).Color
            .Should().Be(Color.Parse("#FF5066CC"));
        ((ISolidColorBrush)StorageSearchItemViewModel.ResolveLocationBrush("Lymhurst")).Color
            .Should().Be(Color.Parse("#FF18A170"));
        ((ISolidColorBrush)StorageSearchItemViewModel.ResolveLocationBrush("Fort Sterling")).Color
            .Should().Be(Color.Parse("#FFE1F7FA"));
        ((ISolidColorBrush)StorageSearchItemViewModel.ResolveLocationBrush("Brecilien Bank")).Color
            .Should().Be(Color.Parse("#FFEE68BB"));
        ((ISolidColorBrush)StorageSearchItemViewModel.ResolveLocationBrush("Arthur's Rest")).Color
            .Should().Be(Color.Parse("#FFF75656"));
        ((ISolidColorBrush)StorageSearchItemViewModel.ResolveLocationBrush("Merlyn's Rest")).Color
            .Should().Be(Color.Parse("#FF3A9DC7"));
        ((ISolidColorBrush)StorageSearchItemViewModel.ResolveLocationBrush("Morgana's Rest")).Color
            .Should().Be(Color.Parse("#FF83AF00"));
        ((ISolidColorBrush)StorageSearchItemViewModel.ResolveLocationBrush("Unknown Hideout")).Color
            .Should().Be(Color.Parse("#FFC8D1D9"));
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
            $"sat-storagehistory-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        return directory;
    }
}
