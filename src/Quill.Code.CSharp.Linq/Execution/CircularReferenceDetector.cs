using System.Collections;

namespace Quill.Code.CSharp.Linq.Execution;

/// <summary>
/// Objects on the path to the current cell only: the same object in two branches is not a cycle.
/// </summary>
internal sealed class CircularReferenceDetector
{
    private readonly HashSet<object> _ancestors = new(ReferenceEqualityComparer.Instance);

    public bool IsAncestor(object value) => _ancestors.Contains(value);

    /// <summary>
    /// Navigation going back to an object being shown: EF sets the inverse one by itself (Classe.Prof.Classes), nobody
    /// asked to load it.
    /// </summary>
    public bool LeadsBack(DumpMember member)
        => member is { IsNavigation: true, Value: { } value }
           && (IsAncestor(value) || (value is IEnumerable items && items.Cast<object?>().Any(i => i is not null && IsAncestor(i))));

    public void Enter(object value) => _ancestors.Add(value);

    public void Leave(object value) => _ancestors.Remove(value);
}
