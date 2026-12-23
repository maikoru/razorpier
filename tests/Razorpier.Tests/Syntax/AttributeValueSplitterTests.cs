using Razorpier.Core.Syntax;

namespace Razorpier.Tests.Syntax;

public class AttributeValueSplitterTests
{
    private static AttributeTextPart T(string text) => new(text);

    private static AttributeExpressionPart E(string code) =>
        new(code, AttributeExpressionKind.Explicit);

    private static AttributeExpressionPart I(string code) =>
        new(code, AttributeExpressionKind.Implicit);

    private static AttributeExpressionPart C(string code) =>
        new(code, AttributeExpressionKind.Directive);

    private static async Task Check(
        string name,
        string value,
        char? quote,
        params AttributeValuePart[] expected
    ) =>
        await Assert
            .That(AttributeValueSplitter.Split(name, value, quote))
            .IsEquivalentTo(expected);

    [Test]
    public async Task Razor_comment_hides_expression() =>
        await Check("o", "x @*@(a+b)*@ y", '"', T("x @*@(a+b)*@ y"));

    [Test]
    public async Task Code_block_hides_expression() =>
        await Check("o", "@{ var s = \"@(a+b)\"; }", '\'', T("@{ var s = \"@(a+b)\"; }"));

    [Test]
    public async Task Control_flow_block_hides_expression() =>
        await Check(
            "o",
            "@if (x) { var s = \"@(a+b)\"; }",
            '\'',
            T("@if (x) { var s = \"@(a+b)\"; }")
        );

    [Test]
    public async Task Mixed_text_and_explicit_expression() =>
        await Check(
            "class",
            "btn @(x ? \"a\" : \"b\") end",
            '"',
            T("btn "),
            E("x ? \"a\" : \"b\""),
            T(" end")
        );

    [Test]
    public async Task Whole_value_explicit_expression() =>
        await Check("title", "@(a+b)", '"', E("a+b"));

    [Test]
    public async Task Unquoted_explicit_expression() =>
        await Check("Items", "@(a+b)", null, E("a+b"));

    [Test]
    public async Task Unquoted_mid_value_expression_is_text() =>
        await Check("a", "-@(a+b)", null, T("-@(a+b)"));

    [Test]
    public async Task Unbalanced_explicit_expression_is_text() =>
        await Check("a", "x @(b", '"', T("x @(b"));

    [Test]
    public async Task Implicit_expression_is_an_implicit_part() =>
        await Check("Value", "@Foo(a,b)", '"', I("Foo(a,b)"));

    [Test]
    public async Task Mixed_text_and_implicit_expression() =>
        await Check("class", "btn @Css(a,b) x", '"', T("btn "), I("Css(a,b)"), T(" x"));

    [Test]
    public async Task Unquoted_implicit_expression_is_text() =>
        await Check("a", "@Foo(a,b)", null, T("@Foo(a,b)"));

    [Test]
    public async Task At_after_at_is_never_a_transition() =>
        await Check("title", "a@@Foo(a,b) b@@(x+1)", '"', T("a@@Foo(a,b) b@@(x+1)"));

    [Test]
    public async Task Escape_pair_then_transition() =>
        await Check("title", "@@@Bar(a,b)", '"', T("@@"), I("Bar(a,b)"));

    [Test]
    public async Task Letter_then_escape_pair_then_transition() =>
        await Check("title", "a@@@Foo(a,b)", '"', T("a@@"), I("Foo(a,b)"));

    [Test]
    public async Task Lone_at_is_text() => await Check("title", "a @ b", '"', T("a @ b"));

    [Test]
    public async Task Escaped_at_and_email_are_text() =>
        await Check("title", "a@@b me@x.com @(x)", '"', T("a@@b me@x.com "), E("x"));

    [Test]
    public async Task Component_parameter_without_at_is_text() =>
        await Check("Title", "a+b", '"', T("a+b"));

    [Test]
    public async Task Event_handler_value_is_directive_code() =>
        await Check("@onclick", "() => Count++", '"', C("() => Count++"));

    [Test]
    public async Task Directive_value_written_as_explicit_expression() =>
        await Check("@onclick", "@(() => Go())", '"', E("() => Go()"));

    [Test]
    public async Task Directive_value_written_as_implicit_expression_is_text() =>
        await Check("@onclick", "@Save", '"', T("@Save"));

    [Test]
    public async Task Unquoted_directive_value_is_text() =>
        await Check("@onclick", "Save", null, T("Save"));

    [Test]
    public async Task Blank_directive_value_is_text() =>
        await Check("@onclick", "  ", '"', T("  "));

    [Test]
    [Arguments("@onclick")]
    [Arguments("@onkeydown")]
    [Arguments("@bind")]
    [Arguments("@bind-Value")]
    [Arguments("@bind-Value:after")]
    [Arguments("@bind:get")]
    [Arguments("@bind:set")]
    [Arguments("@key")]
    [Arguments("@ref")]
    [Arguments("@attributes")]
    [Arguments("@rendermode")]
    public async Task CSharp_directive_attributes(string name) =>
        await Assert.That(AttributeValueSplitter.IsCSharpDirectiveAttribute(name)).IsTrue();

    [Test]
    [Arguments("@bind:format")]
    [Arguments("@bind-Value:event")]
    [Arguments("@bind:culture")]
    [Arguments("@onclick:preventDefault")]
    [Arguments("@onclick:stopPropagation")]
    [Arguments("@formname")]
    [Arguments("@on")]
    [Arguments("onclick")]
    [Arguments("@(attrs)")]
    [Arguments("class")]
    public async Task Other_attributes_are_not_csharp_directives(string name) =>
        await Assert.That(AttributeValueSplitter.IsCSharpDirectiveAttribute(name)).IsFalse();

    [Test]
    public async Task Parser_exposes_parts_and_explicit_expression_code()
    {
        var document = RazorParser.Parse("<p title=\"x @(a)\">@(b+c)</p>");
        var p = (ElementNode)document.Children[0];
        await Assert
            .That(p.Attributes[0].Parts)
            .IsEquivalentTo(new AttributeValuePart[] { T("x "), E("a") });
        await Assert.That(((ExplicitExpressionNode)p.Children[0]).Code).IsEqualTo("b+c");
    }

    [Test]
    public async Task Valueless_attribute_has_no_parts()
    {
        var document = RazorParser.Parse("<input disabled />");
        await Assert.That(((ElementNode)document.Children[0]).Attributes[0].Parts).IsEmpty();
    }

    [Test]
    public async Task Parser_exposes_implicit_expression_code()
    {
        var document = RazorParser.Parse("<p>@Foo(a,b)</p>");
        var p = (ElementNode)document.Children[0];
        await Assert.That(((ImplicitExpressionNode)p.Children[0]).Code).IsEqualTo("Foo(a,b)");
    }

    [Test]
    public async Task Explicit_expression_directly_after_a_letter_is_code() =>
        await Check(
            "class",
            "collapse@(a ? \" show\" : \"\")",
            '"',
            T("collapse"),
            E("a ? \" show\" : \"\"")
        );

    [Test]
    [Arguments("@onclick", "button", true)]
    [Arguments("@onclick:preventDefault", "button", true)]
    [Arguments("@bind", "input", true)]
    [Arguments("@bind-value", "input", true)]
    [Arguments("@bind:after", "input", true)]
    [Arguments("@bind-Value", "InputText", false)]
    [Arguments("@bind", "InputText", false)]
    [Arguments("@key", "div", false)]
    public async Task Web_dependent_attributes_are_detected(
        string name,
        string element,
        bool expected
    ) =>
        await Assert
            .That(AttributeValueSplitter.DependsOnComponentsWeb(name, element))
            .IsEqualTo(expected);
}
