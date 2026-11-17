using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;

namespace StatisticsAnalysisTool.LinuxDesktop;

public partial class ItemSearchControl : UserControl
{
    public ItemSearchControl()
    {
        InitializeComponent();
        ItemRows.ContainerPrepared += ItemRows_ContainerPrepared;
        ItemRows.AddHandler(
            InputElement.KeyDownEvent,
            ItemRows_KeyDown,
            RoutingStrategies.Tunnel,
            handledEventsToo: true);
    }

    private void ItemRows_ContainerPrepared(
        object? sender,
        ContainerPreparedEventArgs e)
    {
        if (DataContext is ItemSearchPanelViewModel panel
            && e.Container.DataContext is ItemSearchRowViewModel row)
        {
            panel.EnsureRowImageLoaded(row);
        }
    }

    private void ResetButton_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ItemSearchPanelViewModel panel)
        {
            panel.Reset();
        }
    }

    private async void ItemRows_DoubleTapped(
        object? sender,
        TappedEventArgs e)
    {
        if (DataContext is ItemSearchPanelViewModel panel
            && ItemRows.SelectedItem is ItemSearchRowViewModel row)
        {
            await panel.OpenAsync(row);
        }
    }

    private async void ItemRow_AutomationInvoked(object? sender, EventArgs e)
    {
        if (DataContext is ItemSearchPanelViewModel panel
            && sender is AccessibleInvokeGrid
            {
                DataContext: ItemSearchRowViewModel row
            })
        {
            await panel.OpenAsync(row);
        }
    }

    private async void ItemRows_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Return)
            || DataContext is not ItemSearchPanelViewModel panel
            || ItemRows.SelectedItem is not ItemSearchRowViewModel row)
        {
            return;
        }

        e.Handled = true;
        await panel.OpenAsync(row);
    }

    private void FavoriteState_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ItemSearchPanelViewModel panel
            && sender is CheckBox
            {
                DataContext: ItemSearchRowViewModel row,
                IsChecked: { } isChecked
            })
        {
            panel.SetFavorite(row, isChecked);
        }
    }

    private void AlertState_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ItemSearchPanelViewModel panel
            && sender is CheckBox
            {
                DataContext: ItemSearchRowViewModel row,
                IsChecked: { } isChecked
            })
        {
            panel.SetAlert(row, isChecked, row.AlertMinSellPrice);
        }
    }

    private void AlertThreshold_LostFocus(
        object? sender,
        RoutedEventArgs e)
    {
        if (DataContext is ItemSearchPanelViewModel panel
            && sender is TextBox
            {
                DataContext: ItemSearchRowViewModel row,
                Text: { } text
            }
            && row.IsAlertActive
            && int.TryParse(text, out var threshold))
        {
            panel.SetAlert(row, true, threshold);
        }
    }

    private void AlertThreshold_TextChanged(
        object? sender,
        TextChangedEventArgs e)
    {
        if (sender is not TextBox { Text: { } text } textBox)
        {
            return;
        }

        if (!text.All(char.IsDigit))
        {
            textBox.Text = new string(text.Where(char.IsDigit).ToArray());
            textBox.CaretIndex = textBox.Text.Length;
        }

        if (textBox.DataContext is ItemSearchRowViewModel row
            && int.TryParse(textBox.Text, out var threshold))
        {
            row.SetAlertMinSellPrice(threshold);
        }
    }

    private void InformationTrigger_PointerEntered(
        object? sender,
        PointerEventArgs e)
    {
        if (DataContext is ItemSearchPanelViewModel panel)
        {
            panel.ShowInformationOverlay();
        }
    }

    private void InformationTrigger_PointerExited(
        object? sender,
        PointerEventArgs e)
    {
        if (DataContext is ItemSearchPanelViewModel panel)
        {
            panel.HideInformationOverlay();
        }
    }

    private void InformationTrigger_GotFocus(
        object? sender,
        FocusChangedEventArgs e)
    {
        if (DataContext is ItemSearchPanelViewModel panel)
        {
            panel.ShowInformationOverlay();
        }
    }

    private void InformationTrigger_LostFocus(
        object? sender,
        RoutedEventArgs e)
    {
        if (DataContext is ItemSearchPanelViewModel panel)
        {
            panel.HideInformationOverlay();
        }
    }

    private void InformationTrigger_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ItemSearchPanelViewModel panel)
        {
            panel.ShowInformationOverlay();
        }
    }

    private void ItemSearchControl_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape
            && DataContext is ItemSearchPanelViewModel
            {
                ShowInformation: true
            } panel)
        {
            panel.HideInformationOverlay();
            e.Handled = true;
        }
    }

    private void ItemSearchControl_AttachedToVisualTree(
        object? sender,
        VisualTreeAttachmentEventArgs e)
    {
        if (DataContext is ItemSearchPanelViewModel { IsFixture: true })
        {
            Dispatcher.UIThread.Post(() => SearchBox.Focus());
        }
    }
}
