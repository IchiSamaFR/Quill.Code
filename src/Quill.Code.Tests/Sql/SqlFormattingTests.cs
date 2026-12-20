using Quill.Code.Editing;
using Quill.Code.Sql.Oracle;
using Quill.Code.Sql.SqlServer;

namespace Quill.Code.Tests.Sql;

/// <summary>SQL formatting only changes whitespace and keyword casing.</summary>
public sealed class SqlFormattingTests
{
    private readonly SqlLanguageService _service = new();

    [Fact]
    public async Task Clauses_GoOnTheirOwnLine()
        => Assert.Equal(
            "SELECT a,\n    b\nFROM t\nLEFT JOIN u ON u.id = t.id\nWHERE a = 1\n    AND b BETWEEN 1 AND 2\nORDER BY a DESC",
            await _service.FormatAsync("select a, b from t left join u on u.id = t.id where a = 1 and b between 1 and 2 order by a desc"));

    [Fact]
    public async Task Subquery_IsIndented()
        => Assert.Equal(
            "SELECT *\nFROM t\nWHERE id IN (\n    SELECT id\n    FROM u\n)",
            await _service.FormatAsync("select * from t where id in (select id from u)"));

    [Fact]
    public async Task CommentsAndStrings_AreKept()
        => Assert.Equal(
            "-- Customers : active\nSELECT 'it''s',\n    [order]; -- end\n\nSELECT 2",
            await _service.FormatAsync("-- Customers : active\nselect 'it''s', [order]; -- end\n\nselect 2"));

    [Fact]
    public async Task CommentBeforeAStatement_LinesUpWithIt()
        => Assert.Equal(
            "-- Customers\nSELECT *\nFROM a\n-- Orders\nSELECT *\nFROM b",
            await _service.FormatAsync("-- Customers\nselect * from a\n-- Orders\nselect * from b"));

    [Fact]
    public async Task BeginEnd_IndentsTheBlock()
        => Assert.Equal(
            "IF @x = 1\nBEGIN\n    PRINT 'a'\nEND",
            await _service.FormatAsync("IF @x = 1 BEGIN PRINT 'a' END"));

    [Fact]
    public async Task Options_GiveIndentationAndLineBreak()
        => Assert.Equal(
            "SELECT a,\r\n\tb\r\nFROM t",
            await _service.FormatAsync("select a, b from t", new CodeEditingOptions { UseTabs = true, NewLine = "\r\n" }));

    [Fact]
    public async Task Dialect_DecidesParametersAndKeywords()
    {
        var oracle = new SqlLanguageService(new SqlLanguageOptions { Dialect = OracleDialect.Instance });

        Assert.Equal("SELECT *\nFROM t\nWHERE id = :id", await oracle.FormatAsync("select * from t where id = :id"));
    }

    [Fact]
    public async Task Formatting_IsStable()
    {
        var once = await _service.FormatAsync("with c as (select a, case when a > 0 then 1 else -1 end s from t) select * from c");

        Assert.Equal(once, await _service.FormatAsync(once));
    }
}
