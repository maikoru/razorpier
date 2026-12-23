using Razorpier.Verification;

namespace Razorpier.Oracle.Tests;

public class EmittedCodeTests
{
    private static string? Compare(string original, string formatted, bool isComponent) =>
        EmittedCode.Compare(
            EmittedCode.Canonicalize(RazorCompiler.Generate(original, isComponent)),
            EmittedCode.Canonicalize(RazorCompiler.Generate(formatted, isComponent))
        );

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Markup_whitespace_is_free(bool isComponent) =>
        await Assert
            .That(
                Compare(
                    "<div>\n  <p>a   b</p>\n</div>\n",
                    "<div>\n    <p>a b</p>\n</div>\n",
                    isComponent
                )
            )
            .IsNull();

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Whitespace_inside_pre_is_exact(bool isComponent) =>
        await Assert
            .That(Compare("<pre>a   b</pre>\n", "<pre>a b</pre>\n", isComponent))
            .IsNotNull();

    // listing and xmp render whitespace as-is like pre; plaintext turns the rest of the document into such text.
    [Test]
    [Arguments(true, "listing")]
    [Arguments(false, "listing")]
    [Arguments(true, "xmp")]
    [Arguments(false, "xmp")]
    [Arguments(false, "plaintext")]
    public async Task Whitespace_inside_preformatted_elements_is_exact(
        bool isComponent,
        string name
    ) =>
        await Assert
            .That(Compare($"<{name}>a   b</{name}>\n", $"<{name}>a b</{name}>\n", isComponent))
            .IsNotNull();

    // HTML never ends a plaintext element: its end tag and everything after it are its text.
    [Test]
    public async Task Text_after_a_plaintext_end_tag_is_exact() =>
        await Assert
            .That(
                Compare(
                    "<plaintext>x</plaintext>\n<p>a   b</p>\n",
                    "<plaintext>x</plaintext>\n<p>a b</p>\n",
                    isComponent: false
                )
            )
            .IsNotNull();

    // HTML ignores the self-closing slash on these elements: the rest of the document is their text.
    [Test]
    [Arguments("script")]
    [Arguments("style")]
    [Arguments("textarea")]
    [Arguments("pre")]
    public async Task Text_after_a_self_closing_raw_element_is_exact(string name) =>
        await Assert
            .That(
                Compare(
                    $"<{name} />\n<p>a   b</p>\n",
                    $"<{name} />\n<p>a b</p>\n",
                    isComponent: false
                )
            )
            .IsNotNull();

    [Test]
    public async Task Modifier_order_is_free() =>
        await Assert
            .That(
                Compare(
                    "@code {\n    class C { required public string N { get; set; } static public int A; }\n}\n",
                    "@code {\n    class C { public required string N { get; set; } public static int A; }\n}\n",
                    isComponent: true
                )
            )
            .IsNull();

    [Test]
    public async Task Modifier_change_is_detected() =>
        await Assert
            .That(
                Compare(
                    "@code {\n    class C { static public int A; }\n}\n",
                    "@code {\n    class C { readonly public int A; }\n}\n",
                    isComponent: true
                )
            )
            .IsNotNull();

    [Test]
    public async Task Changed_string_literal_in_implicit_expression_is_detected() =>
        await Assert
            .That(
                Compare(
                    "<p>@Html.Attr(m => m.Name, \"x   y\")</p>\n",
                    "<p>@Html.Attr(m => m.Name, \"x y\")</p>\n",
                    isComponent: false
                )
            )
            .IsNotNull();

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Spacing_inside_expression_is_free(bool isComponent) =>
        await Assert
            .That(Compare("<p>@Foo(a,b)</p>\n", "<p>@Foo(a, b)</p>\n", isComponent))
            .IsNull();

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Token_change_in_expression_is_detected(bool isComponent) =>
        await Assert
            .That(Compare("<p>@Foo(a,b)</p>\n", "<p>@Foo(a,c)</p>\n", isComponent))
            .IsNotNull();

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Line_number_only_differences_are_equivalent(bool isComponent) =>
        await Assert
            .That(
                Compare(
                    "<p>x</p>\n\n\n@{ var a = 1; }\n<p>@a</p>\n",
                    "<p>x</p>\n@{ var a = 1; }\n<p>@a</p>\n",
                    isComponent
                )
            )
            .IsNull();

    [Test]
    public async Task Legacy_attribute_source_offsets_are_free() =>
        await Assert
            .That(
                Compare(
                    "<p title=\"@(a+b)\">x</p>\n",
                    "<p title=\"@(a + b)\">x</p>\n",
                    isComponent: false
                )
            )
            .IsNull();

    [Test]
    public async Task Builder_sequence_number_shifts_are_equivalent() =>
        await Assert
            .That(
                Compare(
                    "<p>a</p>   <p>b</p>\n<span>@x</span>\n",
                    "<p>a</p>\n<p>b</p>\n<span>@x</span>\n",
                    isComponent: true
                )
            )
            .IsNull();

    // Components compile with the Blazor component tag helpers, as in a real project: directive attributes are C#.
    [Test]
    public async Task Component_element_compiles_through_component_builder_calls()
    {
        var generated = RazorCompiler.Generate(
            "<InputText @bind-Value=\"Name\" class=\"a\">\n  <b>x</b>\n</InputText>\n@code { string Name = \"\"; }\n",
            isComponent: true
        );
        await Assert
            .That(generated)
            .Contains("OpenComponent<global::Microsoft.AspNetCore.Components.Forms.InputText>");
        await Assert.That(generated).Contains("AddComponentParameter");
    }

    [Test]
    public async Task Spacing_inside_event_handler_lambda_is_free() =>
        await Assert
            .That(
                Compare(
                    "<button @onclick=\"()=>Count++\">x</button>\n@code { int Count; }\n",
                    "<button @onclick=\"() => Count++\">x</button>\n@code { int Count; }\n",
                    isComponent: true
                )
            )
            .IsNull();

    [Test]
    public async Task Token_change_in_event_handler_lambda_is_detected() =>
        await Assert
            .That(
                Compare(
                    "<button @onclick=\"()=>Count++\">x</button>\n@code { int Count; }\n",
                    "<button @onclick=\"()=>Count--\">x</button>\n@code { int Count; }\n",
                    isComponent: true
                )
            )
            .IsNotNull();

    [Test]
    public async Task Changed_bind_target_is_detected() =>
        await Assert
            .That(
                Compare(
                    "<InputText @bind-Value=\"Name\" />\n@code { string Name = \"\", Name2 = \"\"; }\n",
                    "<InputText @bind-Value=\"Name2\" />\n@code { string Name = \"\", Name2 = \"\"; }\n",
                    isComponent: true
                )
            )
            .IsNotNull();

    [Test]
    public async Task Spacing_inside_bind_expression_is_free() =>
        await Assert
            .That(
                Compare(
                    "@for (var i = 0; i < 1; i++) { <InputText @bind-Value=\"Items[i+1]\" /> }\n@code { string[] Items = []; }\n",
                    "@for (var i = 0; i < 1; i++) { <InputText @bind-Value=\"Items[i + 1]\" /> }\n@code { string[] Items = []; }\n",
                    isComponent: true
                )
            )
            .IsNull();

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Trailing_comma_in_initializer_is_equivalent(bool isComponent) =>
        await Assert
            .That(
                Compare(
                    "@{ var s = new[] { \"a\", \"b\" }; }\n<p>@s[0]</p>\n",
                    "@{\n    var s = new[] { \"a\", \"b\", };\n}\n<p>@s[0]</p>\n",
                    isComponent
                )
            )
            .IsNull();

    [Test]
    [Arguments(true, "<pre>\n    @x\n    line2\n</pre>\n", "<pre>\n@x\nline2\n</pre>\n")]
    [Arguments(false, "<pre>\n    @x\n    line2\n</pre>\n", "<pre>\n@x\nline2\n</pre>\n")]
    // The component compiler itself drops the whitespace around @x in a textarea, so only the .cshtml form can differ.
    [Arguments(false, "<textarea>  @x  </textarea>\n", "<textarea>@x</textarea>\n")]
    [Arguments(
        true,
        "<script>\nvar a = @x;\nreturn\n1;\n</script>\n",
        "<script>\nvar a = @x; return 1;\n</script>\n"
    )]
    [Arguments(
        false,
        "<script>\nvar a = @x;\nreturn\n1;\n</script>\n",
        "<script>\nvar a = @x; return 1;\n</script>\n"
    )]
    public async Task Whitespace_in_raw_element_with_expression_is_exact(
        bool isComponent,
        string original,
        string formatted
    ) => await Assert.That(Compare(original, formatted, isComponent)).IsNotNull();

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Whitespace_in_quoted_attribute_value_is_exact(bool isComponent) =>
        await Assert
            .That(Compare("<input value=\"a   b\">\n", "<input value=\"a b\">\n", isComponent))
            .IsNotNull();

    [Test]
    public async Task Whitespace_before_expression_in_attribute_value_is_exact() =>
        await Assert
            .That(
                Compare(
                    "<input value=\"a   @x\">\n",
                    "<input value=\"a @x\">\n",
                    isComponent: false
                )
            )
            .IsNotNull();

    [Test]
    public async Task Newline_before_expression_in_attribute_value_is_exact() =>
        await Assert
            .That(
                Compare("<input value=\"a\n@x\">\n", "<input value=\"a @x\">\n", isComponent: false)
            )
            .IsNotNull();

    [Test]
    public async Task Whitespace_between_attributes_is_free() =>
        await Assert
            .That(
                Compare(
                    "<a   href=\"x\"\n   title=\"y\">t</a>\n",
                    "<a href=\"x\" title=\"y\">t</a>\n",
                    isComponent: false
                )
            )
            .IsNull();

    [Test]
    public async Task String_expression_in_component_is_not_markup() =>
        await Assert
            .That(
                Compare(
                    "<span>@(\"a   b\")</span>\n",
                    "<span>@(\"a b\")</span>\n",
                    isComponent: true
                )
            )
            .IsNotNull();

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Array_rank_specifier_comma_is_not_trailing(bool isComponent) =>
        await Assert
            .That(Compare("@{ int[,] a = null; }\n", "@{ int[] a = null; }\n", isComponent))
            .IsNotNull();

    [Test]
    public async Task Changed_attribute_value_expression_is_detected() =>
        await Assert
            .That(
                Compare(
                    "<a title=\"x @a\">t</a>\n",
                    "<a title=\"x @b\">t</a>\n",
                    isComponent: false
                )
            )
            .IsNotNull();

    [Test]
    public async Task Changed_literal_in_component_attribute_is_detected() =>
        await Assert
            .That(Compare("<a title=\"x\">t</a>\n", "<a title=\"y\">t</a>\n", isComponent: true))
            .IsNotNull();

    [Test]
    public async Task Checksum_skip_does_not_hide_content_changes() =>
        await Assert.That(Compare("<p>a</p>\n", "<p>b</p>\n", isComponent: false)).IsNotNull();

    // The component compiler drops a trailing newline, so only the .cshtml form can differ.
    [Test]
    public async Task Added_final_newline_after_text_is_detected() =>
        await Assert
            .That(
                Compare(
                    "<a href=\"~/#\">@Site.SiteName</a>",
                    "<a href=\"~/#\">@Site.SiteName</a>\n",
                    isComponent: false
                )
            )
            .IsNotNull();

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Kept_missing_final_newline_is_equivalent(bool isComponent) =>
        await Assert
            .That(Compare("<div>  <p>x</p></div>", "<div>\n    <p>x</p>\n</div>", isComponent))
            .IsNull();

    [Test]
    public async Task Newline_after_section_closing_brace_is_swallowed_by_mvc_extensions() =>
        await Assert
            .That(
                Compare(
                    "<p>x</p>\n@section Scripts {\n<partial name=\"a\" />\n}",
                    "<p>x</p>\n@section Scripts {\n    <partial name=\"a\" />\n}\n",
                    isComponent: false
                )
            )
            .IsNull();

    [Test]
    public async Task Changed_section_body_is_detected() =>
        await Assert
            .That(
                Compare(
                    "<p>x</p>\n@section Scripts {\n<partial name=\"a\" />\n}",
                    "<p>x</p>\n@section Scripts {\n    <partial name=\"b\" />\n}\n",
                    isComponent: false
                )
            )
            .IsNotNull();

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Whitespace_before_tag_close_is_free(bool isComponent) =>
        await Assert
            .That(Compare("<style a=\"x\" ></style>\n", "<style a=\"x\"></style>\n", isComponent))
            .IsNull();

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Whitespace_before_self_closing_after_quote_is_free(bool isComponent) =>
        await Assert.That(Compare("<br a=\"x\" />\n", "<br a=\"x\"/>\n", isComponent)).IsNull();

    [Test]
    public async Task Whitespace_before_self_closing_after_unquoted_value_is_exact() =>
        await Assert.That(Compare("<img a=b />\n", "<img a=b/>\n", isComponent: false)).IsNotNull();

    [Test]
    public async Task Chunk_that_starts_with_whitespace_before_self_closing_does_not_crash() =>
        await Assert.That(Compare("<br @x />\n", "<br @x />\n", isComponent: false)).IsNull();

    // Output from a user method, a brace-less if body or a brace-less for body is invisible to a scan of the code, so
    // whitespace next to a code block is never free.
    [Test]
    public async Task Added_indentation_after_block_calling_a_method_that_writes_is_detected() =>
        await Assert
            .That(
                Compare(
                    "@{ void Foo() { <text>x</text> } }\n<div>\n<p>a</p>\n@{ Foo(); }\n<span>b</span>\n</div>",
                    "@{ void Foo() { <text>x</text> } }\n<div>\n<p>a</p>\n@{ Foo(); }\n    <span>b</span>\n</div>",
                    isComponent: false
                )
            )
            .IsNotNull();

    [Test]
    public async Task Added_space_after_block_with_braceless_if_body_is_detected() =>
        await Assert
            .That(
                Compare(
                    "<div><b>a</b>@{ if (x) <text>y </text> var z = 0; }<span>b</span></div>",
                    "<div><b>a</b>@{ if (x) <text>y </text> var z = 0; }  <span>b</span></div>",
                    isComponent: false
                )
            )
            .IsNotNull();

    [Test]
    public async Task Whitespace_in_braceless_for_body_is_detected() =>
        await Assert
            .That(
                Compare(
                    "<div>\n@{ for (var i = 0; i < 2; i++) <text> y</text> }\n</div>",
                    "<div>\n@{ for (var i = 0; i < 2; i++) <text>y</text> }\n</div>",
                    isComponent: false
                )
            )
            .IsNotNull();

    [Test]
    public async Task Whitespace_before_self_closing_after_valueless_attribute_is_free() =>
        await Assert
            .That(Compare("<i v-on:x.prevent/>\n", "<i v-on:x.prevent />\n", isComponent: false))
            .IsNull();

    [Test]
    public async Task Whitespace_before_self_closing_after_tag_name_is_free() =>
        await Assert.That(Compare("<br/>\n", "<br />\n", isComponent: false)).IsNull();

    [Test]
    public async Task Whitespace_before_self_closing_after_unquoted_value_is_rejected() =>
        await Assert.That(Compare("<img a=b/>\n", "<img a=b />\n", isComponent: false)).IsNotNull();

    [Test]
    public async Task Whitespace_before_self_closing_after_unquoted_razor_value_is_rejected() =>
        await Assert
            .That(Compare("<img a=@x/>\n", "<img a=@x />\n", isComponent: false))
            .IsNotNull();

    [Test]
    public async Task Whitespace_before_self_closing_after_quoted_razor_value_is_free() =>
        await Assert
            .That(Compare("<img a=\"@x\"/>\n", "<img a=\"@x\" />\n", isComponent: false))
            .IsNull();

    // Whitespace that meets other whitespace (or a block-level tag) across C# that writes nothing is free; anything
    // that may write in between, or control flow the analysis does not model, keeps it exact.
    [Test]
    public async Task Indentation_after_if_block_and_comment_is_free() =>
        await Assert
            .That(
                Compare(
                    "<div>\n@if (x)\n{\n<p>a</p>\n}\n\n@* c *@\n<span>b</span>\n</div>",
                    "<div>\n@if (x)\n{\n    <p>a</p>\n}\n\n    @* c *@\n    <span>b</span>\n</div>",
                    isComponent: false
                )
            )
            .IsNull();

    [Test]
    public async Task Leading_newline_before_code_block_and_block_tag_is_free() =>
        await Assert
            .That(
                Compare(
                    "\n@{ ViewLayout = \"x\"; }\n\n<h2>t</h2>\n",
                    "@{ ViewLayout = \"x\"; }\n\n<h2>t</h2>\n",
                    isComponent: false
                )
            )
            .IsNull();

    [Test]
    public async Task Trailing_whitespace_after_section_is_free() =>
        await Assert
            .That(
                Compare(
                    "<div>a</div>\n\n@section S {\n<p>x</p>\n}\n        \n",
                    "<div>a</div>\n\n@section S {\n    <p>x</p>\n}\n",
                    isComponent: false
                )
            )
            .IsNull();

    [Test]
    public async Task Added_indentation_after_block_calling_a_functions_method_that_writes_is_detected() =>
        await Assert
            .That(
                Compare(
                    "@functions { void Foo() { <text>x</text> } }\n<div>\n<p>a</p>\n@{ Foo(); }\n<span>b</span>\n</div>",
                    "@functions { void Foo() { <text>x</text> } }\n<div>\n<p>a</p>\n@{ Foo(); }\n    <span>b</span>\n</div>",
                    isComponent: false
                )
            )
            .IsNotNull();

    [Test]
    public async Task Added_indentation_after_block_calling_a_lambda_that_writes_is_detected() =>
        await Assert
            .That(
                Compare(
                    "@{ Action a = () => { <text>x</text> }; }\n<div>\n<p>a</p>\n@{ a(); }\n<span>b</span>\n</div>",
                    "@{ Action a = () => { <text>x</text> }; }\n<div>\n<p>a</p>\n@{ a(); }\n    <span>b</span>\n</div>",
                    isComponent: false
                )
            )
            .IsNotNull();

    [Test]
    public async Task Added_indentation_after_render_partial_is_detected() =>
        await Assert
            .That(
                Compare(
                    "<div>\n<p>a</p>\n@{ Html.RenderPartial(\"p\"); }\n<span>b</span>\n</div>",
                    "<div>\n<p>a</p>\n@{ Html.RenderPartial(\"p\"); }\n    <span>b</span>\n</div>",
                    isComponent: false
                )
            )
            .IsNotNull();

    // Breaking out after <i>y</i> reaches <span> with output that does not end in whitespace.
    [Test]
    public async Task Added_space_after_loop_with_break_is_detected() =>
        await Assert
            .That(
                Compare(
                    "<div><b>a</b> @foreach (var i in xs) { <i>y</i>if (i > 1) { break; } <u>z</u> }<span>b</span></div>",
                    "<div><b>a</b> @foreach (var i in xs) { <i>y</i>if (i > 1) { break; } <u>z</u> }  <span>b</span></div>",
                    isComponent: false
                )
            )
            .IsNotNull();

    [Test]
    public async Task Added_space_after_try_is_detected() =>
        await Assert
            .That(
                Compare(
                    "<div><b>a</b> @try { <i>y</i>Foo(); <u>z</u> } catch (System.Exception) { }<span>b</span></div>",
                    "<div><b>a</b> @try { <i>y</i>Foo(); <u>z</u> } catch (System.Exception) { }  <span>b</span></div>",
                    isComponent: false
                )
            )
            .IsNotNull();

    [Test]
    public async Task Added_space_in_view_with_goto_is_detected() =>
        await Assert
            .That(
                Compare(
                    "<div><b>a</b> @{ var q = 0; L: q++; if (q < 0) goto L; }<span>b</span></div>",
                    "<div><b>a</b> @{ var q = 0; L: q++; if (q < 0) goto L; }  <span>b</span></div>",
                    isComponent: false
                )
            )
            .IsNotNull();

    [Test]
    public async Task Added_newline_at_document_start_is_detected() =>
        await Assert
            .That(Compare("<span>b</span>", "\n<span>b</span>", isComponent: false))
            .IsNotNull();

    // The text scan sees <pre> closed by the else branch, but when x is true the whitespace before c is inside <pre>.
    [Test]
    public async Task Whitespace_after_branch_that_leaves_pre_open_is_detected() =>
        await Assert
            .That(
                Compare(
                    "<div>@if (x)\n{\n@:<pre>a \n}\nelse\n{\n@:b</pre> \n}\n  c</div>",
                    "<div>@if (x)\n{\n@:<pre>a \n}\nelse\n{\n@:b</pre> \n}\nc</div>",
                    isComponent: false
                )
            )
            .IsNotNull();

    // A writing delegate handed to another method may run anywhere, so it disables the rule for the document.
    [Test]
    public async Task Added_indentation_after_escaping_delegate_that_writes_is_detected() =>
        await Assert
            .That(
                Compare(
                    "@{ Action a = () => { <text>x</text> }; Register(a); }\n<div>\n<p>a</p>\n@{ Run(); }\n<span>b</span>\n</div>",
                    "@{ Action a = () => { <text>x</text> }; Register(a); }\n<div>\n<p>a</p>\n@{ Run(); }\n    <span>b</span>\n</div>",
                    isComponent: false
                )
            )
            .IsNotNull();

    // A whitespace-only chunk may not be dropped for leaning on the whitespace of a chunk that is itself trimmed.
    [Test]
    public async Task Whitespace_between_two_code_blocks_is_not_removed_twice() =>
        await Assert
            .That(
                Compare(
                    "<b>x</b>@{ var a = 1; }  @{ var b = 2; }  y",
                    "<b>x</b>@{ var a = 1; }@{ var b = 2; }y",
                    isComponent: false
                )
            )
            .IsNotNull();

    // With @inherits, a receiver-less call the view does not declare may be a base-class method that writes.
    [Test]
    public async Task Added_indentation_after_inherited_call_is_detected() =>
        await Assert
            .That(
                Compare(
                    "<div>\n<p>a</p>\n@{ Stars(); }\n<span>b</span>\n</div>",
                    "<div>\n<p>a</p>\n@{ Stars(); }\n    <span>b</span>\n</div>",
                    isComponent: false
                )
            )
            .IsNotNull();

    // Adversarial-review cases: views whose C# can write in ways a syntax scan cannot follow (method groups of writers,
    // delegates escaping through properties, names hiding an @inherits writer, implicit calls into nested types, jumps
    // inside a writing using header, writing calls on other receivers). The boundary rule must not accept any of them.
    [Test]
    [Arguments(
        "c01_property_escape",
        "@functions { Action P { get; set; } }\n@{ P = () => { <text>x</text> }; ViewBag.Cb = P; }\n<div>\n<p>a</p>\n@{ ViewBag.Cb(); }\n<span>b</span>\n</div>\n",
        "@functions { Action P { get; set; } }\n@{ P = () => { <text>x</text> }; ViewBag.Cb = P; }\n<div>\n<p>a</p>\n@{ ViewBag.Cb(); }\n    <span>b</span>\n</div>\n"
    )]
    [Arguments(
        "c01b_property_list",
        "@functions { Action P { get; set; } List<Action> L = new(); }\n@{ P = () => Output.Write(\"x\"); L.Add(P); }\n<div>\n<p>a</p>\n@{ L[0](); }\n<span>b</span>\n</div>\n",
        "@functions { Action P { get; set; } List<Action> L = new(); }\n@{ P = () => Output.Write(\"x\"); L.Add(P); }\n<div>\n<p>a</p>\n@{ L[0](); }\n    <span>b</span>\n</div>\n"
    )]
    [Arguments(
        "c02_method_group_write",
        "@{ Action<object> w = Write; }\n<div>\n<p>a</p>\n@{ w(\"x\"); }\n<span>b</span>\n</div>\n",
        "@{ Action<object> w = Write; }\n<div>\n<p>a</p>\n@{ w(\"x\"); }\n    <span>b</span>\n</div>\n"
    )]
    [Arguments(
        "c02b_method_group_renderpartial",
        "@{ Action<string> rp = Html.RenderPartial; }\n<div>\n<p>a</p>\n@{ rp(\"p\"); }\n<span>b</span>\n</div>\n",
        "@{ Action<string> rp = Html.RenderPartial; }\n<div>\n<p>a</p>\n@{ rp(\"p\"); }\n    <span>b</span>\n</div>\n"
    )]
    [Arguments(
        "c03_overload_shadow",
        "@inherits MyBase\n@functions { void Stars(int n) { } }\n<div>\n<p>a</p>\n@{ Stars(); }\n<span>b</span>\n</div>\n",
        "@inherits MyBase\n@functions { void Stars(int n) { } }\n<div>\n<p>a</p>\n@{ Stars(); }\n    <span>b</span>\n</div>\n"
    )]
    [Arguments(
        "c03b_param_shadow",
        "@inherits MyBase\n@functions { void Helper(int Stars) { } }\n<div>\n<p>a</p>\n@{ Stars(); }\n<span>b</span>\n</div>\n",
        "@inherits MyBase\n@functions { void Helper(int Stars) { } }\n<div>\n<p>a</p>\n@{ Stars(); }\n    <span>b</span>\n</div>\n"
    )]
    [Arguments(
        "c04_html_extension",
        "<div>\n<p>a</p>\n@{ Html.EmitStars(); }\n<span>b</span>\n</div>\n",
        "<div>\n<p>a</p>\n@{ Html.EmitStars(); }\n    <span>b</span>\n</div>\n"
    )]
    [Arguments(
        "c04b_model_html",
        "<div>\n<p>a</p>\n@{ Model.Emit(Html); }\n<span>b</span>\n</div>\n",
        "<div>\n<p>a</p>\n@{ Model.Emit(Html); }\n    <span>b</span>\n</div>\n"
    )]
    [Arguments(
        "c05_break_in_using",
        "@using (Html.BeginForm()) {\nforeach (var i in xs) { <text><pre>a</text> if (i > 1) { break; } <text></pre></text> }\n}\nx @{ var q = 1; }  z\n",
        "@using (Html.BeginForm()) {\nforeach (var i in xs) { <text><pre>a</text> if (i > 1) { break; } <text></pre></text> }\n}\nx @{ var q = 1; }z\n"
    )]
    [Arguments(
        "c06_try_in_using",
        "@using (Html.BeginForm()) {\ntry { <text><pre>a</text> M(); <text></pre></text> } catch (Exception) { }\n}\nx @{ var q = 1; }  z\n",
        "@using (Html.BeginForm()) {\ntry { <text><pre>a</text> M(); <text></pre></text> } catch (Exception) { }\n}\nx @{ var q = 1; }z\n"
    )]
    [Arguments(
        "c07_getenumerator",
        "@functions { class E : System.Collections.IEnumerable { public static System.IO.TextWriter W; public System.Collections.IEnumerator GetEnumerator() { W.Write(\"x\"); yield break; } } }\n@{ E.W = Output; }\n<div>\n<p>a</p>\n@{ foreach (var o in new E()) { } }\n<span>b</span>\n</div>\n",
        "@functions { class E : System.Collections.IEnumerable { public static System.IO.TextWriter W; public System.Collections.IEnumerator GetEnumerator() { W.Write(\"x\"); yield break; } } }\n@{ E.W = Output; }\n<div>\n<p>a</p>\n@{ foreach (var o in new E()) { } }\n    <span>b</span>\n</div>\n"
    )]
    [Arguments(
        "c08_dispose",
        "@functions { class E : IDisposable { public static System.IO.TextWriter W; public void Dispose() { W.Write(\"x\"); } } }\n@{ E.W = Output; }\n<div>\n<p>a</p>\n@{ using (new E()) { } }\n<span>b</span>\n</div>\n",
        "@functions { class E : IDisposable { public static System.IO.TextWriter W; public void Dispose() { W.Write(\"x\"); } } }\n@{ E.W = Output; }\n<div>\n<p>a</p>\n@{ using (new E()) { } }\n    <span>b</span>\n</div>\n"
    )]
    [Arguments(
        "c09_collection_add",
        "@functions { class E : System.Collections.IEnumerable { public static System.IO.TextWriter W; public void Add(int i) { W.Write(\"x\"); } public System.Collections.IEnumerator GetEnumerator() => null; } }\n@{ E.W = Output; }\n<div>\n<p>a</p>\n@{ var e = new E { 1 }; }\n<span>b</span>\n</div>\n",
        "@functions { class E : System.Collections.IEnumerable { public static System.IO.TextWriter W; public void Add(int i) { W.Write(\"x\"); } public System.Collections.IEnumerator GetEnumerator() => null; } }\n@{ E.W = Output; }\n<div>\n<p>a</p>\n@{ var e = new E { 1 }; }\n    <span>b</span>\n</div>\n"
    )]
    [Arguments(
        "c10_tostring_interp",
        "@functions { class E { public static System.IO.TextWriter W; public override string ToString() { W.Write(\"x\"); return \"\"; } } }\n@{ E.W = Output; }\n<div>\n<p>a</p>\n@{ var s = $\"{new E()}\"; }\n<span>b</span>\n</div>\n",
        "@functions { class E { public static System.IO.TextWriter W; public override string ToString() { W.Write(\"x\"); return \"\"; } } }\n@{ E.W = Output; }\n<div>\n<p>a</p>\n@{ var s = $\"{new E()}\"; }\n    <span>b</span>\n</div>\n"
    )]
    [Arguments(
        "n23_component_inject",
        "@inject IFoo Foo\n<div>\n<p>a</p>\n@{ Foo.Emit(Html); }\n<span>b</span>\n</div>\n",
        "@inject IFoo Foo\n<div>\n<p>a</p>\n@{ Foo.Emit(Html); }\n    <span>b</span>\n</div>\n"
    )]
    public async Task Whitespace_change_after_code_the_gate_cannot_follow_is_detected(
        string name,
        string original,
        string formatted
    ) =>
        await Assert
            .That(Compare(original, formatted, isComponent: false))
            .IsNotNull()
            .Because(name);

    // Round-2 cases: views that reach the output writer machinery (section delegates, writers aliased through ViewBag,
    // ViewData or AppDomain, reflection, stored writer results). The mention ban must keep all of them exact.
    [Test]
    [Arguments(
        "h01_sectionwriters",
        "@section S {<b>x</b>}\n<p>a\n@{ await SectionWriters[\"S\"].Invoke(); }\n  b</p>\n",
        "@section S {<b>x</b>}\n<p>a\n@{ await SectionWriters[\"S\"].Invoke(); }\nb</p>\n"
    )]
    [Arguments(
        "h01b_prev_sectionwriters",
        "<p>a\n@{ await PreviousSectionWriters[\"S\"].Invoke(); }\n  b</p>\n",
        "<p>a\n@{ await PreviousSectionWriters[\"S\"].Invoke(); }\nb</p>\n"
    )]
    [Arguments(
        "h02_viewbag_viewdata",
        "@{ ViewBag.W = Output; }\n<p>a\n@{ HtmlEncoder.Encode((System.IO.TextWriter)ViewData[\"W\"], \"x\"); }\n  b</p>\n",
        "@{ ViewBag.W = Output; }\n<p>a\n@{ HtmlEncoder.Encode((System.IO.TextWriter)ViewData[\"W\"], \"x\"); }\nb</p>\n"
    )]
    [Arguments(
        "h02b_viewdata_viewbag",
        "@{ ViewData[\"W\"] = Output; }\n<p>a\n@{ HtmlEncoder.Encode(ViewBag.W, \"x\"); }\n  b</p>\n",
        "@{ ViewData[\"W\"] = Output; }\n<p>a\n@{ HtmlEncoder.Encode(ViewBag.W, \"x\"); }\nb</p>\n"
    )]
    [Arguments(
        "h02c_appdomain",
        "@using System.IO\n@{ System.AppDomain.CurrentDomain.SetData(\"w\", Output); }\n<p>a\n@{ HtmlEncoder.Encode((TextWriter)AppDomain.CurrentDomain.GetData(\"w\"), \"x\"); }\n  b</p>\n",
        "@using System.IO\n@{ System.AppDomain.CurrentDomain.SetData(\"w\", Output); }\n<p>a\n@{ HtmlEncoder.Encode((TextWriter)AppDomain.CurrentDomain.GetData(\"w\"), \"x\"); }\nb</p>\n"
    )]
    [Arguments(
        "h03_render_task",
        "@{ var t = RenderSectionAsync(\"S\"); }\n<p>a\n@{ await t; }\n  b</p>\n",
        "@{ var t = RenderSectionAsync(\"S\"); }\n<p>a\n@{ await t; }\nb</p>\n"
    )]
    [Arguments(
        "h04_inject_form",
        "@inject IHtmlHelper H\n@{ var f = H.BeginForm(); }\n<p>a\n@{ f.Dispose(); }\n  b</p>\n",
        "@inject IHtmlHelper H\n@{ var f = H.BeginForm(); }\n<p>a\n@{ f.Dispose(); }\nb</p>\n"
    )]
    [Arguments(
        "h05_pushwriter_pre",
        "@{ var sw = new System.IO.StringWriter(); PushWriter(sw); }\nc\n@{ var q = 1; }\n  d\n@{ PopWriter(); }\n<pre>@sw.ToString()</pre>\n",
        "@{ var sw = new System.IO.StringWriter(); PushWriter(sw); }\nc\n@{ var q = 1; }\nd\n@{ PopWriter(); }\n<pre>@sw.ToString()</pre>\n"
    )]
    [Arguments(
        "h06_delegate_invoke",
        "@{ var d = SectionWriters.Values.First(); }\n@section S {<b>x</b>}\n<p>a\n@{ await d.Invoke(); }\n  b</p>\n",
        "@{ var d = SectionWriters.Values.First(); }\n@section S {<b>x</b>}\n<p>a\n@{ await d.Invoke(); }\nb</p>\n"
    )]
    [Arguments(
        "h07_forward",
        "@section S {<b>x</b>}\n<span>a@{ var q = 1; }  @{ await SectionWriters[\"S\"].Invoke(); }<div>c</div></span>\n",
        "@section S {<b>x</b>}\n<span>a@{ var q = 1; }@{ await SectionWriters[\"S\"].Invoke(); }<div>c</div></span>\n"
    )]
    [Arguments(
        "h08_url_reflection",
        "@using System.IO\n<p>a\n@{ HtmlEncoder.Encode((TextWriter)Url.ActionContext.GetType().GetProperty(\"Wri\" + \"ter\").GetValue(Url.ActionContext), \"x\"); }\n  b</p>\n",
        "@using System.IO\n<p>a\n@{ HtmlEncoder.Encode((TextWriter)Url.ActionContext.GetType().GetProperty(\"Wri\" + \"ter\").GetValue(Url.ActionContext), \"x\"); }\nb</p>\n"
    )]
    [Arguments(
        "h09_foreach_sections",
        "@section S {<b>x</b>}\n<p>a\n@foreach (var kv in SectionWriters) { await kv.Value.Invoke(); }\n  b</p>\n",
        "@section S {<b>x</b>}\n<p>a\n@foreach (var kv in SectionWriters) { await kv.Value.Invoke(); }\nb</p>\n"
    )]
    [Arguments(
        "x01_write_argument_store",
        "<i>@(ViewBag.W = Output)</i>\n<p>a\n@{ Model.Emit(ViewBag.W); }\n  b</p>\n",
        "<i>@(ViewBag.W = Output)</i>\n<p>a\n@{ Model.Emit(ViewBag.W); }\nb</p>\n"
    )]
    [Arguments(
        "x02_member_name_context",
        "<p>a\n@{ Model.Emit(Request.HttpContext); }\n  b</p>\n",
        "<p>a\n@{ Model.Emit(Request.HttpContext); }\nb</p>\n"
    )]
    [Arguments(
        "x03_writer_result_in_collection",
        "@{ var l = new List<object> { RenderSectionAsync(\"S\") }; }\n<p>a\n@{ await (Task)l[0]; }\n  b</p>\n",
        "@{ var l = new List<object> { RenderSectionAsync(\"S\") }; }\n<p>a\n@{ await (Task)l[0]; }\nb</p>\n"
    )]
    public async Task Whitespace_change_in_view_touching_writer_machinery_is_detected(
        string name,
        string original,
        string formatted
    ) =>
        await Assert
            .That(Compare(original, formatted, isComponent: false))
            .IsNotNull()
            .Because(name);

    // Views compile with the ASP.NET Core MVC tag helpers, as in a project whose _ViewImports.cshtml has
    // @addTagHelper *, Microsoft.AspNetCore.Mvc.TagHelpers: asp-* attributes are C#, not markup.
    [Test]
    public async Task View_compiles_mvc_tag_helpers()
    {
        var generated = RazorCompiler.Generate(
            "<form asp-action=\"X\">\n  <input asp-for=\"Name\" />\n</form>\n",
            isComponent: false
        );
        await Assert.That(generated).Contains("__tagHelperRunner");
        await Assert
            .That(generated)
            .Contains("global::Microsoft.AspNetCore.Mvc.TagHelpers.FormTagHelper");
        await Assert
            .That(generated)
            .Contains("global::Microsoft.AspNetCore.Mvc.TagHelpers.InputTagHelper");
    }

    [Test]
    public async Task Whitespace_between_tag_helper_attributes_is_free() =>
        await Assert
            .That(
                Compare(
                    "<a asp-action=\"Index\">x</a>\n",
                    "<a  asp-action=\"Index\" >x</a>\n",
                    isComponent: false
                )
            )
            .IsNull();

    [Test]
    public async Task Whitespace_between_tag_helper_and_html_attributes_is_free() =>
        await Assert
            .That(
                Compare(
                    "<a class=\"btn  x\" asp-action=\"Index\" title=\"t @Model\">x</a>\n",
                    "<a\n    class=\"btn  x\"\n    asp-action=\"Index\"\n    title=\"t @Model\"\n>x</a>\n",
                    isComponent: false
                )
            )
            .IsNull();

    [Test]
    public async Task Changed_tag_helper_string_attribute_is_detected() =>
        await Assert
            .That(
                Compare(
                    "<a asp-action=\"Index\">x</a>\n",
                    "<a asp-action=\"Home\">x</a>\n",
                    isComponent: false
                )
            )
            .IsNotNull();

    [Test]
    public async Task Changed_model_expression_is_detected() =>
        await Assert
            .That(
                Compare(
                    "<input asp-for=\"Name\" />\n",
                    "<input asp-for=\"Name2\" />\n",
                    isComponent: false
                )
            )
            .IsNotNull();

    [Test]
    public async Task Changed_html_attribute_value_on_tag_helper_is_detected() =>
        await Assert
            .That(
                Compare(
                    "<a class=\"a  b\" asp-action=\"Index\">x</a>\n",
                    "<a class=\"a b\" asp-action=\"Index\">x</a>\n",
                    isComponent: false
                )
            )
            .IsNotNull();

    [Test]
    public async Task Changed_html_attribute_expression_on_tag_helper_is_detected() =>
        await Assert
            .That(
                Compare(
                    "<a title=\"t @Model\" asp-action=\"Index\">x</a>\n",
                    "<a title=\"t  @Model\" asp-action=\"Index\">x</a>\n",
                    isComponent: false
                )
            )
            .IsNotNull();

    [Test]
    public async Task Whitespace_in_tag_helper_content_is_compared_like_markup() =>
        await Assert
            .That(
                Compare(
                    "<environment include=\"Development\"> <p>a   b</p></environment>\n",
                    "<environment include=\"Development\">\n    <p>a b</p>\n</environment>\n",
                    isComponent: false
                )
            )
            .IsNull();

    [Test]
    public async Task Whitespace_in_pre_inside_tag_helper_is_exact() =>
        await Assert
            .That(
                Compare(
                    "<environment include=\"Development\"><pre>a   b</pre></environment>\n",
                    "<environment include=\"Development\"><pre>a b</pre></environment>\n",
                    isComponent: false
                )
            )
            .IsNotNull();

    [Test]
    public async Task Whitespace_in_script_tag_helper_content_is_exact() =>
        await Assert
            .That(
                Compare(
                    "<script src=\"~/a.js\" asp-append-version=\"true\">var  a;</script>\n",
                    "<script src=\"~/a.js\" asp-append-version=\"true\">var a;</script>\n",
                    isComponent: false
                )
            )
            .IsNotNull();

    // OptionTagHelper compares an option's child content with the selected values when it has no value attribute.
    [Test]
    public async Task Whitespace_in_option_tag_helper_content_is_exact() =>
        await Assert
            .That(
                Compare(
                    "<select asp-for=\"X\"><option>a  b</option></select>\n",
                    "<select asp-for=\"X\"><option>a b</option></select>\n",
                    isComponent: false
                )
            )
            .IsNotNull();

    [Test]
    [Arguments("value=\"a\"")]
    [Arguments("value=\"@x\"")]
    public async Task Whitespace_in_option_tag_helper_content_with_value_is_free(string value) =>
        await Assert
            .That(
                Compare(
                    $"<select asp-for=\"X\"><option {value}>a  b</option></select>\n",
                    $"<select asp-for=\"X\"><option {value}>a b</option></select>\n",
                    isComponent: false
                )
            )
            .IsNull();

    [Test]
    public async Task Tag_helper_source_offsets_are_free() =>
        await Assert
            .That(
                Compare(
                    "<a asp-action=\"Index\" title=\"@(a+b) x\">y</a>\n",
                    "<a asp-action=\"Index\" title=\"@(a + b) x\">y</a>\n",
                    isComponent: false
                )
            )
            .IsNull();

    [Test]
    public async Task Changed_attribute_value_part_count_on_tag_helper_is_detected() =>
        await Assert
            .That(
                Compare(
                    "<a asp-action=\"Index\" title=\"@a @b\">y</a>\n",
                    "<a asp-action=\"Index\" title=\"@a@b\">y</a>\n",
                    isComponent: false
                )
            )
            .IsNotNull();

    [Test]
    public async Task Changed_text_in_tag_helper_content_is_detected() =>
        await Assert
            .That(
                Compare(
                    "<environment include=\"Development\"><p>a</p></environment>\n",
                    "<environment include=\"Development\"><p>b</p></environment>\n",
                    isComponent: false
                )
            )
            .IsNotNull();

    // A tag helper element is one unit of unknown output; the boundary after it, across code that writes nothing, is free.
    [Test]
    public async Task Whitespace_boundary_rule_applies_after_tag_helper() =>
        await Assert
            .That(
                Compare(
                    "<div>\n<a asp-action=\"X\">x</a>\n@{ var v = 1; }\n<span>b</span>\n</div>",
                    "<div>\n<a asp-action=\"X\">x</a>\n@{ var v = 1; }\n    <span>b</span>\n</div>",
                    isComponent: false
                )
            )
            .IsNull();

    [Test]
    public async Task Whitespace_boundary_rule_still_applies_without_tag_helpers() =>
        await Assert
            .That(
                Compare(
                    "<div>\n<a href=\"X\">x</a>\n@{ var v = 1; }\n<span>b</span>\n</div>",
                    "<div>\n<a href=\"X\">x</a>\n@{ var v = 1; }\n    <span>b</span>\n</div>",
                    isComponent: false
                )
            )
            .IsNull();

    // Real-app repro: indentation added before a form tag helper inside @if. The tag helper writes the element, so the
    // whitespace before it and at the edges of its body is a separate markup chunk the block-tag rule cannot see.
    [Test]
    public async Task Whitespace_around_block_tag_helper_element_is_free() =>
        await Assert
            .That(
                Compare(
                    "@if (true)\n{\n<form asp-action=\"A\">\n</form>\n}\n",
                    "@if (true)\n{\n    <form asp-action=\"A\">\n    </form>\n}\n",
                    isComponent: false
                )
            )
            .IsNull();

    // Real-app repro: indentation after a code block at the end of the head tag helper's body.
    [Test]
    public async Task Trailing_whitespace_in_head_tag_helper_body_is_free() =>
        await Assert
            .That(
                Compare(
                    "<html>\n<head>\n    @{ var a = 1;  }\n</head>\n</html>\n",
                    "<html>\n    <head>\n        @{\n            var a = 1;\n        }\n    </head>\n</html>\n",
                    isComponent: false
                )
            )
            .IsNull();

    [Test]
    public async Task Whitespace_after_block_tag_helper_element_is_free() =>
        await Assert
            .That(
                Compare(
                    "<form asp-action=\"A\">x</form>y\n",
                    "<form asp-action=\"A\">x</form>\n  y\n",
                    isComponent: false
                )
            )
            .IsNull();

    // Real-app repro: a start tag split by an attribute with code has no '>' in the markup chunk before the code.
    [Test]
    public async Task Whitespace_before_block_start_tag_split_by_attribute_code_is_free() =>
        await Assert
            .That(
                Compare(
                    "@{ var h = true; }\n@if (h)\n{\n<div class=\"a @if (h){<text>c</text>}\" id=\"x\">\n</div>\n}\n",
                    "@{\n    var h = true;\n}\n@if (h)\n{\n    <div class=\"a @if (h){<text>c</text>}\" id=\"x\">\n    </div>\n}\n",
                    isComponent: false
                )
            )
            .IsNull();

    // The chunk after the attribute code starts inside the block start tag; the whitespace after its '>' is free.
    [Test]
    public async Task Whitespace_after_block_start_tag_split_by_attribute_code_is_free() =>
        await Assert
            .That(
                Compare(
                    "<div class=\"@c\" id=\"x\">a</div>\n",
                    "<div class=\"@c\" id=\"x\">\n    a\n</div>\n",
                    isComponent: false
                )
            )
            .IsNull();

    // Real-app repro: space around '=' of a literal attribute does not change the attribute.
    [Test]
    [Arguments(true, "<div>\n    <i class =\"far\">x</i>\n</div>\n")]
    [Arguments(false, "<div>\n    <i class =\"far\">x</i>\n</div>\n")]
    [Arguments(false, "<div>\n    <i class= \"far\">x</i>\n</div>\n")]
    [Arguments(false, "<div>\n    <i id=\"a\" class = \"far\">x</i>\n</div>\n")]
    public async Task Space_around_equals_of_literal_attribute_is_free(
        bool isComponent,
        string original
    ) =>
        await Assert
            .That(Compare(original, original.Replace(" =", "=").Replace("= ", "="), isComponent))
            .IsNull();

    // Real-app repro: unchanged text with entities is AddContent (decoded) without a newline, AddMarkupContent with one.
    [Test]
    public async Task Entity_text_emitted_as_content_or_markup_is_equivalent() =>
        await Assert
            .That(
                Compare(
                    "<p>A: HashSet&lt;string&gt; { @(string.Join(\", \", new[] { \"aaaaaaaaaaaaaaaaaaaaaa\", \"bbbbbbbbbbbbbbbbbbbbbbbbb\", \"ccccccccccc\" })) }</p>\n",
                    "<p>A: HashSet&lt;string&gt; {\n    @(string.Join(\n        \", \",\n        new[] { \"aaaaaaaaaaaaaaaaaaaaaa\", \"bbbbbbbbbbbbbbbbbbbbbbbbb\", \"ccccccccccc\" }\n    ))\n    }</p>\n",
                    isComponent: true
                )
            )
            .IsNull();

    // Soundness guards for the rules above.

    [Test]
    [Arguments(
        "<form asp-action=\"A\"><pre>a  b</pre></form>\n",
        "<form asp-action=\"A\"><pre>a b</pre></form>\n"
    )]
    [Arguments(
        "<form asp-action=\"A\"><pre>\n  a</pre></form>\n",
        "<form asp-action=\"A\"><pre>\na</pre></form>\n"
    )]
    [Arguments(
        "<pre><form asp-action=\"A\">  a  </form></pre>\n",
        "<pre><form asp-action=\"A\">a</form></pre>\n"
    )]
    [Arguments(
        "<pre>  <form asp-action=\"A\">a</form>  </pre>\n",
        "<pre><form asp-action=\"A\">a</form></pre>\n"
    )]
    public async Task Whitespace_in_pre_around_tag_helper_element_is_exact(
        string original,
        string formatted
    ) => await Assert.That(Compare(original, formatted, isComponent: false)).IsNotNull();

    // With x empty, <div  = "y"> starts an attribute named "=" while <div ="y"> starts one named ="y".
    [Test]
    [Arguments("<div @(x) = \"y\"></div>\n", "<div @(x)=\"y\"></div>\n")]
    [Arguments("<div @(x) =\"y\"></div>\n", "<div @(x)=\"y\"></div>\n")]
    [Arguments("<div @(x)= \"y\"></div>\n", "<div @(x)=\"y\"></div>\n")]
    [Arguments("<div @x =\"y\"></div>\n", "<div @x=\"y\"></div>\n")]
    public async Task Space_around_equals_after_code_is_exact(string original, string formatted) =>
        await Assert.That(Compare(original, formatted, isComponent: false)).IsNotNull();

    // &amp;lt; renders "&lt;", &lt; renders "<", whether the compiler emits the text as content or as markup.
    [Test]
    [Arguments("<p>a &amp;lt; @x b</p>\n", "<p>a &lt;\n    @x b</p>\n")]
    [Arguments("<p>a &lt; @x b</p>\n", "<p>a &amp;lt;\n    @x b</p>\n")]
    [Arguments("<p>a &lt; @x b</p>\n", "<p>a &amp;lt; @x b</p>\n")]
    [Arguments("<p>a &amp; @x b</p>\n", "<p>a &amp;amp;\n    @x b</p>\n")]
    public async Task Entity_change_that_alters_rendered_text_is_detected(
        string original,
        string formatted
    ) => await Assert.That(Compare(original, formatted, isComponent: true)).IsNotNull();

    [Test]
    [Arguments("x <a asp-action=\"A\">y</a> z\n", "x<a asp-action=\"A\">y</a>z\n")]
    [Arguments("x<a asp-action=\"A\"> y </a>z\n", "x<a asp-action=\"A\">y</a>z\n")]
    [Arguments("x <a href=\"~/a\">y</a> z\n", "x<a href=\"~/a\">y</a>z\n")]
    [Arguments("x<a href=\"~/a\"> y </a>z\n", "x<a href=\"~/a\">y</a>z\n")]
    [Arguments("x <span class=\"@c\">y</span>\n", "x<span class=\"@c\">y</span>\n")]
    [Arguments("<span class=\"@c\" id=\"i\"> y</span>\n", "<span class=\"@c\" id=\"i\">y</span>\n")]
    public async Task Whitespace_around_inline_element_is_detected(
        string original,
        string formatted
    ) => await Assert.That(Compare(original, formatted, isComponent: false)).IsNotNull();

    // ValidationSummaryTagHelper writes post-content into the div, so the edges of its body stay exact.
    [Test]
    public async Task Whitespace_at_edge_of_block_tag_helper_with_unknown_content_is_detected() =>
        await Assert
            .That(
                Compare(
                    "<div asp-validation-summary=\"All\">x </div>\n",
                    "<div asp-validation-summary=\"All\">x</div>\n",
                    isComponent: false
                )
            )
            .IsNotNull();

    // Real-app repro (OrchardCore NotificationsAdminList): a pure lambda and a receiver-less base-class call inside
    // expression output run right before that write, so their output (if any) lands where the analysis already
    // assumes unknown output.
    [Test]
    public async Task Whitespace_after_pure_lambda_and_receiverless_call_in_written_expression_is_free() =>
        await Assert
            .That(
                Compare(
                    "<div>\n@Html.HiddenFor(o => o.Options.BulkAction)\n\n@if (x)\n{\n<div>\n@await DisplayAsync(h.Zones[\"Search\"])\n</div>\n}\n\n@* c *@\n<span>b</span>\n</div>\n",
                    "<div>\n@Html.HiddenFor(o => o.Options.BulkAction)\n\n@if (x)\n{\n    <div>\n        @await DisplayAsync(h.Zones[\"Search\"])\n    </div>\n}\n\n@* c *@\n    <span>b</span>\n</div>\n",
                    isComponent: false
                )
            )
            .IsNull();

    // A lambda kept by the callee may run later, but a body that only reads members, literals and operators cannot
    // write (getters on other receivers are the receiver assumption).
    [Test]
    [Arguments("@Model.Keep(() => x.Name)")]
    [Arguments("@Html.HiddenFor(m => m.Items[0].Id)")]
    [Arguments(
        "@Html.TextBoxFor(m => (string)m.A ?? (m.B != null ? m.B.C : \"d\"), nameof(Model))"
    )]
    [Arguments("<i title=\"@Model.Keep(m => !m.A && m.B > 1)\">t</i>")]
    [Arguments("@(await DisplayAsync(y.Z).ConfigureAwait(false))")]
    [Arguments("@{ var v = Model.A; }\n@Model.Keep(v, v.B, \"s\", 1, nameof(Stars))")]
    [Arguments(
        "@{ Layout = null; var n = Model.A == null || !Flag; }\n@Model\n@Model.Keep(m => m)"
    )]
    public async Task Whitespace_after_pure_lambda_in_written_expression_is_free(string code) =>
        await Assert
            .That(
                Compare(
                    $"<div>\n<p>a</p>\n{code}\n@{{ var q = 1; }}\n<span>b</span>\n</div>\n",
                    $"<div>\n<p>a</p>\n{code}\n@{{ var q = 1; }}\n    <span>b</span>\n</div>\n",
                    isComponent: false
                )
            )
            .IsNull()
            .Because(code);

    // Lambdas that could write when called later, code outside a written expression, and writer machinery stay
    // excluded: the whitespace change after them is detected.
    [Test]
    [Arguments("w01_invokes", "@Model.Run(() => Foo())")]
    [Arguments("w02_invokes_member", "@Model.Run(m => m.Emit())")]
    [Arguments("w03_assigns", "@Model.Run(() => x = 1)")]
    [Arguments("w04_increments", "@Model.Run(() => x++)")]
    [Arguments("w05_creates", "@Model.Run(() => new E())")]
    [Arguments("w06_awaits", "@Model.Run(async () => await t)")]
    [Arguments("w07_block_body", "@Model.Run(() => { return 1; })")]
    [Arguments("w08_anonymous_method", "@Model.Run(delegate { return 1; })")]
    [Arguments("w09_nested_lambda", "@Model.Run(() => (Func<int>)(() => 1))")]
    [Arguments("w10_writer_root", "@Model.Run(() => Output)")]
    [Arguments("w11_writer_member", "@Model.Run(m => m.Html)")]
    [Arguments("w12_compiler_name", "@Model.Run(() => __tagHelperRunner)")]
    [Arguments("w13_this", "@Model.Run(() => this.Model)")]
    [Arguments("w14_bare_name_may_be_method_group", "@Model.Keep(() => x)")]
    [Arguments("w15_conditional_method_group", "@Model.Keep(() => c ? Stars : Stars)")]
    [Arguments("w16_cast_method_group", "@Model.Keep(() => (Action)Stars)")]
    [Arguments("w17_write_method_group", "@Model.Keep(() => Write)")]
    [Arguments("w18_interpolation", "@Model.Keep(m => $\"{m}\")")]
    [Arguments("w19_lambda_in_code_block", "@{ Model.Keep(m => m.Name); }")]
    [Arguments("w20_receiverless_in_code_block", "@{ DisplayAsync(y); }")]
    [Arguments("w21_receiverless_in_local", "@{ var d = DisplayAsync(y); }")]
    [Arguments("w22_receiverless_in_condition", "@if (Stars()) { <i>x</i> }")]
    [Arguments(
        "w23_lambda_in_attribute_condition",
        "<i class=\"@(Model.Run(() => Foo()) ? 1 : 2)\">t</i>"
    )]
    [Arguments("w24_writer_argument", "@Model.Keep(Output)")]
    [Arguments("w25_receiverless_writer_argument", "@Stash(Output)")]
    [Arguments("w26_stored_writer_result", "@Model.Keep(RenderSectionAsync(\"S\"))")]
    [Arguments("w27_typeof_reflection", "@Model.Keep(() => typeof(E).Assembly)")]
    [Arguments("w28_lambda_in_using_header", "@using (Model.Scope(() => x.Name)) { <i>x</i> }")]
    [Arguments("w29_receiverless_result_passed_on", "@(await Model.Get(DisplayAsync(y)))")]
    [Arguments("w30_receiverless_out_argument", "@Stash(out var w)")]
    [Arguments("w31_receiverless_method_group_argument", "@Stash(Stars)")]
    [Arguments("w32_chained_method_group_argument", "@Stash(x).Run(Stars)")]
    [Arguments("w33_delegate_creation_argument", "@Model.Keep(new Action(Stars))")]
    [Arguments("w34_method_group_argument", "@Model.Keep(Stars)")]
    [Arguments("w35_named_method_group_argument", "@Stash(x: Stars)")]
    [Arguments("w36_conditional_method_group_argument", "@Model.Keep(c ? Stars : null)")]
    [Arguments("w37_method_group_in_attribute", "<i title=\"@Model.Keep(Stars)\">t</i>")]
    [Arguments("w38_method_group_stored_in_local", "@{ Action a = Stars; }\n@Model.Keep(a)")]
    [Arguments("w39_method_group_assigned", "@{ Action a = null; a = Stars; }\n@Model.Keep(a)")]
    [Arguments("w40_method_group_argument_in_code", "@{ Model.Keep(Stars); }")]
    [Arguments(
        "w41_method_group_in_conditional_local",
        "@{ var a = c ? (Action)Stars : null; }\n@Model.Keep(a)"
    )]
    [Arguments(
        "w42_method_group_in_tag_helper_attribute",
        "@{ Action a = Stars; }\n<partial name=\"p\" model=\"a\" />"
    )]
    [Arguments("w43_coalesce_method_group", "@{ Action a = null; Model.Keep(a ?? Stars); }")]
    [Arguments(
        "w44_coalesce_method_group_local",
        "@{ Action a = null; var b = a ?? Stars; }\n@Model.Keep(b)"
    )]
    [Arguments("w45_delegate_add_method_group", "@{ Action a = null; Model.Keep(a + Stars); }")]
    [Arguments(
        "w46_delegate_subtract_method_group",
        "@{ Action a = null; Model.Keep(a - Stars); }"
    )]
    [Arguments("w47_generic_method_group", "@{ Model.Keep(new Action(Stars<int>)); }")]
    [Arguments("w48_generic_method_group_local", "@{ Action a = Stars<int>; }\n@Model.Keep(a)")]
    [Arguments(
        "w49_generic_method_group_in_tag_helper_attribute",
        "<partial name=\"p\" model=\"new Action(Stars<int>)\" />"
    )]
    public async Task Whitespace_change_after_lambda_or_call_the_gate_cannot_follow_is_detected(
        string name,
        string code
    ) =>
        await Assert
            .That(
                Compare(
                    $"<div>\n<p>a</p>\n{code}\n@{{ var q = 1; }}\n<span>b</span>\n</div>\n",
                    $"<div>\n<p>a</p>\n{code}\n@{{ var q = 1; }}\n    <span>b</span>\n</div>\n",
                    isComponent: false
                )
            )
            .IsNotNull()
            .Because(name);

    // Real-app repro (OrchardCore NotificationsAdminList): the boundary after the if and the comment is far from the
    // tag helper elsewhere in the view. Each tag helper element is one unit of unknown output.
    // The view's own code writing markup the text scan cannot see, before the boundary: here it opens a pre, so the
    // whitespace at the boundary renders as written.
    [Test]
    [Arguments("user_write_literal", "@{ WriteLiteral(\"<pre>\"); }")]
    [Arguments("user_write_literal_of_local", "@{ var s = \"<pre>\"; WriteLiteral(s); }")]
    [Arguments("user_write_literal_concatenated", "@{ WriteLiteral(\"<pr\" + \"e>\"); }")]
    [Arguments(
        "user_begin_write_attribute",
        "@{ BeginWriteAttribute(\"x\", \"<pre \", 0, \">\", 0, 0); EndWriteAttribute(); }"
    )]
    public async Task Markup_written_by_the_views_own_code_disables_the_boundary_rule(
        string name,
        string code
    ) =>
        await Assert
            .That(
                Compare(
                    "@model Foo\n" + code + "\n" + BoundaryOriginal,
                    "@model Foo\n" + code + "\n" + BoundaryFormatted,
                    isComponent: false
                )
            )
            .IsNotNull()
            .Because(name);

    private const string BoundaryOriginal =
        "<div>\n@if (x)\n{\n<p>a</p>\n}\n\n@* c *@\n<b>t</b>\n</div>\n";
    private const string BoundaryFormatted =
        "<div>\n@if (x)\n{\n<p>a</p>\n}\n\n    @* c *@\n    <b>t</b>\n</div>\n";

    [Test]
    [Arguments("script_url_resolution", "<script src=\"~/a.js\"></script>\n")]
    [Arguments(
        "script_tag_helper",
        "<script type=\"module\" src=\"~/a.js\" asp-append-version=\"true\"></script>\n"
    )]
    [Arguments("anchor", "<a asp-action=\"x\">l</a>\n")]
    [Arguments(
        "anchor_with_dynamic_values",
        "@{ var c = \"x\"; }\n<a asp-action=\"x\" asp-route-id=\"@c\" class=\"b @c\" title=\"@Html.Raw(c)\" disabled>t</a>\n"
    )]
    [Arguments("form", "<form method=\"post\">\n<p>a</p>\n</form>\n")]
    [Arguments("input_for", "<input asp-for=\"Name\" />\n<input asp-for=\"Items[0].Name\" />\n")]
    [Arguments(
        "input_for_in_loop",
        "@for (var i = 0; i < 2; i++)\n{\n<input asp-for=\"Items[i].Name\" />\n}\n"
    )]
    [Arguments(
        "nested",
        "<environment include=\"Development\">\n<script src=\"~/x.js\"></script>\n</environment>\n"
    )]
    [Arguments(
        "dynamic_url",
        "@{ var u = \"y\"; }\n<img src=\"~/@u\" />\n<img src=\"~/@(Url.Content(u))\" />\n"
    )]
    [Arguments("in_branch", "@if (y)\n{\n<a asp-action=\"x\">l</a>\n}\n")]
    [Arguments("in_switch", "@switch (y)\n{\ncase 1:\n<a asp-action=\"x\">l</a>\nbreak;\n}\n")]
    [Arguments(
        "non_string_property",
        "@{ var m = 1; }\n<partial name=\"p\" model=\"m\" />\n<cache expires-after=\"@TimeSpan.FromMinutes(1)\">c</cache>\n"
    )]
    [Arguments(
        "model_expression_on_model",
        "<input asp-for=\"@Model.Name\" />\n<input asp-for=\"@Model\" />\n<input asp-for=\"@(Model.Items[0].Name)\" />\n"
    )]
    [Arguments(
        "model_property",
        "<partial name=\"p\" model=\"Model\" />\n<partial name=\"p\" model=\"@Model\" />\n<partial name=\"p\" model=\"(Model)\" />\n"
    )]
    [Arguments(
        "option_without_value",
        "<select asp-for=\"Name\">\n<option>a  b</option>\n<option>@Model.Name</option>\n</select>\n"
    )]
    [Arguments(
        "inline_script",
        "<script src=\"~/a.js\">\n  var a = 1;\n</script>\n<script asp-append-version=\"true\" src=\"~/b.js\">var b = @Model.B;</script>\n"
    )]
    [Arguments("textarea", "<textarea asp-for=\"Name\">\n  x\n</textarea>\n")]
    [Arguments(
        "in_pre",
        "<pre><a asp-action=\"x\">l</a>\n  <a asp-action=\"y\">@Model.Name</a></pre>\n"
    )]
    [Arguments(
        "raw_text_script",
        "<script asp-append-version=\"true\" src=\"~/a.js\">if (a < b && c<d) { x = \"@Model.X\"; }</script>\n"
    )]
    [Arguments("raw_text_textarea", "<textarea asp-for=\"Name\">a < b <i>c @Model.X</textarea>\n")]
    [Arguments(
        "enum_select_list",
        "<select asp-for=\"Name\" asp-items=\"Html.GetEnumSelectList<Bar>()\"></select>\n<select asp-for=\"Name\" asp-items=\"@Html.GetEnumSelectList(typeof(Bar))\"></select>\n<select asp-for=\"Name\" asp-items=\"@(Html.GetEnumSelectList<Bar>())\"></select>\n"
    )]
    public async Task Whitespace_boundary_in_view_with_tag_helper_is_free(
        string name,
        string tagHelper
    ) =>
        await Assert
            .That(
                Compare(
                    "@model Foo\n" + BoundaryOriginal + tagHelper,
                    "@model Foo\n" + BoundaryFormatted + tagHelper,
                    isComponent: false
                )
            )
            .IsNull()
            .Because(name);

    [Test]
    public async Task Whitespace_boundary_before_tag_helper_is_free() =>
        await Assert
            .That(
                Compare(
                    BoundaryOriginal.Replace("<b>", "<a asp-action=\"x\">").Replace("</b>", "</a>"),
                    BoundaryFormatted
                        .Replace("<b>", "<a asp-action=\"x\">")
                        .Replace("</b>", "</a>"),
                    isComponent: false
                )
            )
            .IsNull();

    // The unit's output is unknown: whitespace that meets other whitespace only through it stays exact. Treating the
    // unit as writing nothing would make each pair equal, though the rendering differs ("l b" against "lb", and
    // "x l" against "xl").
    [Test]
    [Arguments(
        "<p>a <a asp-action=\"x\">l</a> @{ var q = 1; } b</p>\n",
        "<p>a <a asp-action=\"x\">l</a>@{ var q = 1; }b</p>\n"
    )]
    [Arguments(
        "<p>x@{ var q = 1; } @{ var q = 1; }<a asp-action=\"x\">l</a> b</p>\n",
        "<p>x@{ var q = 1; }@{ var q = 1; }<a asp-action=\"x\">l</a> b</p>\n"
    )]
    public async Task Whitespace_meeting_other_whitespace_through_a_tag_helper_is_detected(
        string original,
        string formatted
    ) => await Assert.That(Compare(original, formatted, isComponent: false)).IsNotNull();

    // The child content of a tag helper is not analysed: the same change that is free outside a tag helper is detected.
    [Test]
    public async Task Whitespace_inside_tag_helper_content_across_code_is_detected()
    {
        await Assert
            .That(
                Compare(
                    "<i>a @{ var q = 1; } b</i>\n",
                    "<i>a @{ var q = 1; }b</i>\n",
                    isComponent: false
                )
            )
            .IsNull();
        await Assert
            .That(
                Compare(
                    "<a asp-action=\"x\">a @{ var q = 1; } b</a>\n",
                    "<a asp-action=\"x\">a @{ var q = 1; }b</a>\n",
                    isComponent: false
                )
            )
            .IsNotNull();
    }

    // Views the gate rejects (with a tag helper in them) keep the strict comparison: the boundary change is detected.
    [Test]
    [Arguments("t01_functions", "@functions { int F() => 1; }\n<a asp-action=\"x\">l</a>\n")]
    [Arguments(
        "t02_try",
        "<a asp-action=\"x\">l</a>\n@try { <i>y</i> } catch (System.Exception) { }\n"
    )]
    [Arguments("t03_impure_model_expression", "<input asp-for=\"Items[F()].Name\" />\n")]
    [Arguments("t04_model_expression_on_writer", "<input asp-for=\"@Html\" />\n")]
    [Arguments("t05_possible_method_group_property", "<partial name=\"p\" model=\"Stars\" />\n")]
    [Arguments(
        "t06_possible_method_group_argument",
        "<partial name=\"p\" model=\"Model.Keep(Stars)\" />\n"
    )]
    [Arguments("t07_this_in_attribute", "<a asp-action=\"x\" asp-route-id=\"@this.Model\">l</a>\n")]
    [Arguments("t08_writer_in_property", "<partial name=\"p\" model=\"Html.Raw(1)\" />\n")]
    [Arguments("t09_kept_writer_result", "<img src=\"~/@RenderBody()\" />\n")]
    [Arguments(
        "t10_lambda_in_attribute",
        "<partial name=\"p\" model=\"(Func<int>)(() => 1)\" />\n"
    )]
    [Arguments(
        "t11_generated_name_outside_unit",
        "<a asp-action=\"x\">l</a>\n@{ var k = __tagHelperExecutionContext; }\n"
    )]
    [Arguments(
        "t12_generated_name_in_attribute",
        "<a asp-action=\"x\" asp-route-id=\"@__tagHelperStringValueBuffer\">l</a>\n"
    )]
    [Arguments(
        "t13_tag_helper_machinery_in_attribute",
        "<a asp-action=\"x\" asp-route-id=\"@EndWriteTagHelperAttribute()\">l</a>\n"
    )]
    [Arguments("t14_return_in_content", "<a asp-action=\"x\"><pre>@{ return; }</pre></a>\n")]
    // In a script, "<!--<script>" makes the tag helper's </script> part of the script, so the rest of the document is
    // script text; in an option or a pre, <textarea> makes the rest of the document the textarea's text.
    [Arguments(
        "t15_raw_content_with_tag",
        "<script asp-append-version=\"true\" src=\"~/a.js\"><!--<script></script>\n"
    )]
    [Arguments(
        "t16_option_content_with_tag",
        "<select asp-for=\"Name\"><option><textarea></option></select>\n"
    )]
    [Arguments("t17_reflection_in_attribute", "<partial name=\"p\" model=\"Model.GetType()\" />\n")]
    [Arguments("t18_in_pre_with_tag", "<pre><a asp-action=\"x\"><textarea></a></pre>\n")]
    [Arguments("t19_model_expression_on_writer_member", "<input asp-for=\"@Output.Encoding\" />\n")]
    [Arguments("t20_model_expression_on_generic_name", "<input asp-for=\"@Model<int>.Name\" />\n")]
    [Arguments("t21_generic_model_property", "<partial name=\"p\" model=\"Model<int>\" />\n")]
    [Arguments("t22_other_property", "<partial name=\"p\" model=\"Models\" />\n")]
    // Raw text content keeps the rule only if nothing in it can leave the element's raw text state. Any end tag might
    // be the element's own (t23); a '<' at the end of a chunk is completed by the next written value (with Bang = "!--",
    // "<!--<script>" makes the script swallow its end tag, t24); an attribute written by code has literal parts that
    // are not markup chunks ("</textarea>" ends the textarea, t25); in a pre the tag helper's start tag is not known
    // to open the raw text state (t26).
    [Arguments(
        "t23_raw_text_with_end_tag",
        "<script asp-append-version=\"true\" src=\"~/a.js\">document.write(\"</b>\");</script>\n"
    )]
    [Arguments(
        "t24_raw_text_chunk_ending_in_less_than",
        "<script asp-append-version=\"true\" src=\"~/a.js\">a <@Model.Bang<script></script>\n"
    )]
    [Arguments(
        "t25_raw_text_with_code_attribute",
        "<textarea asp-for=\"Name\"><i title=\"</textarea> @Model.X\">a</textarea>\n"
    )]
    [Arguments(
        "t26_raw_text_in_pre",
        "<pre><script asp-append-version=\"true\" src=\"~/a.js\">a<b</script></pre>\n"
    )]
    // Html is the writer helper: only Html.GetEnumSelectList<T>() or (typeof(T)), as the whole property value.
    [Arguments(
        "t27_enum_select_list_passed_on",
        "<select asp-for=\"Name\" asp-items=\"Html.GetEnumSelectList<Bar>().Reverse()\"></select>\n"
    )]
    [Arguments(
        "t28_enum_select_list_with_value_argument",
        "<select asp-for=\"Name\" asp-items=\"Html.GetEnumSelectList(Model.T)\"></select>\n"
    )]
    [Arguments(
        "t29_other_html_call",
        "<select asp-for=\"Name\" asp-items=\"Html.GetSelectList<Bar>()\"></select>\n"
    )]
    [Arguments(
        "t30_enum_select_list_method_group",
        "<partial name=\"p\" model=\"Html.GetEnumSelectList<Bar>\" />\n"
    )]
    [Arguments(
        "t31_enum_select_list_on_injected_html",
        "@inject IFoo Html\n<select asp-for=\"Name\" asp-items=\"Html.GetEnumSelectList<Bar>()\"></select>\n"
    )]
    // A written '<' and a chunk starting with '/' make an end tag that ends the script early; the pre then stays open.
    [Arguments(
        "t32_raw_text_chunk_starting_with_slash",
        "<script asp-append-version=\"true\" src=\"~/a.js\">@Html.Raw(\"<\")/script><pre></script>\n"
    )]
    [Arguments(
        "t33_raw_text_chunk_starting_with_bang",
        "<script asp-append-version=\"true\" src=\"~/a.js\">@Html.Raw(\"<\")!--<script></script>\n"
    )]
    public async Task Whitespace_boundary_in_view_the_gate_rejects_with_tag_helper_is_detected(
        string name,
        string code
    ) =>
        await Assert
            .That(
                Compare(
                    "@model Foo\n" + BoundaryOriginal + code,
                    "@model Foo\n" + BoundaryFormatted + code,
                    isComponent: false
                )
            )
            .IsNotNull()
            .Because(name);

    // A unit whose statements do not all have a known generated shape is rejected.
    [Test]
    public async Task Tag_helper_unit_with_unknown_statement_is_rejected()
    {
        const string tagHelper = "<a asp-action=\"x\">l</a>\n";
        static List<string> Canonical(string source, bool edit)
        {
            var generated = RazorCompiler.Generate(source, isComponent: false);
            var marker = generated.IndexOf("CreateTagHelper<", StringComparison.Ordinal);
            var end = generated.IndexOf(';', marker) + 1;
            return EmittedCode.Canonicalize(
                edit ? generated.Insert(end, " Model.Run();") : generated
            );
        }

        await Assert
            .That(
                EmittedCode.Compare(
                    Canonical(BoundaryOriginal + tagHelper, edit: false),
                    Canonical(BoundaryFormatted + tagHelper, edit: false)
                )
            )
            .IsNull();
        await Assert
            .That(
                EmittedCode.Compare(
                    Canonical(BoundaryOriginal + tagHelper, edit: true),
                    Canonical(BoundaryFormatted + tagHelper, edit: true)
                )
            )
            .IsNotNull();
    }

    /// <summary>Compares the boundary change with a tag helper appended, after <paramref name="edit"/> rewrites the generated code.</summary>
    private static string? CompareEdited(string tagHelper, Func<string, string> edit)
    {
        static List<string> Canonical(string source, Func<string, string> edit) =>
            EmittedCode.Canonicalize(edit(RazorCompiler.Generate(source, isComponent: false)));
        return EmittedCode.Compare(
            Canonical(BoundaryOriginal + tagHelper, edit),
            Canonical(BoundaryFormatted + tagHelper, edit)
        );
    }

    // The end tag of a plaintext element does not end it in HTML: everything after it is its text. No MVC tag helper
    // targets plaintext, so the generated code of a textarea is renamed.
    [Test]
    public async Task Tag_helper_plaintext_without_markup_content_is_rejected()
    {
        const string tagHelper = "<textarea asp-for=\"Name\">@Model.Name</textarea>\n";
        await Assert.That(CompareEdited(tagHelper, code => code)).IsNull();
        await Assert
            .That(
                CompareEdited(tagHelper, code =>
                    code.Replace(
                        "Begin(\"textarea\"",
                        "Begin(\"plaintext\"",
                        StringComparison.Ordinal
                    )
                )
            )
            .IsNotNull();
    }

    [Test]
    public async Task Tag_helper_plaintext_with_opaque_content_is_rejected()
    {
        const string tagHelper = "<textarea asp-for=\"Name\">x</textarea>\n";
        await Assert.That(CompareEdited(tagHelper, code => code)).IsNull();
        await Assert
            .That(
                CompareEdited(tagHelper, code =>
                    code.Replace(
                        "Begin(\"textarea\"",
                        "Begin(\"plaintext\"",
                        StringComparison.Ordinal
                    )
                )
            )
            .IsNotNull();
    }

    // A unit with opaque content must be in plain text or in a raw element at both ends: in an attribute value (made
    // here by editing the generated code) the content is read as part of the value.
    [Test]
    public async Task Tag_helper_unit_with_opaque_content_in_attribute_value_is_rejected()
    {
        const string tagHelper = "<a asp-action=\"x\">l</a>\n";
        await Assert.That(CompareEdited(tagHelper, code => code)).IsNull();
        await Assert
            .That(
                CompareEdited(tagHelper, code =>
                    code.Replace(
                            "__tagHelperExecutionContext = __tagHelperScopeManager.Begin(",
                            "WriteLiteral(\"<i title=\\\"\"); __tagHelperExecutionContext = __tagHelperScopeManager.Begin(",
                            StringComparison.Ordinal
                        )
                        .Replace(
                            "__tagHelperScopeManager.End();",
                            "__tagHelperScopeManager.End(); WriteLiteral(\"\\\">\");",
                            StringComparison.Ordinal
                        )
                )
            )
            .IsNotNull();
    }

    // Bare Model is the model property, not a possible method group, outside tag helpers too; Model<T> is not.
    [Test]
    public async Task Whitespace_boundary_after_model_property_value_is_free() =>
        await Assert
            .That(
                Compare(
                    "@model Foo\n@{ object m = Model; m = (Model); }\n" + BoundaryOriginal,
                    "@model Foo\n@{ object m = Model; m = (Model); }\n" + BoundaryFormatted,
                    isComponent: false
                )
            )
            .IsNull();

    [Test]
    [Arguments("@{ Action a = Model<int>; }\n@Model.Keep(a)")]
    [Arguments("@{ Action a = Models; }\n@Model.Keep(a)")]
    public async Task Whitespace_boundary_after_name_like_model_property_is_detected(string code) =>
        await Assert
            .That(
                Compare(
                    "@model Foo\n" + code + "\n" + BoundaryOriginal,
                    "@model Foo\n" + code + "\n" + BoundaryFormatted,
                    isComponent: false
                )
            )
            .IsNotNull();
}
