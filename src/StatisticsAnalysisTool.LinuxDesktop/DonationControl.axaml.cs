using Avalonia.Controls;
using Avalonia.Interactivity;

namespace StatisticsAnalysisTool.LinuxDesktop;

public partial class DonationControl : UserControl
{
    public DonationControl()
    {
        InitializeComponent();
    }

    public event EventHandler<Uri>? ExternalLinkRequested;

    private void DonationLink_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string value }
            && Uri.TryCreate(value, UriKind.Absolute, out var uri)
            && uri.Scheme == Uri.UriSchemeHttps)
        {
            ExternalLinkRequested?.Invoke(this, uri);
        }
    }
}
