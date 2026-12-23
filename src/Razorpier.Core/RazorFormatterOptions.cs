namespace Razorpier.Core;

public enum IndentStyle
{
    Spaces,
    Tabs,
}

public enum EndOfLine
{
    Auto,
    LF,
    CRLF,
}

/// <summary>
/// The kind of Razor file being formatted. It selects whether directive attribute values (<c>@onclick</c>,
/// <c>@bind</c>, ...) are formatted as C#: they are in components, and kept as written in views, where directive
/// attributes do not exist.
/// </summary>
public enum RazorFileKind
{
    /// <summary>A Blazor component (.razor).</summary>
    Component,

    /// <summary>An MVC view or Razor Page (.cshtml).</summary>
    View,
}

public static class RazorFileKinds
{
    public static RazorFileKind? FromPath(string path) =>
        Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".razor" => RazorFileKind.Component,
            ".cshtml" => RazorFileKind.View,
            _ => null,
        };
}

public sealed record RazorFormatterOptions
{
    public int Width { get; init; } = 100;

    /// <summary>
    /// The line width for C# blocks (<c>@code</c>, <c>@functions</c>, <c>@{ }</c>), to match the <c>printWidth</c>
    /// CSharpier uses for the project's .cs files; null uses <see cref="Width"/>. C# expressions in markup lines
    /// (<c>@(...)</c>, attribute values) use <see cref="Width"/>, like the markup around them.
    /// </summary>
    public int? CSharpWidth { get; init; }
    public IndentStyle IndentStyle { get; init; } = IndentStyle.Spaces;
    public int IndentSize { get; init; } = 4;
    public EndOfLine EndOfLine { get; init; } = EndOfLine.Auto;

    /// <summary>Whether Microsoft.AspNetCore.Components.Web is imported for this file (e.g. via _Imports.razor). When false, @on... and element-level @bind... values are kept as written unless the file itself has the @using.</summary>
    public bool ComponentsWebImported { get; init; } = true;

    /// <summary>
    /// Names of elements (case-insensitive) whose content is kept exactly as written, for tag helpers or components
    /// that read their child content. <c>option</c> in views is always kept.
    /// </summary>
    public IReadOnlyCollection<string> PreserveContentElements { get; init; } = [];

    /// <summary>
    /// Class patterns (case-sensitive, <c>*</c> matches any run of characters) for elements whose content is kept
    /// exactly as written, for classes that make whitespace visible, such as Tailwind's <c>whitespace-pre*</c>.
    /// Only classes written literally in the <c>class</c> attribute are matched.
    /// </summary>
    public IReadOnlyCollection<string> PreserveContentClasses { get; init; } = [];

    /// <summary>
    /// Whether text inside inline HTML elements (<c>span</c>, <c>a</c>, <c>strong</c>, <c>code</c>, ...) stays on its
    /// line: no line break is added there (the line breaks already in it are kept), so the rendered text keeps its
    /// spaces, for tests that compare rendered markup as text. The element as a whole can still move to its own line.
    /// </summary>
    public bool KeepInlineText { get; init; }

    /// <summary>
    /// An extra check run on every result that changes the code, after Razorpier's own verification: it receives the
    /// original and the formatted code (both with <c>\n</c> line endings) and the file kind, and returns null to accept
    /// the result or a description of the difference to reject it. A rejected result, or one whose check throws, fails
    /// with <see cref="RazorFormatterErrorKind.ExternalVerification"/> and the original code is kept.
    /// </summary>
    public Func<string, string, RazorFileKind, string?>? Verifier { get; init; }

    internal string ResolveLineEnding(string code)
    {
        if (EndOfLine == EndOfLine.LF)
        {
            return "\n";
        }

        if (EndOfLine == EndOfLine.CRLF)
        {
            return "\r\n";
        }

        var index = code.IndexOf('\n');
        return index > 0 && code[index - 1] == '\r' ? "\r\n" : "\n";
    }
}
