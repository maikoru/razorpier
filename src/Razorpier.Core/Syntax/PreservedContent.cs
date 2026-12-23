using System.Text.RegularExpressions;

namespace Razorpier.Core.Syntax;

/// <summary>
/// The elements whose content is kept exactly as written because of a setting: those named in <c>preserveContent</c>
/// (case-insensitive), and those with a class matching a <c>preserveClasses</c> pattern (case-sensitive, as CSS
/// classes are; <c>*</c> matches any run of characters).
/// </summary>
internal sealed class PreservedContent
{
    public static readonly PreservedContent None = new(null, null);

    private readonly HashSet<string> _names;
    private readonly Regex? _classes;

    public PreservedContent(IEnumerable<string>? names, IEnumerable<string>? classPatterns)
    {
        _names = new HashSet<string>(names ?? [], StringComparer.OrdinalIgnoreCase);
        var patterns = (classPatterns ?? [])
            .Select(pattern => "^" + Regex.Escape(pattern).Replace(@"\*", ".*") + "$")
            .ToList();
        _classes =
            patterns.Count == 0
                ? null
                : new Regex(string.Join("|", patterns), RegexOptions.CultureInvariant);
    }

    public static PreservedContent From(RazorFormatterOptions options) =>
        options.PreserveContentElements.Count == 0 && options.PreserveContentClasses.Count == 0
            ? None
            : new PreservedContent(options.PreserveContentElements, options.PreserveContentClasses);

    /// <summary>Whether the element is named in <c>preserveContent</c> or has a class matching <c>preserveClasses</c>.</summary>
    public bool Matches(ElementNode element) =>
        _names.Contains(element.Name) || HasPreservedClass(element);

    /// <summary>
    /// Whether a literal class of the element matches a pattern. Classes written by Razor code (<c>@cls</c>, or a
    /// token containing <c>@</c>) cannot be known and never match.
    /// </summary>
    private bool HasPreservedClass(ElementNode element) =>
        _classes is not null
        && element.Attributes.Any(attribute =>
            string.Equals(attribute.Name, "class", StringComparison.OrdinalIgnoreCase)
            && attribute.Value is { } value
            && value
                .Split([' ', '\t', '\n', '\r', '\f'], StringSplitOptions.RemoveEmptyEntries)
                .Any(token => !token.Contains('@') && _classes.IsMatch(token))
        );
}
