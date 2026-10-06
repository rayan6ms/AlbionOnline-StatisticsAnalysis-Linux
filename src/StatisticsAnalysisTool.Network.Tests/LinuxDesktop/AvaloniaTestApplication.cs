using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using StatisticsAnalysisTool.LinuxDesktop;

[assembly: AvaloniaTestApplication(
    typeof(StatisticsAnalysisTool.Network.Tests.LinuxDesktop.HeadlessTestAppBuilder))]

namespace StatisticsAnalysisTool.Network.Tests.LinuxDesktop;

public static class HeadlessTestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp()
    {
        return AppBuilder.Configure<App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions
            {
                UseHeadlessDrawing = false
            });
    }
}
