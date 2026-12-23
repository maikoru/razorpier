using Razorpier.Verification;

namespace Razorpier.Oracle.Tests;

/// <summary>
/// Documents which forms of "importing Microsoft.AspNetCore.Components.Web" make the Razor compiler resolve
/// <c>@onclick</c> as a directive attribute (an EventCallback) instead of plain markup. Razorpier's
/// <c>ComponentsWebImported</c> detection must match this. Generated without the default _Imports.razor.
/// </summary>
public class ComponentsWebImportTests
{
    private const string Button = "<button @onclick=\"Go\">x</button>\n";
    private const string Code = "@code { void Go() {} }\n";

    private static bool ResolvesOnClick(string source)
    {
        var generated = RazorCompiler.Generate(
            source,
            isComponent: true,
            withDefaultImports: false
        );
        return generated.Contains("EventCallback.Factory.Create", StringComparison.Ordinal);
    }

    [Test]
    public async Task Without_any_import_onclick_is_markup() =>
        await Assert.That(ResolvesOnClick(Button + Code)).IsFalse();

    [Test]
    [Arguments("@using Microsoft.AspNetCore.Components.Web\n" + Button + Code)]
    [Arguments(Button + "@using Microsoft.AspNetCore.Components.Web\n" + Code)]
    [Arguments(Button + "<div>\n@using Microsoft.AspNetCore.Components.Web\n</div>\n" + Code)]
    [Arguments(
        "@if (true)\n{\n<div>\n@using Microsoft.AspNetCore.Components.Web\n</div>\n}\n"
            + Button
            + Code
    )]
    [Arguments("@{\n@using Microsoft.AspNetCore.Components.Web\n}\n" + Button + Code)]
    public async Task A_using_directive_anywhere_in_the_file_imports_it(string source) =>
        await Assert.That(ResolvesOnClick(source)).IsTrue();

    [Test]
    [Arguments("@{ using Microsoft.AspNetCore.Components.Web; }\n" + Button + Code)]
    [Arguments(Button + "@code { using Microsoft.AspNetCore.Components.Web;\n void Go() {} }\n")]
    [Arguments("@using Microsoft.AspNetCore.Components.Web.Virtualization\n" + Button + Code)]
    public async Task A_csharp_using_statement_or_another_namespace_does_not(string source) =>
        await Assert.That(ResolvesOnClick(source)).IsFalse();
}
