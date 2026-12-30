namespace Quill.Code.CSharp.Linq.Constants;

/// <summary>Limits and labels of the LINQ execution.</summary>
internal static class LinqExecutionConstants
{
    /// <summary>Log output of a script: a display loop must not saturate memory or the Messages tab.</summary>
    internal const int MaxLogLength = 200_000;

    /// <summary>Errors reported when the generated code (model, parameters) does not compile.</summary>
    internal const int MaxGeneratedErrors = 20;

    /// <summary>Compilation errors included in the exception of a read (ReadAsync).</summary>
    internal const int MaxReadErrors = 5;

    /// <summary>Displayed bytes of a binary value, like the SQL execution.</summary>
    internal const int MaxBinaryBytes = 64;

    /// <summary>Column of a Dump of simple values.</summary>
    internal const string ScalarColumn = "Value";

    /// <summary>Levels unfolded by the Dump methods when no depth is given.</summary>
    internal const int DefaultExpandDepth = 5;

    /// <summary>Highest depth a script can ask for: the expansion is recursive.</summary>
    internal const int MaxExpandDepth = 32;

    /// <summary>Columns kept by Dump() on nested values: every collection item adds its own, and the grid draws them all.</summary>
    internal const int MaxFlatColumns = 200;

    /// <summary>Value shown for an empty nested collection.</summary>
    internal const string EmptyCollection = "(0 item(s))";

    /// <summary>Value shown for an object already being expanded above.</summary>
    internal const string CircularReference = "(circular reference)";

    /// <summary>Value shown for an object below the depth limit.</summary>
    internal const string MaxDepthReached = "(maximum depth reached)";

    /// <summary>Value shown for a nested collection once the row limit is used up.</summary>
    internal const string RowLimitReached = "(row limit reached)";

    /// <summary>Column or property standing for the items beyond the limit.</summary>
    internal const string MoreItems = "[...]";

    /// <summary>Value shown for a nested query, which is not run.</summary>
    internal const string QueryNotRun = "(query not executed)";
}
