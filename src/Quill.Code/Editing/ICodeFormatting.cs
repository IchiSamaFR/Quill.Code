namespace Quill.Code.Editing;

/// <summary>Document formatting: indentation, line breaks and spacing of a whole text.</summary>
public interface ICodeFormatting
{
    /// <summary>
    /// <paramref name="code"/> reformatted; comments, strings and identifiers are kept as written.
    /// Text the language cannot read is returned with its unreadable parts untouched.
    /// </summary>
    /// <param name="code">Text to format.</param>
    /// <param name="options">Indentation and line break (<see cref="CodeEditingOptions.IndentUnit"/>, <see cref="CodeEditingOptions.NewLine"/>); defaults if null.</param>
    /// <param name="cancellationToken">Cancels the formatting.</param>
    Task<string> FormatAsync(string code, CodeEditingOptions? options = null, CancellationToken cancellationToken = default);
}
