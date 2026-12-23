using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Razorpier.Verification;

/// <summary>
/// Reduces generated C# to what affects rendering: merged markup literals (whitespace-normalised outside raw
/// elements) and every other C# token exactly. Whitespace, comments, #line and other trivia are ignored, and so are
/// Blazor builder sequence numbers, source offsets and lengths, and tag helper unique ids.
/// </summary>
internal static partial class EmittedCode
{
    private static readonly HashSet<string> MarkupMethods = new(StringComparer.Ordinal)
    {
        "WriteLiteral",
        "AddMarkupContent",
        "AddContent",
    };

    private static readonly Dictionary<string, int[]> SourceOffsetArguments = new(
        StringComparer.Ordinal
    )
    {
        ["BeginWriteAttribute"] = [2, 4],
        ["WriteAttributeValue"] = [1, 3, 4],
        // AddHtmlAttributeValue(prefix, prefixOffset, value, valueOffset, valueLength, isLiteral): the attribute value
        // parts of a tag helper element. BeginAddHtmlAttributeValues(context, name, count, style) has no offset: its
        // count is the number of parts and stays exact.
        ["AddHtmlAttributeValue"] = [1, 3, 4],
    };

    /// <summary>The receiver of the Begin/End calls that open and close a tag helper element.</summary>
    private const string TagHelperScopeManager = "__tagHelperScopeManager";

    public static List<string> Canonicalize(string generated)
    {
        var root = CSharpSyntaxTree.ParseText(generated).GetRoot();
        var markupStatements = new Dictionary<int, (int End, string Text)>();
        var contentStatements = new HashSet<int>();
        foreach (var statement in root.DescendantNodes().OfType<ExpressionStatementSyntax>())
        {
            if (MarkupText(statement) is { } text)
            {
                markupStatements[statement.SpanStart] = (statement.Span.End, text);
                if (InvokedName((InvocationExpressionSyntax)statement.Expression) == "AddContent")
                {
                    contentStatements.Add(statement.SpanStart);
                }
            }
        }

        var edges = TagHelperEdges(root, markupStatements);
        edges.Content.UnionWith(contentStatements);

        var skipped = new HashSet<int>();
        foreach (var invocation in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            if (
                invocation.Expression
                    is MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax receiver }
                && receiver.Identifier.Text.StartsWith("__builder", StringComparison.Ordinal)
                && invocation.ArgumentList.Arguments.FirstOrDefault()?.Expression
                    is LiteralExpressionSyntax literal
                && literal.IsKind(SyntaxKind.NumericLiteralExpression)
            )
            {
                skipped.Add(literal.Token.SpanStart);
            }
        }

        // Legacy attribute writers carry source offsets and lengths, which move whenever formatting does. The prefix
        // of BeginWriteAttribute is only the gap before the attribute name, so its whitespace is free; the prefix of
        // WriteAttributeValue is part of the value and stays exact.
        var spacing = new HashSet<int>();
        foreach (var invocation in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            if (
                invocation.Expression is IdentifierNameSyntax { Identifier.Text: var name }
                && SourceOffsetArguments.TryGetValue(name, out var indexes)
            )
            {
                var arguments = invocation.ArgumentList.Arguments;
                if (name == "BeginWriteAttribute" && arguments.Count > 1)
                {
                    var prefix = arguments[1].Expression;
                    if (
                        prefix is LiteralExpressionSyntax text
                        && text.IsKind(SyntaxKind.StringLiteralExpression)
                    )
                    {
                        spacing.Add(text.Token.SpanStart);
                    }
                }

                foreach (var index in indexes.Where(index => index < arguments.Count))
                {
                    if (
                        arguments[index].Expression is LiteralExpressionSyntax offset
                        && offset.IsKind(SyntaxKind.NumericLiteralExpression)
                    )
                    {
                        skipped.Add(offset.Token.SpanStart);
                    }
                }
            }
        }

        // A tag helper element's unique id is the file checksum followed by a number that moves with the generated
        // code, so it differs whenever formatting does. The compiler gives every Begin call its own id, and the id is
        // only an identity (TagHelperContext.UniqueId, e.g. part of a cache key), never rendered.
        foreach (var invocation in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            if (
                IsTagHelperScopeCall(invocation, "Begin")
                && invocation.ArgumentList.Arguments.Skip(2).FirstOrDefault()?.Expression
                    is LiteralExpressionSyntax id
                && id.IsKind(SyntaxKind.StringLiteralExpression)
            )
            {
                skipped.Add(id.Token.SpanStart);
            }
        }

        // The source checksum attribute hashes the file text, so it differs whenever formatting does.
        foreach (var attribute in root.DescendantNodes().OfType<AttributeSyntax>())
        {
            if (
                attribute
                    .Name.ToString()
                    .EndsWith("RazorSourceChecksumAttribute", StringComparison.Ordinal)
                && attribute.ArgumentList is { } arguments
            )
            {
                foreach (
                    var token in arguments
                        .Arguments.Skip(1)
                        .SelectMany(argument => argument.DescendantTokens())
                )
                {
                    skipped.Add(token.SpanStart);
                }
            }
        }

        // The first scan also records where the normaliser is in plain text or inside a raw element; the
        // whitespace-boundary analysis needs it, and trimming or dropping whitespace in plain text never changes the
        // normaliser's state, so it stays valid for the second scan.
        var tokens = root.DescendantTokens().ToList();
        var states = new TextStates([], []);
        var modifiers = CanonicalModifierOrder(root);
        var result = Scan(
            tokens,
            markupStatements,
            skipped,
            spacing,
            edges,
            modifiers,
            replacements: null,
            states
        );
        var replacements = WhitespaceBoundaries.Analyse(
            root,
            markupStatements,
            states.PlainText,
            states.Raw
        );
        return replacements.Count == 0
            ? result
            : Scan(
                tokens,
                markupStatements,
                skipped,
                spacing,
                edges,
                modifiers,
                replacements,
                states: null
            );
    }

    /// <summary>
    /// CSharpier puts modifiers in its canonical order, which does not change the program: each modifier list of two
    /// or more is compared in ordinal order (keyed by the start of the token that holds each sorted text).
    /// </summary>
    private static Dictionary<int, string> CanonicalModifierOrder(SyntaxNode root)
    {
        var order = new Dictionary<int, string>();
        foreach (var node in root.DescendantNodes())
        {
            var list = node switch
            {
                MemberDeclarationSyntax member => member.Modifiers,
                LocalFunctionStatementSyntax function => function.Modifiers,
                LocalDeclarationStatementSyntax local => local.Modifiers,
                AccessorDeclarationSyntax accessor => accessor.Modifiers,
                ParameterSyntax parameter => parameter.Modifiers,
                AnonymousFunctionExpressionSyntax function => function.Modifiers,
                _ => default,
            };
            if (list.Count < 2)
            {
                continue;
            }

            var sorted = list.Select(token => token.Text).Order(StringComparer.Ordinal).ToList();
            for (var i = 0; i < list.Count; i++)
            {
                order[list[i].SpanStart] = sorted[i];
            }
        }

        return order;
    }

    /// <summary>
    /// Token positions where markup whitespace meets a tag helper element the normaliser cannot see as markup text
    /// (<see cref="TagHelperEdges"/>), and the markup statements that are text content rather than markup.
    /// </summary>
    /// <param name="TrimBefore">A token before which the pending markup loses its trailing whitespace (if it ends in plain text).</param>
    /// <param name="TrimAfter">A markup statement that loses its leading whitespace when a chunk starts there in plain text.</param>
    /// <param name="Content">AddContent statements: their text is rendered as text, so it is HTML-encoded before normalising.</param>
    private sealed record Edges(
        HashSet<int> TrimBefore,
        HashSet<int> TrimAfter,
        HashSet<int> Content
    );

    /// <summary>The normaliser's state at token starts, recorded by the first scan (null: unknown).</summary>
    /// <param name="PlainText">In plain text with nothing pending (<see cref="MarkupNormalizer.IsPlainText"/>).</param>
    /// <param name="Raw">Inside a raw element with nothing pending (<see cref="MarkupNormalizer.IsRaw"/>).</param>
    private sealed record TextStates(Dictionary<int, bool?> PlainText, Dictionary<int, bool?> Raw);

    private static List<string> Scan(
        List<SyntaxToken> tokens,
        Dictionary<int, (int End, string Text)> markupStatements,
        HashSet<int> skipped,
        HashSet<int> spacing,
        Edges edges,
        Dictionary<int, string> modifiers,
        Dictionary<int, string>? replacements,
        TextStates? states
    )
    {
        var result = new List<string>();
        var markup = new StringBuilder();
        var normalizer = new MarkupNormalizer();
        var trimLeading = false;
        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (markupStatements.TryGetValue(token.SpanStart, out var run))
            {
                // Plain text is only known at a run's first statement: later ones are still pending in the buffer.
                Record(states, token.SpanStart, markup.Length == 0 ? normalizer : null);
                if (markup.Length == 0)
                {
                    trimLeading =
                        edges.TrimAfter.Contains(token.SpanStart) && normalizer.IsPlainText;
                }

                var text =
                    replacements is not null
                    && replacements.TryGetValue(token.SpanStart, out var replacement)
                        ? replacement
                        : run.Text;
                // A component's text content (AddContent) is the decoded text, which the renderer encodes; the compiler
                // emits the same source text as AddMarkupContent (encoded) when it holds a newline. Only components emit
                // AddContent, and only between whole elements (AddMarkupContent never leaves a tag open), so the
                // normaliser's state before a pending buffer still holds. In plain text, encoded text parses back to the
                // same text; inside a raw element (script and style do not decode entities) it stays as written.
                markup.Append(
                    edges.Content.Contains(token.SpanStart) && normalizer.IsPlainText
                        ? EncodeText(text)
                        : text
                );
                while (i + 1 < tokens.Count && tokens[i + 1].SpanStart < run.End)
                {
                    i++;
                }

                continue;
            }

            Flush(
                markup,
                normalizer,
                result,
                trimLeading,
                trimTrailing: edges.TrimBefore.Contains(token.SpanStart)
            );
            Record(states, token.SpanStart, normalizer);
            TrackComponentElement(tokens, i, normalizer);
            TrackTagHelperElement(tokens, i, normalizer);
            TrackAttributeSuffix(tokens, i, normalizer);
            // CSharpier adds trailing commas to multi-line initializers; they are equivalent to omitting them.
            var trailingComma =
                token.IsKind(SyntaxKind.CommaToken)
                && token.Parent is not ArrayRankSpecifierSyntax
                && i + 1 < tokens.Count
                && tokens[i + 1].Kind()
                    is SyntaxKind.CloseBraceToken
                        or SyntaxKind.CloseBracketToken
                        or SyntaxKind.CloseParenToken;
            if (
                !token.IsKind(SyntaxKind.EndOfFileToken)
                && !trailingComma
                && !skipped.Contains(token.SpanStart)
            )
            {
                result.Add(
                    spacing.Contains(token.SpanStart)
                        ? "prefix:" + WhitespaceRun().Replace(token.ValueText, " ")
                    : modifiers.TryGetValue(token.SpanStart, out var modifier) ? modifier
                    : token.Text
                );
            }
        }

        Flush(markup, normalizer, result, trimLeading, trimTrailing: false);
        return result;
    }

    // Zero-width (missing) tokens share a start with the next token; disagreeing records make the position unknown. A
    // null normaliser means its state is unknown there (markup is pending).
    private static void Record(TextStates? states, int position, MarkupNormalizer? normalizer)
    {
        if (states is not null)
        {
            Record(states.PlainText, position, normalizer?.IsPlainText);
            Record(states.Raw, position, normalizer?.IsRaw);
        }
    }

    private static void Record(Dictionary<int, bool?> records, int position, bool? value) =>
        records[position] =
            records.TryGetValue(position, out var existing) && existing != value ? null : value;

    // A component builds elements with OpenElement/CloseElement calls rather than markup text, so the raw elements
    // (pre, listing, xmp, plaintext, textarea, script, style) that hold exact text are tracked from those calls.
    private static void TrackComponentElement(
        List<SyntaxToken> tokens,
        int index,
        MarkupNormalizer normalizer
    )
    {
        var token = tokens[index];
        if (
            token.Parent
                is IdentifierNameSyntax
                {
                    Parent: MemberAccessExpressionSyntax
                    {
                        Parent: InvocationExpressionSyntax invocation
                    } member
                }
            && member.Name == token.Parent
            && member.Expression is IdentifierNameSyntax receiver
            && receiver.Identifier.Text.StartsWith("__builder", StringComparison.Ordinal)
        )
        {
            if (
                token.Text == "OpenElement"
                && invocation.ArgumentList.Arguments.Skip(1).FirstOrDefault()?.Expression
                    is LiteralExpressionSyntax name
            )
            {
                normalizer.OpenElement(name.Token.ValueText);
            }
            else if (token.Text == "CloseElement")
            {
                normalizer.CloseElement();
            }
        }
    }

    /// <summary>Whether the call is <c>__tagHelperScopeManager.Begin(...)</c> or <c>.End()</c> (by <paramref name="name"/>).</summary>
    internal static bool IsTagHelperScopeCall(InvocationExpressionSyntax invocation, string name) =>
        invocation.Expression
            is MemberAccessExpressionSyntax
            {
                Expression: IdentifierNameSyntax receiver,
                Name.Identifier.Text: var method
            }
        && receiver.Identifier.Text == TagHelperScopeManager
        && method == name;

    // A tag helper element is written by the tag helper, not as markup text: Begin(tagName, mode, id, body) opens it and
    // End() closes it, and its child content is the body lambda, whose tokens sit between the two calls. A raw element
    // (a script tag helper) keeps its content exactly. So does an option without a value attribute: OptionTagHelper
    // then compares the text of its child content with the selected values.
    private static void TrackTagHelperElement(
        List<SyntaxToken> tokens,
        int index,
        MarkupNormalizer normalizer
    )
    {
        var token = tokens[index];
        if (
            token.Parent
                is IdentifierNameSyntax
                {
                    Parent: MemberAccessExpressionSyntax
                    {
                        Parent: InvocationExpressionSyntax invocation
                    } member
                }
            && member.Name == token.Parent
        )
        {
            if (IsTagHelperScopeCall(invocation, "Begin"))
            {
                var name =
                    invocation.ArgumentList.Arguments.FirstOrDefault()?.Expression
                    as LiteralExpressionSyntax;
                var tagName = name?.Token.ValueText ?? "";
                var readsContent =
                    tagName.Equals("option", StringComparison.OrdinalIgnoreCase)
                    && !SetsOptionValue(invocation);
                normalizer.OpenElement(tagName, exact: name is null || readsContent);
            }
            else if (IsTagHelperScopeCall(invocation, "End"))
            {
                normalizer.CloseElement();
            }
        }
    }

    /// <summary>
    /// The framework tag helpers whose output around a block element is known. None writes before or after the element
    /// (PreElement/PostElement) or at the start of its content (PreContent), and none removes or renames the tag:
    /// FormTagHelper sets attributes and appends the antiforgery token, RenderAtEndOfFormTagHelper appends the hidden
    /// inputs registered for the end of the form (both are <c>&lt;input type="hidden"&gt;</c>, which the HTML rendering
    /// rules hide with <c>display: none !important</c>, so they make no box at the end of the content),
    /// UrlResolutionTagHelper rewrites <c>~/</c> attribute values, and HeadTagHelper runs the app's tag helper components,
    /// whose content goes into the head, which is not rendered. BodyTagHelper is left out: a component could append
    /// rendered inline content at the end of the body.
    /// </summary>
    private static readonly HashSet<string> EdgeFreeTagHelpers = new(StringComparer.Ordinal)
    {
        "Microsoft.AspNetCore.Mvc.TagHelpers.FormTagHelper",
        "Microsoft.AspNetCore.Mvc.TagHelpers.RenderAtEndOfFormTagHelper",
        "Microsoft.AspNetCore.Mvc.Razor.TagHelpers.UrlResolutionTagHelper",
        "Microsoft.AspNetCore.Mvc.Razor.TagHelpers.HeadTagHelper",
    };

    /// <summary>
    /// A tag helper element is written by code, so the whitespace around its tags is in separate markup chunks that the
    /// block-tag rule never sees next to a tag. For a default-display block element whose tag helpers are all in
    /// <see cref="EdgeFreeTagHelpers"/>, the rendered output is <c>&lt;tag ...&gt;</c> + content + hidden inputs +
    /// <c>&lt;/tag&gt;</c>, so the block-tag rule applies to four places: the end of the markup right before the Begin
    /// statement, the start and the end of the body lambda (the content), and the start of the markup right after the
    /// End statement. Like the block-tag rule for markup, this assumes the document nests as written (no parser fix-up
    /// such as a nested form). Whitespace is only trimmed where the normaliser is in plain text, so a raw element (a
    /// <c>pre</c> around or inside the element) keeps it exactly.
    /// </summary>
    private static Edges TagHelperEdges(
        SyntaxNode root,
        Dictionary<int, (int End, string Text)> markupStatements
    )
    {
        var edges = new Edges([], [], []);
        foreach (
            var begin in root.DescendantNodes()
                .OfType<InvocationExpressionSyntax>()
                .Where(invocation => IsTagHelperScopeCall(invocation, "Begin"))
        )
        {
            var arguments = begin.ArgumentList.Arguments;
            if (
                arguments.Count < 4
                || arguments[0].Expression is not LiteralExpressionSyntax name
                || !name.IsKind(SyntaxKind.StringLiteralExpression)
                || !BlockTag().IsMatch(name.Token.ValueText)
                || arguments[3].Expression
                    is not ParenthesizedLambdaExpressionSyntax { Block: { } body }
                || begin.Parent
                    is not AssignmentExpressionSyntax
                    {
                        Parent: ExpressionStatementSyntax { Parent: BlockSyntax block } statement
                    }
            )
            {
                continue;
            }

            var following = block
                .Statements.SkipWhile(candidate => candidate != statement)
                .Skip(1)
                .ToList();
            var end = following.FindIndex(sibling =>
                sibling
                    .DescendantNodes()
                    .OfType<InvocationExpressionSyntax>()
                    .Any(invocation => IsTagHelperScopeCall(invocation, "End"))
            );
            if (end < 0)
            {
                continue;
            }

            var tagHelpers = following
                .Take(end)
                .SelectMany(sibling => sibling.DescendantNodes().OfType<GenericNameSyntax>())
                .Where(generic => generic.Identifier.Text == "CreateTagHelper")
                .Select(generic =>
                    generic.TypeArgumentList.Arguments.Count == 1
                        ? generic.TypeArgumentList.Arguments[0].ToString()
                        : ""
                )
                .Select(type =>
                    type.StartsWith("global::", StringComparison.Ordinal)
                        ? type["global::".Length..]
                        : type
                )
                .ToList();
            if (tagHelpers.Count == 0 || !tagHelpers.All(EdgeFreeTagHelpers.Contains))
            {
                continue;
            }

            edges.TrimBefore.Add(statement.SpanStart);
            edges.TrimBefore.Add(body.CloseBraceToken.SpanStart);
            if (
                body.Statements.FirstOrDefault() is { } first
                && markupStatements.ContainsKey(first.SpanStart)
            )
            {
                edges.TrimAfter.Add(first.SpanStart);
            }

            if (
                end + 1 < following.Count
                && markupStatements.ContainsKey(following[end + 1].SpanStart)
            )
            {
                edges.TrimAfter.Add(following[end + 1].SpanStart);
            }
        }

        return edges;
    }

    /// <summary>
    /// Whether the statements that set up the tag helper element opened by <paramref name="begin"/> (those after its
    /// statement, up to the End call) assign OptionTagHelper.Value. Unknown shapes count as not assigned.
    /// </summary>
    private static bool SetsOptionValue(InvocationExpressionSyntax begin)
    {
        if (
            begin.Parent
            is not AssignmentExpressionSyntax
            {
                Parent: ExpressionStatementSyntax { Parent: BlockSyntax block } statement
            }
        )
        {
            return false;
        }

        foreach (
            var sibling in block.Statements.SkipWhile(candidate => candidate != statement).Skip(1)
        )
        {
            if (
                sibling
                    .DescendantNodes()
                    .OfType<InvocationExpressionSyntax>()
                    .Any(invocation => IsTagHelperScopeCall(invocation, "End"))
            )
            {
                return false;
            }

            if (
                sibling
                    is ExpressionStatementSyntax
                    {
                        Expression: AssignmentExpressionSyntax
                        {
                            Left: MemberAccessExpressionSyntax
                            {
                                Expression: IdentifierNameSyntax target,
                                Name.Identifier.Text: "Value"
                            },
                        },
                    }
                && target.Identifier.Text.EndsWith("_OptionTagHelper", StringComparison.Ordinal)
            )
            {
                return true;
            }
        }

        return false;
    }

    // The suffix argument of BeginWriteAttribute is the quote that closes a Razor-written attribute value (empty when
    // the value is unquoted); it never appears in the markup text itself.
    private static void TrackAttributeSuffix(
        List<SyntaxToken> tokens,
        int index,
        MarkupNormalizer normalizer
    )
    {
        if (
            tokens[index]
                is {
                    Text: "BeginWriteAttribute",
                    Parent: IdentifierNameSyntax
                    {
                        Parent: InvocationExpressionSyntax invocation
                    } identifier
                }
            && invocation.Expression == identifier
        )
        {
            var suffix =
                invocation.ArgumentList.Arguments.Skip(3).FirstOrDefault()?.Expression
                as LiteralExpressionSyntax;
            normalizer.AttributeValueFromCode(suffix?.Token.ValueText is "\"" or "'");
        }
    }

    /// <summary>Null when equal; otherwise the first difference with context.</summary>
    public static string? Compare(List<string> expected, List<string> actual)
    {
        var count = Math.Min(expected.Count, actual.Count);
        for (var i = 0; i < count; i++)
        {
            if (expected[i] != actual[i])
            {
                return $"Generated code differs at item {i}: expected «{expected[i]}» but found «{actual[i]}» (after «{Context(expected, i)}»).";
            }
        }

        return expected.Count == actual.Count
            ? null
            : $"Generated code differs: expected {expected.Count} items but found {actual.Count} (after «{Context(expected, count)}»).";
    }

    private static string Context(List<string> items, int index) =>
        string.Join(" ", items.Skip(Math.Max(0, index - 8)).Take(Math.Min(8, index)));

    private static string? MarkupText(ExpressionStatementSyntax statement)
    {
        if (statement.Expression is not InvocationExpressionSyntax invocation)
        {
            return null;
        }

        var name = InvokedName(invocation);
        if (name is null || !MarkupMethods.Contains(name))
        {
            return null;
        }

        // Razor wraps every C# code span (including a string expression such as @("a   b"), which a component emits as
        // AddContent) in a numbered `#line N "file"` pragma; plain markup is emitted without one. `#line default` and
        // `#line hidden` also trail code spans, so only numbered directives identify code.
        var fromCode = statement
            .DescendantTrivia(descendIntoTrivia: true)
            .Any(trivia =>
                trivia.GetStructure() is LineDirectiveTriviaSyntax directive
                && directive.Line.IsKind(SyntaxKind.NumericLiteralToken)
            );
        if (fromCode)
        {
            return null;
        }

        var last = invocation.ArgumentList.Arguments.LastOrDefault()?.Expression;
        return
            last is LiteralExpressionSyntax literal
            && literal.IsKind(SyntaxKind.StringLiteralExpression)
            ? literal.Token.ValueText
            : null;
    }

    private static void Flush(
        StringBuilder markup,
        MarkupNormalizer normalizer,
        List<string> result,
        bool trimLeading,
        bool trimTrailing
    )
    {
        if (markup.Length == 0)
        {
            return;
        }

        // A chunk that starts in plain text starts with text (exact text only follows a tag), and one that ends in plain
        // text ends with text or a tag's '>', so after collapsing its edge whitespace is a plain-text space.
        var text = normalizer.Process(markup.ToString());
        markup.Clear();
        var trimmed = trimLeading ? text.TrimStart(' ') : text;
        trimmed = trimTrailing && normalizer.IsPlainText ? trimmed.TrimEnd(' ') : trimmed;
        if (trimmed.Length > 0 || trimmed.Length == text.Length)
        {
            result.Add("markup:" + trimmed);
        }
    }

    private static string EncodeText(string text) =>
        text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    private static string? InvokedName(InvocationExpressionSyntax invocation) =>
        invocation.Expression switch
        {
            MemberAccessExpressionSyntax member => member.Name.Identifier.Text,
            IdentifierNameSyntax identifier => identifier.Identifier.Text,
            _ => null,
        };

    private static string Collapse(string text) =>
        SpaceNextToBlockTag().Replace(WhitespaceRun().Replace(text, " "), "$1");

    /// <summary>
    /// Normalises markup text in stream order. Whitespace collapses everywhere except inside quoted attribute values
    /// and raw elements (pre, listing, xmp, plaintext, textarea, script, style), whose text is kept exactly. The
    /// scanning state survives from one markup chunk to the next, because a Razor expression splits a chunk but not the
    /// element or attribute value around it.
    /// </summary>
    private sealed class MarkupNormalizer
    {
        private enum Mode
        {
            Text,
            Tag,
            Value,
            Raw,
        }

        private Mode _mode;
        private string _tagName = "";
        private string _rawName = "";
        private char _quote;
        private bool _afterEquals;
        private bool _literalEquals;
        private bool _codeValueQuoted;
        private readonly Stack<bool> _elements = new();
        private int _rawElements;

        // HTML never ends a plaintext element (its end tag is text too): everything after its start tag is its text.
        private bool _plaintext;

        /// <summary>In text, outside any tag, attribute value or raw element.</summary>
        public bool IsPlainText => _mode == Mode.Text && _rawElements == 0 && !_plaintext;

        /// <summary>
        /// Inside a raw element (opened by markup, a tag helper or a component), where text is kept exactly and no tag
        /// is read: processing text that holds no '&lt;' leaves the state unchanged.
        /// </summary>
        public bool IsRaw => _mode == Mode.Raw || _rawElements > 0 || _plaintext;

        public void OpenElement(string name, bool exact = false)
        {
            var raw = exact || IsRawElement(name);
            _plaintext |= IsPlaintext(name);
            _elements.Push(raw);
            _rawElements += raw ? 1 : 0;
        }

        public void CloseElement()
        {
            if (_elements.Count > 0 && _elements.Pop())
            {
                _rawElements--;
            }
        }

        public string Process(string text)
        {
            if (_rawElements > 0 || _plaintext)
            {
                return text;
            }

            var work = new StringBuilder();
            var exact = new List<string>();
            var i = 0;
            // Razor code wrote something between the previous chunk and this one, so whitespace after an '=' there
            // is not known to precede the value.
            _literalEquals = false;
            // A chunk that starts inside a start tag (after code in an attribute) continues that tag: the block-tag rule
            // sees it through a stand-in for the tag's start.
            var continuedTag =
                _mode is Mode.Tag or Mode.Value && BlockTag().IsMatch(_tagName)
                    ? TagStart + "<" + _tagName + Continued
                    : "";

            // Exact text is swapped for a placeholder while collapsing so that tag-boundary rules still see the whole tag.
            void Exact(string value)
            {
                if (value.Length > 0)
                {
                    work.Append('').Append(exact.Count).Append('');
                    exact.Add(value);
                }
            }

            while (i < text.Length)
            {
                switch (_mode)
                {
                    case Mode.Text:
                        var open = text.IndexOf('<', i);
                        if (open < 0)
                        {
                            work.Append(text, i, text.Length - i);
                            i = text.Length;
                            break;
                        }

                        work.Append(text, i, open - i);
                        i = open;
                        if (i + 1 < text.Length && char.IsAsciiLetter(text[i + 1]))
                        {
                            var end = i + 1;
                            while (
                                end < text.Length
                                && (
                                    char.IsAsciiLetterOrDigit(text[end])
                                    || text[end] is ':' or '-' or '_'
                                )
                            )
                            {
                                end++;
                            }

                            _tagName = text[(i + 1)..end];
                            work.Append(TagStart).Append(text, i, end - i);
                            i = end;
                            StartTag();
                        }
                        else if (i + 1 < text.Length && text[i + 1] is '/' or '!')
                        {
                            work.Append(TagStart).Append(text, i, 2);
                            i += 2;
                            _tagName = "";
                            StartTag();
                        }
                        else
                        {
                            work.Append('<');
                            i++;
                        }

                        break;

                    case Mode.Tag:
                        var c = text[i++];
                        if (_afterEquals && _literalEquals && IsHtmlWhitespace(c))
                        {
                            break;
                        }

                        var valueStart = false;
                        if (_afterEquals && !char.IsWhiteSpace(c))
                        {
                            _afterEquals = false;
                            valueStart = true;
                            if (c is '"' or '\'')
                            {
                                work.Append(c);
                                _quote = c;
                                _mode = Mode.Value;
                                break;
                            }
                        }

                        if (c == '>')
                        {
                            TrimBeforeTagClose(work);
                        }

                        if (c == '=')
                        {
                            _literalEquals = !valueStart && TrimBeforeLiteralEquals(work);
                        }

                        work.Append(c);
                        if (c == '>')
                        {
                            // HTML ignores the self-closing slash on these non-void elements: <script src="a.js" /> opens
                            // a script that runs to the next </script>. (A component renders such an element with an
                            // end tag; treating it as raw there only compares more exactly.)
                            _rawName = _tagName;
                            _plaintext |= IsPlaintext(_tagName);
                            _mode = IsRawElement(_tagName) ? Mode.Raw : Mode.Text;
                            break;
                        }

                        if (c == '=')
                        {
                            _afterEquals = true;
                        }

                        break;

                    case Mode.Value:
                        var close = text.IndexOf(_quote, i);
                        if (close < 0)
                        {
                            Exact(text[i..]);
                            i = text.Length;
                            break;
                        }

                        Exact(text[i..close]);
                        work.Append(_quote);
                        i = close + 1;
                        _mode = Mode.Tag;
                        break;

                    default:
                        var closing = FindClosingTag(text, i);
                        if (closing < 0)
                        {
                            Exact(text[i..]);
                            i = text.Length;
                            break;
                        }

                        Exact(text[i..closing]);
                        i = closing;
                        _mode = Mode.Text;
                        break;
                }
            }

            var collapsed = Collapse(continuedTag + work)[continuedTag.Length..]
                .Replace(TagStart, "", StringComparison.Ordinal);
            return Placeholder()
                .Replace(collapsed, match =>
                    exact[
                        int.Parse(
                            match.Groups[1].Value,
                            System.Globalization.CultureInfo.InvariantCulture
                        )
                    ]
                );
        }

        // In HTML, whitespace around the '=' of an attribute is skipped (after attribute name, before attribute value).
        // The text before the '=' must be an attribute name written in this chunk: a non-empty token after whitespace,
        // not a tag name (<div ="x"> starts an attribute named ="x") and not text after code (with @(x) empty,
        // <div @(x) = "y"> starts an attribute named "="). Then the whitespace before it is dropped and true returned.
        private static bool TrimBeforeLiteralEquals(StringBuilder work)
        {
            var end = work.Length;
            while (end > 0 && IsHtmlWhitespace(work[end - 1]))
            {
                end--;
            }

            var start = end;
            while (
                start > 0
                && !IsHtmlWhitespace(work[start - 1])
                && work[start - 1]
                    is not ('"' or '\'' or '<' or '>' or '/' or '=' or (>= '' and <= ''))
            )
            {
                start--;
            }

            if (start == end || start == 0 || !IsHtmlWhitespace(work[start - 1]))
            {
                return false;
            }

            work.Remove(end, work.Length - end);
            return true;
        }

        private static bool IsHtmlWhitespace(char c) => c is ' ' or '\t' or '\n' or '\r' or '\f';

        // Whitespace directly before > is not rendered differently by the parser, so it is free. Before /> it is free
        // unless the token before it is an unquoted attribute value (<img a=b />): there the slash would join the value.
        // A chunk that starts at the whitespace follows Razor code, so the value before it is unknown; it stays exact
        // unless the code was an attribute value that Razor closes with a quote.
        private void TrimBeforeTagClose(StringBuilder work)
        {
            var slash = work.Length > 0 && work[^1] == '/';
            var end = slash ? work.Length - 1 : work.Length;
            var start = end;
            while (start > 0 && char.IsWhiteSpace(work[start - 1]))
            {
                start--;
            }

            if (start == end)
            {
                return;
            }

            if (slash)
            {
                if (start == 0)
                {
                    if (!_codeValueQuoted)
                    {
                        return;
                    }
                }
                else
                {
                    var tokenStart = start;
                    while (tokenStart > 0 && !char.IsWhiteSpace(work[tokenStart - 1]))
                    {
                        tokenStart--;
                    }

                    var token = work.ToString(tokenStart, start - tokenStart);
                    if (token.Contains('=') && token[^1] is not ('"' or '\''))
                    {
                        return;
                    }
                }
            }

            work.Remove(start, end - start);
        }

        /// <summary>Records whether the Razor-written attribute value that comes next is closed by a quote.</summary>
        public void AttributeValueFromCode(bool quoted) => _codeValueQuoted = quoted;

        private void StartTag()
        {
            _mode = Mode.Tag;
            _afterEquals = false;
        }

        private int FindClosingTag(string text, int from)
        {
            if (_plaintext)
            {
                return -1;
            }

            var search = from;
            while (true)
            {
                var index = text.IndexOf(
                    "</" + _rawName,
                    search,
                    StringComparison.OrdinalIgnoreCase
                );
                var after = index + 2 + _rawName.Length;
                if (index < 0 || after >= text.Length || !char.IsAsciiLetterOrDigit(text[after]))
                {
                    return index;
                }

                search = after;
            }
        }

        private static bool IsPlaintext(string name) =>
            name.Equals("plaintext", StringComparison.OrdinalIgnoreCase);

        private static bool IsRawElement(string name) =>
            name.Equals("pre", StringComparison.OrdinalIgnoreCase)
            || name.Equals("listing", StringComparison.OrdinalIgnoreCase)
            || name.Equals("xmp", StringComparison.OrdinalIgnoreCase)
            || name.Equals("plaintext", StringComparison.OrdinalIgnoreCase)
            || name.Equals("textarea", StringComparison.OrdinalIgnoreCase)
            || name.Equals("script", StringComparison.OrdinalIgnoreCase)
            || name.Equals("style", StringComparison.OrdinalIgnoreCase);
    }

    [GeneratedRegex("(\\d+)")]
    private static partial Regex Placeholder();

    [GeneratedRegex(@"[ \t\n\r\f]+")]
    private static partial Regex WhitespaceRun();

    /// <summary>Default-display block elements: whitespace next to their tags does not render.</summary>
    internal const string BlockTags =
        "address|article|aside|blockquote|body|caption|center|col|colgroup|dd|details|dialog|dir|div|dl|dt|fieldset|figcaption|figure|footer|form|frameset|h1|h2|h3|h4|h5|h6|head|header|hgroup|hr|html|legend|li|listing|main|menu|nav|ol|optgroup|option|p|pre|search|section|summary|table|tbody|td|tfoot|th|thead|title|tr|ul";

    /// <summary>
    /// Marks the '&lt;' of a tag the normaliser starts in text, so that the block-tag rule ignores a '&lt;' it did not
    /// read as a tag (in a tag, for example). Removed again after collapsing.
    /// </summary>
    private const string TagStart = "";

    /// <summary>Ends the stand-in for the start of a tag that a chunk continues.</summary>
    private const string Continued = "";

    // A block tag left open at the end of a chunk (an attribute with code follows, <div class="@x") is still a block tag.
    [GeneratedRegex(
        @" ?(" + TagStart + @"</?(?:" + BlockTags + @")\b[^>]*(?:>|\z)) ?",
        RegexOptions.IgnoreCase
    )]
    private static partial Regex SpaceNextToBlockTag();

    [GeneratedRegex(@"\A(?:" + BlockTags + @")\z", RegexOptions.IgnoreCase)]
    private static partial Regex BlockTag();
}
