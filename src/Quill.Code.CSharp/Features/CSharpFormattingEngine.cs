using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Formatting;
using Quill.Code.CSharp.Roslyn;
using Quill.Code.Editing;
using System.Text;

namespace Quill.Code.CSharp.Features;

/// <summary>
/// Roslyn formatter (the one of Visual Studio) on the raw text: indentation, braces and spacing, one statement per
/// line; comments and directives kept, long lines not wrapped. No project needed: a text that does not compile is
/// formatted as far as it parses.
/// </summary>
internal static class CSharpFormattingEngine
{
    public static string Format(string code, CodeEditingOptions options, CancellationToken cancellationToken)
    {
        // Preview: the newest syntax parses; top-level statements are accepted by the regular kind.
        var parseOptions = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        var root = CSharpSyntaxTree.ParseText(code, parseOptions, cancellationToken: cancellationToken).GetRoot(cancellationToken);
        root = SplitStatements(root, options.NewLine);

        var workspace = RoslynHost.Workspace;
        var formatting = workspace.CurrentSolution.Options
            .WithChangedOption(FormattingOptions.UseTabs, LanguageNames.CSharp, options.UseTabs)
            .WithChangedOption(FormattingOptions.IndentationSize, LanguageNames.CSharp, options.IndentSize)
            .WithChangedOption(FormattingOptions.TabSize, LanguageNames.CSharp, options.IndentSize)
            .WithChangedOption(FormattingOptions.NewLine, LanguageNames.CSharp, options.NewLine);

        return WriteWithNewLine(Formatter.Format(root, workspace, formatting, cancellationToken), options.NewLine);
    }

    /// <summary>
    /// Roslyn only writes FormattingOptions.NewLine where it changes the spacing: the other line breaks are rewritten
    /// here. Those inside a token (verbatim or raw string) are part of its value and stay as written.
    /// </summary>
    private static string WriteWithNewLine(SyntaxNode root, string newLine)
    {
        var builder = new StringBuilder(root.FullSpan.Length);

        foreach (var token in root.DescendantTokens())
        {
            builder.Append(ReplaceLineBreaks(token.LeadingTrivia.ToFullString(), newLine))
                   .Append(token.Text)
                   .Append(ReplaceLineBreaks(token.TrailingTrivia.ToFullString(), newLine));
        }

        return builder.ToString();
    }

    private static string ReplaceLineBreaks(string trivia, string newLine)
        => trivia.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", newLine, StringComparison.Ordinal);

    /// <summary>
    /// Roslyn keeps "a(); b();" on one line: each statement following another on the same line moves to its own.
    /// A block written on one line ({ a(); b(); }, lambda body) stays as is.
    /// </summary>
    private static SyntaxNode SplitStatements(SyntaxNode root, string newLine)
    {
        var ends = root.DescendantNodes()
            .Where(node => (node is StatementSyntax && node.Parent is BlockSyntax or SwitchSectionSyntax)
                           || (node is MemberDeclarationSyntax && node.Parent is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax or TypeDeclarationSyntax))
            .Where(node => node.Parent is not BlockSyntax block || block.ToString().Contains('\n', StringComparison.Ordinal))
            .Select(node => node.GetFirstToken())
            .Select(first => (First: first, Previous: first.GetPreviousToken()))
            .Where(pair => pair.Previous.IsKind(SyntaxKind.SemicolonToken) || pair.Previous.IsKind(SyntaxKind.CloseBraceToken))
            .Where(pair => !HasLineBreak(pair.Previous.TrailingTrivia) && !HasLineBreak(pair.First.LeadingTrivia))
            .Select(pair => pair.Previous)
            .ToHashSet();

        return ends.Count == 0
            ? root
            : root.ReplaceTokens(ends, (_, token) => token.WithTrailingTrivia(
                token.TrailingTrivia.Reverse().SkipWhile(t => t.IsKind(SyntaxKind.WhitespaceTrivia)).Reverse()
                    .Append(SyntaxFactory.EndOfLine(newLine))));
    }

    private static bool HasLineBreak(SyntaxTriviaList trivia) => trivia.Any(t => t.IsKind(SyntaxKind.EndOfLineTrivia));
}
