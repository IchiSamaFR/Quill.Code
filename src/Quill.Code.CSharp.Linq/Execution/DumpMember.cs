namespace Quill.Code.CSharp.Linq.Execution;

/// <summary>Member of a dumped object; <paramref name="Error"/> replaces the value when the getter failed.</summary>
internal sealed record DumpMember(string Name, object? Value, Type DeclaredType, string? Error = null);
