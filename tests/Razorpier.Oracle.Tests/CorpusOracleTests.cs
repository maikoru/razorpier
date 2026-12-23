using Razorpier.Core;
using Razorpier.Verification;

namespace Razorpier.Oracle.Tests;

/// <summary>Opt-in: set RAZORPIER_CORPUS to a directory of Razor files.</summary>
public class CorpusOracleTests
{
    [Test]
    public async Task Formatted_corpus_files_compile_to_equivalent_code()
    {
        var root = Environment.GetEnvironmentVariable("RAZORPIER_CORPUS");
        if (string.IsNullOrEmpty(root))
        {
            return;
        }

        var failures = new List<string>();
        foreach (var path in Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories))
        {
            if (RazorFileKinds.FromPath(path) is not { } kind)
            {
                continue;
            }

            try
            {
                var input = File.ReadAllText(path).Replace("\r\n", "\n");
                var result = RazorFormatter.Format(input, kind: kind);
                if (!result.Succeeded)
                {
                    continue; // files Razorpier leaves unchanged cannot change rendering
                }

                var isComponent = kind == RazorFileKind.Component;
                var difference = EmittedCode.Compare(
                    EmittedCode.Canonicalize(RazorCompiler.Generate(input, isComponent)),
                    EmittedCode.Canonicalize(RazorCompiler.Generate(result.Code, isComponent))
                );
                if (difference is not null)
                {
                    failures.Add($"{path}: {difference}");
                }
            }
            catch (Exception exception)
            {
                failures.Add($"{path}: {exception.Message}");
            }
        }

        await Assert.That(failures).IsEmpty();
    }
}
