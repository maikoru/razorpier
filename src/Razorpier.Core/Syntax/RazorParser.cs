namespace Razorpier.Core.Syntax;

internal sealed partial class RazorParser
{
    internal const int DefaultMaxNesting = 4096;

    private readonly string _s;
    private readonly bool _isView;
    private readonly List<string> _openElements = [];
    private readonly int _maxNesting;
    private int _pos;

    private RazorParser(
        string source,
        RazorFileKind kind = RazorFileKind.Component,
        int maxNesting = DefaultMaxNesting
    )
    {
        _s = source;
        _isView = kind == RazorFileKind.View;
        _maxNesting = maxNesting;
    }

    public static RazorDocument Parse(
        string source,
        RazorFileKind kind = RazorFileKind.Component,
        int maxNesting = DefaultMaxNesting
    )
    {
        var parser = new RazorParser(source, kind, maxNesting);
        var children = parser.ParseContent(elementName: null, stopAtBrace: false);
        return new RazorDocument(source, children, kind);
    }

    /// <summary>
    /// Parses the markup element starting at <paramref name="lt"/> ('&lt;') and returns its end, or -1 when it does
    /// not parse or is not closed (a non-void element without its end tag).
    /// </summary>
    internal static int TryParseClosedElementEnd(string source, int lt) =>
        TryParseClosedElement(source, lt)?.End ?? -1;

    /// <summary>The element whose start tag begins at <paramref name="lt"/>, or null when it does not parse or is not closed.</summary>
    internal static ElementNode? TryParseClosedElement(string source, int lt)
    {
        var parser = new RazorParser(source) { _pos = lt };
        try
        {
            var element = parser.TryParseElement();
            return
                element is not null
                && (element.HasEndTag || element.IsSelfClosing || HtmlElements.IsVoid(element.Name))
                ? element
                : null;
        }
        catch (RazorParseException)
        {
            return null;
        }
    }

    private List<RazorNode> ParseContent(string? elementName, bool stopAtBrace)
    {
        var nodes = new List<RazorNode>();
        var textStart = -1;

        void FlushText(int end)
        {
            if (textStart >= 0 && end > textStart)
            {
                nodes.Add(new TextNode(textStart, end, _s[textStart..end]));
            }

            textStart = -1;
        }

        while (_pos < _s.Length)
        {
            var c = _s[_pos];
            var start = _pos;

            if (c == '}' && stopAtBrace)
            {
                FlushText(_pos);
                return nodes;
            }

            if (c == '@')
            {
                if (Peek(1) == '@')
                {
                    if (textStart < 0)
                    {
                        textStart = _pos;
                    }

                    _pos += 2;
                    continue;
                }

                var transition = TryParseMarkupTransition();
                if (transition is not null)
                {
                    FlushText(start);
                    nodes.Add(transition);
                    continue;
                }

                _pos = start;
            }
            else if (c == '<')
            {
                if (StartsWith("</"))
                {
                    var nameEnd = ReadTagName(_pos + 2);
                    if (nameEnd > _pos + 2)
                    {
                        var name = _s[(_pos + 2)..nameEnd];
                        if (
                            (
                                (elementName is not null && TagNamesEqual(name, elementName))
                                || IsOpenAncestor(name)
                            ) && IsCleanEndTag(_pos, name, out _)
                        )
                        {
                            FlushText(_pos);
                            return nodes;
                        }

                        var close = _s.IndexOf('>', nameEnd);
                        if (close >= 0)
                        {
                            FlushText(start);
                            nodes.Add(
                                new StrayEndTagNode(start, close + 1, _s[start..(close + 1)])
                            );
                            _pos = close + 1;
                            continue;
                        }
                    }
                }
                else if (StartsWith("<!--"))
                {
                    var end = _s.IndexOf("-->", _pos + 4, StringComparison.Ordinal);
                    if (end < 0)
                    {
                        throw Error(_pos, "Unterminated HTML comment.");
                    }

                    FlushText(start);
                    nodes.Add(new HtmlCommentNode(start, end + 3, _s[start..(end + 3)]));
                    _pos = end + 3;
                    continue;
                }
                else if (StartsWith("<!"))
                {
                    var end = _s.IndexOf('>', _pos);
                    if (end >= 0)
                    {
                        FlushText(start);
                        nodes.Add(new DoctypeNode(start, end + 1, _s[start..(end + 1)]));
                        _pos = end + 1;
                        continue;
                    }
                }
                else if (char.IsLetter(Peek(1)))
                {
                    if (
                        elementName is not null
                        && IsImpliedEndTag(elementName, _s[(_pos + 1)..ReadTagName(_pos + 1)])
                        && IsStartTag()
                    )
                    {
                        FlushText(_pos);
                        return nodes;
                    }

                    var element = TryParseElement();
                    if (element is not null)
                    {
                        FlushText(start);
                        nodes.Add(element);
                        continue;
                    }

                    // A start tag that cannot be parsed is not guessed at: Razor's reading of it can differ from ours.
                    if (_s.IndexOf('>', start) >= 0)
                    {
                        throw Error(start, "Could not parse start tag.");
                    }

                    _pos = start;
                }
            }

            if (textStart < 0)
            {
                textStart = _pos;
            }

            _pos++;
        }

        FlushText(_pos);
        return nodes;
    }

    /// <summary>True when a complete start tag begins at <c>_pos</c>; <c>_pos</c> is unchanged.</summary>
    private bool IsStartTag()
    {
        var start = _pos;
        var result = TryParseStartTag(out _, out _, out _);
        _pos = start;
        return result;
    }

    /// <summary>Parses a start tag at <c>_pos</c> ('&lt;'). On failure returns false with <c>_pos</c> unchanged.</summary>
    private bool TryParseStartTag(
        out string name,
        out List<AttributeNode> attributes,
        out bool selfClosing
    )
    {
        var start = _pos;
        var nameEnd = ReadTagName(_pos + 1);
        name = _s[(start + 1)..nameEnd];
        _pos = nameEnd;
        attributes = [];
        selfClosing = false;

        while (true)
        {
            SkipWhitespace();
            if (_pos >= _s.Length)
            {
                _pos = start;
                return false;
            }

            var c = _s[_pos];
            if (c == '>')
            {
                _pos++;
                return true;
            }

            if (c == '/' && Peek(1) == '>')
            {
                _pos += 2;
                selfClosing = true;
                return true;
            }

            if (c == '<')
            {
                _pos = start;
                return false;
            }

            var attribute = TryParseAttribute();
            if (attribute is null)
            {
                _pos = start;
                return false;
            }

            attributes.Add(attribute);
        }
    }

    private ElementNode? TryParseElement()
    {
        var start = _pos;
        if (!TryParseStartTag(out var name, out var attributes, out var selfClosing))
        {
            return null;
        }

        var startTagEnd = _pos;
        var endsStartTag = attributes.Any(attribute =>
            attribute.ControlFlowOutput == AttributeControlFlowOutput.EndsStartTag
        );
        if (selfClosing || HtmlElements.IsVoid(name))
        {
            // The written '>' ends the tag, so what follows it in the source tag ("/>", ">") is text in the parent,
            // where its whitespace would follow the parent's rules.
            if (endsStartTag)
            {
                throw Error(
                    start,
                    "Control flow at attribute position writes '>' in a void or self-closing tag."
                );
            }

            return new ElementNode(
                start,
                _pos,
                name,
                attributes,
                selfClosing,
                [],
                hasEndTag: false,
                rawContent: null,
                startTagEnd
            );
        }

        if (HtmlElements.IsRawText(name))
        {
            var contentStart = _pos;
            // HTML has no end tag for plaintext: everything after its start tag is its text.
            var closeIndex = string.Equals(name, "plaintext", StringComparison.OrdinalIgnoreCase)
                ? -1
                : IndexOfRawEndTag(name, contentStart);
            if (closeIndex < 0)
            {
                if (endsStartTag)
                {
                    throw Error(
                        start,
                        "Control flow at attribute position writes '>' in an element without an end tag."
                    );
                }

                _pos = _s.Length;
                return new ElementNode(
                    start,
                    _pos,
                    name,
                    attributes,
                    false,
                    [],
                    false,
                    _s[contentStart..],
                    startTagEnd
                );
            }

            var raw = _s[contentStart..closeIndex];
            _pos = closeIndex;
            ConsumeEndTag(name);
            return new ElementNode(
                start,
                _pos,
                name,
                attributes,
                false,
                [],
                true,
                raw,
                startTagEnd
            );
        }

        EnterNesting(start);
        _openElements.Add(name);
        List<RazorNode> children;
        try
        {
            children = ParseContent(name, stopAtBrace: false);
        }
        finally
        {
            // A speculative parse that catches a parse error must not see this element as still open.
            _openElements.RemoveAt(_openElements.Count - 1);
            ExitNesting();
        }

        if (StartsWith("</"))
        {
            var endNameEnd = ReadTagName(_pos + 2);
            if (
                TagNamesEqual(_s[(_pos + 2)..endNameEnd], name)
                && IsCleanEndTag(_pos, name, out var endTagEnd)
            )
            {
                _pos = endTagEnd;
                return new ElementNode(
                    start,
                    _pos,
                    name,
                    attributes,
                    false,
                    children,
                    hasEndTag: true,
                    null,
                    startTagEnd
                );
            }
        }

        // A block element without an end tag gives its trailing whitespace to the parent, so it ends at its last
        // content. That whitespace is free on both sides of a block boundary. Inline elements keep it: moving it
        // would change its classification (e.g. Kind after trailing code becomes Presence next to an inline sibling).
        if (HtmlElements.IsBlock(name) && children.Count > 0 && children[^1] is TextNode last)
        {
            var trimmed = last.Text.TrimEnd(' ', '\t', '\n', '\r', '\f');
            if (trimmed.Length < last.Text.Length)
            {
                children.RemoveAt(children.Count - 1);
                if (trimmed.Length > 0)
                {
                    children.Add(new TextNode(last.Start, last.Start + trimmed.Length, trimmed));
                }

                _pos = last.Start + trimmed.Length;
            }
        }

        if (endsStartTag)
        {
            throw Error(
                start,
                "Control flow at attribute position writes '>' in an element without an end tag."
            );
        }

        return new ElementNode(
            start,
            _pos,
            name,
            attributes,
            false,
            children,
            hasEndTag: false,
            null,
            startTagEnd
        );
    }

    private static readonly HashSet<string> ParagraphClosers = new(StringComparer.OrdinalIgnoreCase)
    {
        "address",
        "article",
        "aside",
        "blockquote",
        "details",
        "div",
        "dl",
        "fieldset",
        "figcaption",
        "figure",
        "footer",
        "form",
        "h1",
        "h2",
        "h3",
        "h4",
        "h5",
        "h6",
        "header",
        "hgroup",
        "hr",
        "main",
        "menu",
        "nav",
        "ol",
        "p",
        "pre",
        "section",
        "table",
        "ul",
    };

    /// <summary>HTML optional end tags: true when a <paramref name="next"/> start tag implicitly closes an open <paramref name="open"/>.</summary>
    private static bool IsImpliedEndTag(string open, string next)
    {
        if (next.Length == 0 || HtmlElements.IsComponent(open) || HtmlElements.IsComponent(next))
        {
            return false;
        }

        static bool Is(string name, params string[] names) =>
            names.Any(candidate =>
                string.Equals(name, candidate, StringComparison.OrdinalIgnoreCase)
            );

        return open.ToLowerInvariant() switch
        {
            "p" => ParagraphClosers.Contains(next),
            "li" => Is(next, "li"),
            "dt" or "dd" => Is(next, "dt", "dd"),
            "option" => Is(next, "option", "optgroup"),
            "optgroup" => Is(next, "optgroup"),
            "tr" => Is(next, "tr"),
            "td" or "th" => Is(next, "td", "th", "tr"),
            "thead" or "tbody" or "tfoot" => Is(next, "tbody", "tfoot"),
            _ => false,
        };
    }

    private int _nesting;

    private void EnterNesting(int index)
    {
        _nesting++;
        // The parser recurses through elements, code blocks and control flow. Bound that recursion
        // by the caller's limit (a low preflight limit or the default deep limit) and the actual
        // runtime stack, leaving enough headroom for the current call to throw normally.
        if (
            _nesting > _maxNesting
            || !System.Runtime.CompilerServices.RuntimeHelpers.TryEnsureSufficientExecutionStack()
        )
        {
            _nesting--;
            throw RazorParseException.NestingAt(_s, index);
        }
    }

    private void ExitNesting() => _nesting--;

    private AttributeNode? TryParseAttribute()
    {
        var start = _pos;
        int nameEnd;
        if (_isView && TryParseAttributePositionControlFlow() is { } controlFlow)
        {
            return controlFlow;
        }

        if (_s[_pos] == '@' && Peek(1) == '(')
        {
            nameEnd = CSharpScanner.SkipBalanced(_s, _pos + 1);
            if (nameEnd < 0 || !IsAttributeBoundary(nameEnd, allowEquals: true))
            {
                return null;
            }
        }
        else if (TryScanAttributePositionImplicit(out var implicitNameEnd, out var ambiguous))
        {
            // Razor writes the expression and treats what follows as markup, so it has no value: it is kept verbatim.
            _pos = implicitNameEnd;
            return new AttributeNode(
                start,
                implicitNameEnd,
                _s[start..implicitNameEnd],
                null,
                null
            );
        }
        else if (ambiguous)
        {
            return null;
        }
        else
        {
            nameEnd = _pos;

            while (nameEnd < _s.Length)
            {
                var ch = _s[nameEnd];
                if (IsWhitespace(ch) || ch is '=' or '>' or '<' or '"' or '\'')
                {
                    break;
                }

                if (ch == '/' && nameEnd + 1 < _s.Length && _s[nameEnd + 1] == '>')
                {
                    break;
                }

                nameEnd++;
            }
        }

        if (nameEnd == start)
        {
            return null;
        }

        var name = _s[start..nameEnd];
        _pos = nameEnd;
        var afterName = _pos;
        SkipWhitespace();
        if (Peek(0) != '=')
        {
            _pos = afterName;
            return new AttributeNode(start, afterName, name, null, null);
        }

        // In views Razor writes an @-name as an expression and the rest as markup, so whitespace around '=' is output.
        var keepVerbatim =
            _isView && _s[start] == '@' && (_pos > afterName || IsWhitespace(Peek(1)));
        var value = ParseAttributeValue(start, name);
        if (value is null || !keepVerbatim)
        {
            return value;
        }

        var source = _s[start.._pos];
        return source.Contains('\n') ? null : new AttributeNode(start, _pos, source, null, null);
    }

    /// <summary>
    /// Views only: control flow at attribute position (<c>&lt;input @if (x) { &lt;text&gt;checked&lt;/text&gt; } /&gt;</c>), which
    /// writes attributes conditionally. It is kept exactly as written, as one value-less attribute. Returns null with
    /// <c>_pos</c> unchanged when there is none or it does not parse.
    /// </summary>
    private AttributeNode? TryParseAttributePositionControlFlow()
    {
        var start = _pos;
        if (_s[start] != '@')
        {
            return null;
        }

        var identifierEnd = CSharpScanner.ReadIdentifier(_s, start + 1);
        if (
            identifierEnd == start + 1
            || !IsControlFlowStart(_s[(start + 1)..identifierEnd], identifierEnd)
        )
        {
            return null;
        }

        // A failed speculative parse restores everything it may have changed.
        var nesting = _nesting;
        var openElements = _openElements.ToList();
        RazorNode flow;
        try
        {
            _pos = start + 1;
            flow = ParseControlFlow(start, hasAt: true);
        }
        catch (RazorParseException)
        {
            _pos = start;
            _nesting = nesting;
            _openElements.Clear();
            _openElements.AddRange(openElements);
            return null;
        }

        if (!IsAttributeBoundary(_pos, allowEquals: false))
        {
            _pos = start;
            return null;
        }

        var output = ClassifyAttributeControlFlow((ControlFlowNode)flow);
        if (output is null)
        {
            // An open quote runs on into the rest of the file, as do a comment or a raw-text element after a written
            // '>'; keeping the start tag and the content exact would not keep that output.
            throw Error(
                start,
                "Control flow at attribute position leaves a quote open, writes attribute text the HTML tokenizer reports as an error, or writes markup whose whitespace is significant."
            );
        }

        if (output == AttributeControlFlowOutput.EndsStartTag)
        {
            // Everything after the written '>' up to the source '>' becomes rendered text, which a later attribute would
            // make significant as well: only whitespace may follow.
            var next = _pos;
            while (next < _s.Length && IsWhitespace(_s[next]))
            {
                next++;
            }

            if (next >= _s.Length || _s[next] != '>')
            {
                throw Error(
                    start,
                    "Control flow at attribute position that writes '>' must end its start tag."
                );
            }

            return new AttributeNode(
                start,
                _pos,
                _s[start.._pos],
                null,
                null,
                isControlFlow: true,
                output.Value
            );
        }

        // Razor swallows the line ending after control flow, so an attribute at the start of the next line is glued to
        // what the control flow writes; the printer would separate them, so the start tag is kept as written.
        var lineEnd = _pos;
        while (lineEnd < _s.Length && _s[lineEnd] is ' ' or '\t' or '\f')
        {
            lineEnd++;
        }

        if (
            lineEnd + 1 < _s.Length
            && _s[lineEnd] == '\n'
            && !IsWhitespace(_s[lineEnd + 1])
            && !IsTagEnd(lineEnd + 1)
        )
        {
            output = AttributeControlFlowOutput.GluedToNextLine;
        }

        return new AttributeNode(
            start,
            _pos,
            _s[start.._pos],
            null,
            null,
            isControlFlow: true,
            output.Value
        );
    }

    /// <summary>
    /// What control flow at attribute position writes into its start tag, from the literal markup of each clause
    /// (expressions are HTML-encoded and count as nothing): attribute text (no '&gt;', every quote closed), or a '&gt;'
    /// that ends the start tag followed by markup that keeps whitespace free and ends outside a tag. Null when a
    /// clause leaves a quote open, writes an HTML parse error in attribute text (see <see cref="ScanAttributes"/>) or
    /// writes anything else after its '&gt;'.
    /// </summary>
    private AttributeControlFlowOutput? ClassifyAttributeControlFlow(ControlFlowNode flow)
    {
        var output = AttributeControlFlowOutput.AttributeText;
        foreach (var clause in flow.Clauses)
        {
            var text = new System.Text.StringBuilder();
            if (!CollectWrittenMarkup(clause.Body, text))
            {
                return null;
            }

            switch (ClassifyWrittenMarkup(text.ToString()))
            {
                case null:
                    return null;
                case AttributeControlFlowOutput.EndsStartTag:
                    output = AttributeControlFlowOutput.EndsStartTag;
                    break;
            }
        }

        return output;
    }

    /// <summary>
    /// Appends the literal markup <paramref name="nodes"/> write: text, <c>@:</c> lines, the content of
    /// <c>&lt;text&gt;</c> and the source of other elements and comments. Nested control flow must write attribute text
    /// while no '&gt;' has been written yet and nothing that is markup afterwards; false otherwise.
    /// </summary>
    private bool CollectWrittenMarkup(
        IReadOnlyList<RazorNode> nodes,
        System.Text.StringBuilder text
    )
    {
        foreach (var node in nodes)
        {
            var ok = node switch
            {
                ElementNode { Name: "text", Attributes.Count: 0 } element => CollectWrittenMarkup(
                    element.Children,
                    text
                ),
                ElementNode element => text.Append(_s[element.Start..element.End]) is not null,
                TextualNode written
                and (HtmlCommentNode or DoctypeNode or StrayEndTagNode or TextNode) => text.Append(
                    written.Text
                )
                    is not null,
                MarkupLineNode line => text.Append(line.Text[2..]) is not null,
                ControlFlowNode nested => IsNeutralNestedControlFlow(
                    nested,
                    afterTagEnd: text.ToString().Contains('>')
                ),
                BlockNode block => CollectWrittenMarkup(block.Items, text),
                CodeBlockNode block => CollectWrittenMarkup(block.Items, text),
                _ => true,
            };
            if (!ok)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Nested control flow leaves the state of the start tag alone: before a written '&gt;' it writes attribute text,
    /// after one it writes no markup characters at all.
    /// </summary>
    private bool IsNeutralNestedControlFlow(ControlFlowNode nested, bool afterTagEnd)
    {
        foreach (var clause in nested.Clauses)
        {
            var text = new System.Text.StringBuilder();
            if (!CollectWrittenMarkup(clause.Body, text))
            {
                return false;
            }

            var written = text.ToString();
            var neutral = afterTagEnd
                ? written.IndexOfAny(['<', '>', '"', '\'']) < 0
                : ClassifyWrittenMarkup(written) == AttributeControlFlowOutput.AttributeText;
            if (!neutral)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Classifies the literal markup one clause writes into a start tag (see <see cref="ClassifyAttributeControlFlow"/>).</summary>
    private static AttributeControlFlowOutput? ClassifyWrittenMarkup(string text)
    {
        var scan = ScanAttributes(text, 0);
        return scan.Result switch
        {
            AttributeScan.TagEnd => IsFreeWhitespaceContent(text[(scan.Index + 1)..])
                ? AttributeControlFlowOutput.EndsStartTag
                : null,
            AttributeScan.TextEnd => AttributeControlFlowOutput.AttributeText,
            _ => null,
        };
    }

    private enum AttributeScan
    {
        /// <summary>A '&gt;' outside a quoted value ends the tag.</summary>
        TagEnd,

        /// <summary>The text ends outside a quoted value.</summary>
        TextEnd,

        /// <summary>The text ends inside a quoted value, which runs on into what follows.</summary>
        OpenQuote,

        /// <summary>
        /// A quote, '&lt;', '=' or backtick in an attribute name or unquoted value, or no whitespace after a quoted
        /// value: HTML parse errors, where what the browser makes of the tag is not worth reasoning about.
        /// </summary>
        Invalid,
    }

    private enum AttributeState
    {
        BeforeName,
        Name,
        AfterName,
        BeforeValue,
        Quoted,
        AfterQuoted,
        Unquoted,
    }

    /// <summary>
    /// Scans attributes in a start tag the way the HTML tokenizer does, from the before-attribute-name state at
    /// <paramref name="start"/>: a quote opens a value only in attribute-value position (right after '=' and optional
    /// whitespace). Returns the result and, for <see cref="AttributeScan.TagEnd"/>, the index of the '&gt;'.
    /// </summary>
    private static (AttributeScan Result, int Index) ScanAttributes(string text, int start)
    {
        var state = AttributeState.BeforeName;
        var quote = '\0';
        for (var i = start; i < text.Length; i++)
        {
            var c = text[i];
            if (state == AttributeState.Quoted)
            {
                if (c == quote)
                {
                    state = AttributeState.AfterQuoted;
                }

                continue;
            }

            if (c == '>')
            {
                return (AttributeScan.TagEnd, i);
            }

            var space = IsWhitespace(c);
            var special = c is '"' or '\'' or '<' or '=' or '`';
            switch (state)
            {
                case AttributeState.BeforeName:
                case AttributeState.AfterName:
                    if (c == '=' && state == AttributeState.AfterName)
                    {
                        state = AttributeState.BeforeValue;
                    }
                    else if (special)
                    {
                        return (AttributeScan.Invalid, i);
                    }
                    else if (!space && c != '/')
                    {
                        state = AttributeState.Name;
                    }
                    else if (c == '/')
                    {
                        state = AttributeState.BeforeName;
                    }

                    break;
                case AttributeState.Name:
                    if (c == '=')
                    {
                        state = AttributeState.BeforeValue;
                    }
                    else if (special)
                    {
                        return (AttributeScan.Invalid, i);
                    }
                    else if (space)
                    {
                        state = AttributeState.AfterName;
                    }
                    else if (c == '/')
                    {
                        state = AttributeState.BeforeName;
                    }

                    break;
                case AttributeState.BeforeValue:
                    if (c is '"' or '\'')
                    {
                        quote = c;
                        state = AttributeState.Quoted;
                    }
                    else if (special)
                    {
                        return (AttributeScan.Invalid, i);
                    }
                    else if (!space)
                    {
                        state = AttributeState.Unquoted;
                    }

                    break;
                case AttributeState.AfterQuoted:
                    if (space || c == '/')
                    {
                        state = AttributeState.BeforeName;
                    }
                    else
                    {
                        return (AttributeScan.Invalid, i);
                    }

                    break;
                case AttributeState.Unquoted:
                    if (special)
                    {
                        return (AttributeScan.Invalid, i);
                    }

                    if (space)
                    {
                        state = AttributeState.BeforeName;
                    }

                    break;
            }
        }

        return (
            state == AttributeState.Quoted ? AttributeScan.OpenQuote : AttributeScan.TextEnd,
            -1
        );
    }

    /// <summary>Phrasing elements whose tags a written '&gt;' may be followed by: they neither change how whitespace renders nor close blocks.</summary>
    private static readonly HashSet<string> FreeWhitespaceTags = new(
        StringComparer.OrdinalIgnoreCase
    )
    {
        "abbr",
        "b",
        "bdi",
        "bdo",
        "br",
        "cite",
        "code",
        "data",
        "dfn",
        "em",
        "i",
        "img",
        "kbd",
        "mark",
        "q",
        "s",
        "samp",
        "small",
        "span",
        "strong",
        "sub",
        "sup",
        "time",
        "u",
        "var",
        "wbr",
    };

    /// <summary>
    /// True when markup written as element content keeps its whitespace free and ends outside a tag: text and tags of
    /// <see cref="FreeWhitespaceTags"/> only (no end tag of <c>br</c>), no comments, doctypes or processing instructions.
    /// </summary>
    private static bool IsFreeWhitespaceContent(string markup)
    {
        var i = 0;
        while (i < markup.Length)
        {
            if (markup[i] != '<')
            {
                i++;
                continue;
            }

            var isEnd = i + 1 < markup.Length && markup[i + 1] == '/';
            var nameStart = isEnd ? i + 2 : i + 1;
            var nameEnd = nameStart;
            while (nameEnd < markup.Length && char.IsAsciiLetterOrDigit(markup[nameEnd]))
            {
                nameEnd++;
            }

            if (nameEnd == nameStart || !char.IsAsciiLetter(markup[nameStart]))
            {
                // "<" before a space or digit is text; "<!", "<?" and "</" + non-letter open comments, and a "<" at the
                // end would join the source that follows.
                if (isEnd || nameStart >= markup.Length || markup[nameStart] is '!' or '?')
                {
                    return false;
                }

                i++;
                continue;
            }

            var name = markup[nameStart..nameEnd];
            if (
                !FreeWhitespaceTags.Contains(name)
                || (isEnd && string.Equals(name, "br", StringComparison.OrdinalIgnoreCase))
            )
            {
                return false;
            }

            // The tag name runs to whitespace, '/' or '>': "b-x" is another tag.
            if (
                nameEnd < markup.Length
                && !IsWhitespace(markup[nameEnd])
                && markup[nameEnd] is not ('/' or '>')
            )
            {
                return false;
            }

            var (scan, close) = ScanAttributes(markup, nameEnd);
            if (scan != AttributeScan.TagEnd)
            {
                return false;
            }

            i = close + 1;
        }

        return true;
    }

    /// <summary><c>_pos</c> is at the '=' after an attribute name: parses the value and returns the attribute.</summary>
    private AttributeNode? ParseAttributeValue(int start, string name)
    {
        // Each null return here puts _pos back at '=' (the caller resets it to the attribute start anyway).
        var saved = _pos;
        _pos++;
        SkipWhitespace();
        if (_pos >= _s.Length)
        {
            _pos = saved;
            return null;
        }

        var quote = _s[_pos];
        if (quote is '"' or '\'')
        {
            var valueStart = _pos + 1;
            var valueEnd = ScanQuotedValue(valueStart, quote);
            if (valueEnd < 0)
            {
                _pos = saved;
                return null;
            }

            _pos = valueEnd + 1;
            return new AttributeNode(start, _pos, name, _s[valueStart..valueEnd], quote);
        }

        var unquotedStart = _pos;
        if (quote == '@' && Peek(1) == '(')
        {
            var end = CSharpScanner.SkipBalanced(_s, _pos + 1);
            if (end < 0 || !IsAttributeBoundary(end, allowEquals: false))
            {
                _pos = saved;
                return null;
            }

            _pos = end;
        }
        else if (quote == '@' && TryScanUnquotedImplicit(_pos, out var implicitEnd))
        {
            _pos = implicitEnd;
        }
        else
        {
            while (
                _pos < _s.Length
                && !IsWhitespace(_s[_pos])
                && _s[_pos] != '>'
                && !(_s[_pos] == '/' && Peek(1) == '>')
            )
            {
                _pos++;
            }
        }

        if (_pos == unquotedStart)
        {
            _pos = saved;
            return null;
        }

        return new AttributeNode(start, _pos, name, _s[unquotedStart.._pos], null);
    }

    /// <summary>
    /// An implicit expression at attribute-name position (<c>&lt;td @Html.Attr(a, b)&gt;</c>), which Razor reads whole: over
    /// balanced brackets, members and <c>@await</c>. It must end at whitespace, '&gt;' or '/&gt;'. A plain <c>@name</c> is
    /// left to the ordinary name scan (directive attributes such as <c>@bind = "x"</c> keep parsing as before).
    /// <paramref name="ambiguous"/> is set when the expression is followed by whitespace and '=': Razor writes the
    /// <c> = "x"</c> as markup, which an attribute value would not preserve.
    /// </summary>
    private bool TryScanAttributePositionImplicit(out int end, out bool ambiguous)
    {
        end = -1;
        ambiguous = false;
        var identifierEnd = CSharpScanner.ReadIdentifier(_s, _pos + 1);
        if (_s[_pos] != '@' || identifierEnd == _pos + 1)
        {
            return false;
        }

        var scanned = CSharpScanner.ScanImplicitExpression(_s, _pos);
        if (scanned == identifierEnd || !IsAttributeBoundary(scanned, allowEquals: false))
        {
            return false;
        }

        if (NextNonWhitespace(scanned) is var next && next < _s.Length && _s[next] == '=')
        {
            ambiguous = true;
            return false;
        }

        end = scanned;
        return true;
    }

    // An unquoted value that is an implicit expression (data-title=@T["x y"]) extends over balanced brackets, like Razor reads it.
    private bool TryScanUnquotedImplicit(int at, out int end)
    {
        end = -1;
        if (CSharpScanner.ReadIdentifier(_s, at + 1) == at + 1)
        {
            return false;
        }

        var scanned = CSharpScanner.ScanImplicitExpression(_s, at);
        if (!IsAttributeBoundary(scanned, allowEquals: false))
        {
            return false;
        }

        end = scanned;
        return true;
    }

    private int ScanQuotedValue(int i, char quote)
    {
        while (i < _s.Length)
        {
            var c = _s[i];
            if (c == quote)
            {
                return i;
            }

            var kind = RazorTransitions.Classify(_s, i);
            if (kind == RazorTransitions.Kind.Escape)
            {
                i += 2;
                continue;
            }

            if (kind == RazorTransitions.Kind.Transition)
            {
                if (i + 1 < _s.Length && _s[i + 1] == '(')
                {
                    var end = CSharpScanner.SkipBalanced(_s, i + 1);
                    if (end < 0)
                    {
                        return -1;
                    }

                    i = end;
                    continue;
                }

                i = Math.Max(CSharpScanner.ScanImplicitExpression(_s, i), i + 1);
                continue;
            }

            i++;
        }

        return -1;
    }

    private int IndexOfRawEndTag(string name, int from)
    {
        var index = from;
        while (true)
        {
            index = _s.IndexOf("</", index, StringComparison.Ordinal);
            if (index < 0)
            {
                return -1;
            }

            var nameEnd = ReadTagName(index + 2);
            if (
                string.Equals(_s[(index + 2)..nameEnd], name, StringComparison.OrdinalIgnoreCase)
                && IsCleanEndTag(index, name, out _)
            )
            {
                return index;
            }

            index += 2;
        }
    }

    /// <summary>True when the source at <paramref name="index"/> is exactly <c>&lt;/name</c>, optional whitespace, <c>&gt;</c>.</summary>
    private bool IsCleanEndTag(int index, string name, out int end)
    {
        end = index;
        if (index + 2 > _s.Length || _s[index] != '<' || _s[index + 1] != '/')
        {
            return false;
        }

        var nameEnd = ReadTagName(index + 2);
        if (!TagNamesEqual(_s[(index + 2)..nameEnd], name))
        {
            return false;
        }

        var i = nameEnd;
        while (i < _s.Length && IsWhitespace(_s[i]))
        {
            i++;
        }

        if (i >= _s.Length || _s[i] != '>')
        {
            return false;
        }

        end = i + 1;
        return true;
    }

    private bool IsTagEnd(int index) =>
        _s[index] == '>' || (_s[index] == '/' && index + 1 < _s.Length && _s[index + 1] == '>');

    private bool IsAttributeBoundary(int index, bool allowEquals) =>
        index >= _s.Length
        || IsWhitespace(_s[index])
        || _s[index] == '>'
        || (_s[index] == '/' && index + 1 < _s.Length && _s[index + 1] == '>')
        || (allowEquals && _s[index] == '=');

    private void ConsumeEndTag(string name)
    {
        var found = IsCleanEndTag(_pos, name, out var end);
        System.Diagnostics.Debug.Assert(
            found,
            $"ConsumeEndTag called but end tag for '{name}' could not be parsed at position {_pos}."
        );
        _pos = end;
    }

    private int ReadTagName(int i)
    {
        while (i < _s.Length && (char.IsLetterOrDigit(_s[i]) || _s[i] is '-' or ':' or '.' or '_'))
        {
            i++;
        }

        return i;
    }

    private bool IsOpenAncestor(string name) =>
        _openElements.Any(open => TagNamesEqual(name, open));

    private static bool TagNamesEqual(string a, string b) =>
        string.Equals(
            a,
            b,
            HtmlElements.IsComponent(b)
                ? StringComparison.Ordinal
                : StringComparison.OrdinalIgnoreCase
        );

    internal static bool IsWhitespace(char c) => c is ' ' or '\t' or '\n' or '\r' or '\f';

    private bool StartsWith(string value) =>
        _pos + value.Length <= _s.Length
        && string.CompareOrdinal(_s, _pos, value, 0, value.Length) == 0;

    private char Peek(int offset) => _pos + offset < _s.Length ? _s[_pos + offset] : '\0';

    private void SkipWhitespace()
    {
        while (_pos < _s.Length && IsWhitespace(_s[_pos]))
        {
            _pos++;
        }
    }

    private int NextNonWhitespace(int index)
    {
        while (index < _s.Length && IsWhitespace(_s[index]))
        {
            index++;
        }

        return index;
    }

    private RazorParseException Error(int index, string reason) =>
        RazorParseException.At(_s, index, reason);
}
