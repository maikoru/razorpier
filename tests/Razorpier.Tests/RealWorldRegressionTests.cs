using Razorpier.Core;

namespace Razorpier.Tests;

/// <summary>Regressions found by formatting real-world projects (MudBlazor, eShop, nopCommerce).</summary>
public class RealWorldRegressionTests
{
    private static async Task<string> FormatsStably(string code, RazorFileKind kind)
    {
        var first = RazorFormatter.Format(code, kind: kind);
        await Assert.That(first.Errors).IsEmpty();
        var second = RazorFormatter.Format(first.Code, kind: kind);
        await Assert.That(second.Errors).IsEmpty();
        await Assert.That(second.Code).IsEqualTo(first.Code);
        return first.Code;
    }

    // A: the case-label scan must stop at the first ':' that ends the label, not scan on into the section body.
    [Test]
    [Arguments(
        "@switch (n)\n{\n    case 1:\n    {\n        <p title=\"a\nb\">x</p>\n    }\n        break;\n}\n"
    )]
    [Arguments(
        "@switch (n)\n{\n    case 1:\n    {\n        <div>\n            <button class=\"btn btn-primary\" @onclick=\"@(() => Clicked(aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa, bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb, ccccccccccccccc))\" title=\"t\">x</button>\n        </div>\n    }\n        break;\n}\n"
    )]
    public async Task Switch_label_scan_stops_at_the_label_colon(string code) =>
        await FormatsStably(code, RazorFileKind.Component);

    // F: in views Razor writes an @-name at attribute position as an expression and the " = ..." after it as markup,
    // so the spacing around '=' is rendered output and must be kept.
    [Test]
    [Arguments("<div @(x) = \"y\">t</div>", "@(x) = \"y\"")]
    [Arguments("<div @name = \"z\">t</div>", "@name = \"z\"")]
    [Arguments("<div @name= \"z\">t</div>", "@name= \"z\"")]
    [Arguments("<div @name =\"z\" class=\"c\">t</div>", "@name =\"z\" class=\"c\"")]
    [Arguments("<div @name = z>t</div>", "@name = z>")]
    [Arguments("<div @(x) = 'y' @name = \"z\">t</div>", "@(x) = 'y' @name = \"z\"")]
    public async Task View_at_name_attribute_keeps_spacing_around_equals(string input, string kept)
    {
        var output = await FormatsStably(input + "\n", RazorFileKind.View);
        await Assert.That(output).Contains(kept);
    }

    [Test]
    public async Task View_at_name_attribute_with_line_break_before_equals_is_not_supported()
    {
        const string code = "<div @name\n= \"z\">t</div>\n";
        var result = RazorFormatter.Format(code, kind: RazorFileKind.View);
        await Assert.That(result.Errors.Single().Kind).IsEqualTo(RazorFormatterErrorKind.Parse);
        await Assert.That(result.Code).IsEqualTo(code);
    }

    [Test]
    public async Task View_at_name_attribute_without_spaces_still_formats_its_value()
    {
        var output = await FormatsStably("<div @name=\"@(a+b)\">t</div>\n", RazorFileKind.View);
        await Assert.That(output).IsEqualTo("<div @name=\"@(a + b)\">t</div>\n");
    }

    [Test]
    public async Task Component_directive_attribute_with_spaced_equals_is_still_normalized()
    {
        var output = await FormatsStably(
            "<input @bind = \"Items[i+1]\" />\n",
            RazorFileKind.Component
        );
        await Assert.That(output).IsEqualTo("<input @bind=\"Items[i + 1]\" />\n");
    }

    // C: CSharpier reorders modifiers (required public -> public required); verification must accept that.
    [Test]
    public async Task Reordered_modifiers_pass_verification()
    {
        const string code =
            "<p>@x.Name</p>\n@code {\n    class Item\n    {\n        required public string Name { get; set; }\n    }\n}\n";
        var output = await FormatsStably(code, RazorFileKind.Component);
        await Assert.That(output).Contains("public required string Name");
    }

    // D: a comment between the control-flow header and its '{' stays in the header.
    [Test]
    [Arguments(
        "<ul>\n    @for (int r = 0; r < 4; r++) // 4 fake rows\n    {\n        <li>@r</li>\n    }\n</ul>\n",
        "<ul>\n    @for (int r = 0; r < 4; r++) // 4 fake rows\n    {\n        <li>@r</li>\n    }\n</ul>\n"
    )]
    [Arguments("@if (a) /* note */ { <p>x</p> }\n", "@if (a) /* note */\n{\n    <p>x</p>\n}\n")]
    [Arguments(
        "@if (a) { <p>x</p> } else // other\n{ <p>y</p> }\n",
        "@if (a)\n{\n    <p>x</p>\n}\nelse // other\n{\n    <p>y</p>\n}\n"
    )]
    [Arguments(
        "@{\n    for (var i = 0; i < 2; i++) // twice\n    {\n        <b>@i</b>\n    }\n}\n",
        "@{\n    for (var i = 0; i < 2; i++) // twice\n    {\n        <b>@i</b>\n    }\n}\n"
    )]
    public async Task Comment_before_control_flow_brace_is_kept_in_header(
        string input,
        string expected
    )
    {
        var output = await FormatsStably(input, RazorFileKind.Component);
        await Assert.That(output).IsEqualTo(expected);
    }

    // E: in views control flow at attribute position writes attributes conditionally; it is kept exactly as written.
    [Test]
    [Arguments(
        "<button class=\"b\" @if (hide) { <text> disabled=\"disabled\" </text> } data-x=\"y\">Go</button>",
        "@if (hide) { <text> disabled=\"disabled\" </text> }"
    )]
    [Arguments(
        "<input type=\"text\" @if(m){<text>readonly</text>}/>",
        "@if(m){<text>readonly</text>}"
    )]
    [Arguments(
        "<span @if (string.IsNullOrWhiteSpace(p)) { <text> id=\"price-@(id)\" class=\"price-@(id)\" </text> }>x</span>",
        "@if (string.IsNullOrWhiteSpace(p)) { <text> id=\"price-@(id)\" class=\"price-@(id)\" </text> }"
    )]
    [Arguments(
        "<input type=\"checkbox\" name=\"cbUseDownloadURL@(randomNumber)\" id=\"cbUseDownloadURL@(randomNumber)\"\n       @if (download != null && download.UseDownloadUrl) { <text> checked=\"checked\" </text> } />",
        "@if (download != null && download.UseDownloadUrl) { <text> checked=\"checked\" </text> }"
    )]
    [Arguments(
        "<p @foreach (var c in cs) { <text>data-@c=\"1\" </text> }>t</p>",
        "@foreach (var c in cs) { <text>data-@c=\"1\" </text> }"
    )]
    public async Task View_control_flow_in_start_tag_is_kept_verbatim(string input, string kept)
    {
        var output = await FormatsStably(input + "\n", RazorFileKind.View);
        await Assert.That(output).Contains(kept);
    }

    [Test]
    // Moved from RazorFormatterTests.Unparseable_start_tag_leaves_file_unchanged, which checked both kinds.
    [Arguments("<input @if (x) { <text>checked</text> } />")]
    [Arguments("<button @if (hide) { <text> disabled </text> }>Go</button>")]
    [Arguments(
        "<button @if (hide) { <text> disabled </text> } else { <text>x</text> }x>Go</button>"
    )]
    [Arguments("<button @if (hide) { <text> disabled </text>>Go</button>")]
    public async Task Control_flow_in_start_tag_is_not_supported_in_components_or_when_malformed(
        string input
    )
    {
        var code = input + "\n";
        var kinds =
            input.Contains("}x>") || !input.Contains('}')
                ? new[] { RazorFileKind.Component, RazorFileKind.View }
                : [RazorFileKind.Component];
        foreach (var kind in kinds)
        {
            var result = RazorFormatter.Format(code, kind: kind);
            await Assert.That(result.Errors.Single().Kind).IsEqualTo(RazorFormatterErrorKind.Parse);
            await Assert.That(result.Code).IsEqualTo(code);
        }
    }

    // G: in views Razor renders the spaces that start the first rendered line (after lines that render nothing, whose
    // leading spaces and newline it swallows). Before inline content they are visible output, so one space is kept.
    [Test]
    [Arguments(
        "@{\n    var a = 1;\n}\n    <span>a</span>\n",
        "@{\n    var a = 1;\n}\n <span>a</span>\n"
    )]
    [Arguments("    @* c *@\n    <span>a</span>\n", "@* c *@\n <span>a</span>\n")]
    [Arguments("    <span>a</span>\n", " <span>a</span>\n")]
    [Arguments("    @using System\n\t<span>a</span>\n", "@using System\n <span>a</span>\n")]
    [Arguments("@model string\n  hello <b>x</b>\n", "@model string\n hello <b>x</b>\n")]
    [Arguments("@{ var a = 1; }\n    @a <b>x</b>\n", "@{\n    var a = 1;\n}\n @a <b>x</b>\n")]
    public async Task View_keeps_leading_space_before_first_inline_content(
        string input,
        string expected
    )
    {
        var output = await FormatsStably(input, RazorFileKind.View);
        await Assert.That(output).IsEqualTo(expected);
    }

    [Test]
    [Arguments(
        "@{\n    var a = 1;\n}\n    <span>a</span>\n",
        "@{\n    var a = 1;\n}\n<span>a</span>\n",
        RazorFileKind.Component
    )]
    [Arguments(
        "@{\n    var a = 1;\n}\n    <div>a</div>\n",
        "@{\n    var a = 1;\n}\n<div>a</div>\n",
        RazorFileKind.View
    )]
    [Arguments(
        "@{ var a = 1; }\n    @if (a > 0) { <b>x</b> }\n",
        "@{\n    var a = 1;\n}\n@if (a > 0)\n{\n    <b>x</b>\n}\n",
        RazorFileKind.View
    )]
    [Arguments(
        "<b>x</b>\n    @* c *@\n    <span>a</span>\n",
        "<b>x</b>\n@* c *@\n<span>a</span>\n",
        RazorFileKind.View
    )]
    public async Task Leading_space_is_not_kept_where_it_is_not_rendered_or_not_visible(
        string input,
        string expected,
        RazorFileKind kind
    )
    {
        var output = await FormatsStably(input, kind);
        await Assert.That(output).IsEqualTo(expected);
    }

    [Test]
    public async Task Dropping_the_leading_space_of_a_view_is_detected()
    {
        const string code = "@{\n    var a = 1;\n}\n    <span>a</span>\n";
        var result = RazorFormatter.FormatCore(
            code,
            new RazorFormatterOptions(),
            RazorFileKind.View,
            output => output.Replace(" <span>", "<span>")
        );
        await Assert
            .That(result.Errors.Single().Kind)
            .IsEqualTo(RazorFormatterErrorKind.Verification);
        await Assert.That(result.Code).IsEqualTo(code);
    }

    // B: a group inside a fill measured flat up to a hard line must not stay flat for the rest of the body.
    [Test]
    public async Task Long_element_in_if_body_formats_idempotently()
    {
        const string code =
            "@if (show)\n{\n    <span class=\"aaaaaaaaaaaaaa\" title=\"bbbbbbbbbbbbbbbbbbbbbb\" id=\"ccccccccccccccccccccc\" lang=\"ddddddd\">Time to leave. Please close me!</span>\n}\n"
            + "<div>\n    <span class=\"aaaaaaaaaaaaaa\" title=\"bbbbbbbbbbbbbbbbbbbbbb\" id=\"ccccccccccccccccccccc\" lang=\"ddddddd\">Time to leave. Please close me!</span>\n</div>\n";
        var output = await FormatsStably(code, RazorFileKind.Component);
        foreach (var line in output.Split('\n'))
        {
            await Assert.That(line.Length).IsLessThanOrEqualTo(100);
        }
    }
}
