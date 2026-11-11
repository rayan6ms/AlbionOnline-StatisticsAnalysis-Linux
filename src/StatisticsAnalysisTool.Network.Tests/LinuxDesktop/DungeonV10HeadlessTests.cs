using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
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
