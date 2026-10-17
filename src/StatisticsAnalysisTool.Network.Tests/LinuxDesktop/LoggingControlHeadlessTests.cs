using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.LinuxDesktop;
using StatisticsAnalysisTool.LinuxDesktop.Services;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;

namespace StatisticsAnalysisTool.Network.Tests.LinuxDesktop;

[TestFixture]
public sealed class LoggingControlHeadlessTests
{
    private static readonly DateTimeOffset Now =
        new(2026, 8, 2, 12, 0, 0, TimeSpan.Zero);

    [AvaloniaTest]
    public void DefaultViewport_PreservesTheWpfToolbarAndNotificationGeometry()
    {
        var panel = CreatePanel("populated");
        var control = new LoggingControl { DataContext = panel };
        var window = Show(control, 810, 420);
        try
        {
            var toolbar = Required<Grid>(control, "LoggingToolbar");
            var search = Required<TextBox>(control, "LoggingSearchBox");
            var notificationFilter = Required<ToggleButton>(
                control,
                "LoggingNotificationFilter");
            var trackingFilter = Required<ToggleButton>(
                control,
                "LoggingTrackingFilter");
            var csv = Required<Button>(control, "LoggingCsvExport");
            var json = Required<Button>(control, "LoggingJsonExport");
            var reset = Required<Button>(control, "LoggingResetButton");
            var list = Required<ListBox>(control, "LoggingNotificationList");

            control.Bounds.Width.Should().Be(810);
            control.Bounds.Height.Should().Be(420);
            toolbar.Margin.Should().Be(new Avalonia.Thickness(0, 5));
            search.Bounds.Width.Should().Be(240);
            search.Bounds.Height.Should().Be(25);
            notificationFilter.Bounds.Width.Should().BeGreaterThanOrEqualTo(115);
            notificationFilter.Bounds.Height.Should().Be(25);
            trackingFilter.Bounds.Width.Should().BeGreaterThanOrEqualTo(115);
            trackingFilter.Bounds.Height.Should().Be(25);
            csv.Bounds.Size.Should().Be(new Avalonia.Size(24, 24));
            json.Bounds.Size.Should().Be(new Avalonia.Size(24, 24));
            reset.Bounds.Width.Should().BeGreaterThanOrEqualTo(210);
            reset.Bounds.Height.Should().Be(26);
            list.Items.Count.Should().Be(6);
            list.GetVisualDescendants()
                .OfType<ListBoxItem>()
                .Should().HaveCount(6);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTest]
    public void StatsFixture_UsesTwoColumnsAndAllSevenWindowsSections()
    {
        var panel = CreatePanel("stats");
        var control = new LoggingControl { DataContext = panel };
        var window = Show(control, 810, 420);
        try
        {
            var tabs = Required<TabControl>(control, "LoggingContentTabs");
            var grid = Required<UniformGrid>(control, "LoggingStatisticsGrid");

            tabs.SelectedIndex.Should().Be(1);
            grid.Columns.Should().Be(2);
            grid.Children.Should().HaveCount(7);
            grid.Children.OfType<Border>()
                .Select(section => section.BorderThickness.Top)
                .Should().OnlyContain(value => value == 1);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTest]
    public void ToolbarDropDowns_OpenTheWpfDerivedFilterPanels()
    {
        var control = new LoggingControl
        {
            DataContext = CreatePanel("populated")
        };
        var window = Show(control, 810, 420);
        try
        {
            var notificationButton = Required<ToggleButton>(
                control,
                "LoggingNotificationFilter");
            var notificationPopup = Required<Popup>(
                control,
                "LoggingNotificationPopup");
            var trackingButton = Required<ToggleButton>(
                control,
                "LoggingTrackingFilter");
            var trackingPopup = Required<Popup>(
                control,
                "LoggingTrackingPopup");

            notificationButton.IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            notificationPopup.IsOpen.Should().BeTrue();

            notificationButton.IsChecked = false;
            trackingButton.IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            notificationPopup.IsOpen.Should().BeFalse();
            trackingPopup.IsOpen.Should().BeTrue();
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTest]
    public void MinimumAndExpandedViewports_KeepFixedToolbarControlSizes()
    {
        foreach (var (width, height) in new[]
                 {
                     (810d, 370d),
                     (1010d, 670d)
                 })
        {
            var control = new LoggingControl
            {
                DataContext = CreatePanel("populated")
            };
            var window = Show(control, width, height);
            try
            {
                control.Bounds.Size.Should().Be(new Avalonia.Size(width, height));
                Required<TextBox>(control, "LoggingSearchBox")
                    .Bounds.Size.Should().Be(new Avalonia.Size(240, 25));
                Required<Button>(control, "LoggingResetButton")
                    .Bounds.Height.Should().Be(26);
            }
            finally
            {
                window.Close();
            }
        }
    }

    [AvaloniaTest]
    public void ToolbarControls_AreFocusableAndMutateTheLiveSession()
    {
        var panel = CreatePanel("populated");
        var control = new LoggingControl { DataContext = panel };
        var window = Show(control, 810, 420);
        try
        {
            var search = Required<TextBox>(control, "LoggingSearchBox");
            var csv = Required<Button>(control, "LoggingCsvExport");
            var notificationButton = Required<ToggleButton>(
                control,
                "LoggingNotificationFilter");
            var notificationPopup = Required<Popup>(
                control,
                "LoggingNotificationPopup");

            search.Focus();
            search.IsFocused.Should().BeTrue();
            csv.Focus();
            csv.IsFocused.Should().BeTrue();

            search.Text = "Redblade";
            Dispatcher.UIThread.RunJobs();
            panel.Current.Notifications.Should().ContainSingle()
                .Which.Kind.Should().Be(
                    StatisticsAnalysisTool.ApplicationCore.Tracking
                        .LoggingNotificationKind.Kill);

            search.Text = string.Empty;
            notificationButton.IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            var fame = notificationPopup.Child!
                .GetVisualDescendants()
                .OfType<CheckBox>()
                .First();
            fame.IsChecked = false;
            Dispatcher.UIThread.RunJobs();
            panel.Current.Source.Session.Filters.ShowFame.Should().BeFalse();
            panel.Current.Notifications.Should().HaveCount(5);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTest]
    public void ItemArtwork_ReplacesFallbackWithoutChangingPinnedGeometry()
    {
        var fallback = new DrawingImage();
        var loaded = new DrawingImage();
        var adapter = new LoggingFeatureAdapter(
            LoggingHostServices.CreateDormant(key => key),
            Now);
        adapter.SetMetadata(FixtureCatalog, FixtureWorld, "en-US", Now);
        var panel = new LoggingPanelViewModel(
            adapter,
            LoadTranslations(),
            index => FixtureCatalog.TryGet(index, out var item) ? item : null,
            _ => 0,
            fallback,
            (_, _) => Task.FromResult<IImage?>(loaded));
        panel.ApplyFixture("populated", Now);

        panel.Current.Notifications.Single(row => row.IsLoot)
            .Loot!.Image.Icon.Should().BeSameAs(fallback);
        Dispatcher.UIThread.RunJobs();
        panel.Current.Notifications.Single(row => row.IsLoot)
            .Loot!.Image.Icon.Should().BeSameAs(loaded);

        var control = new LoggingControl { DataContext = panel };
        var window = Show(control, 810, 420);
        try
        {
            control.GetVisualDescendants().OfType<Image>()
                .Should().Contain(image =>
                    ReferenceEquals(image.Source, loaded)
                    && image.Width == 25
                    && image.Height == 25);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTest]
    public void ComparatorDefaultViewport_PreservesCardsFiltersAndItemGeometry()
    {
        var panel = CreatePanel("comparator-compared");
        var control = new LoggingControl { DataContext = panel };
        var window = Show(control, 810, 420);
        try
        {
            Required<TabControl>(control, "LoggingTopTabs")
                .SelectedIndex.Should().Be(1);
            Required<Border>(control, "ComparatorFilterCard")
                .Margin.Should().Be(new Thickness(0, 5, 0, 8));
            Required<ToggleButton>(control, "ComparatorStatusFilter")
                .Bounds.Height.Should().Be(36);
            Required<ToggleButton>(control, "ComparatorTierFilter")
                .Bounds.Height.Should().Be(36);
            Required<ToggleButton>(control, "ComparatorTypeFilter")
                .Bounds.Height.Should().Be(36);
            Required<ToggleButton>(control, "ComparatorGuildFilter")
                .Bounds.Height.Should().Be(36);

            var actionCards = Required<Grid>(control, "ComparatorActionCards");
            actionCards.ColumnDefinitions.Select(column => column.Width.Value)
                .Should().Equal(1.1, 1.1, 0.95);
            Required<Button>(control, "ComparatorCompareButton")
                .IsEnabled.Should().BeTrue();
            Required<ScrollViewer>(control, "ComparatorResults")
                .VerticalScrollBarVisibility.Should().Be(
                    ScrollBarVisibility.Visible);
            Required<ItemsRepeater>(control, "ComparatorPlayerRepeater")
                .ItemsSource.Should().NotBeNull();
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTest]
    public void ComparatorExpandedViewport_WrapsWholePlayerCardsLikeWpf()
    {
        var panel = CreatePanel("comparator-compared");
        var control = new LoggingControl { DataContext = panel };
        var window = Show(control, 1010, 670);
        try
        {
            var repeater = Required<ItemsRepeater>(
                control,
                "ComparatorPlayerRepeater");
            repeater.Layout.Should().BeOfType<WrapLayout>()
                .Which.Orientation.Should().Be(Orientation.Horizontal);

            var players = repeater.GetVisualDescendants()
                .OfType<StackPanel>()
                .Where(stack => stack.Classes.Contains("comparatorPlayer"))
                .ToArray();
            players.Should().HaveCount(panel.Current.VisiblePlayers.Count);
            players.Select(player => player.Bounds.Y).Distinct()
                .Should().ContainSingle();
            players.Select(player => player.Bounds.X).Distinct()
                .Should().HaveCountGreaterThan(1);

            Required<ScrollViewer>(control, "ComparatorResults").Width = 220;
            Dispatcher.UIThread.RunJobs();
            players.Select(player => player.Bounds.Y).Distinct()
                .Should().HaveCountGreaterThan(1);
            players.GroupBy(player => player.Bounds.Y)
                .Should().Contain(row => row.Count() > 1);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTest]
    public void ComparatorLargeFixture_VirtualizesWrappedPlayerCards()
    {
        var panel = CreatePanel("comparator-many");
        var control = new LoggingControl { DataContext = panel };
        var window = Show(control, 1010, 670);
        try
        {
            panel.Current.VisiblePlayers.Should().HaveCountGreaterThan(80);
            var repeater = Required<ItemsRepeater>(
                control,
                "ComparatorPlayerRepeater");
            var realized = repeater.GetVisualDescendants()
                .OfType<StackPanel>()
                .Count(stack => stack.Classes.Contains("comparatorPlayer"));

            realized.Should().BeGreaterThan(0);
            realized.Should().BeLessThan(panel.Current.VisiblePlayers.Count);
            repeater.VerticalCacheLength.Should().Be(1);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTest]
    public void ComparatorPopupsAndHover_MutateFiltersAndRevealItemArt()
    {
        var panel = CreatePanel("comparator-compared");
        var control = new LoggingControl { DataContext = panel };
        var window = Show(control, 1010, 670);
        try
        {
            var button = Required<ToggleButton>(
                control,
                "ComparatorStatusFilter");
            var popup = Required<Popup>(control, "ComparatorStatusPopup");
            button.IsChecked = true;
            Dispatcher.UIThread.RunJobs();
            popup.IsOpen.Should().BeTrue();
            popup.Child!.GetVisualDescendants().OfType<CheckBox>()
                .ElementAt(1).IsChecked = false;
            Dispatcher.UIThread.RunJobs();
            panel.Current.Source.Comparator.Filters.ShowResolved
                .Should().BeFalse();

            button.IsChecked = false;
            panel.Current.StatusFilters[1].IsSelected = true;
            Dispatcher.UIThread.RunJobs();
            var overlay = control.GetVisualDescendants()
                .OfType<Border>()
                .First(border => border.Classes.Contains("comparatorOverlay"));
            overlay.Bounds.Size.Should().Be(new Size(80, 80));
            overlay.Opacity.Should().BeGreaterThan(0);
            var point = overlay.TranslatePoint(
                new Point(40, 40),
                window) ?? throw new InvalidOperationException();
            window.MouseMove(point, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            overlay.Opacity.Should().Be(0);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTest]
    public void ComparatorInfoAndSaveDialog_PreserveExactWpfBounds()
    {
        var panel = CreatePanel("comparator-info");
        var control = new LoggingControl { DataContext = panel };
        var window = Show(control, 810, 420);
        try
        {
            var overlay = Required<ScrollViewer>(
                control,
                "ComparatorInfoOverlay");
            overlay.IsVisible.Should().BeTrue();
            overlay.Margin.Should().Be(new Thickness(0, 70, 0, 0));
            overlay.GetVisualDescendants().OfType<Image>()
                .Count(image => image.Width == 50 && image.Height == 50)
                .Should().Be(4);
        }
        finally
        {
            window.Close();
        }

        var dialog = new LootComparatorSaveNameWindow
        {
            DataContext = new LootComparatorSaveNameViewModel(
                "Save loot comparator state",
                "Name",
                "Save",
                "Cancel")
        };
        dialog.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            dialog.Bounds.Size.Should().Be(new Size(520, 220));
            Required<TextBox>(dialog, "SaveNameTextBox")
                .Bounds.Height.Should().Be(30);
            var save = Required<Button>(dialog, "SaveButton");
            save.Bounds.Width.Should().BeGreaterThanOrEqualTo(180);
            save.Bounds.Height.Should().Be(34);
            save.IsEnabled.Should().BeFalse();
        }
        finally
        {
            dialog.Close();
        }
    }

    private static LoggingPanelViewModel CreatePanel(string fixture)
    {
        var adapter = new LoggingFeatureAdapter(
            LoggingHostServices.CreateDormant(key => key),
            Now);
        adapter.SetMetadata(FixtureCatalog, FixtureWorld, "en-US", Now);
        var panel = new LoggingPanelViewModel(
            adapter,
            LoadTranslations(),
            index => FixtureCatalog.TryGet(index, out var item) ? item : null,
            _ => 0);
        panel.ApplyFixture(fixture, Now);
        return panel;
    }

    private static ItemCatalog FixtureCatalog { get; } = new(
    [
        new ItemCatalogEntry(
            9_101,
            "T6_MAIN_SWORD_FIXTURE",
            new Dictionary<string, string> { ["en-US"] = "Fixture Sword" },
            6,
            0,
            string.Empty,
            string.Empty,
            string.Empty)
        {
            ShopCategory = "weapons",
            ItemType = ItemCatalogType.Weapon
        }
    ]);

    private static WorldCatalog FixtureWorld { get; } = new(
    [
        new WorldCatalogEntry(
            "1001",
            "Mardale",
            "OPENWORLD_RED",
            "Level01",
            "true",
            "STANDARD",
            [])
    ]);

    private static Window Show(Control content, double width, double height)
    {
        var window = new Window
        {
            Width = width,
            Height = height,
            Content = content
        };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static T Required<T>(Control control, string name)
        where T : Control =>
        control.FindControl<T>(name)
        ?? throw new InvalidOperationException(
            $"Required control '{name}' was not found.");

    private static DashboardTranslations LoadTranslations()
    {
        var path = Path.GetFullPath(
            Path.Combine(
                TestContext.CurrentContext.TestDirectory,
                "..",
                "..",
                "..",
                "..",
                "StatisticsAnalysisTool",
                "Localization",
                "localization.json"));
        using var stream = File.OpenRead(path);
        return DashboardTranslations.Load(stream, "en-US");
    }
}
