using Razorpier.Core;

namespace Razorpier.Tests;

public class SampleTests
{
    private static string Root => Path.Combine(AppContext.BaseDirectory, "Samples");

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
    public async Task Formats_sample_to_expected(string sample)
    {
        var (input, expected, kind) = Load(sample);
        var result = RazorFormatter.Format(input, kind: kind);
        await Assert.That(result.Errors).IsEmpty();
        await Assert.That(result.Code).IsEqualTo(expected);
    }

    [Test]
    [MethodDataSource(nameof(Samples))]
    public async Task Expected_output_is_stable(string sample)
    {
        var (_, expected, kind) = Load(sample);
        var result = RazorFormatter.Format(expected, kind: kind);
        await Assert.That(result.Errors).IsEmpty();
        await Assert.That(result.Code).IsEqualTo(expected);
    }

    internal static (string Input, string Expected, RazorFileKind Kind) Load(string sample)
    {
        var path = Path.Combine(Root, sample);
        var extension = Path.GetExtension(path);
        var expectedPath = Path.ChangeExtension(path, null) + ".expected" + extension;
        var input = File.ReadAllText(path).Replace("\r\n", "\n");
        var expected = File.Exists(expectedPath)
            ? File.ReadAllText(expectedPath).Replace("\r\n", "\n")
            : input;
        return (input, expected, RazorFileKinds.FromPath(path)!.Value);
    }
}
