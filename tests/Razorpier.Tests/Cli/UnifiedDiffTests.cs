using Razorpier.Cli;

namespace Razorpier.Tests.Cli;

public class UnifiedDiffTests
{
    [Test]
    public async Task Formats_replacement_with_header_and_hunk()
    {
        var diff = UnifiedDiff.Format(
            "a.razor",
            "<div   class=\"x\"  >hi</div>\n",
            "<div class=\"x\">hi</div>\n"
        );
        await Assert
            .That(diff)
            .IsEqualTo(
                "--- a.razor\n+++ a.razor\n@@ -1,1 +1,1 @@\n-<div   class=\"x\"  >hi</div>\n+<div class=\"x\">hi</div>\n"
            );
    }

    [Test]
    public async Task Includes_context_and_marks_missing_final_newlines()
    {
        var diff = UnifiedDiff.Format("a.razor", "a\nb", "a\nc");
        await Assert
            .That(diff)
            .IsEqualTo(
                "--- a.razor\n+++ a.razor\n@@ -1,2 +1,2 @@\n a\n-b\n\\ No newline at end of file\n+c\n\\ No newline at end of file\n"
            );
    }

    [Test]
    public async Task Splits_distant_changes_into_separate_hunks()
    {
        var oldLines = Enumerable.Range(1, 20).Select(line => $"line {line}").ToArray();
        var newLines = oldLines.ToArray();
        newLines[1] = "changed 2";
        newLines[15] = "changed 16";
        var diff = UnifiedDiff.Format(
            "a.razor",
            string.Join("\n", oldLines) + "\n",
            string.Join("\n", newLines) + "\n"
        );
        await Assert.That(diff).Contains("@@ -1,5 +1,5 @@");
        await Assert.That(diff).Contains("@@ -13,7 +13,7 @@");
    }
}
