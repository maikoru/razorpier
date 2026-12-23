using System.Runtime.CompilerServices;
using Razorpier.Core;

namespace Razorpier.Verification;

/// <summary>
/// Checks formatted Razor with the Razor compiler of the installed .NET SDK: the original and the formatted file are
/// both compiled, and the generated code must render the same (markup literals compared with whitespace normalised the
/// way HTML renders it outside whitespace-preserving elements, every other C# token exactly). Plug it into
/// <see cref="RazorFormatterOptions.Verifier"/>.
/// </summary>
/// <remarks>
/// The files are compiled on their own, with the default imports of a Blazor project (<c>_Imports.razor</c>) or an MVC
/// project (<c>_ViewImports.cshtml</c> with the MVC tag helpers). Components and tag helpers defined by the project are
/// not known, so their elements are compiled as plain markup on both sides.
/// </remarks>
public static class CompileVerifier
{
    /// <summary>Null when both versions generate equivalent code; otherwise the first difference.</summary>
    public static string? Verify(string original, string formatted, RazorFileKind kind)
    {
        SdkRazorCompiler.EnsureLoadable();
        return Compare(original, formatted, kind == RazorFileKind.Component);
    }

    // Separate from Verify (and never inlined into it) so that the Razor compiler is loaded only after EnsureLoadable.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string? Compare(string original, string formatted, bool isComponent)
    {
        var difference = EmittedCode.Compare(
            EmittedCode.Canonicalize(RazorCompiler.Generate(original, isComponent)),
            EmittedCode.Canonicalize(RazorCompiler.Generate(formatted, isComponent))
        );
        return difference is null
            ? null
            : "The Razor compiler generates different code for the formatted file. " + difference;
    }
}
