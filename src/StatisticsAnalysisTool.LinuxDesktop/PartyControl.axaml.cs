using Avalonia.Controls;
using Avalonia.Input;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;

namespace StatisticsAnalysisTool.LinuxDesktop;

public partial class PartyControl : UserControl
{
    public PartyControl()
    {
        InitializeComponent();
    }

    private void MemberHeader_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (DataContext is PartyPanelViewModel viewModel
            && sender is Control { DataContext: PartyMemberRowViewModel member })
        {
            viewModel.ToggleMemberSpells(member);
            e.Handled = true;
        }
    }
}
