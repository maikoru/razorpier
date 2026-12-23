using Razorpier.Core;
using Razorpier.Verification;

namespace Razorpier.Oracle.Tests;

public class SampleOracleTests
{
    private static string Root => Path.Combine(AppContext.BaseDirectory, "Samples");

    /// <summary>Sample inputs (views and components; components compile with the Blazor component tag helpers).</summary>
    public static IEnumerable<string> Samples() =>
        Directory
            .EnumerateFiles(Root, "*.*", SearchOption.AllDirectories)
            .Where(path => RazorFileKinds.FromPath(path) is not null)
            .Where(path =>
                !Path.GetFileNameWithoutExtension(path)
                    .EndsWith(".expected", StringComparison.Ordinal)
            )
            .Select(path => Path.GetRelativePath(Root, path).Replace('\\', '/'))
            .Order(StringComparer.Ordinal);

    [Test]
    public async Task Samples_are_found() => await Assert.That(Samples()).IsNotEmpty();

    [Test]
    [MethodDataSource(nameof(Samples))]
    public async Task Formatted_sample_compiles_to_equivalent_code(string sample)
    {
        var path = Path.Combine(Root, sample);
        var kind = RazorFileKinds.FromPath(path)!.Value;
        var input = File.ReadAllText(path).Replace("\r\n", "\n");
        var result = RazorFormatter.Format(input, kind: kind);
        await Assert.That(result.Errors).IsEmpty();
        var isComponent = kind == RazorFileKind.Component;
        var difference = EmittedCode.Compare(
            EmittedCode.Canonicalize(RazorCompiler.Generate(input, isComponent)),
            EmittedCode.Canonicalize(RazorCompiler.Generate(result.Code, isComponent))
        );
        await Assert.That(difference).IsNull();
    }
}
