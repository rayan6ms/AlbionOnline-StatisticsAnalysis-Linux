using Avalonia;
using Avalonia.Controls;

namespace StatisticsAnalysisTool.LinuxDesktop.Services;

internal static class WindowChromeHelper
{
    public static void AttachRoundedChrome(Window window, Border? chromeBorder, double radius = 10)
    {
        if (chromeBorder is null)
        {
            return;
        }

        void Update()
        {
            var isSquare = window.WindowState is WindowState.Maximized or WindowState.FullScreen;
            chromeBorder.CornerRadius = isSquare ? new CornerRadius(0) : new CornerRadius(radius);
            chromeBorder.BorderThickness = isSquare ? new Thickness(0) : new Thickness(1);
        }

        Update();
        window.PropertyChanged += (_, e) =>
        {
            if (e.Property == Window.WindowStateProperty)
            {
                Update();
            }
        };
    }
}
