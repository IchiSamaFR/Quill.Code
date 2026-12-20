using Quill.Code.Sql.SqlServer.Lexing;

namespace Quill.Code.Sql.SqlServer.Formatting;

/// <summary>Token to lay out, with the spacing that preceded it in the original text.</summary>
/// <param name="Kind">Kind of the token.</param>
/// <param name="Text">Text of the token, as written.</param>
/// <param name="NewLinesBefore">Line breaks between the previous token and this one.</param>
/// <param name="HasSpaceBefore">Whitespace right before the token.</param>
internal sealed record SqlFormatToken(SqlTokenKind Kind, string Text, int NewLinesBefore, bool HasSpaceBefore)
{
    public bool IsComment => Kind is SqlTokenKind.LineComment or SqlTokenKind.BlockComment;

    public bool IsWord(string word) => Kind == SqlTokenKind.Word && string.Equals(Text, word, StringComparison.OrdinalIgnoreCase);
}
