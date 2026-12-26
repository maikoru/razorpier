using System.Text;

namespace Razorpier.Cli;

/// <summary>Formats a unified diff with three lines of context around each changed region.</summary>
internal static class UnifiedDiff
{
    private const int ContextLines = 3;
    private const long MaxLcsCells = 2_000_000;

    public static string Format(string file, string original, string formatted)
    {
        if (original == formatted)
        {
            return "";
        }

        var oldLines = SplitLines(original);
        var newLines = SplitLines(formatted);
        var ops = BuildOperations(oldLines, newLines);
        var hunks = BuildHunks(ops);
        var output = new StringBuilder();
        output.Append("--- ").Append(file).Append('\n');
        output.Append("+++ ").Append(file).Append('\n');
        foreach (var (start, end) in hunks)
        {
            var oldCount = 0;
            var newCount = 0;
            for (var i = start; i <= end; i++)
            {
                if (ops[i].Prefix != '+')
                {
                    oldCount++;
                }

                if (ops[i].Prefix != '-')
                {
                    newCount++;
                }
            }

            var oldStart = oldCount == 0 ? ops[start].OldBefore : ops[start].OldBefore + 1;
            var newStart = newCount == 0 ? ops[start].NewBefore : ops[start].NewBefore + 1;
            output
                .Append("@@ -")
                .Append(oldStart)
                .Append(',')
                .Append(oldCount)
                .Append(" +")
                .Append(newStart)
                .Append(',')
                .Append(newCount)
                .Append(" @@\n");
            for (var i = start; i <= end; i++)
            {
                var op = ops[i];
                output.Append(op.Prefix).Append(op.Text).Append('\n');
                if (!op.HasNewline)
                {
                    output.Append("\\ No newline at end of file\n");
                }
            }
        }

        return output.ToString();
    }

    private static List<Line> SplitLines(string text)
    {
        var lines = new List<Line>();
        var start = 0;
        while (start < text.Length)
        {
            var newline = text.IndexOf('\n', start);
            if (newline < 0)
            {
                lines.Add(new Line(text[start..], false));
                break;
            }

            lines.Add(new Line(text[start..newline], true));
            start = newline + 1;
        }

        return lines;
    }

    private static List<DiffOp> BuildOperations(List<Line> oldLines, List<Line> newLines)
    {
        var prefix = 0;
        while (
            prefix < oldLines.Count
            && prefix < newLines.Count
            && oldLines[prefix] == newLines[prefix]
        )
        {
            prefix++;
        }

        var suffix = 0;
        while (
            suffix < oldLines.Count - prefix
            && suffix < newLines.Count - prefix
            && oldLines[oldLines.Count - 1 - suffix] == newLines[newLines.Count - 1 - suffix]
        )
        {
            suffix++;
        }

        var ops = new List<DiffOp>(oldLines.Count + newLines.Count);
        for (var i = 0; i < prefix; i++)
        {
            ops.Add(EqualOp(oldLines[i], i, i));
        }

        var oldIndex = prefix;
        var newIndex = prefix;
        var oldEnd = oldLines.Count - suffix;
        var newEnd = newLines.Count - suffix;
        var oldCount = oldEnd - prefix;
        var newCount = newEnd - prefix;
        if ((long)oldCount * newCount <= MaxLcsCells)
        {
            AddLcsOperations(ops, oldLines, newLines, prefix, oldCount, newCount, oldEnd, newEnd);
        }
        else
        {
            while (oldIndex < oldEnd)
            {
                ops.Add(DeleteOp(oldLines[oldIndex], oldIndex, newIndex));
                oldIndex++;
            }

            while (newIndex < newEnd)
            {
                ops.Add(InsertOp(newLines[newIndex], oldIndex, newIndex));
                newIndex++;
            }
        }

        for (var i = 0; i < suffix; i++)
        {
            var oldLineIndex = oldEnd + i;
            var newLineIndex = newEnd + i;
            ops.Add(EqualOp(oldLines[oldLineIndex], oldLineIndex, newLineIndex));
        }

        return ops;
    }

    private static void AddLcsOperations(
        List<DiffOp> ops,
        List<Line> oldLines,
        List<Line> newLines,
        int prefix,
        int oldCount,
        int newCount,
        int oldEnd,
        int newEnd
    )
    {
        var lcs = new int[oldCount + 1, newCount + 1];
        for (var i = oldCount - 1; i >= 0; i--)
        {
            for (var j = newCount - 1; j >= 0; j--)
            {
                lcs[i, j] =
                    oldLines[prefix + i] == newLines[prefix + j]
                        ? lcs[i + 1, j + 1] + 1
                        : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
            }
        }

        var oldIndex = prefix;
        var newIndex = prefix;
        while (oldIndex < oldEnd || newIndex < newEnd)
        {
            if (oldIndex < oldEnd && newIndex < newEnd && oldLines[oldIndex] == newLines[newIndex])
            {
                ops.Add(EqualOp(oldLines[oldIndex], oldIndex, newIndex));
                oldIndex++;
                newIndex++;
                continue;
            }

            var oldMid = oldIndex - prefix;
            var newMid = newIndex - prefix;
            if (
                newIndex >= newEnd
                || (oldIndex < oldEnd && lcs[oldMid + 1, newMid] >= lcs[oldMid, newMid + 1])
            )
            {
                ops.Add(DeleteOp(oldLines[oldIndex], oldIndex, newIndex));
                oldIndex++;
            }
            else
            {
                ops.Add(InsertOp(newLines[newIndex], oldIndex, newIndex));
                newIndex++;
            }
        }
    }

    private static List<(int Start, int End)> BuildHunks(List<DiffOp> ops)
    {
        var hunks = new List<(int Start, int End)>();
        int? start = null;
        var end = -1;
        for (var i = 0; i < ops.Count; i++)
        {
            if (ops[i].Prefix == ' ')
            {
                continue;
            }

            var candidateStart = Math.Max(0, i - ContextLines);
            var candidateEnd = Math.Min(ops.Count - 1, i + ContextLines);
            if (start is null)
            {
                start = candidateStart;
                end = candidateEnd;
            }
            else if (candidateStart <= end + 1)
            {
                end = Math.Max(end, candidateEnd);
            }
            else
            {
                hunks.Add((start.Value, end));
                start = candidateStart;
                end = candidateEnd;
            }
        }

        if (start is not null)
        {
            hunks.Add((start.Value, end));
        }

        return hunks;
    }

    private static DiffOp EqualOp(Line line, int oldBefore, int newBefore) =>
        new(' ', line.Text, line.HasNewline, oldBefore, newBefore);

    private static DiffOp DeleteOp(Line line, int oldBefore, int newBefore) =>
        new('-', line.Text, line.HasNewline, oldBefore, newBefore);

    private static DiffOp InsertOp(Line line, int oldBefore, int newBefore) =>
        new('+', line.Text, line.HasNewline, oldBefore, newBefore);

    private readonly record struct Line(string Text, bool HasNewline);

    private readonly record struct DiffOp(
        char Prefix,
        string Text,
        bool HasNewline,
        int OldBefore,
        int NewBefore
    );
}
