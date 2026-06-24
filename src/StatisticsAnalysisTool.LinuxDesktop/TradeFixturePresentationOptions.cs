namespace StatisticsAnalysisTool.LinuxDesktop;

public enum TradeFixtureDialog
{
    None,
    Confirmation,
    ExportPicker
}

public readonly record struct TradeFixturePresentationOptions(
    int TabIndex,
    bool ShowInformation,
    TradeFixtureDialog Dialog)
{
    public static TradeFixturePresentationOptions? FromArguments(
        IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);

        if (!HasOption(args, "--trade-fixture"))
        {
            return null;
        }

        var view = GetOption(args, "--trade-view")?
            .Trim()
            .ToLowerInvariant() ?? "overview";
        var (tabIndex, showInformation) = view switch
        {
            "overview" => (0, false),
            "diagrams" => (1, false),
            "ranking" => (2, false),
            "ranking-info" => (2, true),
            _ => throw new ArgumentException(
                "Trade fixture view must be overview, diagrams, ranking, "
                + "or ranking-info.",
                nameof(args))
        };

        var dialog = GetOption(args, "--trade-dialog")?
            .Trim()
            .ToLowerInvariant() switch
        {
            null or "" or "none" => TradeFixtureDialog.None,
            "confirmation" => TradeFixtureDialog.Confirmation,
            "picker" => TradeFixtureDialog.ExportPicker,
            _ => throw new ArgumentException(
                "Trade fixture dialog must be none, confirmation, or picker.",
                nameof(args))
        };

        return new TradeFixturePresentationOptions(
            tabIndex,
            showInformation,
            dialog);
    }

    private static bool HasOption(
        IReadOnlyList<string> args,
        string option) =>
        args.Any(argument => string.Equals(
            argument,
            option,
            StringComparison.Ordinal));

    private static string? GetOption(
        IReadOnlyList<string> args,
        string option)
    {
        for (var index = 0; index < args.Count - 1; index++)
        {
            if (string.Equals(args[index], option, StringComparison.Ordinal))
            {
                return args[index + 1];
            }
        }

        return null;
    }
}
