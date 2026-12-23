using System.Diagnostics;
using System.Globalization;
using System.Text;
using Razorpier.Core;

namespace Razorpier.Benchmarks;

/// <summary>
/// <c>corpus &lt;dir&gt; [--passes N] [--summary FILE]</c>: formats every Razor file under a directory, after two
/// warm-up passes, and reports throughput and the slowest files. Each file's time is the median over the passes.
/// With <c>--summary</c> the report is also appended to FILE as Markdown (for example <c>$GITHUB_STEP_SUMMARY</c>).
/// </summary>
internal static class CorpusThroughput
{
    private const int SlowestCount = 10;
    private const int WarmUpPasses = 2;

    public static int Run(string[] args)
    {
        if (!TryParse(args, out var root, out var passes, out var summaryPath))
        {
            Console.Error.WriteLine("usage: corpus <dir> [--passes N] [--summary FILE]");
            return 2;
        }

        var files = Directory
            .EnumerateFiles(root, "*.*", SearchOption.AllDirectories)
            .Where(path => RazorFileKinds.FromPath(path) is not null)
            .Where(path =>
                !path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    .Any(part => part is "bin" or "obj")
            )
            .Order(StringComparer.Ordinal)
            .Select(path =>
                (path, code: File.ReadAllText(path), kind: RazorFileKinds.FromPath(path)!.Value)
            )
            .ToList();
        if (files.Count == 0)
        {
            Console.Error.WriteLine($"No .razor or .cshtml files under {root}.");
            return 2;
        }

        for (var warmUp = 0; warmUp < WarmUpPasses; warmUp++)
        {
            foreach (var file in files)
            {
                RazorFormatter.Format(file.code, kind: file.kind); // JIT (including tiered recompilation) and caches
            }
        }

        // Each pass covers every file, so a GC pause or other noise lands on different files in different passes
        // and the per-file median filters it out.
        var times = files.Select(_ => new double[passes]).ToArray();
        var failed = 0;
        for (var pass = 0; pass < passes; pass++)
        {
            for (var i = 0; i < files.Count; i++)
            {
                var start = Stopwatch.GetTimestamp();
                var result = RazorFormatter.Format(files[i].code, kind: files[i].kind);
                times[i][pass] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                if (pass == 0 && !result.Succeeded)
                {
                    failed++;
                }
            }
        }

        var medians = times.Select(Median).ToArray();
        var totalMs = medians.Sum();
        var totalBytes = files.Sum(file => (long)Encoding.UTF8.GetByteCount(file.code));
        var report = new StringBuilder();
        report.AppendLine(
            CultureInfo.InvariantCulture,
            $"### Razorpier throughput: {Path.GetFileName(Path.TrimEndingDirectorySeparator(root))}"
        );
        report.AppendLine();
        report.AppendLine(
            "| Files | Not formattable | Size | Total (median of passes) | Files/s | MB/s |"
        );
        report.AppendLine("| ---: | ---: | ---: | ---: | ---: | ---: |");
        report.AppendLine(
            CultureInfo.InvariantCulture,
            $"| {files.Count} | {failed} | {totalBytes / 1024.0 / 1024.0:F2} MB | {totalMs:F0} ms | {files.Count / (totalMs / 1000):F0} | {totalBytes / 1024.0 / 1024.0 / (totalMs / 1000):F2} |"
        );
        report.AppendLine();
        report.AppendLine(
            CultureInfo.InvariantCulture,
            $"Slowest {Math.Min(SlowestCount, files.Count)} files ({passes} passes):"
        );
        report.AppendLine();
        report.AppendLine("| ms | KB | File |");
        report.AppendLine("| ---: | ---: | --- |");
        foreach (
            var i in Enumerable
                .Range(0, files.Count)
                .OrderByDescending(i => medians[i])
                .Take(SlowestCount)
        )
        {
            report.AppendLine(
                CultureInfo.InvariantCulture,
                $"| {medians[i]:F1} | {Encoding.UTF8.GetByteCount(files[i].code) / 1024.0:F1} | `{Path.GetRelativePath(root, files[i].path).Replace('\\', '/')}` |"
            );
        }

        Console.Write(report);
        if (summaryPath is not null)
        {
            File.AppendAllText(summaryPath, report.AppendLine().ToString());
        }

        return 0;
    }

    private static bool TryParse(
        string[] args,
        out string root,
        out int passes,
        out string? summaryPath
    )
    {
        root = "";
        passes = 3;
        summaryPath = null;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--passes"
                    when i + 1 < args.Length
                        && int.TryParse(args[i + 1], out var value)
                        && value > 0:
                    passes = value;
                    i++;
                    break;
                case "--summary" when i + 1 < args.Length:
                    summaryPath = args[++i];
                    break;
                case var path
                    when !path.StartsWith("--", StringComparison.Ordinal) && root.Length == 0:
                    root = path;
                    break;
                default:
                    return false;
            }
        }

        return root.Length > 0 && Directory.Exists(root);
    }

    private static double Median(double[] values)
    {
        var sorted = values.Order().ToArray();
        var middle = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
    }
}
