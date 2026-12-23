using Razorpier.Core;
using Razorpier.Core.Syntax;

namespace Razorpier.Tests.Syntax;

public class TransitionParserTests
{
    [Test]
    public async Task Parses_razor_comment()
    {
        var document = RazorParser.Parse("@* <p>@x</p> *@");
        await Assert
            .That(((RazorCommentNode)document.Children.Single()).Text)
            .IsEqualTo("@* <p>@x</p> *@");
    }

    [Test]
    public async Task Parses_explicit_expression()
    {
        var p = (ElementNode)RazorParser.Parse("<p>@(a + \")\")</p>").Children.Single();
        await Assert
            .That(((ExplicitExpressionNode)p.Children.Single()).Text)
            .IsEqualTo("@(a + \")\")");
    }

    [Test]
    public async Task Parses_implicit_expression_between_text()
    {
        var children = RazorParser.Parse("Hi @Name!").Children;
        await Assert.That(children.Count).IsEqualTo(3);
        await Assert.That(((TextNode)children[0]).Text).IsEqualTo("Hi ");
        await Assert.That(((ImplicitExpressionNode)children[1]).Text).IsEqualTo("@Name");
        await Assert.That(((TextNode)children[2]).Text).IsEqualTo("!");
    }

    [Test]
    public async Task Email_address_is_text()
    {
        var children = RazorParser.Parse("mail me@example.com").Children;
        await Assert.That(children.Single()).IsTypeOf<TextNode>();
    }

    [Test]
    public async Task At_before_underscore_after_a_letter_is_an_implicit_expression()
    {
        var p = (ElementNode)RazorParser.Parse("<p>g@_h</p>").Children.Single();
        await Assert
            .That(p.Children.OfType<ImplicitExpressionNode>().Single().Text)
            .IsEqualTo("@_h");
    }

    [Test]
    public async Task Razor_comment_after_a_letter_is_a_comment()
    {
        var p = (ElementNode)RazorParser.Parse("<p>i@*z*@</p>").Children.Single();
        await Assert.That(p.Children.OfType<RazorCommentNode>().Count()).IsEqualTo(1);
    }

    [Test]
    public async Task Code_block_after_a_letter_is_a_code_block()
    {
        var p = (ElementNode)RazorParser.Parse("<p>k@{ var s = 1; }</p>").Children.Single();
        await Assert.That(p.Children.OfType<CodeBlockNode>().Count()).IsEqualTo(1);
    }

    [Test]
    public async Task Email_between_letters_stays_text()
    {
        var p = (ElementNode)RazorParser.Parse("<p>a@b.com</p>").Children.Single();
        await Assert.That(p.Children.Single()).IsTypeOf<TextNode>();
    }

    [Test]
    public async Task Escaped_at_is_text()
    {
        var children = RazorParser.Parse("@@media x").Children;
        await Assert.That(((TextNode)children.Single()).Text).IsEqualTo("@@media x");
    }

    [Test]
    public async Task Parses_line_directives()
    {
        var children = RazorParser
            .Parse("@page \"/x\"\n  @using System.Text\n@inject ILogger<X> Log\n")
            .Children;
        var directives = children.OfType<DirectiveNode>().ToList();
        await Assert
            .That(directives.Select(d => d.Name))
            .IsEquivalentTo(["page", "using", "inject"]);
        await Assert.That(directives[2].Text).IsEqualTo("@inject ILogger<X> Log");
    }

    [Test]
    public async Task Directive_name_not_at_line_start_is_an_expression()
    {
        var p = (ElementNode)RazorParser.Parse("<p>@page</p>").Children.Single();
        await Assert.That(p.Children.Single()).IsTypeOf<ImplicitExpressionNode>();
    }

    [Test]
    public async Task Directive_name_followed_by_member_access_is_an_expression()
    {
        var children = RazorParser.Parse("@model.Name <b>x</b>\n").Children;
        await Assert.That(children[0]).IsTypeOf<ImplicitExpressionNode>();
        await Assert.That(((ImplicitExpressionNode)children[0]).Text).IsEqualTo("@model.Name");
        await Assert.That(children.OfType<ElementNode>().Select(e => e.Name)).Contains("b");
    }

    [Test]
    public async Task Directive_name_inside_element_is_an_expression()
    {
        var div = (ElementNode)RazorParser.Parse("<div>\n@layout\n</div>").Children.Single();
        await Assert
            .That(div.Children.OfType<ImplicitExpressionNode>().Select(n => n.Text))
            .Contains("@layout");
        await Assert.That(div.Children.OfType<DirectiveNode>()).IsEmpty();
    }

    [Test]
    [Arguments("<p><i>a</i>@using X.Y\nt</p>", RazorFileKind.View)]
    [Arguments("<p><i>a</i>@inject X y\nt</p>", RazorFileKind.View)]
    [Arguments("<i>a</i>@model X\nt", RazorFileKind.View)]
    [Arguments("<p><i>a</i>@layout X\nt</p>", RazorFileKind.Component)]
    public async Task Directive_with_arguments_in_the_middle_of_a_line_is_rejected(
        string source,
        RazorFileKind kind
    ) => await Assert.That(() => RazorParser.Parse(source, kind)).Throws<RazorParseException>();

    [Test]
    [Arguments("<p>@layout X</p>", RazorFileKind.View)]
    [Arguments("<p>@model X</p>", RazorFileKind.Component)]
    [Arguments("<p>@using (x) { }</p>", RazorFileKind.View)]
    [Arguments("\uFEFF@using X\n\n<p>a</p>", RazorFileKind.Component)]
    public async Task Directive_name_that_is_not_a_directive_of_the_file_kind_stays_an_expression(
        string source,
        RazorFileKind kind
    ) => await Assert.That(() => RazorParser.Parse(source, kind)).ThrowsNothing();

    [Test]
    public async Task Directive_without_arguments_at_end_of_input()
    {
        var directive = (DirectiveNode)RazorParser.Parse("@page").Children.Single();
        await Assert.That(directive.Name).IsEqualTo("page");
    }

    [Test]
    public async Task Parses_code_directive()
    {
        var code = (CodeDirectiveNode)
            RazorParser.Parse("@code {\n int x = \"}\".Length;\n}").Children.Single();
        await Assert.That(code.Keyword).IsEqualTo("code");
        await Assert.That(code.Code).IsEqualTo("\n int x = \"}\".Length;\n");
    }

    [Test]
    public async Task Parses_functions_directive_with_brace_on_next_line()
    {
        var functions = (CodeDirectiveNode)RazorParser.Parse("@functions\n{\n}").Children.Single();
        await Assert.That(functions.Keyword).IsEqualTo("functions");
        await Assert.That(functions.Code).IsEqualTo("\n");
    }

    [Test]
    public async Task Parses_section()
    {
        var section = (SectionNode)
            RazorParser
                .Parse("@section Scripts {\n<script>if (a) { }</script>\n}")
                .Children.Single();
        await Assert.That(section.Name).IsEqualTo("Scripts");
        await Assert.That(section.Children.OfType<ElementNode>().Single().Name).IsEqualTo("script");
    }

    [Test]
    public async Task Unterminated_razor_comment_throws()
    {
        var exception = await Assert
            .That(() => RazorParser.Parse("<p>@* x"))
            .Throws<RazorParseException>();
        await Assert.That(exception!.Column).IsEqualTo(4);
    }

    [Test]
    public async Task Unbalanced_explicit_expression_throws() =>
        await Assert.That(() => RazorParser.Parse("@(a")).Throws<RazorParseException>();

    [Test]
    public async Task Top_level_nodes_reassemble_to_source()
    {
        const string source =
            "@page \"/\"\n@using X\n\n<h1>@Title</h1>\n@* c *@\n<p>@(1 + 2) a@b.c @@x</p>\n@code {\n  int a;\n}\n";
        await Assert
            .That(MarkupParserTests.Reassemble(RazorParser.Parse(source)))
            .IsEqualTo(source);
    }
}
