namespace Razorpier.Core.Syntax;

/// <summary>What Razor renders at the very start and end of a document, where whitespace is output rather than free.</summary>
internal readonly record struct DocumentEdges(
    bool KeepLeadingNewline,
    bool KeepTrailingBlankLine,
    int LeadingSpaceAt = -1
)
{
    /// <summary>
    /// Razor renders document-edge whitespace except the one newline it swallows after a directive line, a closing
    /// <c>}</c> (code block, control flow, section) or a Razor comment on its own line. The printer and the validator
    /// both use this, so what the formatter keeps is exactly what the validator requires.
    /// </summary>
    public static DocumentEdges Compute(RazorDocument document) =>
        new(
            KeepsLeadingNewline(document),
            KeepsTrailingBlankLine(document),
            FindLeadingSpace(document)
        );

    /// <summary>
    /// Views only: the start of the first rendered content when Razor renders spaces or tabs right before it and it is
    /// inline (text, an expression, an HTML comment or an inline element), else -1. Razor swallows a line that renders nothing (a
    /// directive, a markup-free <c>@{ }</c>, a Razor comment) with its indentation and newline, so the indentation of
    /// the line after it is the first output. Before inline content that whitespace is visible, so one space is kept.
    /// Blank lines between swallowed lines are rendered too, but they only precede indentation that follows a swallowed
    /// line, which is still output on its own (the printer would otherwise drop it), so it keeps its space as well.
    /// </summary>
    private static int FindLeadingSpace(RazorDocument document)
    {
        if (document.Kind != RazorFileKind.View)
        {
            return -1;
        }

        var source = document.Source;
        var position = 0;
        var atStartOrAfterSwallowedLine = true;
        while (position < source.Length)
        {
            var content = position;
            while (content < source.Length && source[content] is ' ' or '\t')
            {
                content++;
            }

            if (content < source.Length && source[content] == '\n')
            {
                position = content + 1;
                atStartOrAfterSwallowedLine = false;
                continue;
            }

            if (content >= source.Length || RazorParser.IsWhitespace(source[content]))
            {
                return -1;
            }

            var node = TopLevelNodeAt(document, content);
            if (node is not null && node.Start == content && RendersNothing(node))
            {
                var next = AfterSwallowedNewline(source, node.End);
                if (next == node.End)
                {
                    return -1;
                }

                position = next;
                atStartOrAfterSwallowedLine = true;
                continue;
            }

            var inline = node switch
            {
                ElementNode element => element.Start == content
                    && !HtmlElements.IsBlock(element.Name),
                ImplicitExpressionNode or ExplicitExpressionNode or HtmlCommentNode => node.Start
                    == content,
                TextNode => true,
                _ => false,
            };
            return content > position && inline && atStartOrAfterSwallowedLine ? content : -1;
        }

        return -1;
    }

    /// <summary>
    /// A file that starts with whitespace containing a newline keeps exactly one newline at its start. Razor renders
    /// that whitespace unless a swallowed line or a block boundary hides it; keeping one newline is always safe and
    /// keeps the rule simple (it used to be dropped before a first block element or doctype).
    /// </summary>
    private static bool KeepsLeadingNewline(RazorDocument document)
    {
        var source = document.Source;
        var first = 0;
        while (first < source.Length && RazorParser.IsWhitespace(source[first]))
        {
            first++;
        }

        return first > 0 && first < source.Length && source.AsSpan(0, first).Contains('\n');
    }

    private static bool KeepsTrailingBlankLine(RazorDocument document)
    {
        var source = document.Source;
        var end = source.Length;
        while (end > 0 && RazorParser.IsWhitespace(source[end - 1]))
        {
            end--;
        }

        if (end == 0 || end == source.Length)
        {
            return false;
        }

        var last = TopLevelNodeAt(document, end - 1);
        if (last is null || !WhitespaceRules.SwallowsLineEnd(source, last))
        {
            return false;
        }

        // Whitespace after the swallowed newline is rendered; one blank line keeps it, whatever comes before the node.
        var afterNewline = AfterSwallowedNewline(source, last.End);
        return afterNewline != last.End && afterNewline < source.Length;
    }

    /// <summary>The top-level child of <paramref name="document"/> that contains <paramref name="position"/>, or null.
    /// Only document-level children are searched; use a recursive search for nested nodes.</summary>
    private static RazorNode? TopLevelNodeAt(RazorDocument document, int position)
    {
        foreach (var node in document.Children)
        {
            if (node.Start <= position && position < node.End)
            {
                return node;
            }
        }

        return null;
    }

    /// <summary>The index after the newline Razor swallows following a construct that ends at <paramref name="end"/>, or <paramref name="end"/> when none.</summary>
    private static int AfterSwallowedNewline(string source, int end)
    {
        var i = end;
        while (i < source.Length && source[i] is ' ' or '\t' or '\f')
        {
            i++;
        }

        return i < source.Length && source[i] == '\n' ? i + 1 : end;
    }

    /// <summary>True for a node that writes nothing where it stands: directives, <c>@code</c>, sections, Razor comments and markup-free <c>@{ }</c>.</summary>
    private static bool RendersNothing(RazorNode node) =>
        node switch
        {
            DirectiveNode or CodeDirectiveNode or SectionNode or RazorCommentNode => true,
            CodeBlockNode block => !ContainsMarkup(block.Items),
            _ => false,
        };

    private static bool ContainsMarkup(IReadOnlyList<RazorNode> items) =>
        items.Any(item =>
            item switch
            {
                ElementNode or MarkupLineNode => true,
                BlockNode block => ContainsMarkup(block.Items),
                ControlFlowNode flow => flow.Clauses.Any(clause => ContainsMarkup(clause.Body)),
                _ => false,
            }
        );
}
