using Razorpier.Core.Syntax;

namespace Razorpier.Tests.Syntax;

public class CodeTemplatesTests
{
    private static List<string>? Find(string code) =>
        CodeTemplates.Find(code)?.Select(range => code[range.Start..range.End]).ToList();

    [Test]
    public async Task Finds_element_and_text_templates()
    {
        const string code =
            "RenderFragment F => @<p>x</p>; RenderFragment<T> G => item => @<li>@item</li>; RenderFragment H => @<text>a</text>;";
        await Assert
            .That(Find(code))
            .IsEquivalentTo(["@<p>x</p>", "@<li>@item</li>", "@<text>a</text>"]);
    }

    [Test]
    public async Task Ignores_templates_inside_strings_and_comments()
    {
        const string code =
            "string s = \"@<p>\"; char c = '@'; // @<b>x</b>\n/* @<i>y</i> */ string v = @\"@<u>\"; RenderFragment F => @<em>z</em>;";
        await Assert.That(Find(code)).IsEquivalentTo(["@<em>z</em>"]);
    }

    [Test]
    public async Task Template_ends_at_its_matching_end_tag()
    {
        const string code = "RenderFragment F => @<div><div>a</div>Don't</div>; int x;";
        await Assert.That(Find(code)).IsEquivalentTo(["@<div><div>a</div>Don't</div>"]);
    }

    [Test]
    public async Task Multi_line_template_is_found_whole()
    {
        const string code = "RenderFragment F => @<tr>\n    <td>a</td>\n</tr>;";
        await Assert.That(Find(code)).IsEquivalentTo(["@<tr>\n    <td>a</td>\n</tr>"]);
    }

    [Test]
    public async Task Whitespace_after_template_belongs_to_it()
    {
        // Razor emits whitespace after a template's end tag (up to and including the first newline) as markup.
        const string code = "RenderFragment F => @<p>x</p>\n    ;\nRenderFragment G => @<b>y</b> ;";
        await Assert.That(Find(code)).IsEquivalentTo(["@<p>x</p>\n", "@<b>y</b> "]);
    }

    [Test]
    public async Task Code_without_templates_has_none()
    {
        await Assert.That(Find("int x = 1;")).IsEmpty();
    }

    [Test]
    public async Task Unclosed_template_is_not_guessed_at()
    {
        await Assert.That(Find("RenderFragment F => @<span>x;")).IsNull();
    }

    [Test]
    public async Task Start_tag_lines_move_with_the_template()
    {
        const string template = "@<Card A=\"1\"\n        B=\"2\" />";
        await Assert
            .That(CodeTemplates.ShiftStartTag(template, 4))
            .IsEqualTo("@<Card A=\"1\"\n            B=\"2\" />");
        await Assert
            .That(CodeTemplates.ShiftStartTag(template, -4))
            .IsEqualTo("@<Card A=\"1\"\n    B=\"2\" />");
    }

    [Test]
    public async Task Start_tag_lines_never_move_left_of_column_zero()
    {
        await Assert
            .That(CodeTemplates.ShiftStartTag("@<p a=\"1\"\n  b=\"2\">x</p>", -5))
            .IsEqualTo("@<p a=\"1\"\nb=\"2\">x</p>");
    }

    [Test]
    public async Task Content_and_end_tag_lines_keep_their_column()
    {
        const string template = "@<div a=\"1\"\n      b=\"2\">\n    <span>x</span>\n</div>";
        await Assert
            .That(CodeTemplates.ShiftStartTag(template, 2))
            .IsEqualTo("@<div a=\"1\"\n        b=\"2\">\n    <span>x</span>\n</div>");
    }

    [Test]
    public async Task Start_tag_is_kept_when_a_line_starts_inside_an_attribute_value()
    {
        const string template = "@<p title=\"one\n   two\"\n   b=\"2\">x</p>";
        await Assert.That(CodeTemplates.ShiftStartTag(template, 3)).IsEqualTo(template);
    }

    [Test]
    public async Task Start_tag_is_kept_when_it_is_indented_with_tabs()
    {
        const string template = "@<p a=\"1\"\n\tb=\"2\">x</p>";
        await Assert.That(CodeTemplates.ShiftStartTag(template, 3)).IsEqualTo(template);
    }

    [Test]
    public async Task Normalized_start_tags_ignore_indentation_only()
    {
        await Assert
            .That(CodeTemplates.NormalizeStartTag("@<p a=\"1\"\n      b=\"2\">\n  x</p>"))
            .IsEqualTo(CodeTemplates.NormalizeStartTag("@<p a=\"1\"\n b=\"2\">\n  x</p>"));
        await Assert
            .That(CodeTemplates.NormalizeStartTag("@<p a=\"1\"\n b=\"2\">\n  x</p>"))
            .IsNotEqualTo(CodeTemplates.NormalizeStartTag("@<p a=\"1\"\n b=\"2\">\n x</p>"));
    }
}
