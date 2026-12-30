using Quill.Code.Execution;
using System.Globalization;
using static Quill.Code.CSharp.Linq.Constants.LinqExecutionConstants;

namespace Quill.Code.CSharp.Linq.Execution;

/// <summary>
/// Turns the sub-tables of a dumped value into columns (RaveOn.Id, Addresses[0].City...), one row per root item.
/// </summary>
internal static class DumpTableFlattener
{
    public static QueryResultSet Flatten(QueryResultSet table, string? title)
    {
        // Plain values: the table is already flat, and its columns are never cut.
        if (table.Rows.All(r => r.Nested is null))
            return table;

        var root = new FlatColumn(string.Empty);
        var values = table.Rows.Select(row =>
        {
            Dictionary<FlatColumn, string?> cells = [];
            AddRow(root, table.Columns, row, cells);
            return cells;
        }).ToList();

        return ToTable(table, title, root, values, table.IsTruncated);
    }

    /// <summary>Result set of the column tree under <paramref name="root"/>, one row per set of cells.</summary>
    internal static QueryResultSet ToTable(QueryResultSet source, string? title, FlatColumn root, IReadOnlyList<Dictionary<FlatColumn, string?>> values, bool isTruncated)
    {
        List<FlatColumn> columns = [];
        Collect(root, columns);

        var isCut = columns.Count > MaxFlatColumns;
        var kept = isCut ? columns.Take(MaxFlatColumns).ToList() : columns;
        var headers = kept.Select(c => new QueryResultColumn(c.Name, c.TypeName)).ToList();
        if (isCut)
            headers.Add(new QueryResultColumn(string.Create(CultureInfo.InvariantCulture, $"(+{columns.Count - MaxFlatColumns} columns)"), string.Empty));

        var rows = values.Select((cells, i) =>
        {
            var row = new string?[headers.Count];
            for (var c = 0; c < kept.Count; c++)
                row[c] = cells.GetValueOrDefault(kept[c]);

            return new QueryResultRow(i + 1, row);
        }).ToList();

        return new QueryResultSet(source.Index, headers, rows, isTruncated, title);
    }

    private static void AddRow(FlatColumn parent, IReadOnlyList<QueryResultColumn> columns, QueryResultRow row, Dictionary<FlatColumn, string?> cells)
    {
        for (var i = 0; i < columns.Count; i++)
        {
            var node = parent.Child(columns[i].Name);
            AddCell(node, columns[i].TypeName, row.Cells[i], row.Nested?[i], cells);
        }
    }

    private static void AddCell(FlatColumn node, string typeName, string? text, QueryResultSet? nested, Dictionary<FlatColumn, string?> cells)
    {
        node.TypeName = typeName;

        if (nested is null)
        {
            cells[node] = text;
            node.HasValue |= text is not null && text != EmptyCollection;
            return;
        }

        if (nested.IsRecord)
        {
            AddRow(node, nested.Columns, nested.Rows[0], cells);
            return;
        }

        // Simple items have no member name: Tags[0] rather than Tags[0].Value.
        var isScalar = nested.Columns is [{ Name: ScalarColumn }];

        for (var i = 0; i < nested.Rows.Count; i++)
        {
            var item = node.Child(string.Create(CultureInfo.InvariantCulture, $"[{i}]"));
            var row = nested.Rows[i];

            if (isScalar)
                AddCell(item, nested.Columns[0].TypeName, row.Cells[0], row.Nested?[0], cells);
            else
                AddRow(item, nested.Columns, row, cells);
        }

        if (nested.IsTruncated)
            AddCell(node.Child(MoreItems), typeName, RowLimitReached, null, cells);
    }

    // A null or empty member gets no column of its own when other rows unfold it.
    private static void Collect(FlatColumn node, List<FlatColumn> columns)
    {
        if (node.Name.Length > 0 && (node.HasValue || node.Children.Count == 0))
            columns.Add(node);

        foreach (var child in node.Children)
            Collect(child, columns);
    }
}
