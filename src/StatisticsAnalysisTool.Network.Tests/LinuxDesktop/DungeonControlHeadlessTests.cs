using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.LinuxDesktop;
using StatisticsAnalysisTool.LinuxDesktop.Services;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;

namespace StatisticsAnalysisTool.Network.Tests.LinuxDesktop;

[TestFixture]
public class DungeonControlHeadlessTests
{
    private static readonly DateTimeOffset Now =
        new(2026, 7, 30, 12, 0, 0, TimeSpan.Zero);

    [AvaloniaTest]
    public void DefaultViewport_PreservesTheWpfLogicalTracksAndControlBounds()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var panel = CreatePanel(directory, "completed");
            var control = new DungeonControl { DataContext = panel };
            var window = Show(control, 810, 420);
            try
            {
                var root = Required<Grid>(control, "DungeonRoot");
                var splitter = Required<GridSplitter>(control, "DungeonSplitter");
                var history = Required<Grid>(control, "DungeonHistoryRegion");
                var time = Required<ComboBox>(control, "DungeonTimeSelector");
                var type = Required<ListBox>(control, "DungeonTypeSelector");
                var tiers = Required<ItemsControl>(control, "DungeonTierFilters");
                var levels = Required<ItemsControl>(control, "DungeonLevelFilters");
                var analytics = Required<StackPanel>(control, "DungeonV10AnalyticsSection");
                var status = Required<StackPanel>(control, "DungeonStatusPanel");
                var deleteSelected = Required<Button>(control, "DungeonDeleteSelected");

                root.Bounds.Width.Should().Be(810);
                root.Bounds.Height.Should().Be(420);
                root.RowDefinitions[0].Height.GridUnitType.Should().Be(
                    GridUnitType.Star);
                root.RowDefinitions[1].Height.Should().Be(
                    new GridLength(5));
                root.RowDefinitions[2].Height.Should().Be(
                    new GridLength(125));
                root.RowDefinitions[2].ActualHeight.Should().Be(125);
                splitter.Height.Should().Be(5);
                history.Bounds.Height.Should().Be(125);

                time.Width.Should().Be(155);
                type.Items.Count.Should().BeGreaterThanOrEqualTo(10);
                tiers.Items.Count.Should().Be(9);
                levels.Items.Count.Should().Be(6);
                analytics.Should().NotBeNull();
                status.Width.Should().Be(250);
                deleteSelected.Height.Should().Be(30);
            }
            finally
            {
                window.Close();
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [AvaloniaTest]
    public void MinimumAndExpandedViewports_KeepThePersistedHistoryTrack()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            foreach (var (width, height) in new[]
                     {
                         (810d, 370d),
                         (1010d, 670d)
                     })
            {
                var panel = CreatePanel(directory, "completed");
                var control = new DungeonControl { DataContext = panel };
                var window = Show(control, width, height);
                try
                {
                    var root = Required<Grid>(control, "DungeonRoot");
                    var history = Required<Grid>(
                        control,
                        "DungeonHistoryRegion");

                    root.Bounds.Width.Should().Be(width);
                    root.Bounds.Height.Should().Be(height);
                    root.RowDefinitions[2].ActualHeight.Should().Be(125);
                    history.Bounds.Height.Should().Be(125);
                }
                finally
                {
                    window.Close();
                }
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [AvaloniaTest]
    public void KeyboardInput_TogglesLootSelectionAndTierFiltering()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            var panel = CreatePanel(directory, "random-collapsed");
            var control = new DungeonControl { DataContext = panel };
            var window = Show(control, 810, 420);
            try
            {
                var row = panel.RandomDungeonRuns.Should().ContainSingle().Subject;
                var rowControls = control.GetVisualDescendants()
                    .OfType<Control>()
                    .Where(candidate => ReferenceEquals(candidate.DataContext, row))
                    .ToArray();
                var rowBorder = rowControls.OfType<Border>()
                    .Single(candidate => candidate.Name == "DungeonHistoryRow");
                var cardGrid = rowBorder.Child.Should().BeOfType<Grid>().Subject;
                cardGrid.ColumnDefinitions.Should().HaveCount(4);
                cardGrid.ColumnDefinitions[0].Width.Should().Be(new GridLength(220));
                cardGrid.ColumnDefinitions[1].Width.Should().Be(new GridLength(250));
                cardGrid.ColumnDefinitions[3].Width.Should().Be(new GridLength(100));
                cardGrid.MinHeight.Should().Be(100);

                var banner = rowControls.OfType<Border>()
                    .Single(candidate => candidate.Name == "DungeonFactionBanner");
                Grid.GetColumn(banner).Should().Be(0);
                banner.Bounds.Width.Should().Be(220);

                var lootGroup = row.DisplayedLootGroups.Should().ContainSingle().Subject;
                lootGroup.IsOtherLoot.Should().BeTrue();
                lootGroup.IsExpanded.Should().BeFalse();

                var toggleButton = control.GetVisualDescendants()
                    .OfType<Button>()
                    .Single(candidate => candidate.Name == "DungeonChestItemsToggle"
                        && ReferenceEquals(candidate.DataContext, lootGroup));
                PressSpace(window, toggleButton);

                lootGroup.IsExpanded.Should().BeTrue();
                var additionalItems = control.GetVisualDescendants()
                    .OfType<ItemsControl>()
                    .Single(candidate => candidate.Name == "DungeonChestAdditionalItems"
                        && ReferenceEquals(candidate.DataContext, lootGroup));
                additionalItems.IsVisible.Should().BeTrue();
                additionalItems.Items.Count.Should().Be(1);

                var selection = rowControls.OfType<CheckBox>().Single();
                PressSpace(window, selection);

                row.IsSelected.Should().BeTrue();
                panel.CanDeleteSelected.Should().BeTrue();
                Required<Button>(control, "DungeonDeleteSelected")
                    .IsEnabled.Should().BeTrue();

                var tierSix = control.GetVisualDescendants()
                    .OfType<Avalonia.Controls.Primitives.ToggleButton>()
                    .Single(candidate => ReferenceEquals(
                        candidate.DataContext,
                        panel.TierFilters[6]));
                ToolTip.GetTip(tierSix).Should().Be("T6");
                PressSpace(window, tierSix);

                panel.TierFilters[6].IsSelected.Should().BeFalse();
                panel.RandomDungeonRuns.Should().BeEmpty();
            }
            finally
            {
                window.Close();
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [AvaloniaTest]
    public void SplitterDrag_PersistsTheNewAbsoluteHistoryHeight()
    {
        var directory = CreateTemporaryDirectory();
        try
        {
            DungeonPresentationSettings? saved = null;
            var panel = CreatePanel(
                directory,
                "completed",
                settings => saved = settings);
            var control = new DungeonControl { DataContext = panel };
            var window = Show(control, 810, 420);
            try
            {
                var splitter = Required<GridSplitter>(
                    control,
                    "DungeonSplitter");
                var start = splitter.TranslatePoint(
                    new Point(
                        splitter.Bounds.Width / 2,
                        splitter.Bounds.Height / 2),
                    window) ?? throw new InvalidOperationException(
                    "The splitter was not connected to the test window.");
                var finish = start.WithY(start.Y - 40);

                window.MouseDown(
                    start,
                    MouseButton.Left,
                    RawInputModifiers.LeftMouseButton);
                window.MouseMove(
                    finish,
                    RawInputModifiers.LeftMouseButton);
                window.MouseUp(
                    finish,
                    MouseButton.Left,
                    RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();

                panel.SplitterPosition.Should().BeApproximately(165, 1);
                saved.Should().NotBeNull();
                saved!.GridSplitterPosition.Should().BeApproximately(
                    165,
                    1);
                Required<Grid>(control, "DungeonRoot")
                    .RowDefinitions[2].ActualHeight.Should().BeApproximately(
                        165,
                        1);
            }
            finally
            {
                window.Close();
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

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

    private static void PressSpace(Window window, InputElement element)
    {
        element.Focus().Should().BeTrue();
        window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    private static T Required<T>(Control control, string name)
        where T : Control
    {
        return control.FindControl<T>(name)
               ?? throw new InvalidOperationException(
                   $"Required control '{name}' was not found.");
    }

    private static DungeonPanelViewModel CreatePanel(
        string directory,
        string fixture,
        Action<DungeonPresentationSettings>? onSave = null)
    {
        var adapter = new DungeonFeatureAdapter(
            new DungeonHistoryStore(
                Path.Combine(directory, "DungeonRuns.json")),
            new DungeonPresentationSettings(false, 125),
            Now,
            settings =>
            {
                onSave?.Invoke(settings);
                return true;
            });
        return new DungeonPanelViewModel(
            adapter,
            LoadTranslations(),
            fixture,
            Now,
            mapIndex => mapIndex switch
            {
                "1001" => "Mardale",
                "4001" => "The Eternal Battle",
                "5001" => "The Willows",
                "6001" => "Knightfall Abbey",
                "7001" => "Abyssal Depths",
                _ => mapIndex
            },
            uniqueName => uniqueName == "T6_MAIN_SWORD_FIXTURE"
                ? new ItemCatalogEntry(
                    9_101,
                    uniqueName,
                    new Dictionary<string, string>
                    {
                        ["en-US"] = "Fixture Sword"
                    },
                    6,
                    0,
                    uniqueName,
                    string.Empty,
                    string.Empty)
                : null);
    }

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

    private static string CreateTemporaryDirectory()
    {
        var path = Path.Combine(
            Path.GetTempPath(),
            $"albion-dungeon-control-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }
}
