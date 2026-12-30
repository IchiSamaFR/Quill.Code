using Quill.Code.Demo.Editing;
using Quill.Code.Editing;

namespace Quill.Code.Demo;

/// <summary>Formatting of the whole text: the same call for SQL, in any dialect, and LINQ.</summary>
public partial class MainWindow
{
    /// <summary>\n: the line break of the editor text, see <see cref="EditorText"/>.</summary>
    private static readonly CodeEditingOptions FormattingOptions = new() { IndentSize = 4, NewLine = "\n" };

    private async Task FormatAsync()
    {
        if (_service is not { } service)
            return;

        var text = EditorText.GetText(Editor);
        string formatted;
        try
        {
            formatted = await service.FormatAsync(text, FormattingOptions);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or OperationCanceledException)
        {
            MessagesBox.Text = $"Formatting failed: {ex.Message}";
            return;
        }

        // Another scenario or a keystroke in the meantime: the result is that of an old text.
        if (!ReferenceEquals(service, _service) || formatted == text || EditorText.GetText(Editor) != text)
            return;

        LoadText(formatted, EditorText.MapOffset(text, EditorText.GetCaretOffset(Editor), formatted));
    }
}
