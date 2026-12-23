using Razorpier.Core.Docs;

namespace Razorpier.Tests.Docs;

public class DocPrinterTests
{
    private static string Print(Doc doc, int width = 80, bool useTabs = false, string eol = "\n") =>
        DocPrinter.Print(doc, new PrinterSettings(width, useTabs, 4, eol));

    [Test]
    public async Task Group_that_fits_prints_flat() =>
        await Assert.That(Print(D.Group("a", D.Line, "b"))).IsEqualTo("a b\n");

    [Test]
    public async Task Group_that_does_not_fit_breaks() =>
        await Assert.That(Print(D.Group("aaa", D.Line, "bbb"), width: 5)).IsEqualTo("aaa\nbbb\n");

    [Test]
    public async Task Soft_line_disappears_when_flat() =>
        await Assert.That(Print(D.Group("<b>", D.SoftLine, "x"))).IsEqualTo("<b>x\n");

    [Test]
    public async Task Indent_applies_after_break() =>
        await Assert
            .That(
                Print(
                    D.Group("<div>", D.Indent(D.SoftLine, "content"), D.SoftLine, "</div>"),
                    width: 10
                )
            )
            .IsEqualTo("<div>\n    content\n</div>\n");

    [Test]
    public async Task Hard_line_forces_enclosing_group_to_break() =>
        await Assert.That(Print(D.Group("a", D.Line, "b", D.HardLine, "c"))).IsEqualTo("a\nb\nc\n");

    [Test]
    public async Task Fill_wraps_only_where_needed() =>
        await Assert
            .That(Print(D.Fill(["aaa", D.Line, "bbb", D.Line, "ccc"]), width: 7))
            .IsEqualTo("aaa bbb\nccc\n");

    [Test]
    public async Task Literal_line_keeps_original_indentation() =>
        await Assert.That(Print(D.Indent("x", D.LiteralLine, "  y"))).IsEqualTo("x\n  y\n");

    [Test]
    public async Task Hard_line_trims_trailing_whitespace() =>
        await Assert.That(Print(D.Concat("a ", D.HardLine, "b"))).IsEqualTo("a\nb\n");

    [Test]
    public async Task Trailing_non_breaking_space_is_kept() =>
        await Assert.That(Print(D.Concat("a "))).IsEqualTo("a \n");

    [Test]
    public async Task Blank_line_has_no_indentation() =>
        await Assert
            .That(Print(D.Indent("a", D.HardLine, D.HardLine, "b")))
            .IsEqualTo("a\n\n    b\n");

    [Test]
    public async Task Uses_requested_line_ending() =>
        await Assert
            .That(Print(D.Concat("a", D.HardLine, "b"), eol: "\r\n"))
            .IsEqualTo("a\r\nb\r\n");

    [Test]
    public async Task Uses_tabs_when_requested() =>
        await Assert
            .That(Print(D.Concat("a", D.Indent(D.HardLine, "b")), useTabs: true))
            .IsEqualTo("a\n\tb\n");

    [Test]
    public async Task Empty_document_prints_empty_string() =>
        await Assert.That(Print(D.Empty)).IsEqualTo("");

    [Test]
    public async Task Text_with_newline_becomes_literal_lines() =>
        await Assert
            .That(Print(D.Indent("x", D.HardLine, D.Text("a\n  b"))))
            .IsEqualTo("x\n    a\n  b\n");

    [Test]
    public async Task Implicit_string_conversion_rejects_newlines() =>
        await Assert
            .That(() =>
            {
                Doc _ = "a\nb";
            })
            .Throws<ArgumentException>();

    private static Doc Broken(params Doc[] lines) => D.Join(D.HardLine, lines);

    [Test]
    public async Task Conditional_prints_flat_when_it_fits() =>
        await Assert
            .That(
                Print(
                    D.Concat("x(", new ConditionalDoc("a b", _ => Broken("a", "b")), ")"),
                    width: 10
                )
            )
            .IsEqualTo("x(a b)\n");

    [Test]
    public async Task Conditional_prints_broken_when_flat_does_not_fit() =>
        await Assert
            .That(
                Print(
                    D.Concat("x(", new ConditionalDoc("a b", _ => Broken("a", "b")), ")"),
                    width: 5
                )
            )
            .IsEqualTo("x(a\nb)\n");

    [Test]
    public async Task Conditional_counts_the_rest_of_the_line() =>
        await Assert
            .That(Print(D.Concat(new ConditionalDoc("aaaa", _ => "B"), "cccc"), width: 6))
            .IsEqualTo("Bcccc\n");

    [Test]
    public async Task Conditional_passes_the_remaining_width_to_broken()
    {
        var remaining = -1;
        var output = Print(D.Concat("abc", new ConditionalDoc("xxxxxxxxxx", width =>
                {
                    remaining = width;
                    return "y";
                })), width: 10);
        await Assert.That(output).IsEqualTo("abcy\n");
        await Assert.That(remaining).IsEqualTo(7);
    }

    [Test]
    public async Task Conditional_without_flat_breaks_the_enclosing_group() =>
        await Assert
            .That(Print(D.Group("a", D.Line, new ConditionalDoc(null, _ => Broken("b", "c")))))
            .IsEqualTo("a\nb\nc\n");

    [Test]
    public async Task Conditional_with_flat_stays_flat_in_a_flat_group() =>
        await Assert
            .That(Print(D.Group("a", D.Line, new ConditionalDoc("b", _ => "B"))))
            .IsEqualTo("a b\n");

    [Test]
    public async Task Broken_conditional_lines_use_the_enclosing_indentation() =>
        await Assert
            .That(
                Print(
                    D.Concat(
                        "a",
                        D.Indent(
                            D.HardLine,
                            new ConditionalDoc(null, _ => Broken("x", "    y", "z"))
                        )
                    )
                )
            )
            .IsEqualTo("a\n    x\n        y\n    z\n");
}
