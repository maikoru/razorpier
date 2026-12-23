using Razorpier.Core;
using Razorpier.Core.Syntax;
using Razorpier.Core.Validation;

namespace Razorpier.Tests.Validation;

public class RazorTreeComparerTests
{
    private static string? Compare(string a, string b) =>
        RazorTreeComparer.Compare(RazorParser.Parse(a), RazorParser.Parse(b));

    [Test]
    public async Task Whitespace_inside_raw_and_nested_interpolation_holes_is_ignored() =>
        await Assert
            .That(
                Compare(
                    "<p>@($\"\"\"{a+b}\"\"\")</p><i>@($\"{f($\"{c+d}\")}\")</i>",
                    "<p>@($\"\"\"{a + b}\"\"\")</p><i>@($\"{f($\"{c + d}\")}\")</i>"
                )
            )
            .IsNull();

    [Test]
    public async Task Change_inside_preserved_element_is_detected()
    {
        var preserved = new PreservedContent(["admin-list"], null);
        await Assert
            .That(
                RazorTreeComparer.Compare(
                    RazorParser.Parse("<Admin-List>  a   b  </Admin-List>"),
                    RazorParser.Parse("<Admin-List> a b </Admin-List>"),
                    preserved
                )
            )
            .IsNotNull();
        await Assert
            .That(
                RazorTreeComparer.Compare(
                    RazorParser.Parse("<admin-list>  a   b  </admin-list>"),
                    RazorParser.Parse("<admin-list>  a   b  </admin-list>"),
                    preserved
                )
            )
            .IsNull();
        await Assert
            .That(Compare("<admin-list>  a   b  </admin-list>", "<admin-list> a b </admin-list>"))
            .IsNull();
    }

    [Test]
    [Arguments("listing")]
    [Arguments("xmp")]
    [Arguments("plaintext")]
    public async Task Whitespace_change_inside_preformatted_element_is_detected(string name) =>
        await Assert.That(Compare($"<{name}>a   b</{name}>", $"<{name}>a b</{name}>")).IsNotNull();

    [Test]
    public async Task Whitespace_inside_interpolation_hole_is_ignored() =>
        await Assert.That(Compare("<p>@($\"{a+b} x\")</p>", "<p>@($\"{a + b} x\")</p>")).IsNull();

    [Test]
    public async Task Interpolated_string_literal_text_change_is_detected() =>
        await Assert.That(Compare("<p>@($\"{a+b} x\")</p>", "<p>@($\"{a+b}  x\")</p>")).IsNotNull();

    [Test]
    public async Task Interpolation_hole_change_is_detected() =>
        await Assert.That(Compare("<p>@($\"{a+b} x\")</p>", "<p>@($\"{a-b} x\")</p>")).IsNotNull();

    [Test]
    public async Task Whitespace_at_block_edges_is_ignored() =>
        await Assert.That(Compare("<div> x </div>", "<div>\n    x\n</div>")).IsNull();

    [Test]
    public async Task Space_and_newline_between_words_are_equivalent() =>
        await Assert.That(Compare("<p>a b</p>", "<p>a\n    b</p>")).IsNull();

    [Test]
    public async Task Removing_space_between_inline_content_is_detected() =>
        await Assert.That(Compare("<p>a <b>x</b></p>", "<p>a<b>x</b></p>")).IsNotNull();

    [Test]
    public async Task Attribute_value_change_is_detected() =>
        await Assert.That(Compare("<a href=\"x\"></a>", "<a href=\"y\"></a>")).IsNotNull();

    [Test]
    public async Task CSharp_formatting_is_ignored() =>
        await Assert.That(Compare("@code { int  x=1; }", "@code {\n    int x = 1;\n}")).IsNull();

    [Test]
    public async Task CSharp_token_change_is_detected() =>
        await Assert.That(Compare("@code { int x=1; }", "@code { int x=2; }")).IsNotNull();

    [Test]
    public async Task Trailing_comma_is_ignored() =>
        await Assert
            .That(
                Compare(
                    "@code { int[] a = new[] { 1, 2 }; }",
                    "@code { int[] a = new[] { 1, 2, }; }"
                )
            )
            .IsNull();

    [Test]
    public async Task Comment_change_is_detected() =>
        await Assert.That(Compare("@code { // a\n }", "@code { // b\n }")).IsNotNull();

    [Test]
    public async Task Code_formatting_around_template_is_ignored() =>
        await Assert
            .That(
                Compare(
                    "@code { RenderFragment F=>@<p>a  b</p>; }",
                    "@code {\n    RenderFragment F => @<p>a  b</p>;\n}"
                )
            )
            .IsNull();

    [Test]
    public async Task Code_template_is_compared_like_markup() =>
        await Assert
            .That(
                Compare(
                    "@code { RenderFragment F => @<p>a  b</p>; }",
                    "@code { RenderFragment F => @<p>a\n     b</p>; }"
                )
            )
            .IsNull();

    [Test]
    public async Task Text_change_inside_code_template_is_detected() =>
        await Assert
            .That(
                Compare(
                    "@code { RenderFragment F => @<p>a b</p>; }",
                    "@code { RenderFragment F => @<p>a c</p>; }"
                )
            )
            .IsNotNull();

    [Test]
    public async Task Whitespace_change_inside_pre_in_code_template_is_detected() =>
        await Assert
            .That(
                Compare(
                    "@code { RenderFragment F => @<pre>a\n b</pre>; }",
                    "@code { RenderFragment F => @<pre>a\n     b</pre>; }"
                )
            )
            .IsNotNull();

    [Test]
    public async Task Space_removed_between_inline_elements_in_code_template_is_detected() =>
        await Assert
            .That(
                Compare(
                    "@code { RenderFragment F => @<p><b>a</b> <i>b</i></p>; }",
                    "@code { RenderFragment F => @<p><b>a</b><i>b</i></p>; }"
                )
            )
            .IsNotNull();

    [Test]
    public async Task Do_while_formatting_is_ignored() =>
        await Assert
            .That(
                Compare(
                    "@do{<p>x</p> i++;}while(i<3);",
                    "@do\n{\n    <p>x</p>\n    i++;\n} while (i < 3);"
                )
            )
            .IsNull();

    [Test]
    public async Task Do_while_condition_change_is_detected() =>
        await Assert
            .That(Compare("@do { <p>x</p> } while (i < 3);", "@do { <p>x</p> } while (i < 4);"))
            .IsNotNull();

    [Test]
    public async Task Do_while_semicolon_change_is_detected() =>
        await Assert
            .That(Compare("@{ do { i++; } while (i < 3); }", "@{ do { i++; } while (i < 3) }"))
            .IsNotNull();

    [Test]
    public async Task Do_while_body_change_is_detected() =>
        await Assert
            .That(Compare("@do { <p>x</p> } while (i < 3);", "@do { <p>y</p> } while (i < 3);"))
            .IsNotNull();

    [Test]
    public async Task Control_flow_header_spacing_is_ignored() =>
        await Assert
            .That(Compare("@if(a>1){<p>x</p>}", "@if (a > 1)\n{\n    <p>x</p>\n}"))
            .IsNull();

    [Test]
    public async Task Removing_space_around_control_flow_is_detected() =>
        await Assert
            .That(
                Compare(
                    "<em>x</em> @if (x) { <b>y</b> } <em>z</em>",
                    "<em>x</em>@if (x) { <b>y</b> }<em>z</em>"
                )
            )
            .IsNotNull();

    [Test]
    public async Task Space_before_control_flow_becoming_newline_is_detected() =>
        await Assert
            .That(Compare("<p>Total: @if (x) {<b>y</b>}</p>", "<p>Total:\n@if (x) {<b>y</b>}</p>"))
            .IsNotNull();

    [Test]
    public async Task Newline_after_code_block_becoming_space_is_detected() =>
        await Assert
            .That(
                Compare(
                    "<span>a</span>\n@{ var q = 1; }\n<span>b</span>",
                    "<span>a</span> @{ var q = 1; } <span>b</span>"
                )
            )
            .IsNotNull();

    [Test]
    public async Task Removing_space_around_code_block_is_detected() =>
        await Assert
            .That(
                Compare(
                    "<span>a</span> @{ var q = 1; } <span>b</span>",
                    "<span>a</span>@{ var q = 1; }<span>b</span>"
                )
            )
            .IsNotNull();

    [Test]
    public async Task Same_whitespace_kind_around_code_block_is_equivalent() =>
        await Assert
            .That(
                Compare(
                    "<span>a</span>\n@{ var q = 1; }\n<span>b</span>",
                    "<span>a</span>\n\n@{\n    var q = 1;\n}\n<span>b</span>"
                )
            )
            .IsNull();

    [Test]
    public async Task Space_next_to_razor_comment_becoming_newline_is_detected() =>
        await Assert.That(Compare("<p>a @* c *@ b</p>", "<p>a\n@* c *@\nb</p>")).IsNotNull();

    [Test]
    public async Task Text_element_edges_are_whitespace_sensitive() =>
        await Assert.That(Compare("@{ <text>@i, </text> }", "@{ <text>@i,</text> }")).IsNotNull();

    [Test]
    public async Task Unknown_element_edges_are_whitespace_sensitive() =>
        await Assert.That(Compare("<p><del> x </del></p>", "<p><del>x</del></p>")).IsNotNull();

    [Test]
    public async Task Custom_element_siblings_are_whitespace_sensitive() =>
        await Assert
            .That(Compare("<my-a>1</my-a> <my-b>2</my-b>", "<my-a>1</my-a><my-b>2</my-b>"))
            .IsNotNull();

    [Test]
    public async Task Component_edges_are_whitespace_sensitive() =>
        await Assert
            .That(Compare("<MyButton> Click </MyButton>", "<MyButton>Click</MyButton>"))
            .IsNotNull();

    [Test]
    public async Task Component_siblings_are_whitespace_sensitive() =>
        await Assert
            .That(Compare("<MyA>1</MyA> <MyB>2</MyB>", "<MyA>1</MyA><MyB>2</MyB>"))
            .IsNotNull();

    [Test]
    public async Task Hidden_elements_are_whitespace_sensitive() =>
        await Assert
            .That(
                Compare(
                    "<b>a</b> <script>x</script> <b>b</b>",
                    "<b>a</b><script>x</script><b>b</b>"
                )
            )
            .IsNotNull();

    [Test]
    public async Task Whitespace_between_block_elements_is_ignored() =>
        await Assert
            .That(Compare("<div>a</div> <div>b</div>", "<div>a</div><div>b</div>"))
            .IsNull();

    [Test]
    public async Task Splitting_glued_markup_in_code_is_detected() =>
        await Assert
            .That(
                Compare("@if (x) {<b>a</b><b>b</b>}", "@if (x)\n{\n    <b>a</b>\n    <b>b</b>\n}")
            )
            .IsNotNull();

    [Test]
    public async Task Indenting_column_zero_markup_in_code_is_detected() =>
        await Assert
            .That(Compare("@if (x) {\n<b>a</b>\n}", "@if (x)\n{\n    <b>a</b>\n}"))
            .IsNotNull();

    [Test]
    public async Task Reindenting_markup_in_code_is_ignored() =>
        await Assert
            .That(Compare("@if (x) {\n  <b>a</b>\n}", "@if (x)\n{\n    <b>a</b>\n}"))
            .IsNull();

    [Test]
    public async Task Whitespace_around_text_tags_in_code_is_ignored() =>
        await Assert
            .That(Compare("@if (x) {<text>a</text>}", "@if (x)\n{\n    <text>a</text>\n}"))
            .IsNull();

    [Test]
    public async Task Space_after_code_at_end_of_unclosed_inline_element_becoming_newline_is_detected() =>
        await Assert
            .That(
                Compare(
                    "<span><b>x @if (a) {<i>y</i>} </span>z",
                    "<span><b>x @if (a) {<i>y</i>}\n</span>z"
                )
            )
            .IsNotNull();

    [Test]
    public async Task Text_cannot_collide_with_structural_tokens() =>
        await Assert.That(Compare("<x/>", "<x>/>")).IsNotNull();

    [Test]
    public async Task Whitespace_inside_explicit_expression_is_free() =>
        await Assert.That(Compare("<p>@(a+b)</p>", "<p>@(a +\n    b)</p>")).IsNull();

    [Test]
    public async Task Token_change_inside_explicit_expression_is_detected() =>
        await Assert.That(Compare("<p>@(a+b)</p>", "<p>@(a-b)</p>")).IsNotNull();

    [Test]
    public async Task Dropped_comment_inside_expression_is_detected() =>
        await Assert.That(Compare("<p>@(a /* c */ + b)</p>", "<p>@(a + b)</p>")).IsNotNull();

    [Test]
    public async Task Whitespace_inside_attribute_expression_is_free() =>
        await Assert
            .That(Compare("<p title=\"x @(a+b)\"></p>", "<p title=\"x @(a +\n    b)\"></p>"))
            .IsNull();

    [Test]
    public async Task Attribute_text_next_to_expression_is_exact() =>
        await Assert
            .That(Compare("<p title=\"x @(a)\"></p>", "<p title=\"x  @(a)\"></p>"))
            .IsNotNull();

    [Test]
    public async Task String_literal_inside_directive_value_is_exact() =>
        await Assert
            .That(
                Compare(
                    "<b @onclick='() => Go(\"a b\")'></b>",
                    "<b @onclick='() => Go(\"a  b\")'></b>"
                )
            )
            .IsNotNull();

    [Test]
    public async Task Spacing_inside_directive_value_is_free() =>
        await Assert
            .That(
                Compare(
                    "<b @onclick='()=>Go(\"a b\")'></b>",
                    "<b @onclick='() => Go(\"a b\")'></b>"
                )
            )
            .IsNull();

    [Test]
    public async Task Plain_attribute_value_is_still_exact() =>
        await Assert.That(Compare("<b title=\"Save\"></b>", "<b title=\"Save \"></b>")).IsNotNull();

    [Test]
    public async Task Component_parameter_value_is_still_exact() =>
        await Assert.That(Compare("<My Title=\"a+b\" />", "<My Title=\"a + b\" />")).IsNotNull();

    [Test]
    public async Task Changed_switch_label_is_detected() =>
        await Assert
            .That(
                Compare(
                    "@switch (a)\n{\n    case 1:\n        break;\n}",
                    "@switch (a)\n{\n    case 2:\n        break;\n}"
                )
            )
            .IsNotNull();

    [Test]
    public async Task Statement_moved_between_switch_sections_is_detected() =>
        await Assert
            .That(
                Compare(
                    "@switch (a)\n{\n    case 1:\n        x();\n    case 2:\n        y();\n}",
                    "@switch (a)\n{\n    case 1:\n    case 2:\n        x();\n        y();\n}"
                )
            )
            .IsNotNull();

    [Test]
    public async Task Switch_label_spacing_is_free() =>
        await Assert
            .That(
                Compare(
                    "@switch (a)\n{\n    case  1 :\n        break;\n}",
                    "@switch (a)\n{\n    case 1:\n        break;\n}"
                )
            )
            .IsNull();

    [Test]
    public async Task Spacing_inside_implicit_expression_is_free() =>
        await Assert.That(Compare("<p>@Foo(a,b)</p>", "<p>@Foo(a, b)</p>")).IsNull();

    [Test]
    public async Task Token_change_inside_implicit_expression_is_detected() =>
        await Assert.That(Compare("<p>@Foo(a,b)</p>", "<p>@Foo(a,c)</p>")).IsNotNull();

    [Test]
    public async Task Spacing_inside_implicit_attribute_expression_is_free() =>
        await Assert
            .That(Compare("<p title=\"x @Foo(a,b)\"></p>", "<p title=\"x @Foo(a, b)\"></p>"))
            .IsNull();

    [Test]
    public async Task Text_after_implicit_attribute_expression_is_exact() =>
        await Assert
            .That(Compare("<p title=\"@Foo(a) x\"></p>", "<p title=\"@Foo(a)  x\"></p>"))
            .IsNotNull();

    [Test]
    public async Task Dropping_a_rendered_leading_newline_is_detected() =>
        await Assert
            .That(Compare("\n@{ var a = 1; }\ntext\n", "@{ var a = 1; }\ntext\n"))
            .IsNotNull();

    [Test]
    public async Task Dropping_a_leading_newline_before_a_block_element_is_detected() =>
        await Assert
            .That(Compare("\n@model X\n\n<div>x</div>\n", "@model X\n\n<div>x</div>\n"))
            .IsNotNull();

    [Test]
    public async Task Collapsing_leading_blank_lines_to_one_newline_is_free() =>
        await Assert.That(Compare("\n\n  \n<div>x</div>\n", "\n<div>x</div>\n")).IsNull();

    [Test]
    public async Task Dropping_a_trailing_blank_line_after_markup_and_a_section_is_detected() =>
        await Assert
            .That(
                Compare(
                    "<div>x</div>\n\n@section S {\n}\n    \n",
                    "<div>x</div>\n\n@section S {\n}\n"
                )
            )
            .IsNotNull();

    [Test]
    public async Task Dropping_a_rendered_trailing_blank_line_is_detected() =>
        await Assert
            .That(Compare("<span>a</span>@{ var a = 1; }\n\n", "<span>a</span>@{ var a = 1; }\n"))
            .IsNotNull();

    [Test]
    public async Task Dropping_a_blank_line_after_a_directive_is_detected() =>
        await Assert.That(Compare("@model X\n\n", "@model X\n")).IsNotNull();

    // CSharpier puts modifiers in its canonical order; the order of modifiers does not change the program.
    [Test]
    [Arguments(
        "required public string Name { get; set; }",
        "public required string Name { get; set; }"
    )]
    [Arguments("static public readonly int A = 1;", "public static readonly int A = 1;")]
    [Arguments("async public static Task M() { }", "public static async Task M() { }")]
    [Arguments(
        "override protected internal void M() { }",
        "protected internal override void M() { }"
    )]
    [Arguments("new public void M() { }", "public new void M() { }")]
    [Arguments("partial public class C { }", "public partial class C { }")]
    public async Task Modifier_order_is_ignored(string before, string after) =>
        await Assert
            .That(Compare("@code {\n    " + before + "\n}\n", "@code {\n    " + after + "\n}\n"))
            .IsNull();

    [Test]
    [Arguments(
        "required public string Name { get; set; }",
        "public string required Name { get; set; }"
    )]
    [Arguments("public static int A;", "public int static A;")]
    [Arguments("public static int A;", "public readonly int A;")]
    [Arguments("public static int A;", "public static static int A;")]
    [Arguments(
        "var a = new async(); var b = async new();",
        "var a = async new(); var b = new async();"
    )]
    [Arguments("var f = async () => new Foo();", "var f = new async () => Foo();")]
    [Arguments("public /* a */ static int A;", "static /* a */ public int A;")]
    public async Task Modifier_changes_are_detected(string before, string after) =>
        await Assert
            .That(Compare("@code {\n    " + before + "\n}\n", "@code {\n    " + after + "\n}\n"))
            .IsNotNull();

    private static string? CompareViews(string a, string b) =>
        RazorTreeComparer.Compare(
            RazorParser.Parse(a, RazorFileKind.View),
            RazorParser.Parse(b, RazorFileKind.View)
        );

    [Test]
    [Arguments("<input x=y/>", "<input x=y />")]
    [Arguments("<input @x = y/>", "<input @x = y />")]
    [Arguments("<input @x/>", "<input @x />")]
    [Arguments("<a @if (x) { <text>href=/a</text> }/>", "<a @if (x) { <text>href=/a</text> } />")]
    [Arguments("<input @if (x) { <text>a</text> }\n/>", "<input @if (x) { <text>a</text> } />")]
    public async Task Separating_a_slash_glued_to_the_last_attribute_is_detected(
        string before,
        string after
    ) => await Assert.That(CompareViews(before, after)).IsNotNull();

    [Test]
    [Arguments("<input class=\"a\"/>", "<input class=\"a\" />")]
    [Arguments("<input checked/>", "<input checked />")]
    public async Task Space_before_a_slash_that_no_value_can_take_is_free(
        string before,
        string after
    ) => await Assert.That(CompareViews(before, after)).IsNull();

    [Test]
    public async Task Trimming_option_content_in_a_view_is_detected() =>
        await Assert
            .That(
                CompareViews("<option class=\"a\">  A  </option>", "<option class=\"a\">A</option>")
            )
            .IsNotNull();

    [Test]
    public async Task Trimming_option_content_in_a_component_is_detected() =>
        await Assert
            .That(Compare("<option class=\"a\">  A  </option>", "<option class=\"a\">A</option>"))
            .IsNotNull();

    [Test]
    public async Task Newline_swallowed_after_attribute_position_control_flow_leaves_the_slash_glued() =>
        await Assert
            .That(
                CompareViews(
                    "<input @if (x) { <text>a</text> }\n/>",
                    "<input @if (x) { <text>a</text> }/>"
                )
            )
            .IsNull();

    [Test]
    [Arguments(
        "<div @if (x) { <text>></text> }  >t</div>",
        "<div @if (x) { <text>></text> }>t</div>"
    )]
    [Arguments("<div @if (x) { <text>></text> }>t</div>", "<div @if (x) { <text>></text>}>t</div>")]
    [Arguments(
        "<p @if (x) { <text>a</text> }\nclass=\"b\">t</p>",
        "<p @if (x) { <text>a</text> }\nclass=\"c\">t</p>"
    )]
    [Arguments(
        "<p @if (x) { <text>a</text> }\nclass=\"b\" title=\"c\">t</p>",
        "<p @if (x) { <text>a</text> }\nclass=\"b\"  title=\"c\">t</p>"
    )]
    public async Task Start_tag_change_is_detected_when_control_flow_writes_a_tag_end_or_glues_the_next_line(
        string before,
        string after
    ) => await Assert.That(CompareViews(before, after)).IsNotNull();

    [Test]
    [Arguments(
        "<div @if (x) { <text>></text> }>  t </div>",
        "<div @if (x) { <text>></text> }> t </div>"
    )]
    [Arguments(
        "<div @if (x) { <text>></text> }>  t </div>",
        "<div @if (x) { <text>></text> }>  t</div>"
    )]
    [Arguments(
        "<div @if (x) { <text>></text> }>t</div>",
        "<div @if (x) { <text>></text> }>\nt\n</div>"
    )]
    [Arguments(
        "<p @if (x) { <text>a</text> }\nclass=\"b\">\n<b>t</b> </p>",
        "<p @if (x) { <text>a</text> }\nclass=\"b\"><b>t</b></p>"
    )]
    public async Task Content_edge_change_is_detected_when_control_flow_writes_a_tag_end_or_glues_the_next_line(
        string before,
        string after
    ) => await Assert.That(CompareViews(before, after)).IsNotNull();

    [Test]
    public async Task Inner_content_whitespace_change_is_detected_when_control_flow_writes_a_tag_end() =>
        await Assert
            .That(
                CompareViews(
                    "<div @if (x) { <text>></text> }>  a   b </div>",
                    "<div @if (x) { <text>></text> }>  a\nb </div>"
                )
            )
            .IsNotNull();

    [Test]
    [Arguments(
        "<div @if (x) { <text>></text> }>@{ var y = 1; }\nt</div>",
        "<div @if (x) { <text>></text> }>@{\n        var y = 1;\n    }\n    t</div>"
    )]
    [Arguments(
        "<div @if (x) { <text>></text> }>\n  <p>a</p>\n</div>",
        "<div @if (x) { <text>></text> }>\n    <p>a</p>\n</div>"
    )]
    [Arguments(
        "<p @if (x) { <text>a</text> }\nclass=\"b\"><b>t</b> <i>u</i></p>",
        "<p @if (x) { <text>a</text> }\nclass=\"b\"><b>t</b>\n<i>u</i></p>"
    )]
    public async Task Whole_content_is_compared_exactly_when_the_start_tag_is_verbatim(
        string before,
        string after
    ) => await Assert.That(CompareViews(before, after)).IsNotNull();

    [Test]
    [Arguments("<p>a@{ var y = 1; }\nt</p>", "<p>a@{\n        var y = 1;\n    }\n    t</p>")]
    [Arguments(
        "<p>x<span>@if (y) { <b>q</b> }\nt</span></p>",
        "<p>x<span>@if (y) { <b>q</b> }\n  t</span></p>"
    )]
    [Arguments(
        "<span><i>a</i>@if (y) { <b>q</b> }\n</span>",
        "<span><i>a</i>@if (y) { <b>q</b> }\n    </span>"
    )]
    [Arguments("<i>a</i>@{ var y = 1; }\n  t", "<i>a</i>@{ var y = 1; }\nt")]
    [Arguments("<i>a</i>@{ var y = 1; }\n\nt", "<i>a</i>@{ var y = 1; }\nt")]
    [Arguments("@using A\nt", "@using A\n  t")]
    [Arguments("<p>a@{ var y = 1; }t</p>", "<p>a@{ var y = 1; } t</p>")]
    public async Task Whitespace_after_a_swallowed_line_ending_is_distinguished_from_glued_content(
        string before,
        string after
    )
    {
        await Assert.That(CompareViews(before, after)).IsNotNull();
        await Assert.That(CompareViews(after, before)).IsNotNull();
    }

    [Test]
    [Arguments("<p>a@{ var y = 1; }\nt</p>", "<p>a@{\n        var y = 1;\n    }\nt</p>")]
    [Arguments(
        "<div>\n<p>a</p>\n@{ var y = 1; }\n<p>b</p>\n</div>",
        "<div>\n    <p>a</p>\n    @{\n        var y = 1;\n    }\n    <p>b</p>\n</div>"
    )]
    [Arguments("<p>a @{ var y = 1; }\nt</p>", "<p>a @{ var y = 1; }\n    t</p>")]
    [Arguments("<i>a</i>@{ var y = 1; }\n  t", "<i>a</i>@{ var y = 1; }\n\nt")]
    [Arguments("<p>a@{ var y = 1; }\nt</p>", "<p>a@{\n        var y = 1;\n    }t</p>")]
    [Arguments(
        "<p>x<span>@if (y) { <b>q</b> }\nt</span></p>",
        "<p>x<span>@if (y) { <b>q</b> }t</span></p>"
    )]
    [Arguments(
        "<span><i>a</i>@if (y) { <b>q</b> }\n</span>",
        "<span><i>a</i>@if (y) { <b>q</b> }</span>"
    )]
    public async Task Newline_swallowed_after_code_keeps_equivalent_layouts_equal(
        string before,
        string after
    ) => await Assert.That(CompareViews(before, after)).IsNull();
}
