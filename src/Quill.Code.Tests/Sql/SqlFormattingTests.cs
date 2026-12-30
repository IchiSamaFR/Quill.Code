using Quill.Code.Editing;
using Quill.Code.Sql.Dialects;
using Quill.Code.Sql.MySql;
using Quill.Code.Sql.Oracle;
using Quill.Code.Sql.PostgreSql;
using Quill.Code.Sql.Sqlite;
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

    /// <summary>Already well spaced: anything changed would be a token cut or glued.</summary>
    [Theory]
    [InlineData("SQL Server", "a << 1")]
    [InlineData("SQL Server", "a <> -1")]
    [InlineData("SQL Server", "- -1")]
    [InlineData("SQL Server", "1 - -1")]
    [InlineData("SQL Server", "N'a'")]
    [InlineData("MySQL", "a <=> b")]
    [InlineData("MySQL", "a && b")]
    [InlineData("MySQL", "_utf8mb4'a'")]
    [InlineData("MySQL", "X'1F'")]
    [InlineData("PostgreSQL", "a ~* 'x'")]
    [InlineData("PostgreSQL", "a !~* 'x'")]
    [InlineData("PostgreSQL", "a @> b")]
    [InlineData("PostgreSQL", "a <@ b")]
    [InlineData("PostgreSQL", "a@> b")]
    [InlineData("PostgreSQL", "a #>> '{b}'")]
    [InlineData("PostgreSQL", "a#>> '{b}'")]
    [InlineData("PostgreSQL", "a #- '{b}'")]
    [InlineData("PostgreSQL", "a -|- b")]
    [InlineData("PostgreSQL", "a ->> 'b'")]
    [InlineData("PostgreSQL", "a::int")]
    [InlineData("PostgreSQL", "E'it\\'s and'")]
    [InlineData("PostgreSQL", "U&'a'")]
    [InlineData("SQLite", "a == b")]
    [InlineData("Oracle", "q'[it's and]'")]
    [InlineData("Oracle", "nq'!it's and!'")]
    public async Task Operators_AndPrefixedStrings_AreNotCut(string dialect, string expression)
        => Assert.Equal($"SELECT {expression}", await FormatAsync(dialect, $"SELECT {expression}"));

    [Fact]
    public async Task Signs_AreSeparatedFromTheOperator()
        => Assert.Equal("SELECT a = -1", await _service.FormatAsync("select a=-1"));

    [Fact]
    public async Task BatchSeparator_KeepsItsCount()
        => Assert.Equal("SELECT 1\nGO 5\nSELECT 2", await _service.FormatAsync("select 1\ngo 5\nselect 2"));

    [Fact]
    public async Task SlashLine_EndsTheBlockInOracleOnly()
    {
        Assert.EndsWith("\n/\nGRANT x TO u", await FormatAsync("Oracle", "BEGIN\nNULL;\nEND;\n/\nGRANT x TO u"), StringComparison.Ordinal);
        Assert.Equal("SELECT a / b", await FormatAsync("SQL Server", "SELECT a\n/\nb"));
    }

    [Fact]
    public async Task LineBreaks_AreRewrittenExceptInStrings()
        => Assert.Equal(
            "/* a\n b */\nSELECT 'a\r\nb'\n",
            await _service.FormatAsync("/* a\r\n b */\r\nselect 'a\r\nb'\r\n"));

    [Fact]
    public async Task Semicolon_StaysAfterEndButNotBeforeWith()
        => Assert.Equal(
            "BEGIN\n    SELECT 1;\nEND;\nGO\n;\nWITH c AS (\n    SELECT 1 a\n)\nSELECT *\nFROM c",
            await _service.FormatAsync("BEGIN\nSELECT 1;\nEND;\nGO\n;WITH c AS (SELECT 1 a) SELECT * FROM c"));

    [Fact]
    public async Task CompoundEnd_StaysOnOneLine()
        => Assert.Equal(
            "BEGIN\n    IF a = 1 THEN NULL;\n    END IF;\nEND;\n/",
            await FormatAsync("Oracle", "BEGIN\nIF a = 1 THEN\nNULL;\nEND IF;\nEND;\n/"));

    [Fact]
    public async Task Statements_KeepTheirLineButColumnsDoNotStartOne()
    {
        Assert.Equal("SELECT 1\nRAISERROR('x', 16, 1)\nWAITFOR DELAY '0:0:1'", await _service.FormatAsync("SELECT 1\nRAISERROR('x',16,1)\nWAITFOR DELAY '0:0:1'"));
        Assert.Equal("SELECT day,\n    open,\n    close\nFROM t", await FormatAsync("SQLite", "SELECT day,\nopen,\nclose\nFROM t"));
    }

    private static Task<string> FormatAsync(string dialect, string sql)
    {
        SqlDialect[] dialects = [SqlServerDialect.Instance, MySqlDialect.Instance, PostgreSqlDialect.Instance, OracleDialect.Instance, SqliteDialect.Instance];
        return new SqlLanguageService(new SqlLanguageOptions { Dialect = dialects.Single(d => d.Name == dialect) }).FormatAsync(sql);
    }

    [Fact]
    public async Task Formatting_IsStable()
    {
        var once = await _service.FormatAsync("with c as (select a, case when a > 0 then 1 else -1 end s from t) select * from c");

        Assert.Equal(once, await _service.FormatAsync(once));
    }
}
