namespace Quill.Code.CSharp.Linq.Execution;

/// <summary>Node of the column tree of a flat Dump: a member or an item, with those under it in order of appearance.</summary>
internal sealed class FlatColumn(string name)
{
    private readonly Dictionary<string, FlatColumn> _byName = new(StringComparer.Ordinal);
    private readonly List<FlatColumn> _children = [];

    public string Name { get; } = name;

    public IReadOnlyList<FlatColumn> Children => _children;

    public string TypeName { get; set; } = string.Empty;

    /// <summary>True once a row has a value here: a column of its own is then needed, children or not.</summary>
    public bool HasValue { get; set; }

    public FlatColumn Child(string segment)
    {
        if (_byName.TryGetValue(segment, out var child))
            return child;

        // Items are written Addresses[0], members Addresses[0].Id.
        var path = Name.Length == 0 || segment.StartsWith('[') ? Name + segment : $"{Name}.{segment}";
        child = new FlatColumn(path);
        _byName.Add(segment, child);
        _children.Add(child);
        return child;
    }
}
