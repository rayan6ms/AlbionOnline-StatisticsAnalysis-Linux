using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using StatisticsAnalysisTool.LinuxDesktop.ViewModels;

namespace StatisticsAnalysisTool.LinuxDesktop;

internal sealed class TradeTimeOfDayHeatmapControl : Control
{
    internal const double LeftPadding = 72;
    internal const double TopPadding = 24;
    internal const double RightPadding = 14;
    internal const double BottomPadding = 38;
    internal const double CellGap = 4;
    internal const double LabelTextSize = 12;
    internal const double CellCornerRadius = 4;
    internal const int Hours = 24;
    internal const int Days = 7;

    public static readonly StyledProperty<
        IReadOnlyList<TradeTimeOfDayPointViewModel>?> PointsProperty =
        AvaloniaProperty.Register<TradeTimeOfDayHeatmapControl,
            IReadOnlyList<TradeTimeOfDayPointViewModel>?>(nameof(Points));

    public static readonly StyledProperty<TradeTimeOfDayMetric> MetricProperty =
        AvaloniaProperty.Register<TradeTimeOfDayHeatmapControl,
            TradeTimeOfDayMetric>(
            nameof(Metric),
            TradeTimeOfDayMetric.NetProfit);

    static TradeTimeOfDayHeatmapControl()
    {
        AffectsRender<TradeTimeOfDayHeatmapControl>(
            PointsProperty,
            MetricProperty);
    }

    public IReadOnlyList<TradeTimeOfDayPointViewModel>? Points
    {
        get => GetValue(PointsProperty);
        set => SetValue(PointsProperty, value);
    }

    public TradeTimeOfDayMetric Metric
    {
        get => GetValue(MetricProperty);
        set => SetValue(MetricProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var points = Points;
        var layout = CreateLayout(Bounds.Size);
        if (points is null || points.Count == 0 || !layout.IsValid)
        {
            return;
        }

        var lookup = new Dictionary<(DayOfWeek, int), TradeTimeOfDayPointViewModel>(points.Count);
        foreach (var point in points)
        {
            lookup[(point.DayOfWeek ?? DayOfWeek.Monday, point.Hour)] = point;
        }
        var values = points.Select(GetMetricValue).ToArray();
        var maxPositive = values.Where(value => value > 0d)
            .DefaultIfEmpty(0d)
            .Max();
        var maxNegative = values.Where(value => value < 0d)
            .Select(Math.Abs)
            .DefaultIfEmpty(0d)
            .Max();
        var stroke = CachedCellStroke;

        for (var dayIndex = 0; dayIndex < Days; dayIndex++)
        {
            var day = GetOrderedDay(dayIndex);
            for (var hour = 0; hour < Hours; hour++)
            {
                if (!lookup.TryGetValue((day, hour), out var point))
                {
                    continue;
                }

                var color = ResolveCellColor(
                    GetMetricValue(point),
                    maxPositive,
                    maxNegative,
                    NeutralColor,
                    PositiveColor,
                    NegativeColor);
                context.DrawRectangle(
                    GetCachedBrush(color),
                    stroke,
                    layout.GetCellBounds(dayIndex, hour),
                    CellCornerRadius,
                    CellCornerRadius);
            }
        }

        DrawLabels(context, layout);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var point = FindPoint(e.GetPosition(this));
        ToolTip.SetTip(this, point?.Tooltip);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        ToolTip.SetTip(this, null);
    }

    internal TradeTimeOfDayPointViewModel? FindPoint(Point position)
    {
        var points = Points;
        var layout = CreateLayout(Bounds.Size);
        if (points is null || !layout.IsValid)
        {
            return null;
        }

        for (var dayIndex = 0; dayIndex < Days; dayIndex++)
        {
            for (var hour = 0; hour < Hours; hour++)
            {
                if (!layout.GetCellBounds(dayIndex, hour).Contains(position))
                {
                    continue;
                }

                var day = GetOrderedDay(dayIndex);
                return points.FirstOrDefault(point =>
                    point.DayOfWeek == day && point.Hour == hour);
            }
        }

        return null;
    }

    internal static HeatmapLayout CreateLayout(Size size)
    {
        var plotWidth = size.Width - LeftPadding - RightPadding;
        var plotHeight = size.Height - TopPadding - BottomPadding;
        if (plotWidth <= 0 || plotHeight <= 0)
        {
            return HeatmapLayout.Invalid;
        }

        var cellWidth = (plotWidth - (Hours - 1) * CellGap) / Hours;
        var cellHeight = (plotHeight - (Days - 1) * CellGap) / Days;
        return cellWidth <= 0 || cellHeight <= 0
            ? HeatmapLayout.Invalid
            : new HeatmapLayout(
                LeftPadding,
                TopPadding,
                cellWidth,
                cellHeight,
                CellGap);
    }

    internal static DayOfWeek GetOrderedDay(int dayIndex) => dayIndex switch
    {
        0 => DayOfWeek.Monday,
        1 => DayOfWeek.Tuesday,
        2 => DayOfWeek.Wednesday,
        3 => DayOfWeek.Thursday,
        4 => DayOfWeek.Friday,
        5 => DayOfWeek.Saturday,
        _ => DayOfWeek.Sunday
    };

    internal static Color ResolveCellColor(
        double value,
        double maxPositive,
        double maxNegative,
        Color neutral,
        Color positive,
        Color negative)
    {
        if (Math.Abs(value) <= double.Epsilon)
        {
            return neutral;
        }

        if (value > 0d && maxPositive > 0d)
        {
            return Blend(neutral, positive, value / maxPositive);
        }

        if (value < 0d && maxNegative > 0d)
        {
            return Blend(neutral, negative, Math.Abs(value) / maxNegative);
        }

        return neutral;
    }

    private double GetMetricValue(TradeTimeOfDayPointViewModel point) =>
        Metric switch
        {
            TradeTimeOfDayMetric.AverageProfitPerTrade =>
                point.AverageProfitPerTrade,
            TradeTimeOfDayMetric.TradeCount => point.TradeCount,
            _ => point.NetProfit
        };

    private static Color Blend(Color from, Color to, double intensity)
    {
        var effective = 0.18 + 0.82 * Math.Clamp(intensity, 0d, 1d);
        return Color.FromArgb(
            255,
            (byte)(from.R + (to.R - from.R) * effective),
            (byte)(from.G + (to.G - from.G) * effective),
            (byte)(from.B + (to.B - from.B) * effective));
    }

    private static readonly Color NeutralColor = Color.Parse("#101215");
    private static readonly Color PositiveColor = Color.Parse("#35DB6C");
    private static readonly Color NegativeColor = Color.Parse("#FA494C");
    private static readonly IPen CachedCellStroke = new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse("#1A1D21")), 1);
    private static readonly IBrush CachedLabelBrush = new ImmutableSolidColorBrush(Color.Parse("#E9EDF1"));
    private static readonly Typeface CachedLabelTypeface = new(FontFamily.Default);
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<uint, IBrush> CellBrushCache = new();
    private static string? _cachedLabelCulture;
    private static FormattedText[]? _cachedHourLabels;
    private static FormattedText[]? _cachedDayLabels;

    private static IBrush GetCachedBrush(Color color)
    {
        var key = ((uint)color.A << 24) | ((uint)color.R << 16) | ((uint)color.G << 8) | color.B;
        if (CellBrushCache.TryGetValue(key, out var existing))
        {
            return existing;
        }

        if (CellBrushCache.Count > 512)
        {
            CellBrushCache.Clear();
        }

        return CellBrushCache.GetOrAdd(key, _ => new ImmutableSolidColorBrush(color));
    }

    private static void DrawLabels(
        DrawingContext context,
        HeatmapLayout layout)
    {
        var culture = CultureInfo.CurrentCulture;
        if (!string.Equals(_cachedLabelCulture, culture.Name, StringComparison.Ordinal)
            || _cachedHourLabels is null
            || _cachedDayLabels is null)
        {
            _cachedLabelCulture = culture.Name;
            _cachedHourLabels = new FormattedText[Hours];
            for (var h = 0; h < Hours; h++)
            {
                _cachedHourLabels[h] = new FormattedText(
                    h.ToString("00", culture),
                    culture,
                    FlowDirection.LeftToRight,
                    CachedLabelTypeface,
                    LabelTextSize,
                    CachedLabelBrush);
            }

            _cachedDayLabels = new FormattedText[Days];
            for (var d = 0; d < Days; d++)
            {
                _cachedDayLabels[d] = new FormattedText(
                    culture.DateTimeFormat.GetAbbreviatedDayName(GetOrderedDay(d)),
                    culture,
                    FlowDirection.LeftToRight,
                    CachedLabelTypeface,
                    LabelTextSize,
                    CachedLabelBrush);
            }
        }

        var hourY = layout.Top + layout.TotalHeight + LabelTextSize + 8;
        for (var hour = 0; hour < Hours; hour++)
        {
            var cell = layout.GetCellBounds(0, hour);
            var label = _cachedHourLabels[hour];
            context.DrawText(
                label,
                new Point(
                    cell.Center.X - label.Width / 2,
                    hourY - label.Baseline));
        }

        for (var dayIndex = 0; dayIndex < Days; dayIndex++)
        {
            var cell = layout.GetCellBounds(dayIndex, 0);
            var label = _cachedDayLabels[dayIndex];
            context.DrawText(
                label,
                new Point(
                    layout.Left - 8 - label.Width,
                    cell.Center.Y - label.Height / 2));
        }
    }

    internal readonly record struct HeatmapLayout(
        double Left,
        double Top,
        double CellWidth,
        double CellHeight,
        double Gap)
    {
        internal static HeatmapLayout Invalid { get; } =
            new(double.NaN, double.NaN, double.NaN, double.NaN, double.NaN);

        internal bool IsValid => !double.IsNaN(CellWidth)
                                 && CellWidth > 0
                                 && !double.IsNaN(CellHeight)
                                 && CellHeight > 0;
        internal double TotalHeight => Days * CellHeight + (Days - 1) * Gap;

        internal Rect GetCellBounds(int dayIndex, int hour) => new(
            Left + hour * (CellWidth + Gap),
            Top + dayIndex * (CellHeight + Gap),
            CellWidth,
            CellHeight);
    }
}
