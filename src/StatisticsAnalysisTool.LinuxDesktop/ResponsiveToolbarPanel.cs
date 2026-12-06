using Avalonia;
using Avalonia.Controls;

namespace StatisticsAnalysisTool.LinuxDesktop;

public sealed class ResponsiveToolbarPanel : Panel
{
    public static readonly StyledProperty<double> HorizontalSpacingProperty =
        AvaloniaProperty.Register<ResponsiveToolbarPanel, double>(
            nameof(HorizontalSpacing),
            defaultValue: 8d);

    public static readonly StyledProperty<double> VerticalSpacingProperty =
        AvaloniaProperty.Register<ResponsiveToolbarPanel, double>(
            nameof(VerticalSpacing),
            defaultValue: 8d);

    public static readonly StyledProperty<bool> RightAlignLastChildProperty =
        AvaloniaProperty.Register<ResponsiveToolbarPanel, bool>(
            nameof(RightAlignLastChild),
            defaultValue: true);

    static ResponsiveToolbarPanel()
    {
        AffectsMeasure<ResponsiveToolbarPanel>(
            HorizontalSpacingProperty,
            VerticalSpacingProperty,
            RightAlignLastChildProperty);
        AffectsArrange<ResponsiveToolbarPanel>(
            HorizontalSpacingProperty,
            VerticalSpacingProperty,
            RightAlignLastChildProperty);
    }

    public double HorizontalSpacing
    {
        get => GetValue(HorizontalSpacingProperty);
        set => SetValue(HorizontalSpacingProperty, value);
    }

    public double VerticalSpacing
    {
        get => GetValue(VerticalSpacingProperty);
        set => SetValue(VerticalSpacingProperty, value);
    }

    public bool RightAlignLastChild
    {
        get => GetValue(RightAlignLastChildProperty);
        set => SetValue(RightAlignLastChildProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var hSpacing = Math.Max(0d, HorizontalSpacing);
        var vSpacing = Math.Max(0d, VerticalSpacing);
        var maxWidth = double.IsInfinity(availableSize.Width)
            ? double.PositiveInfinity
            : Math.Max(0d, availableSize.Width);
        var childConstraint = new Size(maxWidth, availableSize.Height);

        var totalWidth = 0d;
        var totalHeight = 0d;
        var rowWidth = 0d;
        var rowHeight = 0d;
        var rowCount = 0;

        foreach (var child in Children)
        {
            if (!child.IsVisible)
            {
                continue;
            }

            child.Measure(childConstraint);
            var desired = child.DesiredSize;

            if (rowWidth > 0d && rowWidth + hSpacing + desired.Width > maxWidth)
            {
                totalWidth = Math.Max(totalWidth, rowWidth);
                totalHeight += rowHeight;
                if (rowCount > 0)
                {
                    totalHeight += vSpacing;
                }

                rowCount++;
                rowWidth = desired.Width;
                rowHeight = desired.Height;
            }
            else
            {
                if (rowWidth > 0d)
                {
                    rowWidth += hSpacing;
                }

                rowWidth += desired.Width;
                rowHeight = Math.Max(rowHeight, desired.Height);
            }
        }

        if (rowWidth > 0d || rowHeight > 0d)
        {
            totalWidth = Math.Max(totalWidth, rowWidth);
            totalHeight += rowHeight;
            if (rowCount > 0)
            {
                totalHeight += vSpacing;
            }
        }

        return new Size(
            double.IsInfinity(availableSize.Width)
                ? totalWidth
                : Math.Min(totalWidth, availableSize.Width),
            totalHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var hSpacing = Math.Max(0d, HorizontalSpacing);
        var vSpacing = Math.Max(0d, VerticalSpacing);
        var maxWidth = Math.Max(0d, finalSize.Width);

        var visibleChildren = new List<Control>(Children.Count);
        foreach (var child in Children)
        {
            if (child.IsVisible)
            {
                visibleChildren.Add(child);
            }
        }

        if (visibleChildren.Count == 0)
        {
            return finalSize;
        }

        var rows = new List<(int StartIndex, int Count, double Width, double Height)>();
        var startIndex = 0;
        var rowWidth = 0d;
        var rowHeight = 0d;

        for (var i = 0; i < visibleChildren.Count; i++)
        {
            var desired = visibleChildren[i].DesiredSize;
            if (i > startIndex && rowWidth + hSpacing + desired.Width > maxWidth)
            {
                rows.Add((startIndex, i - startIndex, rowWidth, rowHeight));
                startIndex = i;
                rowWidth = desired.Width;
                rowHeight = desired.Height;
            }
            else
            {
                if (i > startIndex)
                {
                    rowWidth += hSpacing;
                }

                rowWidth += desired.Width;
                rowHeight = Math.Max(rowHeight, desired.Height);
            }
        }

        rows.Add((startIndex, visibleChildren.Count - startIndex, rowWidth, rowHeight));

        var y = 0d;
        for (var r = 0; r < rows.Count; r++)
        {
            var row = rows[r];
            var isLastRow = r == rows.Count - 1;
            var rightAlignTail = RightAlignLastChild
                && isLastRow
                && row.Count >= 2
                && row.Width < maxWidth;

            var x = 0d;
            for (var offset = 0; offset < row.Count; offset++)
            {
                var child = visibleChildren[row.StartIndex + offset];
                var desired = child.DesiredSize;
                var isLastInRow = offset == row.Count - 1;

                var childX = rightAlignTail && isLastInRow
                    ? Math.Max(x, maxWidth - desired.Width)
                    : x;
                var childWidth = Math.Min(desired.Width, Math.Max(0d, maxWidth - childX));
                var childY = y + Math.Max(0d, row.Height - desired.Height);

                child.Arrange(new Rect(childX, childY, childWidth, desired.Height));
                x = childX + childWidth + hSpacing;
            }

            y += row.Height + vSpacing;
        }

        return finalSize;
    }
}
