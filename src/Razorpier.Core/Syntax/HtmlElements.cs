namespace Razorpier.Core.Syntax;

internal static class HtmlElements
{
    private static readonly HashSet<string> Void = new(StringComparer.OrdinalIgnoreCase)
    {
        "area",
        "base",
        "br",
        "col",
        "embed",
        "hr",
        "img",
        "input",
        "link",
        "meta",
        "param",
        "source",
        "track",
        "wbr",
    };

    /// <summary>
    /// Elements whose content is kept and compared exactly: raw text (script, style), escapable raw text (textarea) and
    /// the elements that render whitespace as written (pre, listing, xmp, and plaintext, which runs to the end).
    /// </summary>
    private static readonly HashSet<string> RawText = new(StringComparer.OrdinalIgnoreCase)
    {
        "script",
        "style",
        "pre",
        "textarea",
        "listing",
        "xmp",
        "plaintext",
    };

    /// <summary>
    /// HTML elements whose default CSS display generates a block box (block, list-item, table parts),
    /// so whitespace at their edges and next to them is not rendered. Elements that are hidden by default
    /// (script, style, template, meta, link, title, base, dialog, noscript) are deliberately absent: whitespace
    /// around them still separates the inline content on either side.
    /// </summary>
    private static readonly HashSet<string> Block = new(StringComparer.OrdinalIgnoreCase)
    {
        "address",
        "article",
        "aside",
        "blockquote",
        "body",
        "caption",
        "center",
        "col",
        "colgroup",
        "dd",
        "details",
        "dir",
        "div",
        "dl",
        "dt",
        "fieldset",
        "figcaption",
        "figure",
        "footer",
        "form",
        "frameset",
        "h1",
        "h2",
        "h3",
        "h4",
        "h5",
        "h6",
        "head",
        "header",
        "hgroup",
        "hr",
        "html",
        "legend",
        "li",
        "listing",
        "main",
        "menu",
        "nav",
        "ol",
        "optgroup",
        "option",
        "p",
        "pre",
        "search",
        "section",
        "summary",
        "table",
        "tbody",
        "td",
        "tfoot",
        "th",
        "thead",
        "tr",
        "ul",
    };

    /// <summary>Razor components start with an upper-case letter and contain a lower-case letter (all-caps names like BR are HTML), or are namespace-qualified.</summary>
    public static bool IsComponent(string name) =>
        name.Length > 0
        && (name.Contains('.') || (char.IsUpper(name[0]) && name.Any(char.IsLower)));

    public static bool IsVoid(string name) => !IsComponent(name) && Void.Contains(name);

    public static bool IsRawText(string name) => !IsComponent(name) && RawText.Contains(name);

    /// <summary>
    /// True for known HTML block elements. Everything else - inline HTML elements, unknown and custom
    /// elements, components and <c>&lt;text&gt;</c> - is whitespace-sensitive.
    /// </summary>
    public static bool IsBlock(string name) => !IsComponent(name) && Block.Contains(name);
}
