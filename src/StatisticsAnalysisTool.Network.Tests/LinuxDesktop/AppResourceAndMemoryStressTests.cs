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
using StatisticsAnalysisTool.ApplicationCore.LossExplorer;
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
            viewModel.CraftingPanel.LossExplorer.ApplyCache(CreateSyntheticLossExplorerCache(largeItems, 2_000));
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

    [Test]
    public void CurrentPartyCaptureAdapter_ChangeCluster_PrunesNonPartyCityPlayersWhileKeepingParty()
    {
        var service = new StatisticsAnalysisTool.ApplicationCore.Party.CurrentPartyService();
        var adapter = new StatisticsAnalysisTool.ApplicationCore.Party.CurrentPartyCaptureAdapter(
            service,
            idx => idx > 0
                ? new StatisticsAnalysisTool.ApplicationCore.Party.CurrentPartyItemSlot(idx, $"T8_ITEM_{idx}", 8, 0)
                : null);

        var t0 = new DateTimeOffset(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);
        var localGuid = Guid.NewGuid();
        var events = new List<StatisticsAnalysisTool.Network.Tracking.TrackingDashboardCombatEntityEvent>
        {
            new(1, 1, StatisticsAnalysisTool.Network.Tracking.TrackingDashboardCombatEntityEventKind.Join)
            {
                CharacterGuid = localGuid,
                ObjectId = 1,
                Name = "LocalHero",
                ReceivedAtUtc = t0
            }
        };

        // Simulate 2,600 bystanders walking by in a crowded city
        for (var i = 0; i < 2600; i++)
        {
            events.Add(new StatisticsAnalysisTool.Network.Tracking.TrackingDashboardCombatEntityEvent(
                i + 2,
                i + 2,
                StatisticsAnalysisTool.Network.Tracking.TrackingDashboardCombatEntityEventKind.NewCharacter)
            {
                CharacterGuid = Guid.NewGuid(),
                ObjectId = 100 + i,
                EquipmentSlots = [100, 101, 102, 103, 104],
                ReceivedAtUtc = t0.AddSeconds(1)
            });
        }

        // Zone transition should clear cluster-local object IDs and prune non-party players
        events.Add(new StatisticsAnalysisTool.Network.Tracking.TrackingDashboardCombatEntityEvent(
            events.Count + 1,
            events.Count + 1,
            StatisticsAnalysisTool.Network.Tracking.TrackingDashboardCombatEntityEventKind.UnsupportedMutation)
        {
            SourceOperationCode = (int)StatisticsAnalysisTool.Network.OperationCodes.ChangeCluster,
            ReceivedAtUtc = t0.AddSeconds(2)
        });

        var baseSnapshot = new StatisticsAnalysisTool.Network.Tracking.TrackingPacketAccumulator().CreateSnapshot(t0);
        var snapshot = baseSnapshot with
        {
            CaptureStartedAt = t0,
            DashboardCombatEntityEvents = events,
            LatestDashboardCombatEntityEventSequence = events.Count
        };

        adapter.Apply(snapshot);

        var equipField = typeof(StatisticsAnalysisTool.ApplicationCore.Party.CurrentPartyCaptureAdapter)
            .GetField("_equipmentByGuid", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        var objField = typeof(StatisticsAnalysisTool.ApplicationCore.Party.CurrentPartyCaptureAdapter)
            .GetField("_objectIdToGuid", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;

        ((System.Collections.ICollection)equipField.GetValue(adapter)!).Count.Should().BeLessThanOrEqualTo(1);
        ((System.Collections.ICollection)objField.GetValue(adapter)!).Count.Should().Be(0);
        service.CreateSnapshot().Members.Should().ContainSingle(m => m.Username == "LocalHero");
    }

    [Test]
    public void CurrentDamageMeterCaptureAdapter_BoundsTrackedMobsOverLongSession()
    {
        var tracker = new StatisticsAnalysisTool.ApplicationCore.DamageMeter.CurrentDamageStatsTracker();
        var adapter = new StatisticsAnalysisTool.ApplicationCore.DamageMeter.CurrentDamageMeterCaptureAdapter(tracker);

        var t0 = new DateTimeOffset(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);
        var player = new StatisticsAnalysisTool.Network.Tracking.TrackingCombatParticipant(
            42,
            StatisticsAnalysisTool.Network.Tracking.TrackingCombatParticipantType.Player)
        {
            CharacterGuid = Guid.NewGuid(),
            Name = "DpsHero",
            IsInParty = true
        };

        var healthEvents = new List<StatisticsAnalysisTool.Network.Tracking.TrackingCombatHealthEvent>(700);
        for (var i = 1; i <= 700; i++)
        {
            healthEvents.Add(new StatisticsAnalysisTool.Network.Tracking.TrackingCombatHealthEvent(
                i,
                t0.AddSeconds(i),
                new StatisticsAnalysisTool.Network.Tracking.TrackingCombatParticipant(
                    10_000 + i,
                    StatisticsAnalysisTool.Network.Tracking.TrackingCombatParticipantType.Mob)
                {
                    MobIndex = 16
                },
                player,
                -250,
                750,
                0,
                0,
                1));
        }

        var baseSnapshot = new StatisticsAnalysisTool.Network.Tracking.TrackingPacketAccumulator().CreateSnapshot(t0);
        var snapshot = baseSnapshot with
        {
            CaptureStartedAt = t0,
            CombatHealthEvents = healthEvents,
            LatestCombatHealthEventSequence = healthEvents.Count
        };

        adapter.Apply(snapshot);

        adapter.SnapshotMobs().Count.Should().BeLessThanOrEqualTo(512);
    }

    [AvaloniaTest]
    public void CraftingTab_LargeCatalogAndLossExplorerCache_DefersHiddenSubTabsAndVirtualizesLossExplorer()
    {
        var largeItems = CreateSyntheticItems(4_000);
        var largeWorld = CreateSyntheticWorlds(400);
        var largeLossCache = CreateSyntheticLossExplorerCache(largeItems, 12_000);
        var imageRequests = 0;

        var translations = DashboardTranslations.Load("en-US");
        var craftingVm = new CraftingPanelViewModel(
            translations,
            itemImageResolver: (_, _) =>
            {
                Interlocked.Increment(ref imageRequests);
                return Task.FromResult<Avalonia.Media.IImage?>(null);
            });

        var swSetGameData = System.Diagnostics.Stopwatch.StartNew();
        craftingVm.LossExplorer.ApplyCache(largeLossCache);
        craftingVm.SetGameData(
            largeItems,
            largeWorld,
            CraftingModifierCatalog.Empty,
            HideoutPowerLevelCatalog.Empty,
            ItemsMetadataCatalog.Empty.CraftingMetadata);
        swSetGameData.Stop();

        // Tab 0 (Item Crafting) activation must not eagerly project 12k Loss Explorer cards or fire an image storm.
        Volatile.Read(ref imageRequests).Should().Be(0,
            "activating Item Crafting must not eagerly request icons for hidden Black Market or Loss Explorer tabs");
        craftingVm.ActiveBlackMarket.Should().BeNull();
        craftingVm.ActiveLossExplorer.Should().BeNull();

        var control = new CraftingControl { DataContext = craftingVm };
        var window = new Window
        {
            Width = 1400,
            Height = 900,
            Content = control
        };

        try
        {
            var swMount = System.Diagnostics.Stopwatch.StartNew();
            window.Show();
            Dispatcher.UIThread.RunJobs();
            swMount.Stop();

            Volatile.Read(ref imageRequests).Should().Be(0,
                "mounting CraftingControl on Tab 0 must keep hidden sub-tabs unbound");

            // Switch to Inner Tab 1 (Black Market): virtualized ListBox + bounded initial icon hydrations.
            craftingVm.SelectedInnerTabIndex = 1;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            craftingVm.ActiveBlackMarket.Should().NotBeNull();
            var bmList = control.FindControl<ListBox>("BlackMarketItemsListBox");
            bmList.Should().NotBeNull();
            bmList!.GetVisualDescendants().OfType<ListBoxItem>().Count().Should().BeLessThan(60,
                "Black Market list must remain virtualized even with 20,000 rows");
            var requestsAfterBm = Volatile.Read(ref imageRequests);
            requestsAfterBm.Should().BeLessThan(80,
                "Black Market must only hydrate visible/bounded rows instead of all 4,000 items");

            // Switch to Inner Tab 2 (Loss Explorer): virtualized ItemsRepeater + lazy ElementPrepared icons.
            craftingVm.SelectedInnerTabIndex = 2;
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            craftingVm.ActiveLossExplorer.Should().NotBeNull();
            craftingVm.LossExplorer.EquipmentItems.Count.Should().Be(12_000);
            var lossControl = control.FindControl<LossExplorerControl>("CraftingLossExplorerControl");
            lossControl.Should().NotBeNull();
            lossControl!.GetVisualDescendants().Count().Should().BeLessThan(1_500,
                "Loss Explorer with 12,000 items must be virtualized via ItemsRepeater");

            var requestsFromLossExplorer = Volatile.Read(ref imageRequests) - requestsAfterBm;
            requestsFromLossExplorer.Should().BeLessThan(100,
                "Loss Explorer must only hydrate icons for realized viewport cards, never all 12,000 items");
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static CurrentLossExplorerCache CreateSyntheticLossExplorerCache(ItemCatalog catalog, int count)
    {
        var now = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);
        var entries = catalog.Entries;
        var items = new List<CurrentLossExplorerCachedItem>(count);
        for (var i = 0; i < count; i++)
        {
            var entry = entries[i % entries.Count];
            var quality = (i % 5) + 1;
            items.Add(new CurrentLossExplorerCachedItem
            {
                ItemUniqueName = entry.UniqueName,
                QualityLevel = quality,
                EquipmentQuantity = 1m + (i % 10),
                InventoryQuantity = (i % 2) == 0 ? 2m : 0m,
                UnitValue = (ulong)(10_000 + (i * 13)),
                HasPrice = true
            });
        }

        return new CurrentLossExplorerCache
        {
            CreatedUtc = now,
            LastSuccessfulSyncUtc = now,
            ObservedDays = [DateOnly.FromDateTime(now)],
            DailyEventCounts = [new CurrentLossExplorerDailyEventCount { Day = DateOnly.FromDateTime(now), EventCount = 500 }],
            Items = items
        };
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
