using System.Text;

namespace Razorpier.Core.Syntax;

/// <summary>Razor markup templates (<c>@&lt;p&gt;...&lt;/p&gt;</c>, <c>@&lt;text&gt;...&lt;/text&gt;</c>) inside C# code.</summary>
internal static class CodeTemplates
{
    /// <summary>
    /// Returns the source ranges of the templates in <paramref name="code"/> (each with the whitespace that follows
    /// it up to and including the first newline), skipping C# strings, characters and comments, or null when a template (or a literal or comment) does not
    /// end where it can be found exactly.
    /// </summary>
    public static IReadOnlyList<(int Start, int End)>? Find(string code)
    {
        var templates = new List<(int Start, int End)>();
        var i = 0;
        while (i < code.Length)
        {
            var c = code[i];
            if (c == '@' && i + 2 < code.Length && code[i + 1] == '<' && char.IsLetter(code[i + 2]))
            {
                var end = RazorParser.TryParseClosedElementEnd(code, i + 1);
                if (end < 0)
                {
                    return null;
                }

                // Razor emits the whitespace after the end tag, up to and including the first newline, as markup,
                // so the template owns that whitespace; it is kept and compared verbatim.
                while (end < code.Length && RazorParser.IsWhitespace(code[end]))
                {
                    end++;
                    if (code[end - 1] == '\n')
                    {
                        break;
                    }
                }

                templates.Add((i, end));
                i = end;
                continue;
            }

            if (c == '/' && i + 1 < code.Length && code[i + 1] == '/')
            {
                var lineEnd = code.IndexOf('\n', i);
                i = lineEnd < 0 ? code.Length : lineEnd;
                continue;
            }

            if (c == '/' && i + 1 < code.Length && code[i + 1] == '*')
            {
                var close = code.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (close < 0)
                {
                    return null;
                }

                i = close + 2;
                continue;
            }

            if (c is '"' or '\'' or '@' or '$')
            {
                var end = CSharpScanner.TrySkipLiteral(code, i);
                if (end < 0)
                {
                    return null;
                }

                i = Math.Max(end, i + 1);
                continue;
            }

            i++;
        }

        return templates;
    }

    /// <summary>
    /// Splits a template found by <see cref="Find"/> into the template itself (from <c>@&lt;</c> to the end of its end
    /// tag) and the whitespace after it that the template owns.
    /// </summary>
    public static (string Template, string Tail) SplitTail(string template)
    {
        var end = template.Length;
        while (end > 0 && RazorParser.IsWhitespace(template[end - 1]))
        {
            end--;
        }

        return (template[..end], template[end..]);
    }

    /// <summary>
    /// The line starts inside the root start tag of <paramref name="template"/> (text starting with <c>@&lt;</c>), between
    /// attributes, where the indentation is layout only: Blazor does not emit it and in views it is whitespace inside a
    /// tag. Blank lines are left out. Returns null when the tag cannot be parsed, is kept verbatim, or a line inside it
    /// starts within an attribute or is indented with a tab.
    /// </summary>
    public static IReadOnlyList<int>? StartTagLineStarts(string template)
    {
        var element = template.StartsWith("@<", StringComparison.Ordinal)
            ? RazorParser.TryParseClosedElement(template, 1)
            : null;
        if (element is null || element.StartTagEnd < 0 || element.HasVerbatimStartTag)
        {
            return null;
        }

        var starts = new List<int>();
        for (
            var newline = template.IndexOf('\n');
            newline >= 0 && newline < element.StartTagEnd;
            newline = template.IndexOf('\n', newline + 1)
        )
        {
            var lineStart = newline + 1;
            if (
                element.Attributes.Any(attribute =>
                    attribute.Start < lineStart && lineStart < attribute.End
                )
            )
            {
                return null;
            }

            var text = lineStart;
            while (text < template.Length && template[text] == ' ')
            {
                text++;
            }

            if (text < template.Length && template[text] is '\t' or '\f')
            {
                return null;
            }

            if (text < template.Length && template[text] is not ('\r' or '\n'))
            {
                starts.Add(lineStart);
            }
        }

        return starts;
    }

    /// <summary>
    /// Moves the lines inside the root start tag of <paramref name="template"/> by <paramref name="delta"/> columns (see
    /// <see cref="StartTagLineStarts"/>), so its attributes stay lined up when the template itself moves. A line never
    /// moves left of column 0. Returns the template unchanged when its start tag lines cannot be moved.
    /// </summary>
    public static string ShiftStartTag(string template, int delta) =>
        delta == 0 ? template : ReindentStartTag(template, width => Math.Max(0, width + delta));

    /// <summary>The template with no indentation on the lines inside its root start tag, for comparing layouts.</summary>
    public static string NormalizeStartTag(string template) => ReindentStartTag(template, _ => 0);

    private static string ReindentStartTag(string template, Func<int, int> newWidth)
    {
        if (StartTagLineStarts(template) is not { Count: > 0 } starts)
        {
            return template;
        }

        var result = new StringBuilder(template.Length);
        var position = 0;
        foreach (var lineStart in starts)
        {
            var text = lineStart;
            while (template[text] == ' ')
            {
                text++;
            }

            result
                .Append(template, position, lineStart - position)
                .Append(' ', newWidth(text - lineStart));
            position = text;
        }

        return result.Append(template, position, template.Length - position).ToString();
    }
}
