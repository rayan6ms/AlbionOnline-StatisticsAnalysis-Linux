using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace StatisticsAnalysisTool.LinuxDesktop.Services;

internal static class WindowChromeHelper
{
    public static void AttachRoundedChrome(Window window, Border? chromeBorder, double radius = 10)
    {
        if (chromeBorder is null)
        {
            return;
        }

        var originalBorderBrush = chromeBorder.BorderBrush;
        var originalBorderThickness = chromeBorder.BorderThickness;
        var content = chromeBorder.Child;

        // Avalonia's Border.ClipToBounds only clips children to rectangular bounds,
        // allowing header/footer/background children to bleed past rounded corners and
        // fade the 1px border stroke. Clip children to the exact rounded geometry and
        // render the border stroke in a non-hit-testable top overlay instead.
        var clipHost = new Border
        {
            Background = Brushes.Transparent,
            ClipToBounds = true
        };
        var borderOverlay = new Border
        {
            Background = Brushes.Transparent,
            BorderBrush = originalBorderBrush,
            BorderThickness = originalBorderThickness,
            IsHitTestVisible = false
        };

        if (content is not null)
        {
            chromeBorder.Child = null;
            clipHost.Child = content;
        }

        var chromeLayers = new Grid();
        chromeLayers.Children.Add(clipHost);
        chromeLayers.Children.Add(borderOverlay);

        chromeBorder.BorderBrush = null;
        chromeBorder.BorderThickness = new Thickness(0);
        chromeBorder.ClipToBounds = false;
        chromeBorder.Child = chromeLayers;

        void UpdateClip()
        {
            var isSquare = window.WindowState is WindowState.Maximized or WindowState.FullScreen;
            if (isSquare || radius <= 0)
            {
                clipHost.Clip = null;
                return;
            }

            var bounds = clipHost.Bounds;
            if (bounds.Width <= 0 || bounds.Height <= 0)
            {
                return;
            }

            // Clip slightly inside the outer border edge so child pixels reach
            // under the 1px border overlay without ever bleeding outside the curve.
            var inset = Math.Min(0.5, Math.Min(bounds.Width, bounds.Height) * 0.5);
            var clipRect = new Rect(
                inset,
                inset,
                Math.Max(0, bounds.Width - (inset * 2)),
                Math.Max(0, bounds.Height - (inset * 2)));
            var clipRadius = Math.Max(0, radius - inset);
            clipHost.Clip = new RectangleGeometry(clipRect, clipRadius, clipRadius);
        }

        void Update()
        {
            var isSquare = window.WindowState is WindowState.Maximized or WindowState.FullScreen;
            var cornerRadius = isSquare ? new CornerRadius(0) : new CornerRadius(radius);
            var thickness = isSquare ? new Thickness(0) : originalBorderThickness;

            chromeBorder.CornerRadius = cornerRadius;
            clipHost.Padding = thickness;
            borderOverlay.CornerRadius = cornerRadius;
            borderOverlay.BorderThickness = thickness;
            UpdateClip();
        }

        Update();
        clipHost.PropertyChanged += (_, e) =>
        {
            if (e.Property == Visual.BoundsProperty)
            {
                UpdateClip();
            }
        };
        window.PropertyChanged += (_, e) =>
        {
            if (e.Property == Window.WindowStateProperty)
            {
                Update();
            }
        };
    }
}
