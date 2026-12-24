using Razorpier.Core.Docs;
using Razorpier.Core.Syntax;

namespace Razorpier.Core.Printing;

internal sealed partial class RazorPrinter
{
    private Doc PrintCodeDirective(CodeDirectiveNode node)
    {
        var lines = _csharp.FormatMembersWithTemplates(node.Code, _depth + 1, FormatTemplate);
        if (lines is null)
        {
            return D.Text(Source(node));
        }

        var header = "@" + node.Keyword + " {";
        if (lines.Count == 0)
        {
            return D.Concat(header, D.HardLine, "}");
        }

        // D.Text: a multi-line template's continuation lines are printed verbatim (markup whitespace is rendered).
        var body = D.Join(D.HardLine, lines.Select(D.Text));
        return D.Concat(header, D.Indent(D.HardLine, body), D.HardLine, "}");
    }

    private Doc PrintSection(SectionNode node)
    {
        var header = "@section " + node.Name + " {";
        _depth++;
        var children = PrintMarkupChildren(node.Children, parentIsBlock: true);
        _depth--;
        if (children.IsEmpty || children.IsWhitespaceOnly)
        {
            return D.Concat(header, D.HardLine, "}");
        }

        return D.Concat(header, D.Indent(D.HardLine, children.Body), D.HardLine, "}");
    }

    private Doc PrintCodeBlock(CodeBlockNode node) => PrintBlockBody("@{", node.Items);

    private Doc PrintControlFlow(ControlFlowNode node)
    {
        var parts = new List<Doc>();
        for (var i = 0; i < node.Clauses.Count; i++)
        {
            var clause = node.Clauses[i];
            if (i > 0)
            {
                parts.Add(D.HardLine);
            }

            var prefix = i == 0 && node.HasAt ? "@" : "";
            var header =
                prefix + clause.Keyword + (clause.Header.Length > 0 ? " " + clause.Header : "");
            parts.Add(D.Text(header));
            parts.Add(D.HardLine);
            parts.Add(
                clause.Keyword == "switch"
                    ? PrintSwitchBody(clause.Body)
                    : PrintBlockBody("{", clause.Body)
            );
        }

        if (node.WhileTail is { } tail)
        {
            parts.Add(" while " + tail.Condition + (tail.HasSemicolon ? ";" : ""));
        }

        return D.Concat(parts);
    }

    private Doc PrintBlockBody(string opening, IReadOnlyList<RazorNode> items)
    {
        _depth++;
        var body = PrintCodeItems(items);
        _depth--;
        if (body is null)
        {
            return D.Concat(opening, D.HardLine, "}");
        }

        var first = items[0];
        var last = items[^1];
        Doc leading =
            !WhitespaceRules.IsCodeMarkup(first) ? D.HardLine
            : !RazorParser.IsWhitespace(_source[first.Start - 1]) ? D.Empty
            : _source[first.Start - 1] == '\n' ? D.LiteralLine
            : D.HardLine;
        Doc trailing =
            WhitespaceRules.IsCodeMarkup(last) && !RazorParser.IsWhitespace(_source[last.End])
                ? D.Empty
                : D.HardLine;
        return D.Concat(opening, D.Indent(leading, body), trailing, "}");
    }

    /// <summary>Separator before a code item; keeps markup glued or at column 0 where the source had it so.</summary>
    private Doc CodeItemSeparator(RazorNode previous, RazorNode item)
    {
        var glued = previous.End == item.Start;
        if (glued && (WhitespaceRules.IsCodeMarkup(previous) || WhitespaceRules.IsCodeMarkup(item)))
        {
            return D.Empty;
        }

        var blank = HasBlankLineBetween(previous.End, item.Start);
        if (WhitespaceRules.IsCodeMarkup(item) && _source[item.Start - 1] == '\n')
        {
            return blank ? D.Concat(D.LiteralLine, D.LiteralLine) : D.LiteralLine;
        }

        return blank ? D.Concat(D.HardLine, D.HardLine) : D.HardLine;
    }

    private Doc? PrintCodeItems(IReadOnlyList<RazorNode> items)
    {
        if (items.Count == 0)
        {
            return null;
        }

        var parts = new List<Doc>();
        RazorNode? previous = null;
        var i = 0;
        while (i < items.Count)
        {
            var item = items[i];
            var groupEnd = i;
            Doc doc;
            if (previous is not null && IgnoreMarkers.Kind(previous) == IgnoreKind.Next)
            {
                doc = D.Text(Source(item));
            }
            else if (item is CSharpStatementNode)
            {
                while (groupEnd + 1 < items.Count && items[groupEnd + 1] is CSharpStatementNode)
                {
                    groupEnd++;
                }

                doc = PrintCSharpStatements(item.Start, items[groupEnd].End);
            }
            else
            {
                doc = PrintCodeItem(item);
            }

            if (previous is not null)
            {
                parts.Add(CodeItemSeparator(previous, item));
            }

            parts.Add(doc);
            previous = items[groupEnd];
            i = groupEnd + 1;
        }

        return D.Concat(parts);
    }

    private Doc PrintCSharpStatements(int start, int end)
    {
        var code = _source[start..end];
        var lines = _csharp.FormatStatementsWithTemplates(code, _depth, FormatTemplate);
        return lines is null ? D.Text(code) : Lines(lines);
    }

    private Doc PrintCodeItem(RazorNode item) =>
        item switch
        {
            ElementNode element => PrintElement(element),
            ControlFlowNode controlFlow => PrintControlFlow(controlFlow),
            CodeBlockNode codeBlock => PrintCodeBlock(codeBlock),
            BlockNode block => PrintBlockBody("{", block.Items),
            _ => D.Text(Source(item)),
        };

    /// <summary>A switch body: each label one level in, each section's items one level further in.</summary>
    private Doc PrintSwitchBody(IReadOnlyList<RazorNode> items)
    {
        if (items.Count == 0)
        {
            return D.Concat("{", D.HardLine, "}");
        }

        _depth++;
        var parts = new List<Doc>();
        RazorNode? previous = null;
        var i = 0;
        while (i < items.Count)
        {
            if (items[i] is SwitchLabelNode label)
            {
                if (previous is not null)
                {
                    parts.Add(CodeItemSeparator(previous, label));
                }

                parts.Add(PrintSwitchLabel(label.Text.Trim()));
                previous = label;
                i++;
                continue;
            }

            var end = i;
            while (end < items.Count && items[end] is not SwitchLabelNode)
            {
                end++;
            }

            var section = items.Skip(i).Take(end - i).ToList();
            _depth++;
            var body = PrintCodeItems(section)!;
            _depth--;
            parts.Add(
                D.Indent(previous is null ? D.Empty : CodeItemSeparator(previous, section[0]), body)
            );
            previous = section[^1];
            i = end;
        }

        _depth--;
        Doc trailing =
            WhitespaceRules.IsCodeMarkup(items[^1])
            && !RazorParser.IsWhitespace(_source[items[^1].End])
                ? D.Empty
                : D.HardLine;
        return D.Concat("{", D.Indent(D.HardLine, D.Concat(parts)), trailing, "}");
    }

    /// <summary>
    /// A switch label; continuation lines (<c>when ...</c>) are trimmed and indented one level deeper than the label.
    /// A label containing a multi-line token (such as a raw string) or block comment is printed as written.
    /// </summary>
    private static Doc PrintSwitchLabel(string text)
    {
        if (
            !text.Contains('\n')
            || CSharpRegionFormatter.ContainsMultiLineToken(text)
            || CSharpRegionFormatter.ContainsMultiLineComment(text)
        )
        {
            return D.Text(text);
        }

        var lines = text.Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.Length > 0)
            .ToList();
        return D.Concat(
            lines[0],
            D.Indent(lines.Skip(1).Select(line => D.Concat(D.HardLine, line)).ToArray())
        );
    }

    private bool HasBlankLineBetween(int start, int end) =>
        _source.AsSpan(start, end - start).Count('\n') >= 2;

    private static Doc Lines(IReadOnlyList<string> lines) =>
        D.Join(D.HardLine, lines.Select(line => D.Text(line)));
}
