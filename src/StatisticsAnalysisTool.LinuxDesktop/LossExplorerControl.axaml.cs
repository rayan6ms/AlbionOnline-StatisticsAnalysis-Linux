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
