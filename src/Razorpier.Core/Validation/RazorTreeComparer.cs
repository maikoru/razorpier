using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Razorpier.Core.Syntax;

namespace Razorpier.Core.Validation;

internal static partial class RazorTreeComparer
{
    private const string Space = "<ws>";
    private const string Newline = "<nl>";

    /// <param name="preserveContent">Elements whose content is compared exactly (the <c>preserveContent</c> and <c>preserveClasses</c> settings).</param>
    public static string? Compare(
        RazorDocument original,
        RazorDocument formatted,
        PreservedContent? preserveContent = null
    )
    {
        var preserved = preserveContent ?? PreservedContent.None;
        var expected = Canonicalize(original, preserved);
        var actual = Canonicalize(formatted, preserved);
        var count = Math.Min(expected.Count, actual.Count);
        for (var i = 0; i < count; i++)
        {
            if (expected[i] != actual[i])
            {
                return $"Formatting would change the document at token {i}: expected '{expected[i]}' but found '{actual[i]}'.";
            }
        }

        return expected.Count == actual.Count
            ? null
            : $"Formatting would change the document: expected {expected.Count} tokens but found {actual.Count}.";
    }

    internal static List<string> Canonicalize(RazorDocument document, PreservedContent preserved)
    {
        var tokens = new List<string>();
        var edges = DocumentEdges.Compute(document);
        if (edges.KeepLeadingNewline)
        {
            tokens.Add("<doc-start-nl>");
        }

        if (edges.LeadingSpaceAt >= 0)
        {
            tokens.Add("<doc-start-space>");
        }

        AddMarkup(
            document.Source,
            document.Kind,
            preserved,
            document.Children,
            parentIsBlock: true,
            tokens,
            isDocument: true
        );
        if (edges.KeepTrailingBlankLine)
        {
            tokens.Add("<doc-end-blank>");
        }

        return tokens;
    }

    /// <summary>A content item (with its edge classes) or a whitespace run.</summary>
    private readonly record struct Item(
        List<string> Tokens,
        bool IsSpace,
        bool HasNewline,
        NodeWhitespace Left,
        NodeWhitespace Right,
        string Text = "",
        bool SwallowsLineEnd = false
    );

    private static void AddMarkup(
        string source,
        RazorFileKind kind,
        PreservedContent preserved,
        IReadOnlyList<RazorNode> nodes,
        bool parentIsBlock,
        List<string> tokens,
        bool isDocument = false
    )
    {
        var items = new List<Item>();
        foreach (var node in nodes)
        {
            if (node is TextNode text)
            {
                foreach (var (part, isSpace) in SplitText(text.Text))
                {
                    if (!isSpace)
                    {
                        items.Add(
                            new Item(
                                ["w:" + part],
                                false,
                                false,
                                NodeWhitespace.Inline,
                                NodeWhitespace.Inline
                            )
                        );
                    }
                    else if (items.Count > 0 && items[^1].IsSpace)
                    {
                        items[^1] = items[^1] with
                        {
                            HasNewline = items[^1].HasNewline || part.Contains('\n'),
                            Text = items[^1].Text + part,
                        };
                    }
                    else
                    {
                        items.Add(
                            new Item(
                                [],
                                true,
                                part.Contains('\n'),
                                NodeWhitespace.Inline,
                                NodeWhitespace.Inline,
                                part
                            )
                        );
                    }
                }

                continue;
            }

            var nodeTokens = new List<string>();
            AddNode(source, kind, preserved, node, nodeTokens);
            var whitespace = WhitespaceRules.Classify(node);
            items.Add(
                new Item(
                    nodeTokens,
                    false,
                    false,
                    whitespace,
                    whitespace,
                    SwallowsLineEnd: WhitespaceRules.SwallowsLineEnd(source, node)
                )
            );
        }

        if (items.Count == 1 && items[0].IsSpace)
        {
            if (!parentIsBlock)
            {
                tokens.Add(Space);
            }

            return;
        }

        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (!item.IsSpace)
            {
                tokens.AddRange(item.Tokens);
                continue;
            }

            if (i > 0 && items[i - 1].SwallowsLineEnd)
            {
                // Razor swallows the line ending after the code: glued content and rendered whitespace differ there, and
                // glued content renders the same as content right after the code.
                var gap = WhitespaceRules.AfterSwallowingCode(
                    item.Text,
                    i >= 2 && items[i - 2].IsSpace ? items[i - 2].Text : null,
                    i >= 3 && items[i - 3].SwallowsLineEnd,
                    i + 1 < items.Count ? items[i + 1].Left : null,
                    parentIsBlock,
                    isDocument
                        && items
                            .Take(i - 1)
                            .All(previous => previous.IsSpace || previous.SwallowsLineEnd)
                );
                if (gap == SwallowedGap.Glued)
                {
                    continue;
                }

                if (gap == SwallowedGap.Rendered)
                {
                    tokens.Add("<rendered>");
                }
            }

            var rule =
                i == 0 ? WhitespaceRules.Edge(parentIsBlock, items[i + 1].Left)
                : i == items.Count - 1 ? WhitespaceRules.Edge(parentIsBlock, items[i - 1].Right)
                : WhitespaceRules.Between(items[i - 1].Right, items[i + 1].Left);

            switch (rule)
            {
                case GapRule.Presence:
                    tokens.Add(Space);
                    break;
                case GapRule.Kind:
                    tokens.Add(item.HasNewline ? Newline : Space);
                    break;
            }
        }
    }

    private static void AddNode(
        string source,
        RazorFileKind kind,
        PreservedContent preserved,
        RazorNode node,
        List<string> tokens
    )
    {
        switch (node)
        {
            case ElementNode element when element.HasVerbatimStartTag:
                tokens.Add("<" + element.Name);
                tokens.Add("start-tag:" + WhitespaceRules.StartTagSource(source, element));
                if (element.RawContent is not null)
                {
                    tokens.Add("raw:" + element.RawContent);
                }
                else if (element.Children.Count > 0)
                {
                    // The content renders after markup written by the control flow: it is compared exactly.
                    tokens.Add("exact:" + WhitespaceRules.ContentSource(source, element));
                }

                tokens.Add(element.HasEndTag ? "</" + element.Name : "<unclosed>");
                break;
            case ElementNode element:
                tokens.Add("<" + element.Name);
                foreach (var attribute in element.Attributes)
                {
                    tokens.Add(
                        $"attr:{attribute.Name}={attribute.Quote}{(attribute.Value is null ? "\0" : "")}"
                    );
                    foreach (var part in attribute.Parts)
                    {
                        switch (part)
                        {
                            case AttributeTextPart text:
                                tokens.Add("attr-text:" + text.Text);
                                break;
                            case AttributeExpressionPart expression:
                                tokens.Add("attr-expr:" + expression.Kind);
                                AddCSharp(expression.Code, tokens);
                                tokens.Add("end-attr-expr");
                                break;
                        }
                    }

                    tokens.Add("end-attr");
                }

                if (element.IsSelfClosing)
                {
                    // HTML gives a slash glued to an unquoted value or @-attribute to that value.
                    tokens.Add(
                        WhitespaceRules.IsSlashGluedToLastAttribute(source, element)
                            ? "glued/>"
                            : "/>"
                    );
                }

                if (element.RawContent is not null)
                {
                    tokens.Add("raw:" + element.RawContent);
                }
                else if (WhitespaceRules.HasExactContent(element, preserved))
                {
                    tokens.Add("exact:" + WhitespaceRules.ContentSource(source, element));
                }
                else
                {
                    AddMarkup(
                        source,
                        kind,
                        preserved,
                        element.Children,
                        WhitespaceRules.IsBlockParent(element),
                        tokens
                    );
                }

                tokens.Add(element.HasEndTag ? "</" + element.Name : "<unclosed>");
                break;
            case DirectiveNode directive:
                tokens.Add("directive:" + directive.Text.TrimEnd());
                break;
            case MarkupLineNode line:
                tokens.Add("line:" + line.Text.TrimEnd());
                break;
            case CodeDirectiveNode code:
                tokens.Add("code:" + code.Keyword);
                AddCodeWithTemplates(kind, preserved, code.Code, tokens);
                tokens.Add("end-code");
                break;
            case SectionNode section:
                tokens.Add("section:" + section.Name);
                AddMarkup(source, kind, preserved, section.Children, parentIsBlock: true, tokens);
                tokens.Add("end-section");
                break;
            case CodeBlockNode block:
                tokens.Add("block");
                AddCodeItems(source, kind, preserved, block.Items, tokens);
                tokens.Add("end-block");
                break;
            case ControlFlowNode flow:
                tokens.Add(flow.HasAt ? "@flow" : "flow");
                foreach (var clause in flow.Clauses)
                {
                    tokens.Add("clause:" + clause.Keyword);
                    AddCSharp(clause.Header, tokens);
                    AddCodeItems(source, kind, preserved, clause.Body, tokens);
                    tokens.Add("end-clause");
                }

                if (flow.WhileTail is { } tail)
                {
                    tokens.Add("while");
                    AddCSharp(tail.Condition, tokens);
                    tokens.Add(tail.HasSemicolon ? "while;" : "while-no-semicolon");
                }

                break;
            case CSharpStatementNode statement:
                AddCSharp(statement.Text, tokens);
                break;
            case ExplicitExpressionNode expression:
                tokens.Add("@(");
                AddCSharp(expression.Code, tokens);
                tokens.Add(")");
                break;
            case SwitchLabelNode label:
                tokens.Add("label");
                AddCSharp(label.Text, tokens);
                tokens.Add("end-label");
                break;
            case BlockNode block:
                tokens.Add("{");
                AddCodeItems(source, kind, preserved, block.Items, tokens);
                tokens.Add("}");
                break;
            case ImplicitExpressionNode expression:
                tokens.Add("@");
                AddCSharp(expression.Code, tokens);
                tokens.Add("end-@");
                break;
            case TextualNode textual:
                tokens.Add(node.GetType().Name + ":" + textual.Text);
                break;
            default:
                throw new InvalidOperationException($"Unexpected node {node.GetType().Name}.");
        }
    }

    private static void AddCodeItems(
        string source,
        RazorFileKind kind,
        PreservedContent preserved,
        IReadOnlyList<RazorNode> items,
        List<string> tokens
    )
    {
        foreach (var item in items)
        {
            var isMarkup = WhitespaceRules.IsCodeMarkup(item);
            if (isMarkup && WhitespaceRules.HasCodeMarkupLeadingSpace(source, item))
            {
                tokens.Add("<lead>");
            }

            AddNode(source, kind, preserved, item, tokens);
            if (isMarkup && WhitespaceRules.HasCodeMarkupTrailingSpace(source, item))
            {
                tokens.Add("<trail>");
            }
        }
    }

    /// <summary>
    /// C# compared token by token; markup templates (<c>@&lt;p&gt;...&lt;/p&gt;</c>) in it compared as markup, and the
    /// whitespace after each, which Razor emits as markup, verbatim.
    /// </summary>
    private static void AddCodeWithTemplates(
        RazorFileKind kind,
        PreservedContent preserved,
        string code,
        List<string> tokens
    )
    {
        var position = 0;
        foreach (var (start, end) in CodeTemplates.Find(code) ?? [])
        {
            AddCSharp(code[position..start], tokens);
            var (template, tail) = CodeTemplates.SplitTail(code[start..end]);
            var markup = template[1..];
            RazorDocument? document;
            try
            {
                document = RazorParser.Parse(markup, kind);
            }
            catch (RazorParseException)
            {
                document = null;
            }

            if (document is { Children: [ElementNode] })
            {
                tokens.Add("template");
                AddMarkup(markup, kind, preserved, document.Children, parentIsBlock: true, tokens);
                tokens.Add("end-template:" + tail);
            }
            else
            {
                tokens.Add("template:" + CodeTemplates.NormalizeStartTag(code[start..end]));
            }

            position = end;
        }

        AddCSharp(code[position..], tokens);
    }

    private static void AddCSharp(string code, List<string> tokens) =>
        AddCSharpTokens(SyntaxFactory.ParseTokens(code).ToList(), tokens);

    private static void AddCSharpTokens(List<SyntaxToken> lexed, List<string> tokens)
    {
        for (var i = 0; i < lexed.Count; i++)
        {
            var token = lexed[i];
            var runEnd = ModifierRunEnd(lexed, i);
            if (runEnd > i + 1)
            {
                // CSharpier puts modifiers in its canonical order; the order does not change the program.
                AddTrivia(token.LeadingTrivia, tokens);
                tokens.AddRange(
                    lexed[i..runEnd]
                        .Select(modifier => "cs:" + modifier.Text)
                        .Order(StringComparer.Ordinal)
                );
                AddTrivia(lexed[runEnd - 1].TrailingTrivia, tokens);
                i = runEnd - 1;
                continue;
            }

            AddTrivia(token.LeadingTrivia, tokens);
            if (
                token.IsKind(SyntaxKind.InterpolatedStringToken)
                && TryParseInterpolation(token.Text, out var inner)
            )
            {
                // The lexer returns an interpolated string as one token; compare the holes token by token so
                // their whitespace is free while the literal text is still compared exactly.
                AddCSharpTokens(inner, tokens);
            }
            else if (!token.IsKind(SyntaxKind.EndOfFileToken) && !IsTrailingComma(lexed, i))
            {
                tokens.Add("cs:" + token.Text);
            }

            AddTrivia(token.TrailingTrivia, tokens);
        }
    }

    /// <summary>
    /// The end of a run of two or more adjacent modifiers starting at <paramref name="start"/>, separated only by
    /// whitespace, or <paramref name="start"/> when there is none. A run must contain a modifier that is a reserved
    /// keyword other than <c>new</c>, so that <c>new</c> as an operator and contextual words used as identifiers
    /// (<c>new async()</c>) never form one.
    /// </summary>
    private static int ModifierRunEnd(List<SyntaxToken> lexed, int start)
    {
        var end = start;
        var anchored = false;
        while (end < lexed.Count && IsModifier(lexed[end], out var reserved))
        {
            if (
                end > start
                && !(
                    IsWhitespaceOnly(lexed[end - 1].TrailingTrivia)
                    && IsWhitespaceOnly(lexed[end].LeadingTrivia)
                )
            )
            {
                break;
            }

            anchored |= reserved;
            end++;
        }

        return end - start >= 2 && anchored ? end : start;
    }

    private static bool IsModifier(SyntaxToken token, out bool reserved)
    {
        reserved =
            token.Kind()
                is SyntaxKind.PublicKeyword
                    or SyntaxKind.PrivateKeyword
                    or SyntaxKind.ProtectedKeyword
                    or SyntaxKind.InternalKeyword
                    or SyntaxKind.StaticKeyword
                    or SyntaxKind.ReadOnlyKeyword
                    or SyntaxKind.SealedKeyword
                    or SyntaxKind.AbstractKeyword
                    or SyntaxKind.VirtualKeyword
                    or SyntaxKind.OverrideKeyword
                    or SyntaxKind.ExternKeyword
                    or SyntaxKind.UnsafeKeyword
                    or SyntaxKind.VolatileKeyword;
        return reserved
            || token.IsKind(SyntaxKind.NewKeyword)
            || (
                token.IsKind(SyntaxKind.IdentifierToken)
                && token.Text is "required" or "async" or "partial" or "file"
            );
    }

    private static bool IsWhitespaceOnly(SyntaxTriviaList trivia) =>
        trivia.All(item =>
            item.IsKind(SyntaxKind.WhitespaceTrivia) || item.IsKind(SyntaxKind.EndOfLineTrivia)
        );

    private static bool TryParseInterpolation(string text, out List<SyntaxToken> tokens)
    {
        var expression = SyntaxFactory.ParseExpression(text);
        if (expression.ContainsDiagnostics || expression.ToFullString() != text)
        {
            tokens = [];
            return false;
        }

        tokens = expression.DescendantTokens().ToList();
        return true;
    }

    private static bool IsTrailingComma(List<SyntaxToken> tokens, int index) =>
        tokens[index].IsKind(SyntaxKind.CommaToken)
        && index + 1 < tokens.Count
        && tokens[index + 1].Kind()
            is SyntaxKind.CloseBraceToken
                or SyntaxKind.CloseBracketToken
                or SyntaxKind.CloseParenToken;

    private static void AddTrivia(SyntaxTriviaList trivia, List<string> tokens)
    {
        foreach (var item in trivia)
        {
            if (
                item.IsKind(SyntaxKind.SingleLineCommentTrivia)
                || item.IsKind(SyntaxKind.MultiLineCommentTrivia)
                || item.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)
                || item.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia)
                || item.IsKind(SyntaxKind.DisabledTextTrivia)
                || item.IsDirective
            )
            {
                tokens.Add("trivia:" + WhitespaceRun().Replace(item.ToFullString().Trim(), " "));
            }
        }
    }

    private static IEnumerable<(string Text, bool IsSpace)> SplitText(string text)
    {
        var i = 0;
        while (i < text.Length)
        {
            var start = i;
            var isSpace = RazorParser.IsWhitespace(text[i]);
            while (i < text.Length && RazorParser.IsWhitespace(text[i]) == isSpace)
            {
                i++;
            }

            yield return (text[start..i], isSpace);
        }
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRun();
}
