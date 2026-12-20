using Quill.Code.Analysis;
using Quill.Code.Completion;
using Quill.Code.Editing;

namespace Quill.Code;

/// <summary>Editor services for a language, on raw text: completion, diagnostics, hover, signatures and formatting.</summary>
public interface ICodeLanguageService : ICodeCompletion, ICodeDiagnostic, ICodeSignature, ICodeHover, ICodeFormatting
{
    /// <summary>Language of the service (see <see cref="Languages.CodeLanguages"/>).</summary>
    string Language { get; }
}
