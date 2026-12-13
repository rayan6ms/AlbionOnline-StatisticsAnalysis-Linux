using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Dungeons;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.LinuxDesktop;
using StatisticsAnalysisTool.LinuxDesktop.Services;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;
using StatisticsAnalysisTool.Network;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.LinuxDesktop;

[TestFixture]
public class DungeonV10HeadlessTests
{
    private static readonly DateTimeOffset Now =
        new(2026, 7, 30, 12, 0, 0, TimeSpan.Zero);

    [AvaloniaTest]
    public void DungeonControl_RendersV10AnalyticsDashboard_EfficiencyBars_AndTrackingToggle()
    {
        var directory = CreateTestDirectory();
        try
        {
            var panel = CreatePanel(directory, "completed");
            var control = new DungeonControl { DataContext = panel };
            var window = new Window
            {
                Width = 1180,
                Height = 860,
                Content = control
            };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            control.Measure(new Size(1180, 860));
            control.Arrange(new Rect(0, 0, 1180, 860));
            Dispatcher.UIThread.RunJobs();

            control.FindControl<StackPanel>("DungeonV10AnalyticsSection").Should().NotBeNull();
            control.FindControl<ItemsControl>("DungeonEfficiencyList").Should().NotBeNull();
            control.FindControl<Avalonia.Controls.Primitives.ToggleButton>("DungeonTrackingToggle").Should().NotBeNull();

            panel.V10Analytics.TotalRuns.ValueText.Should().NotBe("0");
            panel.V10Analytics.TotalFame.ValueText.Should().NotBe("0");
            panel.V10Analytics.HasFastestRun.Should().BeTrue();
            panel.V10Analytics.EfficiencyEntries.Should().NotBeEmpty();

            panel.IsDungeonTrackingActive.Should().BeTrue();
            panel.TrackingToggleText.Should().Be(panel.Translations.TrackingIsActive);
            panel.TrackingToggleIcon.Should().Be("\uF205");
            panel.ToggleDungeonTrackingCommand.Execute(null);
            panel.IsDungeonTrackingActive.Should().BeFalse();
            panel.TrackingToggleText.Should().Be(panel.Translations.TrackingIsNotActive);
            panel.TrackingToggleIcon.Should().Be("\uF204");
            panel.ToggleDungeonTrackingCommand.Execute(null);
            panel.IsDungeonTrackingActive.Should().BeTrue();
            panel.TrackingToggleText.Should().Be(panel.Translations.TrackingIsActive);

            // Enchantment chips are Unknown, .0, .1, .2, .3, .4 (matching levels -1..4)
            panel.LevelFilters.Select(option => option.ToolTip)
                .Should().Equal(panel.Translations.Unknown, ".0", ".1", ".2", ".3", ".4");

            // Group Dungeon naming across tabs and translations
            panel.Translations.StandardDungeon.Should().Be("Group Dungeon");
            panel.ModeOptions.Select(o => o.Name).Should().Contain("Group Dungeon");
            panel.ModeOptions.Select(o => o.Name).Should().NotContain("Standard Dungeon");

            // Timer panel lives inside the top filter bar (not floating over Total favor)
            var topFilterCard = control.FindControl<Border>("DungeonTopFilterCard");
            var timerPanel = control.FindControl<Border>("DungeonTimerPanel");
            topFilterCard.Should().NotBeNull();
            timerPanel.Should().NotBeNull();
            timerPanel!.GetVisualAncestors().Should().Contain(topFilterCard);

            // Run efficiency progress bars use full-height DungeonEfficiencyBar styling
            Dispatcher.UIThread.RunJobs();
            var efficiencyBars = control.GetVisualDescendants()
                .OfType<ProgressBar>()
                .Where(bar => bar.Classes.Contains("DungeonEfficiencyBar"))
                .ToArray();
            efficiencyBars.Should().NotBeEmpty();
            efficiencyBars.Should().OnlyContain(bar => bar.Height >= 20);

            window.Close();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [AvaloniaTest]
    public void DungeonControl_SmallWindowUsesCompactFullWidthChestLayoutAndClampsSplitter()
    {
        var directory = CreateTestDirectory();
        try
        {
            var adapter = new DungeonFeatureAdapter(
                new DungeonHistoryStore(Path.Combine(directory, "DungeonRuns.json")),
                new DungeonPresentationSettings(false, 420),
                Now);
            var panel = new DungeonPanelViewModel(
                adapter,
                LoadTranslations(),
                "random-poi",
                Now,
                mapIndex => mapIndex);
            var control = new DungeonControl { DataContext = panel };
            var window = new Window
            {
                Width = 840,
                Height = 460,
                Content = control
            };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            try
            {
                control.Classes.Contains("Compact").Should().BeTrue();

                var root = control.FindControl<Grid>("DungeonRoot")!;
                root.RowDefinitions[2].MaxHeight.Should().BeApproximately(285, 2);

                var lootSection = control.GetVisualDescendants()
                    .OfType<Border>()
                    .Single(border => border.Name == "DungeonRunLootSection");
                Grid.GetRow(lootSection).Should().Be(1);
                Grid.GetColumn(lootSection).Should().Be(0);
                Grid.GetColumnSpan(lootSection).Should().Be(4);
                lootSection.Bounds.Width.Should().BeGreaterThan(700);

                // Expanding to wide viewport restores side-by-side 4-column layout
                window.Width = 1240;
                window.Height = 860;
                Dispatcher.UIThread.RunJobs();
                control.Classes.Contains("Compact").Should().BeFalse();
                Grid.GetRow(lootSection).Should().Be(0);
                Grid.GetColumn(lootSection).Should().Be(2);
                Grid.GetColumnSpan(lootSection).Should().Be(1);
            }
            finally
            {
                window.Close();
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void LiveCaptureReplay_AttributesChestLootWithNonZeroTotalValue_AndGroupDungeonName()
    {
        var directory = CreateTestDirectory();
        try
        {
            var t0 = new DateTimeOffset(2026, 11, 26, 20, 0, 0, TimeSpan.Zero);
            var dungeonGuid = Guid.NewGuid();
            var characterGuid = Guid.NewGuid();
            var interactGuid = Guid.NewGuid();
            var containerGuid = Guid.NewGuid();
            var adapter = new DungeonFeatureAdapter(
                new DungeonHistoryStore(Path.Combine(directory, "DungeonRuns.json")),
                new DungeonPresentationSettings(false, 125),
                t0);
            var itemCatalog = new ItemCatalog(
            [
                new ItemCatalogEntry(
                    2_000,
                    "T8_ARMOR_CLOTH_SET3",
                    new Dictionary<string, string> { ["en-US"] = "Elder's Druid Robe" },
                    8,
                    0,
                    "T8_ARMOR_CLOTH_SET3",
                    string.Empty,
                    string.Empty)
            ]);
            var mobCatalog = new MobCatalog(
            [
                new MobCatalogEntry("T8_MOB_RD_MORGANA", 8, 1000, "@MOB_T8_RD", string.Empty, "MORGANA")
            ]);
            adapter.SetItemCatalog(itemCatalog, t0);
            adapter.SetMobCatalog(mobCatalog, t0);

            var panel = new DungeonPanelViewModel(
                adapter,
                LoadTranslations(),
                fixtureMode: null,
                t0,
                mapIndex => mapIndex == "4312" ? "Glacierfall Pass" : mapIndex,
                uniqueName => itemCatalog.TryGet(uniqueName, out var entry) ? entry : null,
                v10MobCatalog: mobCatalog,
                v10UniqueItemNameResolver: idx => itemCatalog.TryGet(idx, out var entry) && entry is not null ? entry.UniqueName : $"ITEM_{idx}");

            var accumulator = new TrackingPacketAccumulator();
            accumulator.SetCurrentServer(AlbionServerLocation.America);

            // 1. Overworld join
            accumulator.Add(
                new ResponsePacket((short)OperationCodes.Join, new Dictionary<byte, object>
                {
                    [0] = 1L,
                    [1] = characterGuid.ToByteArray(),
                    [2] = "DungeonRunner",
                    [8] = "4312",
                    [54] = interactGuid.ToByteArray()
                }),
                t0,
                t0);

            // 2. Discover T8.2 Group Dungeon exit
            accumulator.Add(
                new EventPacket((short)EventCodes.NewRandomDungeonExit, new Dictionary<byte, object>
                {
                    [0] = 9001,
                    [1] = new[] { 100f, 200f },
                    [3] = "T8_MORGANA",
                    [4] = "BLACK_5",
                    [9] = 2,
                    [10] = false
                }),
                t0.AddSeconds(1),
                t0.AddSeconds(1));

            // 3. Select exit and enter dungeon
            accumulator.Add(
                new RequestPacket((short)OperationCodes.ExitEnterStart, new Dictionary<byte, object>
                {
                    [1] = 9001
                }),
                t0.AddSeconds(2),
                t0.AddSeconds(2));
            accumulator.Add(
                new ResponsePacket((short)OperationCodes.Join, new Dictionary<byte, object>
                {
                    [0] = 1L,
                    [1] = characterGuid.ToByteArray(),
                    [2] = "DungeonRunner",
                    [8] = $"@RANDOMDUNGEON@{dungeonGuid}",
                    [54] = interactGuid.ToByteArray(),
                    [64] = new[] { 101f, 199f },
                    [65] = "4312"
                }),
                t0.AddSeconds(4),
                t0.AddSeconds(4));

            // 4. Discover chest, open it, attach container, discover & loot item from chest
            accumulator.Add(
                new EventPacket((short)EventCodes.NewLootChest, new Dictionary<byte, object>
                {
                    [0] = 555,
                    [3] = "MORGANA_VETERAN_CHEST_RARE"
                }),
                t0.AddSeconds(10),
                t0.AddSeconds(10));
            accumulator.Add(
                new EventPacket((short)EventCodes.UpdateLootChest, new Dictionary<byte, object>
                {
                    [0] = 555,
                    [1] = 7,
                    [3] = characterGuid.ToByteArray()
                }),
                t0.AddSeconds(11),
                t0.AddSeconds(11));
            accumulator.Add(
                new EventPacket((short)EventCodes.AttachItemContainer, new Dictionary<byte, object>
                {
                    [0] = 555L,
                    [1] = containerGuid.ToByteArray(),
                    [3] = new[] { 7001L }
                }),
                t0.AddSeconds(12),
                t0.AddSeconds(12));
            accumulator.Add(
                new EventPacket((short)EventCodes.NewEquipmentItem, new Dictionary<byte, object>
                {
                    [0] = 7001L,
                    [1] = 2_000,
                    [2] = 1,
                    [4] = 264_000 * 10_000L
                }),
                t0.AddSeconds(12),
                t0.AddSeconds(12));
            accumulator.Add(
                new RequestPacket((short)OperationCodes.InventoryMoveItem, new Dictionary<byte, object>
                {
                    [0] = 0,
                    [1] = containerGuid.ToByteArray(),
                    [4] = interactGuid.ToByteArray()
                }),
                t0.AddSeconds(13),
                t0.AddSeconds(13));

            var snapshot = accumulator.CreateSnapshot(t0.AddSeconds(15)) with
            {
                CaptureStartedAt = t0
            };

            adapter.Apply(snapshot, t0.AddSeconds(15));
            panel.ApplyCaptureSnapshot(snapshot);
            panel.Refresh();

            var run = panel.RandomDungeonRuns.Should().ContainSingle().Subject;
            run.ContentDisplayName.Should().Be("Group Dungeon");
            run.TierDisplayText.Should().Be("T8");
            run.EnchantmentDisplayText.Should().Be(".2");
            run.ChestLootGroups.Should().ContainSingle();
            run.ChestLootGroups[0].TotalValue.Should().Be(264_000d);
            run.ChestLootGroups[0].TotalValueText.Should().Be("264K");
            run.ChestLootGroups[0].MostValuableItem.Should().NotBeNull();
            run.ChestLootGroups[0].MostValuableItem!.Name.Should().Be("Elder's Druid Robe");
            run.OtherLootGroup.Items.Should().BeEmpty();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void SwitchingModes_PreservesRestoredUnknownTierRuns_AndUnifiedAnalyticsSyncsDeletes()
    {
        var directory = CreateTestDirectory();
        try
        {
            var historyPath = Path.Combine(directory, "DungeonRuns.json");
            var t0 = new DateTimeOffset(2026, 11, 26, 20, 0, 0, TimeSpan.Zero);
            var historyStore = new DungeonHistoryStore(historyPath);
            var unknownTierGroupRun = new DungeonSessionRunSnapshot(
                [Guid.NewGuid()],
                DungeonSessionMapType.RandomDungeon,
                DungeonSessionMode.Standard,
                "4355",
                t0.AddHours(-2),
                DungeonSessionRunStatus.Done,
                [new DungeonSessionInterval(t0.AddHours(-2), t0.AddHours(-2).AddMinutes(20))],
                1_200,
                new DungeonSessionValues(1_200_000, 400_000, 80_000, 2_000, 600),
                -1,
                0,
                true,
                DungeonSessionFaction.Morgana,
                []);
            var soloRun = new DungeonSessionRunSnapshot(
                [Guid.NewGuid()],
                DungeonSessionMapType.RandomDungeon,
                DungeonSessionMode.Solo,
                "4355",
                t0.AddHours(-1),
                DungeonSessionRunStatus.Done,
                [new DungeonSessionInterval(t0.AddHours(-1), t0.AddHours(-1).AddMinutes(10))],
                600,
                new DungeonSessionValues(250_000, 100_000, 25_000, 150, 40),
                8,
                1,
                true,
                DungeonSessionFaction.Keeper,
                []);
            historyStore.Save(new DungeonSessionSnapshot(
                [unknownTierGroupRun, soloRun],
                null,
                false,
                null,
                t0));

            bool? persistedTrackingState = null;
            var adapter = new DungeonFeatureAdapter(
                new DungeonHistoryStore(historyPath),
                new DungeonPresentationSettings(false, 125),
                t0);
            var panel = new DungeonPanelViewModel(
                adapter,
                LoadTranslations(),
                fixtureMode: null,
                t0,
                mapIndex => mapIndex,
                onTrackingActiveChanged: state => persistedTrackingState = state);

            // Initial Total Overview shows both runs (including Tier=-1 loaded as 0)
            panel.DungeonHistoryRuns.Should().HaveCount(2);
            panel.V10Analytics.TotalRuns.ValueText.Should().Be("2");

            // Switch to Group Dungeon -> shows the unknown-tier Group Dungeon run!
            panel.SelectedMode = panel.ModeOptions.Single(o => o.Value == DungeonSessionMode.Standard);
            panel.DungeonHistoryRuns.Should().ContainSingle();
            panel.DungeonHistoryRuns[0].ContentDisplayName.Should().Be("Group Dungeon");

            // Switch to Solo Dungeon -> shows the Solo Dungeon run!
            panel.SelectedMode = panel.ModeOptions.Single(o => o.Value == DungeonSessionMode.Solo);
            panel.DungeonHistoryRuns.Should().ContainSingle();
            panel.DungeonHistoryRuns[0].ContentDisplayName.Should().Be("Solo Dungeon");

            // Switch back to Total Overview -> BOTH runs must still be visible!
            panel.SelectedMode = panel.ModeOptions.Single(o => o.Value == DungeonSessionMode.Unknown);
            panel.DungeonHistoryRuns.Should().HaveCount(2);
            panel.V10Analytics.TotalRuns.ValueText.Should().Be("2");

            // Tracking toggle updates both adapter and persistence callback
            panel.ToggleDungeonTrackingCommand.Execute(null);
            panel.IsDungeonTrackingActive.Should().BeFalse();
            adapter.IsTrackingActive.Should().BeFalse();
            persistedTrackingState.Should().BeFalse();

            // Re-enable tracking and replay a live run -> analytics keeps historical runs + new live run
            panel.ToggleDungeonTrackingCommand.Execute(null);
            persistedTrackingState.Should().BeTrue();
            var liveGuid = Guid.NewGuid();
            var accumulator = new TrackingPacketAccumulator();
            accumulator.SetCurrentServer(AlbionServerLocation.America);
            accumulator.Add(new ResponsePacket((short)OperationCodes.Join, new Dictionary<byte, object>
            {
                [2] = "Runner",
                [8] = "4355"
            }), t0, t0);
            accumulator.Add(new ResponsePacket((short)OperationCodes.Join, new Dictionary<byte, object>
            {
                [2] = "Runner",
                [8] = $"@RANDOMDUNGEON@{liveGuid}",
                [65] = "4355"
            }), t0.AddSeconds(5), t0.AddSeconds(5));
            accumulator.Add(new EventPacket((short)EventCodes.NewLootChest, new Dictionary<byte, object>
            {
                [0] = 42,
                [3] = "MORGANA_VETERAN_CHEST_STANDARD"
            }), t0.AddSeconds(10), t0.AddSeconds(10));
            var snap = accumulator.CreateSnapshot(t0.AddSeconds(15)) with { CaptureStartedAt = t0 };
            adapter.Apply(snap, t0.AddSeconds(15));
            panel.ApplyCaptureSnapshot(snap);
            panel.Refresh();

            panel.DungeonHistoryRuns.Should().HaveCount(3);
            panel.V10Analytics.TotalRuns.ValueText.Should().Be("3");

            // Resetting all dungeons clears BOTH legacy history AND v10 host analytics
            panel.DeleteConfirmed(DungeonRunDeleteScope.All);
            panel.DungeonHistoryRuns.Should().BeEmpty();
            panel.V10TrackedRunsCount.Should().Be(0);
            panel.V10Analytics.TotalRuns.ValueText.Should().Be("0");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [AvaloniaTest]
    public void ModernRunCard_ConfinesBannerToFirstColumn_AndRendersChestsMetricsAndCombatEvents()
    {
        var directory = CreateTestDirectory();
        try
        {
            var panel = CreatePanel(directory, "random-poi");
            var control = new DungeonControl { DataContext = panel };
            var window = new Window
            {
                Width = 1180,
                Height = 860,
                Content = control
            };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            try
            {
                var row = panel.RandomDungeonRuns.Should().ContainSingle().Subject;
                row.ContentDisplayName.Should().Be(panel.Translations.SoloDungeon);
                row.ContentIconUri.Should().EndWith("MiniMapMarker/solo_dungeon.png");
                row.ShowTierBadge.Should().BeTrue();
                row.TierDisplayText.Should().Be("T6");
                row.ShowEnchantmentBadge.Should().BeTrue();
                row.EnchantmentDisplayText.Should().Be(".4");
                row.PartySize.Should().Be(1);

                row.PerformanceMetrics.Select(metric => metric.Label).Should().ContainInOrder(
                    panel.Translations.Fame,
                    panel.Translations.ReSpec,
                    panel.Translations.Silver,
                    panel.Translations.TotalValue,
                    panel.Translations.Might,
                    panel.Translations.Favor);

                // random-poi has 3 chests + 1 Other Loot group = 4 groups total -> 3 displayed initially + toggle
                row.ChestLootGroups.Should().HaveCount(3);
                row.AllLootGroups.Should().HaveCount(4);
                row.DisplayedLootGroups.Should().HaveCount(3);
                row.ShowAdditionalChestsToggle.Should().BeTrue();
                row.HiddenChestCount.Should().Be(1);
                row.ToggleAdditionalChestsCommand.Execute(null);
                row.DisplayedLootGroups.Should().HaveCount(4);

                row.CombatEvents.Should().ContainSingle();
                row.CombatEvents[0].DiedName.Should().Be("Fixture Invader");
                row.CombatEvents[0].KilledBy.Should().Be("Fixture Player");
                row.CombatEvents[0].IsOpponentDead.Should().BeTrue();

                var banner = control.GetVisualDescendants()
                    .OfType<Border>()
                    .Single(candidate => candidate.Name == "DungeonFactionBanner"
                        && ReferenceEquals(candidate.DataContext, row));
                Grid.GetColumn(banner).Should().Be(0);
                banner.Bounds.Width.Should().Be(220);
                banner.Background.Should().BeAssignableTo<IImageBrush>()
                    .Which.Stretch.Should().Be(Stretch.UniformToFill);

                // Expansion state survives refresh
                row.OtherLootGroup.ToggleAdditionalItemsCommand.Execute(null);
                row.OtherLootGroup.IsExpanded.Should().BeTrue();
                panel.Refresh();
                var refreshed = panel.RandomDungeonRuns.Should().ContainSingle().Subject;
                refreshed.AreAdditionalChestsVisible.Should().BeTrue();
                refreshed.OtherLootGroup.IsExpanded.Should().BeTrue();
            }
            finally
            {
                window.Close();
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void ModernRunCard_ActiveRun_UsesYellowBorderHighlight()
    {
        var directory = CreateTestDirectory();
        try
        {
            var panel = CreatePanel(directory, "active");
            var row = panel.RandomDungeonRuns.Should().ContainSingle().Subject;

            row.IsActive.Should().BeTrue();
            row.CardBorderThickness.Should().Be(new Thickness(2));
            row.CardBorderBrush.Should().BeAssignableTo<ISolidColorBrush>()
                .Which.Color.Should().Be(Color.Parse("#F6C96A"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void LiveCaptureReplay_TracksV10DungeonRun_AndComputesPeriodAnalytics()
    {
        var directory = CreateTestDirectory();
        try
        {
            var t0 = new DateTimeOffset(2026, 11, 26, 20, 0, 0, TimeSpan.Zero);
            var dungeonGuid = Guid.NewGuid();
            var panel = CreatePanel(
                directory,
                fixture: null,
                clusterResolver: ev =>
                {
                    var idx = ev.JoinMapIndex ?? ev.Location?.Index ?? string.Empty;
                    if (idx.Contains("RANDOMDUNGEON", StringComparison.OrdinalIgnoreCase))
                    {
                        return new CurrentDungeonCaptureZoneResolution(
                            CurrentDungeonMapType.RandomDungeon,
                            dungeonGuid,
                            "4001",
                            "4001",
                            "@RANDOMDUNGEON_SOLO_T6",
                            "RANDOMDUNGEON_SOLO_T6",
                            "SOLO_UNDEAD_T6",
                            "SOLO_UNDEAD_T6",
                            "RANDOM_DUNGEON_SOLO",
                            CurrentDungeonMistsRarity.Unknown,
                            CurrentDungeonTier.T6,
                            CurrentDungeonTier.Unknown);
                    }

                    return new CurrentDungeonCaptureZoneResolution(
                        CurrentDungeonMapType.Unknown,
                        null,
                        "4001",
                        "4001",
                        "4001",
                        string.Empty,
                        "Mardale",
                        "Mardale",
                        "OPENWORLD",
                        CurrentDungeonMistsRarity.Unknown,
                        CurrentDungeonTier.T6,
                        CurrentDungeonTier.Unknown);
                });

            var accumulator = new TrackingPacketAccumulator();
            accumulator.SetCurrentServer(AlbionServerLocation.Europe);

            // 1. Join overworld
            accumulator.Add(
                new ResponsePacket((short)OperationCodes.Join, new Dictionary<byte, object>
                {
                    [2] = "DungeonRunner",
                    [8] = "4001"
                }),
                t0,
                t0);

            // 2. Discover solo dungeon exit
            accumulator.Add(
                new EventPacket((short)EventCodes.NewRandomDungeonExit, new Dictionary<byte, object>
                {
                    [0] = 777,
                    [1] = new[] { 10f, 20f },
                    [3] = "SOLO_UNDEAD_EXIT",
                    [5] = "SOLO",
                    [8] = (byte)1,
                    [9] = false
                }),
                t0.AddSeconds(1),
                t0.AddSeconds(1));

            // 3. Enter dungeon
            accumulator.Add(
                new ResponsePacket((short)OperationCodes.Join, new Dictionary<byte, object>
                {
                    [2] = "DungeonRunner",
                    [8] = "@RANDOMDUNGEON_SOLO_T6",
                    [53] = dungeonGuid.ToByteArray()
                }),
                t0.AddSeconds(5),
                t0.AddSeconds(5));

            // 4. Gain Fame inside dungeon
            accumulator.Add(
                new EventPacket((short)EventCodes.UpdateFame, new Dictionary<byte, object>
                {
                    [2] = 45_000L * 10_000L
                }),
                t0.AddSeconds(35),
                t0.AddSeconds(35));

            var snapshot = accumulator.CreateSnapshot(t0.AddSeconds(40)) with
            {
                CaptureStartedAt = t0
            };

            var replay = panel.ApplyCaptureSnapshot(snapshot);
            replay.ProcessedDashboardDungeonEventCount.Should().BeGreaterThanOrEqualTo(2);
            panel.V10TrackedRunsCount.Should().BeGreaterThanOrEqualTo(1);
            panel.V10Analytics.TotalRuns.ValueText.Should().NotBe("0");
            panel.DungeonHistoryRuns.Should().NotBeEmpty();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void TodayFilter_AcrossUtcMidnight_KeepsAnalyticsAndContentRunsInParity()
    {
        var directory = CreateTestDirectory();
        try
        {
            var historyPath = Path.Combine(directory, "DungeonRuns.json");
            var nowAfterUtcMidnight = new DateTimeOffset(
                2026, 12, 10, 1, 17, 23, TimeSpan.Zero);
            var run1 = new DungeonSessionRunSnapshot(
                [Guid.NewGuid()],
                DungeonSessionMapType.RandomDungeon,
                DungeonSessionMode.Standard,
                "4355",
                new DateTimeOffset(2026, 12, 9, 23, 33, 55, TimeSpan.Zero),
                DungeonSessionRunStatus.Done,
                [new DungeonSessionInterval(
                    new DateTimeOffset(2026, 12, 9, 23, 33, 55, TimeSpan.Zero),
                    new DateTimeOffset(2026, 12, 9, 23, 55, 0, TimeSpan.Zero))],
                1_265,
                new DungeonSessionValues(2_000_000, 800_000, 100_000, 4_000, 1_000),
                8,
                0,
                true,
                DungeonSessionFaction.Morgana,
                []);
            var run2 = new DungeonSessionRunSnapshot(
                [Guid.NewGuid()],
                DungeonSessionMapType.RandomDungeon,
                DungeonSessionMode.Standard,
                "4355",
                new DateTimeOffset(2026, 12, 9, 17, 55, 19, TimeSpan.Zero),
                DungeonSessionRunStatus.Done,
                [new DungeonSessionInterval(
                    new DateTimeOffset(2026, 12, 9, 17, 55, 19, TimeSpan.Zero),
                    new DateTimeOffset(2026, 12, 9, 18, 15, 19, TimeSpan.Zero))],
                1_200,
                new DungeonSessionValues(2_500_000, 900_000, 120_000, 5_000, 1_200),
                7,
                4,
                true,
                DungeonSessionFaction.Keeper,
                []);
            var olderRun = new DungeonSessionRunSnapshot(
                [Guid.NewGuid()],
                DungeonSessionMapType.RandomDungeon,
                DungeonSessionMode.Standard,
                "4355",
                new DateTimeOffset(2026, 12, 5, 14, 35, 35, TimeSpan.Zero),
                DungeonSessionRunStatus.Done,
                [new DungeonSessionInterval(
                    new DateTimeOffset(2026, 12, 5, 14, 35, 35, TimeSpan.Zero),
                    new DateTimeOffset(2026, 12, 5, 14, 55, 35, TimeSpan.Zero))],
                1_200,
                new DungeonSessionValues(1_000_000, 300_000, 50_000, 1_000, 300),
                6,
                0,
                true,
                DungeonSessionFaction.Undead,
                []);

            new DungeonHistoryStore(historyPath).Save(new DungeonSessionSnapshot(
                [run1, run2, olderRun],
                null,
                false,
                null,
                nowAfterUtcMidnight));

            var adapter = new DungeonFeatureAdapter(
                new DungeonHistoryStore(historyPath),
                new DungeonPresentationSettings(false, 125),
                nowAfterUtcMidnight);
            var panel = new DungeonPanelViewModel(
                adapter,
                LoadTranslations(),
                fixtureMode: null,
                nowAfterUtcMidnight,
                mapIndex => mapIndex,
                nowProvider: () => nowAfterUtcMidnight);

            panel.SelectedMode = panel.ModeOptions.Single(o => o.Value == DungeonSessionMode.Standard);
            panel.SelectedTime = panel.TimeOptions.Single(o => o.Value == DungeonStatisticsTimeRange.Today);

            panel.V10Analytics.TotalRuns.ValueText.Should().Be("2");
            panel.EnteredText.Should().Be("2");
            panel.DungeonHistoryRuns.Should().HaveCount(2);
            panel.RandomDungeonRuns.Should().HaveCount(2);
            panel.DungeonHistoryRuns.Select(r => r.TierDisplayText).Should().Equal("T8", "T7");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task V10OnlyRuns_AppearInContentRuns_AndSupportSelectionAndDeletion()
    {
        var directory = CreateTestDirectory();
        try
        {
            var now = new DateTimeOffset(2026, 12, 10, 1, 17, 23, TimeSpan.Zero);
            var v10StorePath = Path.Combine(directory, "Dungeons-v10.json");
            var v10Run = new CurrentDungeonRunRecord
            {
                Mode = CurrentDungeonMode.Standard,
                MapType = CurrentDungeonMapType.RandomDungeon,
                MainMapIndex = "4355",
                GuidList = [Guid.NewGuid()],
                Tier = CurrentDungeonTier.T7,
                Level = 4,
                Faction = CurrentDungeonFaction.Morgana,
                EnterDungeonFirstTimeUtc = new DateTime(2026, 12, 9, 19, 13, 58, DateTimeKind.Utc),
                TotalRunTimeInSeconds = 1_087,
                PartySize = 5,
                Status = CurrentDungeonStatus.Done,
                Fame = 2_790_000,
                ReSpec = 950_000,
                Silver = 120_000
            };
            var store = new CurrentDungeonStore(v10StorePath);
            store.Save([v10Run]).Should().Be(CurrentDungeonSaveStatus.Saved);

            var adapter = new DungeonFeatureAdapter(
                new DungeonHistoryStore(Path.Combine(directory, "DungeonRuns.json")),
                new DungeonPresentationSettings(false, 125),
                now);
            var panel = new DungeonPanelViewModel(
                adapter,
                LoadTranslations(),
                fixtureMode: null,
                now,
                mapIndex => mapIndex == "4355" ? "Glacierfall Cross" : mapIndex,
                nowProvider: () => now);

            await panel.InitializeV10StoreAsync(v10StorePath, now.UtcDateTime);
            panel.SelectedMode = panel.ModeOptions.Single(o => o.Value == DungeonSessionMode.Standard);
            panel.SelectedTime = panel.TimeOptions.Single(o => o.Value == DungeonStatisticsTimeRange.Today);

            panel.V10Analytics.TotalRuns.ValueText.Should().Be("1");
            var row = panel.DungeonHistoryRuns.Should().ContainSingle().Subject;
            row.ContentDisplayName.Should().Be("Group Dungeon");
            row.TierDisplayText.Should().Be("T7");
            row.EnchantmentDisplayText.Should().Be(".4");
            row.MapName.Should().Be("Glacierfall Cross");
            row.PartySize.Should().Be(5);

            row.IsSelected = true;
            panel.CanDeleteSelected.Should().BeTrue();
            panel.DeleteConfirmed(DungeonRunDeleteScope.Selected);

            panel.V10Analytics.TotalRuns.ValueText.Should().Be("0");
            panel.DungeonHistoryRuns.Should().BeEmpty();
            panel.CanDeleteSelected.Should().BeFalse();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static DungeonPanelViewModel CreatePanel(
        string directory,
        string? fixture,
        Func<TrackingDashboardDungeonEvent, CurrentDungeonCaptureZoneResolution?>? clusterResolver = null)
    {
        var adapter = new DungeonFeatureAdapter(
            new DungeonHistoryStore(Path.Combine(directory, "DungeonRuns.json")),
            new DungeonPresentationSettings(false, 125),
            Now);
        return new DungeonPanelViewModel(
            adapter,
            LoadTranslations(),
            fixture,
            Now,
            mapIndex => mapIndex == "4001" ? "Mardale" : mapIndex,
            v10ClusterResolver: clusterResolver);
    }

    private static DashboardTranslations LoadTranslations()
    {
        var path = Path.GetFullPath(
            Path.Combine(
                TestContext.CurrentContext.TestDirectory,
                "..",
                "..",
                "..",
                "..",
                "StatisticsAnalysisTool",
                "Localization",
                "localization.json"));
        using var stream = File.OpenRead(path);
        return DashboardTranslations.Load(stream, "en-US");
    }

    private static string CreateTestDirectory()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            $"dungeon-v10-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        return directory;
    }
}
