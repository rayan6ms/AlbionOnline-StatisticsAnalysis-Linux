using Avalonia.Controls;
using Avalonia.Media;
using StatisticsAnalysisTool.LinuxDesktop.Services;

namespace StatisticsAnalysisTool.LinuxDesktop;

public partial class DashboardControl : UserControl
{
    public static IImage CommonChestGlow =>
        LinuxAssetBitmapCache.GetOrLoad("avares://StatisticsAnalysisTool.LinuxDesktop/Assets/green_glow.png");

    public static IImage UncommonChestGlow =>
        LinuxAssetBitmapCache.GetOrLoad("avares://StatisticsAnalysisTool.LinuxDesktop/Assets/blue_glow.png");

    public static IImage RareChestGlow =>
        LinuxAssetBitmapCache.GetOrLoad("avares://StatisticsAnalysisTool.LinuxDesktop/Assets/purple_glow.png");

    public static IImage LegendaryChestGlow =>
        LinuxAssetBitmapCache.GetOrLoad("avares://StatisticsAnalysisTool.LinuxDesktop/Assets/gold_glow.png");

    public DashboardControl()
    {
        InitializeComponent();
    }
}
