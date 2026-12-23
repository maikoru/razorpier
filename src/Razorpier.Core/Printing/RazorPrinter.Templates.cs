using Razorpier.Core.Docs;
using Razorpier.Core.Syntax;
using Razorpier.Core.Validation;

namespace Razorpier.Core.Printing;

internal sealed partial class RazorPrinter
{
    /// <summary>
    /// Formats a markup template in <c>@code</c> (<c>@&lt;p&gt;...&lt;/p&gt;</c>) with the markup rules: its element
    /// is printed like markup, starting at <paramref name="column"/>, with its lines after the first indented from the
    /// <paramref name="levels"/> levels of the line it starts on. Returns null (keep it as written) when it does not
    /// parse as one element or the printed element would not compare equal to it.
    /// </summary>
    private string? FormatTemplate(string template, int levels, int column)
    {
        var markup = template[1..];
        RazorDocument document;
        try
        {
            document = RazorParser.Parse(markup, _kind);
        }
        catch (RazorParseException)
        {
            return null;
        }

        if (document.Children is not [ElementNode])
        {
            return null;
        }

        // The filler stands for the code before the template (and its '@') on the first line.
        var filler = new string('_', column + 1);
        Doc doc = D.Concat(
            filler,
            new RazorPrinter(markup, _options, _kind, _webImported).PrintTemplate(document)
        );
        for (var level = 0; level < levels; level++)
        {
            doc = D.Indent(doc);
        }

        var output = DocPrinter.Print(
            doc,
            new PrinterSettings(
                _options.Width,
                _options.IndentStyle == IndentStyle.Tabs,
                _options.IndentSize,
                "\n",
                FinalNewline: false
            )
        );
        if (!output.StartsWith(filler, StringComparison.Ordinal))
        {
            return null;
        }

        var formatted = output[filler.Length..];
        if (formatted == markup)
        {
            return template;
        }

        try
        {
            var reparsed = RazorParser.Parse(formatted, _kind);
            if (
                reparsed.Children is not [ElementNode]
                || RazorTreeComparer.Compare(document, reparsed, _preserved) is not null
            )
            {
                return null;
            }
        }
        catch (RazorParseException)
        {
            return null;
        }

        var result = "@" + formatted;
        return CodeTemplates.Find(result) is [var only] && only == (0, result.Length)
            ? result
            : null;
    }

    /// <summary>Prints the one element of a template's markup (see <see cref="FormatTemplate"/>).</summary>
    private Doc PrintTemplate(RazorDocument document)
    {
        return PrintMarkupChildren(document.Children, parentIsBlock: true).Body;
    }
}
