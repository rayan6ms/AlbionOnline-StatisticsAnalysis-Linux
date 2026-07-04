using System.Globalization;

namespace StatisticsAnalysisTool.LinuxDesktop;

public readonly record struct DesktopFixtureWindowSize(
    double Width,
    double Height)
{
    private const int MinimumWidth = 1000;
    private const int MinimumHeight = 500;
    private const int MaximumDimension = 7680;

    public static DesktopFixtureWindowSize? FromArguments(
        IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);

        var hasFixture = args.Any(argument =>
            argument.StartsWith("--", StringComparison.Ordinal)
            && argument.EndsWith("-fixture", StringComparison.Ordinal));
        if (!hasFixture)
        {
            return null;
        }

        for (var index = 0; index < args.Count - 1; index++)
        {
            if (!string.Equals(
                    args[index],
                    "--fixture-window-size",
                    StringComparison.Ordinal))
            {
                continue;
            }

            return Parse(args[index + 1]);
        }

        return null;
    }

    public static DesktopFixtureWindowSize Parse(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);

        var dimensions = value.Split(
            ['x', 'X'],
            StringSplitOptions.TrimEntries);
        if (dimensions.Length != 2
            || !int.TryParse(
                dimensions[0],
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var width)
            || !int.TryParse(
                dimensions[1],
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var height)
            || width < MinimumWidth
            || height < MinimumHeight
            || width > MaximumDimension
            || height > MaximumDimension)
        {
            throw new ArgumentException(
                "Fixture window size must be WIDTHxHEIGHT between "
                + $"{MinimumWidth}x{MinimumHeight} and "
                + $"{MaximumDimension}x{MaximumDimension}.",
                nameof(value));
        }

        return new DesktopFixtureWindowSize(width, height);
    }
}
