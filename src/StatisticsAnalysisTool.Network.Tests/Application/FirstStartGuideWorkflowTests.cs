using FluentAssertions;
using NUnit.Framework;
using StatisticsAnalysisTool.ApplicationCore.FirstStart;
using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.Network.Tests.Application;

[TestFixture]
public sealed class FirstStartGuideWorkflowTests
{
    [Test]
    public void Workflow_AdvancesThroughTheSixWindowsOrderedSteps()
    {
        var workflow = new FirstStartGuideWorkflow(
            "en-US",
            "/games/Albion Online",
            AlbionServerLocation.Europe,
            LinuxCaptureSetupMode.ManagedService);
        var visited = new List<FirstStartGuideStep>
        {
            workflow.CurrentStep
        };

        while (!workflow.IsCompleted)
        {
            workflow.TryMoveNext(_ => true).Should().Be(
                FirstStartGuideValidationError.None);
            if (!workflow.IsCompleted)
            {
                visited.Add(workflow.CurrentStep);
            }
        }

        visited.Should().Equal(
            FirstStartGuideStep.Language,
            FirstStartGuideStep.GameFolder,
            FirstStartGuideStep.Server,
            FirstStartGuideStep.CaptureSetup,
            FirstStartGuideStep.Navigation,
            FirstStartGuideStep.Donation);
        workflow.CurrentStepNumber.Should().Be(6);
        workflow.IsFinalStep.Should().BeTrue();
    }

    [Test]
    public void Workflow_InvalidRequiredSelectionsCannotAdvance()
    {
        var workflow = new FirstStartGuideWorkflow(
            null,
            string.Empty,
            null,
            null);

        workflow.TryMoveNext(_ => false).Should().Be(
            FirstStartGuideValidationError.LanguageRequired);
        workflow.CurrentStep.Should().Be(
            FirstStartGuideStep.Language);

        workflow.CultureName = "en-US";
        workflow.TryMoveNext(_ => false).Should().Be(
            FirstStartGuideValidationError.None);
        workflow.TryMoveNext(_ => false).Should().Be(
            FirstStartGuideValidationError.GameFolderInvalid);
        workflow.CurrentStep.Should().Be(
            FirstStartGuideStep.GameFolder);
    }

    [Test]
    public void Workflow_BackPreservesSelectionsAndStopsAtLanguage()
    {
        var workflow = new FirstStartGuideWorkflow(
            "pt-BR",
            "/game",
            AlbionServerLocation.Asia,
            LinuxCaptureSetupMode.ManualHelper,
            FirstStartGuideStep.Server);

        workflow.MoveBack();
        workflow.CurrentStep.Should().Be(
            FirstStartGuideStep.GameFolder);
        workflow.CultureName.Should().Be("pt-BR");
        workflow.Server.Should().Be(AlbionServerLocation.Asia);
        workflow.CaptureSetupMode.Should().Be(
            LinuxCaptureSetupMode.ManualHelper);

        workflow.MoveBack();
        workflow.MoveBack();
        workflow.CurrentStep.Should().Be(
            FirstStartGuideStep.Language);
    }
}
