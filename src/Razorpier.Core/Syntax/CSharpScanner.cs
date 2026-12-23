namespace Razorpier.Core.Syntax;

internal static class CSharpScanner
{
    public static bool IsIdentifierStart(char c) => char.IsLetter(c) || c == '_';

    public static bool IsIdentifierPart(char c) => char.IsLetterOrDigit(c) || c == '_';

    public static int ReadIdentifier(string s, int i)
    {
        if (i >= s.Length || !IsIdentifierStart(s[i]))
        {
            return i;
        }

        i++;
        while (i < s.Length && IsIdentifierPart(s[i]))
        {
            i++;
        }

        return i;
    }

    public static int SkipBalanced(string s, int open)
    {
        var stack = new Stack<char>();
        var i = open;
        while (i < s.Length)
        {
            var c = s[i];
            switch (c)
            {
                case '(':
                    stack.Push(')');
                    i++;
                    break;
                case '[':
                    stack.Push(']');
                    i++;
                    break;
                case '{':
                    stack.Push('}');
                    i++;
                    break;
                case ')' or ']' or '}':
                    if (stack.Count == 0 || stack.Pop() != c)
                    {
                        return -1;
                    }

                    i++;
                    if (stack.Count == 0)
                    {
                        return i;
                    }

                    break;
                case '@' when TrySkipTemplate(s, i) is > 0 and var templateEnd:
                    i = templateEnd;
                    break;
                case '"' or '\'' or '@' or '$':
                    var end = TrySkipLiteral(s, i);
                    if (end < 0)
                    {
                        return -1;
                    }

                    i = end;
                    break;
                case '/' when i + 1 < s.Length && s[i + 1] == '/':
                    i = s.IndexOf('\n', i);
                    if (i < 0)
                    {
                        return -1;
                    }

                    break;
                case '/' when i + 1 < s.Length && s[i + 1] == '*':
                    var close = s.IndexOf("*/", i + 2, StringComparison.Ordinal);
                    if (close < 0)
                    {
                        return -1;
                    }

                    i = close + 2;
                    break;
                default:
                    i++;
                    break;
            }
        }

        return -1;
    }

    /// <summary>
    /// Returns the end of the markup template (<c>@&lt;p&gt;...&lt;/p&gt;</c>) starting at <paramref name="i"/>, or -1 when
    /// there is none. Its text (a quote or apostrophe, a line break inside an attribute value) is markup, not C#, so
    /// scanners skip it whole.
    /// </summary>
    public static int TrySkipTemplate(string s, int i) =>
        i + 2 < s.Length && s[i] == '@' && s[i + 1] == '<' && char.IsLetter(s[i + 2])
            ? RazorParser.TryParseClosedElementEnd(s, i + 1) is > 0 and var end
                ? end
                : -1
            : -1;

    public static int TrySkipLiteral(string s, int i)
    {
        var j = i;
        var interpolated = false;
        var verbatim = false;
        while (j < s.Length && s[j] is '$' or '@')
        {
            if (s[j] == '$')
            {
                interpolated = true;
            }
            else
            {
                verbatim = true;
            }

            j++;
        }

        if (j >= s.Length)
        {
            return i + 1;
        }

        if (s[j] == '\'')
        {
            return j == i ? SkipCharLiteral(s, i) : i + 1;
        }

        if (s[j] != '"')
        {
            return i + 1;
        }

        var quotes = CountRun(s, j, '"');
        if (quotes >= 3 && !verbatim)
        {
            return SkipRawString(s, j, quotes);
        }

        return verbatim
            ? SkipVerbatimString(s, j + 1, interpolated)
            : SkipRegularString(s, j + 1, interpolated);
    }

    public static int ScanImplicitExpression(string s, int at)
    {
        var i = at + 1;
        var identifierEnd = ReadIdentifier(s, i);
        if (identifierEnd == i)
        {
            return at + 1;
        }

        if (
            s.AsSpan(i, identifierEnd - i).SequenceEqual("await")
            && identifierEnd < s.Length
            && s[identifierEnd] == ' '
        )
        {
            var afterSpace = identifierEnd + 1;
            var nextEnd = ReadIdentifier(s, afterSpace);
            if (nextEnd > afterSpace)
            {
                identifierEnd = nextEnd;
            }
        }

        i = identifierEnd;
        while (i < s.Length)
        {
            var c = s[i];
            if (c is '(' or '[')
            {
                var end = SkipBalanced(s, i);
                if (end < 0)
                {
                    return i;
                }

                i = end;
                continue;
            }

            if (c == '.' && i + 1 < s.Length && IsIdentifierStart(s[i + 1]))
            {
                i = ReadIdentifier(s, i + 1);
                continue;
            }

            if (
                c is '?' or '!'
                && i + 2 < s.Length
                && s[i + 1] == '.'
                && IsIdentifierStart(s[i + 2])
            )
            {
                i = ReadIdentifier(s, i + 2);
                continue;
            }

            if (c == '?' && i + 1 < s.Length && s[i + 1] == '[')
            {
                var end = SkipBalanced(s, i + 1);
                if (end < 0)
                {
                    return i;
                }

                i = end;
                continue;
            }

            break;
        }

        return i;
    }

    private static int SkipCharLiteral(string s, int i)
    {
        if (i + 2 < s.Length && s[i + 1] != '\\' && s[i + 2] == '\'')
        {
            return i + 3;
        }

        if (i + 1 < s.Length && s[i + 1] == '\\')
        {
            for (var j = i + 2; j < s.Length && j <= i + 10; j++)
            {
                if (s[j] == '\'' && j > i + 2)
                {
                    return j + 1;
                }

                if (s[j] == '\n')
                {
                    break;
                }
            }
        }

        return i + 1;
    }

    private static int SkipRegularString(string s, int i, bool interpolated)
    {
        while (i < s.Length)
        {
            var c = s[i];
            if (c == '\\')
            {
                i += 2;
                continue;
            }

            if (c == '"')
            {
                return i + 1;
            }

            if (c == '\n')
            {
                return -1;
            }

            if (interpolated && c == '{')
            {
                if (i + 1 < s.Length && s[i + 1] == '{')
                {
                    i += 2;
                    continue;
                }

                var end = SkipBalanced(s, i);
                if (end < 0)
                {
                    return -1;
                }

                i = end;
                continue;
            }

            i++;
        }

        return -1;
    }

    private static int SkipVerbatimString(string s, int i, bool interpolated)
    {
        while (i < s.Length)
        {
            var c = s[i];
            if (c == '"')
            {
                if (i + 1 < s.Length && s[i + 1] == '"')
                {
                    i += 2;
                    continue;
                }

                return i + 1;
            }

            if (interpolated && c == '{')
            {
                if (i + 1 < s.Length && s[i + 1] == '{')
                {
                    i += 2;
                    continue;
                }

                var end = SkipBalanced(s, i);
                if (end < 0)
                {
                    return -1;
                }

                i = end;
                continue;
            }

            i++;
        }

        return -1;
    }

    private static int SkipRawString(string s, int start, int quoteCount)
    {
        var i = start + quoteCount;
        while (i < s.Length)
        {
            if (s[i] == '"')
            {
                var run = CountRun(s, i, '"');
                if (run >= quoteCount)
                {
                    return i + run;
                }

                i += run;
            }
            else
            {
                i++;
            }
        }

        return -1;
    }

    private static int CountRun(string s, int i, char c)
    {
        var n = 0;
        while (i + n < s.Length && s[i + n] == c)
        {
            n++;
        }

        return n;
    }
}
