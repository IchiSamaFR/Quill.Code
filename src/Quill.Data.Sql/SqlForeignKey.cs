namespace Quill.Data.Sql;

/// <summary>Foreign key of a table.</summary>
/// <param name="Name">Name of the constraint.</param>
/// <param name="Columns">Columns of the table, in key order.</param>
/// <param name="ReferencedSchema">Schema of the referenced table.</param>
/// <param name="ReferencedTable">Name of the referenced table.</param>
/// <param name="ReferencedColumns">Referenced columns, in the order of <paramref name="Columns"/>.</param>
public sealed record SqlForeignKey(
    string Name,
    IReadOnlyList<string> Columns,
    string ReferencedSchema,
    string ReferencedTable,
    IReadOnlyList<string> ReferencedColumns);
