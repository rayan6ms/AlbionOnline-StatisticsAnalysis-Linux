using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.NUnit;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.LinuxDesktop;
using StatisticsAnalysisTool.LinuxDesktop.Services;

namespace StatisticsAnalysisTool.Network.Tests.LinuxDesktop;

[TestFixture]
public sealed class TradeHostInteractionHeadlessTests
{
    [Test]
    public void CsvPickerOptions_MatchTheNativeWindowsSaveContract()
    {
        var options = AvaloniaTradeFilePicker.CreateSaveOptions(
            "trades-2026-08-07-10-15-00utc");

        options.Title.Should().BeNull();
        options.SuggestedFileName.Should().Be(
            "trades-2026-08-07-10-15-00utc");
        options.DefaultExtension.Should().Be("csv");
        options.FileTypeChoices.Should().ContainSingle();
        var csv = options.FileTypeChoices![0];
        csv.Name.Should().Be("CSV documents (.csv)");
        csv.Patterns.Should().Equal("*.csv");
        csv.MimeTypes.Should().Equal("text/csv");
    }

    [AvaloniaTest]
    public async Task ConfirmationDialog_MatchesWindowsGeometryFocusAndNoResult()
    {
        var owner = ShowOwner();
        try
        {
            var dialog = CreateDialog();
            var pending = dialog.ShowDialog<bool?>(owner);
            Dispatcher.UIThread.RunJobs();

            dialog.Bounds.Size.Should().Be(new Size(500, 200));
            dialog.WindowStartupLocation.Should().Be(
                WindowStartupLocation.CenterScreen);
            dialog.CanResize.Should().BeFalse();
            dialog.WindowDecorations.Should().Be(WindowDecorations.None);
            dialog.ShowInTaskbar.Should().BeFalse();
            dialog.Topmost.Should().BeTrue();

            Required<Border>(dialog, "ConfirmationHeader")
                .Bounds.Height.Should().Be(33);
            var icon = Required<Grid>(dialog, "ConfirmationWarningIcon");
            icon.Bounds.Size.Should().Be(new Size(26, 26));
            icon.Margin.Should().Be(new Thickness(10, 3, 0, 0));
            Required<TextBlock>(dialog, "ConfirmationTitle").Margin
                .Should().Be(new Thickness(41, 0, 61, 0));
            Required<TextBlock>(dialog, "ConfirmationMessage").Margin
                .Should().Be(new Thickness(10, 38, 10, 54));

            var close = Required<Button>(dialog, "ConfirmationCloseButton");
            var yes = Required<Button>(dialog, "ConfirmationYesButton");
            var no = Required<Button>(dialog, "ConfirmationNoButton");
            close.Bounds.Size.Should().Be(new Size(28, 28));
            close.Margin.Should().Be(new Thickness(-2, 0, 0, 0));
            yes.Bounds.Size.Should().Be(new Size(200, 34));
            yes.Margin.Should().Be(new Thickness(10, 0, 0, 10));
            no.Bounds.Size.Should().Be(new Size(200, 34));
            no.Margin.Should().Be(new Thickness(0, 0, 10, 10));
            ColorOf(yes.Background).Should().Be(Color.Parse("#B00E29"));
            ColorOf(no.Background).Should().Be(Color.Parse("#185D8B"));

            PressKey(dialog, PhysicalKey.Escape, RawInputModifiers.None);
            pending.IsCompleted.Should().BeFalse();
            close.Focus().Should().BeTrue();
            PressTab(dialog);
            dialog.FocusManager!.GetFocusedElement().Should().BeSameAs(yes);
            PressTab(dialog);
            dialog.FocusManager.GetFocusedElement().Should().BeSameAs(no);
            PressKey(
                dialog,
                PhysicalKey.Tab,
                RawInputModifiers.Shift);
            dialog.FocusManager.GetFocusedElement().Should().BeSameAs(yes);
            PressKey(
                dialog,
                PhysicalKey.Tab,
                RawInputModifiers.Shift);
            dialog.FocusManager.GetFocusedElement().Should().BeSameAs(close);
            PressTab(dialog);
            PressTab(dialog);
            PressSpace(dialog);

            (await pending).Should().BeFalse();
        }
        finally
        {
            owner.Close();
        }
    }

    [AvaloniaTest]
    public async Task ConfirmationDialog_YesAndCloseReturnWindowsResults()
    {
        var owner = ShowOwner();
        try
        {
            var yesDialog = CreateDialog();
            var yesPending = yesDialog.ShowDialog<bool?>(owner);
            Dispatcher.UIThread.RunJobs();
            Required<Button>(yesDialog, "ConfirmationYesButton")
                .Focus().Should().BeTrue();
            PressKey(yesDialog, PhysicalKey.Enter, RawInputModifiers.None);
            (await yesPending).Should().BeTrue();

            var closeDialog = CreateDialog();
            var closePending = closeDialog.ShowDialog<bool?>(owner);
            Dispatcher.UIThread.RunJobs();
            Click(closeDialog, Required<Button>(
                closeDialog,
                "ConfirmationCloseButton"));
            (await closePending).Should().BeFalse();
        }
        finally
        {
            owner.Close();
        }
    }

    private static ConfirmationDialogWindow CreateDialog() => new()
    {
        DataContext = new ConfirmationDialogViewModel(
            "Delete selected trades",
            "Are you sure you want to delete the selected trades?",
            "Yes",
            "No")
    };

    private static Window ShowOwner()
    {
        var owner = new Window { Width = 1000, Height = 550 };
        owner.Show();
        Dispatcher.UIThread.RunJobs();
        return owner;
    }

    private static void PressTab(Window window)
    {
        PressKey(window, PhysicalKey.Tab, RawInputModifiers.None);
    }

    private static void PressSpace(Window window)
    {
        PressKey(window, PhysicalKey.Space, RawInputModifiers.None);
    }

    private static void PressKey(
        Window window,
        PhysicalKey key,
        RawInputModifiers modifiers)
    {
        window.KeyPressQwerty(key, modifiers);
        if (window.IsVisible)
        {
            window.KeyReleaseQwerty(key, modifiers);
        }
        Dispatcher.UIThread.RunJobs();
    }

    private static void Click(Window window, Control control)
    {
        var point = control.TranslatePoint(
            new Point(control.Bounds.Width / 2, control.Bounds.Height / 2),
            window) ?? throw new InvalidOperationException(
            $"Control '{control.Name}' was not connected.");
        window.MouseDown(
            point,
            MouseButton.Left,
            RawInputModifiers.LeftMouseButton);
        window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    private static Color ColorOf(IBrush? brush) =>
        brush.Should().BeAssignableTo<ISolidColorBrush>().Subject.Color;

    private static T Required<T>(Control control, string name)
        where T : Control => control.FindControl<T>(name)
                           ?? throw new InvalidOperationException(
                               $"Required control '{name}' was not found.");
}
