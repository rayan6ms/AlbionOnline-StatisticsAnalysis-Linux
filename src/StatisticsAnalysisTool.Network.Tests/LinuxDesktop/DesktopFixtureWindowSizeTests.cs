using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.LinuxDesktop;

namespace StatisticsAnalysisTool.Network.Tests.LinuxDesktop;

public sealed class DesktopFixtureWindowSizeTests
{
    [TestCase("1000x500", 1000, 500)]
    [TestCase("1000X550", 1000, 550)]
    [TestCase("1200x800", 1200, 800)]
    public void ParseReturnsExactLogicalDimensions(
        string value,
        double expectedWidth,
        double expectedHeight)
    {
        var result = DesktopFixtureWindowSize.Parse(value);

        result.Width.Should().Be(expectedWidth);
        result.Height.Should().Be(expectedHeight);
    }

    [TestCase("999x550")]
    [TestCase("1000x499")]
    [TestCase("1000")]
    [TestCase("wide")]
    [TestCase("1000.5x550")]
    public void ParseRejectsNonContractDimensions(string value)
    {
        var action = () => DesktopFixtureWindowSize.Parse(value);

        action.Should().Throw<ArgumentException>();
    }

    [Test]
    public void FromArgumentsReadsOnlyTheNamedOption()
    {
        string[] args =
        [
            "--dashboard-fixture",
            "empty",
            "--fixture-window-size",
            "1200x800"
        ];

        DesktopFixtureWindowSize.FromArguments(args)
            .Should()
            .Be(new DesktopFixtureWindowSize(1200, 800));
        DesktopFixtureWindowSize.FromArguments(
                ["--dashboard-fixture", "empty"])
            .Should()
            .BeNull();
        DesktopFixtureWindowSize.FromArguments(
                ["--fixture-window-size", "1200x800"])
            .Should()
            .BeNull("the size override must remain fixture-only");
    }

    [TestCase("overview", 0, false)]
    [TestCase("diagrams", 1, false)]
    [TestCase("ranking", 2, false)]
    [TestCase("ranking-info", 2, true)]
    public void TradePresentationReadsGuardedViews(
        string view,
        int tabIndex,
        bool showInformation)
    {
        var result = TradeFixturePresentationOptions.FromArguments(
            ["--trade-fixture", "populated", "--trade-view", view]);

        result.Should().Be(new TradeFixturePresentationOptions(
            tabIndex,
            showInformation,
            TradeFixtureDialog.None));
        TradeFixturePresentationOptions.FromArguments(
                ["--trade-view", view])
            .Should()
            .BeNull("presentation overrides must remain fixture-only");
    }

    [TestCase("none", TradeFixtureDialog.None)]
    [TestCase("confirmation", TradeFixtureDialog.Confirmation)]
    [TestCase("picker", TradeFixtureDialog.ExportPicker)]
    public void TradePresentationReadsGuardedDialogs(
        string dialog,
        TradeFixtureDialog expected)
    {
        TradeFixturePresentationOptions.FromArguments(
                [
                    "--trade-fixture", "selected",
                    "--trade-dialog", dialog
                ])
            .Should()
            .Be(new TradeFixturePresentationOptions(0, false, expected));
    }

    [TestCase("unknown", "none")]
    [TestCase("overview", "message-box")]
    public void TradePresentationRejectsUnknownFixtureStates(
        string view,
        string dialog)
    {
        var action = () => TradeFixturePresentationOptions.FromArguments(
            [
                "--trade-fixture", "populated",
                "--trade-view", view,
                "--trade-dialog", dialog
            ]);

        action.Should().Throw<ArgumentException>();
    }

    [TestCase(true, "--trade-fixture", "populated", "--trade-dialog", "picker")]
    [TestCase(false, "--trade-fixture", "populated", "--trade-dialog", "none")]
    [TestCase(false, "--trade-dialog", "picker")]
    public void GtkPickerOverrideRemainsTradeFixtureOnly(
        bool expected,
        params string[] args)
    {
        Program.UseGtkFilePickerForFixture(args).Should().Be(expected);
    }
}
