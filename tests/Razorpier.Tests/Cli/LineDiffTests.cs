using Razorpier.Cli;

namespace Razorpier.Tests.Cli;

public class LineDiffTests
{
    [Test]
    public async Task Reports_changed_lines_with_old_and_new_line_numbers()
    {
        var diff = LineDiff.Format("a.razor", "same\nold\nsame2\n", "same\nnew\nadded\nsame2\n");
        await Assert
            .That(string.Join("\n", diff))
            .IsEqualTo("  a.razor:2: - old\n  a.razor:2: + new\n  a.razor:3: + added");
    }

    [Test]
    public async Task Reports_line_ending_only_difference()
    {
        var diff = LineDiff.Format("a.razor", "same\r\nline\r\n", "same\nline\n");
        await Assert.That(string.Join("\n", diff)).IsEqualTo("  a.razor: line endings differ");
    }

    [Test]
    public async Task Caps_changed_lines_and_reports_more()
    {
        var original = string.Join("\n", Enumerable.Range(0, 20).Select(i => $"old{i}"));
        var formatted = string.Join("\n", Enumerable.Range(0, 20).Select(i => $"new{i}"));
        var diff = LineDiff.Format("a.razor", original, formatted);
        await Assert.That(diff.Count).IsEqualTo(LineDiff.MaxChangedLines + 1);
        await Assert.That(diff[0]).IsEqualTo("  a.razor:1: - old0");
        await Assert.That(diff[^1]).IsEqualTo("  a.razor: more differences not shown");
    }
}
