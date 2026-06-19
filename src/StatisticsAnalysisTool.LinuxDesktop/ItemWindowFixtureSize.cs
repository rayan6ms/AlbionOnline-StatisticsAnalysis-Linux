using System.Globalization;

namespace StatisticsAnalysisTool.LinuxDesktop;

internal readonly record struct ItemWindowFixtureSize(
    double Width,
    double Height)
{
    private const int MinimumWidth = 900;
    private const int MinimumHeight = 350;
    private const int MaximumDimension = 7680;

    public static ItemWindowFixtureSize? FromArguments(
        IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);

        for (var index = 0; index < args.Count - 1; index++)
        {
            if (!string.Equals(
                    args[index],
                    "--item-window-size",
                    StringComparison.Ordinal))
            {
                continue;
            }

            return Parse(args[index + 1]);
        }

        return null;
    }

    public static ItemWindowFixtureSize Parse(string value)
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
                "Item Window fixture size must be WIDTHxHEIGHT between "
                + $"{MinimumWidth}x{MinimumHeight} and "
                + $"{MaximumDimension}x{MaximumDimension}.",
                nameof(value));
        }

        return new ItemWindowFixtureSize(width, height);
    }
}
