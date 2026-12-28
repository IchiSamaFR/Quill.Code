using System.Collections;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;

namespace Quill.Code.CSharp.Linq.Execution;

/// <summary>Members of an object or entries of a dictionary, each read once.</summary>
[UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "In-memory compilation, no trimming: reflection on results is intended.")]
[UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "In-memory compilation, no trimming: reflection on results is intended.")]
internal static class ObjectInspector
{
    public static IReadOnlyList<DumpMember> Read(object value)
    {
        if (LinqResultConverter.AsPairs(value) is { } pairs)
            return pairs.Select(p => new DumpMember(p.Key, p.Value, p.Value?.GetType() ?? typeof(object))).ToList();

        var type = value.GetType();

        // A group is both its key and its items: listing the items alone would lose the key.
        if (Grouping(type) is { } grouping)
        {
            var key = grouping.GetProperty(nameof(IGrouping<object, object>.Key))!;
            return
            [
                new DumpMember(key.Name, key.GetValue(value), key.PropertyType),
                new DumpMember("Items", ((IEnumerable)value).Cast<object?>().ToList(), typeof(IEnumerable)),
            ];
        }

        List<DumpMember> members = [];

        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!property.CanRead || property.GetIndexParameters().Length > 0)
                continue;

            DumpMember member;
            try
            {
                member = new DumpMember(property.Name, property.GetValue(value), property.PropertyType);
            }
#pragma warning disable CA1031 // A failing getter is reported in its own cell.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                member = new DumpMember(property.Name, null, property.PropertyType, ErrorLabel(ex));
            }

            // Navigations of the generated entities (not browsable) are only shown once loaded.
            if (member is { Value: null, Error: null } && IsNavigation(property))
                continue;

            members.Add(member);
        }

        // Tuples and simple structures expose fields.
        foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.Instance))
            members.Add(new DumpMember(field.Name, field.GetValue(value), field.FieldType));

        return members;
    }

    public static bool IsGrouping(object value) => Grouping(value.GetType()) is not null;

    private static Type? Grouping(Type type)
        => type.GetInterfaces().FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IGrouping<,>));

    public static bool IsNavigation(PropertyInfo property)
        => property.GetCustomAttribute<BrowsableAttribute>() is { Browsable: false };

    public static string ErrorLabel(Exception exception)
    {
        var error = exception is TargetInvocationException { InnerException: { } inner } ? inner : exception;
        return string.Create(CultureInfo.InvariantCulture, $"(error: {error.GetType().Name}: {error.Message})");
    }
}
