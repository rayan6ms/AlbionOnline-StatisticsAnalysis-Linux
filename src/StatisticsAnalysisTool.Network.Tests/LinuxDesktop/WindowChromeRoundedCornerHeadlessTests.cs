using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using FluentAssertions;
using NUnit.Framework;
using SkiaSharp;
using StatisticsAnalysisTool.LinuxDesktop;

namespace StatisticsAnalysisTool.Network.Tests.LinuxDesktop;

[TestFixture]
public sealed class WindowChromeRoundedCornerHeadlessTests
{
    [AvaloniaTest]
    public void UpdateDialogWindow_RoundedCorners_HaveZeroCornerBleed_AndCrispOverlayBorder()
    {
        var window = new UpdateDialogWindow();
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            using var bitmap = RenderToSkBitmap(window);
            DumpCornerPreviewIfRequested(bitmap, "update_dialog");
            AssertAllFourCornersTransparent(bitmap, "UpdateDialogWindow");
            AssertBorderColorAtMidEdges(bitmap, SKColor.Parse("#63B0E3"), "UpdateDialogWindow");
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTest]
    public void DashboardWindow_RoundedCorners_HaveZeroCornerBleed_AndCrispOverlayBorder()
    {
        var window = new DashboardWindow();
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            using var bitmap = RenderToSkBitmap(window);
            AssertAllFourCornersTransparent(bitmap, "DashboardWindow");
            AssertBorderColorAtMidEdges(bitmap, SKColor.Parse("#323B43"), "DashboardWindow");
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTest]
    public void ConfirmationDialogWindow_RoundedCorners_HaveZeroCornerBleed_AndCrispOverlayBorder()
    {
        var window = new ConfirmationDialogWindow();
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            using var bitmap = RenderToSkBitmap(window);
            AssertAllFourCornersTransparent(bitmap, "ConfirmationDialogWindow");
            AssertBorderColorAtMidEdges(bitmap, SKColor.Parse("#63B0E3"), "ConfirmationDialogWindow");
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTest]
    public void DamageMeterWindow_RoundedCorners_HaveZeroCornerBleed_AndCrispOverlayBorder()
    {
        var window = new DamageMeterWindow();
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            using var bitmap = RenderToSkBitmap(window);
            AssertAllFourCornersTransparent(bitmap, "DamageMeterWindow");
            AssertBorderColorAtMidEdges(bitmap, SKColor.Parse("#323B43"), "DamageMeterWindow");
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTest]
    public void MainWindow_RoundedCorners_HaveZeroTopOrBottomCornerBleed_AndCrispOverlayBorder()
    {
        var window = new MainWindow();
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            using var bitmap = RenderToSkBitmap(window);
            DumpCornerPreviewIfRequested(bitmap, "main_window");
            AssertAllFourCornersTransparent(bitmap, "MainWindow");
            AssertBorderColorAtMidEdges(bitmap, SKColor.Parse("#323B43"), "MainWindow");
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaTest]
    public void WindowChromeHelper_RestoresSquareCorners_WhenMaximized()
    {
        var window = new DashboardWindow();
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var chromeBorder = window.FindControl<Border>("WindowChromeBorder")!;
            chromeBorder.CornerRadius.Should().Be(new CornerRadius(10));
            var layers = chromeBorder.Child.Should().BeOfType<Grid>().Subject;
            var clipHost = layers.Children[0].Should().BeOfType<Border>().Subject;
            var borderOverlay = layers.Children[1].Should().BeOfType<Border>().Subject;

            clipHost.Clip.Should().BeOfType<RectangleGeometry>();
            borderOverlay.IsHitTestVisible.Should().BeFalse();
            borderOverlay.BorderThickness.Should().Be(new Thickness(1));
            borderOverlay.CornerRadius.Should().Be(new CornerRadius(10));

            window.WindowState = WindowState.Maximized;
            Dispatcher.UIThread.RunJobs();

            chromeBorder.CornerRadius.Should().Be(new CornerRadius(0));
            clipHost.Clip.Should().BeNull();
            borderOverlay.BorderThickness.Should().Be(new Thickness(0));
            borderOverlay.CornerRadius.Should().Be(new CornerRadius(0));
        }
        finally
        {
            window.Close();
        }
    }

    private static SKBitmap RenderToSkBitmap(Window window)
    {
        var width = Math.Max(1, (int)Math.Ceiling(window.Bounds.Width));
        var height = Math.Max(1, (int)Math.Ceiling(window.Bounds.Height));
        using var rtb = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
        rtb.Render(window);
        using var stream = new MemoryStream();
        rtb.Save(stream, PngBitmapEncoderOptions.Default);
        stream.Position = 0;
        return SKBitmap.Decode(stream) ?? throw new InvalidOperationException("Failed to decode rendered window bitmap.");
    }

    private static void DumpCornerPreviewIfRequested(SKBitmap bitmap, string name)
    {
        var outDir = Environment.GetEnvironmentVariable("SAT_DUMP_CORNER_PREVIEW_DIR");
        if (string.IsNullOrWhiteSpace(outDir))
        {
            return;
        }

        Directory.CreateDirectory(outDir);
        const int crop = 28;
        const int zoom = 8;
        const int pad = 8;
        var tile = crop * zoom;
        using var surface = SKSurface.Create(new SKImageInfo(tile * 2 + pad * 3, tile * 2 + pad * 3));
        var canvas = surface.Canvas;
        canvas.Clear(new SKColor(0xD8, 0xDF, 0xE8));

        var corners = new (int Sx, int Sy, int Dx, int Dy)[]
        {
            (0, 0, pad, pad),
            (bitmap.Width - crop, 0, tile + pad * 2, pad),
            (0, bitmap.Height - crop, pad, tile + pad * 2),
            (bitmap.Width - crop, bitmap.Height - crop, tile + pad * 2, tile + pad * 2)
        };

        using var nearest = new SKPaint();
        foreach (var (sx, sy, dx, dy) in corners)
        {
            var src = new SKRect(sx, sy, sx + crop, sy + crop);
            var dst = new SKRect(dx, dy, dx + tile, dy + tile);
            canvas.DrawBitmap(bitmap, src, dst, nearest);
        }

        using var img = surface.Snapshot();
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(Path.Combine(outDir, $"{name}_corners_8x.png"), data.ToArray());
    }

    private static void AssertAllFourCornersTransparent(SKBitmap bitmap, string windowName)
    {
        var w = bitmap.Width;
        var h = bitmap.Height;

        bitmap.GetPixel(0, 0).Alpha.Should().Be(0, $"{windowName} top-left corner (0,0) must not bleed outside border radius");
        bitmap.GetPixel(1, 1).Alpha.Should().Be(0, $"{windowName} top-left corner (1,1) must not bleed outside border radius");
        bitmap.GetPixel(w - 1, 0).Alpha.Should().Be(0, $"{windowName} top-right corner must not bleed outside border radius");
        bitmap.GetPixel(w - 2, 1).Alpha.Should().Be(0, $"{windowName} top-right corner (w-2,1) must not bleed outside border radius");
        bitmap.GetPixel(0, h - 1).Alpha.Should().Be(0, $"{windowName} bottom-left corner must not bleed outside border radius");
        bitmap.GetPixel(1, h - 2).Alpha.Should().Be(0, $"{windowName} bottom-left corner (1,h-2) must not bleed outside border radius");
        bitmap.GetPixel(w - 1, h - 1).Alpha.Should().Be(0, $"{windowName} bottom-right corner must not bleed outside border radius");
        bitmap.GetPixel(w - 2, h - 2).Alpha.Should().Be(0, $"{windowName} bottom-right corner (w-2,h-2) must not bleed outside border radius");
    }

    private static void AssertBorderColorAtMidEdges(SKBitmap bitmap, SKColor expectedBorder, string windowName)
    {
        var w = bitmap.Width;
        var h = bitmap.Height;
        var midX = w / 2;
        var midY = h / 2;

        AssertColorClose(bitmap.GetPixel(midX, 0), expectedBorder, $"{windowName} top edge border");
        AssertColorClose(bitmap.GetPixel(midX, h - 1), expectedBorder, $"{windowName} bottom edge border");
        AssertColorClose(bitmap.GetPixel(0, midY), expectedBorder, $"{windowName} left edge border");
        AssertColorClose(bitmap.GetPixel(w - 1, midY), expectedBorder, $"{windowName} right edge border");
    }

    private static void AssertColorClose(SKColor actual, SKColor expected, string context)
    {
        actual.Alpha.Should().Be(255, $"{context} must be fully opaque");
        Math.Abs(actual.Red - expected.Red).Should().BeLessThanOrEqualTo(3, $"{context} red channel");
        Math.Abs(actual.Green - expected.Green).Should().BeLessThanOrEqualTo(3, $"{context} green channel");
        Math.Abs(actual.Blue - expected.Blue).Should().BeLessThanOrEqualTo(3, $"{context} blue channel");
    }
}
