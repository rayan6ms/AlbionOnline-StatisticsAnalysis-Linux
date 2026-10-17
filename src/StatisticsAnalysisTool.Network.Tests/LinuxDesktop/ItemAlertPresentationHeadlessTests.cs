using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Items;
using StatisticsAnalysisTool.LinuxDesktop;
using StatisticsAnalysisTool.LinuxDesktop.Services;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;

namespace StatisticsAnalysisTool.Network.Tests.LinuxDesktop;

[TestFixture]
public sealed class ItemAlertPresentationHeadlessTests
{
    [AvaloniaTest]
    public void Window_PreservesExactWpfGeometryContentAndChrome()
    {
        using var image = new Bitmap(AssetLoader.Open(new Uri(
            "avares://StatisticsAnalysisTool.LinuxDesktop/Resources/Trash.png")));
        var panel = new ItemAlertWindowViewModel(
            new ItemAlertDesktopNotification(CatalogItem(), Price()),
            LoadTranslations(),
            image);
        var window = new ItemAlertWindow { DataContext = panel };

        window.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            window.Bounds.Width.Should().Be(400);
            window.Bounds.Height.Should().Be(250);
            window.CanResize.Should().BeFalse();
            window.Focusable.Should().BeFalse();
            Required<Grid>(window, "AlertHeader").Bounds.Height.Should().Be(33);
            Required<TextBlock>(window, "AlertFlag").Bounds.Should().Match<
                Avalonia.Rect>(bounds =>
                    bounds.X == 10
                    && bounds.Y == 3
                    && bounds.Width == 26
                    && bounds.Height == 26);
            Required<TextBlock>(window, "ThePriceOfText").Text.Should()
                .Be("The price of");
            Required<TextBlock>(window, "AlertItemName").Text.Should()
                .Be("Broadsword");
            Required<Image>(window, "AlertItemImage").Bounds.Should().Match<
                Avalonia.Rect>(bounds =>
                    bounds.Y == 65
                    && bounds.Width == 50
                    && bounds.Height == 50);
            Required<TextBlock>(window, "InText").Text.Should().Be("in");
            Required<TextBlock>(window, "AlertCityName").Text.Should()
                .Be("Caerleon");
            Required<TextBlock>(window, "HasBeenUndercutText").Text.Should()
                .Be("has been undercut");
            Required<Button>(window, "CloseButton").Bounds.Width.Should()
                .Be(28);
            Required<Button>(window, "MinimizeButton").Bounds.Width.Should()
                .Be(28);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTest]
    public void ViewModel_LocalizesAndUsesExactWpfCityPalette()
    {
        using var image = new Bitmap(AssetLoader.Open(new Uri(
            "avares://StatisticsAnalysisTool.LinuxDesktop/Resources/Trash.png")));
        var panel = new ItemAlertWindowViewModel(
            new ItemAlertDesktopNotification(CatalogItem(), Price()),
            LoadTranslations("pt-BR"),
            image);

        panel.Title.Should().NotBe("ITEM_PRICE_UNDERCUT");
        panel.ItemName.Should().Be("Espada Larga");
        panel.CityName.Should().Be("Caerleon");
        panel.CityBackground.Should().NotBeNull();
    }

    private static T Required<T>(Control control, string name)
        where T : Control => control.FindControl<T>(name)
                           ?? throw new InvalidOperationException(
                               $"Required control '{name}' was not found.");

    private static DashboardTranslations LoadTranslations(
        string culture = "en-US")
    {
        var path = Path.GetFullPath(Path.Combine(
            TestContext.CurrentContext.TestDirectory,
            "..",
            "..",
            "..",
            "..",
            "StatisticsAnalysisTool",
            "Localization",
            "localization.json"));
        using var stream = File.OpenRead(path);
        return DashboardTranslations.Load(stream, culture);
    }

    private static ItemCatalogEntry CatalogItem() => new(
        1,
        "T4_MAIN_SWORD",
        new Dictionary<string, string>
        {
            ["en-US"] = "Broadsword",
            ["pt-BR"] = "Espada Larga"
        },
        4,
        0,
        string.Empty,
        string.Empty,
        string.Empty);

    private static ItemWindowMarketPrice Price() => new(
        "T4_MAIN_SWORD",
        "Caerleon",
        1,
        99,
        DateTime.UtcNow,
        0,
        default,
        0,
        default,
        0,
        default);
}
