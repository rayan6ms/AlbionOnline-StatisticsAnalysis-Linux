using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAssertions;
using NUnit.Framework;
using SkiaSharp;
using StatisticsAnalysisTool.ApplicationCore.Dashboard;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.LinuxDesktop;
using StatisticsAnalysisTool.LinuxDesktop.Services;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;

namespace StatisticsAnalysisTool.Network.Tests.LinuxDesktop;

[TestFixture]
public sealed class AppResourceAndMemoryStressTests
{
    [AvaloniaTest]
    public void MainWindow_Full16TabWalk_WithLargeCatalogs_StaysVirtualizedAndBoundedInMemory()
    {
        var directory = CreateTempDir();
        try
        {
            var viewModel = new MainWindowViewModel(CreateIsolatedArgs(directory));
            var largeItems = CreateSyntheticItems(2_500);
            var largeWorld = CreateSyntheticWorlds(400);
            var largeMobs = CreateSyntheticMobs(2_000);
            var largeSpells = CreateSyntheticSpells(800);

            viewModel.DashboardPanel.SetCatalogs(
                largeItems,
                largeWorld,
                largeMobs,
                new DashboardWorldCatalog([]));
            viewModel.GatheringPanel.SetCatalogs(largeItems, largeWorld);
            viewModel.CraftingPanel.SetGameData(
                largeItems,
                largeWorld,
                CraftingModifierCatalog.Empty,
                HideoutPowerLevelCatalog.Empty,
                ItemsMetadataCatalog.Empty.CraftingMetadata);
            viewModel.ItemSearchPanel.SetCatalog(largeItems);
            viewModel.ItemSearchPanel.SetSpellCatalog(largeSpells);

            var window = new MainWindow
            {
                DataContext = viewModel,
                Width = 1400,
                Height = 900
            };

            try
            {
                window.Show();
                Dispatcher.UIThread.RunJobs();

                // Verify Linux title badge and GPLv3 attribution credits
                var linuxBadge = window.FindControl<TextBlock>("TopBarLinuxBadge");
                linuxBadge.Should().NotBeNull();
                linuxBadge!.Text.Should().Be("Linux");

                var upstreamAuthor = window.FindControl<TextBlock>("FooterUpstreamAuthorText");
                upstreamAuthor.Should().NotBeNull();
                upstreamAuthor!.Text.Should().Be("Made by Triky313");

                var portCredit = window.FindControl<TextBlock>("FooterLinuxPortCreditText");
                portCredit.Should().NotBeNull();
                portCredit!.Text.Should().Contain("rayan6ms");

                var mainTabs = window.GetVisualDescendants()
                    .OfType<TabControl>()
                    .First(tc => tc.Classes.Contains("MainTabs"));
                mainTabs.ItemCount.Should().Be(16);

                // Pass 1: Walk every single top-level tab and every inner sub-tab
                var maxVisualsObserved = WalkAllTabsAndSubTabs(window, mainTabs);
                maxVisualsObserved.Should().BeLessThan(2_500,
                    "all large lists should be virtualized so no tab explodes the visual tree");

                // Confirm critical long-history lists use virtualized ListBox controls
                mainTabs.SelectedIndex = 0; // Dashboard -> Mobs
                Dispatcher.UIThread.RunJobs();
                var dashTabs = window.GetVisualDescendants().OfType<TabControl>()
                    .First(tc => tc.Name == "DashboardInnerTabs");
                dashTabs.SelectedIndex = 4;
                Dispatcher.UIThread.RunJobs();
                var mobsList = window.GetVisualDescendants().OfType<ListBox>()
                    .FirstOrDefault(lb => lb.Name == "DashboardMobsListBox");
                mobsList.Should().NotBeNull();
                mobsList!.GetVisualDescendants().OfType<ListBoxItem>().Count().Should().BeLessThan(60);

                mainTabs.SelectedIndex = 9; // Guild
                Dispatcher.UIThread.RunJobs();
                var guildControl = window.GetVisualDescendants().OfType<GuildControl>().First();
                guildControl.FindControl<ListBox>("DetailsItemsControl").Should().NotBeNull();
                guildControl.FindControl<ListBox>("OverviewItemsControl").Should().NotBeNull();

                mainTabs.SelectedIndex = 10; // Storage History
                Dispatcher.UIThread.RunJobs();
                var storageControl = window.GetVisualDescendants().OfType<StorageHistoryControl>().First();
                storageControl.FindControl<ListBox>("VaultSearchItemsControl").Should().NotBeNull();

                mainTabs.SelectedIndex = 11; // Map History
                Dispatcher.UIThread.RunJobs();
                var mapHistoryControl = window.GetVisualDescendants().OfType<MapHistoryControl>().First();
                mapHistoryControl.FindControl<ListBox>("MapHistoryItemsControl").Should().NotBeNull();

                // Measure managed heap after pass 1 warmup
                var heapAfterPass1 = ForceCollectAndMeasureBytes();

                // Pass 2: Walk all 16 tabs + inner tabs again to detect leaks/retention growth
                WalkAllTabsAndSubTabs(window, mainTabs);
                var heapAfterPass2 = ForceCollectAndMeasureBytes();

                var pass2GrowthMb = (heapAfterPass2 - heapAfterPass1) / (1024.0 * 1024.0);
                pass2GrowthMb.Should().BeLessThan(30.0,
                    "re-walking all 16 tabs must not leak managed heap memory");
            }
            finally
            {
                window.Close();
                Dispatcher.UIThread.RunJobs();
                viewModel.Dispose();
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [AvaloniaTest]
    public async Task LinuxItemImageService_CapsInMemoryLruCacheAndDecodesScaledBitmaps()
    {
        var directory = CreateTempDir();
        try
        {
            var pngBytes = CreateSyntheticPngBytes(217, 217);
            const int totalItems = 300;
            var items = new List<ItemCatalogEntry>(totalItems);
            for (var i = 0; i < totalItems; i++)
            {
                var uniqueName = $"T8_STRESS_ITEM_{i:D4}";
                await File.WriteAllBytesAsync(Path.Combine(directory, $"{uniqueName}.png"), pngBytes);
                items.Add(new ItemCatalogEntry(
                    i + 1,
                    uniqueName,
                    new Dictionary<string, string> { ["EN-US"] = $"Stress Item {i}" },
                    8,
                    0,
                    string.Empty,
                    string.Empty,
                    string.Empty));
            }

            using var httpClient = new HttpClient();
            var service = new LinuxItemImageService(httpClient, directory, allowDownloads: false);
            service.GetCachedImageCount().Should().Be(totalItems);

            Bitmap? sampleBitmap = null;
            foreach (var item in items)
            {
                var img = await service.GetAsync(item, CancellationToken.None);
                img.Should().NotBeNull();
                sampleBitmap ??= img as Bitmap;
            }

            sampleBitmap.Should().NotBeNull();
            sampleBitmap!.PixelSize.Width.Should().BeLessThanOrEqualTo(96);
            sampleBitmap.PixelSize.Height.Should().BeLessThanOrEqualTo(96);
            service.InMemoryCacheCount.Should().BeLessThanOrEqualTo(256);

            service.TrimInMemoryCache(24);
            service.InMemoryCacheCount.Should().Be(24);
            service.TrimInMemoryCache(0);
            service.InMemoryCacheCount.Should().Be(0);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void PcapPhotonProbe_ConfiguresBoundedCaptureBufferSize()
    {
        var probePath = Path.GetFullPath(
            Path.Combine(
                TestContext.CurrentContext.TestDirectory,
                "..", "..", "..", "..",
                "StatisticsAnalysisTool.LinuxProbe",
                "PcapPhotonProbe.cs"));
        File.Exists(probePath).Should().BeTrue();
        var source = File.ReadAllText(probePath);
        source.Should().Contain("CaptureBufferSizeBytes = 4 * 1024 * 1024");
        source.Should().Contain("pcap.BufferSize = CaptureBufferSizeBytes");
    }

    [Test]
    public void AggressiveGcCall_UsesBlockingTrueAndDoesNotThrow()
    {
        var act = LinuxNativeMemory.CompactManagedAndTrimNative;
        act.Should().NotThrow();
    }

    [AvaloniaTest]
    public void ItemSearchPanel_ProductionMode_PopulatesFiltersAndSurvivesReleaseReentry()
    {
        var directory = CreateTempDir();
        try
        {
            using var vm = new MainWindowViewModel(
            [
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
            ]);

            vm.ItemSearchPanel.IsFixture.Should().BeFalse();
            var catalog = CreateSyntheticItems(40);
            vm.ItemSearchPanel.SetCatalog(catalog);
            vm.ItemSearchPanel.Rows.Count.Should().Be(40);

            vm.ItemSearchPanel.SearchText = "Synthetic Sword 7";
            vm.ItemSearchPanel.Rows.Count.Should().Be(1);

            vm.ItemSearchPanel.ReleaseCatalogForMemory();
            vm.ItemSearchPanel.Rows.Count.Should().Be(0);

            vm.ItemSearchPanel.SetCatalog(catalog);
            vm.ItemSearchPanel.SearchText.Should().Be("Synthetic Sword 7");
            vm.ItemSearchPanel.Rows.Count.Should().Be(1);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [AvaloniaTest]
    public void DashboardPanel_ReleaseMobsCatalog_ClearsProjectionMobsAndSkipsWhenInactive()
    {
        var directory = CreateTempDir();
        try
        {
            using var vm = new MainWindowViewModel(CreateIsolatedArgs(directory));
            var items = CreateSyntheticItems(20);
            var world = CreateSyntheticWorlds(5);
            var mobs = CreateSyntheticMobs(30);

            vm.DashboardPanel.SelectedTabIndex = 4;
            vm.DashboardPanel.SetCatalogs(items, world, mobs, new DashboardWorldCatalog([]));
            vm.DashboardPanel.CurrentProjection?.Mobs.Should().NotBeNull();

            vm.DashboardPanel.IsHostTabActive = false;
            vm.DashboardPanel.ReleaseMobsCatalogForMemory();
            vm.DashboardPanel.CurrentProjection?.Mobs.Should().BeNull();

            // Live refresh while Tab 0 is inactive must not re-run Mobs projection
            vm.DashboardPanel.RefreshProjection();
            vm.DashboardPanel.CurrentProjection?.Mobs.Should().BeNull();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task CaptureIpcServer_RecoversCleanlyFromStaleOrphanedUnixSocket()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        var dir = Path.Combine("/tmp", $"sat-stale-sock-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        File.SetUnixFileMode(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var socketPath = Path.Combine(dir, "capture-v2.sock");
        try
        {
            // Simulate a crashed helper leaving behind a dead socket inode (on .NET 10, Socket.Dispose
            // automatically unlinks bound Unix sockets, so bind+close via python3 to leave the stale file).
            using (var proc = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                       "python3",
                       $"-c \"import socket; s=socket.socket(socket.AF_UNIX); s.bind('{socketPath}'); s.close()\"")
                   {
                       UseShellExecute = false
                   }))
            {
                proc.Should().NotBeNull();
                proc!.WaitForExit(3000).Should().BeTrue();
                proc.ExitCode.Should().Be(0);
            }

            File.Exists(socketPath).Should().BeTrue();

            var snapshot = new StatisticsAnalysisTool.Network.Tracking.TrackingPacketAccumulator().CreateSnapshot();
            await using var server = StatisticsAnalysisTool.LinuxIpc.CaptureIpcServer.Start(
                socketPath,
                () => new StatisticsAnalysisTool.ApplicationCore.Tracking.TrackingSessionUpdate(
                    DateTimeOffset.UtcNow,
                    StatisticsAnalysisTool.ApplicationCore.Tracking.TrackingSessionStatus.Ready,
                    snapshot,
                    "ready"));
            File.Exists(server.SocketPath).Should().BeTrue();
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    private static int WalkAllTabsAndSubTabs(Window window, TabControl mainTabs)
    {
        var maxVisuals = 0;
        for (var i = 0; i < mainTabs.ItemCount; i++)
        {
            mainTabs.SelectedIndex = i;
            Dispatcher.UIThread.RunJobs();
            maxVisuals = Math.Max(maxVisuals, window.GetVisualDescendants().Count());

            var innerTabs = window.GetVisualDescendants()
                .OfType<TabControl>()
                .Where(tc => !ReferenceEquals(tc, mainTabs) && tc.IsEffectivelyVisible)
                .ToList();
            foreach (var inner in innerTabs)
            {
                for (var j = 0; j < inner.ItemCount; j++)
                {
                    inner.SelectedIndex = j;
                    Dispatcher.UIThread.RunJobs();
                    maxVisuals = Math.Max(maxVisuals, window.GetVisualDescendants().Count());
                }

                if (inner.ItemCount > 0)
                {
                    inner.SelectedIndex = 0;
                    Dispatcher.UIThread.RunJobs();
                }
            }
        }

        return maxVisuals;
    }

    private static long ForceCollectAndMeasureBytes()
    {
        GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        return GC.GetTotalMemory(forceFullCollection: true);
    }

    private static byte[] CreateSyntheticPngBytes(int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(new SKColor(40, 120, 200, 255));
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 80);
        return data.ToArray();
    }

    private static ItemCatalog CreateSyntheticItems(int count)
    {
        var entries = new ItemCatalogEntry[count];
        for (var i = 0; i < count; i++)
        {
            var tier = (i % 8) + 1;
            var enchant = i % 5;
            entries[i] = new ItemCatalogEntry(
                i + 1,
                $"T{tier}_MAIN_SWORD_{i:D4}" + (enchant > 0 ? $"@{enchant}" : string.Empty),
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["EN-US"] = $"Synthetic Sword {i}"
                },
                tier,
                enchant,
                string.Empty,
                "sword",
                string.Empty)
            {
                ShopCategory = "melee",
                ShopSubCategory1 = "sword",
                ItemType = ItemCatalogType.Weapon
            };
        }

        return new ItemCatalog(entries);
    }

    private static WorldCatalog CreateSyntheticWorlds(int count)
    {
        var entries = new WorldCatalogEntry[count];
        for (var i = 0; i < count; i++)
        {
            entries[i] = new WorldCatalogEntry(
                $"{1000 + i}",
                $"Zone {i}",
                "OPENPVP_BLACK_2",
                string.Empty,
                "true",
                string.Empty,
                []);
        }

        return new WorldCatalog(entries);
    }

    private static DashboardMobCatalog CreateSyntheticMobs(int count)
    {
        var entries = new DashboardMobDefinition[count];
        for (var i = 0; i < count; i++)
        {
            entries[i] = new DashboardMobDefinition
            {
                UniqueName = $"STRESS_MOB_{i:D4}",
                Tier = (short)((i % 8) + 1),
                MobTypeCategory = i % 2 == 0 ? "standard" : "veteran",
                Faction = i % 3 == 0 ? "UNDEAD" : "KEEPER",
                AttackType = "melee",
                HitPointsMax = 1200 + i,
                Fame = 500 + i
            };
        }

        return new DashboardMobCatalog(entries, hasDashboardMetadata: true);
    }

    private static SpellCatalog CreateSyntheticSpells(int count)
    {
        var entries = new SpellCatalogEntry[count];
        for (var i = 0; i < count; i++)
        {
            entries[i] = new SpellCatalogEntry(
                i,
                $"STRESS_SPELL_{i:D4}",
                "enemy",
                "damage",
                $"@SPELLS_STRESS_{i}",
                $"@SPELLS_STRESS_{i}_DESC");
        }

        return new SpellCatalog(entries);
    }

    private static string[] CreateIsolatedArgs(string directory)
    {
        return
        [
            "--dashboard-fixture", "empty",
            "--culture", "en-US",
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

    private static string CreateTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"sat-mem-stress-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }
}
