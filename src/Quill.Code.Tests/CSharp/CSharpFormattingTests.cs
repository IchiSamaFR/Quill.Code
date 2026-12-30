using Quill.Code.CSharp;
using Quill.Code.Editing;

namespace Quill.Code.Tests.CSharp;

public sealed class CSharpFormattingTests
{
    private readonly CSharpLanguageService _service = new();

    [Fact]
    public async Task Format_IndentsAndSpaces()
        => Assert.Equal(
            "var x = 1;\nif (x > 0)\n{\n    Console.WriteLine(x);\n}",
            await _service.FormatAsync("var x=1;\nif(x>0)\n{\nConsole.WriteLine(x);\n}"));

    [Fact]
    public async Task Format_PutsEachStatementOnItsOwnLine()
        => Assert.Equal(
            "var x = 1;\nx.ToString();\nif (x > 0)\n{\n    x++;\n    x--;\n}",
            await _service.FormatAsync("var x = 1;x.ToString();\nif (x > 0){\nx++; x--;\n}"));

    [Fact]
    public async Task Format_KeepsOneLineBlocks()
        => Assert.Equal(
            "Action a = () => { Console.Write(1); Console.Write(2); };",
            await _service.FormatAsync("Action a = () => { Console.Write(1); Console.Write(2); };"));

    [Fact]
    public async Task Format_KeepsComments()
        => Assert.Equal(
            "//#:package Humanizer@2.14.1\nvar x = 1; // one",
            await _service.FormatAsync("//#:package Humanizer@2.14.1\nvar x =  1; // one"));

    [Fact]
    public async Task Format_FollowsTheOptions()
        => Assert.Equal(
            "if (true)\r\n{\r\n\treturn;\r\n}",
            await _service.FormatAsync("if (true)\n{\nreturn;\n}", new CodeEditingOptions { UseTabs = true, NewLine = "\r\n" }));

    [Fact]
    public async Task Format_RewritesLineBreaksExceptInStrings()
        => Assert.Equal(
            "/* a\n b */\nvar x = @\"1\r\n2\";\nvar y = 1;",
            await _service.FormatAsync("/* a\r\n b */\r\nvar x = @\"1\r\n2\";\r\nvar y = 1;"));
}
