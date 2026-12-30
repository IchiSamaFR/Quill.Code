//#:assembly Microsoft.SqlServer.TransactSql.ScriptDom.dll
// The directive above is read by the demo, which gives the file to Quill (ScriptAssemblies): completion, diagnostics
// and execution then know its types. Remove it and look at the Diagnostics tab.
using Microsoft.SqlServer.TransactSql.ScriptDom;

var parser = new TSql170Parser(initialQuotedIdentifiers: true);
parser.Parse(new System.IO.StringReader("SELECT Name FROM WHERE Id = 1"), out var errors);

errors.Select(e => new { e.Line, e.Column, e.Message }).Dump("T-SQL errors");
