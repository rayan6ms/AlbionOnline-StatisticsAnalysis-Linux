using Avalonia.Controls;
using Avalonia.Interactivity;
using StatisticsAnalysisTool.ApplicationCore.GameInfo;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;

namespace StatisticsAnalysisTool.LinuxDesktop;

public partial class PlayerInformationControl : UserControl
{
    public PlayerInformationControl()
    {
        InitializeComponent();
    }

    private async void PlayerSearchTextBox_TextChanged(object? sender, TextChangedEventArgs e)
    {
        if (sender is not TextBox textBox
            || DataContext is not PlayerInformationPanelViewModel viewModel)
        {
            return;
        }

        await viewModel.UpdateSearchTextAsync(textBox.Text);
    }

    private async void SearchServerComboBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded
            || DataContext is not PlayerInformationPanelViewModel viewModel
            || string.IsNullOrWhiteSpace(viewModel.SearchText))
        {
            return;
        }

        await viewModel.UpdateSearchTextAsync(viewModel.SearchText);
    }

    private async void PlayerSearchResultsListBox_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is not ListBox listBox
            || listBox.SelectedItem is not PlayerInformationSearchEntry selected
            || DataContext is not PlayerInformationPanelViewModel viewModel)
        {
            return;
        }

        await viewModel.SelectSearchSuggestionAsync(selected);
        listBox.SelectedItem = null;
    }

    private void CancelPlayerSearch_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is PlayerInformationPanelViewModel viewModel)
        {
            viewModel.CancelSearch();
        }
    }
}
