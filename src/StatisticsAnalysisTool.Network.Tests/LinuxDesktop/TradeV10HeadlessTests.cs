using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.NUnit;
using Avalonia.VisualTree;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.ApplicationCore.Trade;
using StatisticsAnalysisTool.LinuxDesktop;
using StatisticsAnalysisTool.LinuxDesktop.Services;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;
using StatisticsAnalysisTool.Network;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.LinuxDesktop;

[TestFixture]
public class TradeV10HeadlessTests
{
    [AvaloniaTest]
    public async Task TradeControl_RendersV10LocationsTab_TimePresets_MultiSelectChips_AndPeriodComparison()
    {
        var directory = CreateTestDirectory();
        try
        {
            var observedAt = new DateTimeOffset(2026, 7, 30, 12, 0, 0, TimeSpan.Zero);
            var translations = LoadTranslations();
            var storePath = Path.Combine(directory, "Trades.json");
            await new TradeRecordStore(storePath).SaveAsync(
                TradeFixtureData.CreateRecords("populated", observedAt));
            var adapter = await TradeFeatureAdapter.CreateAsync(
                AlbionServerLocation.America,
                _ => new TradeRecordStore(storePath),
                observedAt: observedAt);
            await adapter.SetProjectionMetadataAsync(
                ItemCatalog.Empty,
                WorldCatalog.Empty,
                translations.CultureName,
                translations.Translate,
                observedAt);
            var panel = new TradePanelViewModel(
                adapter,
                translations,
                fixtureMode: "populated");

            var control = new TradeControl
            {
                DataContext = panel
            };
            var window = new Window
            {
                Width = 1280,
                Height = 860,
                Content = control
            };
            window.Show();
            control.Measure(new Size(1280, 860));
            control.Arrange(new Rect(0, 0, 1280, 860));

            // 1. Locations tab (Tab 3) has all 12 consolidated market locations & supports sorting (5 tabs total with Settings)
            var tabs = control.FindControl<TabControl>("TradeTabs")!;
            tabs.Items.Count.Should().Be(5);
            tabs.SelectedIndex = 3;
            control.Measure(new Size(1280, 860));
            control.Arrange(new Rect(0, 0, 1280, 860));

            panel.LocationStatistics.Should().HaveCount(12);
            panel.SortLocationsBy("LocationName");
            panel.LocationSortColumn.Should().Be("LocationName");
            panel.LocationSortDescending.Should().BeFalse();
            panel.LocationStatistics[0].LocationName.Should().Be("Arthur's Rest");
            panel.SortLocationsBy("LocationName");
            panel.LocationSortDescending.Should().BeTrue();
            panel.LocationStatistics[0].LocationName.Should().Be("Thetford");

            // 2. Time range presets + multi-select chips update projection cleanly
            panel.IsFilterCardExpanded = true;
            control.Measure(new Size(1280, 860));
            control.Arrange(new Rect(0, 0, 1280, 860));
            control.UpdateLayout();

            panel.TimeRangePresets.Should().HaveCount(6);
            panel.TierFilterChips.Should().HaveCount(8);
            panel.EnchantmentFilterChips.Should().HaveCount(5);
            panel.LocationFilterChips.Should().HaveCount(12);

            foreach (var listName in new[]
                     {
                         "TradeTimeRangePresets",
                         "TradeTierFilterChips",
                         "TradeEnchantmentFilterChips",
                         "TradeLocationFilterChips"
                     })
            {
                var chipList = control.FindControl<ItemsControl>(listName)!;
                var wrapPanel = chipList.GetVisualDescendants().OfType<WrapPanel>().First();
                wrapPanel.ItemSpacing.Should().BeGreaterThan(0);
                wrapPanel.LineSpacing.Should().BeGreaterThan(0);

                var rects = chipList.GetVisualDescendants()
                    .OfType<ToggleButton>()
                    .Select(chip => new Rect(chip.TranslatePoint(default, chipList)!.Value, chip.Bounds.Size))
                    .ToList();
                rects.Should().HaveCountGreaterThan(1);
                for (var i = 1; i < rects.Count; i++)
                {
                    if (Math.Abs(rects[i].Y - rects[i - 1].Y) < 1)
                    {
                        (rects[i].X - rects[i - 1].Right).Should().BeGreaterThanOrEqualTo(wrapPanel.ItemSpacing - 0.5);
                    }
                    else
                    {
                        (rects[i].Y - rects[i - 1].Bottom).Should().BeGreaterThanOrEqualTo(wrapPanel.LineSpacing - 0.5);
                    }
                }
            }

            await panel.ToggleTierChipAsync(6);
            panel.TierFilterChips.Single(x => x.Value == 6).IsSelected.Should().BeTrue();
            panel.Current.Source.Projection.Options.SelectedTiers.Should().Contain(6);

            await panel.ToggleEnchantmentChipAsync(0);
            panel.EnchantmentFilterChips.Single(x => x.Value == 0).IsSelected.Should().BeTrue();

            await panel.ToggleLocationChipAsync(TradeMarketLocation.BridgewatchMarket);
            panel.LocationFilterChips.Single(x => x.Value == TradeMarketLocation.BridgewatchMarket).IsSelected.Should().BeTrue();
            panel.LocationStatistics.Should().ContainSingle(x => x.Location == TradeMarketLocation.BridgewatchMarket);

            await panel.ApplyTimeRangePresetAsync(TradeTimeRangePreset.Last7Days);
            panel.SelectedTimeRangePreset.Should().Be(TradeTimeRangePreset.Last7Days);
            panel.PeriodComparison.Should().NotBeNull();

            await panel.ResetFiltersAsync();
            panel.SelectedTimeRangePreset.Should().Be(TradeTimeRangePreset.All);
            panel.LocationStatistics.Should().HaveCount(12);

            window.Close();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public async Task TradeFeatureAdapter_ReplaysLiveGoldMarketBuyAndSellEvents_AndPersistsRecords()
    {
        var directory = CreateTestDirectory();
        try
        {
            var t0 = new DateTimeOffset(2026, 11, 26, 18, 0, 0, TimeSpan.Zero);
            var storePath = Path.Combine(directory, "trades.json");
            var adapter = await TradeFeatureAdapter.CreateAsync(
                AlbionServerLocation.Europe,
                _ => new TradeRecordStore(storePath),
                TradeFeatureOptions.Default,
                t0);
            var translations = LoadTranslations();
            await adapter.SetProjectionMetadataAsync(
                ItemCatalog.Empty,
                WorldCatalog.Empty,
                translations.CultureName,
                translations.Translate,
                t0);

            var accumulator = new TrackingPacketAccumulator();
            accumulator.SetCurrentServer(AlbionServerLocation.Europe);
            accumulator.Add(
                new ResponsePacket((short)OperationCodes.Join, new Dictionary<byte, object>
                {
                    [2] = "GoldTrader",
                    [8] = "3005"
                }),
                t0,
                t0);
            accumulator.Add(
                new ResponsePacket((short)OperationCodes.GoldMarketBuyGold, new Dictionary<byte, object>
                {
                    [0] = 500L * 10_000L,
                    [2] = 2_500_000L * 10_000L
                }),
                t0.AddSeconds(2),
                t0.AddSeconds(2));
            accumulator.Add(
                new ResponsePacket((short)OperationCodes.GoldMarketSellGold, new Dictionary<byte, object>
                {
                    [0] = 200L * 10_000L,
                    [1] = 1_100_000L * 10_000L
                }),
                t0.AddSeconds(4),
                t0.AddSeconds(4));

            var snapshot = accumulator.CreateSnapshot(t0.AddSeconds(5)) with
            {
                CaptureStartedAt = t0
            };

            var apply = await adapter.ApplySnapshotAsync(
                snapshot,
                AlbionServerLocation.Europe,
                t0.AddSeconds(5));

            apply.AcceptedRecords.Should().HaveCount(2);
            apply.PersistenceAttempted.Should().BeTrue();
            File.Exists(storePath).Should().BeTrue();

            var panel = new TradePanelViewModel(adapter, translations);
            panel.Current.TotalCount.Should().Be(2);
            panel.Rows.Should().Contain(r => r.ItemUniqueName == "GOLD" && r.Type == TradeRecordType.InstantBuy);
            panel.Rows.Should().Contain(r => r.ItemUniqueName == "GOLD" && r.Type == TradeRecordType.InstantSell);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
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
            $"trade-v10-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        return directory;
    }
}
