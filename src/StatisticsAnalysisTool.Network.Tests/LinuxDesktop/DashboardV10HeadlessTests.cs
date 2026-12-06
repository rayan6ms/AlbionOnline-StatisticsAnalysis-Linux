using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAssertions;
using LiveChartsCore;
using LiveChartsCore.Measure;
using LiveChartsCore.SkiaSharpView.Avalonia;
using LiveChartsCore.SkiaSharpView.Painting;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Dashboard;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.LinuxDesktop;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;
using StatisticsAnalysisTool.Network;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.LinuxDesktop;

[TestFixture]
public sealed class DashboardV10HeadlessTests
{
    [AvaloniaTest]
    public void DashboardControl_ReusesLiveRowsAndChestGlowsAcrossRefreshes()
    {
        var nowUtc = new DateTime(2026, 11, 26, 18, 0, 0, DateTimeKind.Utc);
        using var panel = new DashboardPanelViewModel(LoadTranslations(), timeZone: TimeZoneInfo.Utc);
        var snapshot = CreateRichHostSnapshot(nowUtc);
        panel.ApplyHostSnapshot(snapshot, nowUtc);

        var control = new DashboardControl { DataContext = panel };
        var window = new Window { Width = 1280, Height = 860, Content = control };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var originalChestCards = panel.LootedChestCards.ToArray();
            var originalRankingRow = panel.FameRankingItems[0];
            var originalSessionFilter = panel.SessionFilters[0];
            var originalLootRow = panel.RecentLootItems[0];
            var glowImages = GetGlowImages();

            for (var update = 0; update < 12; update++)
            {
                panel.ApplyHostSnapshot(snapshot with { }, nowUtc.AddMilliseconds(update * 350));
                Dispatcher.UIThread.RunJobs();
            }

            GetGlowImages().Should().Equal(glowImages);
            glowImages.Should().HaveCount(originalChestCards.Length * 4);
            glowImages.Select(image => image.Source).Should().NotContainNulls();
            glowImages.Select(image => image.Source).Distinct().Should().HaveCount(4);
            panel.FameRankingItems[0].Should().BeSameAs(originalRankingRow);
            panel.SessionFilters[0].Should().BeSameAs(originalSessionFilter);
            panel.RecentLootItems[0].Should().BeSameAs(originalLootRow);

            var record = snapshot.Files.Single();
            var chest = record.Entries.First(entry => entry.ValueType == 11);
            panel.ApplyHostSnapshot(snapshot with
            {
                Files = [record with { Entries = [.. record.Entries, chest with { OccurredAtUtc = nowUtc.AddMinutes(-1) }] }]
            }, nowUtc);
            Dispatcher.UIThread.RunJobs();

            panel.LootedChestCards[0].TotalText.Should().Be("3");
            panel.LootedChestCards[1].Should().BeSameAs(originalChestCards[1]);
            GetGlowImages().Select(image => image.Source).Distinct().Should().HaveCount(4);
        }
        finally
        {
            window.Close();
        }

        Image[] GetGlowImages() => control.GetVisualDescendants().OfType<Image>()
            .Where(image => image.Opacity == 0.65)
            .ToArray();
    }

    [AvaloniaTest]
    public void DashboardControl_RendersAllFiveV10Tabs_Filters_Chart_And_Projections()
    {
        var translations = LoadTranslations();
        var nowUtc = new DateTime(2026, 11, 26, 18, 0, 0, DateTimeKind.Utc);
        var panel = new DashboardPanelViewModel(
            translations,
            utcNow: () => nowUtc,
            timeZone: TimeZoneInfo.Utc);

        panel.SetCatalogs(
            CreateTestItemCatalog(),
            WorldCatalog.Empty,
            CreateTestMobCatalog(),
            CreateTestDashboardWorldCatalog());
        panel.SetLocalPlayerName("Tester");
        panel.ApplyHostSnapshot(CreateRichHostSnapshot(nowUtc), nowUtc);

        var control = new DashboardControl
        {
            DataContext = panel
        };

        var window = new Window
        {
            Width = 1280,
            Height = 860,
            Content = control
        };

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var tabs = control.FindControl<TabControl>("DashboardInnerTabs");
            tabs.Should().NotBeNull();
            tabs!.ItemCount.Should().Be(5);

            // Tab 1: Dashboard Overview KPIs, Faction, Content Ranking, Chests, Chart
            panel.FameCard.FormattedValue.Should().Be("150K");
            panel.SilverCard.FormattedValue.Should().Be("80K");
            panel.ReSpecCard.FormattedValue.Should().Be("25K");
            panel.MightCard.FormattedValue.Should().Be("5,000");
            panel.FavorCard.FormattedValue.Should().Be("1,200");
            panel.FactionPointsCard.FormattedValue.Should().Be("3,500");
            panel.FactionStandingCard.FormattedValue.Should().Be("900");

            panel.FameRankingItems.Should().HaveCount(2);
            panel.FameRankingItems[0].Content.Should().Be(DashboardContentType.SoloDungeon);
            panel.SilverRankingItems.Should().HaveCount(2);

            panel.LootedChestCards.Should().NotBeEmpty();
            var soloChests = panel.LootedChestCards.Single(x => x.ContentType == DashboardContentType.SoloDungeon);
            soloChests.Common.Should().Be(1);
            soloChests.Rare.Should().Be(1);
            soloChests.TotalText.Should().Be("2");

            var chart = control.FindControl<CartesianChart>("DashboardHistoryChart");
            chart.Should().NotBeNull();
            panel.HistorySeries.Should().HaveCount(3); // Fame, Silver, ReSpec default selected

            // Tab 2: Loot analytics
            tabs.SelectedIndex = 1;
            Dispatcher.UIThread.RunJobs();
            panel.LootTotalValueText.Should().Be("750K");
            panel.TopLootAreas.Should().HaveCount(1);
            panel.TopLootAreas[0].Name.Should().Be("Lymhurst Steppe");
            panel.RecentLootItems.Should().HaveCount(2);
            panel.MostValuableLootItems[0].Name.Should().Be("Elder's Claymore");

            // Tab 3: Combat analytics
            tabs.SelectedIndex = 2;
            Dispatcher.UIThread.RunJobs();
            panel.CombatKillsText.Should().Be("2");
            panel.CombatDeathsText.Should().Be("1");
            panel.CombatKnockoutsText.Should().Be("1");
            panel.CombatKillDeathRatioText.Should().Be("2.00");
            panel.TopKillLocations.Should().HaveCount(1);
            panel.TopDeathLocations.Should().HaveCount(1);
            panel.RecentCombatEvents.Should().HaveCount(4);

            // Tab 4: Economy analytics
            tabs.SelectedIndex = 3;
            Dispatcher.UIThread.RunJobs();
            panel.EconomyReSpecSilverCostText.Should().Be("12.5K");
            panel.EconomyRepairTotalText.Should().Be("45K");
            panel.EconomyRepairTodayText.Should().Be("45,000");
            panel.EconomyQualityRerollCostsText.Should().Be("60K");
            panel.EconomyTotalRerollCountText.Should().Be("2");
            panel.QualityRerollRows.Should().HaveCount(4);
            panel.EconomyAwakenWeaponCostsText.Should().Be("120K");

            // Tab 5: Mobs analytics + Search & Faction filter
            tabs.SelectedIndex = 4;
            Dispatcher.UIThread.RunJobs();
            panel.TotalMobsKilledText.Should().Be("3");
            panel.MostKilledMobName.Should().Contain("UNDEAD_SKELETON");
            panel.VisibleMobs.Should().HaveCount(2);

            panel.MobSearchText = "KEEPER";
            Dispatcher.UIThread.RunJobs();
            panel.VisibleMobs.Should().HaveCount(1);
            panel.VisibleMobs[0].UniqueName.Should().Be("KEEPER_AXETHROWER");

            panel.MobSearchText = string.Empty;
            panel.SelectedContentFilter = panel.ContentFilters.Single(x => x.ContentType == DashboardContentType.OpenWorld);
            Dispatcher.UIThread.RunJobs();
            panel.FameCard.FormattedValue.Should().Be("50K");
            panel.FameRankingItems.Should().HaveCount(1);
            panel.FameRankingItems[0].Content.Should().Be(DashboardContentType.OpenWorld);
        }
        finally
        {
            window.Close();
            panel.Dispose();
        }
    }

    [AvaloniaTest]
    public void DashboardControl_MobsTab_VirtualizesLargeMobCatalog_AndSkipsUnchangedChartAndMobRebuilds()
    {
        var translations = LoadTranslations();
        var nowUtc = new DateTime(2026, 11, 26, 18, 0, 0, DateTimeKind.Utc);
        var panel = new DashboardPanelViewModel(
            translations,
            utcNow: () => nowUtc,
            timeZone: TimeZoneInfo.Utc);

        var largeMobDefinitions = Enumerable.Range(1, 2_000)
            .Select(i => new DashboardMobDefinition
            {
                UniqueName = $"TEST_MOB_{i:D4}",
                Tier = (short)((i % 8) + 1),
                MobTypeCategory = i % 2 == 0 ? "standard" : "veteran",
                Faction = i % 3 == 0 ? "UNDEAD" : "KEEPER",
                AttackType = "melee",
                HitPointsMax = 1_000 + i,
                Fame = 500 + i
            })
            .ToArray();

        var snapshot = CreateRichHostSnapshot(nowUtc);
        panel.SetCatalogs(
            CreateTestItemCatalog(),
            WorldCatalog.Empty,
            new DashboardMobCatalog(largeMobDefinitions, hasDashboardMetadata: true),
            CreateTestDashboardWorldCatalog());
        panel.SetLocalPlayerName("Tester");
        panel.ApplyHostSnapshot(snapshot, nowUtc);

        var control = new DashboardControl { DataContext = panel };
        var window = new Window
        {
            Width = 1280,
            Height = 860,
            Content = control
        };

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var chart = control.FindControl<CartesianChart>("DashboardHistoryChart");
            chart.Should().NotBeNull();
            chart!.AnimationsSpeed.Should().Be(TimeSpan.Zero);
            chart.TooltipPosition.Should().Be(TooltipPosition.Right);
            LiveCharts.DefaultSettings.TooltipBackgroundPaint
                .Should().BeOfType<SolidColorPaint>()
                .Which.Color.Alpha.Should().BeLessThan(255);

            var tabs = control.FindControl<TabControl>("DashboardInnerTabs")!;
            tabs.SelectedIndex = 4; // Mobs tab
            Dispatcher.UIThread.RunJobs();

            var mobsListBox = control.FindControl<ListBox>("DashboardMobsListBox");
            mobsListBox.Should().NotBeNull();
            panel.VisibleMobs.Should().HaveCount(2_000);

            var realizedContainers = mobsListBox!
                .GetVisualDescendants()
                .OfType<ListBoxItem>()
                .Count();
            realizedContainers.Should().BeGreaterThan(0);
            realizedContainers.Should().BeLessThan(60);

            var firstRow = panel.VisibleMobs[0];
            firstRow.IsExpanded.Should().BeFalse();
            firstRow.VisibleOverviewStats.Should().BeEmpty();
            firstRow.ExpandChevronGlyph.Should().Be("\uF078");

            firstRow.ToggleExpandCommand.Execute(null);
            firstRow.IsExpanded.Should().BeTrue();
            firstRow.VisibleOverviewStats.Should().NotBeEmpty();
            firstRow.ExpandChevronGlyph.Should().Be("\uF077");

            // Unchanged poll tick must NOT rebuild HistorySeries, HistoryXAxes, or VisibleMobs
            var historyChanges = 0;
            panel.HistorySeries.CollectionChanged += (_, _) => historyChanges++;
            var axesBefore = panel.HistoryXAxes;
            var mobsBefore = panel.VisibleMobs;

            panel.ApplyHostSnapshot(snapshot, nowUtc);
            Dispatcher.UIThread.RunJobs();

            historyChanges.Should().Be(0);
            panel.HistoryXAxes.Should().BeSameAs(axesBefore);
            panel.VisibleMobs.Should().BeSameAs(mobsBefore);
        }
        finally
        {
            window.Close();
            panel.Dispose();
        }
    }

    [Test]
    public async Task DashboardPanelViewModel_InitializesDurableStore_SelectsAndDeletesClosedSession()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"albion-dash-v10-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var nowUtc = new DateTime(2026, 11, 26, 18, 0, 0, DateTimeKind.Utc);
            var closedId = Guid.NewGuid();
            var closedSession = new CharacterTrackingSession(
                closedId,
                nowUtc.AddHours(-3),
                "Tester",
                AlbionServerLocation.America,
                nowUtc.AddHours(-1));
            var recordFile = new DashboardSessionRecordFile
            {
                Session = DashboardSessionRecord.FromSession(closedSession),
                Entries =
                [
                    new DashboardStatisticEntry
                    {
                        SessionId = closedId,
                        OccurredAtUtc = nowUtc.AddHours(-2),
                        ValueType = 0,
                        Value = 42_000,
                        MapType = 0,
                        ClusterMode = 4
                    }
                ]
            };

            var store = new DashboardSessionRecordStore(tempDir, AlbionServerLocation.America);
            var commit = await store.CommitAsync(
                [recordFile],
                new DashboardReplayStorageState
                {
                    Revision = Guid.NewGuid(),
                    Server = AlbionServerLocation.America,
                    Replay = new CharacterSessionReplayCheckpoint(
                        null, 0, [closedSession], [], false, false)
                },
                Guid.Empty);
            commit.Succeeded.Should().BeTrue();

            using var panel = new DashboardPanelViewModel(
                LoadTranslations(),
                utcNow: () => nowUtc,
                timeZone: TimeZoneInfo.Utc);

            await panel.InitializeHostAsync(AlbionServerLocation.America, tempDir);

            panel.FameCard.FormattedValue.Should().Be("42K");
            panel.SessionFilters.Should().HaveCount(2);
            var closedFilter = panel.SessionFilters.Single(x => x.SessionId == closedId);
            closedFilter.CanDelete.Should().BeTrue();

            await panel.SelectSessionAsync(closedId);
            panel.SelectedSessionFilter!.SessionId.Should().Be(closedId);
            panel.CanDeleteSelectedSession.Should().BeTrue();

            await panel.DeleteSelectedSessionAsync();
            panel.SessionFilters.Should().HaveCount(1);
            panel.FameCard.FormattedValue.Should().Be("0");
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Test]
    public async Task DashboardPanelViewModel_LiveRandomDungeon_UpdatesSelectedCurrentSessionFameSilverChestsLootAndMobs()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"albion-dash-live-dungeon-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var captureStartedAt = new DateTimeOffset(2026, 11, 26, 17, 50, 0, TimeSpan.Zero);
            var now = captureStartedAt;
            using var panel = new DashboardPanelViewModel(
                LoadTranslations(),
                utcNow: () => now.UtcDateTime,
                timeZone: TimeZoneInfo.Utc);

            // Simulate startup where host initializes BEFORE game catalogs finish loading.
            await panel.InitializeHostAsync(AlbionServerLocation.America, tempDir);

            var runtimeMobs = new MobCatalog(
            [
                new MobCatalogEntry("UNDEAD_SKELETON", 4, 1_000, "@MOBS_UNDEAD_SKELETON", string.Empty, "UNDEAD")
            ]);
            panel.SetCatalogs(
                CreateTestItemCatalog(),
                WorldCatalog.Empty,
                CreateTestMobCatalog(),
                CreateTestDashboardWorldCatalog(),
                runtimeMobCatalog: runtimeMobs,
                resolveUnitPrice: itemIndex => itemIndex == 101 ? 125_000L : 0L);

            var accumulator = new TrackingPacketAccumulator();
            accumulator.SetCurrentServer(AlbionServerLocation.America);

            var playerGuid = Guid.Parse("2199862b-72c9-4997-aee5-9c7c65541931");
            var interactGuid = Guid.Parse("55555555-6666-7777-8888-999999999999");
            const string dungeonMap = "@RANDOMDUNGEON@11111111-1111-1111-1111-111111111111";

            // 1. Player starts in open world, sees solo dungeon exit, enters random dungeon.
            now = now.AddSeconds(1);
            accumulator.Add(new ResponsePacket((short)OperationCodes.ChangeCluster, new() { [0] = "1001" }), now, now);
            now = now.AddSeconds(1);
            accumulator.Add(new ResponsePacket((short)OperationCodes.Join, new()
            {
                [0] = 500L,
                [1] = playerGuid.ToByteArray(),
                [2] = "Tester",
                [8] = "1001",
                [54] = interactGuid.ToByteArray()
            }), now, now);
            now = now.AddSeconds(1);
            accumulator.Add(new EventPacket((short)EventCodes.NewRandomDungeonExit, new()
            {
                [0] = 77,
                [1] = new[] { 10f, 10f },
                [3] = "T6_SOLO_ENTRANCE",
                [4] = "DUNGEON",
                [9] = 1,
                [10] = false
            }), now, now);
            now = now.AddSeconds(1);
            accumulator.Add(new RequestPacket((short)OperationCodes.ExitEnterStart, new() { [1] = 77 }), now, now);
            now = now.AddSeconds(1);
            accumulator.Add(new ResponsePacket((short)OperationCodes.ChangeCluster, new()
            {
                [0] = dungeonMap,
                [2] = "T6_SOLO_DUNGEON"
            }), now, now);
            now = now.AddSeconds(1);
            accumulator.Add(new ResponsePacket((short)OperationCodes.Join, new()
            {
                [0] = 500L,
                [1] = playerGuid.ToByteArray(),
                [2] = "Tester",
                [8] = dungeonMap,
                [54] = interactGuid.ToByteArray(),
                [64] = new[] { 10f, 10f },
                [65] = "1001"
            }), now, now);

            var enterSnapshot = accumulator.CreateSnapshot(now) with { CaptureStartedAt = captureStartedAt };
            await panel.HandleLiveSnapshotAsync(enterSnapshot, mainTrackingCharacterName: "Tester");

            var activeSession = panel.SessionFilters.Single(x => x.SessionId.HasValue);
            await panel.SelectSessionAsync(activeSession.SessionId);
            panel.SelectedSessionFilter!.SessionId.Should().Be(activeSession.SessionId);
            panel.FameCard.FormattedValue.Should().Be("0");

            // 2. Inside the random dungeon: gain Fame (15,000), Silver (4,000), kill mob, open chest, loot item (fallback EMV).
            now = now.AddSeconds(5);
            accumulator.Add(new EventPacket((short)EventCodes.UpdateFame, new()
            {
                [0] = 500L,
                [2] = 100_000_000L, // 10,000 base
                [5] = true,         // 1.5x premium => 15,000 total
                [10] = 0L
            }), now, now);
            now = now.AddSeconds(1);
            accumulator.Add(new EventPacket((short)EventCodes.TakeSilver, new()
            {
                [0] = 500L,
                [2] = 999L,
                [3] = 40_000_000L, // 4,000 silver
                [4] = 0L,
                [5] = 0L,
                [6] = 0L
            }), now, now);
            now = now.AddSeconds(1);
            accumulator.Add(new EventPacket((short)EventCodes.NewMob, new()
            {
                [0] = 8001L,
                [1] = MobCatalog.InGameIndexOffset,
                [13] = 1_000d,
                [14] = 1_000d
            }), now, now);
            now = now.AddSeconds(1);
            accumulator.Add(new EventPacket((short)EventCodes.HealthUpdate, new()
            {
                [0] = 8001L,
                [2] = -1_000d,
                [6] = 500L
            }), now, now);
            now = now.AddSeconds(1);
            var chestContainerGuid = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");
            accumulator.Add(new EventPacket((short)EventCodes.NewLootChest, new()
            {
                [0] = 9001,
                [3] = "SOLO_CHEST_UNCOMMON",
                [21] = 1 // Uncommon
            }), now, now);
            now = now.AddSeconds(1);
            accumulator.Add(new EventPacket((short)EventCodes.UpdateLootChest, new()
            {
                [0] = 9001,
                [1] = 7,
                [3] = playerGuid.ToByteArray()
                // Note: parameter 13 omitted -> UpdatedRarity == 0 (must fall back to RegisteredRarity/name)
            }), now, now);
            now = now.AddSeconds(1);
            accumulator.Add(new EventPacket((short)EventCodes.NewEquipmentItem, new()
            {
                [0] = 70001L,
                [1] = 101, // Elder's Claymore
                [2] = 1,
                [4] = 0L // No live packet EMV -> must use fallback unit price (125,000)
            }), now, now);
            now = now.AddSeconds(1);
            accumulator.Add(new EventPacket((short)EventCodes.AttachItemContainer, new()
            {
                [0] = 9001L,
                [1] = chestContainerGuid.ToByteArray(),
                [3] = new[] { 70001L }
            }), now, now);
            now = now.AddSeconds(1);
            accumulator.Add(new RequestPacket((short)OperationCodes.InventoryMoveItem, new()
            {
                [0] = 0,
                [1] = chestContainerGuid.ToByteArray(),
                [4] = interactGuid.ToByteArray()
            }), now, now);

            var liveSnapshot = accumulator.CreateSnapshot(now) with { CaptureStartedAt = captureStartedAt };
            await panel.HandleLiveSnapshotAsync(liveSnapshot, mainTrackingCharacterName: "Tester");

            // Selected current session stays selected and receives ALL live metrics!
            panel.SelectedSessionFilter!.SessionId.Should().Be(activeSession.SessionId);
            panel.FameCard.FormattedValue.Should().Be("15K");
            panel.SilverCard.FormattedValue.Should().Be("4,000");
            panel.FameRankingItems.Should().ContainSingle(x => x.Content == DashboardContentType.SoloDungeon);
            panel.LootedChestCards.Should().ContainSingle(x => x.ContentType == DashboardContentType.SoloDungeon && x.Uncommon == 1);
            panel.LootTotalValueText.Should().Be("125K");

            panel.SelectedTabIndex = 4; // Mobs tab
            panel.TotalMobsKilledText.Should().Be("1");
            panel.VisibleMobs.Should().ContainSingle(x => x.UniqueName == "UNDEAD_SKELETON" && x.Kills == 1);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Test]
    public async Task DashboardPanelViewModel_InitialOpenWorldLoginWithoutChangeCluster_UpdatesFameAndCombatKills()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"albion-dash-live-openworld-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var captureStartedAt = new DateTimeOffset(2026, 11, 26, 18, 0, 0, TimeSpan.Zero);
            var now = captureStartedAt;
            using var panel = new DashboardPanelViewModel(
                LoadTranslations(),
                utcNow: () => now.UtcDateTime,
                timeZone: TimeZoneInfo.Utc);

            panel.SetCatalogs(
                CreateTestItemCatalog(),
                WorldCatalog.Empty,
                CreateTestMobCatalog(),
                CreateTestDashboardWorldCatalog(),
                resolveUnitPrice: itemIndex => itemIndex == 101 ? 200_000L : 0L);
            await panel.InitializeHostAsync(AlbionServerLocation.America, tempDir);

            var accumulator = new TrackingPacketAccumulator();
            accumulator.SetCurrentServer(AlbionServerLocation.America);

            var localGuid = Guid.Parse("2199862b-72c9-4997-aee5-9c7c65541931");
            var interactGuid = Guid.Parse("55555555-6666-7777-8888-999999999999");
            var enemyGuid = Guid.Parse("99999999-8888-7777-6666-555555555555");

            // Initial login sends OperationCodes.Join WITHOUT a preceding OperationCodes.ChangeCluster.
            now = now.AddSeconds(1);
            accumulator.Add(new ResponsePacket((short)OperationCodes.Join, new()
            {
                [0] = 500L,
                [1] = localGuid.ToByteArray(),
                [2] = "Tester",
                [8] = "1001",
                [54] = interactGuid.ToByteArray()
            }), now, now);
            now = now.AddSeconds(1);
            accumulator.Add(new EventPacket((short)EventCodes.NewCharacter, new()
            {
                [0] = 600L,
                [1] = "Rival",
                [7] = enemyGuid.ToByteArray(),
                [40] = new[] { 101, 0, 0, 0, 0, 0, 0, 0, 0, 0 }
            }), now, now);
            now = now.AddSeconds(2);
            accumulator.Add(new EventPacket((short)EventCodes.UpdateFame, new()
            {
                [0] = 500L,
                [2] = 250_000_000L, // 25,000 fame
                [5] = false,
                [10] = 0L
            }), now, now);
            now = now.AddSeconds(1);
            accumulator.Add(new EventPacket((short)EventCodes.Died, new()
            {
                [1] = 600L,
                [2] = "Rival",
                [9] = 500L,
                [10] = "Tester",
                [17] = true
            }), now, now);

            now = now.AddSeconds(1);
            var snapshot = accumulator.CreateSnapshot(now) with { CaptureStartedAt = captureStartedAt };
            await panel.HandleLiveSnapshotAsync(snapshot);

            var activeSession = panel.SessionFilters.Single(x => x.SessionId.HasValue);
            await panel.SelectSessionAsync(activeSession.SessionId);

            panel.FameCard.FormattedValue.Should().Be("25K");
            panel.FameRankingItems.Should().ContainSingle(x => x.Content == DashboardContentType.OpenWorld);
            panel.CombatKillsText.Should().Be("1");
            panel.RecentCombatEvents.Should().ContainSingle(x =>
                x.OpponentName == "Rival"
                && x.IsPositiveResult
                && x.EstimatedValueText == "200K");

            // Advancing clock refreshes SessionTimeCard cleanly when Dashboard tab is active.
            now = now.AddMinutes(5);
            panel.RefreshLiveSessionTime();
            panel.SessionTimeCard.FormattedValue.Should().Be("5m");

            // Non-matching mainTrackingCharacterName must filter out further fame gains.
            now = now.AddSeconds(5);
            accumulator.Add(new EventPacket((short)EventCodes.UpdateFame, new()
            {
                [0] = 500L,
                [2] = 500_000_000L,
                [5] = false,
                [10] = 0L
            }), now, now);
            var filteredSnapshot = accumulator.CreateSnapshot(now) with { CaptureStartedAt = captureStartedAt };
            await panel.HandleLiveSnapshotAsync(filteredSnapshot, mainTrackingCharacterName: "OtherCharacter");
            panel.FameCard.FormattedValue.Should().Be("25K");
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static DashboardSessionHostSnapshot CreateRichHostSnapshot(DateTime nowUtc)
    {
        var sessionId = Guid.NewGuid();
        var session = new CharacterTrackingSession(
            sessionId,
            nowUtc.AddHours(-2),
            "Tester",
            AlbionServerLocation.America,
            null);

        var entries = new List<DashboardStatisticEntry>
        {
            // Solo Dungeon Fame & Silver
            new() { SessionId = sessionId, OccurredAtUtc = nowUtc.AddMinutes(-50), ValueType = 0, Value = 100_000, MapType = 1, DungeonMode = 1, ClusterMode = 4 },
            new() { SessionId = sessionId, OccurredAtUtc = nowUtc.AddMinutes(-45), ValueType = 2, Value = 55_000, MapType = 1, DungeonMode = 1, ClusterMode = 4 },
            // Open World Fame, Silver, ReSpec, Faction, Might, Favor
            new() { SessionId = sessionId, OccurredAtUtc = nowUtc.AddMinutes(-30), ValueType = 0, Value = 50_000, MapType = 0, ClusterMode = 4 },
            new() { SessionId = sessionId, OccurredAtUtc = nowUtc.AddMinutes(-28), ValueType = 2, Value = 25_000, MapType = 0, ClusterMode = 4 },
            new() { SessionId = sessionId, OccurredAtUtc = nowUtc.AddMinutes(-25), ValueType = 1, Value = 25_000, MapType = 0, ClusterMode = 4 },
            new() { SessionId = sessionId, OccurredAtUtc = nowUtc.AddMinutes(-22), ValueType = 3, Value = 3_500, MapType = 0, ClusterMode = 4, CityFaction = 6 },
            new() { SessionId = sessionId, OccurredAtUtc = nowUtc.AddMinutes(-21), ValueType = 4, Value = 900, MapType = 0, ClusterMode = 4, CityFaction = 6 },
            new() { SessionId = sessionId, OccurredAtUtc = nowUtc.AddMinutes(-20), ValueType = 5, Value = 5_000, MapType = 0, ClusterMode = 4 },
            new() { SessionId = sessionId, OccurredAtUtc = nowUtc.AddMinutes(-19), ValueType = 6, Value = 1_200, MapType = 0, ClusterMode = 4 },
            // Chests in Solo Dungeon (1 Common, 1 Rare)
            new() { SessionId = sessionId, OccurredAtUtc = nowUtc.AddMinutes(-40), ValueType = 11, Value = 1, MapType = 1, DungeonMode = 1, ClusterMode = 4, TreasureRarity = 1, LootAreaIndex = "1001" },
            new() { SessionId = sessionId, OccurredAtUtc = nowUtc.AddMinutes(-35), ValueType = 11, Value = 1, MapType = 1, DungeonMode = 1, ClusterMode = 4, TreasureRarity = 3, LootAreaIndex = "1001" },
            // Loot items
            new()
            {
                SessionId = sessionId,
                OccurredAtUtc = nowUtc.AddMinutes(-18),
                ValueType = 10,
                Value = 600_000,
                ItemIndex = 101,
                ItemQuantity = 1,
                MapType = 0,
                ClusterMode = 4,
                LootAreaIndex = "1001",
                LootAreaClusterType = 7,
                LootAreaEnteredAtUtc = nowUtc.AddMinutes(-35)
            },
            new()
            {
                SessionId = sessionId,
                OccurredAtUtc = nowUtc.AddMinutes(-15),
                ValueType = 10,
                Value = 150_000,
                ItemIndex = 102,
                ItemQuantity = 3,
                MapType = 0,
                ClusterMode = 4,
                LootAreaIndex = "1001",
                LootAreaClusterType = 7,
                LootAreaEnteredAtUtc = nowUtc.AddMinutes(-35)
            },
            // Combat: 2 Kills, 1 Death, 1 Knockout
            new()
            {
                SessionId = sessionId,
                OccurredAtUtc = nowUtc.AddMinutes(-14),
                ValueType = 18,
                Value = 1,
                MapType = 0,
                ClusterMode = 4,
                CombatAreaIndex = "1001",
                CombatAreaClusterType = 7,
                CombatOpponentName = "BanditA",
                CombatLootValue = 320_000,
                CombatKiller = new DashboardCombatPlayerRecord { Name = "Tester", EstimatedEquipmentValue = 500_000 },
                CombatVictim = new DashboardCombatPlayerRecord { Name = "BanditA", EstimatedEquipmentValue = 320_000 }
            },
            new()
            {
                SessionId = sessionId,
                OccurredAtUtc = nowUtc.AddMinutes(-12),
                ValueType = 18,
                Value = 1,
                MapType = 0,
                ClusterMode = 4,
                CombatAreaIndex = "1001",
                CombatAreaClusterType = 7,
                CombatOpponentName = "BanditB",
                CombatLootValue = 180_000,
                CombatKiller = new DashboardCombatPlayerRecord { Name = "Tester", EstimatedEquipmentValue = 500_000 },
                CombatVictim = new DashboardCombatPlayerRecord { Name = "BanditB", EstimatedEquipmentValue = 180_000 }
            },
            new()
            {
                SessionId = sessionId,
                OccurredAtUtc = nowUtc.AddMinutes(-10),
                ValueType = 19,
                Value = 1,
                MapType = 0,
                ClusterMode = 4,
                CombatAreaIndex = "1001",
                CombatAreaClusterType = 7,
                CombatOpponentName = "GankerX",
                CombatLootValue = 210_000,
                CombatKiller = new DashboardCombatPlayerRecord { Name = "GankerX", EstimatedEquipmentValue = 900_000 },
                CombatVictim = new DashboardCombatPlayerRecord { Name = "Tester", EstimatedEquipmentValue = 210_000 }
            },
            new()
            {
                SessionId = sessionId,
                OccurredAtUtc = nowUtc.AddMinutes(-9),
                ValueType = 21,
                Value = 1,
                MapType = 0,
                ClusterMode = 2,
                CombatAreaIndex = "1001",
                CombatAreaClusterType = 5,
                CombatOpponentName = "DuelistY",
                CombatKiller = new DashboardCombatPlayerRecord { Name = "Tester" },
                CombatVictim = new DashboardCombatPlayerRecord { Name = "DuelistY" }
            },
            // Economy: ReSpec silver, Repair costs, Quality rerolls, Awaken weapon
            new() { SessionId = sessionId, OccurredAtUtc = nowUtc.AddMinutes(-24), ValueType = 8, Value = 12_500 },
            new() { SessionId = sessionId, OccurredAtUtc = nowUtc.AddMinutes(-8), ValueType = 7, Value = 45_000 },
            new() { SessionId = sessionId, OccurredAtUtc = nowUtc.AddMinutes(-7), ValueType = 12, Value = 60_000, ItemQuality = 1, ItemQuantity = 1 },
            new() { SessionId = sessionId, OccurredAtUtc = nowUtc.AddMinutes(-7), ValueType = 13, Value = 1, ItemQuality = 3, ItemQuantity = 1 },
            new() { SessionId = sessionId, OccurredAtUtc = nowUtc.AddMinutes(-7), ValueType = 14, Value = 1, ItemQuality = 0, ItemQuantity = 2 },
            new() { SessionId = sessionId, OccurredAtUtc = nowUtc.AddMinutes(-6), ValueType = 15, Value = 120_000 },
            // Mobs: 2x Undead Skeleton, 1x Keeper Axethrower
            new() { SessionId = sessionId, OccurredAtUtc = nowUtc.AddMinutes(-5), ValueType = 20, Value = 1, MapType = 1, DungeonMode = 1, ClusterMode = 4, MobUniqueName = "UNDEAD_SKELETON" },
            new() { SessionId = sessionId, OccurredAtUtc = nowUtc.AddMinutes(-4), ValueType = 20, Value = 1, MapType = 1, DungeonMode = 1, ClusterMode = 4, MobUniqueName = "UNDEAD_SKELETON" },
            new() { SessionId = sessionId, OccurredAtUtc = nowUtc.AddMinutes(-3), ValueType = 20, Value = 1, MapType = 0, ClusterMode = 4, MobUniqueName = "KEEPER_AXETHROWER" }
        };

        var file = new DashboardSessionRecordFile
        {
            Session = DashboardSessionRecord.FromSession(session),
            Entries = entries
        };

        return new DashboardSessionHostSnapshot(
            [file],
            [new DashboardSessionChoice(null, null, false), new DashboardSessionChoice(sessionId, session, false)],
            null,
            session,
            [],
            false,
            false,
            false,
            null);
    }

    private static ItemCatalog CreateTestItemCatalog()
    {
        return new ItemCatalog(
        [
            new ItemCatalogEntry(
                101,
                "T8_2H_CLAYMORE@2",
                new Dictionary<string, string> { ["EN-US"] = "Elder's Claymore" },
                8,
                2,
                string.Empty,
                "sword",
                string.Empty),
            new ItemCatalogEntry(
                102,
                "T6_HEAD_PLATE_SET1@1",
                new Dictionary<string, string> { ["EN-US"] = "Master's Soldier Helmet" },
                6,
                1,
                string.Empty,
                "plate_helmet",
                string.Empty)
        ]);
    }

    private static DashboardWorldCatalog CreateTestDashboardWorldCatalog()
    {
        return new DashboardWorldCatalog(
        [
            new DashboardWorldEntry("1001", "Lymhurst Steppe", "OPENPVP_BLACK_2")
        ]);
    }

    private static DashboardMobCatalog CreateTestMobCatalog()
    {
        return new DashboardMobCatalog(
        [
            new DashboardMobDefinition
            {
                UniqueName = "UNDEAD_SKELETON",
                Tier = 6,
                MobTypeCategory = "standard",
                Faction = "UNDEAD",
                AttackType = "melee",
                HitPointsMax = 1400,
                Fame = 850
            },
            new DashboardMobDefinition
            {
                UniqueName = "KEEPER_AXETHROWER",
                Tier = 7,
                MobTypeCategory = "veteran",
                Faction = "KEEPER",
                AttackType = "ranged",
                HitPointsMax = 2800,
                Fame = 1900
            }
        ], hasDashboardMetadata: true);
    }

    [AvaloniaTest]
    public void DashboardControl_DeltaLabels_ExposeDynamicComparisonTooltipAcrossTabsAndTemplates()
    {
        var translations = LoadTranslations();
        var nowUtc = new DateTime(2026, 11, 26, 18, 0, 0, DateTimeKind.Utc);
        var panel = new DashboardPanelViewModel(
            translations,
            utcNow: () => nowUtc,
            timeZone: TimeZoneInfo.Utc);

        panel.SetCatalogs(
            CreateTestItemCatalog(),
            WorldCatalog.Empty,
            CreateTestMobCatalog(),
            CreateTestDashboardWorldCatalog());
        panel.SetLocalPlayerName("Tester");
        panel.ApplyHostSnapshot(CreateRichHostSnapshot(nowUtc), nowUtc);

        var control = new DashboardControl
        {
            DataContext = panel
        };

        var window = new Window
        {
            Width = 1280,
            Height = 860,
            Content = control
        };

        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            TextBlock[] GetDashDeltas() => control
                .GetVisualDescendants()
                .OfType<TextBlock>()
                .Where(tb => tb.Classes.Contains("DashDelta"))
                .ToArray();

            panel.SummaryComparisonText.Should().Be("vs previous hours");

            var overviewDeltas = GetDashDeltas();
            overviewDeltas.Should().NotBeEmpty();
            overviewDeltas.Should().OnlyContain(tb => Equals(ToolTip.GetTip(tb), "vs previous hours"));

            panel.SelectedChartRange = panel.ChartRanges.Single(x => x.Option.Unit == DashboardChartRangeUnit.Minute && x.Option.BucketCount == 10);
            Dispatcher.UIThread.RunJobs();

            panel.SummaryComparisonText.Should().Be("vs previous minutes");
            GetDashDeltas().Should().NotBeEmpty().And.OnlyContain(tb => Equals(ToolTip.GetTip(tb), "vs previous minutes"));

            panel.SelectedChartRange = panel.ChartRanges.Single(x => x.Option.Unit == DashboardChartRangeUnit.Hour && x.Option.BucketCount == 1);
            Dispatcher.UIThread.RunJobs();

            panel.SummaryComparisonText.Should().Be("vs previous hour");
            GetDashDeltas().Should().NotBeEmpty().And.OnlyContain(tb => Equals(ToolTip.GetTip(tb), "vs previous hour"));

            // Verify looted chest DataTemplate delta also receives the comparison tooltip
            panel.IsLootedChestsExpanded = true;
            Dispatcher.UIThread.RunJobs();
            var chestDelta = GetDashDeltas()
                .Where(tb => tb.DataContext is DashboardLootedChestCardViewModel)
                .ToArray();
            chestDelta.Should().NotBeEmpty();
            chestDelta.Should().OnlyContain(tb => Equals(ToolTip.GetTip(tb), "vs previous hour"));

            // Verify Economy and Mobs tab deltas update with range changes too
            panel.SelectedChartRange = panel.ChartRanges.Single(x => x.Option.Unit == DashboardChartRangeUnit.Day && x.Option.BucketCount == 7);
            var tabs = control.FindControl<TabControl>("DashboardInnerTabs")!;
            tabs.SelectedIndex = 3; // Economy
            Dispatcher.UIThread.RunJobs();

            panel.SummaryComparisonText.Should().Be("vs previous days");
            GetDashDeltas().Should().NotBeEmpty().And.OnlyContain(tb => Equals(ToolTip.GetTip(tb), "vs previous days"));

            tabs.SelectedIndex = 4; // Mobs
            Dispatcher.UIThread.RunJobs();
            GetDashDeltas().Should().NotBeEmpty().And.OnlyContain(tb => Equals(ToolTip.GetTip(tb), "vs previous days"));
        }
        finally
        {
            window.Close();
            panel.Dispose();
        }
    }

    private static DashboardTranslations LoadTranslations()
    {
        var localizationPath = Path.GetFullPath(
            Path.Combine(
                TestContext.CurrentContext.TestDirectory,
                "..", "..", "..", "..",
                "StatisticsAnalysisTool",
                "Localization",
                "localization.json"));
        using var stream = File.OpenRead(localizationPath);
        return DashboardTranslations.Load(stream, "en-US");
    }
}
