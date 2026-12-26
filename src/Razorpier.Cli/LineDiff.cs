namespace Razorpier.Cli;

/// <summary>
/// Builds the compact line diff shown when <c>check</c> finds an unformatted file: changed lines only, with old and new
/// line numbers, capped so a large file cannot flood the output.
/// </summary>
internal static class LineDiff
{
    internal const int MaxChangedLines = 10;
    private const long MaxLcsCells = 1_000_000;

    public static IReadOnlyList<string> Format(string file, string original, string formatted)
    {
        var oldLines = SplitLines(original);
        var newLines = SplitLines(formatted);

        var prefix = 0;
        while (
            prefix < oldLines.Length
            && prefix < newLines.Length
            && oldLines[prefix] == newLines[prefix]
        )
        {
            prefix++;
        }

        var suffix = 0;
        while (
            suffix < oldLines.Length - prefix
            && suffix < newLines.Length - prefix
            && oldLines[oldLines.Length - 1 - suffix] == newLines[newLines.Length - 1 - suffix]
        )
        {
            suffix++;
        }

        var oldCount = oldLines.Length - prefix - suffix;
        var newCount = newLines.Length - prefix - suffix;
        if (oldCount == 0 && newCount == 0)
        {
            return original == formatted ? [] : [$"  {file}: line endings differ"];
        }

        var output = new List<string>();
        var hasMore =
            (long)oldCount * newCount <= MaxLcsCells
                ? AddLcsChanges(output, file, oldLines, newLines, prefix, suffix)
                : AddBlockChanges(output, file, oldLines, newLines, prefix, oldCount, newCount);
        if (hasMore)
        {
            output.Add($"  {file}: more differences not shown");
        }

        return output;
    }

    private static string[] SplitLines(string text) =>
        text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');

    private static bool AddLcsChanges(
        List<string> output,
        string file,
        string[] oldLines,
        string[] newLines,
        int prefix,
        int suffix
    )
    {
        var oldCount = oldLines.Length - prefix - suffix;
        var newCount = newLines.Length - prefix - suffix;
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

        var oldIndex = 0;
        var newIndex = 0;
        while (oldIndex < oldCount || newIndex < newCount)
        {
            if (
                oldIndex < oldCount
                && newIndex < newCount
                && oldLines[prefix + oldIndex] == newLines[prefix + newIndex]
            )
            {
                oldIndex++;
                newIndex++;
                continue;
            }

            if (output.Count >= MaxChangedLines)
            {
                return true;
            }

            if (
                newIndex >= newCount
                || (
                    oldIndex < oldCount
                    && lcs[oldIndex + 1, newIndex] >= lcs[oldIndex, newIndex + 1]
                )
            )
            {
                Add(output, file, prefix + oldIndex + 1, '-', oldLines[prefix + oldIndex]);
                oldIndex++;
            }
            else
            {
                Add(output, file, prefix + newIndex + 1, '+', newLines[prefix + newIndex]);
                newIndex++;
            }
        }

        return false;
    }

    private static bool AddBlockChanges(
        List<string> output,
        string file,
        string[] oldLines,
        string[] newLines,
        int prefix,
        int oldCount,
        int newCount
    )
    {
        var oldShown = Math.Min(oldCount, MaxChangedLines / 2);
        var newShown = Math.Min(newCount, MaxChangedLines - oldShown);
        var remaining = MaxChangedLines - oldShown - newShown;
        if (remaining > 0)
        {
            oldShown += Math.Min(oldCount - oldShown, remaining);
            remaining = MaxChangedLines - oldShown - newShown;
            newShown += Math.Min(newCount - newShown, remaining);
        }

        for (var i = 0; i < oldShown; i++)
        {
            Add(output, file, prefix + i + 1, '-', oldLines[prefix + i]);
        }

        for (var j = 0; j < newShown; j++)
        {
            Add(output, file, prefix + j + 1, '+', newLines[prefix + j]);
        }

        return oldShown < oldCount || newShown < newCount;
    }

    private static void Add(List<string> output, string file, int line, char sign, string text) =>
        output.Add($"  {file}:{line}: {sign}{(text.Length == 0 ? "" : " " + text)}");
}
