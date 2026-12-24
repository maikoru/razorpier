using System.Reflection;
using Razorpier.Core.Syntax;

namespace Razorpier.Tests.Syntax;

public class MarkupParserTests
{
    internal static string Reassemble(RazorDocument document) =>
        string.Concat(document.Children.Select(n => document.Source[n.Start..n.End]));

    [Test]
    [Arguments("<div \"a   b\" x>t</div>")]
    [Arguments("<p class=\"x\"\"y\">t</p>")]
    [Arguments("<div title=\"a@@Foo(\" @Bar(x,y) \")\"></div>")]
    [Arguments("<td @Foo(a, b) = \"x\">t</td>")]
    [Arguments("<input @if (x) { <text>checked</text> } />")]
    [Arguments("<pre \"q\">a   b</pre>")]
    public async Task Unparseable_start_tag_is_a_parse_error(string source)
    {
        var exception = await Assert
            .That(() => RazorParser.Parse(source))
            .Throws<RazorParseException>();
        await Assert.That(exception!.Message).Contains("Could not parse start tag.");
    }

    [Test]
    public async Task Parses_element_with_all_attribute_forms()
    {
        var document = RazorParser.Parse(
            "<div class=\"a\" id='b' disabled data-x=y @onclick=@(() => Go(\"x\"))>hi</div>"
        );
        var div = (ElementNode)document.Children.Single();
        await Assert.That(div.Name).IsEqualTo("div");
        await Assert.That(div.HasEndTag).IsTrue();
        await Assert.That(div.Attributes.Count).IsEqualTo(5);
        await Assert.That(div.Attributes[0].Value).IsEqualTo("a");
        await Assert.That(div.Attributes[0].Quote).IsEqualTo('"');
        await Assert.That(div.Attributes[1].Quote).IsEqualTo('\'');
        await Assert.That(div.Attributes[2].Name).IsEqualTo("disabled");
        await Assert.That(div.Attributes[2].Value).IsNull();
        await Assert.That(div.Attributes[3].Value).IsEqualTo("y");
        await Assert.That(div.Attributes[3].Quote).IsNull();
        await Assert.That(div.Attributes[4].Name).IsEqualTo("@onclick");
        await Assert.That(div.Attributes[4].Value).IsEqualTo("@(() => Go(\"x\"))");
        await Assert.That(((TextNode)div.Children.Single()).Text).IsEqualTo("hi");
    }

    [Test]
    public async Task Quoted_value_may_contain_razor_with_same_quote()
    {
        var document = RazorParser.Parse(
            "<p title=\"@Loc[\"Key\"]\" class=\"@(a ? \"x\" : \"y\")\"></p>"
        );
        var p = (ElementNode)document.Children.Single();
        await Assert.That(p.Attributes[0].Value).IsEqualTo("@Loc[\"Key\"]");
        await Assert.That(p.Attributes[1].Value).IsEqualTo("@(a ? \"x\" : \"y\")");
    }

    [Test]
    public async Task Parses_void_and_self_closing_elements()
    {
        var document = RazorParser.Parse("<br><img src=\"a\"/><Counter />");
        await Assert.That(document.Children.Count).IsEqualTo(3);
        var br = (ElementNode)document.Children[0];
        await Assert.That(br.IsSelfClosing).IsFalse();
        await Assert.That(br.Children.Count).IsEqualTo(0);
        await Assert.That(((ElementNode)document.Children[1]).IsSelfClosing).IsTrue();
        await Assert.That(((ElementNode)document.Children[2]).Name).IsEqualTo("Counter");
    }

    [Test]
    public async Task Captures_raw_text_elements()
    {
        var document = RazorParser.Parse("<script>if (a < b) { x(\"</div>\"); }</SCRIPT>");
        var script = (ElementNode)document.Children.Single();
        await Assert.That(script.RawContent).IsEqualTo("if (a < b) { x(\"</div>\"); }");
        await Assert.That(script.HasEndTag).IsTrue();
    }

    [Test]
    public async Task Raw_text_element_closes_on_its_own_end_tag()
    {
        var document = RazorParser.Parse("<style>a > b { }</style>");
        var style = (ElementNode)document.Children.Single();
        await Assert.That(style.RawContent).IsEqualTo("a > b { }");
        await Assert.That(style.HasEndTag).IsTrue();
    }

    [Test]
    public async Task Parses_comments_and_doctype()
    {
        var document = RazorParser.Parse("<!DOCTYPE html><!-- <p> -->");
        await Assert.That(document.Children[0]).IsTypeOf<DoctypeNode>();
        await Assert.That(((HtmlCommentNode)document.Children[1]).Text).IsEqualTo("<!-- <p> -->");
    }

    [Test]
    public async Task Unclosed_element_ends_at_ancestor_end_tag()
    {
        var document = RazorParser.Parse("<div><p>one</div>");
        var div = (ElementNode)document.Children.Single();
        var p = (ElementNode)div.Children.Single();
        await Assert.That(p.HasEndTag).IsFalse();
        await Assert.That(div.HasEndTag).IsTrue();
    }

    [Test]
    public async Task Unmatched_end_tag_is_stray()
    {
        var document = RazorParser.Parse("a</span>b");
        await Assert.That(document.Children[1]).IsTypeOf<StrayEndTagNode>();
    }

    [Test]
    public async Task Less_than_that_is_not_a_tag_is_text()
    {
        var document = RazorParser.Parse("a < b and c<d");
        await Assert.That(((TextNode)document.Children.Single()).Text).IsEqualTo("a < b and c<d");
    }

    [Test]
    public async Task Component_end_tags_are_case_sensitive()
    {
        var document = RazorParser.Parse("<Foo></foo></Foo>");
        var foo = (ElementNode)document.Children.Single();
        await Assert.That(foo.Children.Single()).IsTypeOf<StrayEndTagNode>();
        await Assert.That(foo.HasEndTag).IsTrue();
    }

    [Test]
    public async Task Unterminated_comment_throws_with_position()
    {
        var exception = await Assert
            .That(() => RazorParser.Parse("<p>\n  <!-- x"))
            .Throws<RazorParseException>();
        await Assert.That(exception!.Line).IsEqualTo(2);
        await Assert.That(exception.Column).IsEqualTo(3);
    }

    [Test]
    public async Task Top_level_nodes_reassemble_to_source()
    {
        const string source =
            "<!DOCTYPE html>\n<div class=\"x\">\n  <p>Hi <b>there</b></p>\n  <br>\n</div>\n<script>let a = 1;</script>\n";
        await Assert.That(Reassemble(RazorParser.Parse(source))).IsEqualTo(source);
    }

    [Test]
    public async Task Malformed_end_tag_is_preserved_as_stray_child()
    {
        var document = RazorParser.Parse("<div>a</div foo>");
        var div = (ElementNode)document.Children.Single();
        await Assert.That(div.Name).IsEqualTo("div");
        await Assert.That(div.HasEndTag).IsFalse();
        await Assert.That(div.Children.Count).IsEqualTo(2);
        await Assert.That(((TextNode)div.Children[0]).Text).IsEqualTo("a");
        await Assert.That(((StrayEndTagNode)div.Children[1]).Text).IsEqualTo("</div foo>");
    }

    [Test]
    public async Task Raw_content_only_ends_at_clean_end_tag()
    {
        var document = RazorParser.Parse("<script>x</script y>z</script>");
        var script = (ElementNode)document.Children.Single();
        await Assert.That(script.RawContent).IsEqualTo("x</script y>z");
        await Assert.That(script.HasEndTag).IsTrue();
    }

    [Test]
    public async Task Malformed_end_tag_reassembles_to_source()
    {
        const string source = "<div>a</div foo>";
        await Assert.That(Reassemble(RazorParser.Parse(source))).IsEqualTo(source);
    }

    [Test]
    public async Task Unquoted_value_glued_to_balanced_expression_is_a_parse_error()
    {
        await Assert
            .That(() => RazorParser.Parse("<p x=@(a)b>t</p>"))
            .Throws<RazorParseException>();
    }

    [Test]
    public async Task Attribute_name_glued_to_balanced_expression_is_a_parse_error()
    {
        await Assert.That(() => RazorParser.Parse("<p @(a)b>t</p>")).Throws<RazorParseException>();
    }

    [Test]
    public async Task Balanced_expression_value_followed_by_space_still_parses()
    {
        var document = RazorParser.Parse("<p x=@(a) y>");
        var p = (ElementNode)document.Children.Single();
        await Assert.That(p.Attributes.Count).IsEqualTo(2);
        await Assert.That(p.Attributes[0].Name).IsEqualTo("x");
        await Assert.That(p.Attributes[0].Value).IsEqualTo("@(a)");
        await Assert.That(p.Attributes[1].Name).IsEqualTo("y");
    }

    private static List<ElementNode> Elements(IEnumerable<RazorNode> nodes) =>
        nodes.OfType<ElementNode>().ToList();

    [Test]
    public async Task List_item_is_closed_by_next_list_item()
    {
        const string source = "<ul>\n<li>a\n<li>b\n</ul>";
        var document = RazorParser.Parse(source);
        var ul = (ElementNode)document.Children.Single();
        var items = Elements(ul.Children);
        await Assert.That(items.Count).IsEqualTo(2);
        await Assert.That(items.All(li => !li.HasEndTag)).IsTrue();
        await Assert.That(((TextNode)items[0].Children.Single()).Text).IsEqualTo("a");
        await Assert.That(ul.HasEndTag).IsTrue();
        await Assert.That(Reassemble(document)).IsEqualTo(source);
    }

    [Test]
    public async Task Paragraph_is_closed_by_block_start_tag()
    {
        var document = RazorParser.Parse("<p>a<div>b</div>");
        var elements = Elements(document.Children);
        await Assert.That(elements.Select(e => e.Name)).IsEquivalentTo(["p", "div"]);
        await Assert.That(elements[0].HasEndTag).IsFalse();
    }

    [Test]
    public async Task Paragraph_is_not_closed_by_inline_start_tag()
    {
        var p = (ElementNode)RazorParser.Parse("<p>a<span>b</span></p>").Children.Single();
        await Assert.That(p.HasEndTag).IsTrue();
        await Assert.That(Elements(p.Children).Single().Name).IsEqualTo("span");
    }

    [Test]
    public async Task Options_and_table_cells_are_closed_implicitly()
    {
        var select = (ElementNode)
            RazorParser.Parse("<select><option>1<optgroup><option>2</select>").Children.Single();
        await Assert
            .That(Elements(select.Children).Select(e => e.Name))
            .IsEquivalentTo(["option", "optgroup"]);

        var table = (ElementNode)
            RazorParser.Parse("<table><tr><td>1<th>2<tr><td>3</table>").Children.Single();
        var rows = Elements(table.Children);
        await Assert.That(rows.Count).IsEqualTo(2);
        await Assert
            .That(Elements(rows[0].Children).Select(e => e.Name))
            .IsEquivalentTo(["td", "th"]);

        var dl = (ElementNode)RazorParser.Parse("<dl><dt>a<dd>b<dt>c</dl>").Children.Single();
        await Assert.That(Elements(dl.Children).Count).IsEqualTo(3);
    }

    [Test]
    public async Task Components_are_never_closed_implicitly()
    {
        var outer = (ElementNode)RazorParser.Parse("<Li>a<Li>b</Li></Li>").Children.Single();
        await Assert.That(Elements(outer.Children).Single().Name).IsEqualTo("Li");
        await Assert.That(outer.HasEndTag).IsTrue();
    }

    [Test]
    public async Task Trailing_whitespace_of_unclosed_element_belongs_to_parent()
    {
        var ul = (ElementNode)RazorParser.Parse("<ul><li>a \n</ul>").Children.Single();
        var li = (ElementNode)ul.Children[0];
        await Assert.That(((TextNode)li.Children.Single()).Text).IsEqualTo("a");
        await Assert.That(((TextNode)ul.Children[1]).Text).IsEqualTo(" \n");
    }

    [Test]
    public async Task Many_unclosed_list_items_stay_flat()
    {
        var source = "<ul>" + string.Concat(Enumerable.Repeat("<li>x", 2000)) + "</ul>";
        var ul = (ElementNode)RazorParser.Parse(source).Children.Single();
        await Assert.That(Elements(ul.Children).Count).IsEqualTo(2000);
    }

    [Test]
    public async Task Deep_nesting_is_rejected()
    {
        var source = string.Concat(Enumerable.Repeat("<span>", 5000));
        await Assert
            .That(() => RazorParser.Parse(source))
            .Throws<RazorParseException>()
            .WithMessageContaining("Nesting too deep", StringComparison.Ordinal);
    }

    [Test]
    public async Task Deep_code_nesting_is_rejected()
    {
        var source = string.Concat(Enumerable.Repeat("@if (a) {", 5000)) + new string('}', 5000);
        await Assert
            .That(() => RazorParser.Parse(source))
            .Throws<RazorParseException>()
            .WithMessageContaining("Nesting too deep", StringComparison.Ordinal);
    }

    [Test]
    public async Task Explicit_expression_after_a_letter_in_text_is_code_but_email_is_text()
    {
        var document = RazorParser.Parse("<p>mail@(b) and a@c.com</p>");
        var p = (ElementNode)document.Children.Single();
        await Assert.That(p.Children.Count).IsEqualTo(3);
        await Assert.That(((TextNode)p.Children[0]).Text).IsEqualTo("mail");
        await Assert.That(p.Children[1]).IsTypeOf<ExplicitExpressionNode>();
        await Assert.That(((TextNode)p.Children[2]).Text).IsEqualTo(" and a@c.com");
    }

    [Test]
    public async Task Unquoted_implicit_expression_with_brackets_is_one_attribute_value()
    {
        var document = RazorParser.Parse("<a data-title=@T[\"Discard Draft\"] class=\"x\">t</a>");
        var a = (ElementNode)document.Children.Single();
        await Assert.That(a.Attributes.Count).IsEqualTo(2);
        await Assert.That(a.Attributes[0].Value).IsEqualTo("@T[\"Discard Draft\"]");
        await Assert.That(a.Attributes[1].Name).IsEqualTo("class");
    }

    [Test]
    [Arguments("<td @Html.Attr(a, b)>x</td>", "@Html.Attr(a, b)")]
    [Arguments(
        "<td @Html.Attr(m => m.Name, \"x   y\")>cell</td>",
        "@Html.Attr(m => m.Name, \"x   y\")"
    )]
    [Arguments("<p @x.y>t</p>", "@x.y")]
    [Arguments("<p @await Foo(a, b)>t</p>", "@await Foo(a, b)")]
    [Arguments("<p @Model.Items[i, j]?.Attr(k, l) />", "@Model.Items[i, j]?.Attr(k, l)")]
    public async Task Implicit_expression_at_attribute_position_is_one_attribute(
        string source,
        string name
    )
    {
        var element = (ElementNode)RazorParser.Parse(source).Children.Single();
        var attribute = element.Attributes.Single();
        await Assert.That(attribute.Name).IsEqualTo(name);
        await Assert.That(attribute.Value).IsNull();
    }

    [Test]
    public async Task Implicit_expression_at_attribute_position_is_followed_by_other_attributes()
    {
        var option = (ElementNode)
            RazorParser
                .Parse("<option @Model.Sel(x, \"y z\") value=\"1\">o</option>")
                .Children.Single();
        await Assert.That(option.Attributes.Count).IsEqualTo(2);
        await Assert.That(option.Attributes[0].Name).IsEqualTo("@Model.Sel(x, \"y z\")");
        await Assert.That(option.Attributes[0].Value).IsNull();
        await Assert.That(option.Attributes[1].Name).IsEqualTo("value");
        await Assert.That(option.Attributes[1].Value).IsEqualTo("1");
    }

    [Test]
    [Arguments("@if (x) { <b><!-- }")]
    [Arguments("@if (x) { <b><i>@{ }<!-- }")]
    public async Task Failed_attribute_position_control_flow_restores_the_parser_state(
        string source
    )
    {
        // Not observable through Parse: a start tag whose control flow fails to parse is rejected as a whole.
        const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
        var parser = Activator.CreateInstance(
            typeof(RazorParser),
            Private,
            null,
            [source, Razorpier.Core.RazorFileKind.View, int.MaxValue],
            null
        )!;
        var attribute = typeof(RazorParser)
            .GetMethod("TryParseAttributePositionControlFlow", Private)!
            .Invoke(parser, null);
        await Assert.That(attribute).IsNull();
        await Assert
            .That((int)typeof(RazorParser).GetField("_pos", Private)!.GetValue(parser)!)
            .IsEqualTo(0);
        await Assert
            .That((int)typeof(RazorParser).GetField("_nesting", Private)!.GetValue(parser)!)
            .IsEqualTo(0);
        await Assert
            .That(
                (
                    (List<string>)
                        typeof(RazorParser).GetField("_openElements", Private)!.GetValue(parser)!
                ).Count
            )
            .IsEqualTo(0);
    }
}
