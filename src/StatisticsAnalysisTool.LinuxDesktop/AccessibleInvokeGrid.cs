using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Threading;

namespace StatisticsAnalysisTool.LinuxDesktop;

/// <summary>
/// Gives an otherwise visual-only WPF-shaped grid one explicit accessibility
/// action without changing its layout or pointer presentation.
/// </summary>
public sealed class AccessibleInvokeGrid : Grid
{
    public event EventHandler? AutomationInvoked;

    protected override AutomationPeer OnCreateAutomationPeer() =>
        new AccessibleInvokeGridAutomationPeer(this);

    private void InvokeFromAutomation() =>
        AutomationInvoked?.Invoke(this, EventArgs.Empty);

    private sealed class AccessibleInvokeGridAutomationPeer(
        AccessibleInvokeGrid owner) : ControlAutomationPeer(owner),
        IInvokeProvider
    {
        protected override AutomationControlType GetAutomationControlTypeCore()
            => AutomationControlType.Button;

        protected override string GetClassNameCore() =>
            nameof(AccessibleInvokeGrid);

        public void Invoke() =>
            Dispatcher.UIThread.Post(owner.InvokeFromAutomation);
    }
}
