using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Threading;

namespace StatisticsAnalysisTool.LinuxDesktop;

/// <summary>
/// Keeps the WPF TextBlock presentation while exposing its copy gesture as an
/// unambiguous accessibility action.
/// </summary>
public sealed class AccessibleCopyTextBlock : TextBlock
{
    public event EventHandler? AutomationInvoked;

    protected override AutomationPeer OnCreateAutomationPeer() =>
        new AccessibleCopyTextBlockAutomationPeer(this);

    private void InvokeFromAutomation() =>
        AutomationInvoked?.Invoke(this, EventArgs.Empty);

    private sealed class AccessibleCopyTextBlockAutomationPeer(
        AccessibleCopyTextBlock owner) : ControlAutomationPeer(owner),
        IInvokeProvider
    {
        protected override AutomationControlType GetAutomationControlTypeCore()
            => AutomationControlType.Button;

        protected override string GetClassNameCore() =>
            nameof(AccessibleCopyTextBlock);

        public void Invoke() =>
            Dispatcher.UIThread.Post(owner.InvokeFromAutomation);
    }
}
