namespace Razorpier.Core.Syntax;

internal abstract class RazorNode(int start, int end)
{
    public int Start { get; } = start;

    /// <summary>Exclusive end index in the source.</summary>
    public int End { get; } = end;
}

internal abstract class TextualNode(int start, int end, string text) : RazorNode(start, end)
{
    public string Text { get; } = text;
}

internal sealed class TextNode(int start, int end, string text) : TextualNode(start, end, text);

internal sealed class HtmlCommentNode(int start, int end, string text)
    : TextualNode(start, end, text);

internal sealed class DoctypeNode(int start, int end, string text) : TextualNode(start, end, text);

internal sealed class RazorCommentNode(int start, int end, string text)
    : TextualNode(start, end, text);

internal sealed class ImplicitExpressionNode(int start, int end, string text)
    : TextualNode(start, end, text)
{
    /// <summary>The C# after the <c>@</c>.</summary>
    public string Code => Text[1..];
}

internal sealed class ExplicitExpressionNode(int start, int end, string text)
    : TextualNode(start, end, text)
{
    /// <summary>The C# between the parentheses of <c>@(...)</c>.</summary>
    public string Code => Text[2..^1];
}

internal sealed class StrayEndTagNode(int start, int end, string text)
    : TextualNode(start, end, text);

/// <summary>An <c>@:</c> line inside a code block, without the trailing newline.</summary>
internal sealed class MarkupLineNode(int start, int end, string text)
    : TextualNode(start, end, text);

/// <summary>A <c>case ...:</c> or <c>default:</c> label directly inside a switch body.</summary>
internal sealed class SwitchLabelNode(int start, int end, string text)
    : TextualNode(start, end, text);

/// <summary>A bare <c>{ ... }</c> block statement in code.</summary>
internal sealed class BlockNode(int start, int end, IReadOnlyList<RazorNode> items)
    : RazorNode(start, end)
{
    public IReadOnlyList<RazorNode> Items { get; } = items;
}

/// <summary>One or more C# statements or a comment inside a code context.</summary>
internal sealed class CSharpStatementNode(int start, int end, string text)
    : TextualNode(start, end, text);

internal sealed class DirectiveNode(int start, int end, string name, string text)
    : TextualNode(start, end, text)
{
    public string Name { get; } = name;
}

internal sealed class CodeDirectiveNode(int start, int end, string keyword, string code)
    : RazorNode(start, end)
{
    /// <summary><c>code</c> or <c>functions</c>.</summary>
    public string Keyword { get; } = keyword;

    /// <summary>Text between the braces.</summary>
    public string Code { get; } = code;
}

internal sealed class SectionNode(
    int start,
    int end,
    string name,
    IReadOnlyList<RazorNode> children
) : RazorNode(start, end)
{
    public string Name { get; } = name;
    public IReadOnlyList<RazorNode> Children { get; } = children;
}

internal sealed class CodeBlockNode(int start, int end, IReadOnlyList<RazorNode> items)
    : RazorNode(start, end)
{
    public IReadOnlyList<RazorNode> Items { get; } = items;
}

internal sealed record ControlFlowClause(
    string Keyword,
    string Header,
    IReadOnlyList<RazorNode> Body
);

/// <summary>The <c>while (condition)</c> after a <c>do</c> body, and whether a <c>;</c> follows it.</summary>
internal sealed record DoWhileTail(string Condition, bool HasSemicolon);

internal sealed class ControlFlowNode(
    int start,
    int end,
    bool hasAt,
    IReadOnlyList<ControlFlowClause> clauses,
    DoWhileTail? whileTail = null
) : RazorNode(start, end)
{
    public bool HasAt { get; } = hasAt;
    public IReadOnlyList<ControlFlowClause> Clauses { get; } = clauses;

    /// <summary>Set for <c>do { } while (...)</c>, whose only clause is <c>do</c>.</summary>
    public DoWhileTail? WhileTail { get; } = whileTail;
}

internal sealed class AttributeNode(
    int start,
    int end,
    string name,
    string? value,
    char? quote,
    bool isControlFlow = false,
    AttributeControlFlowOutput controlFlowOutput = AttributeControlFlowOutput.AttributeText
) : RazorNode(start, end)
{
    public string Name { get; } = name;
    public string? Value { get; } = value;
    public char? Quote { get; } = quote;

    /// <summary>Views only: control flow at attribute position, kept verbatim in <see cref="Name"/>.</summary>
    public bool IsControlFlow { get; } = isControlFlow;

    /// <summary>For <see cref="IsControlFlow"/>: what it writes into the start tag.</summary>
    public AttributeControlFlowOutput ControlFlowOutput { get; } = controlFlowOutput;

    public IReadOnlyList<AttributeValuePart> Parts { get; } =
        value is null ? [] : AttributeValueSplitter.Split(name, value, quote);
}

/// <summary>What control flow at attribute position (views only) writes into its start tag.</summary>
internal enum AttributeControlFlowOutput
{
    /// <summary>Attribute text only: no '&gt;' and every quote closed. The control flow is kept as written.</summary>
    AttributeText,

    /// <summary>
    /// A '&gt;' that ends the start tag early, so the rest of the source start tag and the whitespace at the edges of
    /// the content are rendered text: the whole start tag and the content are kept as written.
    /// </summary>
    EndsStartTag,

    /// <summary>
    /// Attribute text glued to the attribute at the start of the next line (Razor swallows the line ending after the
    /// <c>}</c>): the whole start tag and the content are kept as written.
    /// </summary>
    GluedToNextLine,
}

internal enum AttributeExpressionKind
{
    /// <summary><c>@(...)</c>; the code is the text between the parentheses.</summary>
    Explicit,

    /// <summary>The whole quoted value of a C#-only directive attribute such as <c>@onclick</c>.</summary>
    Directive,

    /// <summary>An implicit expression (<c>@Foo(a, b)</c>) in a quoted value; the code is the text after <c>@</c>.</summary>
    Implicit,
}

internal abstract record AttributeValuePart;

/// <summary>Literal attribute text, kept verbatim: <c>@@</c> escapes and emails stay text; expressions are separate parts.</summary>
internal sealed record AttributeTextPart(string Text) : AttributeValuePart;

internal sealed record AttributeExpressionPart(string Code, AttributeExpressionKind Kind)
    : AttributeValuePart;

internal sealed class ElementNode(
    int start,
    int end,
    string name,
    IReadOnlyList<AttributeNode> attributes,
    bool isSelfClosing,
    IReadOnlyList<RazorNode> children,
    bool hasEndTag,
    string? rawContent,
    int startTagEnd = -1
) : RazorNode(start, end)
{
    public string Name { get; } = name;
    public IReadOnlyList<AttributeNode> Attributes { get; } = attributes;
    public bool IsSelfClosing { get; } = isSelfClosing;
    public IReadOnlyList<RazorNode> Children { get; } = children;
    public bool HasEndTag { get; } = hasEndTag;

    /// <summary>Unparsed content of script/style/pre/textarea/listing/xmp/plaintext; null for other elements.</summary>
    public string? RawContent { get; } = rawContent;

    /// <summary>Exclusive end index of the start tag in the source.</summary>
    public int StartTagEnd { get; } = startTagEnd;

    /// <summary>
    /// Views only: a start tag with control flow that writes a '&gt;' or is glued to the next line by a swallowed line
    /// ending. It is kept exactly as written, and its content too.
    /// </summary>
    public bool HasVerbatimStartTag { get; } =
        attributes.Any(attribute =>
            attribute.ControlFlowOutput != AttributeControlFlowOutput.AttributeText
        );
}

internal sealed class RazorDocument(
    string source,
    IReadOnlyList<RazorNode> children,
    RazorFileKind kind = RazorFileKind.Component
)
{
    public string Source { get; } = source;
    public IReadOnlyList<RazorNode> Children { get; } = children;
    public RazorFileKind Kind { get; } = kind;
}
