using Quill.Code.Execution;
using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using static Quill.Code.CSharp.Linq.Constants.LinqExecutionConstants;

namespace Quill.Code.CSharp.Linq.Execution;

/// <summary>
/// Result set of a Dump() or DumpTree(): one row per item and one column per member; collections and objects become
/// sub-tables of their cell, within the depth and row limits.
/// </summary>
[UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "In-memory compilation, no trimming: reflection on results is intended.")]
[UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "In-memory compilation, no trimming: reflection on results is intended.")]
internal sealed class DumpTableBuilder
{
    private readonly int _maxDepth;
    private readonly int _maxRows;
    private readonly CancellationToken _cancellationToken;
    private readonly CircularReferenceDetector _references = new();

    // Shared by all the sub-tables, so that nested collections cannot multiply the row limit.
    private int _nestedRowsLeft;

    private DumpTableBuilder(int maxDepth, int maxRows, CancellationToken cancellationToken)
    {
        _maxDepth = Math.Clamp(maxDepth, 1, MaxExpandDepth);
        _maxRows = _nestedRowsLeft = maxRows;
        _cancellationToken = cancellationToken;
    }

    public static QueryResultSet Build(object? value, int index, string? title, int maxDepth, int maxRows, CancellationToken cancellationToken)
    {
        var builder = new DumpTableBuilder(maxDepth, maxRows, cancellationToken);

        // Errors of the root are those of the query itself: they are not caught, as without expand.
        // A query at the root is the displayed one (already limited): it is read, unlike a nested one.
        if (value is IEnumerable source && (value is IQueryable || !TypeInspector.IsLeaf(value)))
        {
            var (items, isTruncated) = CollectionInspector.Read(source, maxRows, cancellationToken);
            builder._references.Enter(value);
            return builder.Table(items, ElementType(value.GetType()), depth: 1, index, title, isTruncated, isRecord: false);
        }

        return builder.Table([value], value?.GetType(), depth: 1, index, title, isTruncated: false, isRecord: false);
    }

    private QueryResultSet Table(IReadOnlyList<object?> items, Type? elementType, int depth, int index, string? title, bool isTruncated, bool isRecord)
    {
        List<string> names = [];
        Dictionary<string, int> indexes = new(StringComparer.Ordinal);
        Dictionary<string, Type> types = new(StringComparer.Ordinal);
        var records = new List<IReadOnlyList<DumpMember>>(items.Count);

        foreach (var item in items)
        {
            _cancellationToken.ThrowIfCancellationRequested();

            var members = Members(item);
            records.Add(members);

            foreach (var member in members)
            {
                if (types.TryAdd(member.Name, member.DeclaredType))
                    names.Add(member.Name);
            }
        }

        // An empty collection keeps its headers, as far as its element type tells them.
        if (items.Count == 0 && elementType is not null)
        {
            if (TypeInspector.IsSimpleType(elementType))
            {
                names.Add(ScalarColumn);
                types[ScalarColumn] = elementType;
            }
            else
            {
                foreach (var property in elementType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                {
                    if (!ObjectInspector.IsNavigation(property) && types.TryAdd(property.Name, property.PropertyType))
                        names.Add(property.Name);
                }
            }
        }

        for (var i = 0; i < names.Count; i++)
            indexes.Add(names[i], i);

        var rows = new List<QueryResultRow>(items.Count);
        for (var i = 0; i < items.Count; i++)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            rows.Add(Row(i + 1, items[i], records[i], indexes, depth));
        }

        // Simple items keep their declared type, even when the first one is null.
        if (elementType is not null && TypeInspector.IsSimpleType(elementType) && types.ContainsKey(ScalarColumn))
            types[ScalarColumn] = elementType;

        var columns = names.Select(n => new QueryResultColumn(n, TypeLabel(types[n]))).ToArray();
        return new QueryResultSet(index, columns, rows, isTruncated, title) { IsRecord = isRecord };
    }

    /// <summary>Members of an item; a simple value (or a collection) is a single "Value" member.</summary>
    private List<DumpMember> Members(object? item)
    {
        if (item is not null && !TypeInspector.IsLeaf(item) && (item is not IEnumerable || IsRecordLike(item)))
        {
            var members = ObjectInspector.Read(item, _maxRows).Where(m => !_references.LeadsBack(m)).ToList();
            if (members.Count > 0)
                return members;
        }

        return [new DumpMember(ScalarColumn, item, item?.GetType() ?? typeof(object))];
    }

    private QueryResultRow Row(int number, object? item, IReadOnlyList<DumpMember> members, Dictionary<string, int> indexes, int depth)
    {
        var cells = new string?[indexes.Count];
        QueryResultSet?[]? nested = null;

        // A "Value" row holds the item itself, which must not be seen as its own ancestor.
        var isObject = item is not null && !(members.Count == 1 && ReferenceEquals(members[0].Value, item));
        if (isObject)
            _references.Enter(item!);

        foreach (var member in members)
        {
            var column = indexes[member.Name];
            var (text, table) = member.Error is null ? Cell(member.Value, depth) : (member.Error, null);
            cells[column] = text;

            if (table is not null)
                (nested ??= new QueryResultSet?[indexes.Count])[column] = table;
        }

        if (isObject)
            _references.Leave(item!);

        return new QueryResultRow(number, cells) { Nested = nested };
    }

    private (string? Text, QueryResultSet? Table) Cell(object? value, int depth)
    {
        try
        {
            if (value is null)
                return (null, null);

            if (TypeInspector.IsLeaf(value))
                return (value is IQueryable ? QueryNotRun : LinqResultConverter.Format(value), null);

            if (_references.IsAncestor(value))
                return (CircularReference, null);

            var isCollection = value is IEnumerable && !IsRecordLike(value);

            // Not read: a collection below the limit is not enumerated.
            if (depth >= _maxDepth)
                return (value is ICollection counted ? CountLabel(counted.Count, isPartial: false) : MaxDepthReached, null);

            if (!isCollection)
            {
                return ObjectInspector.Read(value, _maxRows).Count == 0
                    ? (value.ToString(), null)
                    : (TypeLabel(value.GetType()), Table([value], null, depth + 1, 1, null, isTruncated: false, isRecord: true));
            }

            var (items, isTruncated) = CollectionInspector.Read((IEnumerable)value, _nestedRowsLeft, _cancellationToken);
            _nestedRowsLeft -= items.Count;

            if (items.Count == 0)
                return (isTruncated ? RowLimitReached : CountLabel(0, isPartial: false), null);

            _references.Enter(value);
            var table = Table(items, ElementType(value.GetType()), depth + 1, 1, null, isTruncated, isRecord: false);
            _references.Leave(value);

            return (CountLabel(items.Count, isTruncated), table);
        }
#pragma warning disable CA1031 // User objects: an enumeration or a ToString() may throw anything, the other cells are still shown.
        catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
        {
            return (ObjectInspector.ErrorLabel(ex), null);
        }
    }

    // Enumerable, yet shown by their members.
    private static bool IsRecordLike(object value)
        => LinqResultConverter.AsPairs(value) is not null || ObjectInspector.IsGrouping(value);

    private static Type? ElementType(Type type)
        => type.GetInterfaces().Append(type)
               .FirstOrDefault(t => t.IsGenericType && t.GetGenericTypeDefinition() == typeof(IEnumerable<>))
               ?.GetGenericArguments()[0];

    private static string CountLabel(int count, bool isPartial)
        => string.Create(CultureInfo.InvariantCulture, $"({count}{(isPartial ? "+" : string.Empty)} item(s))");

    private static string TypeLabel(Type type)
        => type.Name.Contains("AnonymousType", StringComparison.Ordinal) ? "anonymous" : LinqResultConverter.FriendlyName(type);
}
