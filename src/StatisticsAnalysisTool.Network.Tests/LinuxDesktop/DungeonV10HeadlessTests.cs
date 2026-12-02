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
            control.Measure(new Size(1180, 860));
            control.Arrange(new Rect(0, 0, 1180, 860));

            control.FindControl<StackPanel>("DungeonV10AnalyticsSection").Should().NotBeNull();
            control.FindControl<ItemsControl>("DungeonEfficiencyList").Should().NotBeNull();
            control.FindControl<Avalonia.Controls.Primitives.ToggleButton>("DungeonTrackingToggle").Should().NotBeNull();

            panel.V10Analytics.TotalRuns.ValueText.Should().NotBe("0");
            panel.V10Analytics.TotalFame.ValueText.Should().NotBe("0");
            panel.V10Analytics.HasFastestRun.Should().BeTrue();
            panel.V10Analytics.EfficiencyEntries.Should().NotBeEmpty();

            panel.IsDungeonTrackingActive.Should().BeTrue();
            panel.ToggleDungeonTrackingCommand.Execute(null);
            panel.IsDungeonTrackingActive.Should().BeFalse();

            window.Close();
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
                banner.Background.Should().BeOfType<ImageBrush>()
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
            row.CardBorderBrush.Should().BeOfType<SolidColorBrush>()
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
