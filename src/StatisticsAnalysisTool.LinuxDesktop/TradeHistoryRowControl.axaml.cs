using Avalonia.Controls;
using Avalonia.Interactivity;

namespace StatisticsAnalysisTool.LinuxDesktop;

public partial class TradeHistoryRowControl : UserControl
{
    public TradeHistoryRowControl()
    {
        InitializeComponent();
    }

    public event EventHandler? RowSelectionChanged;

    public bool IsSelectionChecked => TradeRowSelection.IsChecked == true;

    private void TradeRowSelection_Changed(
        object? sender,
        RoutedEventArgs e) => RowSelectionChanged?.Invoke(this, EventArgs.Empty);
}
