using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.GameData;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class GameDataPreparationStateTests
{
    [Test]
    public void SelectionValidationAndRetry_PreserveTheChosenFolder()
    {
        var selected = GameDataPreparationState.Select("/games/albion");

        var invalid = selected.Validate(
            false,
            "Please select a correct folder");
        invalid.Phase.Should().Be(
            GameDataPreparationPhase.ValidatingFolder);
        invalid.CanConfirm.Should().BeFalse();
        invalid.GameFolder.Should().Be("/games/albion");

        var failed = selected
            .Validate(true, "unused")
            .Prepare()
            .ReportProgress(64)
            .Fail("synthetic extraction failure");
        failed.Phase.Should().Be(GameDataPreparationPhase.Failed);
        failed.CanRetry.Should().BeTrue();
        failed.GameFolder.Should().Be("/games/albion");
        failed.Message.Should().Contain("synthetic");
    }

    [Test]
    public void Preparation_ClampsProgressAndCompletesAtOneHundred()
    {
        var preparing = GameDataPreparationState
            .Select("/games/albion")
            .Prepare();

        preparing.ReportProgress(-5).ProgressPercentage.Should().Be(0);
        preparing.ReportProgress(42.5).ProgressPercentage.Should().Be(42.5);
        var ready = preparing.ReportProgress(150).Complete("ready");

        ready.Phase.Should().Be(GameDataPreparationPhase.Ready);
        ready.ProgressPercentage.Should().Be(100);
        ready.Message.Should().Be("ready");
    }

    [Test]
    public void Cancellation_IsAnExplicitTerminalState()
    {
        var cancelled = GameDataPreparationState
            .Select("/games/albion")
            .Prepare()
            .Cancel();

        cancelled.Phase.Should().Be(GameDataPreparationPhase.Cancelled);
        cancelled.IsPreparing.Should().BeFalse();
    }

    [Test]
    public void PreparationWithoutFolder_IsRejected()
    {
        var action = () => GameDataPreparationState.Select().Prepare();

        action.Should().Throw<InvalidOperationException>();
    }
}
