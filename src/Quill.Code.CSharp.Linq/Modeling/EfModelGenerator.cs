using Microsoft.CodeAnalysis.CSharp;
using Quill.Code.CSharp.Linq.Constants;
using Quill.Code.CSharp.Linq.Execution;
using Quill.Data.Sql;
using System.Globalization;
using System.Text;
using static Quill.Code.CSharp.Linq.Constants.EfModelConstants;

namespace Quill.Code.CSharp.Linq.Modeling;

/// <summary>
/// Generates the C# code of an EF Core DbContext from a database structure: one class per
/// table or view, one DbSet per class, the mapping (tables, keys, column names, precisions) and, for each
/// foreign key, a navigation on both sides.
/// </summary>
internal static class EfModelGenerator
{
    /// <summary>Names the entity cannot take: they would hide the types used by the generated code.</summary>
    private static readonly HashSet<string> ReservedTypeNames = new(StringComparer.Ordinal)
    {
        "DbContext", "DbSet", "DbContextOptions", "ModelBuilder", "System", "Microsoft", "String", "DateTime",
        "DateOnly", "TimeSpan", "DateTimeOffset", "Guid", "Decimal", "Object", ExtensionsClassName
    };

    /// <param name="provider">Database engine: C# type of each column.</param>
    public static EfGeneratedModel Generate(SqlDatabaseSchema snapshot, ILinqDatabaseProvider provider)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(provider);

        var contextClass = ToIdentifier(snapshot.Name.TrimStart('@') + "Context");

        var entities = BuildEntities(snapshot, contextClass, provider);
        var relations = BuildRelations(entities);
        var source = WriteSource(contextClass, entities, relations);

        return new EfGeneratedModel(GeneratedNamespace, contextClass, source, entities.Select(e => e.ClassName).ToArray());
    }

    // ---------- Intermediate model ----------

    private sealed record EntityModel(SqlSchemaObject Source, string ClassName, IReadOnlyList<PropertyModel> Properties)
    {
        /// <summary>Empty without a primary key, or if one of its columns is not mapped.</summary>
        public IReadOnlyList<PropertyModel> Keys { get; } = BuildKeys(Source, Properties);

        public List<NavigationModel> Navigations { get; } = [];
    }

    private sealed record NavigationModel(string Name, string Type, string Initializer, string Description);

    private sealed record RelationModel(
        EntityModel Dependent,
        EntityModel Principal,
        IReadOnlyList<PropertyModel> ForeignKey,
        IReadOnlyList<PropertyModel> PrincipalKey,
        string Reference,
        string? Collection);

    private sealed record PropertyModel(SqlColumn Source, string Name, string ClrType);

    private static List<EntityModel> BuildEntities(SqlDatabaseSchema snapshot, string contextClass, ILinqDatabaseProvider provider)
    {
        var dataSources = snapshot.Objects
            .Where(o => o.Kind is SqlSchemaObjectKind.Table or SqlSchemaObjectKind.View)
            .OrderBy(o => o.Schema, StringComparer.OrdinalIgnoreCase)
            .ThenBy(o => o.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        // Same name in two schemas: the schema prefixes the name of both (Sales_Orders, dbo_Orders).
        var ambiguous = dataSources.GroupBy(o => ToIdentifier(o.Name), StringComparer.Ordinal)
                                   .Where(g => g.Count() > 1)
                                   .Select(g => g.Key)
                                   .ToHashSet(StringComparer.Ordinal);

        var usedNames = new HashSet<string>(StringComparer.Ordinal) { contextClass };
        List<EntityModel> entities = [];

        foreach (var source in dataSources)
        {
            var baseName = ToIdentifier(source.Name);
            if (ambiguous.Contains(baseName) || ReservedTypeNames.Contains(baseName.TrimStart('@')))
                baseName = ToIdentifier($"{source.Schema}_{source.Name}");

            var className = Unique(baseName, usedNames);
            var properties = BuildProperties(source, className, provider);
            if (properties.Count == 0)
            {
                usedNames.Remove(className.TrimStart('@'));
                continue;
            }

            entities.Add(new EntityModel(source, className, properties));
        }

        return entities;
    }

    private static List<PropertyModel> BuildProperties(SqlSchemaObject source, string className, ILinqDatabaseProvider provider)
    {
        // The class name is reserved: a property with the same name is forbidden in C# (CS0542).
        var usedNames = new HashSet<string>(StringComparer.Ordinal) { className };
        List<PropertyModel> properties = [];

        foreach (var column in source.Columns)
        {
            // Type not mappable by the engine: the column is ignored.
            if (provider.GetClrType(column) is not { } clrType)
                continue;

            properties.Add(new PropertyModel(column, Unique(ToIdentifier(column.Name), usedNames), column.IsNullable ? clrType + "?" : clrType));
        }

        return properties;
    }

    private static IReadOnlyList<PropertyModel> BuildKeys(SqlSchemaObject source, IReadOnlyList<PropertyModel> properties)
    {
        var keys = properties.Where(p => p.Source.IsPrimaryKey).OrderBy(p => p.Source.PrimaryKeyOrdinal).ToArray();

        // An ignored key column (non-mappable type) would make the key wrong: it is treated as missing.
        return keys.Length == source.Columns.Count(c => c.IsPrimaryKey) ? keys : [];
    }

    // ---------- Relations ----------

    /// <summary>
    /// One relation per usable foreign key, adding the reference navigation to the dependent entity and the
    /// collection to the principal one. A key EF would reject is ignored, so the model still compiles and loads.
    /// </summary>
    private static List<RelationModel> BuildRelations(List<EntityModel> entities)
    {
        var usedNames = entities.ToDictionary(
            e => e,
            e => e.Properties.Select(p => p.Name.TrimStart('@')).Append(e.ClassName.TrimStart('@')).ToHashSet(StringComparer.Ordinal));
        var mapped = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var identifying = new Dictionary<EntityModel, HashSet<EntityModel>>(ReferenceEqualityComparer.Instance);
        List<RelationModel> relations = [];

        foreach (var dependent in entities)
        {
            var foreignKeys = dependent.Source.ForeignKeys;

            foreach (var foreignKey in foreignKeys)
            {
                if (FindEntity(entities, foreignKey.ReferencedSchema, foreignKey.ReferencedTable) is not { Keys.Count: > 0 } principal
                    || !TryMapKey(dependent, principal, foreignKey, out var columns, out var targets)
                    || !mapped.Add($"{dependent.ClassName}({string.Join(',', columns.Select(c => c.Name))}){principal.ClassName}"))
                {
                    continue;
                }

                // Primary keys referencing each other: EF rejects the cycle, the key closing it is ignored.
                if (!ReferenceEquals(dependent, principal) && dependent.Keys.Count == columns.Length && columns.All(dependent.Keys.Contains))
                {
                    if (Reaches(identifying, principal, dependent))
                        continue;

                    if (!identifying.TryGetValue(dependent, out var references))
                        identifying[dependent] = references = new(ReferenceEqualityComparer.Instance);
                    references.Add(principal);
                }

                var reference = Unique(ReferenceName(columns, principal), usedNames[dependent]);

                // Several keys to the same table, or a table referencing itself: the reference tells the collections apart.
                var isAmbiguous = ReferenceEquals(dependent, principal)
                    || foreignKeys.Count(k => string.Equals(k.ReferencedSchema, foreignKey.ReferencedSchema, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(k.ReferencedTable, foreignKey.ReferencedTable, StringComparison.OrdinalIgnoreCase)) > 1;
                var plural = Plural(dependent.ClassName.TrimStart('@'));
                // EF rejects a navigation to an entity without a key: only the reference is generated.
                var collection = dependent.Keys.Count == 0
                    ? null
                    : Unique(isAmbiguous ? $"{plural}_{reference.TrimStart('@')}" : ToIdentifier(plural), usedNames[principal]);

                var isRequired = columns.All(c => !c.Source.IsNullable);
                var description = $"Foreign key {dependent.Source.QualifiedName}({string.Join(", ", foreignKey.Columns)}) → {principal.Source.QualifiedName}({string.Join(", ", foreignKey.ReferencedColumns)})";
                var principalType = $"global::{GeneratedNamespace}.{principal.ClassName}";

                dependent.Navigations.Add(new NavigationModel(reference, isRequired ? principalType : principalType + "?", isRequired ? " = null!;" : string.Empty, description));
                if (collection is not null)
                    principal.Navigations.Add(new NavigationModel(collection, $"global::System.Collections.Generic.ICollection<global::{GeneratedNamespace}.{dependent.ClassName}>", " = null!;", description));
                relations.Add(new RelationModel(dependent, principal, columns, targets, reference, collection));
            }
        }

        return relations;
    }

    /// <summary>True if <paramref name="to"/> is found by following <paramref name="edges"/> from <paramref name="from"/>.</summary>
    private static bool Reaches(Dictionary<EntityModel, HashSet<EntityModel>> edges, EntityModel from, EntityModel to)
        // Never endless: an edge closing a cycle is not added.
        => ReferenceEquals(from, to) || (edges.TryGetValue(from, out var next) && next.Any(n => Reaches(edges, n, to)));

    /// <summary>
    /// Properties of both sides of <paramref name="foreignKey"/>, in the order of the primary key when it is the
    /// target. False if a column is not mapped, the types differ, or another target accepts NULL.
    /// </summary>
    private static bool TryMapKey(EntityModel dependent, EntityModel principal, SqlForeignKey foreignKey, out PropertyModel[] columns, out PropertyModel[] targets)
    {
        var pairs = foreignKey.Columns
            .Zip(foreignKey.ReferencedColumns, (column, target) => (Column: FindProperty(dependent, column), Target: FindProperty(principal, target)))
            .ToList();
        columns = targets = [];

        if (pairs.Count == 0 || pairs.Any(p => p.Column is null || p.Target is null || p.Column.ClrType.TrimEnd('?') != p.Target.ClrType.TrimEnd('?')))
            return false;

        var isPrimaryKey = pairs.Count == principal.Keys.Count && pairs.All(p => principal.Keys.Contains(p.Target!));
        if (isPrimaryKey)
            pairs = pairs.OrderBy(p => p.Target!.Source.PrimaryKeyOrdinal).ToList();
        else if (pairs.Any(p => p.Target!.Source.IsNullable))
            return false;

        // A key referencing itself relates nothing.
        if (ReferenceEquals(dependent, principal) && pairs.All(p => ReferenceEquals(p.Column, p.Target)))
            return false;

        columns = pairs.Select(p => p.Column!).ToArray();
        targets = pairs.Select(p => p.Target!).ToArray();
        return true;
    }

    /// <summary>Exact name first (two tables may only differ by case), else ignoring case (SQLite references).</summary>
    private static EntityModel? FindEntity(List<EntityModel> entities, string schema, string name)
    {
        EntityModel? Match(StringComparison comparison)
            => entities.FirstOrDefault(e => string.Equals(e.Source.Schema, schema, comparison) && string.Equals(e.Source.Name, name, comparison));

        return Match(StringComparison.Ordinal) ?? Match(StringComparison.OrdinalIgnoreCase);
    }

    private static PropertyModel? FindProperty(EntityModel entity, string column)
        => entity.Properties.FirstOrDefault(p => string.Equals(p.Source.Name, column, StringComparison.OrdinalIgnoreCase));

    /// <summary>ProfId, Prof_Id, IdProf or Id_Prof give Prof; otherwise (and for a composite key) the referenced class.</summary>
    private static string ReferenceName(IReadOnlyList<PropertyModel> columns, EntityModel principal)
    {
        if (columns.Count == 1)
        {
            var name = columns[0].Name.TrimStart('@');
            var trimmed = string.Empty;

            if (name.EndsWith("Id", StringComparison.Ordinal) || name.EndsWith("ID", StringComparison.Ordinal) || name.EndsWith("_id", StringComparison.OrdinalIgnoreCase))
                trimmed = name[..^2].TrimEnd('_');
            else if (name.Length > 3 && name.StartsWith("id_", StringComparison.OrdinalIgnoreCase))
                trimmed = name[3..];
            else if (name.Length > 2 && name.StartsWith("Id", StringComparison.Ordinal) && char.IsUpper(name[2]))
                trimmed = name[2..];

            if (trimmed.Length > 0)
                return ToIdentifier(trimmed);
        }

        return principal.ClassName;
    }

    private static string Plural(string name) => name.EndsWith('s') ? name : name + "s";

    // ---------- Source writing ----------

    private static string WriteSource(string contextClass, List<EntityModel> entities, List<RelationModel> relations)
    {
        var code = new StringBuilder();
        code.AppendLine("// <auto-generated> EF model generated from the database catalog. </auto-generated>");
        code.AppendLine("#nullable enable");
        code.AppendLine("using System;");
        code.AppendLine("using Microsoft.EntityFrameworkCore;");
        code.AppendLine();
        code.AppendLine(CultureInfo.InvariantCulture, $"namespace {GeneratedNamespace};");
        code.AppendLine();

        foreach (var entity in entities)
            WriteEntity(code, entity);

        code.AppendLine(CultureInfo.InvariantCulture, $"public sealed class {contextClass} : DbContext");
        code.AppendLine("{");
        code.AppendLine(CultureInfo.InvariantCulture, $"    public {contextClass}(DbContextOptions<{contextClass}> options = null) : base(options) {{ }}");
        code.AppendLine();

        foreach (var entity in entities)
            // base.: a table named Set, Model or Database would hide the inherited member.
            code.AppendLine(CultureInfo.InvariantCulture, $"    public DbSet<{entity.ClassName}> {entity.ClassName} => base.Set<{entity.ClassName}>();");

        code.AppendLine();
        code.AppendLine("    protected override void OnModelCreating(ModelBuilder modelBuilder)");
        code.AppendLine("    {");

        foreach (var entity in entities)
            WriteMapping(code, entity);

        // After every entity: both keys of a relation are then configured.
        foreach (var relation in relations)
            WriteRelation(code, relation);

        code.AppendLine("    }");
        code.AppendLine("}");
        code.AppendLine();
        WriteExtensions(code);

        return code.ToString();
    }

    /// <summary>
    /// LINQPad-style Dump(), DumpTree() and DumpJoin(): display a value in its own tab and return it as is. DumpJson() writes it
    /// in the messages and returns the JSON.
    /// </summary>
    private static void WriteExtensions(StringBuilder code)
    {
        // The sink receives the depth and the DumpFormat number; it returns the text of DumpJson.
        const string sink = "Func<object?, string?, int, int, string?>?";

        code.AppendLine(CultureInfo.InvariantCulture, $"public static class {ExtensionsClassName}");
        code.AppendLine("{");
        code.AppendLine("    private static readonly global::System.Threading.AsyncLocal<" + sink + "> __dumpSink = new();");
        code.AppendLine();
        code.AppendLine(CultureInfo.InvariantCulture, $"    private static {sink} {DumpSinkPropertyName} {{ get => __dumpSink.Value; set => __dumpSink.Value = value; }}");
        WriteDumpMethod(code, "Dump", DumpFormat.Flat);
        WriteDumpMethod(code, "DumpTree", DumpFormat.Tree);
        WriteDumpMethod(code, "DumpJoin", DumpFormat.Join);
        code.AppendLine();
        code.AppendLine(CultureInfo.InvariantCulture, $"    public static string DumpJson<T>(this T value, string? title = null, int maxDepth = {LinqExecutionConstants.DefaultExpandDepth})");
        code.AppendLine(CultureInfo.InvariantCulture, $"        => {DumpSinkPropertyName}?.Invoke(value, title, maxDepth, {(int)DumpFormat.Json}) ?? string.Empty;");
        code.AppendLine("}");
    }

    private static void WriteDumpMethod(StringBuilder code, string name, DumpFormat format)
    {
        code.AppendLine();
        code.AppendLine(CultureInfo.InvariantCulture, $"    public static T {name}<T>(this T value, string? title = null, int maxDepth = {LinqExecutionConstants.DefaultExpandDepth})");
        code.AppendLine("    {");
        code.AppendLine(CultureInfo.InvariantCulture, $"        {DumpSinkPropertyName}?.Invoke(value, title, maxDepth, {(int)format});");
        code.AppendLine("        return value;");
        code.AppendLine("    }");
    }

    private static void WriteEntity(StringBuilder code, EntityModel entity)
    {
        // [Description]: read by the LINQ editor tooltip (XML docs do not survive in-memory compilation).
        code.AppendLine(CultureInfo.InvariantCulture, $"[global::System.ComponentModel.Description({Literal(DescribeSource(entity.Source))})]");
        code.AppendLine(CultureInfo.InvariantCulture, $"public sealed class {entity.ClassName}");
        code.AppendLine("{");

        foreach (var property in entity.Properties)
        {
            code.AppendLine(CultureInfo.InvariantCulture, $"    [global::System.ComponentModel.Description({Literal(DescribeColumn(entity.Source, property.Source))})]");
            // A non-null string starts at null!: EF fills it in on read.
            var initializer = property.ClrType is "string" or "byte[]" ? " = null!;" : string.Empty;
            code.AppendLine(CultureInfo.InvariantCulture, $"    public {property.ClrType} {property.Name} {{ get; set; }}{initializer}");
        }

        foreach (var navigation in entity.Navigations)
        {
            code.AppendLine(CultureInfo.InvariantCulture, $"    [global::System.ComponentModel.Description({Literal(navigation.Description)})]");
            // Not browsable: the result grid only shows columns.
            code.AppendLine("    [global::System.ComponentModel.Browsable(false)]");
            code.AppendLine(CultureInfo.InvariantCulture, $"    public {navigation.Type} {navigation.Name} {{ get; set; }}{navigation.Initializer}");
        }

        code.AppendLine("}");
        code.AppendLine();
    }

    private static void WriteMapping(StringBuilder code, EntityModel entity)
    {
        var source = entity.Source;

        code.AppendLine(CultureInfo.InvariantCulture, $"        modelBuilder.Entity<{entity.ClassName}>(e =>");
        code.AppendLine("        {");

        code.AppendLine(source.Kind == SqlSchemaObjectKind.View
            ? $"            e.ToView({Literal(source.Name)}, {Literal(source.Schema)});"
            : $"            e.ToTable({Literal(source.Name)}, {Literal(source.Schema)});");

        var keys = entity.Keys;

        code.AppendLine(keys.Count switch
        {
            // View or table without a key: read-only, no tracking.
            0 => "            e.HasNoKey();",
            1 => $"            e.HasKey(x => x.{keys[0].Name});",
            _ => $"            e.HasKey(x => new {{ {string.Join(", ", keys.Select(k => "x." + k.Name))} }});"
        });

        foreach (var property in entity.Properties)
        {
            var column = property.Source;
            var configuration = new StringBuilder();

            if (property.Name.TrimStart('@') != column.Name)
                configuration.Append(CultureInfo.InvariantCulture, $".HasColumnName({Literal(column.Name)})");

            // Without an explicit precision, EF truncates decimals to (18,2) and warns on every query.
            if (property.ClrType.StartsWith("decimal", StringComparison.Ordinal) && column.Precision > 0)
                configuration.Append(CultureInfo.InvariantCulture, $".HasPrecision({column.Precision}, {column.Scale})");

            if (configuration.Length > 0)
                code.AppendLine(CultureInfo.InvariantCulture, $"            e.Property(x => x.{property.Name}){configuration};");
        }

        code.AppendLine("        });");
        code.AppendLine();
    }

    private static void WriteRelation(StringBuilder code, RelationModel relation)
    {
        code.Append(CultureInfo.InvariantCulture, $"        modelBuilder.Entity<{relation.Dependent.ClassName}>().HasOne(x => x.{relation.Reference}).WithMany({(relation.Collection is null ? string.Empty : $"x => x.{relation.Collection}")})");
        code.Append(CultureInfo.InvariantCulture, $".HasForeignKey(x => {Selector(relation.ForeignKey)})");

        // A target other than the primary key becomes an alternate key.
        if (!relation.PrincipalKey.SequenceEqual(relation.Principal.Keys))
            code.Append(CultureInfo.InvariantCulture, $".HasPrincipalKey(x => {Selector(relation.PrincipalKey)})");

        code.AppendLine(";");
    }

    private static string Selector(IReadOnlyList<PropertyModel> properties)
        => properties.Count == 1 ? $"x.{properties[0].Name}" : $"new {{ {string.Join(", ", properties.Select(p => "x." + p.Name))} }}";

    // ---------- Identifiers ----------

    /// <summary>Valid C# identifier: forbidden characters -> _, leading digit prefixed, keyword escaped with @.</summary>
    public static string ToIdentifier(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        var builder = new StringBuilder(name.Length + 1);
        foreach (var c in name)
            builder.Append(SyntaxFacts.IsIdentifierPartCharacter(c) ? c : '_');

        if (builder.Length == 0 || !SyntaxFacts.IsIdentifierStartCharacter(builder[0]))
            builder.Insert(0, '_');

        var identifier = builder.ToString();
        return SyntaxFacts.GetKeywordKind(identifier) != SyntaxKind.None ? "@" + identifier : identifier;
    }

    private static string Unique(string name, HashSet<string> usedNames)
    {
        var candidate = name;
        for (var index = 2; !usedNames.Add(candidate.TrimStart('@')); index++)
            candidate = $"{name.TrimStart('@')}{index}";

        return candidate;
    }

    /// <summary>E.g. "Table dbo.Student".</summary>
    private static string DescribeSource(SqlSchemaObject source)
        => $"{(source.Kind == SqlSchemaObjectKind.View ? "View" : "Table")} {source.Schema}.{source.Name}";

    /// <summary>E.g. "Column dbo.Student.Name · nvarchar(50) · not null · primary key".</summary>
    private static string DescribeColumn(SqlSchemaObject source, SqlColumn column)
    {
        var description = $"Column {source.Schema}.{source.Name}.{column.Name} · {column.DataType} · {(column.IsNullable ? "null" : "not null")}";
        return column.IsPrimaryKey ? description + " · primary key" : description;
    }

    /// <summary>C# literal escaped by Roslyn (quotes, backslash, line breaks, control characters).</summary>
    private static string Literal(string value) => SymbolDisplay.FormatLiteral(value, quote: true);
}
