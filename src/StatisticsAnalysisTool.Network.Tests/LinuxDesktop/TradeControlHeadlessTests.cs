using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAssertions;
using LiveChartsCore.SkiaSharpView;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Trade;
using StatisticsAnalysisTool.LinuxDesktop;
using StatisticsAnalysisTool.LinuxDesktop.Services;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.LinuxDesktop;

[TestFixture]
public sealed class TradeControlHeadlessTests
{
    private static readonly DateTimeOffset Now =
        new(2026, 8, 4, 12, 0, 0, TimeSpan.Zero);

    [Test]
    public void FixtureModes_SeedTheExpectedRealProjectionStates()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            foreach (var (mode, state, current, selected) in new[]
                     {
                         ("empty", TradePanelState.Empty, 0, 0),
                         ("populated", TradePanelState.Populated, 11, 0),
                         ("filtered", TradePanelState.Filtered, 2, 0),
                         ("selected", TradePanelState.Selected, 11, 2)
                     })
            {
                var panel = CreatePanel(directory, mode);
                panel.IsFixture.Should().BeTrue();
                panel.Current.State.Should().Be(state);
                panel.Current.CurrentCount.Should().Be(current);
                panel.Current.SelectedCount.Should().Be(selected);
                panel.Current.CanDeleteSelected.Should().BeTrue();
                panel.Current.CanExport.Should().BeTrue();
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [AvaloniaTest]
    public void DefaultViewport_PreservesWindowsFilterOverviewAndHistoryTracks()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var panel = CreatePanel(directory, "populated");
            panel.IsFilterCardExpanded = true;
            var control = new TradeControl { DataContext = panel };
            var window = Show(control, 1010, 670);
            try
            {
                var root = Required<Grid>(control, "TradeRoot");
                var filters = Required<Border>(control, "TradeFilterRegion");
                var search = Required<TextBox>(control, "TradeSearchBox");
                var history = Required<ListBox>(control, "TradeHistoryList");

                root.Bounds.Size.Should().Be(new Size(1010, 670));
                filters.Bounds.Height.Should().BeGreaterThan(40);
                search.Bounds.Height.Should().BeGreaterThan(20);
                Required<DatePicker>(control, "TradeFromDate")
                    .SelectedDate.Should().Be(panel.FromDate);
                Required<DatePicker>(control, "TradeToDate")
                    .SelectedDate.Should().Be(panel.ToDate);
                Required<Button>(control, "TradeDeleteSelected")
                    .Bounds.Width.Should().BeGreaterThanOrEqualTo(170);
                Required<Button>(control, "TradeSelectAll")
                    .Bounds.Width.Should().BeGreaterThanOrEqualTo(170);

                root.RowDefinitions[2].Height.Should().Be(new GridLength(5));
                root.RowDefinitions[3].Height.Should().Be(new GridLength(125));
                root.RowDefinitions[3].ActualHeight.Should().Be(125);
                Required<GridSplitter>(control, "TradeOverviewSplitter")
                    .Bounds.Height.Should().Be(5);
                history.Items.Count.Should().Be(11);
                history.GetVisualDescendants()
                    .OfType<Control>()
                    .Where(row => row.Name == "TradeHistoryRow")
                    .Should().NotBeEmpty()
                    .And.OnlyContain(row => row.Bounds.Height == 50);
                Required<ItemsControl>(control, "TradeOverviewPeriods")
                    .Items.Count.Should().Be(7);
                control.GetVisualDescendants().OfType<TextBlock>()
                    .Select(text => text.Text)
                    .Any(text => !string.IsNullOrEmpty(text)
                                 && text.Contains(
                            "System.InvalidCastException",
                            StringComparison.Ordinal))
                    .Should().BeFalse();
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

    [AvaloniaTest]
    public void UpperFiltersCountAndHistory_MatchTheExactWindowsStructure()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var panel = CreatePanel(directory, "populated");
            panel.IsFilterCardExpanded = true;
            var control = new TradeControl { DataContext = panel };
            var window = Show(control, 1010, 670);
            try
            {
                var filters = Required<Border>(control, "TradeFilterRegion");
                filters.Bounds.Height.Should().BeGreaterThan(40);
                Required<Button>(control, "TradeResetFilters")
                    .Bounds.Width.Should().Be(32);
                Required<ItemsControl>(control, "TradeTierFilterChips")
                    .Items.Count.Should().BeGreaterThan(0);
                Required<ItemsControl>(control, "TradeEnchantmentFilterChips")
                    .Items.Count.Should().BeGreaterThan(0);
                Required<ItemsControl>(control, "TradeLocationFilterChips")
                    .Items.Count.Should().BeGreaterThan(0);
                Required<DatePicker>(control, "TradeFromDate")
                    .Bounds.Height.Should().BeGreaterThan(20);
                Required<DatePicker>(control, "TradeToDate")
                    .Bounds.Height.Should().BeGreaterThan(20);
                Required<TextBlock>(control, "TradeToLabel").Text
                    .Should().Be(panel.Text.To);

                var count = Required<StackPanel>(control, "TradeCountOverlay");
                count.Orientation.Should().Be(Orientation.Horizontal);
                count.HorizontalAlignment.Should().Be(HorizontalAlignment.Right);
                Required<TextBlock>(control, "TradeCountText").Text
                    .Should().Be(panel.CountText);

                var history = Required<ListBox>(control, "TradeHistoryList");
                history.Items.Count.Should().Be(11);
                control.FindControl<Control>("TradeEmptyState")
                    .Should().BeNull();
                control.FindControl<Control>("TradeBusyState")
                    .Should().BeNull();
                control.FindControl<Control>("TradeErrorState")
                    .Should().BeNull();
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

    [AvaloniaTest]
    public void UpperControls_PreserveWindowsTabOrderAndEmptyCommandEnablement()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var panel = CreatePanel(directory, "empty");
            panel.IsFilterCardExpanded = true;
            var control = new TradeControl { DataContext = panel };
            var window = Show(control, 1010, 670);
            try
            {
                var search = Required<TextBox>(control, "TradeSearchBox");

                Required<Button>(control, "TradeDeleteSelected")
                    .IsEnabled.Should().BeTrue();
                Required<Button>(control, "TradeSelectAll")
                    .IsEnabled.Should().BeTrue();
                Required<Button>(control, "TradeExportCsv")
                    .IsEnabled.Should().BeTrue();

                search.Focus().Should().BeTrue();
                PressTab(window);
                Required<DatePicker>(control, "TradeFromDate")
                    .IsKeyboardFocusWithin.Should().BeTrue();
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

    [AvaloniaTest]
    public void OverviewStatistics_MatchWindowsGeometryColorsAndValues()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var panel = CreatePanel(directory, "populated");
            var control = new TradeControl { DataContext = panel };
            var window = Show(control, 1010, 900);
            try
            {
                var periods = Required<ItemsControl>(
                    control,
                    "TradeOverviewPeriods");
                periods.Items.Count.Should().Be(7);

                panel.OverviewMetrics.Select(metric => metric.Name)
                    .Should().Equal(
                        panel.Text.Sold,
                        panel.Text.Bought,
                        panel.Text.Tax,
                        panel.Text.NetProfit);
                panel.OverviewMetrics.Select(metric => metric.Foreground)
                    .Should().Equal(
                        "#35DB6C",
                        "#FA494C",
                        "#FA494C",
                        "#63B0E3");
                panel.OverviewMetrics.Should().OnlyContain(metric =>
                    metric.Values.Count == 7);

                panel.MostExpensiveSale.Should().NotBeNull();
                panel.MostExpensivePurchase.Should().NotBeNull();
                panel.MostExpensiveSale!.ValueText.Should().NotBeNullOrWhiteSpace();
                panel.MostExpensivePurchase!.ValueText.Should().NotBeNullOrWhiteSpace();
                Required<TextBlock>(control, "TradeComparisonCurrentVolume")
                    .Text.Should().Be(panel.TradeVolumeSummaryText);
                Required<TextBlock>(control, "TradeComparisonCurrentNetProfit")
                    .Text.Should().Be(panel.NetProfitSummaryText);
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

    [AvaloniaTest]
    public void EveryWindowsTemplateFamily_UsesTheExactSharedRowGeometry()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var panel = CreatePanel(directory, "populated");
            panel.Rows.Select(row => row.Layout.TemplateKind).Should().Equal(
                TradeRowTemplateKind.MailBuyFinished,
                TradeRowTemplateKind.MailSellFinished,
                TradeRowTemplateKind.MailSellExpired,
                TradeRowTemplateKind.MailBuyExpired,
                TradeRowTemplateKind.InstantSell,
                TradeRowTemplateKind.InstantBuy,
                TradeRowTemplateKind.ManualSell,
                TradeRowTemplateKind.ManualBuy,
                TradeRowTemplateKind.Crafting,
                TradeRowTemplateKind.PlayerTrade,
                TradeRowTemplateKind.PlayerTrade);
            panel.Rows.Select(row => row.Layout.TemplateKind)
                .Distinct().Should().HaveCount(10);

            foreach (var row in panel.Rows)
            {
                var control = new TradeHistoryRowControl
                {
                    DataContext = row
                };
                var window = Show(control, 1010, 50);
                try
                {
                    Required<Grid>(control, "TradeHistoryRow")
                        .Bounds.Size.Should().Be(new Size(1010, 50));
                    Required<Border>(control, "TradeRowTypeAccent")
                        .Bounds.Width.Should().Be(3);
                    Required<Grid>(control, "TradeRowIconSlot")
                        .Bounds.Size.Should().Be(new Size(50, 50));
                    Required<CheckBox>(control, "TradeRowSelection")
                        .Bounds.Size.Should().Be(new Size(18, 18));
                    Required<ItemsControl>(control, "TradeRowMetricLabels")
                        .Items.Count.Should().Be(
                            row.Layout.LabelCells.Count);
                    Required<ItemsControl>(control, "TradeRowMetricValues")
                        .Items.Count.Should().Be(
                            row.Layout.ValueCells.Count);
                    ToolTip.GetTip(Required<CheckBox>(
                            control,
                            "TradeRowSelection"))
                        .Should().Be(panel.Text.SelectToDelete);

                    Required<Image>(control, "TradeRowItemIcon")
                        .IsVisible.Should().Be(row.Layout.ShowItemIcon);
                    Required<Image>(control, "TradeRowSilverIcon")
                        .IsVisible.Should().Be(row.Layout.ShowSilverIcon);
                    Required<TextBlock>(control, "TradeRowManualSellIcon")
                        .IsVisible.Should().Be(
                            row.Layout.ShowManualSellIcon);
                    Required<TextBlock>(control, "TradeRowManualBuyIcon")
                        .IsVisible.Should().Be(
                            row.Layout.ShowManualBuyIcon);
                    Required<StackPanel>(control, "TradeRowExpiredHeader")
                        .IsVisible.Should().Be(
                            row.Layout.ShowExpiredItemHeader);
                    Required<StackPanel>(control, "TradeRowStandardHeader")
                        .IsVisible.Should().Be(
                            row.Layout.ShowStandardItemHeader);
                }
                finally
                {
                    window.Close();
                }
            }

            panel.Rows.Single(row =>
                    row.Kind == TradeRowKind.PlayerTradeIncoming)
                .TypeColor.Should().Be("#FF35DB6C");
            panel.Rows.Single(row =>
                    row.Kind == TradeRowKind.PlayerTradeOutgoing)
                .TypeColor.Should().Be("#FFFA494C");
            panel.Rows.Single(row => row.Kind == TradeRowKind.ManualSell)
                .Layout.LabelCells.Select(cell => cell.Width)
                .Should().Equal(160, 160, 110);
            var expiredBuy = panel.Rows.Single(row =>
                row.Kind == TradeRowKind.MailBuyExpired);
            expiredBuy.Layout.ShowExpiredItemHeader.Should().BeTrue();
            expiredBuy.Layout.UsedQuantityText.Should().Be("2");
            expiredBuy.Layout.AvailableQuantityText.Should().Be("3");
            expiredBuy.Layout.ValueCells[^1].Text.Should().Be(
                expiredBuy.TotalWithAddedTaxes);
            panel.Rows.Single(row =>
                    row.Kind == TradeRowKind.MailSellFinished)
                .Layout.ValueCells[^1].Text.Should().Be(
                    panel.Rows.Single(row =>
                        row.Kind == TradeRowKind.MailSellFinished)
                        .TotalWithDeductedTaxes);
            panel.Rows.Single(row => row.Kind == TradeRowKind.InstantSell)
                .Layout.ValueCells.Select(cell => cell.Foreground)
                .Should().Equal("#FF35DB6C", "#FFFA494C", "#FF35DB6C");
            panel.Rows.Single(row => row.Kind == TradeRowKind.Crafting)
                .Layout.LeadColor.Should().Be("#FFFA7548");
            var playerSilver = panel.Rows.Single(row => row.IsSilver);
            playerSilver.Layout.ShowSilverIcon.Should().BeTrue();
            playerSilver.Layout.ShowItemIcon.Should().BeFalse();
            playerSilver.Layout.ValueCells.Should().ContainSingle()
                .Which.Text.Should().Be("500");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [AvaloniaTest]
    public void MinimumAndExpandedViewports_KeepFixedUpperAndHistoryTracks()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            foreach (var (width, height) in new[]
                     {
                         (810d, 420d),
                         (1210d, 770d)
                     })
            {
                var control = new TradeControl
                {
                    DataContext = CreatePanel(directory, "populated")
                };
                var window = Show(control, width, height);
                try
                {
                    var root = Required<Grid>(control, "TradeRoot");
                    root.Bounds.Size.Should().Be(new Size(width, height));
                    root.RowDefinitions[2].ActualHeight.Should().Be(5);
                    root.RowDefinitions[3].ActualHeight.Should().Be(125);
                }
                finally
                {
                    window.Close();
                }
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [AvaloniaTest]
    public void DiagramsTab_ReproducesWindowsGeometryModesAndChartProjection()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var panel = CreatePanel(directory, "populated");
            var control = new TradeControl { DataContext = panel };
            var window = Show(control, 1010, 670);
            try
            {
                Required<TabControl>(control, "TradeTabs").SelectedIndex = 1;
                Dispatcher.UIThread.RunJobs();

                var scroll = Required<ScrollViewer>(
                    control,
                    "TradeDiagramsScrollViewer");
                scroll.HorizontalScrollBarVisibility.Should().Be(
                    ScrollBarVisibility.Disabled);
                scroll.VerticalScrollBarVisibility.Should().Be(
                    ScrollBarVisibility.Auto);
                Required<TextBlock>(control, "TradeProfitOverTimeTitle")
                    .FontWeight.Should().Be(FontWeight.SemiBold);
                Required<ComboBox>(control, "TradeAggregationSelector")
                    .Bounds.Width.Should().Be(160);
                Required<Border>(control, "TradeProfitOverTimeChartBorder")
                    .Bounds.Height.Should().Be(380);
                Required<TextBlock>(control, "TradeTimeOfDayTitle")
                    .FontWeight.Should().Be(FontWeight.SemiBold);
                Required<ComboBox>(control, "TradeTimeOfDayModeSelector")
                    .Bounds.Width.Should().Be(140);
                Required<ComboBox>(control, "TradeTimeOfDayMetricSelector")
                    .Bounds.Width.Should().Be(210);

                var heatmapBorder = Required<Border>(
                    control,
                    "TradeTimeOfDayHeatmapBorder");
                var hourlyBorder = Required<Border>(
                    control,
                    "TradeTimeOfDayHourlyBorder");
                heatmapBorder.Bounds.Height.Should().BeGreaterThan(350);
                heatmapBorder.IsVisible.Should().BeTrue();
                hourlyBorder.IsVisible.Should().BeFalse();
                panel.ProfitOverTimeSeries.Should().HaveCount(2)
                    .And.AllBeOfType<ColumnSeries<double>>();
                panel.ProfitOverTimeSeries
                    .Cast<ColumnSeries<double>>()
                    .Should().OnlyContain(column =>
                        column.MaxBarWidth == 20 && column.Stroke == null);
                panel.ProfitOverTimeXAxes.Should().ContainSingle();
                panel.ProfitOverTimeXAxes[0].LabelsRotation.Should().Be(15);
                panel.ProfitOverTimeXAxes[0].Labels.Should().Equal(
                    panel.Current.ProfitOverTime.Select(point =>
                        point.AxisLabel));
                panel.ProfitByTimeOfDayXAxes[0].Labels.Should().Equal(
                    Enumerable.Range(0, 24).Select(hour => $"{hour:00}"));

                var mode = Required<ComboBox>(
                    control,
                    "TradeTimeOfDayModeSelector");
                mode.SelectedItem = panel.TimeOfDayModeOptions.Single(option =>
                    option.Value == TradeTimeOfDayChartMode.HourlyBars);
                Dispatcher.UIThread.RunJobs();
                panel.Current.TimeOfDayMode.Should().Be(
                    TradeTimeOfDayChartMode.HourlyBars);
                heatmapBorder.IsVisible.Should().BeFalse();
                hourlyBorder.IsVisible.Should().BeTrue();
                hourlyBorder.Bounds.Height.Should().BeGreaterThan(350);

                var metric = Required<ComboBox>(
                    control,
                    "TradeTimeOfDayMetricSelector");
                metric.SelectedItem = panel.TimeOfDayMetricOptions.Single(
                    option => option.Value == TradeTimeOfDayMetric.TradeCount);
                Dispatcher.UIThread.RunJobs();
                panel.Current.TimeOfDayMetric.Should().Be(
                    TradeTimeOfDayMetric.TradeCount);
                panel.ProfitByTimeOfDaySeries.Should().ContainSingle()
                    .Which.Should().BeOfType<ColumnSeries<double>>()
                    .Which.MaxBarWidth.Should().Be(18);

                var aggregation = Required<ComboBox>(
                    control,
                    "TradeAggregationSelector");
                aggregation.SelectedItem = panel.AggregationOptions.Single(
                    option => option.Value ==
                        TradeProfitTimeAggregation.Year);
                WaitUntil(() => panel.SelectedAggregationOption.Value ==
                    TradeProfitTimeAggregation.Year);

                scroll.Offset = new Vector(0, 0);
                var hourly = Required<Control>(
                    control,
                    "TradeTimeOfDayHourlyChart");
                var wheelPoint = hourly.TranslatePoint(
                    new Point(hourly.Bounds.Width / 2, 10),
                    window) ?? throw new InvalidOperationException(
                    "The hourly chart was not connected to the test window.");
                window.MouseWheel(
                    wheelPoint,
                    new Vector(0, -1),
                    RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();
                scroll.Offset.Y.Should().BeGreaterThan(0);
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

    [AvaloniaTest]
    public void RankingsTabAndInformationOverlay_ReproduceWindowsStructure()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var panel = CreatePanel(directory, "populated");
            panel.IsFilterCardExpanded = true;
            var control = new TradeControl { DataContext = panel };
            var window = Show(control, 1010, 670);
            try
            {
                var trigger = Required<Grid>(
                    control,
                    "TradeInformationTrigger");
                var overlay = Required<Grid>(
                    control,
                    "TradeInformationOverlay");
                trigger.Bounds.Width.Should().BeGreaterThanOrEqualTo(20);
                overlay.IsVisible.Should().BeFalse();

                var triggerPoint = trigger.TranslatePoint(
                    new Point(10, 10),
                    window) ?? throw new InvalidOperationException(
                    "The Trade information trigger was not connected.");
                window.MouseMove(triggerPoint, RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();
                panel.IsInformationVisible.Should().BeTrue();
                overlay.IsVisible.Should().BeTrue();
                Required<TextBlock>(control, "TradeInformationText")
                    .Text.Should().Be(
                        panel.Text.TradeMonitoringDescription);

                window.MouseMove(
                    new Point(10, 200),
                    RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();
                panel.IsInformationVisible.Should().BeFalse();
                overlay.IsVisible.Should().BeFalse();

                Required<TabControl>(control, "TradeTabs").SelectedIndex = 2;
                Dispatcher.UIThread.RunJobs();

                var scroll = Required<ScrollViewer>(
                    control,
                    "TradeRankingScrollViewer");
                scroll.HorizontalScrollBarVisibility.Should().Be(
                    ScrollBarVisibility.Disabled);
                scroll.VerticalScrollBarVisibility.Should().Be(
                    ScrollBarVisibility.Auto);
                foreach (var titleName in new[]
                         {
                             "TradeProfitRankingTitle",
                             "TradeLossRankingTitle",
                             "TradeRoiRankingTitle",
                             "TradeSoldVolumeRankingTitle",
                             "TradeBoughtVolumeRankingTitle"
                         })
                {
                    var title = Required<TextBlock>(control, titleName);
                    title.FontWeight.Should().Be(FontWeight.SemiBold);
                }

                var lists = new[]
                {
                    ("TradeProfitRankingList", panel.Rankings.Profit.Count),
                    ("TradeLossRankingList", panel.Rankings.Loss.Count),
                    ("TradeRoiRankingList", panel.Rankings.Roi.Count),
                    ("TradeSoldVolumeRankingList",
                        panel.Rankings.SoldVolume.Count),
                    ("TradeBoughtVolumeRankingList",
                        panel.Rankings.BoughtVolume.Count)
                };
                foreach (var (name, count) in lists)
                {
                    var list = Required<ListBox>(control, name);
                    list.Items.Count.Should().Be(count);
                    list.IsHitTestVisible.Should().BeFalse();
                    list.Focusable.Should().BeFalse();
                }

                var transferGrid = Required<ListBox>(
                        control,
                        "TradeProfitRankingList")
                    .GetVisualDescendants()
                    .OfType<Grid>()
                    .First(grid => grid.ColumnDefinitions.Count == 3);
                transferGrid.ColumnDefinitions.Select(column => column.Width)
                    .Should().Equal(
                        new GridLength(20),
                        new GridLength(38),
                        new GridLength(1, GridUnitType.Star));
                panel.Rankings.Profit.Should().NotBeEmpty();
                panel.Rankings.Profit[0].RankText.Should().Be("1.");
                panel.Rankings.Profit[0].TransferQuantityPrefix
                    .Should().EndWith("x");
                panel.Rankings.Loss.Should().OnlyContain(entry =>
                    entry.HighlightColor == "#FA494C");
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

    [AvaloniaTest]
    public void TimeOfDayHeatmap_UsesExactWindowsGridAndGapHitTesting()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var panel = CreatePanel(directory, "populated");
            var heatmap = new TradeTimeOfDayHeatmapControl
            {
                Width = 1000,
                Height = 380,
                Points = panel.Current.ProfitByTimeOfDayHeatmap,
                Metric = TradeTimeOfDayMetric.NetProfit
            };
            var window = Show(heatmap, 1000, 380);
            try
            {
                var layout = TradeTimeOfDayHeatmapControl.CreateLayout(
                    new Size(1000, 380));
                layout.IsValid.Should().BeTrue();
                layout.Left.Should().Be(72);
                layout.Top.Should().Be(24);
                layout.Gap.Should().Be(4);
                layout.CellWidth.Should().BeApproximately(
                    (1000d - 72 - 14 - 23 * 4) / 24,
                    0.0001);
                layout.CellHeight.Should().BeApproximately(
                    (380d - 24 - 38 - 6 * 4) / 7,
                    0.0001);
                Enumerable.Range(0, 7)
                    .Select(TradeTimeOfDayHeatmapControl.GetOrderedDay)
                    .Should().Equal(
                        DayOfWeek.Monday,
                        DayOfWeek.Tuesday,
                        DayOfWeek.Wednesday,
                        DayOfWeek.Thursday,
                        DayOfWeek.Friday,
                        DayOfWeek.Saturday,
                        DayOfWeek.Sunday);

                var mondayMidnight = layout.GetCellBounds(0, 0);
                heatmap.FindPoint(mondayMidnight.Center).Should().NotBeNull()
                    .And.Match<TradeTimeOfDayPointViewModel>(point =>
                        point.DayOfWeek == DayOfWeek.Monday
                        && point.Hour == 0
                        && point.Tooltip.Contains("Monday"));
                window.MouseMove(
                    mondayMidnight.Center,
                    RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();
                ToolTip.GetTip(heatmap).Should().Be(
                    panel.Current.ProfitByTimeOfDayHeatmap.Single(point =>
                        point.DayOfWeek == DayOfWeek.Monday
                        && point.Hour == 0).Tooltip);
                heatmap.FindPoint(new Point(
                        mondayMidnight.Right + 2,
                        mondayMidnight.Center.Y))
                    .Should().BeNull();
                window.MouseMove(
                    new Point(
                        mondayMidnight.Right + 2,
                        mondayMidnight.Center.Y),
                    RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();
                ToolTip.GetTip(heatmap).Should().BeNull();

                TradeTimeOfDayHeatmapControl.ResolveCellColor(
                        0,
                        100,
                        100,
                        Color.Parse("#101215"),
                        Color.Parse("#35DB6C"),
                        Color.Parse("#FA494C"))
                    .Should().Be(Color.Parse("#101215"));
                TradeTimeOfDayHeatmapControl.ResolveCellColor(
                        100,
                        100,
                        100,
                        Color.Parse("#101215"),
                        Color.Parse("#35DB6C"),
                        Color.Parse("#FA494C"))
                    .Should().Be(Color.Parse("#35DB6C"));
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

    [AvaloniaTest]
    public void KeyboardFiltersSelectionAndResetMutateTheRealProjection()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var panel = CreatePanel(directory, "populated");
            panel.IsFilterCardExpanded = true;
            var control = new TradeControl { DataContext = panel };
            var window = Show(control, 1010, 670);
            try
            {
                var filteringStates = new List<bool>();
                panel.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName == nameof(panel.IsFiltering))
                    {
                        filteringStates.Add(panel.IsFiltering);
                    }
                };
                var search = Required<TextBox>(control, "TradeSearchBox");
                search.Focus().Should().BeTrue();
                search.Text = "Fixture manual";
                WaitUntil(() => panel.Current.CurrentCount == 2);
                panel.Current.State.Should().Be(TradePanelState.Filtered);
                WaitUntil(() => filteringStates.Count >= 2);
                filteringStates.Take(2).Should().Equal(true, false);

                PressSpace(
                    window,
                    Required<Button>(control, "TradeSelectAll"));
                WaitUntil(() => panel.Current.SelectedCount == 2);
                panel.Current.State.Should().Be(TradePanelState.Selected);
                Required<Button>(control, "TradeDeleteSelected")
                    .IsEnabled.Should().BeTrue();

                Click(
                    window,
                    Required<Button>(control, "TradeResetFilters"));
                WaitUntil(() => panel.Current.CurrentCount == 11);
                panel.SearchText.Should().BeEmpty();
                panel.Current.SelectedCount.Should().Be(2);

                var firstRow = control.GetVisualDescendants()
                    .OfType<TradeHistoryRowControl>()
                    .First();
                PressSpace(
                    window,
                    Required<CheckBox>(firstRow, "TradeRowSelection"));
                WaitUntil(() => panel.Current.SelectedCount == 3);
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

    [AvaloniaTest]
    public void SettingsManualAndExportSections_MatchWindowsGeometryAndCommands()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            TradeSettingsViewModel? savedSettings = null;
            var panel = CreatePanel(
                directory,
                "populated",
                saveSettings: settings => savedSettings = settings);
            panel.IsFilterCardExpanded = true;
            var control = new TradeControl { DataContext = panel };
            var window = Show(control, 1010, 670);
            try
            {
                panel.RetentionOptions.Select(option => option.Value)
                    .Should().Equal(0, 7, 14, 30, 60, 90, 180, 365);

                // Settings moved to Tab 4 in v10
                var tabs = Required<TabControl>(control, "TradeTabs");
                tabs.SelectedIndex = 4;
                Dispatcher.UIThread.RunJobs();

                var active = Required<CheckBox>(
                    control,
                    "TradeMonitoringActiveSetting");
                PressSpace(window, active);
                WaitUntil(() =>
                    !panel.Current.Settings.IsTradeMonitoringActive);
                savedSettings.Should().NotBeNull();
                savedSettings!.IsTradeMonitoringActive.Should().BeFalse();

                var retention = Required<ComboBox>(
                    control,
                    "TradeRetentionSelector");
                retention.SelectedItem = panel.RetentionOptions.Single(option =>
                    option.Value == 14);
                WaitUntil(() => panel.Current.Settings
                    .DeleteTradesOlderThanSpecifiedDays == 14);
                savedSettings!.DeleteTradesOlderThanSpecifiedDays
                    .Should().Be(14);

                var tax = Required<TextBox>(control, "TradeMarketTaxRate");
                var setup = Required<TextBox>(
                    control,
                    "TradeMarketTaxSetupRate");
                tax.Text = "5.5";
                setup.Text = "3.25";
                tax.Focus().Should().BeTrue();
                Required<TextBox>(control, "TradeSearchBox")
                    .Focus().Should().BeTrue();
                WaitUntil(() => Math.Abs(
                    panel.Current.Settings.MarketTaxRate - 5.5) < 0.001);
                panel.Current.Settings.MarketTaxSetupRate.Should().Be(3.25);

                // Manual add and Export live on Tab 0 (Trade Overview)
                tabs.SelectedIndex = 0;
                Dispatcher.UIThread.RunJobs();

                var manualType = Required<ComboBox>(
                    control,
                    "TradeManualTypeSelector");
                manualType.SelectedIndex = 1;
                var description = Required<TextBox>(
                    control,
                    "TradeManualDescription");
                var value = Required<TextBox>(control, "TradeManualValue");
                description.Text = "Fixture signed purchase";
                value.Text = "-125";
                var before = panel.Current.TotalCount;
                PressSpace(window, Required<Button>(control, "TradeAddManual"));
                WaitUntil(() => panel.Current.TotalCount == before + 1);
                var manualRecord = panel.Current.Source.Session.Records.Single(
                    record => record.Description == "Fixture signed purchase");
                manualRecord.Type.Should().Be(TradeRecordType.ManualBuy);
                new TradeRecordValueService().GetValues(manualRecord)
                    .InstantTotalPrice.Should().Be(-125);
                description.Text.Should().Be("Fixture signed purchase");
                value.Text.Should().Be("-125");

                value.Text = "0";
                PressSpace(window, Required<Button>(control, "TradeAddManual"));
                Dispatcher.UIThread.RunJobs();
                panel.Current.TotalCount.Should().Be(before + 1);

                PressSpace(window, Required<Button>(control, "TradeExportCsv"));
                WaitUntil(() => !panel.IsBusy);
                panel.Current.LastExportPath.Should().BeNull();
                panel.ErrorMessage.Should().BeNull();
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

    [AvaloniaTest]
    public void SplitterDrag_PersistsTheNewAbsoluteHistoryHeight()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            double? saved = null;
            var panel = CreatePanel(
                directory,
                "populated",
                position => saved = position);
            var control = new TradeControl { DataContext = panel };
            var window = Show(control, 1010, 670);
            try
            {
                var splitter = Required<GridSplitter>(
                    control,
                    "TradeOverviewSplitter");
                var start = splitter.TranslatePoint(
                    new Point(
                        splitter.Bounds.Width / 2,
                        splitter.Bounds.Height / 2),
                    window) ?? throw new InvalidOperationException(
                    "The Trade splitter was not connected to the test window.");
                var finish = start.WithY(start.Y - 40);

                window.MouseDown(
                    start,
                    MouseButton.Left,
                    RawInputModifiers.LeftMouseButton);
                window.MouseMove(
                    finish,
                    RawInputModifiers.LeftMouseButton);
                window.MouseUp(
                    finish,
                    MouseButton.Left,
                    RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();

                panel.SplitterPosition.Should().BeApproximately(165, 1);
                saved.Should().BeApproximately(165, 1);
                Required<Grid>(control, "TradeRoot")
                    .RowDefinitions[3].ActualHeight.Should().BeApproximately(
                        165,
                        1);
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

    [AvaloniaTest]
    public void TradeItemImageViewModel_ResolvesCachedIconsSynchronously_WithoutFlashingFallback()
    {
        var fallback = new Avalonia.Media.DrawingImage();
        var cachedIcon = new Avalonia.Media.DrawingImage();
        var item = FixtureCatalog.Entries[0];

        var cachedVm = new TradeItemImageViewModel(
            item,
            fallback,
            (_, _) => Task.FromResult<Avalonia.Media.IImage?>(cachedIcon),
            CancellationToken.None);

        // Must already hold the cached icon immediately (no trash/fallback icon frame)
        cachedVm.Icon.Should().BeSameAs(cachedIcon);

        var tcs = new TaskCompletionSource<Avalonia.Media.IImage?>();
        var asyncVm = new TradeItemImageViewModel(
            item,
            fallback,
            (_, _) => tcs.Task,
            CancellationToken.None);

        asyncVm.Icon.Should().BeSameAs(fallback);
        tcs.SetResult(cachedIcon);
        WaitUntil(() => ReferenceEquals(asyncVm.Icon, cachedIcon));
        asyncVm.Icon.Should().BeSameAs(cachedIcon);
    }

    [AvaloniaTest]
    public void TradeItemImageViewModel_DeferredMode_OnlyLoadsWhenActivated_AndReleasesOnDeactivate()
    {
        var fallback = new Avalonia.Media.DrawingImage();
        var loadedIcon = new Avalonia.Media.DrawingImage();
        var item = FixtureCatalog.Entries[0];
        var resolveCalls = 0;

        var deferredVm = new TradeItemImageViewModel(
            item,
            fallback,
            (_, _) =>
            {
                resolveCalls++;
                return Task.FromResult<Avalonia.Media.IImage?>(loadedIcon);
            },
            CancellationToken.None,
            deferLoad: true);

        resolveCalls.Should().Be(0);
        deferredVm.Icon.Should().BeSameAs(fallback);

        deferredVm.Activate();
        resolveCalls.Should().Be(1);
        deferredVm.Icon.Should().BeSameAs(loadedIcon);

        deferredVm.Deactivate();
        deferredVm.Icon.Should().BeSameAs(fallback);
    }

    [AvaloniaTest]
    public void TradePanelViewModel_SplitterDrag_CoalescesIntermediateUpdatesUntilDragEnds()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            "sat-trade-splitter-drag-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var savedPositions = new List<double>();
            var panel = CreatePanel(
                directory,
                "populated",
                position => savedPositions.Add(position));

            panel.BeginSplitterDrag();
            panel.SplitterPosition = 140;
            panel.SplitterPosition = 155;
            panel.SplitterPosition = 170;
            savedPositions.Should().BeEmpty();

            panel.EndSplitterDrag();
            savedPositions.Should().Equal(170);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static TradePanelViewModel CreatePanel(
        string directory,
        string mode,
        Action<double>? saveSplitter = null,
        Action<TradeSettingsViewModel>? saveSettings = null)
    {
        var path = Path.Combine(directory, "Trades.json");
        new TradeRecordStore(path)
            .SaveAsync(TradeFixtureData.CreateRecords(mode, Now))
            .GetAwaiter()
            .GetResult()
            .Status.Should().Be(TradeRecordSaveStatus.Saved);
        var adapter = TradeFeatureAdapter.CreateAsync(
                AlbionServerLocation.America,
                _ => new TradeRecordStore(path),
                observedAt: Now)
            .GetAwaiter()
            .GetResult();
        adapter.SetProjectionMetadataAsync(
                FixtureCatalog,
                FixtureWorld,
                "en-US",
                LoadTranslations().Translate,
                Now)
            .GetAwaiter()
            .GetResult();
        return new TradePanelViewModel(
            adapter,
            LoadTranslations(),
            uniqueName => FixtureCatalog.TryGet(uniqueName, out var item)
                ? item
                : null,
            fixtureMode: mode,
            splitterPosition: 125,
            saveSplitterPosition: saveSplitter,
            saveSettings: saveSettings);
    }

    private static Window Show(Control content, double width, double height)
    {
        var window = new Window
        {
            Width = width,
            Height = height,
            Content = content
        };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static void PressSpace(Window window, InputElement element)
    {
        element.Focus().Should().BeTrue();
        window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    private static void PressTab(Window window)
    {
        window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Tab, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Click(Window window, Control control)
    {
        var point = control.TranslatePoint(
            new Point(control.Bounds.Width / 2, control.Bounds.Height / 2),
            window) ?? throw new InvalidOperationException(
            $"Control '{control.Name}' was not connected to the test window.");
        window.MouseDown(
            point,
            MouseButton.Left,
            RawInputModifiers.LeftMouseButton);
        window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    private static void WaitUntil(Func<bool> predicate)
    {
        var timeout = DateTime.UtcNow.AddSeconds(5);
        while (!predicate())
        {
            if (DateTime.UtcNow >= timeout)
            {
                throw new TimeoutException("Trade UI condition was not reached.");
            }

            Thread.Sleep(10);
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static T Required<T>(Control control, string name)
        where T : Control => control.FindControl<T>(name)
                           ?? throw new InvalidOperationException(
                               $"Required control '{name}' was not found.");

    private static string CreateTemporaryDirectory()
    {
        var path = Path.Combine(
            Path.GetTempPath(),
            $"albion-trade-control-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private static DashboardTranslations LoadTranslations()
    {
        var path = Path.GetFullPath(Path.Combine(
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

    private static ItemCatalog FixtureCatalog { get; } = new(
    [
        new ItemCatalogEntry(
            9_101,
            "T6_MAIN_SWORD_FIXTURE",
            new Dictionary<string, string> { ["en-US"] = "Fixture Sword" },
            6,
            0,
            "T6_MAIN_SWORD_FIXTURE",
            string.Empty,
            string.Empty),
        new ItemCatalogEntry(
            9_202,
            "T6_MAIN_HOLYSTAFF_FIXTURE",
            new Dictionary<string, string> { ["en-US"] = "Fixture Holy Staff" },
            6,
            0,
            "T6_MAIN_HOLYSTAFF_FIXTURE",
            string.Empty,
            string.Empty)
    ]);

    private static WorldCatalog FixtureWorld { get; } = new(
    [
        new WorldCatalogEntry("0007", "Thetford", string.Empty, string.Empty,
            string.Empty, string.Empty, []),
        new WorldCatalogEntry("3003", "Black Market", string.Empty, string.Empty,
            string.Empty, string.Empty, []),
        new WorldCatalogEntry("3005", "Caerleon", string.Empty, string.Empty,
            string.Empty, string.Empty, []),
        new WorldCatalogEntry("5003", "Brecilien", string.Empty, string.Empty,
            string.Empty, string.Empty, [])
    ]);
}
