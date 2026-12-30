using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using static Quill.Code.CSharp.Linq.Constants.LinqExecutionConstants;

namespace Quill.Code.CSharp.Linq.Execution;

/// <summary>
/// Indented JSON of a DumpJson(), with the same protections as the tables: cycles, depth and row limits, failing
/// getters and nested queries are written as strings.
/// </summary>
[UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "No serializer: values are written one by one.")]
internal sealed class DumpJsonWriter
{
    private readonly Utf8JsonWriter _writer;
    private readonly int _maxDepth;
    private readonly int _maxRows;
    private readonly CancellationToken _cancellationToken;
    private readonly CircularReferenceDetector _references = new();

    // Shared by the nested collections; as in the tables, the root list has its own limit.
    private int _itemsLeft;

    private DumpJsonWriter(Utf8JsonWriter writer, int maxDepth, int maxRows, CancellationToken cancellationToken)
    {
        _writer = writer;
        _maxDepth = Math.Clamp(maxDepth, 1, MaxExpandDepth);
        _maxRows = _itemsLeft = maxRows;
        _cancellationToken = cancellationToken;
    }

    public static string Write(object? value, int maxDepth, int maxRows, CancellationToken cancellationToken)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            var json = new DumpJsonWriter(writer, maxDepth, maxRows, cancellationToken);

            // A query at the root is the dumped one: it is read, unlike a nested one. Its errors are those of the script.
            if (value is IQueryable query)
                value = ((IEnumerable)query).Cast<object?>().ToList();

            // The root list is not a level, as in the tables.
            var isList = value is IEnumerable && !TypeInspector.IsLeaf(value) && LinqResultConverter.AsPairs(value) is null && !ObjectInspector.IsGrouping(value);
            json.Value(value, isList ? 1 : 0, inArray: false, isRoot: true);
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <param name="depth">Object level holding the value.</param>
    private void Value(object? value, int depth, bool inArray, bool isRoot = false)
    {
        _cancellationToken.ThrowIfCancellationRequested();

        if (value is null)
        {
            _writer.WriteNullValue();
            return;
        }

        if (TypeInspector.IsLeaf(value))
        {
            Leaf(value);
            return;
        }

        if (_references.IsAncestor(value))
        {
            _writer.WriteStringValue(CircularReference);
            return;
        }

        IReadOnlyList<DumpMember>? members = null;
        List<object?>? items = null;
        var isTruncated = false;
        string? text = null;

        // Everything that may throw is read before writing: a container cannot be taken back.
        try
        {
            if (value is IEnumerable source && LinqResultConverter.AsPairs(value) is null && !ObjectInspector.IsGrouping(value))
            {
                // Items of an array stay on its level; an array directly in an array adds one, to bound the recursion.
                var level = inArray ? depth + 1 : Math.Max(depth, 1);
                if (depth >= _maxDepth || level > _maxDepth)
                {
                    text = MaxDepthReached;
                }
                else
                {
                    (items, isTruncated) = CollectionInspector.Read(source, isRoot ? _maxRows : _itemsLeft, _cancellationToken);
                    if (!isRoot)
                        _itemsLeft -= items.Count;
                    depth = level;
                }
            }
            else
            {
                // An item of an array shares its level; a member is one level below.
                depth = inArray ? depth : depth + 1;
                if (depth > _maxDepth)
                    text = MaxDepthReached;
                else if ((members = ObjectInspector.Read(value, _maxRows).Where(m => !_references.LeadsBack(m)).ToList()).Count == 0)
                    (text, members) = (value.ToString(), null);
            }
        }
#pragma warning disable CA1031 // User objects: an enumeration or a ToString() may throw anything, the rest is still written.
        catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
        {
            (text, members, items) = (ObjectInspector.ErrorLabel(ex), null, null);
        }

        if (items is not null)
        {
            _references.Enter(value);
            _writer.WriteStartArray();
            foreach (var item in items)
                Value(item, depth, inArray: true);
            if (isTruncated)
                _writer.WriteStringValue(RowLimitReached);
            _writer.WriteEndArray();
            _references.Leave(value);
        }
        else if (members is not null)
        {
            _references.Enter(value);
            _writer.WriteStartObject();
            foreach (var member in members)
            {
                _writer.WritePropertyName(member.Name);
                if (member.Error is null)
                    Value(member.Value, depth, inArray: false);
                else
                    _writer.WriteStringValue(member.Error);
            }

            _writer.WriteEndObject();
            _references.Leave(value);
        }
        else
        {
            _writer.WriteStringValue(text);
        }
    }

    private void Leaf(object value)
    {
        switch (value)
        {
            case bool b:
                _writer.WriteBooleanValue(b);
                break;
            case Enum e:
                _writer.WriteStringValue(e.ToString());
                break;
            case sbyte or byte or short or ushort or int or uint or long:
                _writer.WriteNumberValue(Convert.ToInt64(value, CultureInfo.InvariantCulture));
                break;
            case ulong u:
                _writer.WriteNumberValue(u);
                break;
            case decimal m:
                _writer.WriteNumberValue(m);
                break;
            case float f when float.IsFinite(f):
                _writer.WriteNumberValue(f);
                break;
            case double d when double.IsFinite(d):
                _writer.WriteNumberValue(d);
                break;
            case DateTime date:
                _writer.WriteStringValue(date);
                break;
            case DateTimeOffset date:
                _writer.WriteStringValue(date);
                break;
            case byte[] bytes:
                _writer.WriteBase64StringValue(bytes);
                break;
            case IQueryable:
                _writer.WriteStringValue(QueryNotRun);
                break;
            default:
                _writer.WriteStringValue(LinqResultConverter.Format(value));
                break;
        }
    }
}
