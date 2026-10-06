using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Threading;
using FluentAssertions;
using LiveChartsCore.SkiaSharpView.Avalonia;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Dashboard;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.LinuxDesktop;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.LinuxDesktop;

[TestFixture]
public sealed class DashboardV10HeadlessTests
{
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
