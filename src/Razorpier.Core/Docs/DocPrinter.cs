using System.Text;

namespace Razorpier.Core.Docs;

internal sealed record PrinterSettings(
    int Width,
    bool UseTabs,
    int IndentSize,
    string EndOfLine,
    bool FinalNewline = true,
    bool FinalBlankLine = false
);

/// <summary>
/// Wadler/prettier-style printer, modeled on CSharpier's DocPrinter (MIT).
/// </summary>
internal static class DocPrinter
{
    private enum Mode
    {
        Break,
        Flat,
    }

    private sealed record Indentation(string Value, int Width);

    private readonly record struct Command(Indentation Indent, Mode Mode, Doc Doc);

    public static string Print(Doc doc, PrinterSettings settings)
    {
        PropagateBreaks(doc);

        var output = new StringBuilder();
        var commands = new Stack<Command>();
        commands.Push(new Command(new Indentation("", 0), Mode.Break, doc));
        var position = 0;
        // Set when a hard line prints in flat mode: the next group must be measured again (prettier's shouldRemeasure).
        var shouldRemeasure = false;

        while (commands.Count > 0)
        {
            var (indent, mode, current) = commands.Pop();
            switch (current)
            {
                case TextDoc text:
                    output.Append(text.Text);
                    position += text.Text.Length;
                    break;
                case ConcatDoc concat:
                    for (var i = concat.Parts.Count - 1; i >= 0; i--)
                    {
                        commands.Push(new Command(indent, mode, concat.Parts[i]));
                    }

                    break;
                case IndentDoc indentDoc:
                    commands.Push(
                        new Command(MakeIndent(indent, settings), mode, indentDoc.Contents)
                    );
                    break;
                case GroupDoc group:
                    if (mode == Mode.Flat && !group.ShouldBreak && !shouldRemeasure)
                    {
                        commands.Push(new Command(indent, Mode.Flat, group.Contents));
                        break;
                    }

                    shouldRemeasure = false;
                    var flat = new Command(indent, Mode.Flat, group.Contents);
                    if (
                        !group.ShouldBreak
                        && Fits(flat, commands, settings.Width - position, mustBeFlat: false)
                    )
                    {
                        commands.Push(flat);
                    }
                    else
                    {
                        commands.Push(new Command(indent, Mode.Break, group.Contents));
                    }

                    break;
                case FillDoc fill:
                    PrintFill(fill, indent, mode, commands, settings.Width - position);
                    break;
                case ConditionalDoc conditional:
                    if (
                        conditional.Flat is not null
                        && (
                            mode == Mode.Flat
                            || Fits(
                                new Command(indent, Mode.Flat, conditional.Flat),
                                commands,
                                settings.Width - position,
                                mustBeFlat: false
                            )
                        )
                    )
                    {
                        commands.Push(new Command(indent, Mode.Flat, conditional.Flat));
                    }
                    else
                    {
                        commands.Push(
                            new Command(
                                indent,
                                Mode.Break,
                                conditional.Broken(settings.Width - position)
                            )
                        );
                    }

                    break;
                case LineDoc line:
                    if (mode == Mode.Flat && line.Kind == LineKind.Line)
                    {
                        output.Append(' ');
                        position++;
                        break;
                    }

                    if (mode == Mode.Flat && line.Kind == LineKind.SoftLine)
                    {
                        break;
                    }

                    if (mode == Mode.Flat)
                    {
                        shouldRemeasure = true;
                    }

                    if (line.Kind == LineKind.LiteralLine)
                    {
                        output.Append('\n');
                        position = 0;
                        break;
                    }

                    TrimTrailingWhitespace(output);
                    output.Append('\n').Append(indent.Value);
                    position = indent.Width;
                    break;
                case BreakParentDoc:
                    break;
                default:
                    throw new InvalidOperationException(
                        $"Unknown doc type {current.GetType().Name}."
                    );
            }
        }

        var result = output.ToString().TrimEnd(' ', '\t', '\n', '\r', '\f');
        if (result.Length == 0)
        {
            return "";
        }

        if (settings.FinalNewline)
        {
            result += settings.FinalBlankLine ? "\n\n" : "\n";
        }

        return settings.EndOfLine == "\n" ? result : result.Replace("\n", settings.EndOfLine);
    }

    private static Indentation MakeIndent(Indentation indent, PrinterSettings settings) =>
        settings.UseTabs
            ? new Indentation(indent.Value + "\t", indent.Width + settings.IndentSize)
            : new Indentation(
                indent.Value + new string(' ', settings.IndentSize),
                indent.Width + settings.IndentSize
            );

    private static void PrintFill(
        FillDoc fill,
        Indentation indent,
        Mode mode,
        Stack<Command> commands,
        int remaining
    )
    {
        var parts = fill.Parts;
        var offset = fill.Offset;
        var count = parts.Count - offset;
        if (count <= 0)
        {
            return;
        }

        var content = parts[offset];
        var contentFlat = new Command(indent, Mode.Flat, content);
        var contentBreak = new Command(indent, Mode.Break, content);
        var contentFits = Fits(contentFlat, null, remaining, mustBeFlat: true);

        if (count == 1)
        {
            commands.Push(contentFits ? contentFlat : contentBreak);
            return;
        }

        var separator = parts[offset + 1];
        var separatorFlat = new Command(indent, Mode.Flat, separator);
        var separatorBreak = new Command(indent, Mode.Break, separator);

        if (count == 2)
        {
            if (contentFits)
            {
                commands.Push(separatorFlat);
                commands.Push(contentFlat);
            }
            else
            {
                commands.Push(separatorBreak);
                commands.Push(contentBreak);
            }

            return;
        }

        var pair = new Command(
            indent,
            Mode.Flat,
            new ConcatDoc([content, separator, parts[offset + 2]])
        );
        var pairFits = Fits(pair, null, remaining, mustBeFlat: true);

        commands.Push(new Command(indent, mode, new FillDoc(parts, offset + 2)));
        if (pairFits)
        {
            commands.Push(separatorFlat);
            commands.Push(contentFlat);
        }
        else if (contentFits)
        {
            commands.Push(separatorBreak);
            commands.Push(contentFlat);
        }
        else
        {
            commands.Push(separatorBreak);
            commands.Push(contentBreak);
        }
    }

    private static bool Fits(Command next, Stack<Command>? rest, int remaining, bool mustBeFlat)
    {
        var stack = new Stack<(Doc Doc, Mode Mode)>();
        stack.Push((next.Doc, next.Mode));
        Command[]? restItems = null;
        var restIndex = 0;

        while (remaining >= 0)
        {
            if (stack.Count == 0)
            {
                if (rest is null)
                {
                    return true;
                }

                restItems ??= rest.ToArray();
                if (restIndex >= restItems.Length)
                {
                    return true;
                }

                var item = restItems[restIndex++];
                stack.Push((item.Doc, item.Mode));
                continue;
            }

            var (doc, mode) = stack.Pop();
            switch (doc)
            {
                case TextDoc text:
                    remaining -= text.Text.Length;
                    break;
                case ConcatDoc concat:
                    for (var i = concat.Parts.Count - 1; i >= 0; i--)
                    {
                        stack.Push((concat.Parts[i], mode));
                    }

                    break;
                case IndentDoc indent:
                    stack.Push((indent.Contents, mode));
                    break;
                case GroupDoc group:
                    if (mustBeFlat && group.ShouldBreak)
                    {
                        return false;
                    }

                    stack.Push((group.Contents, group.ShouldBreak ? Mode.Break : mode));
                    break;
                case FillDoc fill:
                    for (var i = fill.Parts.Count - 1; i >= fill.Offset; i--)
                    {
                        stack.Push((fill.Parts[i], mode));
                    }

                    break;
                case ConditionalDoc conditional:
                    if (conditional.Flat is not null)
                    {
                        stack.Push((conditional.Flat, Mode.Flat));
                        break;
                    }

                    // The broken form ends the line, like a hard line.
                    return !mustBeFlat;
                case LineDoc line:
                    if (line.Kind is LineKind.HardLine or LineKind.LiteralLine)
                    {
                        return !mustBeFlat;
                    }

                    if (mode == Mode.Break)
                    {
                        return true;
                    }

                    if (line.Kind == LineKind.Line)
                    {
                        remaining--;
                    }

                    break;
            }
        }

        return false;
    }

    private static bool PropagateBreaks(Doc doc)
    {
        switch (doc)
        {
            case BreakParentDoc:
                return true;
            case LineDoc line:
                return line.Kind is LineKind.HardLine or LineKind.LiteralLine;
            case ConcatDoc concat:
            {
                var any = false;
                foreach (var part in concat.Parts)
                {
                    any |= PropagateBreaks(part);
                }

                return any;
            }
            case FillDoc fill:
            {
                var any = false;
                for (var i = fill.Offset; i < fill.Parts.Count; i++)
                {
                    any |= PropagateBreaks(fill.Parts[i]);
                }

                return any;
            }
            case IndentDoc indent:
                return PropagateBreaks(indent.Contents);
            case GroupDoc group:
                if (PropagateBreaks(group.Contents))
                {
                    group.ShouldBreak = true;
                }

                return group.ShouldBreak;
            case ConditionalDoc conditional:
                return conditional.Flat is null || PropagateBreaks(conditional.Flat);
            default:
                return false;
        }
    }

    private static void TrimTrailingWhitespace(StringBuilder output)
    {
        var length = output.Length;
        while (length > 0 && output[length - 1] is ' ' or '\t')
        {
            length--;
        }

        output.Length = length;
    }
}
