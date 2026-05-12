namespace StatisticsAnalysisTool.ApplicationCore.GameData;

public enum GameDataPreparationPhase
{
    SelectingFolder,
    ValidatingFolder,
    Preparing,
    Ready,
    Failed,
    Cancelled
}

public sealed record GameDataPreparationState
{
    public GameDataPreparationPhase Phase { get; init; } =
        GameDataPreparationPhase.SelectingFolder;

    public string? GameFolder { get; init; }

    public string Message { get; init; } = string.Empty;

    public double ProgressPercentage { get; init; }

    public bool IsFolderSelectionVisible =>
        Phase is GameDataPreparationPhase.SelectingFolder
            or GameDataPreparationPhase.ValidatingFolder
            or GameDataPreparationPhase.Failed;

    public bool IsPreparing =>
        Phase == GameDataPreparationPhase.Preparing;

    public bool CanConfirm =>
        Phase == GameDataPreparationPhase.SelectingFolder
        && !string.IsNullOrWhiteSpace(GameFolder);

    public bool CanRetry =>
        Phase == GameDataPreparationPhase.Failed
        && !string.IsNullOrWhiteSpace(GameFolder);

    public static GameDataPreparationState Select(
        string? gameFolder = null,
        string message = "")
    {
        return new GameDataPreparationState
        {
            GameFolder = gameFolder,
            Message = message
        };
    }

    public GameDataPreparationState Validate(bool isValid, string errorMessage)
    {
        return isValid
            ? this with
            {
                Phase = GameDataPreparationPhase.SelectingFolder,
                Message = string.Empty
            }
            : this with
            {
                Phase = GameDataPreparationPhase.ValidatingFolder,
                Message = errorMessage
            };
    }

    public GameDataPreparationState Prepare()
    {
        if (string.IsNullOrWhiteSpace(GameFolder))
        {
            throw new InvalidOperationException(
                "A game folder is required before preparation can start.");
        }

        return this with
        {
            Phase = GameDataPreparationPhase.Preparing,
            Message = string.Empty,
            ProgressPercentage = 0
        };
    }

    public GameDataPreparationState ReportProgress(double percentage)
    {
        if (Phase != GameDataPreparationPhase.Preparing)
        {
            return this;
        }

        return this with
        {
            ProgressPercentage = Math.Clamp(percentage, 0, 100)
        };
    }

    public GameDataPreparationState Complete(string message = "")
    {
        return this with
        {
            Phase = GameDataPreparationPhase.Ready,
            Message = message,
            ProgressPercentage = 100
        };
    }

    public GameDataPreparationState Fail(string message)
    {
        return this with
        {
            Phase = GameDataPreparationPhase.Failed,
            Message = message
        };
    }

    public GameDataPreparationState Cancel()
    {
        return this with
        {
            Phase = GameDataPreparationPhase.Cancelled
        };
    }
}
