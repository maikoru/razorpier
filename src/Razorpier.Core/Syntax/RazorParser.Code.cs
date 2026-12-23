using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Razorpier.Core.Syntax;

internal sealed partial class RazorParser
{
    private static readonly HashSet<string> FlowKeywords = new(StringComparer.Ordinal)
    {
        "if",
        "foreach",
        "for",
        "while",
        "lock",
        "switch",
        "using",
        "try",
        "do",
    };

    private bool IsControlFlowStart(string identifier, int identifierEnd)
    {
        if (!FlowKeywords.Contains(identifier))
        {
            return false;
        }

        var next = NextNonWhitespace(identifierEnd);
        if (next >= _s.Length)
        {
            return false;
        }

        return _s[next] == (identifier is "try" or "do" ? '{' : '(');
    }

    /// <summary><c>_pos</c> is at the keyword; <paramref name="start"/> is the node start (the '@' if present).</summary>
    private RazorNode ParseControlFlow(int start, bool hasAt)
    {
        var keywordEnd = CSharpScanner.ReadIdentifier(_s, _pos);
        var keyword = _s[_pos..keywordEnd];
        _pos = keywordEnd;
        if (keyword == "do")
        {
            return ParseDoWhile(start, hasAt);
        }

        var clauses = new List<ControlFlowClause> { ParseClause(keyword) };

        if (keyword is "if" or "try")
        {
            while (true)
            {
                var save = _pos;
                SkipWhitespace();
                var wordEnd = CSharpScanner.ReadIdentifier(_s, _pos);
                var word = _s[_pos..wordEnd];
                if (keyword == "if" && word == "else")
                {
                    _pos = wordEnd;
                    var afterElse = _pos;
                    SkipWhitespace();
                    var ifEnd = CSharpScanner.ReadIdentifier(_s, _pos);
                    if (_s[_pos..ifEnd] == "if")
                    {
                        _pos = ifEnd;
                        clauses.Add(ParseClause("else if"));
                        continue;
                    }

                    _pos = afterElse;
                    clauses.Add(ParseClause("else"));
                    break;
                }

                if (keyword == "try" && word is "catch" or "finally")
                {
                    _pos = wordEnd;
                    clauses.Add(ParseClause(word));
                    if (word == "finally")
                    {
                        break;
                    }

                    continue;
                }

                _pos = save;
                break;
            }
        }

        return new ControlFlowNode(start, _pos, hasAt, clauses);
    }

    /// <summary><c>_pos</c> is just after the keyword.</summary>
    private ControlFlowClause ParseClause(string keyword)
    {
        var headerStart = _pos;
        SkipWhitespace();
        if (Peek(0) == '(')
        {
            _pos = SkipBalancedOrThrow(_pos);
            var afterParen = _pos;
            SkipWhitespace();
            var wordEnd = CSharpScanner.ReadIdentifier(_s, _pos);
            if (keyword == "catch" && _s[_pos..wordEnd] == "when")
            {
                _pos = wordEnd;
                SkipWhitespace();
                if (Peek(0) != '(')
                {
                    throw Error(_pos, "Expected '(' after 'when'.");
                }

                _pos = SkipBalancedOrThrow(_pos);
            }
            else
            {
                _pos = afterParen;
            }
        }

        // Comments before the '{' (for (...) // note) belong to the header, which the printer ends with a line break.
        var commentsEnd = SkipCommentsAndWhitespace(_pos, out var lastCommentEnd);
        if (commentsEnd < _s.Length && _s[commentsEnd] == '{' && lastCommentEnd > _pos)
        {
            _pos = lastCommentEnd;
        }

        var header = _s[headerStart.._pos].Trim();
        SkipWhitespace();
        if (Peek(0) != '{')
        {
            throw Error(_pos, $"Expected '{{' after '{keyword}'.");
        }

        _pos++;
        var body = ParseCodeContent(allowSwitchLabels: keyword == "switch");
        return new ControlFlowClause(keyword, header, body);
    }

    /// <summary><c>_pos</c> is just after <c>do</c>: parses the body, then <c>while (condition)</c> and an optional <c>;</c>.</summary>
    private ControlFlowNode ParseDoWhile(int start, bool hasAt)
    {
        var clause = ParseClause("do");
        SkipWhitespace();
        var wordEnd = CSharpScanner.ReadIdentifier(_s, _pos);
        if (_s[_pos..wordEnd] != "while")
        {
            throw Error(_pos, "Expected 'while' after 'do' block.");
        }

        _pos = wordEnd;
        SkipWhitespace();
        var conditionStart = _pos;
        ExpectAndSkipBalanced('(', "while");
        var condition = _s[conditionStart.._pos];
        // Razor consumes an optional ';' only immediately after the condition's ')'.
        var hasSemicolon = Peek(0) == ';';
        if (hasSemicolon)
        {
            _pos++;
        }

        return new ControlFlowNode(
            start,
            _pos,
            hasAt,
            [clause],
            new DoWhileTail(condition, hasSemicolon)
        );
    }

    /// <summary><c>_pos</c> is at '@' and the next char is '{'.</summary>
    private CodeBlockNode ParseCodeBlock()
    {
        var start = _pos;
        _pos += 2;
        var items = ParseCodeContent();
        return new CodeBlockNode(start, _pos, items);
    }

    /// <summary><c>_pos</c> is just after '{'. Returns with <c>_pos</c> just after the matching '}'.</summary>
    private List<RazorNode> ParseCodeContent(bool allowSwitchLabels = false)
    {
        EnterNesting(_pos);
        var savedOpenElements = _openElements.ToList();
        _openElements.Clear();
        try
        {
            var items = new List<RazorNode>();
            while (true)
            {
                SkipWhitespace();
                if (_pos >= _s.Length)
                {
                    throw Error(_pos, "Missing closing '}' for code block.");
                }

                var c = _s[_pos];
                var start = _pos;
                if (c == '}')
                {
                    _pos++;
                    return items;
                }

                if (allowSwitchLabels && TryParseSwitchLabel() is { } label)
                {
                    items.Add(label);
                    continue;
                }

                if (c == '{')
                {
                    _pos++;
                    var inner = ParseCodeContent();
                    items.Add(new BlockNode(start, _pos, inner));
                    continue;
                }

                if (c == '<' && char.IsLetter(Peek(1)))
                {
                    var element = TryParseElement();
                    if (element is not null)
                    {
                        items.Add(element);
                        continue;
                    }

                    _pos = start;
                }

                if (c == '@')
                {
                    if (Peek(1) == ':')
                    {
                        var lineEnd = IndexOfLineEnd(_pos);
                        _pos = lineEnd;
                        items.Add(new MarkupLineNode(start, lineEnd, _s[start..lineEnd]));
                        continue;
                    }

                    if (Peek(1) == '*')
                    {
                        items.Add(ParseRazorComment());
                        continue;
                    }

                    if (Peek(1) == '{')
                    {
                        items.Add(ParseCodeBlock());
                        continue;
                    }

                    var atIdentifierEnd = CSharpScanner.ReadIdentifier(_s, _pos + 1);
                    if (IsControlFlowStart(_s[(_pos + 1)..atIdentifierEnd], atIdentifierEnd))
                    {
                        _pos++;
                        items.Add(ParseControlFlow(start, hasAt: true));
                        continue;
                    }
                }
                else
                {
                    var identifierEnd = CSharpScanner.ReadIdentifier(_s, _pos);
                    if (
                        identifierEnd > _pos
                        && IsControlFlowStart(_s[_pos..identifierEnd], identifierEnd)
                    )
                    {
                        items.Add(
                            HasBracedBody(identifierEnd)
                                ? ParseControlFlow(start, hasAt: false)
                                : ParseBracelessStatement()
                        );
                        continue;
                    }
                }

                if (c == '/' && Peek(1) == '/')
                {
                    var lineEnd = IndexOfLineEnd(_pos);
                    var text = _s[start..lineEnd].TrimEnd();
                    _pos = lineEnd;
                    items.Add(new CSharpStatementNode(start, start + text.Length, text));
                    continue;
                }

                if (c == '/' && Peek(1) == '*')
                {
                    var close = _s.IndexOf("*/", _pos + 2, StringComparison.Ordinal);
                    if (close < 0)
                    {
                        throw Error(start, "Unterminated comment.");
                    }

                    _pos = close + 2;
                    items.Add(new CSharpStatementNode(start, _pos, _s[start.._pos]));
                    continue;
                }

                items.Add(ParseStatement());
            }
        }
        finally
        {
            _openElements.Clear();
            _openElements.AddRange(savedOpenElements);
            ExitNesting();
        }
    }

    /// <summary>At statement start inside a switch body: parses <c>case ...:</c> or <c>default:</c>, else returns null.</summary>
    private SwitchLabelNode? TryParseSwitchLabel()
    {
        var start = _pos;
        var wordEnd = CSharpScanner.ReadIdentifier(_s, _pos);
        var word = _s[_pos..wordEnd];
        if (word == "default")
        {
            var colon = NextNonWhitespace(wordEnd);
            if (
                colon >= _s.Length
                || _s[colon] != ':'
                || (colon + 1 < _s.Length && _s[colon + 1] == ':')
            )
            {
                return null;
            }

            _pos = colon + 1;
            return new SwitchLabelNode(start, _pos, _s[start.._pos]);
        }

        if (
            word != "case"
            || wordEnd >= _s.Length
            || !(IsWhitespace(_s[wordEnd]) || _s[wordEnd] is '(' or '{' or '[' or '\'' or '"')
        )
        {
            return null;
        }

        _pos = ScanSwitchLabelEnd(wordEnd, start);
        return new SwitchLabelNode(start, _pos, _s[start.._pos]);
    }

    /// <summary>
    /// Returns the index after the ':' that ends a case label: the shortest ':' candidate (outside brackets, literals,
    /// comments and '::') for which the label text parses with Roslyn as exactly one case label.
    /// </summary>
    private int ScanSwitchLabelEnd(int i, int labelStart)
    {
        foreach (var candidate in CollectSwitchLabelColons(i, labelStart))
        {
            if (IsSingleCaseLabel(_s[labelStart..(candidate + 1)]))
            {
                return candidate + 1;
            }
        }

        throw Error(labelStart, "Expected ':' after switch label.");
    }

    /// <summary>
    /// Yields ':' candidates lazily, so the scan stops at the first one that ends the label instead of running on into
    /// the section body (where markup such as multi-line attribute values is not C#).
    /// </summary>
    private IEnumerable<int> CollectSwitchLabelColons(int i, int labelStart)
    {
        while (i < _s.Length)
        {
            var c = _s[i];
            if (c is '(' or '[' or '{')
            {
                i = CSharpScanner.SkipBalanced(_s, i);
                if (i < 0)
                {
                    throw Error(labelStart, "Unbalanced brackets in switch label.");
                }

                continue;
            }

            if (c == '@' && CSharpScanner.TrySkipTemplate(_s, i) is > 0 and var templateEnd)
            {
                i = templateEnd;
                continue;
            }

            if (c is '"' or '\'' or '@' or '$')
            {
                var end = CSharpScanner.TrySkipLiteral(_s, i);
                if (end < 0)
                {
                    throw Error(labelStart, "Unterminated literal in switch label.");
                }

                i = Math.Max(end, i + 1);
                continue;
            }

            if (c == '/' && i + 1 < _s.Length && _s[i + 1] == '/')
            {
                while (i < _s.Length && _s[i] != '\n')
                {
                    i++;
                }

                continue;
            }

            if (c == '/' && i + 1 < _s.Length && _s[i + 1] == '*')
            {
                var close = _s.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = close < 0 ? _s.Length : close + 2;
                continue;
            }

            if (c == ':')
            {
                if (i + 1 < _s.Length && _s[i + 1] == ':')
                {
                    i += 2;
                    continue;
                }

                yield return i;
                i++;
                continue;
            }

            if (c is ';' or '}')
            {
                break;
            }

            i++;
        }
    }

    private static bool IsSingleCaseLabel(string label)
    {
        var text = "switch (__x) { " + label + " break; }";
        var statement = SyntaxFactory.ParseStatement(text);
        return statement is SwitchStatementSyntax { Sections: [{ Labels.Count: 1 }] }
            && statement.FullSpan.Length == text.Length
            && !statement.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error);
    }

    /// <summary>True when the control-flow header after <paramref name="keywordEnd"/> is followed by '{'.</summary>
    private bool HasBracedBody(int keywordEnd)
    {
        var index = NextNonWhitespace(keywordEnd);
        if (index < _s.Length && _s[index] == '(')
        {
            index = CSharpScanner.SkipBalanced(_s, index);
            if (index < 0)
            {
                return true; // let the control-flow parser report the unbalanced header
            }

            index = SkipCommentsAndWhitespace(index, out _);
        }

        return index < _s.Length && _s[index] == '{';
    }

    /// <summary>
    /// Skips whitespace and C# comments from <paramref name="index"/>; <paramref name="lastCommentEnd"/> is the end of
    /// the last comment skipped, or <paramref name="index"/> when there was none.
    /// </summary>
    private int SkipCommentsAndWhitespace(int index, out int lastCommentEnd)
    {
        lastCommentEnd = index;
        while (true)
        {
            index = NextNonWhitespace(index);
            if (index + 1 >= _s.Length || _s[index] != '/')
            {
                return index;
            }

            if (_s[index + 1] == '/')
            {
                var newline = _s.IndexOf('\n', index);
                index = newline < 0 ? _s.Length : newline;
            }
            else if (_s[index + 1] == '*')
            {
                var close = _s.IndexOf("*/", index + 2, StringComparison.Ordinal);
                if (close < 0)
                {
                    return index;
                }

                index = close + 2;
            }
            else
            {
                return index;
            }

            lastCommentEnd = index;
        }
    }

    /// <summary>
    /// A control-flow statement in code context whose body has no braces (<c>if (x) return;</c>), including an
    /// <c>else</c> chain, parsed as one plain C# statement.
    /// </summary>
    private CSharpStatementNode ParseBracelessStatement()
    {
        var start = _pos;
        SkipEmbeddedStatement();
        var text = _s[start.._pos].TrimEnd(' ', '\t', '\n', '\r', '\f');
        return new CSharpStatementNode(start, start + text.Length, text);
    }

    private void SkipEmbeddedStatement()
    {
        EnterNesting(_pos);
        SkipWhitespace();
        if (Peek(0) == '{')
        {
            _pos = SkipBalancedOrThrow(_pos);
            ExitNesting();
            return;
        }

        var wordEnd = CSharpScanner.ReadIdentifier(_s, _pos);
        var word = _s[_pos..wordEnd];
        var paren = NextNonWhitespace(wordEnd);
        if (
            word is "if" or "for" or "foreach" or "while" or "lock" or "using" or "fixed"
            && paren < _s.Length
            && _s[paren] == '('
        )
        {
            _pos = SkipBalancedOrThrow(paren);
            SkipEmbeddedStatement();
            if (word == "if")
            {
                var save = _pos;
                SkipWhitespace();
                var elseEnd = CSharpScanner.ReadIdentifier(_s, _pos);
                if (_s[_pos..elseEnd] == "else")
                {
                    _pos = elseEnd;
                    SkipEmbeddedStatement();
                }
                else
                {
                    _pos = save;
                }
            }

            ExitNesting();
            return;
        }

        ParseStatement();
        ExitNesting();
    }

    private CSharpStatementNode ParseStatement()
    {
        var start = _pos;
        while (_pos < _s.Length)
        {
            var c = _s[_pos];
            if (c == ';')
            {
                _pos++;
                return new CSharpStatementNode(start, _pos, _s[start.._pos]);
            }

            if (c == '}')
            {
                break;
            }

            if (c is '(' or '[' or '{')
            {
                var end = CSharpScanner.SkipBalanced(_s, _pos);
                if (end < 0)
                {
                    throw Error(_pos, "Unbalanced brackets in C# code.");
                }

                _pos = end;
                continue;
            }

            if (c == '@' && CSharpScanner.TrySkipTemplate(_s, _pos) is > 0 and var templateEnd)
            {
                _pos = templateEnd;
                continue;
            }

            if (c is '"' or '\'' or '@' or '$')
            {
                var end = CSharpScanner.TrySkipLiteral(_s, _pos);
                if (end < 0)
                {
                    throw Error(_pos, "Unterminated string literal.");
                }

                _pos = end;
                continue;
            }

            if (c == '/' && Peek(1) == '/')
            {
                _pos = IndexOfLineEnd(_pos);
                continue;
            }

            if (c == '/' && Peek(1) == '*')
            {
                var close = _s.IndexOf("*/", _pos + 2, StringComparison.Ordinal);
                if (close < 0)
                {
                    throw Error(_pos, "Unterminated comment.");
                }

                _pos = close + 2;
                continue;
            }

            _pos++;
        }

        if (_pos >= _s.Length)
        {
            throw Error(start, "Missing closing '}' for code block.");
        }

        var text = _s[start.._pos].TrimEnd();
        return new CSharpStatementNode(start, start + text.Length, text);
    }

    private void ExpectAndSkipBalanced(char open, string keyword)
    {
        if (Peek(0) != open)
        {
            throw Error(_pos, $"Expected '{open}' after '{keyword}'.");
        }

        _pos = SkipBalancedOrThrow(_pos);
    }

    private int SkipBalancedOrThrow(int open)
    {
        var end = CSharpScanner.SkipBalanced(_s, open);
        if (end < 0)
        {
            throw Error(open, "Unbalanced brackets in C# code.");
        }

        return end;
    }
}
