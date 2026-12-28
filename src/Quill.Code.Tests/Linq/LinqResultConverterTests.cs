using Quill.Code.CSharp.Linq.Execution;
using Quill.Code.Execution;

namespace Quill.Code.Tests.Linq;

public class LinqResultConverterTests
{
    private sealed class Node
    {
        public Node? Next { get; set; }
        public int Failing => throw new NotSupportedException("nope");
    }

    [Fact]
    public void Expand_PutsMembersInColumnsAndCollectionsInSubTables()
    {
        var table = Expand(new[] { new { Id = 1, L = new HashSet<int> { 2 } }, new { Id = 3, L = new HashSet<int>() } });

        Assert.Equal(["Id", "L"], table.Columns.Select(c => c.Name));
        Assert.Equal(["1", "(1 item(s))"], table.Rows[0].Cells);
        Assert.Equal(["2"], Assert.Single(table.Rows[0].Nested![1]!.Rows).Cells);
        Assert.Equal("(0 item(s))", table.Rows[1].Cells[1]);
        Assert.Null(table.Rows[1].Nested);
    }

    [Fact]
    public void Join_RepeatsTheParentForEachItem()
    {
        var value = new[]
        {
            new { RaveOn = new { Id = 1 }, Addresses = new[] { new { City = "A" }, new { City = "B" } } },
            new { RaveOn = new { Id = 2 }, Addresses = new[] { new { City = "C" } }.Take(0).ToArray() },
        };

        var table = LinqResultConverter.Capture(value, 1, null, 100, CancellationToken.None, DumpFormat.Join).ResultSet;

        Assert.Equal(["RaveOn.Id", "Addresses.City"], table.Columns.Select(c => c.Name));
        Assert.Equal(["1", "A"], table.Rows[0].Cells);
        Assert.Equal(["1", "B"], table.Rows[1].Cells);
        Assert.Equal(["2", null], table.Rows[2].Cells);
    }

    [Fact]
    public void Expand_UnfoldsAComplexObjectAsARecord()
    {
        var table = Expand(new { Id = 1, Customer = new { Name = "John" } });

        var customer = Assert.Single(table.Rows).Nested![1]!;
        Assert.True(customer.IsRecord);
        Assert.Equal(["John"], Assert.Single(customer.Rows).Cells);
    }

    [Fact]
    public void Expand_ReportsCyclesAndGetterErrors()
    {
        var node = new Node();
        node.Next = node;

        var table = Expand(node);

        Assert.Equal(["(circular reference)", "(error: NotSupportedException: nope)"], Assert.Single(table.Rows).Cells);
    }

    [Fact]
    public void Expand_StopsAtMaxDepth()
    {
        var table = Expand(new { A = new { B = new { C = 1 } } }, depth: 2);

        Assert.Equal(["(maximum depth reached)"], table.Rows[0].Nested![0]!.Rows[0].Cells);
    }

    [Fact]
    public void Expand_StopsAtTheRowLimit()
    {
        var (table, _) = LinqResultConverter.Capture(new[] { new { L = Enumerable.Range(0, 100) }, new { L = Enumerable.Range(0, 100) } }, 1, null, maxRows: 3, CancellationToken.None, DumpFormat.Tree);

        Assert.Equal(3, table.Rows[0].Nested![0]!.Rows.Count);
        Assert.True(table.Rows[0].Nested![0]!.IsTruncated);
        Assert.Equal("(row limit reached)", table.Rows[1].Cells[0]);
    }

    [Fact]
    public void Expand_ReadsDictionaries()
    {
        var table = Expand(new Dictionary<string, int> { ["k"] = 2 });

        Assert.Equal(["Key", "Value"], table.Columns.Select(c => c.Name));
        Assert.Equal(["k", "2"], Assert.Single(table.Rows).Cells);
    }

    [Fact]
    public void Flat_MakesOneColumnPerPathAndKeepsItemsTogether()
    {
        var value = new[]
        {
            new { O = new { Id = 1 }, L = new[] { new { C = "a" } }, Z = 0 },
            new { O = new { Id = 2 }, L = new[] { new { C = "b" }, new { C = "c" } }, Z = 0 },
        };

        var (table, _) = LinqResultConverter.Capture(value, 1, null, maxRows: 100, CancellationToken.None);

        Assert.Equal(["O.Id", "L[0].C", "L[1].C", "Z"], table.Columns.Select(c => c.Name));
        Assert.Equal(["1", "a", null, "0"], table.Rows[0].Cells);
    }

    [Fact]
    public void Flat_KeepsTheKeyOfAGroup()
    {
        var (table, _) = LinqResultConverter.Capture(new[] { 1, 3 }.GroupBy(i => i % 2), 1, null, maxRows: 100, CancellationToken.None);

        Assert.Equal(["Key", "Items[0]", "Items[1]"], table.Columns.Select(c => c.Name));
        Assert.Equal(["1", "1", "3"], Assert.Single(table.Rows).Cells);
    }

    [Fact]
    public void Json_KeepsTypesAndReportsCyclesAndErrors()
    {
        var node = new Node();
        node.Next = node;

        var (json, _) = LinqResultConverter.CaptureJson(new { Id = 1, Ok = true, N = (string?)null, L = new[] { "é" }, Node = node }, maxRows: 100, CancellationToken.None);

        Assert.Equal(
            """{"Id":1,"Ok":true,"N":null,"L":["é"],"Node":{"Next":"(circular reference)","Failing":"(error: NotSupportedException: nope)"}}""",
            System.Text.Json.Nodes.JsonNode.Parse(json)!.ToJsonString(new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
    }

    [Fact]
    public void Json_ReadsTheQueryAtTheRoot()
    {
        var (json, _) = LinqResultConverter.CaptureJson(new[] { 1, 2 }.AsQueryable(), maxRows: 100, CancellationToken.None);

        Assert.Equal("[1,2]", System.Text.Json.Nodes.JsonNode.Parse(json)!.ToJsonString());
    }

    private static QueryResultSet Expand(object value, int depth = 5)
        => LinqResultConverter.Capture(value, 1, null, maxRows: 100, CancellationToken.None, DumpFormat.Tree, depth).ResultSet;
}
