using System.Text;
using CSharpier.Core.CSharp;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Razorpier.Core.Syntax;
using CodeFormatterResult = CSharpier.Core.CodeFormatterResult;
using CSharpierEndOfLine = CSharpier.Core.EndOfLine;
using CSharpierIndentStyle = CSharpier.Core.IndentStyle;
using CSharpierOptions = CSharpier.Core.CodeFormatterOptions;

namespace Razorpier.Core.Printing;

/// <summary>A formatted C# expression: one line when possible, and lines for a given remaining width.</summary>
internal sealed record ExpressionLayout(string? Flat, Func<int, IReadOnlyList<string>> Broken);

/// <summary>
/// Formats a markup template (<c>@&lt;p&gt;...&lt;/p&gt;</c>, without the whitespace after it) whose line is indented
/// <paramref name="levels"/> levels and whose <c>@</c> is at <paramref name="column"/>; returns it with its lines after
/// the first at their final column, or null to keep it as written.
/// </summary>
internal delegate string? TemplateFormatter(string template, int levels, int column);

internal sealed class CSharpRegionFormatter(RazorFormatterOptions options)
{
    private const string ClassHeader = "class __RazorpierClass__";
    private const string MethodHeader = "void __RazorpierMethod__()";
    private const string AsyncMethodHeader = "async void __RazorpierMethod__()";
    private const string ExpressionPrefix = "_ = ";
    private const int FlatWidth = 100_000;
    private const int MinimumWidth = 40;

    public IReadOnlyList<string>? FormatMembers(string code, int depth) =>
        FormatRegion(
            $"{ClassHeader}\n{{\n{code}\n}}\n",
            code,
            wrapperDepth: 1,
            depth,
            prefixLines: 2,
            suffixLines: 1
        );

    /// <summary>
    /// Formats C# statements that may contain Razor markup templates; see <see cref="FormatMembersWithTemplates"/>.
    /// Used for <c>@{ }</c> and control-flow bodies.
    /// </summary>
    public IReadOnlyList<string>? FormatStatementsWithTemplates(
        string code,
        int depth,
        TemplateFormatter? formatTemplate = null
    ) => FormatWithTemplates(code, depth, (text, d) => FormatStatements(text, d), formatTemplate);

    /// <summary>
    /// Formats class members that may contain Razor markup templates (<c>@&lt;p&gt;...&lt;/p&gt;</c>), which CSharpier
    /// cannot parse: each template is replaced by a placeholder identifier as wide as its first line, the code is
    /// formatted, and the template is put back. With <paramref name="formatTemplate"/>, each template is formatted as
    /// markup where it lands (see <see cref="TemplateFormatter"/>); a template it declines, or every template when the
    /// placeholder widths do not settle, is put back verbatim, with the lines inside its start tag moved along with
    /// it. A returned line may contain newlines (a multi-line template); the text after each such newline is the
    /// template's own and is at its final column. Returns null (keep the code as written) when a template cannot be
    /// delimited, a placeholder is lost or duplicated, or the result would not format to itself again.
    /// </summary>
    public IReadOnlyList<string>? FormatMembersWithTemplates(
        string code,
        int depth,
        TemplateFormatter? formatTemplate = null
    ) => FormatWithTemplates(code, depth, FormatMembers, formatTemplate);

    private IReadOnlyList<string>? FormatWithTemplates(
        string code,
        int depth,
        Func<string, int, IReadOnlyList<string>?> format,
        TemplateFormatter? formatTemplate
    )
    {
        var templates = CodeTemplates.Find(code);
        if (templates is null)
        {
            return null;
        }

        if (templates.Count == 0)
        {
            return format(code, depth);
        }

        var original = templates.Select(t => FirstLineWidth(code[t.Start..t.End])).ToArray();
        if (formatTemplate is not null)
        {
            // A formatted template's first line sets its placeholder's width, which can move the template: repeat
            // until the widths settle.
            var widths = original;
            for (var attempt = 0; attempt < 3; attempt++)
            {
                if (
                    PlaceTemplates(code, depth, templates, widths, format, formatTemplate)
                    is not { } placed
                )
                {
                    break;
                }

                if (placed.FirstLineWidths.SequenceEqual(widths))
                {
                    return placed.Lines;
                }

                widths = placed.FirstLineWidths;
            }
        }

        return PlaceTemplates(
            code,
            depth,
            templates,
            original,
            format,
            formatTemplate: null
        )?.Lines;
    }

    private static int FirstLineWidth(string text) => text.Split('\n')[0].TrimEnd().Length;

    /// <summary>
    /// Formats <paramref name="code"/> with each template replaced by a placeholder of the given width and puts the
    /// templates back; returns the lines and the width of each placed template's first line.
    /// </summary>
    private (IReadOnlyList<string> Lines, int[] FirstLineWidths)? PlaceTemplates(
        string code,
        int depth,
        IReadOnlyList<(int Start, int End)> templates,
        int[] widths,
        Func<string, int, IReadOnlyList<string>?> format,
        TemplateFormatter? formatTemplate
    )
    {
        var placeholders = new List<string>();
        var replaced = new StringBuilder();
        var position = 0;
        for (var t = 0; t < templates.Count; t++)
        {
            var (start, end) = templates[t];
            var placeholder = Placeholder(t, widths[t]);
            if (IdentifierPositions(code, placeholder).Count > 0)
            {
                return null;
            }

            placeholders.Add(placeholder);
            replaced.Append(code, position, start - position).Append(placeholder);
            position = end;
        }

        replaced.Append(code, position, code.Length - position);
        var lines = format(replaced.ToString(), depth);
        if (
            lines is null
            || format(string.Join("\n", lines), depth) is not { } again
            || !again.SequenceEqual(lines, StringComparer.Ordinal)
        )
        {
            return null;
        }

        var result = lines.ToList();
        var firstLineWidths = new int[templates.Count];
        for (var t = 0; t < templates.Count; t++)
        {
            var placeholder = placeholders[t];
            var found = result
                .Select(
                    (line, index) =>
                        (Index: index, Positions: IdentifierPositions(line, placeholder))
                )
                .Where(match => match.Positions.Count > 0)
                .ToList();
            if (found is not [{ Positions: [var at] } match])
            {
                return null;
            }

            var (start, end) = templates[t];
            var line = result[match.Index];
            var rest = line[(at + placeholder.Length)..];
            if (!SameAfterTemplate(code[start..end], code[end..], rest))
            {
                return null;
            }

            if (code[start..end].EndsWith('\n') && rest.Length > 0)
            {
                // The template ended its line: the code that follows starts a new line, indented like this one.
                rest = IndentString(depth) + line[..(line.Length - line.TrimStart().Length)] + rest;
            }

            var template = code[start..end];
            var formatted =
                formatTemplate is not null && TemplatePosition(line, at, depth) is { } where
                    ? FormatTemplateAt(template, where.Levels, where.Column, formatTemplate)
                    : null;
            if (formatted is not null)
            {
                template = formatted;
            }
            else if (TemplateColumnShift(code, start, line, at, depth) is { } delta)
            {
                // The template moved (CSharpier joined or re-spaced the line it starts on): its start tag's
                // continuation lines move with it, so its attributes stay lined up.
                template = CodeTemplates.ShiftStartTag(template, delta);
            }

            firstLineWidths[t] = FirstLineWidth(template);
            result[match.Index] = line[..at] + template + rest;
        }

        return (result, firstLineWidths);
    }

    private static string? FormatTemplateAt(
        string template,
        int levels,
        int column,
        TemplateFormatter formatTemplate
    )
    {
        var (core, tail) = CodeTemplates.SplitTail(template);
        return formatTemplate(core, levels, column) is { } formatted ? formatted + tail : null;
    }

    /// <summary>
    /// Where a template placed at <paramref name="at"/> in output <paramref name="line"/> starts: the indentation
    /// levels of its line (the code's <paramref name="depth"/> plus the line's own, unless an earlier multi-line
    /// template on the line put a newline before it, after which the text is at its final column) and the column of
    /// its <c>@</c>. Null when the indentation is not whole levels or a tab follows it.
    /// </summary>
    private (int Levels, int Column)? TemplatePosition(string line, int at, int depth)
    {
        var segmentStart = at == 0 ? 0 : line.LastIndexOf('\n', at - 1) + 1;
        var leading = 0;
        while (segmentStart + leading < at && line[segmentStart + leading] is ' ' or '\t')
        {
            leading++;
        }

        if (line.AsSpan(segmentStart + leading, at - segmentStart - leading).Contains('\t'))
        {
            return null;
        }

        var indentation =
            (segmentStart == 0 ? IndentString(depth) : "") + line.Substring(segmentStart, leading);
        int levels;
        if (options.IndentStyle == IndentStyle.Tabs)
        {
            if (indentation.Any(c => c != '\t'))
            {
                return null;
            }

            levels = indentation.Length;
        }
        else
        {
            if (indentation.Any(c => c != ' ') || indentation.Length % options.IndentSize != 0)
            {
                return null;
            }

            levels = indentation.Length / options.IndentSize;
        }

        return (levels, levels * options.IndentSize + at - segmentStart - leading);
    }

    /// <summary>
    /// How many columns the template at <paramref name="start"/> in <paramref name="code"/> moves to start at
    /// <paramref name="at"/> in output <paramref name="line"/> (relative to <paramref name="depth"/> unless an earlier
    /// multi-line template on that line put a newline before it), or null when either column is unknown: the template
    /// starts on the first line of the code, or tabs are involved.
    /// </summary>
    private int? TemplateColumnShift(string code, int start, string line, int at, int depth)
    {
        if (options.IndentStyle == IndentStyle.Tabs || start == 0)
        {
            return null;
        }

        var inputLineStart = code.LastIndexOf('\n', start - 1) + 1;
        if (
            inputLineStart == 0
            || code.AsSpan(inputLineStart, start - inputLineStart).Contains('\t')
        )
        {
            return null;
        }

        var outputLineStart = at == 0 ? 0 : line.LastIndexOf('\n', at - 1) + 1;
        if (line.AsSpan(outputLineStart, at - outputLineStart).Contains('\t'))
        {
            return null;
        }

        var outputColumn =
            (outputLineStart == 0 ? IndentString(depth).Length : 0) + at - outputLineStart;
        return outputColumn - (start - inputLineStart);
    }

    /// <summary>
    /// Whether the text that follows a template in the output (<paramref name="outputRest"/>) starts like the text that
    /// followed it in the input: the same whitespace run and next character, or, when the template ends its line, just
    /// the same next character (the next line's indentation is ordinary code whitespace).
    /// </summary>
    private static bool SameAfterTemplate(string template, string inputRest, string outputRest)
    {
        if (template.EndsWith('\n'))
        {
            return NextCharacter(inputRest) == NextCharacter(outputRest);
        }

        static string Lead(string text) => text[..(text.Length - text.TrimStart().Length)];
        return Lead(inputRest) == Lead(outputRest)
            && NextCharacter(inputRest) == NextCharacter(outputRest);
    }

    private static char NextCharacter(string text) =>
        text.TrimStart() is { Length: > 0 } trimmed ? trimmed[0] : '\0';

    /// <summary>A placeholder identifier for template <paramref name="index"/>, padded with '_' to <paramref name="width"/>.</summary>
    private static string Placeholder(int index, int width)
    {
        var name = $"__RazorpierTemplate{index}__";
        if (name.Length > width)
        {
            name = $"__R{index}_";
        }

        return name.PadRight(width, '_');
    }

    /// <summary>Where <paramref name="identifier"/> occurs in <paramref name="text"/> as a whole identifier.</summary>
    private static List<int> IdentifierPositions(string text, string identifier)
    {
        var positions = new List<int>();
        var index = text.IndexOf(identifier, StringComparison.Ordinal);
        while (index >= 0)
        {
            var end = index + identifier.Length;
            if (
                (index == 0 || !CSharpScanner.IsIdentifierPart(text[index - 1]))
                && (end == text.Length || !CSharpScanner.IsIdentifierPart(text[end]))
            )
            {
                positions.Add(index);
            }

            index = text.IndexOf(identifier, index + 1, StringComparison.Ordinal);
        }

        return positions;
    }

    public IReadOnlyList<string>? FormatStatements(string code, int depth) =>
        FormatRegion(
            $"{ClassHeader}\n{{\n{MethodHeader}\n{{\n{code}\n}}\n}}\n",
            code,
            wrapperDepth: 2,
            depth,
            prefixLines: 4,
            suffixLines: 2
        );

    /// <summary>
    /// Formats one C# expression, or returns null when it must be kept as written (syntax errors, more than one
    /// statement, multi-line tokens, blank code). Results are reused for the same code: a view repeats expressions
    /// such as <c>Model.Name</c> or <c>Localizer["..."]</c>, and each costs several C# parses.
    /// </summary>
    public ExpressionLayout? FormatExpression(string code)
    {
        if (!_expressions.TryGetValue(code, out var layout))
        {
            layout = IsPlainMemberChain(code)
                ? PlainMemberChain(code)
                : FormatExpressionWithoutShortcut(code);
            _expressions[code] = layout;
        }

        return layout;
    }

    private readonly Dictionary<string, ExpressionLayout?> _expressions = new(
        StringComparer.Ordinal
    );

    /// <summary>
    /// Whether <paramref name="code"/> is identifiers joined by dots (<c>Model.Customer.Name</c>), each made of ASCII
    /// letters, digits and underscores and none a C# keyword, reserved or contextual. Such an expression is valid, a
    /// single expression, and printed by CSharpier exactly as written on one line, so its flat form needs no parse.
    /// </summary>
    internal static bool IsPlainMemberChain(string code)
    {
        var start = 0;
        while (true)
        {
            var end = start;
            while (end < code.Length && (char.IsAsciiLetterOrDigit(code[end]) || code[end] == '_'))
            {
                end++;
            }

            if (end == start || char.IsAsciiDigit(code[start]))
            {
                return false;
            }

            var name = code[start..end];
            if (
                SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None
                || SyntaxFacts.GetContextualKeywordKind(name) != SyntaxKind.None
            )
            {
                return false;
            }

            if (end == code.Length)
            {
                return true;
            }

            if (code[end] != '.')
            {
                return false;
            }

            start = end + 1;
        }
    }

    // The flat form is the code itself; a broken form (only asked for when the code does not fit) still comes from
    // CSharpier, so the layout is the same as FormatExpressionWithoutShortcut's.
    private ExpressionLayout PlainMemberChain(string code) =>
        new(code, remaining =>
            FormatExpressionLines(ParseExpression(code), BrokenWidth(remaining)) ?? [code]
        );

    private int BrokenWidth(int remaining) =>
        Math.Max(MinimumWidth, remaining + ExpressionPrefix.Length) + 2 * options.IndentSize;

    /// <summary><see cref="FormatExpression"/> without the plain member chain shortcut or reuse.</summary>
    internal ExpressionLayout? FormatExpressionWithoutShortcut(string code)
    {
        if (string.IsNullOrWhiteSpace(code) || ContainsMultiLineToken(code))
        {
            return null;
        }

        // One parse both checks the code and is what CSharpier formats for the flat form.
        var tree = ParseExpression(code);
        if (!IsSingleExpressionStatement(tree))
        {
            return null;
        }

        var flatLines = FormatExpressionLines(tree, FlatWidth);
        if (flatLines is null)
        {
            return null;
        }

        var flat = flatLines.Count == 1 ? flatLines[0] : null;
        return new ExpressionLayout(flat, remaining =>
            FormatExpressionLines(ParseExpression(code), BrokenWidth(remaining)) ?? flatLines
        );
    }

    /// <summary>Whether <paramref name="code"/> contains a block comment that spans lines.</summary>
    public static bool ContainsMultiLineComment(string code)
    {
        foreach (var token in SyntaxFactory.ParseTokens(code))
        {
            foreach (var trivia in token.LeadingTrivia.Concat(token.TrailingTrivia))
            {
                if (
                    trivia.IsKind(SyntaxKind.MultiLineCommentTrivia)
                    && trivia.ToString().Contains((char)10)
                )
                {
                    return true;
                }
            }
        }

        return false;
    }

    public static bool ContainsMultiLineToken(string code)
    {
        foreach (var token in SyntaxFactory.ParseTokens(code))
        {
            if (token.Text.Contains('\n'))
            {
                return true;
            }
        }

        return false;
    }

    private static string WrapExpression(string code) =>
        $"{ClassHeader}\n{{\n{AsyncMethodHeader}\n{{\n{ExpressionPrefix}{code}\n;\n}}\n}}\n";

    private static SyntaxTree ParseExpression(string code) =>
        CSharpSyntaxTree.ParseText(WrapExpression(code));

    private static bool IsSingleExpressionStatement(SyntaxTree tree)
    {
        if (
            tree.GetDiagnostics().Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
        )
        {
            return false;
        }

        // Reject code that closes the wrapper and adds members: the only member must be the wrapper method.
        if (
            tree.GetCompilationUnitRoot().Members
            is not [ClassDeclarationSyntax { Members: [MethodDeclarationSyntax method] }]
        )
        {
            return false;
        }

        return method.Body
            is {
                Statements: [
                    ExpressionStatementSyntax
                    {
                        Expression: AssignmentExpressionSyntax
                        {
                            Left: IdentifierNameSyntax { Identifier.Text: "_" }
                        }
                    },
                ]
            };
    }

    private List<string>? FormatExpressionLines(SyntaxTree tree, int width)
    {
        var lines = Unwrap(
            CSharpFormatter.Format(tree, CSharpierOptionsFor(width)),
            wrapperDepth: 2,
            prefixLines: 4,
            suffixLines: 2
        );
        if (
            lines is null
            || lines.Count == 0
            || !lines[0].StartsWith(ExpressionPrefix, StringComparison.Ordinal)
            || !lines[^1].EndsWith(';')
        )
        {
            return null;
        }

        var result = lines.ToList();
        result[0] = result[0][ExpressionPrefix.Length..];
        result[^1] = result[^1][..^1];
        return result;
    }

    private IReadOnlyList<string>? FormatRegion(
        string wrapped,
        string code,
        int wrapperDepth,
        int depth,
        int prefixLines,
        int suffixLines
    )
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return [];
        }

        if (ContainsMultiLineToken(code))
        {
            return null;
        }

        var width = Math.Max(
            MinimumWidth,
            (options.CSharpWidth ?? options.Width) - (depth - wrapperDepth) * options.IndentSize
        );
        return FormatWrapped(wrapped, wrapperDepth, width, prefixLines, suffixLines);
    }

    private IReadOnlyList<string>? FormatWrapped(
        string wrapped,
        int wrapperDepth,
        int width,
        int prefixLines,
        int suffixLines
    ) =>
        Unwrap(
            CSharpFormatter.Format(wrapped, CSharpierOptionsFor(width)),
            wrapperDepth,
            prefixLines,
            suffixLines
        );

    private CSharpierOptions CSharpierOptionsFor(int width) =>
        new()
        {
            Width = width,
            IndentStyle =
                options.IndentStyle == IndentStyle.Tabs
                    ? CSharpierIndentStyle.Tabs
                    : CSharpierIndentStyle.Spaces,
            IndentSize = options.IndentSize,
            EndOfLine = CSharpierEndOfLine.LF,
        };

    /// <summary>The formatted lines inside the wrapper, dedented, or null when CSharpier failed or lost the wrapper.</summary>
    private IReadOnlyList<string>? Unwrap(
        CodeFormatterResult result,
        int wrapperDepth,
        int prefixLines,
        int suffixLines
    )
    {
        if (result.ErrorDiagnostics.Any())
        {
            return null;
        }

        var lines = result.Code.Replace("\r\n", "\n").TrimEnd('\n').Split('\n');
        if (lines.Length < prefixLines + suffixLines || lines[0] != ClassHeader)
        {
            return null;
        }

        return lines[prefixLines..^suffixLines].Select(line => Dedent(line, wrapperDepth)).ToList();
    }

    private string IndentString(int levels) =>
        options.IndentStyle == IndentStyle.Tabs
            ? new string((char)9, levels)
            : new string((char)32, levels * options.IndentSize);

    private string Dedent(string line, int levels)
    {
        var remove = 0;
        if (options.IndentStyle == IndentStyle.Tabs)
        {
            while (remove < levels && remove < line.Length && line[remove] == '\t')
            {
                remove++;
            }
        }
        else
        {
            var max = levels * options.IndentSize;
            while (remove < max && remove < line.Length && line[remove] == ' ')
            {
                remove++;
            }
        }

        return line[remove..];
    }
}
