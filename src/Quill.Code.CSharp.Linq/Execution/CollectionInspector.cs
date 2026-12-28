using System.Collections;

namespace Quill.Code.CSharp.Linq.Execution;

/// <summary>Items of any collection (List, HashSet, iterator...), enumerated once and only up to a limit.</summary>
internal static class CollectionInspector
{
    public static (List<object?> Items, bool IsTruncated) Read(IEnumerable source, int limit, CancellationToken cancellationToken)
    {
        List<object?> items = [];

        foreach (var item in source)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (items.Count >= limit)
                return (items, true);

            items.Add(item);
        }

        return (items, false);
    }
}
