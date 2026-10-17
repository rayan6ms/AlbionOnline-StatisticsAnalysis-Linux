using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameData;
using StatisticsAnalysisTool.ApplicationCore.Items;
using StatisticsAnalysisTool.LinuxDesktop;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;

namespace StatisticsAnalysisTool.Network.Tests.LinuxDesktop;

[TestFixture]
public sealed class ItemPresentationHeadlessTests
{
    private static readonly DateTimeOffset Now = new(
        2026,
        8,
        9,
        12,
        0,
        0,
        TimeSpan.Zero);

    [Test]
    public async Task FixtureProjection_UsesSharedSearchAndCanonicalOpenRequest()
    {
        ItemWindowOpenRequest? opened = null;
        var panel = CreatePanel("populated", request =>
        {
            opened = request;
            return Task.CompletedTask;
        });

        panel.Rows.Should().HaveCount(2);
        panel.CounterText.Should().Be("2/2");
        panel.Rows.Single(row => row.Result.Item.ItemIndex == 9_101)
            .EstimatedMarketValueText.Should().Be("942,500");

        panel.ShowOnlyAlerts = true;
        panel.ShowOnlyFavorites = true;
        panel.ShowOnlyAlerts.Should().BeFalse();
        panel.ShowOnlyFavorites.Should().BeTrue();
        panel.Reset();
        panel.ShowOnlyFavorites.Should().BeTrue(
            "the Windows reset leaves alert/favorite choices unchanged");

        await panel.OpenAsync(panel.Rows[0]);

        opened.Should().NotBeNull();
        opened!.Item.Should().Be(panel.Rows[0].Result.Item);
        opened.OpenMode.Should().Be(ItemWindowOpenMode.OpenNewWindow);
    }

    [Test]
    public void FixtureStates_AreDeterministicAndDoNotActivateProductMode()
    {
        var empty = CreatePanel("empty");
        var filtered = CreatePanel("filtered");
        var information = CreatePanel("information");
        var dormant = new ItemSearchPanelViewModel(
            LoadTranslations(),
            null!,
            null,
            Now,
            _ => Task.CompletedTask);

        empty.Rows.Should().BeEmpty();
        empty.CounterText.Should().Be("0/2");
        filtered.Rows.Should().ContainSingle(row =>
            row.Result.Metadata.UniqueName == "T6_MAIN_SWORD_FIXTURE");
        filtered.ShowOnlyFavorites.Should().BeTrue();
        filtered.SelectedTier.Value.Should().Be(6);
        information.ShowInformation.Should().BeTrue();
        dormant.IsFixture.Should().BeFalse();
    }

    [Test]
    public void FixtureControls_UseTransactionalStateAndResolvedImageBoundary()
    {
        var directory = Path.Combine(
            TestContext.CurrentContext.WorkDirectory,
            $"item-panel-state-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var state = new ItemSearchUserStateService(
                new ItemSearchUserStateStore(
                    Path.Combine(directory, "FavoriteItems.json"),
                    Path.Combine(directory, "ActiveAlerts.json")));
            var estimatedValues = new EstimatedMarketValueService(
                new EstimatedMarketValueStore(
                    Path.Combine(directory, "EstimatedMarketValues.json")));
            var fallback = new DrawingImage();
            var resolved = new DrawingImage();
            ItemSearchPanelViewModel? panel = null;

            ItemSearchUserStateChange SetFavorite(string name, bool value)
            {
                var change = state.SetFavorite(name, value);
                panel!.SetStates(state.CreateItemStates(Catalog, estimatedValues));
                return change;
            }

            ItemSearchUserStateChange SetAlert(
                string name,
                bool value,
                int threshold)
            {
                var change = state.SetAlert(name, value, threshold);
                panel!.SetStates(state.CreateItemStates(Catalog, estimatedValues));
                return change;
            }

            panel = new ItemSearchPanelViewModel(
                LoadTranslations(),
                fallback,
                "populated",
                Now,
                _ => Task.CompletedTask,
                (_, _) => Task.FromResult<IImage?>(resolved),
                () => 3,
                SetFavorite,
                SetAlert);
            panel.SetCatalog(Catalog);
            panel.SetStates(state.CreateItemStates(Catalog, estimatedValues));

            panel.Rows.Should().HaveCount(2);
            panel.Rows.Should().OnlyContain(row =>
                ReferenceEquals(row.Image, resolved));
            panel.LocalImageCounterText.Should().Be("3");
            panel.SetFavorite(panel.Rows[0], true).Status.Should()
                .Be(ItemSearchUserStateChangeStatus.Applied);
            panel.Rows[0].IsFavorite.Should().BeTrue();
            panel.SetAlert(panel.Rows[0], true, 42_000).Status.Should()
                .Be(ItemSearchUserStateChangeStatus.Applied);
            panel.Rows[0].IsAlertActive.Should().BeTrue();
            panel.Rows[0].AlertMinSellPrice.Should().Be(42_000);
            panel.HasStateError.Should().BeFalse();

            panel.SetAlert(panel.Rows[0], true, 0).Status.Should()
                .Be(ItemSearchUserStateChangeStatus.Rejected);
            panel.HasStateError.Should().BeTrue();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [AvaloniaTest]
    public void ItemSearch_DefaultViewportPreservesExactWpfFilterGeometry()
    {
        var panel = CreatePanel("populated");
        var control = new ItemSearchControl { DataContext = panel };
        var window = Show(control, 900, 400);
        try
        {
            Required<Grid>(control, "ItemSearchRoot").Bounds.Size
                .Should().Be(new Size(900, 400));
            var search = Required<TextBox>(control, "SearchBox");
            search.Bounds.Position.Should().Be(new Point(10, 10));
            search.Bounds.Size.Should().Be(new Size(220, 22));
            var reset = Required<Button>(control, "FilterResetButton");
            reset.Bounds.Position.Should().Be(new Point(235, 11));
            reset.Bounds.Size.Should().Be(new Size(20, 20));

            foreach (var name in new[]
                     {
                         "CategorySelector", "SubCategory1Selector",
                         "SubCategory2Selector", "SubCategory3Selector"
                     })
            {
                Required<ComboBox>(control, name).Bounds.Width
                    .Should().Be(150);
            }

            Required<ComboBox>(control, "TierSelector").Bounds.Width
                .Should().BeGreaterThanOrEqualTo(70);
            Required<ComboBox>(control, "LevelSelector").Bounds.Width
                .Should().BeGreaterThanOrEqualTo(70);
            Required<Grid>(control, "ItemResultsRegion").Bounds.Top
                .Should().Be(90);
            Required<ListBox>(control, "ItemRows").Items.Count.Should().Be(2);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTest]
    public void ItemWindow_PreservesExactDefaultMinimumAndHeaderGeometry()
    {
        var window = new ItemWindow();
        window.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            window.Bounds.Size.Should().Be(new Size(1210, 420));
            window.MinWidth.Should().Be(900);
            window.MinHeight.Should().Be(350);
            window.WindowDecorations.Should().Be(WindowDecorations.None);
            window.CanResize.Should().BeTrue();
            Required<Grid>(window, "ItemWindowHeader").Bounds.Height
                .Should().Be(80);
            Required<TabControl>(window, "ItemWindowTabs").Items.Count
                .Should().Be(5);
            Required<Button>(window, "MinimizeButton").TabIndex.Should().Be(0);
            Required<Button>(window, "MaximizeButton").TabIndex.Should().Be(1);
            Required<Button>(window, "CloseButton").TabIndex.Should().Be(2);
            Required<Button>(window, "RefreshButton").TabIndex.Should().Be(3);
            Required<TabControl>(window, "ItemWindowTabs").TabIndex.Should().Be(4);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTest]
    public async Task ItemSearch_LocalizesFocusesAndOpensSelectedRowFromKeyboard()
    {
        ItemWindowOpenRequest? opened = null;
        var panel = CreatePanel(
            "populated",
            request =>
            {
                opened = request;
                return Task.CompletedTask;
            },
            "pt-BR");
        var control = new ItemSearchControl { DataContext = panel };
        var window = Show(control, 900, 400);
        try
        {
            var search = Required<TextBox>(control, "SearchBox");
            window.FocusManager!.GetFocusedElement().Should().BeSameAs(search);
            AutomationProperties.GetName(search).Should().Be("Pesquisa de itens");
            Required<CheckBox>(control, "ShowOnlyAlertsToggle").Content
                .Should().Be("Mostrar somente itens com alerta ativado");
            Required<CheckBox>(control, "ShowOnlyFavoritesToggle").Content
                .Should().Be("Mostrar somente favoritos");
            Required<TextBlock>(control, "AlertHeader").Text
                .Should().Be("O alerta está ativado");
            Required<TextBlock>(control, "ThresholdHeader").Text
                .Should().Be("Preço de Corte");

            var information = Required<Button>(control, "InformationTrigger");
            information.Focus().Should().BeTrue();
            panel.ShowInformation.Should().BeTrue();
            PressKey(window, PhysicalKey.Escape);
            panel.ShowInformation.Should().BeFalse();
            PressKey(window, PhysicalKey.Space);
            panel.ShowInformation.Should().BeTrue();
            PressKey(window, PhysicalKey.Escape);
            panel.ShowInformation.Should().BeFalse();

            var rows = Required<ListBox>(control, "ItemRows");
            rows.SelectedIndex = 0;
            Dispatcher.UIThread.RunJobs();
            var selectedContainer = rows.ContainerFromIndex(0)
                ?? throw new InvalidOperationException(
                    "The selected Item Search row was not realized.");
            selectedContainer.Focus().Should().BeTrue();
            PressKey(window, PhysicalKey.Enter);

            opened.Should().NotBeNull();
            opened!.Item.Should().Be(panel.Rows[0].Result.Item);
        }
        finally
        {
            window.Close();
        }

        await Task.CompletedTask;
    }

    [AvaloniaTest]
    public void ItemCommands_ExposeInvokePeersAndRetainEditedAlertThreshold()
    {
        var panel = CreatePanel("populated");
        var control = new ItemSearchControl { DataContext = panel };
        var window = Show(control, 900, 400);
        try
        {
            Required<TextBox>(control, "SearchBox").Text = "holy";
            Dispatcher.UIThread.RunJobs();
            var row = panel.Rows.Single();
            var threshold = control.GetVisualDescendants()
                .OfType<TextBox>()
                .Single(candidate => ReferenceEquals(candidate.DataContext, row));
            threshold.Text = "123456";
            Dispatcher.UIThread.RunJobs();

            row.AlertMinSellPrice.Should().Be(123456);

            var copy = new AccessibleCopyTextBlock();
            var copyInvoked = false;
            copy.AutomationInvoked += (_, _) => copyInvoked = true;
            ControlAutomationPeer.CreatePeerForElement(copy)
                .GetProvider<IInvokeProvider>()!.Invoke();
            Dispatcher.UIThread.RunJobs();
            copyInvoked.Should().BeTrue();

            var itemRow = new AccessibleInvokeGrid();
            var rowInvoked = false;
            itemRow.AutomationInvoked += (_, _) => rowInvoked = true;
            ControlAutomationPeer.CreatePeerForElement(itemRow)
                .GetProvider<IInvokeProvider>()!.Invoke();
            Dispatcher.UIThread.RunJobs();
            rowInvoked.Should().BeTrue();
        }
        finally
        {
            window.Close();
        }
    }

    [Test]
    public void ItemWindowFixtureSize_AcceptsResizeEvidenceBounds()
    {
        ItemWindowFixtureSize.Parse("900x350").Should().Be(
            new ItemWindowFixtureSize(900, 350));
        ItemWindowFixtureSize.Parse("1400X700").Should().Be(
            new ItemWindowFixtureSize(1400, 700));
        var act = () => ItemWindowFixtureSize.Parse("899x350");
        act.Should().Throw<ArgumentException>();
    }

    private static ItemSearchPanelViewModel CreatePanel(
        string mode,
        Func<ItemWindowOpenRequest, Task>? open = null,
        string culture = "en-US")
    {
        var panel = new ItemSearchPanelViewModel(
            LoadTranslations(culture),
            null!,
            mode,
            Now,
            open ?? (_ => Task.CompletedTask));
        panel.SetCatalog(Catalog);
        return panel;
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

    private static T Required<T>(Control control, string name)
        where T : Control => control.FindControl<T>(name)
                           ?? throw new InvalidOperationException(
                               $"Required control '{name}' was not found.");

    private static void PressKey(Window window, PhysicalKey key)
    {
        window.KeyPressQwerty(key, RawInputModifiers.None);
        window.KeyReleaseQwerty(key, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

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

    private static ItemCatalog Catalog { get; } = new(
    [
        new ItemCatalogEntry(
            9_101,
            "T6_MAIN_SWORD_FIXTURE",
            new Dictionary<string, string> { ["en-US"] = "Fixture Sword" },
            6,
            0,
            string.Empty,
            "sword",
            string.Empty)
        {
            ShopCategory = "weapons",
            ShopSubCategory1 = "sword"
        },
        new ItemCatalogEntry(
            9_202,
            "T6_MAIN_HOLYSTAFF_FIXTURE",
            new Dictionary<string, string>
            {
                ["en-US"] = "Fixture Holy Staff"
            },
            6,
            0,
            string.Empty,
            "holy",
            string.Empty)
        {
            ShopCategory = "weapons",
            ShopSubCategory1 = "holystaff"
        }
    ]);
}
