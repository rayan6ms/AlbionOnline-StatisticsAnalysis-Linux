using Avalonia.Controls;
using Avalonia.Headless.NUnit;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.Settings;
using StatisticsAnalysisTool.LinuxDesktop;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;

namespace StatisticsAnalysisTool.Network.Tests.LinuxDesktop;

[TestFixture]
public sealed class DonationsAndThanksHeadlessTests
{
    [AvaloniaTest]
    public void ThanksTab_RendersExactLocalizedHeadingAllContributorsClosingAndFootnote()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var viewModel = new MainWindowViewModel(
                CreateIsolatedFixtureArgs(directory, "thanks"));
            var window = new MainWindow { DataContext = viewModel };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            try
            {
                var tabControl = window.GetVisualDescendants()
                    .OfType<TabControl>()
                    .First(x => x.Classes.Contains("MainTabs"));
                tabControl.SelectedIndex.Should().Be(14);

                var thanksControl = window.GetVisualDescendants()
                    .OfType<ThanksControl>()
                    .Single();

                var texts = thanksControl.GetVisualDescendants()
                    .OfType<TextBlock>()
                    .Select(x => x.Text)
                    .Where(x => !string.IsNullOrWhiteSpace(x))
                    .ToList();

                texts.Should().Contain(viewModel.Translations.ThankYou);
                foreach (var line in CurrentThanksCatalog.IntroLines)
                {
                    texts.Should().Contain(line);
                }

                foreach (var contributor in CurrentThanksCatalog.Contributors)
                {
                    texts.Should().Contain(contributor.Name);
                    texts.Should().Contain(contributor.Message);
                }

                texts.Should().Contain(CurrentThanksCatalog.ClosingMessage);
                texts.Should().Contain(CurrentThanksCatalog.Footnote);
            }
            finally
            {
                window.Close();
                Dispatcher.UIThread.RunJobs();
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [AvaloniaTest]
    public void DonationsTab_EmptyState_ShowsFourLinkButtonsMonthlyGoalsAndEmptyMessages()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var viewModel = new MainWindowViewModel(
                CreateIsolatedFixtureArgs(directory, "donations"));
            var window = new MainWindow { DataContext = viewModel };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            try
            {
                var tabControl = window.GetVisualDescendants()
                    .OfType<TabControl>()
                    .First(x => x.Classes.Contains("MainTabs"));
                tabControl.SelectedIndex.Should().Be(13);

                var donationControl = window.GetVisualDescendants()
                    .OfType<DonationControl>()
                    .Single();

                var patreon = donationControl.FindControl<Button>("PatreonLinkButton");
                var paypal = donationControl.FindControl<Button>("PayPalLinkButton");
                var kofi = donationControl.FindControl<Button>("KofiLinkButton");
                var github = donationControl.FindControl<Button>("GitHubSponsorsLinkButton");

                patreon.Should().NotBeNull();
                paypal.Should().NotBeNull();
                kofi.Should().NotBeNull();
                github.Should().NotBeNull();

                patreon!.Tag.Should().Be(CurrentDonationsProjector.PatreonUrl);
                paypal!.Tag.Should().Be(CurrentDonationsProjector.DonateUrl);
                kofi!.Tag.Should().Be(CurrentDonationsProjector.KofiDonationUrl);
                github!.Tag.Should().Be(CurrentDonationsProjector.GitHubSponsorsUrl);

                var realMoneyBar = donationControl.FindControl<ProgressBar>("RealMoneyGoalProgressBar");
                var silverBar = donationControl.FindControl<ProgressBar>("SilverGoalProgressBar");

                realMoneyBar.Should().NotBeNull();
                silverBar.Should().NotBeNull();
                realMoneyBar!.Width.Should().Be(640);
                realMoneyBar.Height.Should().Be(18);
                realMoneyBar.Maximum.Should().Be(100d);
                realMoneyBar.Value.Should().Be(0d);

                silverBar!.Width.Should().Be(640);
                silverBar.Height.Should().Be(18);
                silverBar.Maximum.Should().Be(27_000_000d);
                silverBar.Value.Should().Be(0d);

                donationControl.FindControl<TextBlock>("MonthlyRealMoneyProgressText")!.Text
                    .Should().Be("0.00\u20AC / 100\u20AC");
                donationControl.FindControl<TextBlock>("MonthlySilverProgressText")!.Text
                    .Should().Be("0 / 27,000,000");

                donationControl.FindControl<TextBlock>("NoDonationsThisMonthText")!.IsVisible
                    .Should().BeTrue();
                donationControl.FindControl<TextBlock>("NoTopRealMoneyDonationsText")!.IsVisible
                    .Should().BeTrue();
                donationControl.FindControl<TextBlock>("NoTopDonationsAllTimeText")!.IsVisible
                    .Should().BeTrue();
            }
            finally
            {
                window.Close();
                Dispatcher.UIThread.RunJobs();
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [AvaloniaTest]
    public void DonationControl_LinkButtonsRaiseValidatedHttpsExternalLinkEvent()
    {
        var translations = DashboardTranslations.Load("en-US");
        var panel = new DonationsPanelViewModel(translations);
        var control = new DonationControl { DataContext = panel };
        var requested = new List<Uri>();
        control.ExternalLinkRequested += (_, uri) => requested.Add(uri);

        var window = new Window { Content = control };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            foreach (var name in new[]
            {
                "PatreonLinkButton",
                "PayPalLinkButton",
                "KofiLinkButton",
                "GitHubSponsorsLinkButton"
            })
            {
                var button = control.FindControl<Button>(name);
                button.Should().NotBeNull();
                button!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }

            requested.Select(x => x.AbsoluteUri).Should().Equal(
                new Uri(CurrentDonationsProjector.PatreonUrl).AbsoluteUri,
                new Uri(CurrentDonationsProjector.DonateUrl).AbsoluteUri,
                new Uri(CurrentDonationsProjector.KofiDonationUrl).AbsoluteUri,
                new Uri(CurrentDonationsProjector.GitHubSponsorsUrl).AbsoluteUri);
        }
        finally
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaTest]
    public void DonationsTab_PopulatedProjection_RendersPlacementColorsOrderingGoalsAndIcons()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var viewModel = new MainWindowViewModel(
                CreateIsolatedFixtureArgs(directory, "donations"));
            var currentUtc = new DateTime(2026, 11, 26, 12, 0, 0, DateTimeKind.Utc);
            viewModel.DonationsPanel.ApplyDonations(
            [
                new CurrentDonation
                {
                    Timestamp = new DateTime(2026, 11, 10, 0, 0, 0, DateTimeKind.Utc),
                    Contributor = "SilverHero1",
                    Server = "EU",
                    Amount = 10_000_000,
                    IsDonationRealMoney = false
                },
                new CurrentDonation
                {
                    Timestamp = new DateTime(2026, 11, 12, 0, 0, 0, DateTimeKind.Utc),
                    Contributor = "SilverHero2",
                    Server = "US",
                    Amount = 3_000_000,
                    IsDonationRealMoney = false
                },
                new CurrentDonation
                {
                    Timestamp = new DateTime(2026, 11, 14, 0, 0, 0, DateTimeKind.Utc),
                    Contributor = "SilverHero3",
                    Server = "ASIA",
                    Amount = 1_500_000,
                    IsDonationRealMoney = false
                },
                new CurrentDonation
                {
                    Timestamp = new DateTime(2026, 11, 15, 0, 0, 0, DateTimeKind.Utc),
                    Contributor = "SilverHero4",
                    Server = "EU",
                    Amount = 500_000,
                    IsDonationRealMoney = false
                },
                new CurrentDonation
                {
                    Timestamp = new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc),
                    Contributor = "AllTimeWhale",
                    Server = "EU",
                    Amount = 1_000_000_000,
                    IsDonationRealMoney = false
                },
                new CurrentDonation
                {
                    Timestamp = new DateTime(2026, 11, 5, 0, 0, 0, DateTimeKind.Utc),
                    Contributor = "Anonymously",
                    Server = "EU",
                    RealMoneyAmount = 50.0,
                    IsDonationRealMoney = true
                },
                new CurrentDonation
                {
                    Timestamp = new DateTime(2026, 11, 6, 0, 0, 0, DateTimeKind.Utc),
                    Contributor = "NamedPatron",
                    Server = "US",
                    RealMoneyAmount = 15.5,
                    IsDonationRealMoney = true
                }
            ],
            currentUtc);

            var window = new MainWindow { DataContext = viewModel };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            try
            {
                var donationControl = window.GetVisualDescendants()
                    .OfType<DonationControl>()
                    .Single();

                donationControl.FindControl<TextBlock>("MonthlyRealMoneyProgressText")!.Text
                    .Should().Be("65.50\u20AC / 100\u20AC");
                donationControl.FindControl<TextBlock>("MonthlySilverProgressText")!.Text
                    .Should().Be("15,000,000 / 27,000,000");

                donationControl.FindControl<ProgressBar>("RealMoneyGoalProgressBar")!.Value
                    .Should().Be(65.5d);
                donationControl.FindControl<ProgressBar>("SilverGoalProgressBar")!.Value
                    .Should().Be(15_000_000d);

                donationControl.FindControl<TextBlock>("NoDonationsThisMonthText")!.IsVisible
                    .Should().BeFalse();
                donationControl.FindControl<TextBlock>("NoTopRealMoneyDonationsText")!.IsVisible
                    .Should().BeFalse();
                donationControl.FindControl<TextBlock>("NoTopDonationsAllTimeText")!.IsVisible
                    .Should().BeFalse();

                // Real-money ordering: named contributor before anonymous even when anonymous donated more
                viewModel.DonationsPanel.TopRealMoneyDonations
                    .Select(x => x.Contributor)
                    .Should().Equal("NamedPatron", "Anonymously");

                // Placement colors & font weights match WPF DonationStyles.xaml
                var month = viewModel.DonationsPanel.TopDonationsThisMonth;
                month.Should().HaveCount(4);
                ((ISolidColorBrush)month[0].PlacementForeground).Color.Should().Be(Color.Parse("#FF3AA6E8"));
                month[0].PlacementFontWeight.Should().Be(FontWeight.SemiBold);
                ((ISolidColorBrush)month[1].PlacementForeground).Color.Should().Be(Color.Parse("#FF78C2EE"));
                month[1].PlacementFontWeight.Should().Be(FontWeight.SemiBold);
                ((ISolidColorBrush)month[2].PlacementForeground).Color.Should().Be(Color.Parse("#FFA9D8F5"));
                month[2].PlacementFontWeight.Should().Be(FontWeight.SemiBold);
                ((ISolidColorBrush)month[3].PlacementForeground).Color.Should().Be(Color.Parse("#FFF2B83B"));
                month[3].PlacementFontWeight.Should().Be(FontWeight.Light);

                // Every donation icon resolves from embedded AvaloniaResource PNGs
                month.Select(x => x.Icon).Should().AllSatisfy(icon => icon.Should().NotBeNull());
                viewModel.DonationsPanel.TopDonationsAllTime[0].DonationType
                    .Should().Be(CurrentDonationType.Mammoth);
                viewModel.DonationsPanel.TopDonationsAllTime[0].Icon
                    .Should().NotBeNull();
            }
            finally
            {
                window.Close();
                Dispatcher.UIThread.RunJobs();
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [AvaloniaTest]
    public void DonationEntryViewModel_ResolvesEmbeddedIconForEveryDonationType()
    {
        var translations = DashboardTranslations.Load("en-US");
        var allTypes = Enum.GetValues<CurrentDonationType>();
        allTypes.Should().HaveCount(35);

        // Verify every DonationType maps to a bundled DonationIcon PNG asset
        foreach (var type in allTypes)
        {
            var fileName = DonationEntryViewModel.GetIconFileName(type);
            var uri = new Uri($"avares://StatisticsAnalysisTool.LinuxDesktop/Resources/DonationIcon/{fileName}");
            Avalonia.Platform.AssetLoader.Exists(uri)
                .Should().BeTrue($"embedded DonationIcon asset {fileName} must exist for {type}");
        }
    }

    private static string[] CreateIsolatedFixtureArgs(
        string directory,
        string selectedTab)
    {
        return
        [
            "--dashboard-fixture", "empty",
            "--culture", "en-US",
            "--selected-tab", selectedTab,
            "--settings", Path.Combine(directory, "settings.json"),
            "--dashboard-statistics",
            Path.Combine(directory, "dashboard-statistics.json"),
            "--gathering-history",
            Path.Combine(directory, "gathering.json"),
            "--estimated-market-values",
            Path.Combine(directory, "EstimatedMarketValues.json"),
            "--chest-history",
            Path.Combine(directory, "chest-history.json"),
            "--player-kill-death-cache",
            Path.Combine(directory, "player-kill-death.json")
        ];
    }

    private static string CreateTemporaryDirectory()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            $"sat-donations-thanks-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        return directory;
    }
}
