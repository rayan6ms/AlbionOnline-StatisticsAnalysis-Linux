using Avalonia;

namespace StatisticsAnalysisTool.LinuxDesktop;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        BuildAvaloniaApp(args)
            .StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp(
        IReadOnlyList<string>? args = null)
    {
        var builder = AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();

        if (OperatingSystem.IsLinux())
        {
            var argList = args ?? [];
            // Avalonia 12's Linux AT-SPI bridge is hosted by GLib. Keep the
            // GLib dispatcher enabled for every Linux launch so assistive
            // technology sees the same automation tree as fixture tooling.
            var x11Options = new X11PlatformOptions
            {
                UseGLibMainLoop = true,
                UseDBusFilePicker = !UseGtkFilePickerForFixture(argList)
            };
            // Default to Skia software rendering on Linux to avoid loading
            // ~180-220 MB of Mesa/LLVM/OpenGL driver memory for a 2D UI.
            // Pass --hardware-rendering to opt into GLX/EGL hardware rendering.
            if (UseSoftwareRenderingForFixture(argList)
                || !HasOption(argList, "--hardware-rendering"))
            {
                x11Options.RenderingMode = [X11RenderingMode.Software];
            }

            builder.With(x11Options);
            builder.With(new SkiaOptions
            {
                MaxGpuResourceSizeBytes = 16 * 1024 * 1024
            });
        }

        return builder;
    }

    internal static bool UseSoftwareRenderingForFixture(
        IReadOnlyList<string> args) =>
        HasOption(args, "--fixture-software-rendering")
        && args.Any(argument =>
            argument.StartsWith("--", StringComparison.Ordinal)
            && argument.EndsWith("-fixture", StringComparison.Ordinal));

    internal static bool UseGtkFilePickerForFixture(
        IReadOnlyList<string> args) =>
        HasOption(args, "--trade-fixture")
        && string.Equals(
            GetOption(args, "--trade-dialog"),
            "picker",
            StringComparison.OrdinalIgnoreCase);

    private static bool HasOption(
        IReadOnlyList<string> args,
        string option) => args.Any(argument => string.Equals(
        argument,
        option,
        StringComparison.Ordinal));

    private static string? GetOption(
        IReadOnlyList<string> args,
        string option)
    {
        for (var index = 0; index < args.Count - 1; index++)
        {
            if (string.Equals(args[index], option, StringComparison.Ordinal))
            {
                return args[index + 1];
            }
        }

        return null;
    }
}
