using Razorpier.Core;

namespace Razorpier.Tests;

public class RazorFormatterTests
{
    [Test]
    public async Task Switch_body_keeps_markup_glued_to_closing_brace()
    {
        const string code = "@switch (x)\n{\n    case 1:\n        break; <b>a</b>}\n";
        var first = RazorFormatter.Format(code);
        await Assert.That(first.Succeeded).IsTrue();
        var second = RazorFormatter.Format(first.Code);
        await Assert.That(second.Succeeded).IsTrue();
        await Assert.That(second.Code).IsEqualTo(first.Code);
    }

    [Test]
    [Arguments("listing", RazorFileKind.Component)]
    [Arguments("listing", RazorFileKind.View)]
    [Arguments("xmp", RazorFileKind.Component)]
    [Arguments("xmp", RazorFileKind.View)]
    [Arguments("plaintext", RazorFileKind.View)]
    public async Task Preformatted_elements_keep_their_content_exactly(
        string name,
        RazorFileKind kind
    )
    {
        var code = $"<div>\n<{name}>\n  a   b\n    <b> c </b>\n</{name}>\n</div>\n";
        var result = RazorFormatter.Format(code, kind: kind);
        await Assert.That(result.Errors).IsEmpty();
        await Assert
            .That(result.Code)
            .IsEqualTo($"<div>\n    <{name}>\n  a   b\n    <b> c </b>\n</{name}>\n</div>\n");
    }

    [Test]
    public async Task Plaintext_without_end_tag_keeps_the_rest_of_the_file_exactly()
    {
        const string code = "<p>a</p>\n<plaintext>\n  a   b\n<div>\n  <p> c </p>\n</div>\n";
        var result = RazorFormatter.Format(code, kind: RazorFileKind.View);
        await Assert.That(result.Errors).IsEmpty();
        await Assert.That(result.Code).IsEqualTo(code);
    }

    [Test]
    public async Task Switch_label_with_multi_line_literal_keeps_its_lines()
    {
        const string code =
            "@switch (x)\n{\n    case \"\"\"\n      a\n      \"\"\":\n        break;\n}\n";
        var result = RazorFormatter.Format(code);
        await Assert.That(result.Errors).IsEmpty();
        await Assert.That(result.Code).IsEqualTo(code);
    }

    [Test]
    [Arguments(RazorFileKind.Component)]
    [Arguments(RazorFileKind.View)]
    public async Task Preserve_content_elements_keep_their_content_exactly(RazorFileKind kind)
    {
        const string code = "<admin-list>  a   b  </admin-list>\n";
        var preserved = RazorFormatter.Format(
            code,
            new RazorFormatterOptions { PreserveContentElements = ["ADMIN-LIST"] },
            kind
        );
        await Assert.That(preserved.Errors).IsEmpty();
        await Assert.That(preserved.Code).IsEqualTo(code);

        var formatted = RazorFormatter.Format(code, new RazorFormatterOptions(), kind);
        await Assert.That(formatted.Errors).IsEmpty();
        await Assert.That(formatted.Code).IsEqualTo("<admin-list> a b </admin-list>\n");
    }

    [Test]
    public async Task Preserve_content_keeps_nested_markup_and_code_exactly()
    {
        const string code =
            "<div>\n<x-tree>\n  <li>  a  </li>\n    @if (y) {   <b> z </b> }\n</x-tree>\n</div>\n";
        var result = RazorFormatter.Format(
            code,
            new RazorFormatterOptions { PreserveContentElements = ["x-tree"] },
            RazorFileKind.View
        );
        await Assert.That(result.Errors).IsEmpty();
        await Assert
            .That(result.Code)
            .IsEqualTo(
                "<div>\n    <x-tree>\n  <li>  a  </li>\n    @if (y) {   <b> z </b> }\n</x-tree>\n</div>\n"
            );
    }

    [Test]
    public async Task Option_content_in_views_stays_exact_with_other_preserved_names()
    {
        const string code = "<select><option>  a   b  </option></select>\n";
        var result = RazorFormatter.Format(
            code,
            new RazorFormatterOptions { PreserveContentElements = ["x"] },
            RazorFileKind.View
        );
        await Assert.That(result.Errors).IsEmpty();
        await Assert.That(result.Code).IsEqualTo(code);
    }

    [Test]
    public async Task Verifier_sees_changed_results_and_can_reject_them()
    {
        const string code = "<div   class=\"x\">hi</div>\r\n";
        var seen = new List<(string Original, string Formatted, RazorFileKind Kind)>();
        var accepted = RazorFormatter.Format(
            code,
            new RazorFormatterOptions
            {
                Verifier = (o, f, k) =>
                {
                    seen.Add((o, f, k));
                    return null;
                },
            },
            RazorFileKind.View
        );
        await Assert.That(accepted.Errors).IsEmpty();
        await Assert.That(accepted.Code).IsEqualTo("<div class=\"x\">hi</div>\r\n");
        await Assert
            .That(seen)
            .IsEquivalentTo([
                (
                    "<div   class=\"x\">hi</div>\n",
                    "<div class=\"x\">hi</div>\n",
                    RazorFileKind.View
                ),
            ]);

        var rejected = RazorFormatter.Format(
            code,
            new RazorFormatterOptions { Verifier = (_, _, _) => "differs" }
        );
        await Assert.That(rejected.Code).IsEqualTo(code);
        await Assert
            .That(rejected.Errors)
            .IsEquivalentTo([
                new RazorFormatterError(
                    1,
                    1,
                    "differs",
                    RazorFormatterErrorKind.ExternalVerification
                ),
            ]);
    }

    [Test]
    public async Task Verifier_that_throws_rejects_the_result()
    {
        const string code = "<div   class=\"x\">hi</div>\n";
        var result = RazorFormatter.Format(
            code,
            new RazorFormatterOptions
            {
                Verifier = (_, _, _) => throw new InvalidOperationException("no SDK"),
            }
        );
        await Assert.That(result.Code).IsEqualTo(code);
        await Assert
            .That(result.Errors.Single().Kind)
            .IsEqualTo(RazorFormatterErrorKind.ExternalVerification);
        await Assert
            .That(result.Errors.Single().Message)
            .IsEqualTo("The check could not run: InvalidOperationException: no SDK");
    }

    [Test]
    public async Task Verifier_is_not_called_for_formatted_code()
    {
        var called = false;
        var result = RazorFormatter.Format(
            "<div class=\"x\">hi</div>\n",
            new RazorFormatterOptions
            {
                Verifier = (_, _, _) =>
                {
                    called = true;
                    return "differs";
                },
            }
        );
        await Assert.That(result.Errors).IsEmpty();
        await Assert.That(called).IsFalse();
    }

    [Test]
    [Arguments("@* razorpier-ignore-file *@\n<p   >x</p>\n")]
    [Arguments("<p   >x</p>\n<!--razorpier-ignore-file-->\n")]
    [Arguments("@* razorpier-ignore-file *@\n<p class=\"x\"\"y\">unparseable</p>\n")]
    public async Task Ignore_file_comment_keeps_the_file_as_written(string code)
    {
        var result = RazorFormatter.Format(code);
        await Assert.That(result.Errors).IsEmpty();
        await Assert.That(result.Code).IsEqualTo(code);
    }

    [Test]
    public async Task Ignore_file_needs_the_exact_comment() =>
        await Assert
            .That(RazorFormatter.Format("@* razorpier-ignore-files *@\n<p   >x</p>\n").Code)
            .IsEqualTo("@* razorpier-ignore-files *@\n<p>x</p>\n");

    [Test]
    [Arguments(RazorFileKind.Component)]
    [Arguments(RazorFileKind.View)]
    public async Task Preserve_classes_keep_the_content_of_matching_elements_exactly(
        RazorFileKind kind
    )
    {
        // Without the setting the text is refilled (runs of spaces collapse, line breaks move), which CSS
        // white-space: pre would render.
        const string code =
            "<footer>\n    <span class=\"text-sm whitespace-pre-line\">©   2026\n    Delta Strike</span>\n</footer>\n";
        var options = new RazorFormatterOptions { PreserveContentClasses = ["whitespace-pre*"] };
        var preserved = RazorFormatter.Format(code, options, kind);
        await Assert.That(preserved.Errors).IsEmpty();
        await Assert.That(preserved.Code).IsEqualTo(code);

        var formatted = RazorFormatter.Format(code, new RazorFormatterOptions(), kind);
        await Assert.That(formatted.Errors).IsEmpty();
        await Assert.That(formatted.Code).IsNotEqualTo(code);
    }

    [Test]
    public async Task CSharp_width_applies_to_code_blocks_only()
    {
        const string code =
            "<p class=\"alpha beta\">@(Format(first, second))</p>\n\n@code {\n    private string Name => string.Join(\", \", firstValue, secondValue);\n}\n";
        var narrow = RazorFormatter.Format(
            code,
            new RazorFormatterOptions { Width = 100, CSharpWidth = 60 }
        );
        await Assert.That(narrow.Errors).IsEmpty();
        await Assert
            .That(narrow.Code)
            .IsEqualTo(
                "<p class=\"alpha beta\">@(Format(first, second))</p>\n\n@code {\n    private string Name =>\n        string.Join(\", \", firstValue, secondValue);\n}\n"
            );

        var wide = RazorFormatter.Format(
            code,
            new RazorFormatterOptions { Width = 40, CSharpWidth = 100 }
        );
        await Assert.That(wide.Errors).IsEmpty();
        await Assert
            .That(wide.Code)
            .Contains("    private string Name => string.Join(\", \", firstValue, secondValue);\n");
        // The markup still breaks at Width.
        await Assert.That(wide.Code).StartsWith("<p\n    class=\"alpha beta\">");
    }

    [Test]
    public async Task Invalid_csharp_width_is_reported() =>
        await Assert
            .That(
                RazorFormatter
                    .Format("<p></p>\n", new RazorFormatterOptions { CSharpWidth = 0 })
                    .Errors
            )
            .IsNotEmpty();

    [Test]
    [Arguments(RazorFileKind.Component)]
    [Arguments(RazorFileKind.View)]
    public async Task Keep_inline_text_adds_no_line_break_inside_inline_elements(RazorFileKind kind)
    {
        const string code =
            "<footer>\n<p>Copyright <span>© 2026 Delta Strike International, all rights reserved</span> and more</p>\n</footer>\n";
        var kept = RazorFormatter.Format(
            code,
            new RazorFormatterOptions { Width = 50, KeepInlineText = true },
            kind
        );
        await Assert.That(kept.Errors).IsEmpty();
        await Assert
            .That(kept.Code)
            .Contains("<span>© 2026 Delta Strike International, all rights reserved</span>");
        await Assert
            .That(
                RazorFormatter
                    .Format(
                        kept.Code,
                        new RazorFormatterOptions { Width = 50, KeepInlineText = true },
                        kind
                    )
                    .Code
            )
            .IsEqualTo(kept.Code);

        var refilled = RazorFormatter.Format(code, new RazorFormatterOptions { Width = 50 }, kind);
        await Assert.That(refilled.Errors).IsEmpty();
        await Assert
            .That(refilled.Code)
            .DoesNotContain("<span>© 2026 Delta Strike International, all rights reserved</span>");
    }

    [Test]
    public async Task Keep_inline_text_keeps_existing_line_breaks_and_refills_block_text()
    {
        const string code =
            "<p>first words of a paragraph that is long enough to wrap <b>bold\ntext</b> end</p>\n";
        var result = RazorFormatter.Format(
            code,
            new RazorFormatterOptions { Width = 40, KeepInlineText = true }
        );
        await Assert.That(result.Errors).IsEmpty();
        await Assert
            .That(result.Code)
            .StartsWith("<p>first words of a paragraph that is\n    long enough to wrap\n");
        await Assert.That(result.Code).Contains("<b>bold\n        text</b>");
    }

    [Test]
    [Arguments("<span class=\"pre\">a   b</span>\n", "<span class=\"pre\">a b</span>\n")]
    [Arguments("<span class=\"x-pre\">a   b</span>\n", "<span class=\"x-pre\">a b</span>\n")]
    [Arguments(
        "<span class=\"Whitespace-Pre\">a   b</span>\n",
        "<span class=\"Whitespace-Pre\">a b</span>\n"
    )]
    [Arguments("<span class=\"@pre\">a   b</span>\n", "<span class=\"@pre\">a b</span>\n")]
    [Arguments(
        "<span data-class=\"whitespace-pre\">a   b</span>\n",
        "<span data-class=\"whitespace-pre\">a b</span>\n"
    )]
    [Arguments(
        "<span class=\"a whitespace-pre\">a   b</span>\n",
        "<span class=\"a whitespace-pre\">a   b</span>\n"
    )]
    [Arguments(
        "<span class=\"md:whitespace-pre\">a   b</span>\n",
        "<span class=\"md:whitespace-pre\">a   b</span>\n"
    )]
    public async Task Preserve_classes_match_whole_literal_class_names(string code, string expected)
    {
        var options = new RazorFormatterOptions
        {
            PreserveContentClasses = ["whitespace-pre", "*:whitespace-pre"],
        };
        var result = RazorFormatter.Format(code, options);
        await Assert.That(result.Errors).IsEmpty();
        await Assert.That(result.Code).IsEqualTo(expected);
    }

    [Test]
    [Arguments(
        "<div>\n<p><i>a</i>@if (x) { <b>y</b> }\nt</p>\n</div>\n",
        "<div>\n    <p><i>a</i>@if (x)\n        {\n            <b>y</b>\n        }t</p>\n</div>\n"
    )]
    [Arguments(
        "<div>\n<p><i>a</i>@do { x++; } while (x < 3);\nt</p>\n</div>\n",
        "<div>\n    <p><i>a</i>@do\n        {\n            x++;\n        } while (x < 3);t</p>\n</div>\n"
    )]
    [Arguments(
        "<div>\n<p><i>a</i>@do { x++; } while (x < 3)\nt</p>\n</div>\n",
        "<div>\n    <p><i>a</i>@do\n        {\n            x++;\n        } while (x < 3)\nt</p>\n</div>\n"
    )]
    [Arguments(
        "<div><i>a</i>@if (x) { <b>y</b> }\n    @* c *@\n    @if (z) { <b>w</b> }\n</div>\n",
        "<div><i>a</i>@if (x)\n    {\n        <b>y</b>\n    }\n    @* c *@\n    @if (z)\n    {\n        <b>w</b>\n    }\n</div>\n"
    )]
    public async Task Content_glued_by_a_swallowed_line_ending_follows_the_code_when_it_can(
        string code,
        string expected
    )
    {
        var result = RazorFormatter.Format(code, new RazorFormatterOptions(), RazorFileKind.View);
        await Assert.That(result.Errors).IsEmpty();
        await Assert.That(result.Code).IsEqualTo(expected);
        await Assert
            .That(
                RazorFormatter
                    .Format(result.Code, new RazorFormatterOptions(), RazorFileKind.View)
                    .Code
            )
            .IsEqualTo(expected);
    }

    [Test]
    public async Task Option_content_in_components_stays_exact()
    {
        const string code = "<select @bind=\"x\">\n    <option>  a\n   b  </option>\n</select>\n";
        var result = RazorFormatter.Format(
            code,
            new RazorFormatterOptions(),
            RazorFileKind.Component
        );
        await Assert.That(result.Errors).IsEmpty();
        await Assert.That(result.Code).IsEqualTo(code);
    }

    [Test]
    public async Task Returns_original_code_when_validation_fails()
    {
        const string code = "<p>a</p>\n";
        var result = RazorFormatter.FormatCore(
            code,
            new RazorFormatterOptions(),
            RazorFileKind.Component,
            output => output.Replace("a", "b")
        );
        await Assert.That(result.Succeeded).IsFalse();
        await Assert.That(result.Code).IsEqualTo(code);
    }

    [Test]
    public async Task Returns_original_code_when_output_does_not_parse()
    {
        const string code = "<p>a</p>\n";
        var result = RazorFormatter.FormatCore(
            code,
            new RazorFormatterOptions(),
            RazorFileKind.Component,
            output => output + "@("
        );
        await Assert.That(result.Succeeded).IsFalse();
        await Assert.That(result.Code).IsEqualTo(code);
    }

    [Test]
    public async Task Reports_parse_errors_with_position()
    {
        const string code = "<p>\n@(oops";
        var result = RazorFormatter.Format(code);
        await Assert.That(result.Code).IsEqualTo(code);
        await Assert.That(result.Errors.Single().Line).IsEqualTo(2);
        await Assert.That(result.Errors.Single().Column).IsEqualTo(1);
    }

    [Test]
    public async Task Preserves_crlf_line_endings()
    {
        var result = RazorFormatter.Format("<div>\r\n<p>x</p>\r\n</div>\r\n");
        await Assert.That(result.Code).IsEqualTo("<div>\r\n    <p>x</p>\r\n</div>\r\n");
    }

    [Test]
    public async Task Empty_input_stays_empty() =>
        await Assert.That(RazorFormatter.Format("").Code).IsEqualTo("");

    [Test]
    [Arguments("\n\n  \n", RazorFileKind.View)]
    [Arguments(" \n", RazorFileKind.View)]
    [Arguments("\r\n\t\r\n", RazorFileKind.View)]
    [Arguments("\n\n  \n", RazorFileKind.Component)]
    [Arguments(" \n", RazorFileKind.Component)]
    public async Task Whitespace_only_input_is_left_unchanged(string code, RazorFileKind kind)
    {
        // A whitespace-only partial renders that whitespace.
        var result = RazorFormatter.Format(code, kind: kind);
        await Assert.That(result.Errors).IsEmpty();
        await Assert.That(result.Code).IsEqualTo(code);
    }

    [Test]
    [Arguments("<div \"a   b\" x>t</div>")]
    [Arguments("<p class=\"x\"\"y\">t</p>")]
    [Arguments("<div title=\"a@@Foo(\" @Bar(x,y) \")\"></div>")]
    [Arguments("<td @Foo(a, b) = \"x\">t</td>")]
    [Arguments("<pre \"q\">a   b</pre>")]
    public async Task Unparseable_start_tag_leaves_file_unchanged(string input)
    {
        var code = input + "\n";
        foreach (var kind in new[] { RazorFileKind.Component, RazorFileKind.View })
        {
            var result = RazorFormatter.Format(code, kind: kind);
            await Assert.That(result.Succeeded).IsFalse();
            await Assert.That(result.Errors[0].Kind).IsEqualTo(RazorFormatterErrorKind.Parse);
            await Assert.That(result.Code).IsEqualTo(code);
        }
    }

    [Test]
    [Arguments("<div @if (x) { <text>a=\"b</text> }>  t </div>")]
    [Arguments("<input @if (x) { <text>title='</text> } />")]
    [Arguments("<div @if (x) { <text>a=\"b></text> }>  t </div>")]
    [Arguments("<div @if (x) { <text>><b title=\"</text> }>  t </div>")]
    [Arguments("<div @if (x) { <text>><b</text> }>  t </div>")]
    [Arguments("<div @if (x) { <text>><!-- c</text> }>  t </div>")]
    [Arguments("<div @if (x) { <text>><pre></text> }>  t </div>")]
    [Arguments("<div @if (x) { <text>><textarea></text> }>  t </div>")]
    [Arguments("<div @if (x) { <text>><p>a</p></text> }>  t </div>")]
    [Arguments("<div @if (x) { <text>></div></text> }>  t </div>")]
    [Arguments("<div @if (x) { <text>></text> } class=\"a\">  t </div>")]
    [Arguments("<input @if (x) { <text>></text> } />")]
    [Arguments("<br @if (x) { <text>></text> }>")]
    [Arguments("<div @if (x) { <text>></text> }>  t ")]
    [Arguments("<div @if (x) { <text>></text>@if (y) { <text><i>c</i></text> } }>  t </div>")]
    [Arguments("<div @if (x) { <text><b>hi</b></text> }>  t   u </div>")]
    [Arguments("<div @if (x) { <text><!-- c --></text> }>  t </div>")]
    [Arguments("<div @if (x) {\n@:><b a=x\"y z=\"w>\n}>\n  <p>a</p>\n      <p>b</p>\n</div>")]
    [Arguments("<div @if (x) { <text>a=x\"y b=\"</text> }       class=\"c\">t</div>")]
    [Arguments("<div @if (x) { <text>a\"b</text> }>t</div>")]
    [Arguments("<div @if (x) { <text>a='b'c</text> }>t</div>")]
    [Arguments("<div @if (x) { <text>a=b`c</text> }>t</div>")]
    [Arguments("<div @if (x) { <text>a=b=c</text> }>t</div>")]
    [Arguments("<div @if (x) { <text>a<b</text> }>t</div>")]
    [Arguments("<div @if (x) { <text>=a</text> }>t</div>")]
    [Arguments("<div @if (x) { <text>><b a=b'c></text> }>t</div>")]
    [Arguments("<div @if (x) { <text>><b a\"=c></text> }>t</div>")]
    public async Task Attribute_position_control_flow_leaving_a_quote_open_or_writing_unsafe_markup_leaves_file_unchanged(
        string input
    )
    {
        // A quote opens a value only right after '=' (HTML tokenizer); a quote, '<', '=' or backtick in an attribute
        // name or unquoted value is an HTML parse error (so is a tag written into the start tag). Razorpier keeps the
        // start tag and the content exact, which is not enough when the rest of the file lands inside an attribute value,
        // a comment or a raw-text element, or when the element structure changes.
        var code = input + "\n";
        var result = RazorFormatter.Format(code, kind: RazorFileKind.View);
        await Assert.That(result.Succeeded).IsFalse();
        await Assert.That(result.Errors[0].Kind).IsEqualTo(RazorFormatterErrorKind.Parse);
        await Assert.That(result.Code).IsEqualTo(code);
    }

    [Test]
    [Arguments(
        "<div @if (x) { <text>></text> }>  t </div>",
        "<div @if (x) { <text>></text> }>  t </div>"
    )]
    [Arguments(
        "<div @if (x) { <text>><b>hi</b></text> }>  t   u </div>",
        "<div @if (x) { <text>><b>hi</b></text> }>  t   u </div>"
    )]
    [Arguments(
        "<div @if (x) { <text>><b>c</b></text> }>  t </div>",
        "<div @if (x) { <text>><b>c</b></text> }>  t </div>"
    )]
    [Arguments("<div @if (x) { @:a>\n}>  t </div>", "<div @if (x) { @:a>\n}>  t </div>")]
    [Arguments(
        "<div @if (x) { <text>a</text> } else { <text>></text> }>t</div>",
        "<div @if (x) { <text>a</text> } else { <text>></text> }>t</div>"
    )]
    [Arguments(
        "<div  @if (x)  {  <text>><i>a</i> b</text> }  >\n<p>  a  </p>\n</div>",
        "<div  @if (x)  {  <text>><i>a</i> b</text> }  >\n<p>  a  </p>\n</div>"
    )]
    [Arguments(
        "<section>\n<div @if (x) { <text>></text> }>t</div>\n</section>",
        "<section>\n    <div @if (x) { <text>></text> }>t</div>\n</section>"
    )]
    [Arguments(
        "<p @if (x) { <text>a</text> }\nclass=\"b\">t</p>",
        "<p @if (x) { <text>a</text> }\nclass=\"b\">t</p>"
    )]
    [Arguments(
        "<p @if (x) { <text>a</text> }\nclass=\"b\">  t  u\n</p>",
        "<p @if (x) { <text>a</text> }\nclass=\"b\">  t  u\n</p>"
    )]
    [Arguments(
        "<input @if (x) { <text>a</text> }\nclass=\"b\" />",
        "<input @if (x) { <text>a</text> }\nclass=\"b\" />"
    )]
    [Arguments(
        "<input @if (x) { <text>a</text> }  \n@y />",
        "<input @if (x) { <text>a</text> }  \n@y />"
    )]
    public async Task Start_tag_with_control_flow_writing_a_tag_end_or_glued_to_the_next_line_is_kept_verbatim(
        string input,
        string expected
    )
    {
        // Razor swallows the line ending after the '}', so "a" and "class" are glued; a written '>' ends the start tag
        // early, so the rest of the source start tag and the content are rendered text (both kept exactly).
        var result = RazorFormatter.Format(input + "\n", kind: RazorFileKind.View);
        await Assert.That(result.Errors).IsEmpty();
        await Assert.That(result.Code).IsEqualTo(expected + "\n");
        await Assert
            .That(RazorFormatter.Format(result.Code, kind: RazorFileKind.View).Code)
            .IsEqualTo(result.Code);
    }

    [Test]
    [Arguments(
        "<input @if (x) { <text>a</text> }\n    class=\"b\" />",
        "<input @if (x) { <text>a</text> } class=\"b\" />"
    )]
    [Arguments(
        "<div @if (x) { <text>a</text> }\n>t</div>",
        "<div @if (x) { <text>a</text> }>t</div>"
    )]
    public async Task Indented_attribute_after_control_flow_is_formatted(
        string input,
        string expected
    )
    {
        var result = RazorFormatter.Format(input + "\n", kind: RazorFileKind.View);
        await Assert.That(result.Errors).IsEmpty();
        await Assert.That(result.Code).IsEqualTo(expected + "\n");
    }

    [Test]
    [Arguments("<input @if (x) { <text>title=\"don't\"</text> } />")]
    [Arguments("<input @if (x) { <text>a='\"' b=\"@y\"</text> } />")]
    public async Task Attribute_position_control_flow_with_closed_quotes_is_formatted(string input)
    {
        var result = RazorFormatter.Format(input + "\n", kind: RazorFileKind.View);
        await Assert.That(result.Errors).IsEmpty();
        await Assert.That(result.Code).IsEqualTo(input + "\n");
    }

    [Test]
    [Arguments("<td @Html.Attr(a, b)>x</td>", "@Html.Attr(a, b)")]
    [Arguments(
        "<td @Html.Attr(m => m.Name, \"x   y\")>cell</td>",
        "@Html.Attr(m => m.Name, \"x   y\")"
    )]
    [Arguments("<option @Model.Sel(x, \"y z\") value=\"1\">o</option>", "@Model.Sel(x, \"y z\")")]
    [Arguments("<p @x.y>t</p>", "@x.y")]
    [Arguments("<p @await Foo(a, b)>t</p>", "@await Foo(a, b)")]
    public async Task Implicit_expression_at_attribute_position_is_kept_verbatim(
        string input,
        string attribute
    )
    {
        var code = input + "\n";
        var result = RazorFormatter.Format(code, kind: RazorFileKind.View);
        await Assert.That(result.Errors).IsEmpty();
        await Assert.That(result.Code).Contains(" " + attribute);
        await Assert
            .That(RazorFormatter.Format(result.Code, kind: RazorFileKind.View).Code)
            .IsEqualTo(result.Code);
    }

    [Test]
    public async Task Returns_original_code_when_formatting_throws()
    {
        const string code = "<p>a</p>\n";
        var result = RazorFormatter.FormatCore(
            code,
            new RazorFormatterOptions(),
            RazorFileKind.Component,
            _ => throw new InvalidOperationException("boom")
        );
        await Assert.That(result.Succeeded).IsFalse();
        await Assert.That(result.Code).IsEqualTo(code);
        await Assert
            .That(result.Errors.Single().Message)
            .Contains("Internal error")
            .And.Contains("boom");
    }

    [Test]
    [Arguments(0, 4)]
    [Arguments(-1, 4)]
    [Arguments(100, 0)]
    [Arguments(100, -2)]
    public async Task Rejects_invalid_options_without_throwing(int width, int indentSize)
    {
        const string code = "<div><p>a</p></div>\n";
        var result = RazorFormatter.Format(
            code,
            new RazorFormatterOptions { Width = width, IndentSize = indentSize }
        );
        await Assert.That(result.Succeeded).IsFalse();
        await Assert.That(result.Code).IsEqualTo(code);
    }

    [Test]
    public async Task Formats_nesting_beyond_the_old_limit()
    {
        var code =
            string.Concat(Enumerable.Repeat("<div><span>", 256))
            + "x"
            + string.Concat(Enumerable.Repeat("</span></div>", 256))
            + "\n";
        var result = RazorFormatter.Format(code);
        await Assert.That(result.Errors).IsEmpty();
        await Assert.That(result.Code).IsNotEmpty();
    }

    [Test]
    public async Task Formats_deep_code_nesting_beyond_the_old_limit()
    {
        var code =
            string.Concat(Enumerable.Repeat("@if (a) {", 300)) + "x" + new string('}', 300) + "\n";
        var result = RazorFormatter.Format(code);
        await Assert.That(result.Errors).IsEmpty();
        await Assert.That(result.Code).Contains("@if (a)\n{");
    }

    [Test]
    public async Task Reports_too_deep_nesting_as_error()
    {
        var code =
            string.Concat(Enumerable.Repeat("<div>", 5000))
            + string.Concat(Enumerable.Repeat("</div>", 5000));
        var result = RazorFormatter.Format(code);
        await Assert.That(result.Code).IsEqualTo(code);
        await Assert.That(result.Errors.Single().Message).Contains("Nesting too deep");
    }

    [Test]
    public async Task Rejects_printer_that_drops_space_before_control_flow()
    {
        const string code = "<p>Total: @if (x)\n{\n    <b>y</b>\n}</p>\n";
        var result = RazorFormatter.FormatCore(
            code,
            new RazorFormatterOptions(),
            RazorFileKind.Component,
            output => output.Replace("Total: @if", "Total:@if")
        );
        await Assert.That(result.Succeeded).IsFalse();
        await Assert.That(result.Code).IsEqualTo(code);
    }

    [Test]
    public async Task Rejects_printer_that_turns_space_after_code_block_into_newline()
    {
        const string code = "<span>a</span> @{ var q = 1; } <span>b</span>\n";
        var result = RazorFormatter.FormatCore(
            code,
            new RazorFormatterOptions(),
            RazorFileKind.Component,
            output => output.Replace("} <span>b", "}\n<span>b")
        );
        await Assert.That(result.Succeeded).IsFalse();
    }

    [Test]
    public async Task Rejects_printer_that_breaks_after_code_in_unclosed_inline_element()
    {
        const string code = "<span><b>x @if (a) {<i>y</i>} </span>z\n";
        var result = RazorFormatter.FormatCore(
            code,
            new RazorFormatterOptions(),
            RazorFileKind.View,
            output => output.Replace("} </span>", "}\n</span>")
        );
        await Assert.That(result.Succeeded).IsFalse();
        await Assert.That(result.Code).IsEqualTo(code);
    }

    [Test]
    public async Task Rejects_printer_that_trims_text_element_edges()
    {
        const string code = "@foreach (var i in items)\n{\n    <text>@i, </text>\n}\n";
        var result = RazorFormatter.FormatCore(
            code,
            new RazorFormatterOptions(),
            RazorFileKind.Component,
            output => output.Replace("@i, </text>", "@i,</text>")
        );
        await Assert.That(result.Succeeded).IsFalse();
    }

    [Test]
    public async Task Validation_difference_is_a_verification_error()
    {
        var result = RazorFormatter.FormatCore(
            "<p>a</p>\n",
            new RazorFormatterOptions(),
            RazorFileKind.Component,
            output => output.Replace("a", "b")
        );
        await Assert.That(result.Errors[0].Kind).IsEqualTo(RazorFormatterErrorKind.Verification);
    }

    [Test]
    public async Task Unparseable_output_is_a_verification_error()
    {
        var result = RazorFormatter.FormatCore(
            "<p>a</p>\n",
            new RazorFormatterOptions(),
            RazorFileKind.Component,
            output => output + "@("
        );
        await Assert.That(result.Errors[0].Kind).IsEqualTo(RazorFormatterErrorKind.Verification);
    }

    [Test]
    public async Task Parse_error_has_parse_kind() =>
        await Assert
            .That(RazorFormatter.Format("<p>\n@(oops").Errors[0].Kind)
            .IsEqualTo(RazorFormatterErrorKind.Parse);

    [Test]
    public async Task Exception_is_an_internal_error()
    {
        var result = RazorFormatter.FormatCore(
            "<p>a</p>\n",
            new RazorFormatterOptions(),
            RazorFileKind.Component,
            _ => throw new InvalidOperationException("boom")
        );
        await Assert.That(result.Errors[0].Kind).IsEqualTo(RazorFormatterErrorKind.Internal);
    }

    [Test]
    public async Task Invalid_options_are_internal_errors() =>
        await Assert
            .That(
                RazorFormatter
                    .Format("<p></p>\n", new RazorFormatterOptions { Width = 0 })
                    .Errors[0]
                    .Kind
            )
            .IsEqualTo(RazorFormatterErrorKind.Internal);

    [Test]
    public async Task Changed_string_literal_in_attribute_expression_fails_verification()
    {
        const string code = "<b @onclick='() => Go(\"a b\")'></b>\n";
        var result = RazorFormatter.FormatCore(
            code,
            new RazorFormatterOptions(),
            RazorFileKind.Component,
            output => output.Replace("a b", "a  b")
        );
        await Assert.That(result.Errors[0].Kind).IsEqualTo(RazorFormatterErrorKind.Verification);
        await Assert.That(result.Code).IsEqualTo(code);
    }

    [Test]
    public async Task Dropped_comment_in_expression_fails_verification()
    {
        const string code = "<p>@(a /* keep */ + b)</p>\n";
        var result = RazorFormatter.FormatCore(
            code,
            new RazorFormatterOptions(),
            RazorFileKind.Component,
            output => output.Replace("/* keep */ ", "")
        );
        await Assert.That(result.Errors[0].Kind).IsEqualTo(RazorFormatterErrorKind.Verification);
        await Assert.That(result.Code).IsEqualTo(code);
    }

    [Test]
    public async Task Interpolated_string_in_code_block_formats_without_errors()
    {
        var result = RazorFormatter.Format("@code { string s = $\"{a+b}\"; }\n");
        await Assert.That(result.Errors).IsEmpty();
    }

    [Test]
    public async Task Explicit_expression_in_control_flow_header_is_never_altered()
    {
        const string code = "@if (@(Foo && Bar))\n{\n}\n";
        var result = RazorFormatter.Format(code);
        await Assert.That(result.Code).Contains("@(Foo && Bar)");
    }

    [Test]
    public async Task Expression_inside_ignore_region_is_kept()
    {
        const string code = "@* razorpier-ignore *@\n<p title=\"@(a+b)\">@(c+d)</p>\n";
        var result = RazorFormatter.Format(code);
        await Assert.That(result.Errors).IsEmpty();
        await Assert.That(result.Code).IsEqualTo(code);
    }

    [Test]
    [Arguments(RazorFileKind.Component)]
    [Arguments(RazorFileKind.View)]
    public async Task Keeps_a_missing_final_newline(RazorFileKind kind)
    {
        const string code = "<a href=\"~/#\">@Site.SiteName</a>";
        var result = RazorFormatter.Format(code, null, kind);
        await Assert.That(result.Succeeded).IsTrue();
        await Assert.That(result.Code).IsEqualTo(code);
    }

    [Test]
    public async Task Collapses_trailing_blank_lines_to_one_newline()
    {
        var result = RazorFormatter.Format("<p>x</p>\n\n\n");
        await Assert.That(result.Code).IsEqualTo("<p>x</p>\n");
    }

    [Test]
    public async Task Formats_without_adding_a_final_newline_and_is_stable()
    {
        var first = RazorFormatter.Format("<div>  <p>x</p></div>");
        await Assert.That(first.Succeeded).IsTrue();
        await Assert.That(first.Code.EndsWith('\n')).IsFalse();
        var second = RazorFormatter.Format(first.Code);
        await Assert.That(second.Code).IsEqualTo(first.Code);
    }

    [Test]
    [Arguments("<img a=b/>", RazorFileKind.Component)]
    [Arguments("<img a=b/>", RazorFileKind.View)]
    [Arguments("<img a=@x/>", RazorFileKind.Component)]
    [Arguments("<img a=@x/>", RazorFileKind.View)]
    public async Task Self_closing_glued_to_an_unquoted_value_stays_glued(
        string code,
        RazorFileKind kind
    )
    {
        foreach (var input in new[] { code, code + "\n" })
        {
            var result = RazorFormatter.Format(input, kind: kind);
            await Assert.That(result.Succeeded).IsTrue();
            await Assert.That(result.Code.TrimEnd('\n')).IsEqualTo(code);
            await Assert
                .That(RazorFormatter.Format(result.Code, kind: kind).Code)
                .IsEqualTo(result.Code);
        }
    }

    [Test]
    [Arguments(RazorFileKind.Component)]
    [Arguments(RazorFileKind.View)]
    public async Task Self_closing_after_a_quoted_value_gets_a_space(RazorFileKind kind)
    {
        var result = RazorFormatter.Format("<img a=\"b\"/>\n", kind: kind);
        await Assert.That(result.Code).IsEqualTo("<img a=\"b\" />\n");
    }

    [Test]
    [Arguments("\n@{ var a = 1; }\ntext\n")]
    [Arguments("\n@model object\n<span>a</span>\n")]
    [Arguments("\n@* c *@\ntext\n")]
    public async Task Leading_newline_before_rendered_content_is_kept(string code)
    {
        var result = RazorFormatter.Format(code, kind: RazorFileKind.View);
        await Assert.That(result.Succeeded).IsTrue();
        await Assert.That(result.Code).StartsWith("\n");
        await Assert.That(result.Code).DoesNotStartWith("\n\n");
        await Assert
            .That(RazorFormatter.Format(result.Code, kind: RazorFileKind.View).Code)
            .IsEqualTo(result.Code);
    }

    [Test]
    public async Task Trailing_blank_line_after_swallowing_code_is_kept()
    {
        const string code = "<span>a</span>@{ var a = 1; }\n\n";
        var result = RazorFormatter.Format(code, kind: RazorFileKind.View);
        await Assert.That(result.Succeeded).IsTrue();
        await Assert.That(result.Code).EndsWith("}\n\n");
        await Assert
            .That(RazorFormatter.Format(result.Code, kind: RazorFileKind.View).Code)
            .IsEqualTo(result.Code);
    }

    [Test]
    public async Task Trailing_blank_line_after_a_directive_is_kept()
    {
        var result = RazorFormatter.Format("@model X\n\n", kind: RazorFileKind.View);
        await Assert.That(result.Code).IsEqualTo("@model X\n\n");
        await Assert
            .That(RazorFormatter.Format(result.Code, kind: RazorFileKind.View).Code)
            .IsEqualTo(result.Code);
    }

    [Test]
    // A leading newline is always kept as exactly one newline, also before a block element (it used to be dropped there).
    [Arguments("\n@model X\n\n<div>x</div>\n", "\n@model X\n\n<div>x</div>\n")]
    [Arguments(
        "\n@{\n    var a = 1;\n}\n\n<h2>x</h2>\n<div>\n    <p>y</p>\n</div>\n",
        "\n@{\n    var a = 1;\n}\n\n<h2>x</h2>\n<div>\n    <p>y</p>\n</div>\n"
    )]
    [Arguments("\n\n\n<div>x</div>\n", "\n<div>x</div>\n")]
    [Arguments("  \n\t\n<div>x</div>\n", "\n<div>x</div>\n")]
    [Arguments("\n<!DOCTYPE html>\n<html></html>\n", "\n<!DOCTYPE html>\n<html></html>\n")]
    [Arguments("\n@model X\n\n\n<p>a</p>\n", "\n@model X\n\n<p>a</p>\n")]
    public async Task Leading_blank_line_is_kept_as_one_newline(string code, string expected)
    {
        foreach (var kind in new[] { RazorFileKind.View, RazorFileKind.Component })
        {
            var result = RazorFormatter.Format(code, kind: kind);
            await Assert.That(result.Errors).IsEmpty();
            await Assert.That(result.Code).IsEqualTo(expected);
            await Assert
                .That(RazorFormatter.Format(result.Code, kind: kind).Code)
                .IsEqualTo(result.Code);
        }
    }

    [Test]
    [Arguments(
        "<div>x</div>\n\n@section S {\n    <p>a</p>\n}\n    \n",
        "<div>x</div>\n\n@section S {\n    <p>a</p>\n}\n\n"
    )]
    [Arguments(
        "<div>x</div>\n\n@{\n    var a = 1;\n}\n\n\n",
        "<div>x</div>\n\n@{\n    var a = 1;\n}\n\n"
    )]
    [Arguments("<p>a</p>\n\n@* c *@\n \n", "<p>a</p>\n\n@* c *@\n\n")]
    [Arguments("<p>a</p>\n@model X\n\n", "<p>a</p>\n@model X\n\n")]
    public async Task Trailing_blank_line_after_a_last_line_that_swallows_its_newline_is_kept(
        string code,
        string expected
    )
    {
        // The node before the last construct is rendered markup followed by a newline, which used to drop the blank line.
        var result = RazorFormatter.Format(code, kind: RazorFileKind.View);
        await Assert.That(result.Errors).IsEmpty();
        await Assert.That(result.Code).IsEqualTo(expected);
        await Assert
            .That(RazorFormatter.Format(result.Code, kind: RazorFileKind.View).Code)
            .IsEqualTo(result.Code);
    }

    [Test]
    [Arguments("@model X\n\n<div>x</div>\n")]
    [Arguments("@model X\n@using Y\n\n<p>a</p>\n")]
    [Arguments("<div>x</div>\n\n@section S {\n    <p>a</p>\n}\n")]
    [Arguments("<div>x</div>\n@{\n    var a = 1;\n}\n")]
    [Arguments("<p>a</p>\n")]
    public async Task Normal_document_edges_are_unchanged(string code)
    {
        var result = RazorFormatter.Format(code, kind: RazorFileKind.View);
        await Assert.That(result.Errors).IsEmpty();
        await Assert.That(result.Code).IsEqualTo(code);
    }

    private static readonly RazorFormatterOptions NoWeb = new() { ComponentsWebImported = false };

    [Test]
    [Arguments(
        "<button @onclick=\"()=>Count++\">Add</button>\n",
        "<button @onclick=\"()=>Count++\">Add</button>\n"
    )]
    [Arguments(
        "<button @onclick=\"@(()=>Go(a,b))\">x</button>\n",
        "<button @onclick=\"@(()=>Go(a,b))\">x</button>\n"
    )]
    [Arguments("<input @bind=\"Items[i+1]\" />\n", "<input @bind=\"Items[i+1]\" />\n")]
    [Arguments(
        "<InputText @bind-Value=\"Items[i+1]\" />\n",
        "<InputText @bind-Value=\"Items[i + 1]\" />\n"
    )]
    [Arguments("<div @key=\"Items[i+1]\"></div>\n", "<div @key=\"Items[i + 1]\"></div>\n")]
    [Arguments(
        "@using Microsoft.AspNetCore.Components.Web\n<button @onclick=\"()=>Count++\">Add</button>\n",
        "@using Microsoft.AspNetCore.Components.Web\n<button @onclick=\"() => Count++\">Add</button>\n"
    )]
    // Razor honours an @using directive wherever it sits, not only at the top.
    [Arguments(
        "<button @onclick=\"()=>Count++\">Add</button>\n@using Microsoft.AspNetCore.Components.Web\n",
        "<button @onclick=\"() => Count++\">Add</button>\n@using Microsoft.AspNetCore.Components.Web\n"
    )]
    [Arguments(
        "<div>\n@using Microsoft.AspNetCore.Components.Web\n<button @onclick=\"()=>Count++\">Add</button>\n</div>\n",
        "<div>\n    @using Microsoft.AspNetCore.Components.Web\n    <button @onclick=\"() => Count++\">Add</button>\n</div>\n"
    )]
    [Arguments(
        "@if (ok)\n{\n<div>\n@using Microsoft.AspNetCore.Components.Web\n</div>\n}\n<button @onclick=\"()=>Count++\">Add</button>\n",
        "@if (ok)\n{\n    <div>\n        @using Microsoft.AspNetCore.Components.Web\n    </div>\n}\n<button @onclick=\"() => Count++\">Add</button>\n"
    )]
    // A C# using statement is not a Razor directive: Razor still treats @onclick as plain markup.
    [Arguments(
        "@{ using Microsoft.AspNetCore.Components.Web; }\n<button @onclick=\"()=>Count++\">Add</button>\n",
        "@{\n    using Microsoft.AspNetCore.Components.Web;\n}\n<button @onclick=\"()=>Count++\">Add</button>\n"
    )]
    [Arguments(
        "@code {\n    using Microsoft.AspNetCore.Components.Web;\n}\n<button @onclick=\"()=>Count++\">Add</button>\n",
        "@code {\n    using Microsoft.AspNetCore.Components.Web;\n}\n<button @onclick=\"()=>Count++\">Add</button>\n"
    )]
    [Arguments(
        "@using Microsoft.AspNetCore.Components.Web.Virtualization\n<button @onclick=\"()=>Count++\">Add</button>\n",
        "@using Microsoft.AspNetCore.Components.Web.Virtualization\n<button @onclick=\"()=>Count++\">Add</button>\n"
    )]
    public async Task Without_the_web_import_web_dependent_attributes_are_kept(
        string input,
        string expected
    )
    {
        var result = RazorFormatter.Format(input, NoWeb);
        await Assert.That(result.Code).IsEqualTo(expected);
    }

    [Test]
    [Arguments(
        "@{\n    RenderFragment item = @<button   class=\"flex\"   id=\"go\"><span>a   b</span></button>;\n}\n",
        "@{\n    RenderFragment item = @<button class=\"flex\" id=\"go\"><span>a b</span></button>;\n}\n"
    )]
    [Arguments(
        "@if (ok)\n{\n    RenderFragment item = @<button   class=\"flex\"   id=\"go\">x</button>;\n}\n",
        "@if (ok)\n{\n    RenderFragment item = @<button class=\"flex\" id=\"go\">x</button>;\n}\n"
    )]
    [Arguments(
        "@switch (n)\n{\n    case 1:\n        RenderFragment item = @<span   class=\"a\">x</span>;\n        break;\n}\n",
        "@switch (n)\n{\n    case 1:\n        RenderFragment item = @<span class=\"a\">x</span>;\n        break;\n}\n"
    )]
    public async Task Markup_templates_in_statement_bodies_are_formatted(
        string input,
        string expected
    )
    {
        var result = RazorFormatter.Format(input);
        await Assert.That(result.Errors).IsEmpty();
        await Assert.That(result.Code).IsEqualTo(expected);
        var second = RazorFormatter.Format(result.Code);
        await Assert.That(second.Code).IsEqualTo(expected);
    }

    [Test]
    public async Task Long_implicit_expression_breaks_at_csharpier_line_breaks()
    {
        const string input =
            "<p>@Foo(argumentOneValue, argumentTwoValue, argumentThreeValue, argumentFourValue, argumentFiveValue, argumentSixValue)</p>\n";
        var result = RazorFormatter.Format(input);
        await Assert.That(result.Errors).IsEmpty();
        await Assert.That(result.Code).Contains("@Foo(\n");
        await Assert.That(result.Code).Contains("argumentOneValue,");
        var second = RazorFormatter.Format(result.Code);
        await Assert.That(second.Errors).IsEmpty();
        await Assert.That(second.Code).IsEqualTo(result.Code);
    }

    [Test]
    public async Task Long_implicit_expression_without_delimiters_stays_on_one_line()
    {
        const string input =
            "<p>@Model.FirstProperty.SecondProperty.ThirdProperty.FourthProperty.FifthProperty.SixthProperty.SeventhProperty</p>\n";
        var result = RazorFormatter.Format(input);
        await Assert.That(result.Errors).IsEmpty();
        await Assert.That(result.Code).IsEqualTo(input);
    }

    [Test]
    public async Task With_default_options_element_bind_is_formatted()
    {
        var result = RazorFormatter.Format("<input @bind=\"Items[i+1]\" />\n");
        await Assert.That(result.Code).IsEqualTo("<input @bind=\"Items[i + 1]\" />\n");
    }
}
