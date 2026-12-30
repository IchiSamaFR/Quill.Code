using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Quill.Code.Execution;

namespace Quill.Code.Demo.Results;

/// <summary>Grid of a result set. The cells are text, read by position; those of a DumpTree() unfold their sub-table.</summary>
internal static class ResultGrid
{
    public static DataGrid Create(QueryResultSet resultSet)
    {
        var grid = new DataGrid
        {
            AutoGenerateColumns = false,
            IsReadOnly = true,
            HeadersVisibility = DataGridHeadersVisibility.Column,
            ItemsSource = resultSet.Rows,
        };

        // An unfolded row may be taller than the grid: scrolling row by row would skip its end.
        VirtualizingPanel.SetScrollUnit(grid, ScrollUnit.Pixel);

        for (var i = 0; i < resultSet.Columns.Count; i++)
        {
            var column = CreateColumn(resultSet, i);

            // A TextBlock: a plain-text header would take a "_" for an access key.
            column.Header = new TextBlock { Text = resultSet.Columns[i].Name };
            grid.Columns.Add(column);
        }

        return grid;
    }

    /// <summary>Grid of a sub-table, shown whole: the wheel scrolls the main grid.</summary>
    public static DataGrid CreateNested(QueryResultSet resultSet)
    {
        var grid = Create(resultSet.IsRecord ? Transpose(resultSet) : resultSet);
        grid.PreviewMouseWheel += (_, e) =>
        {
            if (VisualTreeHelper.GetParent(grid) is not UIElement parent)
                return;

            e.Handled = true;
            parent.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent });
        };
        return grid;
    }

    private static DataGridColumn CreateColumn(QueryResultSet resultSet, int index)
    {
        if (resultSet.Rows.All(r => r.Nested?[index] is null))
            return new DataGridTextColumn { Binding = new Binding(string.Create(CultureInfo.InvariantCulture, $"Cells[{index}]")) };

        var cell = new FrameworkElementFactory(typeof(ContentControl));
        cell.SetBinding(ContentControl.ContentProperty, new Binding { Converter = new NestedCellConverter(index) });
        return new DataGridTemplateColumn { CellTemplate = new DataTemplate { VisualTree = cell } };
    }

    /// <summary>A single object reads better with one member per line.</summary>
    private static QueryResultSet Transpose(QueryResultSet record)
    {
        var row = record.Rows[0];
        var members = record.Columns
            .Select((column, i) => new QueryResultRow(i + 1, [column.Name, row.Cells[i]]) { Nested = [null, row.Nested?[i]] })
            .ToArray();

        return new QueryResultSet(record.Index, [new QueryResultColumn("Member", "string"), new QueryResultColumn("Value", "string")], members, isTruncated: false);
    }
}
