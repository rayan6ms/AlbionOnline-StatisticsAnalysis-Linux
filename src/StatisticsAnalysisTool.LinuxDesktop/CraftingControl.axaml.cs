using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;

namespace StatisticsAnalysisTool.LinuxDesktop;

public partial class CraftingControl : UserControl
{
    public CraftingControl()
    {
        InitializeComponent();
        BlackMarketItemsListBox.ContainerPrepared += BlackMarketItemsListBox_ContainerPrepared;
    }

    private void BlackMarketItemsListBox_ContainerPrepared(object? sender, ContainerPreparedEventArgs e)
    {
        if (DataContext is CraftingPanelViewModel vm
            && e.Container.DataContext is BlackMarketItemRowViewModel row)
        {
            vm.BlackMarket.EnsureRowIconLoaded(row);
        }
    }

    private void CraftingItemSearchTextBox_GotFocus(object? sender, FocusChangedEventArgs e)
    {
        if (DataContext is CraftingPanelViewModel vm)
        {
            vm.OpenItemSearch();
        }
    }

    private void CraftingItemSearchListBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (DataContext is not CraftingPanelViewModel vm
            || sender is not ListBox listBox
            || listBox.SelectedItem is not CraftingItemSearchResultViewModel item)
        {
            return;
        }

        vm.SelectItemSearchResult(item);
        listBox.SelectedItem = null;
    }

    private void CraftingLocationSearchTextBox_GotFocus(object? sender, FocusChangedEventArgs e)
    {
        if (DataContext is CraftingPanelViewModel vm)
        {
            vm.OpenCraftingLocationSearch();
        }
    }

    private void CraftingLocationListBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (DataContext is not CraftingPanelViewModel vm
            || sender is not ListBox listBox
            || listBox.SelectedItem is not CraftingLocationOptionViewModel location)
        {
            return;
        }

        vm.SelectCraftingLocation(location);
        listBox.SelectedItem = null;
    }

    private void SellPriceOptionsListBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (DataContext is not CraftingPanelViewModel vm
            || sender is not ListBox listBox
            || listBox.SelectedItem is not CraftingPriceOptionViewModel option)
        {
            return;
        }

        vm.SelectSellPriceOption(option);
        listBox.SelectedItem = null;
    }

    private void SavedCraftingsListBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (DataContext is not CraftingPanelViewModel vm
            || sender is not ListBox listBox
            || listBox.SelectedItem is not SavedCraftingRowViewModel row)
        {
            return;
        }

        vm.LoadSavedCrafting(row);
    }

    private async void CopyTextBlockToClipboard_PointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (sender is not TextBlock { Text: { } text } || string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is not null)
        {
            await clipboard.SetTextAsync(text);
        }

        e.Handled = true;
    }
}
