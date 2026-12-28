using Microsoft.EntityFrameworkCore;
using System.Reflection;

namespace Quill.Code.CSharp.Linq.Execution;

/// <summary>Tells the values shown in a cell from those unfolded into a sub-table.</summary>
internal static class TypeInspector
{
    // Simple types that are neither primitive nor enum: add here to show a type in a single cell.
    private static readonly HashSet<Type> SimpleTypes =
    [
        typeof(string), typeof(decimal), typeof(byte[]), typeof(DateTime), typeof(DateTimeOffset),
        typeof(DateOnly), typeof(TimeOnly), typeof(TimeSpan), typeof(Guid),
    ];

    public static bool IsSimpleType(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        return type.IsPrimitive || type.IsEnum || SimpleTypes.Contains(type);
    }

    /// <summary>Values shown as is: simple types, and objects whose members are useless or unsafe to read.</summary>
    public static bool IsLeaf(object value)
        => IsSimpleType(value.GetType())
           || value is IFormattable or IQueryable or DbContext or MemberInfo or Assembly or Module or Delegate
               or Task or Stream or Uri or CancellationToken || value.GetType() == typeof(object);
}
