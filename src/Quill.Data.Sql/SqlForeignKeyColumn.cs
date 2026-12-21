namespace Quill.Data.Sql;

/// <summary>One column of a foreign key, as read from a catalog (one row per column).</summary>
/// <param name="Constraint">Name of the constraint.</param>
/// <param name="Column">Column of the table.</param>
/// <param name="ReferencedSchema">Schema of the referenced table.</param>
/// <param name="ReferencedTable">Name of the referenced table.</param>
/// <param name="ReferencedColumn">Referenced column.</param>
public sealed record SqlForeignKeyColumn(
    string Constraint,
    string Column,
    string ReferencedSchema,
    string ReferencedTable,
    string ReferencedColumn);
