using Avalonia.Controls;
using Avalonia.Interactivity;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;

namespace StatisticsAnalysisTool.LinuxDesktop;

public partial class LoggingControl : UserControl
{
    public LoggingControl()
    {
        InitializeComponent();
        LoggingNotificationList.ContainerPrepared += LoggingNotificationList_ContainerPrepared;
    }

    private static void LoggingNotificationList_ContainerPrepared(
        object? sender,
        ContainerPreparedEventArgs e)
    {
        if (e.Container.DataContext is LoggingNotificationRowViewModel row)
        {
            row.Loot?.Image.EnsureLoaded();
        }
    }

    private void LoggingActivationToggle_Click(
        object? sender,
        RoutedEventArgs e)
    {
        if (DataContext is LoggingPanelViewModel panel)
        {
            panel.ToggleLoggingTracking();
        }
    }

    private void ComparatorActivationToggle_Click(
        object? sender,
        RoutedEventArgs e)
    {
        if (DataContext is LoggingPanelViewModel panel)
        {
            panel.ToggleLootComparatorTracking();
        }
    }

    private async void LoggingResetButton_Click(
        object? sender,
        RoutedEventArgs e)
    {
        if (DataContext is LoggingPanelViewModel panel)
        {
            await panel.ResetAsync();
        }
    }

    private async void LoggingCsvExport_Click(
        object? sender,
        RoutedEventArgs e)
    {
        if (DataContext is LoggingPanelViewModel panel)
        {
            await panel.ExportCsvAsync();
        }
    }

    private async void LoggingJsonExport_Click(
        object? sender,
        RoutedEventArgs e)
    {
        if (DataContext is LoggingPanelViewModel panel)
        {
            await panel.ExportJsonAsync();
        }
    }

    private void ComparatorInfoButton_Click(
        object? sender,
        RoutedEventArgs e)
    {
        if (DataContext is LoggingPanelViewModel panel)
        {
            panel.IsComparatorInfoVisible = !panel.IsComparatorInfoVisible;
        }
    }

    private async void ComparatorLoadText_Click(
        object? sender,
        RoutedEventArgs e)
    {
        if (DataContext is LoggingPanelViewModel panel)
        {
            await panel.ImportChestTextAsync();
        }
    }

    private async void ComparatorUploadChest_Click(
        object? sender,
        RoutedEventArgs e)
    {
        if (DataContext is LoggingPanelViewModel panel)
        {
            await panel.ImportChestFilesAsync();
        }
    }

    private async void ComparatorAddLoot_Click(
        object? sender,
        RoutedEventArgs e)
    {
        if (DataContext is LoggingPanelViewModel panel)
        {
            await panel.ImportLootLogFilesAsync();
        }
    }

    private void ComparatorCompare_Click(
        object? sender,
        RoutedEventArgs e)
    {
        if (DataContext is LoggingPanelViewModel panel)
        {
            panel.Compare();
        }
    }

    private void ComparatorClearChest_Click(
        object? sender,
        RoutedEventArgs e)
    {
        if (DataContext is LoggingPanelViewModel panel)
        {
            panel.ClearChestLogs();
        }
    }

    private void ComparatorClearLoot_Click(
        object? sender,
        RoutedEventArgs e)
    {
        if (DataContext is LoggingPanelViewModel panel)
        {
            panel.ClearAllComparatorLogs();
        }
    }

    private void ComparatorRemovePlayer_Click(
        object? sender,
        RoutedEventArgs e)
    {
        if (DataContext is LoggingPanelViewModel panel
            && sender is Button { Tag: string playerName })
        {
            panel.RemovePlayer(playerName);
        }
    }

    private async void ComparatorSaveState_Click(
        object? sender,
        RoutedEventArgs e)
    {
        if (DataContext is not LoggingPanelViewModel panel
            || TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }

        var dialog = new LootComparatorSaveNameWindow
        {
            DataContext = new LootComparatorSaveNameViewModel(
                panel.Text.SaveComparatorState,
                panel.Text.SaveNamePrompt,
                panel.Text.Save,
                panel.Text.Cancel)
        };
        var name = await dialog.ShowDialog<string?>(owner);
        if (!string.IsNullOrWhiteSpace(name))
        {
            await panel.SaveStateAsync(name);
        }
    }

    private async void ComparatorLoadState_Click(
        object? sender,
        RoutedEventArgs e)
    {
        if (DataContext is LoggingPanelViewModel panel)
        {
            await panel.LoadSelectedStateAsync();
        }
    }

    private async void ComparatorDeleteState_Click(
        object? sender,
        RoutedEventArgs e)
    {
        if (DataContext is LoggingPanelViewModel panel)
        {
            await panel.DeleteSelectedStateAsync();
        }
    }
}
