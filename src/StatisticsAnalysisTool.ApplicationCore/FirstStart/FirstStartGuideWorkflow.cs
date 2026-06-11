using StatisticsAnalysisTool.ApplicationCore.Tracking;
using StatisticsAnalysisTool.Network.Tracking;

namespace StatisticsAnalysisTool.ApplicationCore.FirstStart;

public enum FirstStartGuideStep
{
    Language,
    GameFolder,
    Server,
    CaptureSetup,
    Navigation,
    Donation
}

public enum FirstStartGuideValidationError
{
    None,
    LanguageRequired,
    GameFolderInvalid,
    ServerRequired,
    CaptureSetupRequired
}

public sealed class FirstStartGuideWorkflow
{
    public const int StepCount = 6;

    public FirstStartGuideWorkflow(
        string? cultureName,
        string? gameFolder,
        AlbionServerLocation? server,
        LinuxCaptureSetupMode? captureSetupMode,
        FirstStartGuideStep initialStep = FirstStartGuideStep.Language)
    {
        CultureName = cultureName;
        GameFolder = gameFolder ?? string.Empty;
        Server = server;
        CaptureSetupMode = captureSetupMode;
        CurrentStep = initialStep;
    }

    public FirstStartGuideStep CurrentStep { get; private set; }
    public string? CultureName { get; set; }
    public string GameFolder { get; set; }
    public AlbionServerLocation? Server { get; set; }
    public LinuxCaptureSetupMode? CaptureSetupMode { get; set; }
    public bool IsCompleted { get; private set; }

    public bool CanMoveBack => CurrentStep > FirstStartGuideStep.Language;
    public bool IsFinalStep => CurrentStep == FirstStartGuideStep.Donation;
    public int CurrentStepNumber => (int) CurrentStep + 1;

    public FirstStartGuideValidationError ValidateCurrentStep(
        Func<string, bool> isValidGameFolder)
    {
        ArgumentNullException.ThrowIfNull(isValidGameFolder);

        return CurrentStep switch
        {
            FirstStartGuideStep.Language
                when string.IsNullOrWhiteSpace(CultureName) =>
                FirstStartGuideValidationError.LanguageRequired,
            FirstStartGuideStep.GameFolder
                when !isValidGameFolder(GameFolder) =>
                FirstStartGuideValidationError.GameFolderInvalid,
            FirstStartGuideStep.Server
                when Server is not (
                    AlbionServerLocation.America
                    or AlbionServerLocation.Asia
                    or AlbionServerLocation.Europe) =>
                FirstStartGuideValidationError.ServerRequired,
            FirstStartGuideStep.CaptureSetup
                when CaptureSetupMode is null =>
                FirstStartGuideValidationError.CaptureSetupRequired,
            _ => FirstStartGuideValidationError.None
        };
    }

    public FirstStartGuideValidationError TryMoveNext(
        Func<string, bool> isValidGameFolder)
    {
        var error = ValidateCurrentStep(isValidGameFolder);
        if (error != FirstStartGuideValidationError.None)
        {
            return error;
        }

        if (IsFinalStep)
        {
            IsCompleted = true;
            return FirstStartGuideValidationError.None;
        }

        CurrentStep++;
        return FirstStartGuideValidationError.None;
    }

    public void MoveBack()
    {
        if (CanMoveBack)
        {
            CurrentStep--;
        }
    }
}
