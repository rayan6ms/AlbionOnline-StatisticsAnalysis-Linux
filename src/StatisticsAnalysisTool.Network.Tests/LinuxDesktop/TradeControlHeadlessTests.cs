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
            var control = new TradeControl { DataContext = panel };
            var window = Show(control, 1010, 670);
            try
            {
                var root = Required<Grid>(control, "TradeRoot");
                var filters = Required<Grid>(control, "TradeFilterRegion");
                var separator = Required<Border>(
                    control,
                    "TradeFilterSeparator");
                var search = Required<TextBox>(control, "TradeSearchBox");
                var tier = Required<ComboBox>(control, "TradeTierSelector");
                var level = Required<ComboBox>(control, "TradeLevelSelector");
                var location = Required<ComboBox>(
                    control,
                    "TradeLocationSelector");
                var overview = Required<Grid>(control, "TradeOverviewRoot");
                var history = Required<ListBox>(control, "TradeHistoryList");

                root.Bounds.Size.Should().Be(new Size(1010, 670));
                root.RowDefinitions[0].Height.Should().Be(new GridLength(96));
                root.RowDefinitions[0].ActualHeight.Should().Be(96);
                root.RowDefinitions[1].Height.Should().Be(new GridLength(4));
                root.RowDefinitions[1].ActualHeight.Should().Be(4);
                filters.Bounds.Height.Should().Be(96);
                separator.Bounds.Height.Should().Be(4);

                search.Bounds.Size.Should().Be(new Size(200, 24));
                tier.Bounds.Size.Should().Be(new Size(80, 24));
                level.Bounds.Size.Should().Be(new Size(90, 24));
                location.Bounds.Size.Should().Be(new Size(170, 24));
                Required<DatePicker>(control, "TradeFromDate")
                    .SelectedDate.Should().Be(panel.FromDate);
                Required<DatePicker>(control, "TradeToDate")
                    .SelectedDate.Should().Be(panel.ToDate);
                Required<Button>(control, "TradeDeleteSelected")
                    .Bounds.Size.Should().Be(new Size(200, 24));
                Required<Button>(control, "TradeSelectAll")
                    .Bounds.Size.Should().Be(new Size(200, 24));

                overview.RowDefinitions[1].Height.Should().Be(
                    new GridLength(5));
                overview.RowDefinitions[2].Height.Should().Be(
                    new GridLength(125));
                overview.RowDefinitions[2].ActualHeight.Should().Be(125);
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
            var control = new TradeControl { DataContext = panel };
            var window = Show(control, 1010, 670);
            try
            {
                var filters = Required<Grid>(control, "TradeFilterRegion");
                filters.Margin.Should().Be(default(Thickness));
                filters.RowDefinitions.Select(row => row.Height)
                    .Should().Equal(
                        new GridLength(30),
                        new GridLength(30),
                        new GridLength(30));

                var searchRow = Required<StackPanel>(control, "TradeSearchRow");
                searchRow.Orientation.Should().Be(Orientation.Horizontal);
                searchRow.VerticalAlignment.Should().Be(VerticalAlignment.Top);
                searchRow.Margin.Should().Be(new Thickness(10, 6, 10, 0));
                Required<TextBlock>(control, "TradeFilterIcon")
                    .Bounds.Size.Should().Be(new Size(20, 20));
                Required<Grid>(control, "TradeResetFilters")
                    .Margin.Should().Be(new Thickness(5, 0));
                var filtering = Required<TextBlock>(
                    control,
                    "TradeFilteringIndicator");
                filtering.Height.Should().Be(20);
                filtering.Margin.Should().Be(new Thickness(5, 0));
                filtering.IsVisible.Should().BeFalse();

                var selectorRow = Required<StackPanel>(
                    control,
                    "TradeSelectorRow");
                selectorRow.VerticalAlignment.Should().Be(VerticalAlignment.Top);
                selectorRow.Margin.Should().Be(new Thickness(35, 6, 10, 0));
                Required<ComboBox>(control, "TradeTierSelector")
                    .Bounds.Size.Should().Be(new Size(80, 24));
                Required<ComboBox>(control, "TradeLevelSelector")
                    .Bounds.Size.Should().Be(new Size(90, 24));
                Required<ComboBox>(control, "TradeLocationSelector")
                    .Bounds.Size.Should().Be(new Size(170, 24));

                var dateRow = Required<StackPanel>(control, "TradeDateRow");
                dateRow.Height.Should().Be(30);
                dateRow.Margin.Should().Be(new Thickness(35, 6, 0, 0));
                Required<DatePicker>(control, "TradeFromDate")
                    .Bounds.Height.Should().Be(26);
                var to = Required<TextBlock>(control, "TradeToLabel");
                to.Margin.Should().Be(new Thickness(5, 0, 0, 0));
                to.Inlines.Should().NotBeNull().And.HaveCount(2);
                to.Inlines!.OfType<Avalonia.Controls.Documents.Run>()
                    .Select(run => run.Text)
                    .Should().Equal(panel.Text.To, " ");
                var toDate = Required<DatePicker>(control, "TradeToDate");
                toDate.Bounds.Height.Should().Be(26);
                toDate.Margin.Should().Be(new Thickness(5, 0, 0, 0));

                var scrollRegion = Required<Grid>(
                    control,
                    "TradeOverviewScrollRegion");
                Grid.GetRow(scrollRegion).Should().Be(0);
                Grid.GetRowSpan(scrollRegion).Should().Be(2);
                scrollRegion.Margin.Should().Be(new Thickness(0, 5, 0, 6));
                var count = Required<StackPanel>(control, "TradeCountOverlay");
                count.Orientation.Should().Be(Orientation.Horizontal);
                count.Height.Should().Be(28);
                count.VerticalAlignment.Should().Be(VerticalAlignment.Bottom);
                count.HorizontalAlignment.Should().Be(HorizontalAlignment.Right);
                Required<TextBlock>(control, "TradeCountText").Text
                    .Should().Be(panel.CountText);
                var countIcon = Required<Grid>(control, "TradeCountIcon");
                countIcon.Bounds.Size.Should().Be(new Size(16, 16));
                countIcon.Margin.Should().Be(new Thickness(0, 0, 27, 0));

                var history = Required<ListBox>(control, "TradeHistoryList");
                history.GetVisualParent().Should().BeOfType<Grid>()
                    .Which.Children.Should().ContainSingle()
                    .Which.Should().BeSameAs(history);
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
            var control = new TradeControl { DataContext = panel };
            var window = Show(control, 1010, 670);
            try
            {
                var search = Required<TextBox>(control, "TradeSearchBox");
                var expected = new InputElement[]
                {
                    Required<ComboBox>(control, "TradeTierSelector"),
                    Required<ComboBox>(control, "TradeLevelSelector"),
                    Required<ComboBox>(control, "TradeLocationSelector"),
                    Required<Button>(control, "TradeDeleteSelected"),
                    Required<Button>(control, "TradeSelectAll")
                };

                Required<Button>(control, "TradeDeleteSelected")
                    .IsEnabled.Should().BeTrue();
                Required<Button>(control, "TradeSelectAll")
                    .IsEnabled.Should().BeTrue();
                Required<Button>(control, "TradeExportCsv")
                    .IsEnabled.Should().BeTrue();

                search.Focus().Should().BeTrue();
                foreach (var next in expected)
                {
                    PressTab(window);
                    window.FocusManager!.GetFocusedElement()
                        .Should().BeSameAs(next);
                }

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
                var columns = Required<StackPanel>(
                    control,
                    "TradeOverviewStatisticsColumns");
                columns.Orientation.Should().Be(Orientation.Horizontal);
                columns.Bounds.Height.Should().Be(208);

                var periods = Required<ItemsControl>(
                    control,
                    "TradeOverviewPeriods");
                periods.Margin.Should().Be(new Thickness(0, 26, 20, 0));
                periods.Items.Count.Should().Be(7);
                control.GetVisualDescendants()
                    .OfType<Grid>()
                    .Where(grid => grid.Name == "TradeOverviewPeriodNameRow")
                    .Should().HaveCount(7)
                    .And.OnlyContain(row => row.Bounds.Height == 26);

                var metrics = Required<ItemsControl>(
                    control,
                    "TradeOverviewMetrics");
                metrics.Items.Count.Should().Be(4);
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

                var metricColumns = control.GetVisualDescendants()
                    .OfType<StackPanel>()
                    .Where(column => column.Name == "TradeOverviewMetricColumn")
                    .ToArray();
                metricColumns.Should().HaveCount(4)
                    .And.OnlyContain(column =>
                        column.Margin == new Thickness(5, 0));
                var metricHeaders = control.GetVisualDescendants()
                    .OfType<TextBlock>()
                    .Where(header => header.Name == "TradeOverviewMetricHeader")
                    .ToArray();
                metricHeaders.Should().HaveCount(4)
                    .And.OnlyContain(header =>
                        header.MinWidth == 100
                        && header.Bounds.Height == 26
                        && header.FontSize == 14
                        && header.FontWeight == FontWeight.Bold);
                metricHeaders.Select(header => header.Text).Should().Equal(
                    panel.Text.Sold,
                    panel.Text.Bought,
                    panel.Text.Tax,
                    panel.Text.NetProfit);

                control.GetVisualDescendants()
                    .OfType<StackPanel>()
                    .Where(row => row.Name == "TradeOverviewMetricValueRow")
                    .Should().HaveCount(28)
                    .And.OnlyContain(row => row.Bounds.Height == 26);
                control.GetVisualDescendants()
                    .OfType<Image>()
                    .Where(image =>
                        image.Name == "TradeOverviewMetricSilverIcon")
                    .Should().HaveCount(28)
                    .And.OnlyContain(image =>
                        image.Width == 16
                        && image.Height == 21
                        && image.Margin == new Thickness(5, 0));
                var metricValues = control.GetVisualDescendants()
                    .OfType<TextBlock>()
                    .Where(value => value.Name == "TradeOverviewMetricValue")
                    .ToArray();
                metricValues.Should().HaveCount(28)
                    .And.OnlyContain(value =>
                        value.Bounds.Height == 19
                        && value.FontSize == 14
                        && value.FontWeight == FontWeight.Light);
                metricValues.Select(value => value.Text)
                    .Should().BeEquivalentTo(
                        panel.OverviewMetrics.SelectMany(metric =>
                            metric.Values.Select(value => value.Text)));
                metricValues.Select(value =>
                        ((ISolidColorBrush) value.Foreground!).Color)
                    .Should().Equal(
                        Enumerable.Repeat(Color.Parse("#35DB6C"), 7)
                            .Concat(Enumerable.Repeat(
                                Color.Parse("#FA494C"),
                                14))
                            .Concat(Enumerable.Repeat(
                                Color.Parse("#63B0E3"),
                                7)));

                AssertMostExpensiveCard(
                    control,
                    "Sale",
                    panel.MostExpensiveSale!,
                    "#35DB6C");
                AssertMostExpensiveCard(
                    control,
                    "Purchase",
                    panel.MostExpensivePurchase!,
                    "#FA494C");
                Required<StackPanel>(control, "TradeMostExpensiveSection")
                    .Margin.Should().Be(new Thickness(0, 15));
                Required<StackPanel>(control, "TradeMostExpensivePurchaseCard")
                    .Margin.Should().Be(new Thickness(5, 7, 5, 0));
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
                    var overview = Required<Grid>(
                        control,
                        "TradeOverviewRoot");
                    root.Bounds.Size.Should().Be(new Size(width, height));
                    root.RowDefinitions[0].ActualHeight.Should().Be(96);
                    root.RowDefinitions[1].ActualHeight.Should().Be(4);
                    overview.RowDefinitions[2].ActualHeight.Should().Be(125);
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
                scroll.Margin.Should().Be(new Thickness(10));
                scroll.HorizontalScrollBarVisibility.Should().Be(
                    ScrollBarVisibility.Disabled);
                scroll.VerticalScrollBarVisibility.Should().Be(
                    ScrollBarVisibility.Auto);
                Required<TextBlock>(control, "TradeProfitOverTimeTitle")
                    .FontSize.Should().Be(18);
                Required<TextBlock>(control, "TradeProfitOverTimeTitle")
                    .FontWeight.Should().Be(FontWeight.SemiBold);
                Required<ComboBox>(control, "TradeAggregationSelector")
                    .Bounds.Size.Should().Be(new Size(140, 24));
                Required<Border>(control, "TradeProfitOverTimeChartBorder")
                    .Bounds.Height.Should().Be(320);
                Required<Border>(control, "TradeDiagramsSeparator")
                    .Bounds.Height.Should().Be(4);
                Required<TextBlock>(control, "TradeTimeOfDayTitle")
                    .FontSize.Should().Be(18);
                Required<ComboBox>(control, "TradeTimeOfDayModeSelector")
                    .Bounds.Size.Should().Be(new Size(140, 24));
                Required<ComboBox>(control, "TradeTimeOfDayMetricSelector")
                    .Bounds.Size.Should().Be(new Size(210, 24));

                var heatmapBorder = Required<Border>(
                    control,
                    "TradeTimeOfDayHeatmapBorder");
                var hourlyBorder = Required<Border>(
                    control,
                    "TradeTimeOfDayHourlyBorder");
                heatmapBorder.Bounds.Height.Should().Be(380);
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
                hourlyBorder.Bounds.Height.Should().Be(380);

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
                trigger.Bounds.Size.Should().Be(new Size(20, 20));
                overlay.IsVisible.Should().BeFalse();
                overlay.Margin.Should().Be(new Thickness(0, 35, 0, 0));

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
                scroll.Margin.Should().Be(new Thickness(10, 0, 0, 0));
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
                    title.FontSize.Should().Be(16);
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
                    list.Margin.Should().Be(new Thickness(0, 12, 0, 0));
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

                foreach (var separatorName in new[]
                         {
                             "TradeProfitRankingSeparator",
                             "TradeLossRankingSeparator",
                             "TradeRoiRankingSeparator",
                             "TradeSoldVolumeRankingSeparator"
                         })
                {
                    var separator = Required<Border>(control, separatorName);
                    separator.Height.Should().Be(4);
                    separator.Background.Should().BeAssignableTo<
                            ISolidColorBrush>()
                        .Which.Color.Should().Be(Color.Parse("#185D8B"));
                }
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
                    Required<Grid>(control, "TradeResetFilters"));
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
            var control = new TradeControl { DataContext = panel };
            var window = Show(control, 1010, 670);
            try
            {
                foreach (var separatorName in new[]
                         {
                             "TradeSettingsSeparator",
                             "TradeManualSeparator",
                             "TradeExportSeparator"
                         })
                {
                    Required<Border>(control, separatorName)
                        .Height.Should().Be(4);
                }

                foreach (var titleName in new[]
                         {
                             "TradeSettingsTitle",
                             "TradeManualTitle",
                             "TradeExportTitle"
                         })
                {
                    var title = Required<TextBlock>(control, titleName);
                    title.Height.Should().Be(20);
                    title.FontSize.Should().Be(14);
                    title.FontWeight.Should().Be(FontWeight.Light);
                    title.Foreground.Should().BeAssignableTo<
                            ISolidColorBrush>()
                        .Which.Color.Should().Be(Color.Parse("#63B0E3"));
                }

                Required<TextBox>(control, "TradeMarketTaxRate")
                    .Bounds.Size.Should().Be(new Size(25, 20));
                Required<TextBox>(control, "TradeMarketTaxSetupRate")
                    .Bounds.Size.Should().Be(new Size(25, 20));
                Required<ComboBox>(control, "TradeRetentionSelector")
                    .Bounds.Size.Should().Be(new Size(200, 26));
                Required<ComboBox>(control, "TradeManualTypeSelector")
                    .Bounds.Size.Should().Be(new Size(200, 26));
                Required<TextBox>(control, "TradeManualDescription")
                    .Bounds.Size.Should().Be(new Size(300, 40));
                Required<Button>(control, "TradeAddManual")
                    .Bounds.Size.Should().Be(new Size(200, 24));
                Required<Button>(control, "TradeExportCsv")
                    .Bounds.Size.Should().Be(new Size(200, 24));
                panel.RetentionOptions.Select(option => option.Value)
                    .Should().Equal(0, 7, 14, 30, 60, 90, 180, 365);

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

                var scroll = Required<ScrollViewer>(
                    control,
                    "TradeOverviewScrollViewer");
                scroll.Extent.Height.Should().BeGreaterThan(
                    scroll.Viewport.Height);
                Required<StackPanel>(control, "TradeManualSection")
                    .BringIntoView();
                Dispatcher.UIThread.RunJobs();
                scroll.Offset.Y.Should().BeGreaterThan(0);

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

                Required<StackPanel>(control, "TradeExportSection")
                    .BringIntoView();
                Dispatcher.UIThread.RunJobs();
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
                Required<Grid>(control, "TradeOverviewRoot")
                    .RowDefinitions[2].ActualHeight.Should().BeApproximately(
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

    private static void AssertMostExpensiveCard(
        TradeControl control,
        string kind,
        TradeMostExpensiveViewModel expected,
        string expectedValueColor)
    {
        var title = Required<TextBlock>(
            control,
            $"TradeMostExpensive{kind}Title");
        title.MinWidth.Should().Be(250);
        title.Bounds.Height.Should().Be(21);
        title.FontSize.Should().Be(14);
        title.FontWeight.Should().Be(FontWeight.Bold);
        title.Foreground.Should().BeAssignableTo<ISolidColorBrush>()
            .Which.Color.Should().Be(Color.Parse("#DDE3E9"));

        Required<StackPanel>(control, $"TradeMostExpensive{kind}Content")
            .Bounds.Height.Should().Be(50);
        Required<Grid>(control, $"TradeMostExpensive{kind}ItemSlot")
            .Bounds.Size.Should().Be(new Size(50, 50));
        var itemIcon = Required<Image>(
            control,
            $"TradeMostExpensive{kind}ItemIcon");
        itemIcon.Width.Should().Be(50);
        itemIcon.Height.Should().Be(50);
        var silver = Required<Image>(
            control,
            $"TradeMostExpensive{kind}SilverIcon");
        silver.Width.Should().Be(16);
        silver.Height.Should().Be(16);
        silver.Margin.Should().Be(new Thickness(5, 0));
        Required<TextBlock>(control, $"TradeMostExpensive{kind}Tier")
            .Text.Should().Be(expected.TierLevel);
        Required<TextBlock>(control, $"TradeMostExpensive{kind}ItemName")
            .Text.Should().Be(expected.ItemName);
        var value = Required<TextBlock>(
            control,
            $"TradeMostExpensive{kind}Value");
        value.Text.Should().Be(expected.ValueText);
        value.FontSize.Should().Be(14);
        value.FontWeight.Should().Be(FontWeight.Light);
        value.Foreground.Should().BeAssignableTo<ISolidColorBrush>()
            .Which.Color.Should().Be(Color.Parse(expectedValueColor));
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
