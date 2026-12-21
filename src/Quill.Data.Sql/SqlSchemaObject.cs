namespace Quill.Data.Sql;

/// <summary>Table, view or procedure of a database, with its columns (none for a procedure, or if they are not loaded).</summary>
/// <param name="Schema">Owning schema (e.g. <c>dbo</c>).</param>
/// <param name="Name">Name of the object.</param>
/// <param name="Kind">Kind of the object.</param>
/// <param name="Columns">Columns, in table order.</param>
public sealed record SqlSchemaObject(string Schema, string Name, SqlSchemaObjectKind Kind, IReadOnlyList<SqlColumn> Columns)
{
    /// <summary>Comment (MS_Description on SQL Server); null if missing.</summary>
    public string? Comment { get; init; }

    /// <summary>Foreign keys of a table; filled by the complete read of the schema only.</summary>
    public IReadOnlyList<SqlForeignKey> ForeignKeys { get; init; } = [];

    /// <summary>
    /// Copy with the <see cref="ForeignKeys"/> grouped from catalog rows (in key order within a constraint),
    /// their columns marked <see cref="SqlColumn.IsForeignKey"/>.
    /// </summary>
    public SqlSchemaObject WithForeignKeys(IReadOnlyList<SqlForeignKeyColumn> keyColumns)
    {
        ArgumentNullException.ThrowIfNull(keyColumns);

        if (keyColumns.Count == 0)
            return this;

        var foreignKeys = keyColumns
            .GroupBy(c => c.Constraint, StringComparer.Ordinal)
            .Select(g => new SqlForeignKey(
                g.Key,
                g.Select(c => c.Column).ToArray(),
                g.First().ReferencedSchema,
                g.First().ReferencedTable,
                g.Select(c => c.ReferencedColumn).ToArray()))
            .ToArray();
        var names = keyColumns.Select(c => c.Column).ToHashSet(StringComparer.OrdinalIgnoreCase);

        return this with
        {
            ForeignKeys = foreignKeys,
            Columns = Columns.Select(c => names.Contains(c.Name) ? c with { IsForeignKey = true } : c).ToArray(),
        };
    }

    /// <summary>Schema-qualified name (e.g. <c>dbo.Users</c>).</summary>
    public string QualifiedName => $"{Schema}.{Name}";
}
