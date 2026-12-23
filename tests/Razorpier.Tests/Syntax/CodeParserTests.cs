using Razorpier.Core.Syntax;

namespace Razorpier.Tests.Syntax;

public class CodeParserTests
{
    [Test]
    public async Task Parses_if_else_chain()
    {
        var flow = (ControlFlowNode)
            RazorParser
                .Parse("@if (a) { <p>A</p> } else if (b) { <p>B</p> } else { <p>C</p> }")
                .Children.Single();
        await Assert.That(flow.HasAt).IsTrue();
        await Assert
            .That(flow.Clauses.Select(c => c.Keyword))
            .IsEquivalentTo(["if", "else if", "else"]);
        await Assert.That(flow.Clauses.Select(c => c.Header)).IsEquivalentTo(["(a)", "(b)", ""]);
        foreach (var clause in flow.Clauses)
        {
            await Assert.That(clause.Body.Single()).IsTypeOf<ElementNode>();
        }
    }

    [Test]
    public async Task Parses_foreach_with_statement_and_markup()
    {
        var flow = (ControlFlowNode)
            RazorParser
                .Parse("@foreach (var i in items)\n{\n    var x = i * 2;\n    <li>@x</li>\n}")
                .Children.Single();
        var body = flow.Clauses.Single().Body;
        await Assert.That(((CSharpStatementNode)body[0]).Text).IsEqualTo("var x = i * 2;");
        await Assert.That(((ElementNode)body[1]).Name).IsEqualTo("li");
    }

    [Test]
    public async Task Markup_with_apostrophe_in_body_is_fine()
    {
        var flow = (ControlFlowNode)RazorParser.Parse("@if (a) { <p>Don't</p> }").Children.Single();
        var p = (ElementNode)flow.Clauses.Single().Body.Single();
        await Assert.That(((TextNode)p.Children.Single()).Text).IsEqualTo("Don't");
    }

    [Test]
    public async Task Parses_nested_flow_without_at_in_code_block()
    {
        var block = (CodeBlockNode)RazorParser.Parse("@{ if (a) { <b>x</b> } }").Children.Single();
        var flow = (ControlFlowNode)block.Items.Single();
        await Assert.That(flow.HasAt).IsFalse();
    }

    [Test]
    public async Task Parses_try_catch_finally()
    {
        var flow = (ControlFlowNode)
            RazorParser
                .Parse(
                    "@try { <p>a</p> } catch (Exception e) when (e is IOException) { <p>b</p> } finally { }"
                )
                .Children.Single();
        await Assert
            .That(flow.Clauses.Select(c => c.Keyword))
            .IsEquivalentTo(["try", "catch", "finally"]);
        await Assert
            .That(flow.Clauses[1].Header)
            .IsEqualTo("(Exception e) when (e is IOException)");
        await Assert.That(flow.Clauses[2].Body.Count).IsEqualTo(0);
    }

    private static ControlFlowClause SwitchClause(string source) =>
        ((ControlFlowNode)RazorParser.Parse(source).Children.Single()).Clauses.Single();

    [Test]
    public async Task Switch_body_has_labels_statements_and_markup()
    {
        var clause = SwitchClause("@switch (x) { case 1: <p>Don't</p> break; default: break; }");
        await Assert.That(clause.Keyword).IsEqualTo("switch");
        await Assert.That(clause.Header).IsEqualTo("(x)");
        await Assert
            .That(string.Join(",", clause.Body.Select(node => node.GetType().Name)))
            .IsEqualTo(
                "SwitchLabelNode,ElementNode,CSharpStatementNode,SwitchLabelNode,CSharpStatementNode"
            );
        await Assert.That(((SwitchLabelNode)clause.Body[0]).Text).IsEqualTo("case 1:");
        await Assert.That(((SwitchLabelNode)clause.Body[3]).Text).IsEqualTo("default:");
    }

    [Test]
    [Arguments("case 1:")]
    [Arguments("case(1):")]
    [Arguments("case int n when n > (a ? 1 : 2):")]
    [Arguments("case X when a ? b : c:")]
    [Arguments("case { Name: \"x\" }:")]
    [Arguments("case \"a:b\":")]
    [Arguments("case ':':")]
    [Arguments("case Foo.Bar:")]
    [Arguments("case global::Foo.Bar:")]
    [Arguments("case > 5 and < 10:")]
    [Arguments("case List<int?> l:")]
    [Arguments("case Dictionary<string, object?> d:")]
    [Arguments("case int n when F<int?>(n):")]
    [Arguments("case 1 /* ? */ :")]
    [Arguments("case 1 /* : */ :")]
    [Arguments("default:")]
    public async Task Switch_label_text(string label)
    {
        var clause = SwitchClause("@switch (x) { " + label + " break; }");
        await Assert.That(((SwitchLabelNode)clause.Body[0]).Text).IsEqualTo(label);
    }

    [Test]
    public async Task Stacked_switch_labels_are_separate_nodes()
    {
        var clause = SwitchClause("@switch (x) { case 1: case 2: break; }");
        await Assert.That(((SwitchLabelNode)clause.Body[0]).Text).IsEqualTo("case 1:");
        await Assert.That(((SwitchLabelNode)clause.Body[1]).Text).IsEqualTo("case 2:");
    }

    [Test]
    public async Task Unterminated_switch_label_is_a_parse_error() =>
        await Assert
            .That(() => RazorParser.Parse("@switch (x) { case 1 break; }"))
            .Throws<RazorParseException>();

    [Test]
    public async Task Switch_in_code_block_is_control_flow()
    {
        var block = (CodeBlockNode)
            RazorParser.Parse("@{ switch (x) { case 1: @:Don't\n break; } }").Children.Single();
        var flow = (ControlFlowNode)block.Items.Single();
        await Assert.That(flow.HasAt).IsFalse();
        await Assert.That(flow.Clauses.Single().Body[1]).IsTypeOf<MarkupLineNode>();
    }

    [Test]
    public async Task Bare_block_in_code_is_parsed_as_code_content()
    {
        var block = (CodeBlockNode)RazorParser.Parse("@{ { <b>it's</b> } }").Children.Single();
        var inner = (BlockNode)block.Items.Single();
        await Assert.That(((ElementNode)inner.Items.Single()).Name).IsEqualTo("b");
    }

    [Test]
    public async Task Parses_do_while_with_markup_body()
    {
        const string source = "@do { <p>Don't</p> i++; } while (i < 3);";
        var flow = (ControlFlowNode)RazorParser.Parse(source).Children.Single();
        await Assert.That(flow.HasAt).IsTrue();
        await Assert.That(flow.End).IsEqualTo(source.Length);
        var clause = flow.Clauses.Single();
        await Assert.That(clause.Keyword).IsEqualTo("do");
        await Assert.That(clause.Header).IsEqualTo("");
        await Assert.That(((ElementNode)clause.Body[0]).Name).IsEqualTo("p");
        await Assert.That(((CSharpStatementNode)clause.Body[1]).Text).IsEqualTo("i++;");
        await Assert.That(flow.WhileTail).IsEqualTo(new DoWhileTail("(i < 3)", HasSemicolon: true));
    }

    [Test]
    public async Task Parses_do_while_in_code_block_without_semicolon()
    {
        var block = (CodeBlockNode)
            RazorParser.Parse("@{ do { i++; } while (i < 3) var y = 1; }").Children.Single();
        var flow = (ControlFlowNode)block.Items[0];
        await Assert.That(flow.HasAt).IsFalse();
        await Assert
            .That(flow.WhileTail)
            .IsEqualTo(new DoWhileTail("(i < 3)", HasSemicolon: false));
        await Assert.That(((CSharpStatementNode)block.Items[1]).Text).IsEqualTo("var y = 1;");
    }

    [Test]
    [Arguments("@do { i++; } while (i < 3) ;")]
    [Arguments("@do { i++; } while (i < 3)\n;")]
    public async Task Do_while_semicolon_must_follow_condition_immediately(string source)
    {
        var parsed = RazorParser.Parse(source);
        var flow = (ControlFlowNode)parsed.Children[0];
        await Assert
            .That(flow.WhileTail)
            .IsEqualTo(new DoWhileTail("(i < 3)", HasSemicolon: false));
        await Assert.That(flow.End).IsLessThan(source.Length);
    }

    [Test]
    public async Task Other_control_flow_has_no_while_tail()
    {
        var flow = (ControlFlowNode)RazorParser.Parse("@while (a) { <p>x</p> }").Children.Single();
        await Assert.That(flow.WhileTail).IsNull();
    }

    [Test]
    public async Task Parses_markup_line()
    {
        var block = (CodeBlockNode)RazorParser.Parse("@{ @:Hello @name\n }").Children.Single();
        await Assert.That(((MarkupLineNode)block.Items.Single()).Text).IsEqualTo("@:Hello @name");
    }

    [Test]
    public async Task Distinguishes_using_statement_from_using_directive()
    {
        var children = RazorParser
            .Parse("@using System\n@using (var s = Open()) { <p>x</p> }")
            .Children;
        await Assert.That(children[0]).IsTypeOf<DirectiveNode>();
        await Assert
            .That(((ControlFlowNode)children[2]).Clauses.Single().Keyword)
            .IsEqualTo("using");
    }

    [Test]
    public async Task Parses_comments_as_statements()
    {
        var block = (CodeBlockNode)
            RazorParser.Parse("@{ // note\n var a = 1; /* x */ }").Children.Single();
        await Assert
            .That(block.Items.Select(i => ((CSharpStatementNode)i).Text))
            .IsEquivalentTo(["// note", "var a = 1;", "/* x */"]);
    }

    [Test]
    public async Task Statement_without_semicolon_ends_at_closing_brace()
    {
        var block = (CodeBlockNode)RazorParser.Parse("@{ Foo()  }").Children.Single();
        await Assert.That(((CSharpStatementNode)block.Items.Single()).Text).IsEqualTo("Foo()");
    }

    [Test]
    public async Task Missing_closing_brace_throws() =>
        await Assert
            .That(() => RazorParser.Parse("@if (a) { <p>x</p>"))
            .Throws<RazorParseException>();

    [Test]
    public async Task Missing_opening_brace_throws() =>
        await Assert
            .That(() => RazorParser.Parse("@if (a) <p>x</p>"))
            .Throws<RazorParseException>();

    [Test]
    [Arguments("if (x) return;")]
    [Arguments("if (a) b(); else c();")]
    [Arguments("if (a) b(); else if (c) d(); else { e(); }")]
    [Arguments("if (a) if (b) c(); else d();")]
    [Arguments("foreach (var x in y) Do(x);")]
    [Arguments("for (var i = 0; i < 3; i++) Do(i);")]
    [Arguments("while (Next()) ;")]
    [Arguments("using (var s = Open()) s.Write(\"}\");")]
    [Arguments("lock (gate) count++;")]
    public async Task Braceless_control_flow_in_code_is_one_statement(string statement)
    {
        var block = (CodeBlockNode)RazorParser.Parse("@{ " + statement + " }").Children.Single();
        await Assert.That(((CSharpStatementNode)block.Items.Single()).Text).IsEqualTo(statement);
    }

    [Test]
    public async Task Braceless_statement_ends_after_its_embedded_statement()
    {
        var block = (CodeBlockNode)
            RazorParser.Parse("@{ if (a) b(); else { c(); } d(); }").Children.Single();
        var texts = block.Items.Cast<CSharpStatementNode>().Select(s => s.Text).ToList();
        await Assert.That(texts).IsEquivalentTo(["if (a) b(); else { c(); }", "d();"]);
    }

    [Test]
    public async Task Top_level_nodes_reassemble_to_source()
    {
        const string source =
            "<ul>\n@foreach (var i in items)\n{\n    <li>@i</li>\n}\n</ul>\n@{\n    var x = 1;\n}\n";
        await Assert
            .That(MarkupParserTests.Reassemble(RazorParser.Parse(source)))
            .IsEqualTo(source);
    }
}
