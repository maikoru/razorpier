namespace Razorpier.Core.Docs;

internal abstract class Doc
{
    public static implicit operator Doc(string text) => new TextDoc(text);
}

internal sealed class TextDoc : Doc
{
    public TextDoc(string text)
    {
        if (text.Contains('\n'))
        {
            throw new ArgumentException(
                "TextDoc cannot contain newlines; use D.Text.",
                nameof(text)
            );
        }

        Text = text;
    }

    public string Text { get; }
}

internal sealed class ConcatDoc(IReadOnlyList<Doc> parts) : Doc
{
    public IReadOnlyList<Doc> Parts { get; } = parts;
}

internal sealed class GroupDoc(Doc contents) : Doc
{
    public Doc Contents { get; } = contents;

    /// <summary>Set by <see cref="DocPrinter"/> when the group contains a hard break.</summary>
    public bool ShouldBreak { get; set; }
}

internal sealed class IndentDoc(Doc contents) : Doc
{
    public Doc Contents { get; } = contents;
}

internal enum LineKind
{
    /// <summary>A space when flat, a newline + indentation when broken.</summary>
    Line,

    /// <summary>Nothing when flat, a newline + indentation when broken.</summary>
    SoftLine,

    /// <summary>Always a newline + indentation. Trims trailing whitespace before it.</summary>
    HardLine,

    /// <summary>Always a newline with NO indentation and no trimming (verbatim content).</summary>
    LiteralLine,
}

internal sealed class LineDoc(LineKind kind) : Doc
{
    public LineKind Kind { get; } = kind;
}

/// <summary>Alternating content/separator parts; each separator breaks only if the next content does not fit.</summary>
internal sealed class FillDoc(IReadOnlyList<Doc> parts, int offset = 0) : Doc
{
    public IReadOnlyList<Doc> Parts { get; } = parts;
    public int Offset { get; } = offset;
}

/// <summary>
/// Prints <see cref="Flat"/> when it fits on the current line; otherwise prints the doc that <see cref="Broken"/>
/// builds from the remaining width of the line. Without <see cref="Flat"/>, enclosing groups break.
/// </summary>
internal sealed class ConditionalDoc(Doc? flat, Func<int, Doc> broken) : Doc
{
    public Doc? Flat { get; } = flat;
    public Func<int, Doc> Broken { get; } = broken;
}

internal sealed class BreakParentDoc : Doc
{
    public static readonly BreakParentDoc Instance = new();

    private BreakParentDoc() { }
}

internal static class D
{
    public static readonly Doc Empty = new TextDoc("");
    public static readonly Doc Line = new LineDoc(LineKind.Line);
    public static readonly Doc SoftLine = new LineDoc(LineKind.SoftLine);
    public static readonly Doc HardLine = new ConcatDoc([
        new LineDoc(LineKind.HardLine),
        BreakParentDoc.Instance,
    ]);
    public static readonly Doc LiteralLine = new ConcatDoc([
        new LineDoc(LineKind.LiteralLine),
        BreakParentDoc.Instance,
    ]);

    public static Doc Concat(params Doc[] parts) => new ConcatDoc(parts);

    public static Doc Concat(IEnumerable<Doc> parts) => new ConcatDoc(parts.ToList());

    public static Doc Group(params Doc[] parts) => new GroupDoc(new ConcatDoc(parts));

    public static Doc Indent(params Doc[] parts) => new IndentDoc(new ConcatDoc(parts));

    public static Doc Fill(IReadOnlyList<Doc> parts) => new FillDoc(parts);

    public static Doc Join(Doc separator, IEnumerable<Doc> docs)
    {
        var list = new List<Doc>();
        foreach (var doc in docs)
        {
            if (list.Count > 0)
            {
                list.Add(separator);
            }

            list.Add(doc);
        }

        return new ConcatDoc(list);
    }

    /// <summary>Text that may contain newlines; lines after the first are printed verbatim at column 0.</summary>
    public static Doc Text(string text) =>
        text.Contains('\n')
            ? Join(LiteralLine, text.Split('\n').Select(line => (Doc)new TextDoc(line)))
            : new TextDoc(text);
}
