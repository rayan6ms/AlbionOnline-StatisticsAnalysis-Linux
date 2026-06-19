using Avalonia.Controls;
using Avalonia.Interactivity;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;

namespace StatisticsAnalysisTool.LinuxDesktop;

public partial class ItemDetailsControl : UserControl
{
    public ItemDetailsControl()
    {
        InitializeComponent();
    }

    private void SortHeader_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ItemDetailsPanelViewModel vm
            && sender is Button { Tag: string column })
        {
            vm.SortBy(column);
        }
    }

    private void PriceAlert_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ItemDetailsPanelViewModel vm)
        {
            vm.TogglePriceAlert();
        }
    }

    private void AvailabilityAlert_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ItemDetailsPanelViewModel vm)
        {
            vm.ToggleAvailabilityAlert();
        }
    }

    private void BlackMarketAlert_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ItemDetailsPanelViewModel vm)
        {
            vm.ToggleBlackMarketBuyOrderAlert();
        }
    }
}
