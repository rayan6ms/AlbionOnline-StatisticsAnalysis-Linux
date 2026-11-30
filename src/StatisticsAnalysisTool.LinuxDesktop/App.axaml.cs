using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using SkiaSharp;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Items;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.LinuxDesktop.Services;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;

namespace StatisticsAnalysisTool.LinuxDesktop;

public partial class App : Application
{
    private static int _liveChartsConfigured;

    public override void Initialize()
    {
        EnsureLiveChartsConfigured();
        AvaloniaXamlLoader.Load(this);
    }

    internal static void EnsureLiveChartsConfigured()
    {
        if (Interlocked.Exchange(ref _liveChartsConfigured, 1) != 0)
        {
            return;
        }

        LiveCharts.Configure(settings => settings
            .AddDarkTheme()
            .WithTooltipBackgroundPaint(new SolidColorPaint(new SKColor(34, 41, 51, 224)))
            .WithTooltipTextPaint(new SolidColorPaint(new SKColor(0xF0, 0xF4, 0xF8)))
            .WithTooltipTextSize(12));
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var args = desktop.Args ?? [];
            if (GetOption(args, "--item-alert-fixture") is { } alertCity)
            {
                desktop.MainWindow = CreateItemAlertFixture(
                    alertCity,
                    GetOption(args, "--culture"));
                base.OnFrameworkInitializationCompleted();
                return;
            }

            var settingsPath = Path.GetFullPath(
                GetOption(args, "--settings")
                ?? LinuxDesktopPaths.GetSettingsPath());
            var firstStartFixture = GetOption(
                args,
                "--first-start-fixture");
            var settings = new DashboardSettingsStore(
                    settingsPath)
                .Load();
            var bypassGuide = GetOption(
                                  args,
                                  "--dashboard-fixture") is not null
                              || GetOption(
                                  args,
                                  "--game-data-fixture") is not null
                              || GetOption(
                                  args,
                                  "--server-fixture") is not null;
            bypassGuide = bypassGuide
                          || GetOption(
                              args,
                              "--dungeon-fixture") is not null;
            bypassGuide = bypassGuide
                          || GetOption(
                              args,
                              "--trade-fixture") is not null;
            bypassGuide = bypassGuide
                          || GetOption(
                              args,
                              "--item-search-fixture") is not null
                          || GetOption(
                              args,
                              "--item-window-fixture") is not null;

            if ((!settings.HasCompletedFirstStartGuide && !bypassGuide)
                || firstStartFixture is not null)
            {
                var guide = new FirstStartGuideWindow
                {
                    DataContext = new FirstStartGuideViewModel(
                        settingsPath,
                        firstStartFixture,
                        GetOption(args, "--culture"))
                };
                guide.GuideCompleted += (_, _) =>
                {
                    var mainWindow = CreateMainWindow(args);
                    desktop.MainWindow = mainWindow;
                    mainWindow.Show();
                    guide.Close();
                };
                guide.GuideCancelled += (_, _) => desktop.Shutdown();
                desktop.MainWindow = guide;
            }
            else
            {
                desktop.MainWindow = CreateMainWindow(args);
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static MainWindow CreateMainWindow(string[] args)
    {
        var window = new MainWindow
        {
            DataContext = new MainWindowViewModel(args)
        };
        if (DesktopFixtureWindowSize.FromArguments(args) is { } size)
        {
            window.Width = size.Width;
            window.Height = size.Height;
        }

        return window;
    }

    private static ItemAlertWindow CreateItemAlertFixture(
        string city,
        string? cultureName)
    {
        var item = new ItemCatalogEntry(
            9_101,
            "T6_MAIN_SWORD_FIXTURE",
            new Dictionary<string, string>
            {
                ["en-US"] = "Fixture Sword",
                ["pt-BR"] = "Espada de teste"
            },
            6,
            0,
            string.Empty,
            "sword",
            string.Empty);
        var price = new ItemWindowMarketPrice(
            item.UniqueName,
            string.IsNullOrWhiteSpace(city) ? "Caerleon" : city,
            1,
            875_000,
            DateTime.UtcNow,
            0,
            default,
            0,
            default,
            0,
            default);
        using var bagStream = AssetLoader.Open(new Uri(
            "avares://StatisticsAnalysisTool.LinuxDesktop/Assets/bag.png"));
        var image = new Bitmap(bagStream);
        return new ItemAlertWindow
        {
            DataContext = new ItemAlertWindowViewModel(
                new ItemAlertDesktopNotification(item, price),
                DashboardTranslations.Load(cultureName),
                image)
        };
    }

    private static string? GetOption(
        IReadOnlyList<string> args,
        string option)
    {
        for (var index = 0; index < args.Count - 1; index++)
        {
            if (string.Equals(
                    args[index],
                    option,
                    StringComparison.Ordinal))
            {
                return args[index + 1];
            }
        }

        return null;
    }
}
