using Razorpier.Core.Syntax;

namespace Razorpier.Core.Printing;

internal enum IgnoreKind
{
    None,
    Next,
    RangeStart,
    RangeEnd,
}

internal static partial class IgnoreMarkers
{
    /// <summary>
    /// Whether <paramref name="code"/> has a <c>@* razorpier-ignore-file *@</c> or
    /// <c>&lt;!-- razorpier-ignore-file --&gt;</c> comment, anywhere in the file: the file is kept as written.
    /// </summary>
    public static bool IgnoresFile(string code) =>
        code.Contains("razorpier-ignore-file", StringComparison.Ordinal)
        && IgnoreFileComment().IsMatch(code);

    [System.Text.RegularExpressions.GeneratedRegex(
        @"(@\*|<!--)\s*razorpier-ignore-file\s*(\*@|-->)",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant
            | System.Text.RegularExpressions.RegexOptions.ExplicitCapture
    )]
    private static partial System.Text.RegularExpressions.Regex IgnoreFileComment();

    public static IgnoreKind Kind(RazorNode node)
    {
        // HTML comment: "<!--" (4) + content + "-->" (3) → minimum 7 chars; [4..^3] extracts the inner text.
        // Razor comment: "@*" (2) + content + "*@" (2) → minimum 4 chars; [2..^2] extracts the inner text.
        var inner = node switch
        {
            HtmlCommentNode comment when comment.Text.Length >= 7 => comment.Text[4..^3],
            RazorCommentNode comment when comment.Text.Length >= 4 => comment.Text[2..^2],
            _ => null,
        };

        return inner?.Trim() switch
        {
            "razorpier-ignore" => IgnoreKind.Next,
            "razorpier-ignore-start" => IgnoreKind.RangeStart,
            "razorpier-ignore-end" => IgnoreKind.RangeEnd,
            _ => IgnoreKind.None,
        };
    }
}
