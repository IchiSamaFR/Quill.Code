namespace Quill.Code.CSharp.Linq.Execution;

/// <summary>
/// Objects on the path to the current cell only: the same object in two branches is not a cycle.
/// </summary>
internal sealed class CircularReferenceDetector
{
    private readonly HashSet<object> _ancestors = new(ReferenceEqualityComparer.Instance);

    public bool IsAncestor(object value) => _ancestors.Contains(value);

    public void Enter(object value) => _ancestors.Add(value);

    public void Leave(object value) => _ancestors.Remove(value);
}
