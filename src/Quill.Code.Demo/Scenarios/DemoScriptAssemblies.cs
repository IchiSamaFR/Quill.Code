using System.IO;
using System.Text.RegularExpressions;

namespace Quill.Code.Demo.Scenarios;

/// <summary>
/// Assemblies declared by a LINQ script: <c>//#:assembly Name.dll</c>, looked up next to the application. The directive
/// is up to the host; a real one would resolve NuGet packages here, from a cache.
/// </summary>
internal static partial class DemoScriptAssemblies
{
    /// <summary>Same instance for the editor and the execution: they share one C# service per delegate.</summary>
    public static Func<string, IReadOnlyList<string>> Resolver { get; } = Resolve;

    private static IReadOnlyList<string> Resolve(string script)
        => Directive().Matches(script)
            .Select(m => Path.Combine(AppContext.BaseDirectory, m.Groups["name"].Value))
            .Where(File.Exists)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    [GeneratedRegex(@"^//#:assembly[ \t]+(?<name>[\w.-]+\.dll)[ \t]*\r?$", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex Directive();
}
