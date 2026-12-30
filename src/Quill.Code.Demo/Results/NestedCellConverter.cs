using System.Globalization;
using System.Windows.Controls;
using System.Windows.Data;
using Quill.Code.Execution;

namespace Quill.Code.Demo.Results;

/// <summary>Row → content of one of its cells: its text, or an expander whose sub-table is created when first unfolded.</summary>
internal sealed class NestedCellConverter(int index) : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not QueryResultRow row)
            return null;

        var text = new TextBlock { Text = row.Cells[index] };
        if (row.Nested?[index] is not { } table)
            return text;

        var expander = new Expander { Header = text };
        expander.Expanded += (_, _) => expander.Content ??= ResultGrid.CreateNested(table);
        return expander;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
