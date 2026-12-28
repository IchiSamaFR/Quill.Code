using Quill.Code.Execution;
using static Quill.Code.CSharp.Linq.Constants.LinqExecutionConstants;

namespace Quill.Code.CSharp.Linq.Execution;

/// <summary>
/// Joins the sub-tables of a dumped value as SQL would: one row per collection item, the parent columns repeated,
/// and one column per member (RaveOn.Id, Addresses.City...).
/// </summary>
internal sealed class DumpTableJoiner
{
    private readonly int _maxRows;
    private readonly CancellationToken _cancellationToken;
    private bool _isTruncated;

    private DumpTableJoiner(int maxRows, CancellationToken cancellationToken)
    {
        _maxRows = maxRows;
        _cancellationToken = cancellationToken;
    }

    public static QueryResultSet Join(QueryResultSet table, string? title, int maxRows, CancellationToken cancellationToken)
    {
        // Plain values: the table is already flat, and its columns are never cut.
        if (table.Rows.All(r => r.Nested is null))
            return table;

        var joiner = new DumpTableJoiner(maxRows, cancellationToken) { _isTruncated = table.IsTruncated };
        var root = new FlatColumn(string.Empty);
        var rows = joiner.Limit(table.Rows.SelectMany(row => joiner.Rows(root, table.Columns, row)));

        return DumpTableFlattener.ToTable(table, title, root, rows, joiner._isTruncated);
    }

    /// <summary>Rows given by one row of a table: the product of the items of its collections.</summary>
    private List<Dictionary<FlatColumn, string?>> Rows(FlatColumn parent, IReadOnlyList<QueryResultColumn> columns, QueryResultRow row)
    {
        List<Dictionary<FlatColumn, string?>> rows = [[]];

        for (var i = 0; i < columns.Count; i++)
        {
            var node = parent.Child(columns[i].Name);
            var cells = Cell(node, columns[i].TypeName, row.Cells[i], row.Nested?[i]);
            rows = Limit(rows.SelectMany(left => cells.Select(right => Merge(left, right))));
        }

        return rows;
    }

    private List<Dictionary<FlatColumn, string?>> Cell(FlatColumn node, string typeName, string? text, QueryResultSet? nested)
    {
        _cancellationToken.ThrowIfCancellationRequested();
        node.TypeName = typeName;

        // An empty collection keeps its parent row, as a LEFT JOIN would.
        if (nested is null)
        {
            node.HasValue |= text is not null && text != EmptyCollection;
            return [new() { [node] = text }];
        }

        _isTruncated |= nested.IsTruncated;

        // Simple items have no member name: the column of the collection holds them.
        var isScalar = nested.Columns is [{ Name: ScalarColumn }];

        return Limit(nested.Rows.SelectMany(row => isScalar
            ? Cell(node, nested.Columns[0].TypeName, row.Cells[0], row.Nested?[0])
            : Rows(node, nested.Columns, row)));
    }

    // Two collections side by side multiply their items: the row limit applies to each step.
    private List<Dictionary<FlatColumn, string?>> Limit(IEnumerable<Dictionary<FlatColumn, string?>> rows)
    {
        var list = rows.Take(_maxRows + 1).ToList();
        if (list.Count > _maxRows)
        {
            _isTruncated = true;
            list.RemoveAt(_maxRows);
        }

        return list;
    }

    private static Dictionary<FlatColumn, string?> Merge(Dictionary<FlatColumn, string?> left, Dictionary<FlatColumn, string?> right)
    {
        var merged = new Dictionary<FlatColumn, string?>(left);
        foreach (var (column, value) in right)
            merged[column] = value;

        return merged;
    }
}
