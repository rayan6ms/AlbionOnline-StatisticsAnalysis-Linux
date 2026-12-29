using System.Globalization;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using StatisticsAnalysisTool.ApplicationCore.Trade;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;

namespace StatisticsAnalysisTool.LinuxDesktop;

public partial class TradeControl : UserControl
{
    private CancellationTokenSource? _searchCancellation;
    private bool _updatingFromPresentation;

    public TradeControl()
    {
        InitializeComponent();
        TradeHistoryList.ContainerPrepared += TradeHistoryList_ContainerPrepared;
        TradeHistoryList.ContainerClearing += TradeHistoryList_ContainerClearing;
        TradeOverviewSplitter.DragStarted += TradeOverviewSplitter_DragStarted;
        TradeOverviewSplitter.DragCompleted += TradeOverviewSplitter_DragCompleted;
        TradeOverviewSplitter.KeyUp += TradeOverviewSplitter_KeyUp;
        TradeOverviewSplitter.LostFocus += TradeOverviewSplitter_LostFocus;
    }

    protected override void OnDetachedFromVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        _searchCancellation?.Cancel();
        _searchCancellation?.Dispose();
        _searchCancellation = null;
        if (DataContext is TradePanelViewModel panel)
        {
            panel.EndSplitterDrag();
        }

        base.OnDetachedFromVisualTree(e);
    }

    private static void TradeHistoryList_ContainerPrepared(
        object? sender,
        ContainerPreparedEventArgs e)
    {
        if (e.Container.DataContext is TradeRowViewModel row)
        {
            row.Image.Activate();
        }
    }

    private static void TradeHistoryList_ContainerClearing(
        object? sender,
        ContainerClearingEventArgs e)
    {
        if (e.Container.DataContext is TradeRowViewModel row)
        {
            row.Image.Deactivate();
        }
    }

    private void TradeOverviewSplitter_DragStarted(
        object? sender,
        VectorEventArgs e)
    {
        if (DataContext is TradePanelViewModel panel)
        {
            panel.BeginSplitterDrag();
        }
    }

    private void TradeOverviewSplitter_DragCompleted(
        object? sender,
        VectorEventArgs e)
    {
        if (DataContext is TradePanelViewModel panel)
        {
            panel.EndSplitterDrag();
        }
    }

    private void TradeOverviewSplitter_KeyUp(
        object? sender,
        KeyEventArgs e)
    {
        if (DataContext is TradePanelViewModel panel)
        {
            panel.EndSplitterDrag();
        }
    }

    private void TradeOverviewSplitter_LostFocus(
        object? sender,
        RoutedEventArgs e)
    {
        if (DataContext is TradePanelViewModel panel)
        {
            panel.EndSplitterDrag();
        }
    }

    private async void TradeSearchBox_TextChanged(
        object? sender,
        TextChangedEventArgs e)
    {
        if (_updatingFromPresentation
            || DataContext is not TradePanelViewModel panel
            || sender is not TextBox search
            || string.Equals(search.Text, panel.SearchText, StringComparison.Ordinal))
        {
            return;
        }

        _searchCancellation?.Cancel();
        _searchCancellation?.Dispose();
        var cts = new CancellationTokenSource();
        _searchCancellation = cts;
        var token = cts.Token;
        try
        {
            await Task.Delay(150, token);
            await panel.SetSearchAsync(search.Text, token);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async void TradeResetFilters_PointerReleased(
        object? sender,
        PointerReleasedEventArgs e)
    {
        if (DataContext is TradePanelViewModel panel)
        {
            await panel.ResetFiltersAsync();
            SynchronizeFilterControls(panel);
        }
    }

    private async void TradeResetFiltersButton_Click(
        object? sender,
        RoutedEventArgs e)
    {
        if (DataContext is TradePanelViewModel panel)
        {
            await panel.ResetFiltersAsync();
            SynchronizeFilterControls(panel);
        }
    }

    private void TradeFilterCardToggle_Click(
        object? sender,
        RoutedEventArgs e)
    {
        if (DataContext is TradePanelViewModel panel)
        {
            panel.IsFilterCardExpanded = !panel.IsFilterCardExpanded;
        }
    }

    private async void TradeMonitoringActivationToggle_Click(
        object? sender,
        RoutedEventArgs e)
    {
        if (DataContext is TradePanelViewModel panel)
        {
            var current = panel.Current.Settings;
            await panel.UpdateSettingsAsync(current with
            {
                IsTradeMonitoringActive = !current.IsTradeMonitoringActive
            });
        }
    }

    private async void TradeDeleteSelected_Click(
        object? sender,
        RoutedEventArgs e)
    {
        if (DataContext is TradePanelViewModel panel)
        {
            await panel.DeleteSelectedAsync();
        }
    }

    private async void TradeSelectAll_Click(
        object? sender,
        RoutedEventArgs e)
    {
        if (DataContext is TradePanelViewModel panel)
        {
            await panel.ToggleVisibleSelectionAsync();
        }
    }

    private async void TradeTierSelector_SelectionChanged(
        object? sender,
        SelectionChangedEventArgs e)
    {
        if (!_updatingFromPresentation
            && DataContext is TradePanelViewModel panel
            && sender is ComboBox
            {
                SelectedItem: TradeFilterOptionViewModel<int> option
            }
            && option.Value != panel.SelectedTierOption.Value)
        {
            await panel.SetTierAsync(option.Value);
        }
    }

    private async void TradeLevelSelector_SelectionChanged(
        object? sender,
        SelectionChangedEventArgs e)
    {
        if (!_updatingFromPresentation
            && DataContext is TradePanelViewModel panel
            && sender is ComboBox
            {
                SelectedItem: TradeFilterOptionViewModel<int> option
            }
            && option.Value != panel.SelectedLevelOption.Value)
        {
            await panel.SetLevelAsync(option.Value);
        }
    }

    private async void TradeLocationSelector_SelectionChanged(
        object? sender,
        SelectionChangedEventArgs e)
    {
        if (!_updatingFromPresentation
            && DataContext is TradePanelViewModel panel
            && sender is ComboBox
            {
                SelectedItem:
                    TradeFilterOptionViewModel<TradeMarketLocation> option
            }
            && option.Value != panel.SelectedLocationOption.Value)
        {
            await panel.SetLocationAsync(option.Value);
        }
    }

    private async void TradeAggregationSelector_SelectionChanged(
        object? sender,
        SelectionChangedEventArgs e)
    {
        if (!_updatingFromPresentation
            && DataContext is TradePanelViewModel panel
            && sender is ComboBox
            {
                SelectedItem:
                    TradeFilterOptionViewModel<TradeProfitTimeAggregation>
                    option
            }
            && option.Value != panel.SelectedAggregationOption.Value)
        {
            await panel.SetAggregationAsync(option.Value);
            SynchronizeDiagramControls(panel);
        }
    }

    private void TradeTimeOfDayModeSelector_SelectionChanged(
        object? sender,
        SelectionChangedEventArgs e)
    {
        if (!_updatingFromPresentation
            && DataContext is TradePanelViewModel panel
            && sender is ComboBox
            {
                SelectedItem:
                    TradeFilterOptionViewModel<TradeTimeOfDayChartMode> option
            }
            && option.Value != panel.SelectedTimeOfDayModeOption.Value)
        {
            panel.SetTimeOfDayPresentation(
                option.Value,
                panel.SelectedTimeOfDayMetricOption.Value);
            SynchronizeDiagramControls(panel);
        }
    }

    private void TradeTimeOfDayMetricSelector_SelectionChanged(
        object? sender,
        SelectionChangedEventArgs e)
    {
        if (!_updatingFromPresentation
            && DataContext is TradePanelViewModel panel
            && sender is ComboBox
            {
                SelectedItem:
                    TradeFilterOptionViewModel<TradeTimeOfDayMetric> option
            }
            && option.Value != panel.SelectedTimeOfDayMetricOption.Value)
        {
            panel.SetTimeOfDayPresentation(
                panel.SelectedTimeOfDayModeOption.Value,
                option.Value);
            SynchronizeDiagramControls(panel);
        }
    }

    private void TradeDiagramChart_PointerWheelChanged(
        object? sender,
        PointerWheelEventArgs e)
    {
        var steps = Math.Max(1, (int)Math.Round(Math.Abs(e.Delta.Y)));
        for (var index = 0; index < steps; index++)
        {
            if (e.Delta.Y > 0)
            {
                TradeDiagramsScrollViewer.LineUp();
            }
            else
            {
                TradeDiagramsScrollViewer.LineDown();
            }
        }

        e.Handled = true;
    }

    private void TradeInformationTrigger_PointerEntered(
        object? sender,
        PointerEventArgs e)
    {
        if (DataContext is TradePanelViewModel panel)
        {
            panel.ShowInformation();
        }
    }

    private void TradeInformationTrigger_PointerExited(
        object? sender,
        PointerEventArgs e)
    {
        if (DataContext is TradePanelViewModel panel)
        {
            panel.HideInformation();
        }
    }

    private async void TradeDate_SelectedDateChanged(
        object? sender,
        DatePickerSelectedValueChangedEventArgs e)
    {
        if (_updatingFromPresentation
            || DataContext is not TradePanelViewModel panel
            || TradeFromDate.SelectedDate is not { } from
            || TradeToDate.SelectedDate is not { } to)
        {
            return;
        }

        if ((ReferenceEquals(sender, TradeFromDate) && from.Date == panel.FromDate.Date)
            || (ReferenceEquals(sender, TradeToDate) && to.Date == panel.ToDate.Date)
            || (from.Date == panel.FromDate.Date && to.Date == panel.ToDate.Date))
        {
            return;
        }

        try
        {
            await panel.SetDateRangeAsync(from.DateTime, to.DateTime);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async void TradeRowSelection_Changed(
        object? sender,
        EventArgs e)
    {
        if (DataContext is TradePanelViewModel panel
            && sender is TradeHistoryRowControl
            {
                DataContext: TradeRowViewModel row
            } rowControl
            && row.IsSelected != rowControl.IsSelectionChecked)
        {
            await panel.SetRowSelectedAsync(
                row.Id,
                rowControl.IsSelectionChecked);
        }
    }

    private async void TradeAddManual_Click(
        object? sender,
        RoutedEventArgs e)
    {
        if (DataContext is TradePanelViewModel panel
            && long.TryParse(
                TradeManualValue.Text,
                NumberStyles.Integer | NumberStyles.AllowThousands,
                CultureInfo.CurrentCulture,
                out var value))
        {
            var type = TradeManualTypeSelector.SelectedIndex == 1
                ? TradeRecordType.ManualBuy
                : TradeRecordType.ManualSell;
            await panel.AddManualAsync(
                type,
                value,
                TradeManualDescription.Text);
        }
    }

    private async void TradeExportCsv_Click(
        object? sender,
        RoutedEventArgs e)
    {
        if (DataContext is TradePanelViewModel panel)
        {
            await panel.ExportCsvAsync();
        }
    }

    private async void TradeTimeRangePreset_Click(
        object? sender,
        RoutedEventArgs e)
    {
        if (DataContext is TradePanelViewModel panel
            && sender is Control
            {
                DataContext: TradeTimeRangePresetOptionViewModel option
            })
        {
            await panel.ApplyTimeRangePresetAsync(option.Preset);
            SynchronizeFilterControls(panel);
        }
    }

    private async void TradeTierChip_Click(
        object? sender,
        RoutedEventArgs e)
    {
        if (DataContext is TradePanelViewModel panel
            && sender is Control
            {
                DataContext: TradeMultiSelectChipViewModel<int> chip
            })
        {
            await panel.ToggleTierChipAsync(chip.Value);
            SynchronizeFilterControls(panel);
        }
    }

    private async void TradeEnchantmentChip_Click(
        object? sender,
        RoutedEventArgs e)
    {
        if (DataContext is TradePanelViewModel panel
            && sender is Control
            {
                DataContext: TradeMultiSelectChipViewModel<int> chip
            })
        {
            await panel.ToggleEnchantmentChipAsync(chip.Value);
            SynchronizeFilterControls(panel);
        }
    }

    private async void TradeLocationChip_Click(
        object? sender,
        RoutedEventArgs e)
    {
        if (DataContext is TradePanelViewModel panel
            && sender is Control
            {
                DataContext: TradeMultiSelectChipViewModel<TradeMarketLocation> chip
            })
        {
            await panel.ToggleLocationChipAsync(chip.Value);
            SynchronizeFilterControls(panel);
        }
    }

    private void TradeLocationColumnHeader_Click(
        object? sender,
        RoutedEventArgs e)
    {
        if (DataContext is TradePanelViewModel panel
            && sender is Button { Tag: string column })
        {
            panel.SortLocationsBy(column);
        }
    }

    private async void TradeSettings_Click(
        object? sender,
        RoutedEventArgs e)
    {
        if (DataContext is not TradePanelViewModel panel)
        {
            return;
        }

        var current = panel.Current.Settings;
        await panel.UpdateSettingsAsync(current with
        {
            IsTradeMonitoringActive =
                TradeMonitoringActiveSetting.IsChecked == true,
            IsPlayerTradeMonitoringActive =
                TradePlayerMonitoringActiveSetting.IsChecked == true,
            IgnoreMailsWithZeroValues =
                TradeIgnoreZeroMailSetting.IsChecked == true
        });
    }

    private async void TradeRetentionSelector_SelectionChanged(
        object? sender,
        SelectionChangedEventArgs e)
    {
        if (!_updatingFromPresentation
            && DataContext is TradePanelViewModel panel
            && sender is ComboBox
            {
                SelectedItem: TradeFilterOptionViewModel<int> option
            }
            && option.Value
            != panel.Current.Settings.DeleteTradesOlderThanSpecifiedDays)
        {
            await panel.SetRetentionAsync(option.Value);
        }
    }

    private async void TradeMarketTaxRate_LostFocus(
        object? sender,
        RoutedEventArgs e)
    {
        if (_updatingFromPresentation
            || DataContext is not TradePanelViewModel panel)
        {
            return;
        }

        if (double.TryParse(
                TradeMarketTaxRate.Text,
                NumberStyles.Float | NumberStyles.AllowThousands,
                CultureInfo.CurrentCulture,
                out var marketTaxRate)
            && double.TryParse(
                TradeMarketTaxSetupRate.Text,
                NumberStyles.Float | NumberStyles.AllowThousands,
                CultureInfo.CurrentCulture,
                out var marketTaxSetupRate))
        {
            await panel.SetMarketTaxRatesAsync(
                marketTaxRate,
                marketTaxSetupRate);
            return;
        }

        TradeMarketTaxRate.Text = panel.Current.Settings.MarketTaxRate
            .ToString(CultureInfo.CurrentCulture);
        TradeMarketTaxSetupRate.Text = panel.Current.Settings.MarketTaxSetupRate
            .ToString(CultureInfo.CurrentCulture);
    }

    private void SynchronizeFilterControls(TradePanelViewModel panel)
    {
        _updatingFromPresentation = true;
        try
        {
            TradeSearchBox.Text = panel.SearchText;
            TradeFromDate.SelectedDate = panel.FromDate;
            TradeToDate.SelectedDate = panel.ToDate;
            TradeRetentionSelector.SelectedItem =
                panel.SelectedRetentionOption;
        }
        finally
        {
            _updatingFromPresentation = false;
        }
    }

    private void SynchronizeDiagramControls(TradePanelViewModel panel)
    {
        _updatingFromPresentation = true;
        try
        {
            TradeAggregationSelector.SelectedItem =
                panel.SelectedAggregationOption;
            TradeTimeOfDayModeSelector.SelectedItem =
                panel.SelectedTimeOfDayModeOption;
            TradeTimeOfDayMetricSelector.SelectedItem =
                panel.SelectedTimeOfDayMetricOption;
        }
        finally
        {
            _updatingFromPresentation = false;
        }
    }
}
