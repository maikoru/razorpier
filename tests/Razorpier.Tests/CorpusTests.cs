using Razorpier.Core;

namespace Razorpier.Tests;

public class CorpusTests
{
    [Test]
    public async Task Corpus_formats_without_errors_and_idempotently()
    {
        var root = Environment.GetEnvironmentVariable("RAZORPIER_CORPUS");
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
        {
            return;
        }

        var failures = new List<string>();
        var files = Directory
            .EnumerateFiles(root, "*.*", SearchOption.AllDirectories)
            .Where(file => RazorFileKinds.FromPath(file) is not null)
            .Where(file =>
                !file.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj")
            );

        foreach (var file in files)
        {
            var kind = RazorFileKinds.FromPath(file)!.Value;
            var first = RazorFormatter.Format(File.ReadAllText(file), kind: kind);
            if (!first.Succeeded)
            {
                failures.Add($"{file}: {first.Errors[0]}");
                continue;
            }

            var second = RazorFormatter.Format(first.Code, kind: kind);
            if (!second.Succeeded || second.Code != first.Code)
            {
                failures.Add($"{file}: output is not stable");
            }
        }

        await Assert.That(failures).IsEmpty();
    }
}
