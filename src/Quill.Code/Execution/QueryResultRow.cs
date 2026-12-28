namespace Quill.Code.Execution;

/// <summary>
/// Row of a result set, already converted to displayable text.
/// A null cell represents a SQL NULL.
/// </summary>
/// <param name="Number">Row number (1-based).</param>
/// <param name="Cells">Values, in column order.</param>
public sealed record QueryResultRow(int Number, string?[] Cells)
{
    /// <summary>
    /// Sub-tables of the cells, in column order (expanded Dump only): a null entry is a plain cell, whose text is
    /// in <see cref="Cells"/>. Null when the row has none.
    /// </summary>
    public IReadOnlyList<QueryResultSet?>? Nested { get; init; }
}
