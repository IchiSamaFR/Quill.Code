using System.Text;
using Quill.Code.Editing;
using Quill.Code.Sql.Dialects;
using Quill.Code.Sql.SqlServer.Lexing;
using static Quill.Code.Sql.SqlServer.Constants.SqlFormattingConstants;

namespace Quill.Code.Sql.SqlServer.Formatting;

/// <summary>
/// Formats a SQL script in any dialect: one clause per line (SELECT, FROM, JOIN, WHERE...), list items and AND / OR
/// conditions on their own indented lines, indented subqueries and BEGIN / END blocks, dialect keywords in upper case.
/// Only whitespace and keyword casing change: comments, strings and identifiers are kept. Inside parentheses that
/// are not a subquery, and inside a CASE, the author's line breaks are kept.
/// </summary>
internal static class SqlFormatter
{
    public static string Format(string text, SqlDialect dialect, CodeEditingOptions options)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(dialect);
        ArgumentNullException.ThrowIfNull(options);

        var tokens = Read(text, dialect);
        if (tokens.Count == 0)
            return text;

        var writer = new Writer(options.IndentUnit, options.NewLine);
        new Run(tokens, writer, dialect).Execute();

        return text.EndsWith('\n') ? writer + options.NewLine : writer.ToString();
    }

    /// <summary>Lexer tokens with their leading spacing; multi-character operators and <c>$1</c> put back together.</summary>
    private static List<SqlFormatToken> Read(string text, SqlDialect dialect)
    {
        var tokens = new List<SqlFormatToken>();
        var end = 0;

        foreach (var token in SqlLexer.Tokenize(text, dialect))
        {
            var gap = text.AsSpan(end, token.Start - end);
            var value = token.GetText(text);

            var joinedKind = gap.IsEmpty && tokens.Count > 0
                ? JoinedKind(tokens[^1], token.Kind, value, token.End < text.Length ? text[token.End] : '\0')
                : null;

            if (joinedKind is { } kind)
            {
                tokens[^1] = tokens[^1] with { Kind = kind, Text = tokens[^1].Text + value };
            }
            else
            {
                tokens.Add(new SqlFormatToken(token.Kind, value, gap.Count('\n'), !gap.IsEmpty));
            }

            end = token.End;
        }

        return tokens;
    }

    /// <summary>Kind of the token made of <paramref name="previous"/> and the one touching it; null if they are two tokens.</summary>
    private static SqlTokenKind? JoinedKind(SqlFormatToken previous, SqlTokenKind kind, string value, char following)
    {
        // $1
        if (previous is { Kind: SqlTokenKind.Operator, Text: "$" } && kind == SqlTokenKind.Number)
            return SqlTokenKind.Variable;

        // U&'text', U&"name"
        if (previous.Kind == SqlTokenKind.Word && previous.IsWord("U") && value == "&" && following is '\'' or '"')
            return SqlTokenKind.Word;

        // No list of operators: whatever the engine, symbols written together stay together (<<, <=>, &&, @>, #>>...).
        if (previous.Text + value == "::"
            || (IsOperator(previous.Text) && IsOperator(value)
                && (value is not ("+" or "-") || previous.Text.Any(c => SignJoiningChars.Contains(c, StringComparison.Ordinal)))))
            return SqlTokenKind.Operator;

        return null;
    }

    /// <summary>By the characters: the lexer takes a lone @ for a variable and a lone # for a word.</summary>
    private static bool IsOperator(string text) => text.All(c => OperatorChars.Contains(c, StringComparison.Ordinal));

    /// <summary>Parenthesis level: the main query, a subquery or a plain expression.</summary>
    private sealed class Scope(bool isQuery, int indent, int openLineIndent)
    {
        public bool IsQuery { get; } = isQuery;

        /// <summary>Indentation of the clauses of this level.</summary>
        public int Indent { get; set; } = indent;

        /// <summary>Indentation of the line that opened the parenthesis, used by the closing one.</summary>
        public int OpenLineIndent { get; } = openLineIndent;

        public string? Clause { get; set; }

        public bool IsBetweenPending { get; set; }

        /// <summary>Indentation of the WHEN of each open CASE.</summary>
        public Stack<int> Cases { get; } = new();

        public bool InCase => Cases.Count > 0;
    }

    private sealed class Run(List<SqlFormatToken> tokens, Writer writer, SqlDialect dialect)
    {
        private readonly Stack<Scope> _scopes = new([new Scope(isQuery: true, indent: 0, openLineIndent: 0)]);
        private int _blockDepth;
        private bool _atStatementStart = true;
        private SqlFormatToken? _previous;
        private bool _previousIsUnary;

        /// <summary>Statement ended: the next line starts at the next token, unless a comment follows on the same line.</summary>
        private bool _isBreakPending;

        /// <summary>The current token ended a statement.</summary>
        private bool _hasEndedStatement;

        private Scope Current => _scopes.Peek();

        /// <summary>Indentation of a line continuing the current clause.</summary>
        private int Continuation => Current.InCase
            ? Current.Cases.Peek() + 1
            : Current.IsQuery
                ? Current.Indent + (_atStatementStart ? 0 : 1)
                : Current.OpenLineIndent + 1;

        public void Execute()
        {
            for (var i = 0; i < tokens.Count; i++)
            {
                var token = tokens[i];
                _hasEndedStatement = false;

                // "END;" stays together, unlike the ";" of a next line (;WITH).
                if (_isBreakPending && !(token.NewLinesBefore == 0 && (token.IsComment || token.Kind == SqlTokenKind.Semicolon)))
                {
                    _isBreakPending = false;
                    writer.BreakLine(Current.Indent, token.NewLinesBefore);
                }

                switch (token.Kind)
                {
                    case SqlTokenKind.LineComment:
                    case SqlTokenKind.BlockComment:
                        WriteComment(token, i);
                        continue;
                    case SqlTokenKind.Word:
                        i = WriteWord(i);
                        break;
                    case SqlTokenKind.OpenParen:
                        OpenParen(i);
                        break;
                    case SqlTokenKind.CloseParen:
                        CloseParen(token);
                        break;
                    case SqlTokenKind.Comma:
                        WriteComma(token, i);
                        break;
                    case SqlTokenKind.Semicolon:
                        Write(token, token.Text);
                        if (_scopes.Count == 1)
                            EndStatement();
                        break;
                    case SqlTokenKind.Operator when IsBlockEnd(i):
                        WriteBlockEnd(token);
                        break;
                    default:
                        KeepAuthorLineBreak(token);
                        Write(token, token.Text);
                        break;
                }

                if (!_hasEndedStatement)
                    _atStatementStart = false;
            }
        }

        /// <summary>"/" alone on its line, in a dialect where it ends a block.</summary>
        private bool IsBlockEnd(int index)
            => dialect.SlashLineEndsBlock && tokens[index].Text == "/"
               && (index == 0 || tokens[index].NewLinesBefore > 0)
               && (index + 1 == tokens.Count || tokens[index + 1].NewLinesBefore > 0);

        private void WriteBlockEnd(SqlFormatToken token)
        {
            // Whatever is still open ends here: the next statement starts from the margin.
            while (_scopes.Count > 1)
                _scopes.Pop();
            Current.Cases.Clear();
            Current.Indent = _blockDepth = 0;

            StatementBreak(token);
            Write(token, token.Text);
            EndStatement();
        }

        private void WriteComment(SqlFormatToken token, int index)
        {
            // Comment describing the next statement or clause (-- Name : description): same indentation as it.
            var indent = _atStatementStart || (Current.IsQuery && !Current.InCase && NextSignificant(index) is { Kind: SqlTokenKind.Word } next && ClauseStarts.Contains(next.Text))
                ? Current.Indent
                : Continuation;

            if (token.NewLinesBefore > 0 || _previous is null)
                writer.BreakLine(indent, token.NewLinesBefore);

            writer.WriteComment(token.Text, space: !writer.AtLineStart);
            _previous = token;
            _previousIsUnary = false;

            if (token.Kind == SqlTokenKind.LineComment)
                writer.BreakLine(_atStatementStart ? Current.Indent : Continuation, 0);
        }

        /// <summary>Writes a word, or a compound one (GROUP BY, BEGIN TRY...); returns the index of the last token read.</summary>
        private int WriteWord(int index)
        {
            var token = tokens[index];
            var word = token.Text.ToUpperInvariant();
            var previousWord = PreviousWord();
            var scope = Current;

            if (word == "CASE")
            {
                KeepAuthorLineBreak(token);
                WriteKeyword(index);

                // On a clause line (SELECT CASE), the WHEN line up with the following items.
                scope.Cases.Push((scope.InCase ? writer.LineIndent : Math.Max(writer.LineIndent, Continuation)) + 1);
                return index;
            }

            if (scope.InCase && word is "WHEN" or "ELSE" or "END")
            {
                var caseIndent = scope.Cases.Peek();
                if (token.NewLinesBefore > 0)
                    writer.BreakLine(word == "END" ? caseIndent - 1 : caseIndent, token.NewLinesBefore);
                if (word == "END")
                    scope.Cases.Pop();
                WriteKeyword(index);
                if (word == "END" && IsCompoundEnd(index))
                    WriteKeyword(++index);
                return index;
            }

            if (!scope.IsQuery || scope.InCase || IsQualified(index))
            {
                KeepAuthorLineBreak(token);
                WriteKeyword(index);
                if (word == "BETWEEN")
                    scope.IsBetweenPending = true;
                return index;
            }

            if (dialect.BatchSeparator is { } separator && token.IsWord(separator) && (token.NewLinesBefore > 0 || _previous is null))
            {
                StatementBreak(token);
                WriteKeyword(index);

                // GO 5: the count only applies on the line of the separator.
                if (index + 1 < tokens.Count && tokens[index + 1] is { Kind: SqlTokenKind.Number, NewLinesBefore: 0 } count)
                {
                    Write(count, count.Text);
                    index++;
                }

                EndStatement();
                return index;
            }

            switch (word)
            {
                case "BEGIN" when !IsNext(index, "TRAN", "TRANSACTION", "DISTRIBUTED", "WORK") && NextSignificant(index)?.Kind != SqlTokenKind.Semicolon:
                    StatementBreak(token);
                    WriteKeyword(index);
                    if (IsNext(index, "TRY", "CATCH"))
                        WriteKeyword(++index);
                    _blockDepth++;
                    scope.Indent = _blockDepth;
                    EndStatement();
                    return index;

                // Its opening IF / LOOP did not indent anything.
                case "END" when IsCompoundEnd(index):
                    StatementBreak(token);
                    WriteKeyword(index);
                    WriteKeyword(++index);
                    return index;

                case "END":
                    _blockDepth = Math.Max(0, _blockDepth - 1);
                    scope.Indent = _blockDepth;
                    StatementBreak(token);
                    WriteKeyword(index);
                    if (IsNext(index, "TRY", "CATCH"))
                        WriteKeyword(++index);
                    EndStatement();
                    return index;

                case "IF" when previousWord is null || !IfExistsTargets.Contains(previousWord):
                case "ELSE" or "WHILE" or "DECLARE" or "PRINT" or "BEGIN":
                    StatementBreak(token);
                    WriteKeyword(index);
                    scope.Clause = word;
                    if (word == "ELSE")
                        _hasEndedStatement = _atStatementStart = true;
                    return index;

                case "WITH" when _atStatementStart || IsCteAhead(index):
                    StatementBreak(token);
                    WriteKeyword(index);
                    scope.Clause = null;
                    return index;

                case "GROUP" or "ORDER" or "PARTITION" when IsNext(index, "BY"):
                    ClauseBreak(token);
                    WriteKeyword(index);
                    WriteKeyword(++index);
                    scope.Clause = word + " BY";
                    KeepListOnNextLine(index);
                    return index;

                case "UNION" or "EXCEPT" or "INTERSECT" or "MINUS":
                    ClauseBreak(token);
                    WriteKeyword(index);
                    if (IsNext(index, "ALL", "DISTINCT"))
                        WriteKeyword(++index);
                    scope.Clause = null;
                    return index;

                case "SELECT" or "WHERE" or "HAVING" or "VALUES" or "INSERT" or "MERGE" or "LIMIT" or "OFFSET" or "FETCH" or "RETURNING":
                case "FROM" when previousWord != "DELETE":
                case "UPDATE" or "DELETE" when previousWord is not ("FOR" or "ON" or "THEN"):
                case "SET" when previousWord is not ("DELETE" or "UPDATE"):
                case "WHEN":
                    ClauseBreak(token);
                    WriteKeyword(index);
                    scope.Clause = word;
                    KeepListOnNextLine(index);
                    return index;

                case "SET" or "FROM" or "UPDATE" or "DELETE":
                    WriteKeyword(index);
                    scope.Clause = word;
                    return index;

                case "JOIN" when previousWord is null || !JoinModifiers.Contains(previousWord):
                case "APPLY" when previousWord is not ("CROSS" or "OUTER"):
                    ClauseBreak(token);
                    WriteKeyword(index);
                    scope.Clause = "JOIN";
                    return index;

                case "ON":
                    WriteKeyword(index);
                    scope.Clause = "ON";
                    return index;

                case "AND" or "OR" when scope.Clause is not null && ConditionClauses.Contains(scope.Clause) && !scope.IsBetweenPending:
                    writer.BreakLine(scope.Indent + 1, token.NewLinesBefore);
                    WriteKeyword(index);
                    return index;

                case "AND":
                    scope.IsBetweenPending = false;
                    WriteKeyword(index);
                    return index;

                case "BETWEEN":
                    scope.IsBetweenPending = true;
                    WriteKeyword(index);
                    return index;
            }

            if (JoinModifiers.Contains(word) && (previousWord is null || !JoinModifiers.Contains(previousWord)) && IsJoinAhead(index))
            {
                ClauseBreak(token);
                WriteKeyword(index);
                scope.Clause = "JOIN";
                return index;
            }

            // After a comma, an operator or SELECT, it is a column (SELECT day, open, close).
            var isOperand = _previous?.Kind is SqlTokenKind.Comma or SqlTokenKind.Operator || previousWord == "SELECT";
            if (SoftStatements.Contains(word) && (_atStatementStart || (token.NewLinesBefore > 0 && !isOperand)))
            {
                StatementBreak(token);
                WriteKeyword(index);
                scope.Clause = null;
                return index;
            }

            WriteKeyword(index);
            return index;
        }

        private void OpenParen(int index)
        {
            var token = tokens[index];
            KeepAuthorLineBreak(token);

            var isQuery = NextSignificant(index) is { } next && (next.IsWord("SELECT") || next.IsWord("WITH"));
            Write(token, token.Text);
            _scopes.Push(new Scope(isQuery, writer.LineIndent + 1, writer.LineIndent));
        }

        private void CloseParen(SqlFormatToken token)
        {
            if (_scopes.Count == 1)
            {
                Write(token, token.Text);
                return;
            }

            var scope = _scopes.Pop();
            if (scope.IsQuery || token.NewLinesBefore > 0)
                writer.BreakLine(scope.OpenLineIndent, 0);

            Write(token, token.Text);
        }

        private void WriteComma(SqlFormatToken token, int index)
        {
            Write(token, token.Text);

            // A line comment right after the comma stays on its line.
            if (index + 1 < tokens.Count && tokens[index + 1] is { Kind: SqlTokenKind.LineComment, NewLinesBefore: 0 })
                return;

            var scope = Current;
            if (scope.IsQuery && !scope.InCase && scope.Clause is not null && ListClauses.Contains(scope.Clause))
                writer.BreakLine(scope.Indent + 1, 0);
        }

        /// <summary>Clause keyword alone on its line in the original (SELECT then columns below): the first item goes below too.</summary>
        private void KeepListOnNextLine(int index)
        {
            var scope = Current;
            if (scope.Clause is not null && ListClauses.Contains(scope.Clause)
                && index + 1 < tokens.Count && tokens[index + 1] is { IsComment: false, NewLinesBefore: > 0 } next
                && !(next.IsWord("DISTINCT") || next.IsWord("TOP") || next.IsWord("ALL")))
                writer.BreakLine(scope.Indent + 1, 0);
        }

        /// <summary>Outside a managed clause (sub-expression, CASE), the author's line break is kept.</summary>
        private void KeepAuthorLineBreak(SqlFormatToken token)
        {
            if (token.NewLinesBefore > 0 && !writer.AtLineStart && (!Current.IsQuery || Current.InCase))
                writer.BreakLine(Continuation, token.NewLinesBefore);
        }

        private void ClauseBreak(SqlFormatToken token) => writer.BreakLine(Current.Indent, token.NewLinesBefore);

        private void StatementBreak(SqlFormatToken token) => writer.BreakLine(Current.Indent, token.NewLinesBefore);

        private void EndStatement()
        {
            Current.Clause = null;
            Current.IsBetweenPending = false;
            _atStatementStart = true;
            _hasEndedStatement = true;
            _isBreakPending = true;
        }

        /// <summary>Keywords in upper case; functions and types only when called (COUNT(, NVARCHAR(): a column named "date" stays as is.</summary>
        private void WriteKeyword(int index)
        {
            var token = tokens[index];
            var isKeyword = !IsQualified(index)
                && (dialect.IsReserved(token.Text) || (dialect.IsLanguageWord(token.Text) && IsCall(index)));
            Write(token, isKeyword ? token.Text.ToUpperInvariant() : token.Text);
        }

        private void Write(SqlFormatToken token, string text)
        {
            writer.Write(text, space: !writer.AtLineStart && NeedsSpace(token));
            _previousIsUnary = token is { Kind: SqlTokenKind.Operator, Text: "-" or "+" } && IsOperandExpected();
            _previous = token;
        }

        private bool NeedsSpace(SqlFormatToken token)
        {
            if (_previous is not { } previous)
                return false;

            // Two signs side by side would start a comment.
            if (token.Text.StartsWith('-') && previous.Kind == SqlTokenKind.Operator && previous.Text.EndsWith('-'))
                return true;

            if (_previousIsUnary)
                return false;

            // Symbol the dialect does not know (` in T-SQL, :name outside Oracle): spacing left as written.
            if (IsUnknownSymbol(token) || IsUnknownSymbol(previous))
                return token.HasSpaceBefore;

            if (token.Kind is SqlTokenKind.Comma or SqlTokenKind.Semicolon or SqlTokenKind.CloseParen or SqlTokenKind.Dot
                || previous.Kind is SqlTokenKind.OpenParen or SqlTokenKind.Dot
                || token.Text == "::" || previous.Text == "::")
                return false;

            // Prefixed string (X'1F', _utf8'a', U&'a'); a keyword is not a prefix (LIKE'a').
            if (token.Kind is SqlTokenKind.String or SqlTokenKind.QuotedIdentifier && previous.Kind == SqlTokenKind.Word && !dialect.IsLanguageWord(previous.Text))
                return token.HasSpaceBefore;

            // tags@>x, data#>>'{a}': the lexer takes the first character of the operator for the end of the name.
            if (token.Kind == SqlTokenKind.Operator && previous.Kind == SqlTokenKind.Word && previous.Text[^1] is '@' or '#')
                return token.HasSpaceBefore;

            // Function or type: COUNT(*), NVARCHAR(10); otherwise the author's choice (IN (, Users (id)).
            if (token.Kind == SqlTokenKind.OpenParen && previous.Kind is SqlTokenKind.Word or SqlTokenKind.QuotedIdentifier)
                return previous.Kind == SqlTokenKind.Word && dialect.IsLanguageWord(previous.Text) && !dialect.IsReserved(previous.Text)
                    ? false
                    : token.HasSpaceBefore;

            return true;
        }

        private static bool IsUnknownSymbol(SqlFormatToken token)
            => token.Kind == SqlTokenKind.Operator && token.Text != "::" && token.Text.Any(c => !SpacedOperatorChars.Contains(c, StringComparison.Ordinal));

        /// <summary>True when a following + or - would be a sign (= -1, THEN -1, (-1).</summary>
        private bool IsOperandExpected() => _previous switch
        {
            null => true,
            { Kind: SqlTokenKind.Operator or SqlTokenKind.OpenParen or SqlTokenKind.Comma } => true,
            { Kind: SqlTokenKind.Word } word => dialect.IsReserved(word.Text),
            _ => false,
        };

        /// <summary>Word preceded or followed by a dot: an object name (t.[order], dbo.Users), never a keyword.</summary>
        private bool IsQualified(int index)
            => (index > 0 && tokens[index - 1].Kind == SqlTokenKind.Dot)
               || (index + 1 < tokens.Count && tokens[index + 1].Kind == SqlTokenKind.Dot);

        private bool IsCall(int index)
            => index + 1 < tokens.Count && tokens[index + 1] is { Kind: SqlTokenKind.OpenParen, HasSpaceBefore: false };

        private string? PreviousWord() => _previous is { Kind: SqlTokenKind.Word } word ? word.Text.ToUpperInvariant() : null;

        private SqlFormatToken? NextSignificant(int index)
        {
            for (var i = index + 1; i < tokens.Count; i++)
            {
                if (!tokens[i].IsComment)
                    return tokens[i];
            }

            return null;
        }

        private bool IsNext(int index, params string[] words)
            => index + 1 < tokens.Count && words.Any(tokens[index + 1].IsWord);

        /// <summary>END IF; or END LOOP label; (PL/SQL, MySQL), not the END of a T-SQL block followed by an IF statement.</summary>
        private bool IsCompoundEnd(int index)
        {
            if (index + 1 >= tokens.Count || !CompoundEnds.Contains(tokens[index + 1].Text))
                return false;

            var end = index + 2 < tokens.Count && tokens[index + 2].Kind == SqlTokenKind.Word ? index + 3 : index + 2;
            return end < tokens.Count && tokens[end].Kind == SqlTokenKind.Semicolon;
        }

        /// <summary>WITH of a table expression (cte AS (, cte (columns), RECURSIVE), not WITH (NOLOCK) nor WITH TIES.</summary>
        private bool IsCteAhead(int index)
            => index + 2 < tokens.Count
               && tokens[index + 1].Kind is SqlTokenKind.Word or SqlTokenKind.QuotedIdentifier
               && (tokens[index + 1].IsWord("RECURSIVE") || tokens[index + 2].IsWord("AS") || tokens[index + 2].Kind == SqlTokenKind.OpenParen);

        /// <summary>LEFT / INNER... followed by JOIN or APPLY within the next two words (LEFT OUTER JOIN).</summary>
        private bool IsJoinAhead(int index)
        {
            for (var i = index + 1; i < tokens.Count && i <= index + 2; i++)
            {
                if (tokens[i].IsWord("JOIN") || tokens[i].IsWord("APPLY"))
                    return true;
                if (tokens[i].Kind != SqlTokenKind.Word || !JoinModifiers.Contains(tokens[i].Text))
                    return false;
            }

            return false;
        }
    }

    /// <summary>Output: a line's indentation is only written with its first token (no trailing whitespace).</summary>
    private sealed class Writer(string indentUnit, string newLine)
    {
        private readonly StringBuilder _builder = new();
        private int _pendingIndent;

        /// <summary>Line breaks since the last token.</summary>
        private int _newLines;

        public bool AtLineStart { get; private set; } = true;

        /// <summary>Indentation of the current line (or of the next one while it is empty).</summary>
        public int LineIndent { get; private set; }

        /// <summary>Moves to a new line; an empty line of the author (2 line breaks or more) is kept.</summary>
        public void BreakLine(int indent, int authorNewLines)
        {
            indent = Math.Max(0, indent);
            if (_builder.Length == 0)
            {
                _pendingIndent = LineIndent = indent;
                return;
            }

            if (!AtLineStart)
            {
                AppendNewLine();
                AtLineStart = true;
            }

            if (authorNewLines >= 2 && _newLines < 2)
                AppendNewLine();

            _pendingIndent = LineIndent = indent;
        }

        /// <summary>Its line breaks follow the document, unlike those of a string, which are part of its value.</summary>
        public void WriteComment(string text, bool space)
            => Write(text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", newLine, StringComparison.Ordinal), space);

        public void Write(string text, bool space)
        {
            if (AtLineStart)
            {
                for (var i = 0; i < _pendingIndent; i++)
                    _builder.Append(indentUnit);
                AtLineStart = false;
            }
            else if (space)
            {
                _builder.Append(' ');
            }

            _builder.Append(text);
            _newLines = 0;
        }

        private void AppendNewLine()
        {
            _builder.Append(newLine);
            _newLines++;
        }

        public override string ToString() => _builder.ToString().TrimEnd('\r', '\n', ' ', '\t');
    }
}
