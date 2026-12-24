using Razorpier.Core.Docs;
using Razorpier.Core.Syntax;

namespace Razorpier.Core.Printing;

internal sealed partial class RazorPrinter
{
    private readonly string _source;
    private readonly RazorFormatterOptions _options;
    private readonly CSharpRegionFormatter _csharp;
    private readonly RazorFileKind _kind;
    private readonly bool _optionsWebImported;
    private readonly PreservedContent _preserved;
    private bool _webImported;

    /// <summary>True while printing the content of an inline HTML element with <see cref="RazorFormatterOptions.KeepInlineText"/>.</summary>
    private bool _keepText;
    private int _depth;

    /// <summary>Where the one space that starts a view's rendered output goes (see <see cref="DocumentEdges"/>), or -1.</summary>
    private int _leadingSpaceAt = -1;

    public RazorPrinter(
        string source,
        RazorFormatterOptions options,
        RazorFileKind kind,
        bool webImported = true
    )
    {
        _source = source;
        _options = options;
        _kind = kind;
        _optionsWebImported = options.ComponentsWebImported;
        _preserved = PreservedContent.From(options);
        _webImported = webImported;
        _csharp = new CSharpRegionFormatter(options);
    }

    private static readonly System.Text.RegularExpressions.Regex WebUsing = new(
        @"^@using\s+Microsoft\.AspNetCore\.Components\.Web\s*;?$",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant
    );

    public Doc Print(RazorDocument document)
    {
        // Without the import Razor treats @on... and element @bind... as plain text, so their values must not change.
        _webImported =
            _kind != RazorFileKind.Component
            || _optionsWebImported
            || ImportsWeb(document.Source, document.Children);
        var edges = DocumentEdges.Compute(document);
        _leadingSpaceAt = edges.LeadingSpaceAt;
        var body = PrintMarkupChildren(
            document.Children,
            parentIsBlock: true,
            isDocument: true
        ).Body;
        return edges.KeepLeadingNewline ? D.Concat(D.HardLine, body) : body;
    }

    /// <summary>
    /// Whether an <c>@using Microsoft.AspNetCore.Components.Web</c> directive appears anywhere in the file: Razor
    /// honours the directive wherever it sits (after its use, inside an element, <c>@if</c>, <c>@section</c> or
    /// <c>@{ }</c>), but not a C# <c>using</c> statement and not one inside <c>@code</c>/<c>@functions</c>.
    /// </summary>
    private static bool ImportsWeb(string source, IReadOnlyList<RazorNode> nodes)
    {
        foreach (var node in nodes)
        {
            var found = node switch
            {
                DirectiveNode directive => WebUsing.IsMatch(directive.Text.Trim()),
                ImplicitExpressionNode implicitExpression => IsWebUsingLine(
                    source,
                    implicitExpression.Start
                ),
                CSharpStatementNode statement => statement
                    .Text.Split('\n')
                    .Any(line => WebUsing.IsMatch(line.Trim())),
                ElementNode element => ImportsWeb(source, element.Children),
                SectionNode section => ImportsWeb(source, section.Children),
                CodeBlockNode block => ImportsWeb(source, block.Items),
                BlockNode block => ImportsWeb(source, block.Items),
                ControlFlowNode flow => flow.Clauses.Any(clause => ImportsWeb(source, clause.Body)),
                _ => false,
            };
            if (found)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>True when the <c>@</c> at <paramref name="at"/> starts its line (after indentation) and the line is the web using.</summary>
    private static bool IsWebUsingLine(string source, int at)
    {
        var lineStart = source.LastIndexOf('\n', Math.Max(at - 1, 0)) + 1;
        if (at > 0 && !string.IsNullOrWhiteSpace(source[lineStart..at]))
        {
            return false;
        }

        var lineEnd = source.IndexOf('\n', at);
        return WebUsing.IsMatch(source[at..(lineEnd < 0 ? source.Length : lineEnd)].Trim());
    }

    private abstract record Piece;

    /// <summary>
    /// Printed content; <paramref name="Left"/>/<paramref name="Right"/> classify its edges for whitespace purposes,
    /// <paramref name="SwallowsLineEnd"/> marks code after which Razor swallows the line ending, and
    /// <paramref name="AcceptsGluedContent"/> such code that glued content can follow directly
    /// (<see cref="WhitespaceRules.AcceptsGluedContent"/>).
    /// </summary>
    private sealed record ContentPiece(
        Doc Doc,
        NodeWhitespace Left,
        NodeWhitespace Right,
        bool SwallowsLineEnd = false,
        bool AcceptsGluedContent = false
    ) : Piece
    {
        public ContentPiece(Doc doc, NodeWhitespace kind)
            : this(doc, kind, kind) { }
    }

    /// <summary>A whitespace run: its newline count and its text as written.</summary>
    private sealed record SpacePiece(int Newlines, string Text) : Piece;

    private readonly record struct Children(
        Doc Leading,
        Doc Body,
        Doc Trailing,
        bool IsEmpty,
        bool IsWhitespaceOnly
    );

    private Children PrintMarkupChildren(
        IReadOnlyList<RazorNode> nodes,
        bool parentIsBlock,
        bool isDocument = false
    )
    {
        var pieces = BuildPieces(nodes);
        if (pieces.Count == 0)
        {
            return new Children(D.Empty, D.Empty, D.Empty, IsEmpty: true, IsWhitespaceOnly: false);
        }

        if (pieces.All(piece => piece is SpacePiece))
        {
            var newlines = pieces.Cast<SpacePiece>().Sum(space => space.Newlines);
            Doc only =
                newlines > 0 ? D.HardLine
                : parentIsBlock ? D.Empty
                : " ";
            return new Children(only, D.Empty, D.Empty, IsEmpty: false, IsWhitespaceOnly: true);
        }

        Doc leading = D.Empty;
        Doc trailing = D.Empty;
        var start = 0;
        var end = pieces.Count;
        if (pieces[0] is SpacePiece lead)
        {
            var first = (ContentPiece)pieces[1];
            leading = EdgeSeparator(
                lead,
                KeepText(WhitespaceRules.Edge(parentIsBlock, first.Left))
            );
            start = 1;
        }

        if (pieces[^1] is SpacePiece trail)
        {
            var last = (ContentPiece)pieces[^2];
            trailing = SwallowedGapSeparator(pieces, pieces.Count - 1, parentIsBlock, isDocument)
                ?? EdgeSeparator(trail, KeepText(WhitespaceRules.Edge(parentIsBlock, last.Right)));
            end--;
        }

        var parts = new List<Doc>();
        var current = new List<Doc>();
        for (var i = start; i < end; i++)
        {
            switch (pieces[i])
            {
                case ContentPiece content:
                    current.Add(content.Doc);
                    break;
                case SpacePiece space:
                    parts.Add(D.Concat(current));
                    current = [];
                    var previous = ((ContentPiece)pieces[i - 1]).Right;
                    var next = ((ContentPiece)pieces[i + 1]).Left;
                    parts.Add(
                        SwallowedGapSeparator(pieces, i, parentIsBlock, isDocument)
                            ?? Separator(space, KeepText(WhitespaceRules.Between(previous, next)))
                    );
                    break;
            }
        }

        parts.Add(D.Concat(current));
        return new Children(
            leading,
            D.Fill(parts),
            trailing,
            IsEmpty: false,
            IsWhitespaceOnly: false
        );
    }

    /// <summary>
    /// The separator for the whitespace run at <paramref name="index"/> when it follows code that swallows its line
    /// ending and the output before that code does not end in whitespace (<see cref="WhitespaceRules.AfterSwallowingCode"/>):
    /// glued code goes to the next line, indented; other glued content follows the code directly when the code allows it
    /// (<see cref="WhitespaceRules.AcceptsGluedContent"/>) and otherwise goes to column 0 of the next line, so nothing
    /// renders there; remaining whitespace stays, as a blank
    /// line at the top level of the document, where the next line has no indentation. Null for any other run.
    /// </summary>
    private static Doc? SwallowedGapSeparator(
        List<Piece> pieces,
        int index,
        bool parentIsBlock,
        bool isDocument
    )
    {
        if (index == 0 || pieces[index - 1] is not ContentPiece { SwallowsLineEnd: true })
        {
            return null;
        }

        var space = (SpacePiece)pieces[index];
        var before = index >= 2 ? pieces[index - 2] as SpacePiece : null;
        var beforeFollowsSwallowingCode =
            index >= 3 && pieces[index - 3] is ContentPiece { SwallowsLineEnd: true };
        var next = index + 1 < pieces.Count ? (ContentPiece)pieces[index + 1] : null;
        var atDocumentStart =
            isDocument
            && pieces
                .Take(index - 1)
                .All(piece => piece is SpacePiece or ContentPiece { SwallowsLineEnd: true });
        var gap = WhitespaceRules.AfterSwallowingCode(
            space.Text,
            before?.Text,
            beforeFollowsSwallowingCode,
            next?.Left,
            parentIsBlock,
            atDocumentStart
        );
        return gap switch
        {
            // Indentation before code that starts a line is not rendered, and joining would stop the code starting it.
            SwallowedGap.Glued when next?.Left == NodeWhitespace.Code => D.HardLine,
            SwallowedGap.Glued => ((ContentPiece)pieces[index - 1]).AcceptsGluedContent
                ? D.Empty
                : D.LiteralLine,
            SwallowedGap.Rendered when isDocument && space.Newlines == 1 => D.Concat(
                D.HardLine,
                D.HardLine
            ),
            _ => null,
        };
    }

    /// <summary>In the content of an inline element with <see cref="RazorFormatterOptions.KeepInlineText"/>, a space stays a space.</summary>
    private GapRule KeepText(GapRule rule) =>
        _keepText && rule == GapRule.Presence ? GapRule.Kind : rule;

    private static Doc Separator(SpacePiece space, GapRule rule) =>
        space.Newlines >= 2 ? D.Concat(D.HardLine, D.HardLine)
        : space.Newlines == 1 ? D.HardLine
        : rule switch
        {
            GapRule.Free => D.SoftLine,
            GapRule.Presence => D.Line,
            _ => " ",
        };

    private static Doc EdgeSeparator(SpacePiece space, GapRule rule) =>
        space.Newlines > 0
            ? D.HardLine
            : rule switch
            {
                GapRule.Free => D.SoftLine,
                GapRule.Presence => D.Line,
                _ => " ",
            };

    private List<Piece> BuildPieces(IReadOnlyList<RazorNode> nodes)
    {
        var pieces = new List<Piece>();
        for (var i = 0; i < nodes.Count; i++)
        {
            var node = nodes[i];
            var marker = IgnoreMarkers.Kind(node);

            if (marker == IgnoreKind.RangeStart)
            {
                var end = i + 1;
                while (end < nodes.Count && IgnoreMarkers.Kind(nodes[end]) != IgnoreKind.RangeEnd)
                {
                    end++;
                }

                if (end < nodes.Count)
                {
                    pieces.Add(
                        new ContentPiece(
                            D.Text(_source[node.Start..nodes[end].End]),
                            WhitespaceRules.Classify(node),
                            WhitespaceRules.Classify(nodes[end]),
                            WhitespaceRules.SwallowsLineEnd(_source, nodes[end]),
                            WhitespaceRules.AcceptsGluedContent(_source, nodes[end])
                        )
                    );
                    i = end;
                    continue;
                }

                // Unterminated: the verbatim run stops at the last non-whitespace content;
                // trailing whitespace goes through the normal edge-whitespace rules.
                var last = nodes.Count - 1;
                while (
                    last > i
                    && nodes[last] is TextNode tail
                    && tail.Text.All(RazorParser.IsWhitespace)
                )
                {
                    last--;
                }

                var verbatimEnd = nodes[last].End;
                var trailing = "";
                if (last > i && nodes[last] is TextNode lastText)
                {
                    var trimmed = lastText.Text.TrimEnd();
                    trailing = lastText.Text[trimmed.Length..];
                    verbatimEnd -= trailing.Length;
                }

                var lastNode = nodes[last];
                pieces.Add(
                    new ContentPiece(
                        D.Text(_source[node.Start..verbatimEnd]),
                        WhitespaceRules.Classify(node),
                        lastNode is TextNode
                            ? NodeWhitespace.Inline
                            : WhitespaceRules.Classify(lastNode),
                        WhitespaceRules.SwallowsLineEnd(_source, lastNode),
                        WhitespaceRules.AcceptsGluedContent(_source, lastNode)
                    )
                );
                AddTextPieces(trailing, pieces);
                i = last;
                continue;
            }

            if (node is TextNode text)
            {
                AddTextPieces(text.Text, pieces, text.Start);
                continue;
            }

            var printed = PrintNode(node);
            var kind = WhitespaceRules.Classify(node);
            pieces.Add(
                new ContentPiece(
                    node.Start == _leadingSpaceAt ? D.Concat(" ", printed) : printed,
                    kind,
                    kind,
                    WhitespaceRules.SwallowsLineEnd(_source, node),
                    WhitespaceRules.AcceptsGluedContent(_source, node)
                )
            );

            if (marker == IgnoreKind.Next)
            {
                var next = i + 1;
                if (
                    next < nodes.Count
                    && nodes[next] is TextNode whitespace
                    && whitespace.Text.All(RazorParser.IsWhitespace)
                )
                {
                    AddTextPieces(whitespace.Text, pieces);
                    next++;
                }

                if (next < nodes.Count && nodes[next] is not TextNode)
                {
                    var verbatim = D.Text(Source(nodes[next]));
                    pieces.Add(
                        new ContentPiece(
                            nodes[next].Start == _leadingSpaceAt
                                ? D.Concat(" ", verbatim)
                                : verbatim,
                            WhitespaceRules.Classify(nodes[next]),
                            WhitespaceRules.Classify(nodes[next]),
                            WhitespaceRules.SwallowsLineEnd(_source, nodes[next]),
                            WhitespaceRules.AcceptsGluedContent(_source, nodes[next])
                        )
                    );
                    i = next;
                }
                else
                {
                    i = next - 1;
                }
            }
        }

        return pieces;
    }

    private void AddTextPieces(string text, List<Piece> pieces, int offset = -1)
    {
        var i = 0;
        while (i < text.Length)
        {
            var start = i;
            if (RazorParser.IsWhitespace(text[i]))
            {
                var newlines = 0;
                while (i < text.Length && RazorParser.IsWhitespace(text[i]))
                {
                    if (text[i] == '\n')
                    {
                        newlines++;
                    }

                    i++;
                }

                if (pieces.Count > 0 && pieces[^1] is SpacePiece previous)
                {
                    pieces[^1] = new SpacePiece(
                        previous.Newlines + newlines,
                        previous.Text + text[start..i]
                    );
                }
                else
                {
                    pieces.Add(new SpacePiece(newlines, text[start..i]));
                }
            }
            else
            {
                while (i < text.Length && !RazorParser.IsWhitespace(text[i]))
                {
                    i++;
                }

                var word = text[start..i];
                pieces.Add(
                    new ContentPiece(
                        offset >= 0 && offset + start == _leadingSpaceAt ? " " + word : word,
                        NodeWhitespace.Inline
                    )
                );
            }
        }
    }

    private Doc PrintNode(RazorNode node) =>
        node switch
        {
            ElementNode element => PrintElement(element),
            DirectiveNode directive => D.Text(directive.Text.TrimEnd()),
            CodeDirectiveNode codeDirective => PrintCodeDirective(codeDirective),
            SectionNode section => PrintSection(section),
            CodeBlockNode codeBlock => PrintCodeBlock(codeBlock),
            ControlFlowNode controlFlow => PrintControlFlow(controlFlow),
            CSharpStatementNode statement => D.Text(statement.Text),
            ExplicitExpressionNode expression => PrintExplicitExpression(expression.Code),
            ImplicitExpressionNode expression => PrintImplicitExpression(expression.Code),
            TextualNode textual => D.Text(textual.Text),
            _ => throw new InvalidOperationException($"Unexpected node {node.GetType().Name}."),
        };

    private Doc PrintElement(ElementNode element)
    {
        var startTag = PrintStartTag(element);
        if (element.IsSelfClosing || HtmlElements.IsVoid(element.Name))
        {
            return startTag;
        }

        Doc endTag = element.HasEndTag ? "</" + element.Name + ">" : D.Empty;
        if (element.RawContent is not null)
        {
            return D.Concat(startTag, D.Text(element.RawContent), endTag);
        }

        if (WhitespaceRules.HasExactContent(element, _preserved))
        {
            return D.Concat(
                startTag,
                D.Text(WhitespaceRules.ContentSource(_source, element)),
                endTag
            );
        }

        if (element.HasVerbatimStartTag)
        {
            // Control flow in the start tag writes a '>' or glues the next line, so the content renders after markup
            // the formatter does not track: it is kept exactly as written.
            Doc content =
                element.Children.Count > 0
                    ? D.Text(WhitespaceRules.ContentSource(_source, element))
                    : D.Empty;
            return D.Concat(startTag, content, endTag);
        }

        _depth++;
        var keepText = _keepText;
        if (_options.KeepInlineText && !HtmlElements.IsComponent(element.Name))
        {
            // Inside an inline element text stays on its line; a block element inside one starts over.
            _keepText = !HtmlElements.IsBlock(element.Name);
        }

        var children = PrintMarkupChildren(
            element.Children,
            WhitespaceRules.IsBlockParent(element)
        );
        _keepText = keepText;
        _depth--;

        if (children.IsEmpty)
        {
            return D.Concat(startTag, endTag);
        }

        if (children.IsWhitespaceOnly)
        {
            return D.Group(startTag, children.Leading, endTag);
        }

        return D.Group(
            startTag,
            D.Indent(children.Leading, children.Body),
            children.Trailing,
            endTag
        );
    }

    private Doc PrintStartTag(ElementNode element)
    {
        if (element.HasVerbatimStartTag)
        {
            return D.Text(WhitespaceRules.StartTagSource(_source, element));
        }

        var close = element.IsSelfClosing
            ? (WhitespaceRules.IsSlashGluedToLastAttribute(_source, element) ? "/>" : " />")
            : ">";
        if (element.Attributes.Count == 0)
        {
            return D.Concat("<" + element.Name, close);
        }

        var attributes = element.Attributes.Select(attribute =>
            D.Concat(D.Line, PrintAttribute(element, attribute))
        );
        return D.Group("<" + element.Name, D.Indent(D.Concat(attributes)), close);
    }

    private Doc PrintAttribute(ElementNode element, AttributeNode attribute)
    {
        if (
            attribute.Value is not null
            && !_webImported
            && AttributeValueSplitter.DependsOnComponentsWeb(attribute.Name, element.Name)
        )
        {
            var rawQuote = attribute.Quote?.ToString() ?? "";
            return D.Text(attribute.Name + "=" + rawQuote + attribute.Value + rawQuote);
        }

        if (attribute.Value is null)
        {
            return D.Text(attribute.Name);
        }

        var quote = attribute.Quote?.ToString() ?? "";
        var parts = new List<Doc> { D.Text(attribute.Name + "=" + quote) };
        foreach (var part in attribute.Parts)
        {
            parts.Add(
                part switch
                {
                    AttributeTextPart text => D.Text(text.Text),
                    AttributeExpressionPart { Kind: AttributeExpressionKind.Explicit } expression =>
                        PrintExplicitExpression(expression.Code),
                    AttributeExpressionPart { Kind: AttributeExpressionKind.Implicit } expression =>
                        PrintImplicitExpression(expression.Code),
                    AttributeExpressionPart expression when _kind == RazorFileKind.Component =>
                        PrintCSharpExpression(expression.Code),
                    // Directive attributes only exist in components; in views the value is not C#.
                    AttributeExpressionPart expression => D.Text(expression.Code),
                    _ => throw new InvalidOperationException(
                        $"Unexpected attribute part {part.GetType().Name}."
                    ),
                }
            );
        }

        parts.Add(quote);
        return D.Concat(parts);
    }

    /// <summary>
    /// An implicit expression: CSharpier's line breaks when Razor would still scan the result as the same expression,
    /// otherwise the code as written. A break is only accepted when the scanner still consumes the whole candidate,
    /// so a top-level newline in a member chain falls back to one line.
    /// </summary>
    private Doc PrintImplicitExpression(string code)
    {
        var original = "@" + code;
        var layout = _csharp.FormatExpression(code);
        if (layout?.Flat is not { } flat)
        {
            return D.Text(original);
        }

        var candidate = "@" + flat;
        if (CSharpScanner.ScanImplicitExpression(candidate, 0) != candidate.Length)
        {
            return D.Text(original);
        }

        return new ConditionalDoc(new TextDoc(candidate), remaining =>
        {
            var lines = layout.Broken(remaining);
            if (lines.Count == 0)
            {
                return D.Text(original);
            }

            var broken = lines.ToList();
            broken[0] = "@" + broken[0];
            var text = string.Join("\n", broken);
            return CSharpScanner.ScanImplicitExpression(text, 0) == text.Length
                ? Lines(broken)
                : D.Text(original);
        });
    }

    private Doc PrintExplicitExpression(string code) =>
        D.Concat("@(", PrintCSharpExpression(code), ")");

    /// <summary>A C# expression formatted by CSharpier: flat when it fits, otherwise CSharpier's line breaks.</summary>
    private Doc PrintCSharpExpression(string code)
    {
        var layout = _csharp.FormatExpression(code);
        if (layout is null)
        {
            return D.Text(code);
        }

        return new ConditionalDoc(
            layout.Flat is null ? null : new TextDoc(layout.Flat),
            remaining => Lines(layout.Broken(remaining))
        );
    }

    private string Source(RazorNode node) => _source[node.Start..node.End];
}
