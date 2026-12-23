namespace Razorpier.Core.Syntax;

/// <summary>Splits an attribute value into literal text and C# expressions.</summary>
internal static class AttributeValueSplitter
{
    public static IReadOnlyList<AttributeValuePart> Split(string name, string value, char? quote)
    {
        if (IsCSharpDirectiveAttribute(name))
        {
            if (IsWholeExplicitExpression(value))
            {
                return
                [
                    new AttributeExpressionPart(value[2..^1], AttributeExpressionKind.Explicit),
                ];
            }

            if (quote is null || value.StartsWith('@') || string.IsNullOrWhiteSpace(value))
            {
                return [new AttributeTextPart(value)];
            }

            return [new AttributeExpressionPart(value, AttributeExpressionKind.Directive)];
        }

        if (quote is null)
        {
            // Unquoted values end at the first whitespace, so an expression is only safe as the whole value.
            if (IsWholeExplicitExpression(value))
            {
                return
                [
                    new AttributeExpressionPart(value[2..^1], AttributeExpressionKind.Explicit),
                ];
            }

            return string.IsNullOrEmpty(value) ? [] : [new AttributeTextPart(value)];
        }

        if (HidesExpressions(value))
        {
            return [new AttributeTextPart(value)];
        }

        var parts = new List<AttributeValuePart>();
        var textStart = 0;
        var i = 0;
        while (i < value.Length)
        {
            var kind = RazorTransitions.Classify(value, i);
            if (kind == RazorTransitions.Kind.Escape)
            {
                i += 2;
                continue;
            }

            if (kind == RazorTransitions.Kind.Transition)
            {
                var next = i + 1 < value.Length ? value[i + 1] : '\0';
                if (next == '(')
                {
                    var end = CSharpScanner.SkipBalanced(value, i + 1);
                    if (end < 0)
                    {
                        return [new AttributeTextPart(value)];
                    }

                    if (i > textStart)
                    {
                        parts.Add(new AttributeTextPart(value[textStart..i]));
                    }

                    parts.Add(
                        new AttributeExpressionPart(
                            value[(i + 2)..(end - 1)],
                            AttributeExpressionKind.Explicit
                        )
                    );
                    i = end;
                    textStart = i;
                    continue;
                }

                var implicitEnd = CSharpScanner.ScanImplicitExpression(value, i);
                if (implicitEnd > i + 1)
                {
                    if (i > textStart)
                    {
                        parts.Add(new AttributeTextPart(value[textStart..i]));
                    }

                    parts.Add(
                        new AttributeExpressionPart(
                            value[(i + 1)..implicitEnd],
                            AttributeExpressionKind.Implicit
                        )
                    );
                    i = implicitEnd;
                    textStart = i;
                    continue;
                }

                i++;
                continue;
            }

            i++;
        }

        if (textStart < value.Length)
        {
            parts.Add(new AttributeTextPart(value[textStart..]));
        }

        return parts;
    }

    /// <summary>Directive attributes whose value is always C#.</summary>
    /// <summary>
    /// True when the attribute is only a directive attribute if Microsoft.AspNetCore.Components.Web is imported:
    /// <c>@on...</c> events, and <c>@bind</c>, <c>@bind-...</c>, <c>@bind:...</c> on non-component (HTML) elements.
    /// </summary>
    public static bool DependsOnComponentsWeb(string attributeName, string elementName) =>
        attributeName.StartsWith("@on", StringComparison.Ordinal)
        || (
            !HtmlElements.IsComponent(elementName)
            && (
                attributeName == "@bind"
                || attributeName.StartsWith("@bind-", StringComparison.Ordinal)
                || attributeName.StartsWith("@bind:", StringComparison.Ordinal)
            )
        );

    public static bool IsCSharpDirectiveAttribute(string name)
    {
        if (!name.StartsWith('@') || name.StartsWith("@(", StringComparison.Ordinal))
        {
            return false;
        }

        var colon = name.IndexOf(':');
        var baseName = colon < 0 ? name : name[..colon];
        var isBind = baseName == "@bind" || baseName.StartsWith("@bind-", StringComparison.Ordinal);
        if (colon >= 0)
        {
            return isBind && name[(colon + 1)..] is "get" or "set" or "after";
        }

        return isBind
            || (baseName.StartsWith("@on", StringComparison.Ordinal) && baseName.Length > 3)
            || baseName is "@key" or "@ref" or "@attributes" or "@rendermode";
    }

    private static readonly string[] CodeBlockKeywords =
    [
        "if",
        "for",
        "foreach",
        "while",
        "switch",
        "do",
        "try",
        "lock",
        "using",
    ];

    /// <summary>
    /// Razor comments and code blocks contain text that must not be mistaken for expressions, so a value with
    /// one is kept whole as text.
    /// </summary>
    private static bool HidesExpressions(string value)
    {
        if (
            value.Contains("@*", StringComparison.Ordinal)
            || value.Contains("@{", StringComparison.Ordinal)
        )
        {
            return true;
        }

        for (var i = 0; i < value.Length; i++)
        {
            var kind = RazorTransitions.Classify(value, i);
            if (kind == RazorTransitions.Kind.Escape)
            {
                i++;
                continue;
            }

            if (kind != RazorTransitions.Kind.Transition)
            {
                continue;
            }

            foreach (var keyword in CodeBlockKeywords)
            {
                var end = i + 1 + keyword.Length;
                if (
                    string.CompareOrdinal(value, i + 1, keyword, 0, keyword.Length) == 0
                    && (
                        end >= value.Length
                        || !(char.IsLetterOrDigit(value[end]) || value[end] == '_')
                    )
                )
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool IsWholeExplicitExpression(string value) =>
        value.StartsWith("@(", StringComparison.Ordinal)
        && CSharpScanner.SkipBalanced(value, 1) == value.Length;
}
