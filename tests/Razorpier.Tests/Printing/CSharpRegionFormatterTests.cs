using Razorpier.Core;
using Razorpier.Core.Printing;

namespace Razorpier.Tests.Printing;

public class CSharpRegionFormatterTests
{
    private static readonly CSharpRegionFormatter Formatter = new(new RazorFormatterOptions());

    private static string Join(IReadOnlyList<string>? lines) => string.Join("\n", lines!);

    [Test]
    public async Task Formats_members_without_wrapper_indentation()
    {
        var lines = Formatter.FormatMembers("int  x=1;", depth: 1);
        await Assert.That(lines).IsNotNull();
        await Assert.That(Join(lines)).IsEqualTo("int x = 1;");
    }

    [Test]
    public async Task Formats_statements_without_wrapper_indentation()
    {
        var lines = Formatter.FormatStatements("if(a){b();}", depth: 2);
        await Assert.That(Join(lines)).IsEqualTo("if (a)\n{\n    b();\n}");
    }

    [Test]
    public async Task Returns_empty_for_blank_code() =>
        await Assert.That(Formatter.FormatStatements("  \n ", depth: 1)!.Count).IsEqualTo(0);

    [Test]
    public async Task Returns_null_for_invalid_code() =>
        await Assert.That(Formatter.FormatStatements("var x = ;;(", depth: 1)).IsNull();

    [Test]
    public async Task Returns_null_for_multi_line_string() =>
        await Assert
            .That(Formatter.FormatMembers("string s = \"\"\"\n  a\n  \"\"\";", depth: 1))
            .IsNull();

    [Test]
    public async Task Uses_tabs_when_configured()
    {
        var formatter = new CSharpRegionFormatter(
            new RazorFormatterOptions { IndentStyle = IndentStyle.Tabs }
        );
        await Assert
            .That(Join(formatter.FormatStatements("if(a){b();}", depth: 2)))
            .IsEqualTo("if (a)\n{\n\tb();\n}");
    }

    [Test]
    public async Task Expression_has_flat_form_with_normalised_spacing()
    {
        var layout = Formatter.FormatExpression("a+b");
        await Assert.That(layout!.Flat).IsEqualTo("a + b");
    }

    [Test]
    public async Task Await_expression_formats() =>
        await Assert
            .That(Formatter.FormatExpression("await  LoadAsync()")!.Flat)
            .IsEqualTo("await LoadAsync()");

    [Test]
    public async Task Lambda_formats() =>
        await Assert
            .That(Formatter.FormatExpression("async e=>await SaveAsync(e)")!.Flat)
            .IsEqualTo("async e => await SaveAsync(e)");

    [Test]
    public async Task Long_member_chain_breaks_at_the_remaining_width()
    {
        var layout = Formatter.FormatExpression(
            "Orders.Where(o => o.IsOpen).OrderBy(o => o.Date).ThenBy(o => o.Customer.Name).Select(o => o.Total).ToList()"
        );
        await Assert
            .That(Join(layout!.Broken(87)))
            .IsEqualTo(
                "Orders\n    .Where(o => o.IsOpen)\n    .OrderBy(o => o.Date)\n    .ThenBy(o => o.Customer.Name)\n    .Select(o => o.Total)\n    .ToList()"
            );
    }

    [Test]
    public async Task Long_invocation_breaks_its_arguments()
    {
        var layout = Formatter.FormatExpression(
            "SomeVeryLongMethodName(firstArgumentValue, secondArgumentValue, thirdArgumentValue, fourthArgument)"
        );
        await Assert
            .That(Join(layout!.Broken(94)))
            .IsEqualTo(
                "SomeVeryLongMethodName(\n    firstArgumentValue,\n    secondArgumentValue,\n    thirdArgumentValue,\n    fourthArgument\n)"
            );
    }

    [Test]
    public async Task Block_lambda_has_no_flat_form()
    {
        var layout = Formatter.FormatExpression(
            "(RenderFragment)(builder => { builder.AddContent(0, \"x\"); })"
        );
        await Assert.That(layout!.Flat).IsNull();
        await Assert
            .That(Join(layout.Broken(98)))
            .IsEqualTo(
                "(RenderFragment)(\n    builder =>\n    {\n        builder.AddContent(0, \"x\");\n    }\n)"
            );
    }

    [Test]
    public async Task Trailing_line_comment_keeps_the_closing_on_its_own_line()
    {
        var layout = Formatter.FormatExpression("Foo(a) // c");
        await Assert.That(layout!.Flat).IsNull();
        await Assert.That(Join(layout.Broken(98))).IsEqualTo("Foo(\n    a\n) // c\n");
    }

    [Test]
    [Arguments("a +")]
    [Arguments("a; b")]
    [Arguments("")]
    [Arguments("   ")]
    [Arguments("@\"line1\nline2\"")]
    [Arguments("1; } void M() { _ = 2")]
    public async Task Unformattable_expression_returns_null(string code) =>
        await Assert.That(Formatter.FormatExpression(code)).IsNull();

    [Test]
    [Arguments("x")]
    [Arguments("_")]
    [Arguments("Model.Name")]
    [Arguments("order12.Customer.Address.City")]
    [Arguments("_privateField.Value")]
    [Arguments("this.Name")]
    [Arguments("class.Name")]
    [Arguments("await")]
    [Arguments("yield")]
    [Arguments("var.x")]
    [Arguments("nameof")]
    [Arguments("value.Length")]
    [Arguments("a..b")]
    [Arguments("a.")]
    [Arguments(".a")]
    [Arguments("a.1")]
    [Arguments("1a.b")]
    [Arguments("Ünïcode.Name")]
    [Arguments(
        "A.Very.Long.Member.Chain.That.Goes.On.And.On.Past.The.Configured.Width.Of.The.Formatter.Output.Line"
    )]
    public async Task Expression_shortcut_matches_full_formatting(string code)
    {
        var formatter = new CSharpRegionFormatter(new RazorFormatterOptions());
        var expected = formatter.FormatExpressionWithoutShortcut(code);
        var actual = formatter.FormatExpression(code);
        if (expected is null)
        {
            await Assert.That(actual).IsNull();
            return;
        }

        await Assert.That(actual).IsNotNull();
        await Assert.That(actual!.Flat).IsEqualTo(expected.Flat);
        foreach (var remaining in new[] { 0, 10, 40, 80, 120 })
        {
            await Assert
                .That(Join(actual.Broken(remaining)))
                .IsEqualTo(Join(expected.Broken(remaining)));
        }
    }

    [Test]
    [Arguments("Model.Name", true)]
    [Arguments("_x.y1.Z_", true)]
    [Arguments("this.Name", false)]
    [Arguments("var", false)]
    [Arguments("a.b()", false)]
    [Arguments("a .b", false)]
    [Arguments("a..b", false)]
    [Arguments("", false)]
    public async Task Plain_member_chain_is_recognised(string code, bool expected) =>
        await Assert.That(CSharpRegionFormatter.IsPlainMemberChain(code)).IsEqualTo(expected);

    [Test]
    public async Task Expression_layout_is_reused_for_the_same_code()
    {
        var formatter = new CSharpRegionFormatter(new RazorFormatterOptions());
        await Assert
            .That(formatter.FormatExpression("a+b"))
            .IsSameReferenceAs(formatter.FormatExpression("a+b"));
    }
}
