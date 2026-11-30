using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Threading;
using FluentAssertions;
using LiveChartsCore.Defaults;
using LiveChartsCore.Measure;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Avalonia;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Gathering;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.LinuxDesktop;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;
using StatisticsAnalysisTool.Network.Tracking;
using GatheringChartValueType = StatisticsAnalysisTool.ApplicationCore.Gathering.GatheringChartValueType;

namespace StatisticsAnalysisTool.Network.Tests.LinuxDesktop;

[TestFixture]
public sealed class GatheringV10HeadlessTests
{
    [AvaloniaTest]
    public void GatheringControl_RendersAllSevenV10Tabs_Charts_Rankings_And_Toggle()
    {
        var translations = LoadTranslations();
        var nowUtc = new DateTime(2026, 11, 26, 18, 0, 0, DateTimeKind.Utc);
        var panel = new GatheringPanelViewModel(
            translations,
            utcNow: () => nowUtc,
            timeZone: TimeZoneInfo.Utc);

        panel.SetCatalogs(CreateTestItemCatalog(), CreateTestWorldCatalog());
        panel.ApplyHostSnapshot(CreateRichHostSnapshot(nowUtc), nowUtc);

        var control = new GatheringControl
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

            var tabs = control.FindControl<TabControl>("GatheringInnerTabs");
            tabs.Should().NotBeNull();
            tabs!.ItemCount.Should().Be(7);

            // Top activation toggle
            panel.IsGatheringActive.Should().BeTrue();
            panel.ToggleGatheringActiveCommand.Execute(null);
            panel.IsGatheringActive.Should().BeFalse();
            panel.ToggleGatheringActiveCommand.Execute(null);
            panel.IsGatheringActive.Should().BeTrue();

            // Tab 1 (Generally) KPIs & detail cards
            // Wood: 10 + 3 + 2 = 15 @ 1,000 = 15,000
            // Ore: 8 + 2 + 2 = 12 @ 4,000 = 48,000
            // Fishing: 2 @ 15,000 = 30,000
            // Total resources = 29, Total value = 93,000
            panel.TotalResourcesText.Should().Be("29");
            panel.TotalValueText.Should().Be("93,000");
            panel.UniqueResourceTypesCountText.Should().Be("3");
            panel.TotalGatheringProcessesText.Should().Be("9");
            panel.BestResourceName.Should().Be("Elder's Titanium Ore");
            panel.MostGatheredName.Should().Be("Master's Bloodoak Logs");
            panel.BestMapName.Should().Be("Fort Sterling Highlands");

            // 3 LiveChartsCore charts
            control.FindControl<PieChart>("GatheringValueByTypePieChart").Should().NotBeNull();
            control.FindControl<CartesianChart>("GatheringActivityChart").Should().NotBeNull();
            control.FindControl<PieChart>("GatheringActivityByLocationPieChart").Should().NotBeNull();

            panel.ResourceValueByTypeSeries.Should().HaveCount(3);
            panel.ActivityByLocationSeries.Should().HaveCount(2);
            panel.ActivitySeries.Should().HaveCount(6);

            // Switch chart value mode to Silver Value & uncheck Fishing
            panel.SelectedChartValueType = panel.ChartValueTypes.Single(x =>
                x.ValueType == GatheringChartValueType.ResourceSilverValue);
            panel.ChartSeriesFilters.Single(x => x.ResourceType == GatheringResourceType.Fishing).IsSelected = false;
            Dispatcher.UIThread.RunJobs();
            panel.ActivitySeries.Should().HaveCount(5);

            // Summary tables
            panel.ResourceTypeSummaries.Should().HaveCount(3);
            panel.ResourceTypeSummaries[0].ResourceType.Should().Be(GatheringResourceType.Ore);
            panel.TopGatheredResources.Should().HaveCount(3);
            panel.RecentGatherings.Should().HaveCount(3);

            // Tabs 2..7: Wood, Ore, Fishing
            tabs.SelectedIndex = 1; // Wood
            Dispatcher.UIThread.RunJobs();
            panel.WoodTab.TotalAmountText.Should().Be("15");
            panel.WoodTab.TotalValueText.Should().Be("15,000");
            panel.WoodTab.Rows.Should().HaveCount(1);

            tabs.SelectedIndex = 3; // Ore
            Dispatcher.UIThread.RunJobs();
            panel.OreTab.TotalAmountText.Should().Be("12");
            panel.OreTab.TotalValueText.Should().Be("48,000");
            panel.OreTab.Rows.Should().HaveCount(1);

            tabs.SelectedIndex = 6; // Fishing
            Dispatcher.UIThread.RunJobs();
            panel.FishingTab.TotalAmountText.Should().Be("2");
            panel.FishingTab.TotalValueText.Should().Be("30,000");
            panel.FishingTab.Rows.Should().HaveCount(1);
        }
        finally
        {
            window.Close();
            panel.Dispose();
        }
    }

    [AvaloniaTest]
    public void GatheringControl_SkipsUnchangedChartRebuilds_AndDisablesChartAnimations()
    {
        var nowUtc = new DateTime(2026, 11, 26, 18, 0, 0, DateTimeKind.Utc);
        var panel = new GatheringPanelViewModel(
            LoadTranslations(),
            utcNow: () => nowUtc,
            timeZone: TimeZoneInfo.Utc);

        var snapshot = CreateRichHostSnapshot(nowUtc);
        panel.SetCatalogs(CreateTestItemCatalog(), CreateTestWorldCatalog());
        panel.ApplyHostSnapshot(snapshot, nowUtc);

        var control = new GatheringControl { DataContext = panel };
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

            var valuePieChart = control.FindControl<PieChart>("GatheringValueByTypePieChart")!;
            var activityChart = control.FindControl<CartesianChart>("GatheringActivityChart")!;
            var locationPieChart = control.FindControl<PieChart>("GatheringActivityByLocationPieChart")!;

            valuePieChart.AnimationsSpeed.Should().Be(TimeSpan.FromMilliseconds(250));
            locationPieChart.AnimationsSpeed.Should().Be(TimeSpan.FromMilliseconds(250));
            activityChart.AnimationsSpeed.Should().Be(TimeSpan.Zero);
            activityChart.TooltipPosition.Should().Be(TooltipPosition.Right);

            panel.ResourceValueByTypeSeries
                .OfType<PieSeries<ObservableValue>>()
                .Should().HaveCount(3)
                .And.OnlyContain(series => series.HoverPushout == 6);
            panel.ActivityByLocationSeries
                .OfType<PieSeries<ObservableValue>>()
                .Should().HaveCount(2)
                .And.OnlyContain(series => series.HoverPushout == 6);

            var valuePieChanges = 0;
            var activityChanges = 0;
            var locationPieChanges = 0;
            panel.ResourceValueByTypeSeries.CollectionChanged += (_, _) => valuePieChanges++;
            panel.ActivitySeries.CollectionChanged += (_, _) => activityChanges++;
            panel.ActivityByLocationSeries.CollectionChanged += (_, _) => locationPieChanges++;
            var axesBefore = panel.ActivityXAxes;

            panel.ApplyHostSnapshot(snapshot, nowUtc);
            Dispatcher.UIThread.RunJobs();

            valuePieChanges.Should().Be(0);
            activityChanges.Should().Be(0);
            locationPieChanges.Should().Be(0);
            panel.ActivityXAxes.Should().BeSameAs(axesBefore);

            // Live update with same slice keys should update ObservableValue in place (0 collection rebuilds -> no blinking)
            var updatedRows = snapshot.Rows.ToList();
            updatedRows.Add(new GatheringSessionRow
            {
                Timestamp = nowUtc.AddMinutes(-5).Ticks,
                SessionId = snapshot.Rows[0].SessionId,
                CharacterName = "Gatherer",
                UniqueItemName = "T6_WOOD",
                GainedStandardAmount = 4,
                GainedBonusAmount = 0,
                GainedPremiumBonusAmount = 0,
                GainedFame = 400,
                MiningProcesses = 1,
                ClusterIndex = "2001",
                MapType = GatheringMapType.Unknown,
                HasBeenFished = false,
                EstimatedMarketValueInternal = 2_000L * 10_000L
            });
            var updatedSnapshot = snapshot with { Rows = updatedRows };
            panel.ApplyHostSnapshot(updatedSnapshot, nowUtc);
            Dispatcher.UIThread.RunJobs();

            valuePieChanges.Should().Be(0);
            locationPieChanges.Should().Be(0);
        }
        finally
        {
            window.Close();
            panel.Dispose();
        }
    }

    [Test]
    public async Task GatheringPanelViewModel_InitializesDurableStore_SelectsAndDeletesClosedSession()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"albion-gather-v10-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var nowUtc = new DateTime(2026, 11, 26, 18, 0, 0, DateTimeKind.Utc);
            var closedId = Guid.NewGuid();
            var row = new GatheringSessionRow
            {
                Timestamp = nowUtc.AddHours(-1).Ticks,
                SessionId = closedId,
                CharacterName = "Gatherer",
                UniqueItemName = "T6_WOOD",
                GainedStandardAmount = 10,
                GainedBonusAmount = 2,
                GainedPremiumBonusAmount = 3,
                GainedFame = 300,
                MiningProcesses = 4,
                ClusterIndex = "2001",
                MapType = GatheringMapType.Unknown,
                HasBeenFished = false,
                EstimatedMarketValueInternal = 2_000L * 10_000L
            };

            var closedSession = new CharacterTrackingSession(
                closedId,
                nowUtc.AddHours(-2),
                "Gatherer",
                AlbionServerLocation.America,
                nowUtc.AddMinutes(-30));

            var store = new GatheringSessionRecordStore(tempDir, AlbionServerLocation.America);
            var commit = await store.CommitAsync(
                [row],
                new GatheringReplayStorageState
                {
                    Revision = Guid.NewGuid(),
                    Server = AlbionServerLocation.America,
                    Replay = new GatheringSessionReplayCheckpoint(
                        null, 0, 0, 0, [closedSession], null, 0, 0, false, false),
                    RowProofs = [new GatheringRowProof(Guid.NewGuid(), null, true, null, 0)]
                },
                Guid.Empty);
            commit.Succeeded.Should().BeTrue();

            using var panel = new GatheringPanelViewModel(
                LoadTranslations(),
                utcNow: () => nowUtc,
                timeZone: TimeZoneInfo.Utc);
            panel.SetCatalogs(CreateTestItemCatalog(), CreateTestWorldCatalog());

            await panel.InitializeHostAsync(AlbionServerLocation.America, tempDir);

            panel.TotalResourcesText.Should().Be("15");
            panel.TotalValueText.Should().Be("30,000");
            panel.SessionFilters.Should().HaveCount(2);
            var closedFilter = panel.SessionFilters.Single(x => x.SessionId == closedId);
            closedFilter.CanDelete.Should().BeTrue();

            await panel.SelectSessionAsync(closedId);
            panel.SelectedSessionFilter!.SessionId.Should().Be(closedId);
            panel.CanDeleteSelectedSession.Should().BeTrue();

            await panel.DeleteSelectedSessionAsync();
            panel.SessionFilters.Should().HaveCount(1);
            panel.TotalResourcesText.Should().Be("0");
            panel.TotalValueText.Should().Be("0");
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static GatheringSessionHostSnapshot CreateRichHostSnapshot(DateTime nowUtc)
    {
        var sessionId = Guid.NewGuid();
        var session = new CharacterTrackingSession(
            sessionId,
            nowUtc.AddHours(-2),
            "Gatherer",
            AlbionServerLocation.America,
            null);

        var rows = new List<GatheringSessionRow>
        {
            new()
            {
                Timestamp = nowUtc.AddMinutes(-45).Ticks,
                SessionId = sessionId,
                CharacterName = "Gatherer",
                UniqueItemName = "T6_WOOD",
                GainedStandardAmount = 10,
                GainedBonusAmount = 3,
                GainedPremiumBonusAmount = 2,
                GainedFame = 450,
                MiningProcesses = 5,
                ClusterIndex = "2001",
                MapType = GatheringMapType.Unknown,
                HasBeenFished = false,
                EstimatedMarketValueInternal = 1_000L * 10_000L
            },
            new()
            {
                Timestamp = nowUtc.AddMinutes(-25).Ticks,
                SessionId = sessionId,
                CharacterName = "Gatherer",
                UniqueItemName = "T8_ORE",
                GainedStandardAmount = 8,
                GainedBonusAmount = 2,
                GainedPremiumBonusAmount = 2,
                GainedFame = 1_200,
                MiningProcesses = 3,
                ClusterIndex = "2002",
                MapType = GatheringMapType.Unknown,
                HasBeenFished = false,
                EstimatedMarketValueInternal = 4_000L * 10_000L
            },
            new()
            {
                Timestamp = nowUtc.AddMinutes(-10).Ticks,
                SessionId = sessionId,
                CharacterName = "Gatherer",
                UniqueItemName = "T7_FISH_FRESHWATER_ALL_RARE",
                GainedStandardAmount = 2,
                GainedBonusAmount = 0,
                GainedPremiumBonusAmount = 0,
                GainedFame = 900,
                MiningProcesses = 0,
                ClusterIndex = "2001",
                MapType = GatheringMapType.Unknown,
                HasBeenFished = true,
                EstimatedMarketValueInternal = 15_000L * 10_000L
            }
        };

        return new GatheringSessionHostSnapshot(
            rows,
            [
                new GatheringSessionChoice(null, string.Empty, null, null, false, false),
                new GatheringSessionChoice(sessionId, "Gatherer", session.StartedAtUtc, null, true, false)
            ],
            null,
            session,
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
                201,
                "T6_WOOD",
                new Dictionary<string, string> { ["EN-US"] = "Master's Bloodoak Logs" },
                6,
                0,
                string.Empty,
                "wood",
                "wood"),
            new ItemCatalogEntry(
                202,
                "T8_ORE",
                new Dictionary<string, string> { ["EN-US"] = "Elder's Titanium Ore" },
                8,
                0,
                string.Empty,
                "ore",
                "ore"),
            new ItemCatalogEntry(
                203,
                "T7_FISH_FRESHWATER_ALL_RARE",
                new Dictionary<string, string> { ["EN-US"] = "Deadwater Eel" },
                7,
                0,
                string.Empty,
                "fish",
                "fish")
        ]);
    }

    private static WorldCatalog CreateTestWorldCatalog()
    {
        return new WorldCatalog(
        [
            new WorldCatalogEntry("2001", "Lymhurst Forest", "OPENPVP_YELLOW", string.Empty, "true", string.Empty, []),
            new WorldCatalogEntry("2002", "Fort Sterling Highlands", "OPENPVP_BLACK_2", string.Empty, "true", string.Empty, [])
        ]);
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
