namespace Razorpier.Core.Syntax;

internal sealed partial class RazorParser
{
    private static readonly HashSet<string> LineDirectives = new(StringComparer.Ordinal)
    {
        "page",
        "using",
        "inject",
        "model",
        "inherits",
        "implements",
        "layout",
        "namespace",
        "attribute",
        "typeparam",
        "rendermode",
        "preservewhitespace",
        "addTagHelper",
        "removeTagHelper",
        "tagHelperPrefix",
    };

    /// <summary>Line directive names that are not directives of views (an implicit expression there).</summary>
    private static readonly HashSet<string> ViewExpressionWords = new(StringComparer.Ordinal)
    {
        "layout",
        "preservewhitespace",
        "rendermode",
        "typeparam",
    };

    /// <summary>Line directive names that are not directives of components (an implicit expression there).</summary>
    private static readonly HashSet<string> ComponentExpressionWords = new(StringComparer.Ordinal)
    {
        "model",
    };

    /// <summary>Parses a Razor construct at '@' in markup. Returns null (with <c>_pos</c> unchanged) when the '@' is text.</summary>
    private RazorNode? TryParseMarkupTransition()
    {
        var start = _pos;
        if (RazorTransitions.IsEmailAt(_s, start))
        {
            return null;
        }

        var next = Peek(1);
        if (next == '*')
        {
            return ParseRazorComment();
        }

        if (next == '(')
        {
            var end = CSharpScanner.SkipBalanced(_s, start + 1);
            if (end < 0)
            {
                throw Error(start, "Unbalanced parentheses in explicit expression.");
            }

            _pos = end;
            return new ExplicitExpressionNode(start, end, _s[start..end]);
        }

        if (next == '{')
        {
            return ParseCodeBlock();
        }

        var identifierStart = start + 1;
        var identifierEnd = CSharpScanner.ReadIdentifier(_s, identifierStart);
        if (identifierEnd == identifierStart)
        {
            return null;
        }

        var identifier = _s[identifierStart..identifierEnd];
        if (IsControlFlowStart(identifier, identifierEnd))
        {
            _pos = identifierStart;
            return ParseControlFlow(start, hasAt: true);
        }

        if (identifier is "code" or "functions")
        {
            var brace = NextNonWhitespace(identifierEnd);
            if (brace < _s.Length && _s[brace] == '{')
            {
                return ParseCodeDirective(start, identifier, brace);
            }
        }

        if (identifier == "section" && TryParseSection(start, identifierEnd) is { } section)
        {
            return section;
        }

        if (
            LineDirectives.Contains(identifier)
            && _openElements.Count == 0
            && IsAtLineStart(start)
            && (identifierEnd >= _s.Length || IsWhitespace(_s[identifierEnd]))
            && !(identifier == "using" && NextNonSpace(identifierEnd) == '(')
        )
        {
            var lineEnd = IndexOfLineEnd(identifierEnd);
            _pos = lineEnd;
            return new DirectiveNode(start, lineEnd, identifier, _s[start..lineEnd]);
        }

        if (
            LineDirectives.Contains(identifier)
            && !IsAtLineStart(start, allowByteOrderMarks: true)
            && identifierEnd < _s.Length
            && _s[identifierEnd] is ' ' or '\t'
            && !(identifier == "using" && NextNonSpace(identifierEnd) == '(')
            && !(_isView ? ViewExpressionWords : ComponentExpressionWords).Contains(identifier)
        )
        {
            // Razor parses it as a directive here too: it consumes the rest of the line and swallows the line ending, which
            // the formatter does not model in the middle of a line (the output before it would be glued to the next line).
            throw Error(
                start,
                $"The @{identifier} directive is only supported at the start of a line."
            );
        }

        var implicitEnd = CSharpScanner.ScanImplicitExpression(_s, start);
        _pos = implicitEnd;
        return new ImplicitExpressionNode(start, implicitEnd, _s[start..implicitEnd]);
    }

    private RazorCommentNode ParseRazorComment()
    {
        var start = _pos;
        var end = _s.IndexOf("*@", start + 2, StringComparison.Ordinal);
        if (end < 0)
        {
            throw Error(start, "Unterminated Razor comment.");
        }

        _pos = end + 2;
        return new RazorCommentNode(start, _pos, _s[start.._pos]);
    }

    private CodeDirectiveNode ParseCodeDirective(int start, string keyword, int brace)
    {
        var end = CSharpScanner.SkipBalanced(_s, brace);
        if (end < 0)
        {
            throw Error(start, $"Missing closing brace for @{keyword} block.");
        }

        _pos = end;
        return new CodeDirectiveNode(start, end, keyword, _s[(brace + 1)..(end - 1)]);
    }

    private SectionNode? TryParseSection(int start, int identifierEnd)
    {
        if (identifierEnd >= _s.Length || !IsWhitespace(_s[identifierEnd]))
        {
            return null;
        }

        var nameStart = NextNonWhitespace(identifierEnd);
        var nameEnd = CSharpScanner.ReadIdentifier(_s, nameStart);
        if (nameEnd == nameStart)
        {
            return null;
        }

        var brace = NextNonWhitespace(nameEnd);
        if (brace >= _s.Length || _s[brace] != '{')
        {
            return null;
        }

        _pos = brace + 1;
        EnterNesting(start);
        var savedOpenElements = _openElements.ToList();
        _openElements.Clear();
        var children = ParseContent(elementName: null, stopAtBrace: true);
        _openElements.Clear();
        _openElements.AddRange(savedOpenElements);
        ExitNesting();

        if (Peek(0) != '}')
        {
            throw Error(start, "Missing closing brace for @section block.");
        }

        _pos++;
        return new SectionNode(start, _pos, _s[nameStart..nameEnd], children);
    }

    /// <param name="index">The position to test.</param>
    /// <param name="allowByteOrderMarks">Also skip U+FEFF (a repeated byte order mark at the start of a file).</param>
    private bool IsAtLineStart(int index, bool allowByteOrderMarks = false)
    {
        var i = index - 1;
        while (i >= 0 && (_s[i] is ' ' or '\t' || (allowByteOrderMarks && _s[i] == '﻿')))
        {
            i--;
        }

        return i < 0 || _s[i] == '\n';
    }

    private char NextNonSpace(int index)
    {
        while (index < _s.Length && _s[index] is ' ' or '\t')
        {
            index++;
        }

        return index < _s.Length ? _s[index] : '\0';
    }

    private int IndexOfLineEnd(int index)
    {
        var lineEnd = _s.IndexOf('\n', index);
        return lineEnd < 0 ? _s.Length : lineEnd;
    }
}
