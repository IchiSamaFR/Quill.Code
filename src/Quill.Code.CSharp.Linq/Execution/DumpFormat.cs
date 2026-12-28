namespace Quill.Code.CSharp.Linq.Execution;

/// <summary>Presentation asked by the script; the generated Dump methods pass its number.</summary>
internal enum DumpFormat
{
    /// <summary>Dump(): one column per member and collection item.</summary>
    Flat = 0,

    /// <summary>DumpTree(): collections and objects in sub-tables.</summary>
    Tree = 1,

    /// <summary>DumpJson(): JSON text.</summary>
    Json = 2,

    /// <summary>DumpJoin(): one row per collection item, the parent repeated, as a SQL join.</summary>
    Join = 3,
}
