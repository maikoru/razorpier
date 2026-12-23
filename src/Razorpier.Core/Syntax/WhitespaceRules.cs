namespace Razorpier.Core.Syntax;

/// <summary>How a node in markup context affects the whitespace next to it.</summary>
internal enum NodeWhitespace
{
    /// <summary>Text, inline/unknown/custom elements, components, <c>&lt;text&gt;</c>, expressions, HTML comments.</summary>
    Inline,

    /// <summary>Known HTML block elements, directives and the doctype.</summary>
    Block,

    /// <summary>
    /// Razor code constructs (control flow, <c>@{ }</c>, <c>@code</c>, <c>@section</c>) and Razor
    /// comments. Razor treats whitespace before them differently at the start of a line (code) than mid-line
    /// (markup), and swallows the newline after them, so the kind of the adjacent whitespace is significant.
    /// </summary>
    Code,
}

/// <summary>What the formatter may do with a whitespace run (or its absence) at a position.</summary>
internal enum GapRule
{
    /// <summary>Whitespace may be added at a line break or removed (block context).</summary>
    Free,

    /// <summary>Presence is preserved: none stays none, any run stays a single space or line break.</summary>
    Presence,

    /// <summary>Kind is preserved: none stays none, spaces stay one space, a run with a newline stays a line break.</summary>
    Kind,
}

/// <summary>
/// The whitespace after code that swallows its line ending (<see cref="WhitespaceRules.SwallowsLineEnd"/>) where the
/// output before the code does not end in whitespace, so what renders there is significant.
/// </summary>
internal enum SwallowedGap
{
    /// <summary>Not such a run: the usual gap rules apply.</summary>
    None,

    /// <summary>Only the swallowed line ending: the next content is glued to the output before the code.</summary>
    Glued,

    /// <summary>Whitespace remains after the swallowed line ending: some must remain.</summary>
    Rendered,
}

/// <summary>The single whitespace classification shared by the printer and the validator.</summary>
internal static class WhitespaceRules
{
    public static NodeWhitespace Classify(RazorNode node) =>
        node switch
        {
            ElementNode element => HtmlElements.IsBlock(element.Name)
                ? NodeWhitespace.Block
                : NodeWhitespace.Inline,
            DirectiveNode or DoctypeNode => NodeWhitespace.Block,
            ControlFlowNode
            or CodeBlockNode
            or CodeDirectiveNode
            or SectionNode
            or RazorCommentNode => NodeWhitespace.Code,
            _ => NodeWhitespace.Inline,
        };

    /// <summary>Whether whitespace at the edges of this element's children is free.</summary>
    public static bool IsBlockParent(ElementNode element) => HtmlElements.IsBlock(element.Name);

    /// <summary>
    /// An element whose content is kept exactly: one matched by <paramref name="preserved"/> (the
    /// <c>preserveContent</c> setting, for tag helpers and components that read their child content, and the
    /// <c>preserveClasses</c> setting, for classes such as <c>whitespace-pre</c> that make whitespace visible), or an
    /// <c>option</c>. In views MVC's OptionTagHelper compares the content of an option without a value, as written,
    /// with the selected values, so a whitespace change in it can change which option is selected; in components the
    /// content is emitted as written, and an option without a value takes its text as the value.
    /// </summary>
    public static bool HasExactContent(ElementNode element, PreservedContent preserved) =>
        element.HasEndTag
        && element.Children.Count > 0
        && (
            string.Equals(element.Name, "option", StringComparison.OrdinalIgnoreCase)
            || preserved.Matches(element)
        );

    /// <summary>The source of an element's content, from the end of its start tag to the start of its end tag.</summary>
    public static string ContentSource(string source, ElementNode element) =>
        source[element.Children[0].Start..element.Children[^1].End];

    /// <summary>The source of a start tag, for <see cref="ElementNode.HasVerbatimStartTag"/>.</summary>
    public static string StartTagSource(string source, ElementNode element) =>
        source[element.Start..element.StartTagEnd];

    /// <summary>The rule for whitespace between two sibling nodes in markup context.</summary>
    public static GapRule Between(NodeWhitespace left, NodeWhitespace right) =>
        left == NodeWhitespace.Code || right == NodeWhitespace.Code ? GapRule.Kind
        : left == NodeWhitespace.Block || right == NodeWhitespace.Block ? GapRule.Free
        : GapRule.Presence;

    /// <summary>
    /// Whitespace-sensitive markup in code context: an <c>@:</c> line or a non-block element other than
    /// <c>&lt;text&gt;</c>. Razor emits the spaces before it on its line and the whitespace after it up to and
    /// including the end of the line, so whether that whitespace exists is significant. <c>&lt;text&gt;</c> emits
    /// neither, and whitespace next to a block element is not rendered.
    /// </summary>
    public static bool IsCodeMarkup(RazorNode node) =>
        node is MarkupLineNode
        || (
            node is ElementNode element
            && element.Name != "text"
            && !HtmlElements.IsBlock(element.Name)
        );

    /// <summary>True when spaces or tabs directly precede code-context markup on its line.</summary>
    public static bool HasCodeMarkupLeadingSpace(string source, RazorNode node) =>
        node.Start > 0 && source[node.Start - 1] is ' ' or '\t' or '\f';

    /// <summary>True when whitespace (including a newline) directly follows code-context markup.</summary>
    public static bool HasCodeMarkupTrailingSpace(string source, RazorNode node) =>
        node.End < source.Length && RazorParser.IsWhitespace(source[node.End]);

    /// <summary>
    /// True when a self-closing element's <c>/&gt;</c> follows its last attribute with no rendered whitespace and that
    /// attribute can end in markup Razor writes as-is: an unquoted value, or a value-less <c>@</c> attribute (an
    /// expression, a verbatim <c>@name = value</c>, or control flow). HTML gives such a slash to the attribute value
    /// (<c>y/&gt;</c> sets the value <c>y/</c>), so a space before it would change the page. Razor swallows the line
    /// ending (spaces, tabs and one newline) after control flow, which leaves the slash glued as well.
    /// </summary>
    public static bool IsSlashGluedToLastAttribute(string source, ElementNode element)
    {
        if (!element.IsSelfClosing || element.Attributes.Count == 0)
        {
            return false;
        }

        var last = element.Attributes[^1];
        if (last.Quote is not null || (last.Value is null && !last.Name.StartsWith('@')))
        {
            return false;
        }

        var gap = source.AsSpan(last.End, element.End - 2 - last.End);
        return gap.IsEmpty || (last.IsControlFlow && gap.TrimStart(" \t\f").SequenceEqual("\n"));
    }

    /// <summary>
    /// Code in markup after which Razor swallows the line ending (spaces, tabs and one newline), wherever it sits on
    /// its line: control flow, <c>@{ }</c>, <c>@code</c>/<c>@functions</c>, <c>@section</c> and line directives; a Razor
    /// comment only when it is on its own line (in the middle of a line the line ending after it is rendered).
    /// </summary>
    public static bool SwallowsLineEnd(string source, RazorNode node) =>
        node switch
        {
            ControlFlowNode or CodeBlockNode or CodeDirectiveNode or SectionNode or DirectiveNode =>
                true,
            RazorCommentNode => StartsLine(source, node.Start),
            _ => false,
        };

    /// <summary>
    /// Code ending in its closing brace (control flow, <c>@{ }</c>, <c>@code</c>, <c>@section</c>) or in the <c>;</c> of
    /// <c>do { } while (x);</c>: content may follow it directly, which renders the same as content after the line
    /// ending Razor swallows there. Directives consume the rest of their line and <c>do { } while (x)</c> without a
    /// <c>;</c> would take one written right after it, so neither qualifies.
    /// </summary>
    public static bool AcceptsGluedContent(string source, RazorNode node) =>
        node is ControlFlowNode or CodeBlockNode or CodeDirectiveNode or SectionNode
        && node.End > node.Start
        && source[node.End - 1] is '}' or ';';

    /// <summary>True when only spaces or tabs precede <paramref name="start"/> on its line.</summary>
    public static bool StartsLine(string source, int start)
    {
        var i = start;
        while (i > 0 && source[i - 1] is ' ' or '\t' or '\f')
        {
            i--;
        }

        return i == 0 || source[i - 1] == '\n';
    }

    /// <summary>The length of the line ending Razor swallows at the start of a whitespace run after such code, or 0.</summary>
    public static int SwallowedLength(string whitespace)
    {
        var i = 0;
        while (i < whitespace.Length && whitespace[i] is ' ' or '\t' or '\f')
        {
            i++;
        }

        if (i < whitespace.Length && whitespace[i] == '\r')
        {
            i++;
        }

        return i < whitespace.Length && whitespace[i] == '\n' ? i + 1 : 0;
    }

    /// <summary>
    /// Whether the output rendered right before code that swallows its line ending already ends in whitespace.
    /// <paramref name="before"/> is the whitespace run directly before the code (null when content or the parent's
    /// start precedes it) and <paramref name="beforeFollowsSwallowingCode"/> whether that run itself follows such code
    /// (its line ending is then swallowed too). Indentation before code at the start of a line is not rendered.
    /// </summary>
    public static bool RenderedWhitespaceBefore(string? before, bool beforeFollowsSwallowingCode)
    {
        if (before is null)
        {
            return false;
        }

        var rendered = beforeFollowsSwallowingCode ? before[SwallowedLength(before)..] : before;
        if (before.Contains('\n'))
        {
            rendered = rendered.TrimEnd(' ', '\t', '\f');
        }

        return rendered.Length > 0;
    }

    /// <summary>
    /// How the whitespace run <paramref name="after"/> renders when it follows code that swallows its line ending
    /// (<see cref="SwallowsLineEnd"/>): only what comes after the swallowed line ending is output, less the indentation
    /// before code (<paramref name="next"/> is <see cref="NodeWhitespace.Code"/>) that starts the next line.
    /// <see cref="SwallowedGap.None"/> (the usual gap rules apply) when no line ending is swallowed, when the output
    /// before the code already ends in whitespace (<see cref="RenderedWhitespaceBefore"/>), or when the run is not
    /// visible: next to a block-level node, or at the end of a block parent (<paramref name="next"/> is null at the end),
    /// and at the start of the document (<paramref name="atDocumentStart"/>: only whitespace and such code precede the
    /// code), where <see cref="DocumentEdges"/> decides what is kept (components do not render it).
    /// </summary>
    public static SwallowedGap AfterSwallowingCode(
        string after,
        string? before,
        bool beforeFollowsSwallowingCode,
        NodeWhitespace? next,
        bool parentIsBlock,
        bool atDocumentStart
    )
    {
        var swallowed = SwallowedLength(after);
        if (
            swallowed == 0
            || atDocumentStart
            || next == NodeWhitespace.Block
            || (next is null && parentIsBlock)
            || RenderedWhitespaceBefore(before, beforeFollowsSwallowingCode)
        )
        {
            return SwallowedGap.None;
        }

        var rendered = after[swallowed..];
        if (next == NodeWhitespace.Code)
        {
            rendered = rendered.TrimEnd(' ', '\t', '\f');
        }

        return rendered.Length == 0 ? SwallowedGap.Glued : SwallowedGap.Rendered;
    }

    /// <summary>The rule for whitespace between a parent's start or end and its first or last child.</summary>
    public static GapRule Edge(bool parentIsBlock, NodeWhitespace child) =>
        parentIsBlock ? GapRule.Free
        : child == NodeWhitespace.Code ? GapRule.Kind
        : GapRule.Presence;
}
