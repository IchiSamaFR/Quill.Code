using System.Collections.Frozen;

namespace Quill.Code.Sql.SqlServer.Constants;

/// <summary>Words that drive the layout of <see cref="Formatting.SqlFormatter"/>; shared by every dialect.</summary>
internal static class SqlFormattingConstants
{
    /// <summary>Clauses whose comma-separated items each go on their own line.</summary>
    internal static readonly FrozenSet<string> ListClauses = new[]
    {
        "SELECT", "FROM", "GROUP BY", "ORDER BY", "SET", "VALUES", "DECLARE",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Clauses whose AND / OR conditions each go on their own line.</summary>
    internal static readonly FrozenSet<string> ConditionClauses = new[]
    {
        "WHERE", "HAVING", "ON", "WHEN",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Statement starts moved to a new line only where the author put them (ALTER ... DROP COLUMN stays on one line).</summary>
    internal static readonly FrozenSet<string> SoftStatements = new[]
    {
        "ALTER", "BREAK", "CALL", "CLOSE", "COMMIT", "CONTINUE", "CREATE", "DEALLOCATE", "DENY", "DROP", "EXEC", "EXECUTE",
        "GRANT", "OPEN", "RAISERROR", "RETURN", "REVOKE", "ROLLBACK", "THROW", "TRUNCATE", "USE", "WAITFOR",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Words after END closing a compound statement (END IF;).</summary>
    internal static readonly FrozenSet<string> CompoundEnds = new[]
    {
        "IF", "LOOP", "CASE", "WHILE", "REPEAT",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Words before JOIN / APPLY (LEFT OUTER JOIN, CROSS APPLY).</summary>
    internal static readonly FrozenSet<string> JoinModifiers = new[]
    {
        "INNER", "LEFT", "RIGHT", "FULL", "CROSS", "OUTER", "NATURAL",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Objects after which IF starts IF [NOT] EXISTS rather than a condition.</summary>
    internal static readonly FrozenSet<string> IfExistsTargets = new[]
    {
        "TABLE", "VIEW", "INDEX", "PROCEDURE", "PROC", "FUNCTION", "SCHEMA", "DATABASE", "TRIGGER", "SEQUENCE", "TYPE",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Words starting a statement or a clause: a comment on the line before lines up with them.</summary>
    internal static readonly FrozenSet<string> ClauseStarts = new[]
    {
        "SELECT", "INSERT", "UPDATE", "DELETE", "MERGE", "WITH", "DECLARE", "SET", "IF", "ELSE", "WHILE", "BEGIN", "END",
        "PRINT", "FROM", "WHERE", "GROUP", "ORDER", "HAVING", "UNION", "EXCEPT", "INTERSECT", "MINUS", "VALUES", "JOIN",
        "INNER", "LEFT", "RIGHT", "FULL", "CROSS", "OUTER", "LIMIT", "OFFSET", "FETCH", "RETURNING", "ALTER", "CALL",
        "COMMIT", "CREATE", "DROP", "EXEC", "EXECUTE", "RETURN", "ROLLBACK", "TRUNCATE", "USE", "GO",
        "BREAK", "CLOSE", "CONTINUE", "DEALLOCATE", "DENY", "GRANT", "OPEN", "RAISERROR", "REVOKE", "THROW", "WAITFOR",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Characters of the operators spaced by the formatter; any other symbol (`, :, ?...) keeps the author's spacing.</summary>
    internal const string SpacedOperatorChars = "=<>!+-*/%&|^~";

    /// <summary>Characters of an operator, which the lexer returns one at a time.</summary>
    internal const string OperatorChars = SpacedOperatorChars + "@#?";

    /// <summary>An operator holding one of them may end with + or - (PostgreSQL rule); after any other, it is a sign (= -1).</summary>
    internal const string SignJoiningChars = "~!@#%^&|?";
}
