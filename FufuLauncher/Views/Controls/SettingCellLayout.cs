using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace FufuLauncher.Views.Controls;

/// <summary>
/// A small family of controls is always measured together. Scrolling the page must
/// never invalidate individual cells or rebind a toggle to another setting.
/// </summary>
public sealed partial class SettingCellLayout : NonVirtualizingLayout
{
    // Two 14-dip frame insets plus the 12-dip gap between adjacent blocks.
    private const double ColumnGap = 28 + Helpers.PluginSettingLayout.Spacing;
    private const double RowGap = 20;

    public static readonly DependencyProperty ColumnsProperty = DependencyProperty.Register(
        nameof(Columns), typeof(int), typeof(SettingCellLayout),
        new PropertyMetadata(1, (sender, _) => ((SettingCellLayout)sender).InvalidateMeasure()));

    public int Columns
    {
        get => (int)GetValue(ColumnsProperty);
        set => SetValue(ColumnsProperty, value);
    }

    protected override Size MeasureOverride(NonVirtualizingLayoutContext context, Size availableSize) =>
        LayoutCells(context, availableSize.Width, false);

    protected override Size ArrangeOverride(NonVirtualizingLayoutContext context, Size finalSize)
    {
        LayoutCells(context, finalSize.Width, true);
        return finalSize;
    }

    private Size LayoutCells(NonVirtualizingLayoutContext context, double width, bool arrange)
    {
        var columns = Math.Max(Columns, 1);
        // The block supplies a finite width even inside a horizontal stack.
        if (!double.IsFinite(width)) width = columns * (200 + ColumnGap) - ColumnGap;
        var cellWidth = Math.Max(0, (width - (columns - 1) * ColumnGap) / columns);
        double top = 0, lineHeight = 0;
        int column = 0;
        foreach (var cell in context.Children)
        {
            if (column == columns)
            {
                top += lineHeight + RowGap;
                lineHeight = 0;
                column = 0;
            }
            if (arrange)
                cell.Arrange(new Rect(column * (cellWidth + ColumnGap), top, cellWidth, cell.DesiredSize.Height));
            else
                cell.Measure(new Size(cellWidth, double.PositiveInfinity));

            lineHeight = Math.Max(lineHeight, cell.DesiredSize.Height);
            column++;
        }
        return new Size(width, top + lineHeight);
    }
}
