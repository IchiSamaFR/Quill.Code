using Microsoft.EntityFrameworkCore;
using Quill.Code.CSharp.Linq.Constants;
using Quill.Code.Execution;
using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;

namespace Quill.Code.CSharp.Linq.Execution;

/// <summary>Values displayed by Dump() converted to result sets (grid): objects, scalars, dictionaries, EF queries.</summary>
[UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "In-memory compilation, no trimming: reflection on results is intended.")]
[UnconditionalSuppressMessage("Trimming", "IL2060", Justification = "In-memory compilation, no trimming: reflection on results is intended.")]
[UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "In-memory compilation, no trimming: reflection on results is intended.")]
[UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "In-memory compilation, no trimming: reflection on results is intended.")]
[UnconditionalSuppressMessage("AOT", "IL3050", Justification = "In-memory compilation, no AOT: reflection on results is intended.")]
internal static class LinqResultConverter
{
    private static readonly MethodInfo QueryableTake = typeof(Queryable).GetMethods()
        .Single(m => m.Name == nameof(Queryable.Take) && m.GetParameters()[1].ParameterType == typeof(int));

    /// <summary>
    /// Result set of a Dump(), DumpTree() or DumpJoin(), captured immediately: it shows the value at that moment, even if the
    /// script modifies it afterwards. An IQueryable query is limited on the server side; its SQL is returned separately.
    /// </summary>
    public static (QueryResultSet ResultSet, string? Sql) Capture(object? value, int index, string? title, int maxRows, CancellationToken cancellationToken, DumpFormat format = DumpFormat.Flat, int maxDepth = LinqExecutionConstants.DefaultExpandDepth)
    {
        var (limited, sql) = Limit(value, maxRows, cancellationToken);
        var resultSet = DumpTableBuilder.Build(limited, index, title, maxDepth, maxRows, cancellationToken);

        var shaped = format switch
        {
            DumpFormat.Flat => DumpTableFlattener.Flatten(resultSet, title),
            DumpFormat.Join => DumpTableJoiner.Join(resultSet, title, maxRows, cancellationToken),
            _ => resultSet,
        };

        return (shaped, sql);
    }

    /// <summary>JSON of a DumpJson(); same server-side limit and SQL as <see cref="Capture"/>.</summary>
    public static (string Json, string? Sql) CaptureJson(object? value, int maxRows, CancellationToken cancellationToken, int maxDepth = LinqExecutionConstants.DefaultExpandDepth)
    {
        var (limited, sql) = Limit(value, maxRows, cancellationToken);
        return (DumpJsonWriter.Write(limited, maxDepth, maxRows, cancellationToken), sql);
    }

    private static (object? Value, string? Sql) Limit(object? value, int maxRows, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (value is not IQueryable queryable)
            return (value, null);

        // Limit applied on the server side (TOP), one extra row to know whether it was reached.
        var limited = QueryableTake.MakeGenericMethod(queryable.ElementType).Invoke(null, [queryable, maxRows + 1]);
        return (limited, TryGetSql(queryable));
    }

    private static string? TryGetSql(IQueryable queryable)
    {
        try
        {
            return queryable.ToQueryString();
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
        {
            // Query evaluated on the client (LINQ to Objects): no SQL to show.
            return null;
        }
    }

    internal static IEnumerable<KeyValuePair<string, object?>>? AsPairs(object item) => item switch
    {
        IDictionary<string, object?> d => d,
        // By the keys: a Dictionary<string, int> enumerated as IEnumerable gives KeyValuePair, not DictionaryEntry.
        IDictionary d => d.Keys.Cast<object>().Select(k => new KeyValuePair<string, object?>(Convert.ToString(k, CultureInfo.InvariantCulture) ?? string.Empty, d[k])),
        _ => null,
    };

    /// <summary>Short C# name: int?, string, List&lt;Commande&gt;...</summary>
    internal static string FriendlyName(Type type)
    {
        if (Nullable.GetUnderlyingType(type) is { } underlying)
            return FriendlyName(underlying) + "?";

        if (type.IsGenericType)
        {
            // A type nested in a generic (Dictionary<,>.KeyCollection) has no backtick.
            var tick = type.Name.IndexOf('`', StringComparison.Ordinal);
            var name = tick >= 0 ? type.Name[..tick] : type.Name;
            return $"{name}<{string.Join(", ", type.GetGenericArguments().Select(FriendlyName))}>";
        }

        return type.Name switch
        {
            "Int32" => "int",
            "Int64" => "long",
            "Int16" => "short",
            "Byte" => "byte",
            "Boolean" => "bool",
            "String" => "string",
            "Decimal" => "decimal",
            "Double" => "double",
            "Single" => "float",
            "Object" => "object",
            "Byte[]" => "byte[]",
            _ => type.Name
        };
    }

    /// <summary>Same display conventions as the SQL execution.</summary>
    internal static string? Format(object? value) => value switch
    {
        null => null,
        string s => s,
        bool b => b ? "1" : "0",
        DateTime d => d.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture),
        DateTimeOffset d => d.ToString("yyyy-MM-dd HH:mm:ss.fffffff zzz", CultureInfo.InvariantCulture),
        DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        byte[] bytes => "0x" + Convert.ToHexString(bytes, 0, Math.Min(bytes.Length, LinqExecutionConstants.MaxBinaryBytes)) + (bytes.Length > LinqExecutionConstants.MaxBinaryBytes ? "…" : string.Empty),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        // Nested collection (Select(u => u.Roles)...): its size is given rather than the type name.
        IEnumerable e => $"({e.Cast<object?>().Count()} item(s))",
        _ => value.ToString(),
    };
}
