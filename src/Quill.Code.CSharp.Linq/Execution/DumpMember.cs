namespace Quill.Code.CSharp.Linq.Execution;

/// <summary>Member of a dumped object; <paramref name="Error"/> replaces the value when the getter failed.</summary>
/// <param name="IsNavigation">Navigation of a generated entity.</param>
internal sealed record DumpMember(string Name, object? Value, Type DeclaredType, string? Error = null, bool IsNavigation = false);
