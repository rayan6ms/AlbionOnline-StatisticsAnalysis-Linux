using Avalonia;
using Avalonia.Controls;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;

namespace StatisticsAnalysisTool.LinuxDesktop;

public partial class LossExplorerControl : UserControl
{
    public LossExplorerControl()
    {
        InitializeComponent();
        PropertyChanged += OnControlPropertyChanged;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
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

    private void OnControlPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == IsVisibleProperty
            && e.NewValue is true
            && DataContext is LossExplorerPanelViewModel viewModel)
        {
            _ = viewModel.RefreshAsync();
        }
    }
}
