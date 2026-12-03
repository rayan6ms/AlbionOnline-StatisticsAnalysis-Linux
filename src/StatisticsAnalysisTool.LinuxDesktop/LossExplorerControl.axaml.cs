using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;

namespace StatisticsAnalysisTool.LinuxDesktop;

public partial class LossExplorerControl : UserControl
{
    public LossExplorerControl()
    {
        InitializeComponent();
        LossExplorerEquipmentItems.ElementPrepared += OnCardElementPrepared;
        LossExplorerInventoryItems.ElementPrepared += OnCardElementPrepared;
        LossExplorerCraftingItems.ElementPrepared += OnCardElementPrepared;
        DataContextChanged += OnControlDataContextChanged;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        PropertyChanged -= OnControlPropertyChanged;
        PropertyChanged += OnControlPropertyChanged;
        if (IsVisible && DataContext is LossExplorerPanelViewModel viewModel)
        {
            _ = viewModel.RefreshAsync();
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        PropertyChanged -= OnControlPropertyChanged;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnControlDataContextChanged(object? sender, EventArgs e)
    {
        if (this.IsAttachedToVisualTree()
            && IsVisible
            && DataContext is LossExplorerPanelViewModel viewModel)
        {
            _ = viewModel.RefreshAsync();
        }
    }

    private void OnControlPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == IsVisibleProperty
            && e.NewValue is true
            && DataContext is LossExplorerPanelViewModel viewModel)
        {
            _ = viewModel.RefreshAsync();
        }
    }

    private static void OnCardElementPrepared(object? sender, ItemsRepeaterElementPreparedEventArgs e)
    {
        if (e.Element.DataContext is LossExplorerItemCardViewModel card)
        {
            card.EnsureIconLoaded();
        }
    }
}
