using Razorpier.Core.Syntax;

namespace Razorpier.Tests.Syntax;

public class CSharpScannerTests
{
    [Test]
    public async Task Skips_nested_brackets()
    {
        const string s = "(a[b]{c})rest";
        await Assert.That(CSharpScanner.SkipBalanced(s, 0)).IsEqualTo(9);
    }

    [Test]
    public async Task Ignores_brackets_inside_strings_and_chars()
    {
        const string s = "(\")\" + ')' + @\"(\"\")\")x";
        await Assert.That(CSharpScanner.SkipBalanced(s, 0)).IsEqualTo(s.Length - 1);
    }

    [Test]
    public async Task Understands_interpolation_holes()
    {
        const string s = "($\"{(a ? \"}\" : \"{\")}\")x";
        await Assert.That(CSharpScanner.SkipBalanced(s, 0)).IsEqualTo(s.Length - 1);
    }

    [Test]
    public async Task Understands_raw_strings()
    {
        const string s = "(\"\"\"a ) b\"\"\")x";
        await Assert.That(CSharpScanner.SkipBalanced(s, 0)).IsEqualTo(s.Length - 1);
    }

    [Test]
    public async Task Ignores_brackets_in_comments()
    {
        const string s = "(a // )\n /* ) */ b)x";
        await Assert.That(CSharpScanner.SkipBalanced(s, 0)).IsEqualTo(s.Length - 1);
    }

    [Test]
    public async Task Lone_apostrophe_is_not_a_char_literal()
    {
        const string s = "(Don't)x";
        await Assert.That(CSharpScanner.SkipBalanced(s, 0)).IsEqualTo(7);
    }

    [Test]
    public async Task Unbalanced_returns_minus_one()
    {
        await Assert.That(CSharpScanner.SkipBalanced("(a", 0)).IsEqualTo(-1);
        await Assert.That(CSharpScanner.SkipBalanced("(]", 0)).IsEqualTo(-1);
        await Assert.That(CSharpScanner.SkipBalanced("(\"abc", 0)).IsEqualTo(-1);
    }

    [Test]
    [Arguments("@Model.Name</p>", 11)]
    [Arguments("@Items[0].Title(\"x\") rest", 20)]
    [Arguments("@user?.Name.", 11)]
    [Arguments("@await LoadAsync()<", 18)]
    [Arguments("@x!.Y", 5)]
    [Arguments("@Title!", 6)]
    [Arguments("@ x", 1)]
    public async Task Scans_implicit_expressions(string source, int expectedEnd) =>
        await Assert.That(CSharpScanner.ScanImplicitExpression(source, 0)).IsEqualTo(expectedEnd);

    [Test]
    public async Task Classifies_elements()
    {
        await Assert.That(HtmlElements.IsVoid("br")).IsTrue();
        await Assert.That(HtmlElements.IsVoid("BR")).IsTrue();
        await Assert.That(HtmlElements.IsVoid("Br")).IsFalse();
        await Assert.That(HtmlElements.IsRawText("script")).IsTrue();
        await Assert.That(HtmlElements.IsBlock("span")).IsFalse();
        await Assert.That(HtmlElements.IsBlock("my-widget")).IsFalse();
        await Assert.That(HtmlElements.IsBlock("del")).IsFalse();
        await Assert.That(HtmlElements.IsBlock("text")).IsFalse();
        await Assert.That(HtmlElements.IsBlock("script")).IsFalse();
        await Assert.That(HtmlElements.IsBlock("div")).IsTrue();
        await Assert.That(HtmlElements.IsBlock("TD")).IsTrue();
        await Assert.That(HtmlElements.IsBlock("Counter")).IsFalse();
        await Assert.That(HtmlElements.IsBlock("Table")).IsFalse();
        await Assert.That(HtmlElements.IsComponent("Foo.Bar")).IsTrue();
        await Assert.That(HtmlElements.IsComponent("DIV")).IsFalse();
    }
}
