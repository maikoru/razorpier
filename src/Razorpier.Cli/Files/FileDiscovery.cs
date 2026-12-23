using Razorpier.Core;

namespace Razorpier.Cli.Files;

internal static class FileDiscovery
{
    private static readonly HashSet<string> SkippedDirectories = new(
        StringComparer.OrdinalIgnoreCase
    )
    {
        "bin",
        "obj",
        ".git",
        "node_modules",
    };

    public static IEnumerable<string> Find(IEnumerable<string> paths, IgnoreMatcher ignore)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths)
        {
            var fullPath = Path.GetFullPath(path);
            IEnumerable<string> candidates =
                File.Exists(fullPath) ? [fullPath]
                : Directory.Exists(fullPath) ? Walk(fullPath)
                : throw new FileNotFoundException("Path not found.", path);

            foreach (var file in candidates)
            {
                if (
                    RazorFileKinds.FromPath(file) is not null
                    && !ignore.IsIgnored(file)
                    && seen.Add(file)
                )
                {
                    yield return file;
                }
            }
        }
    }

    private static IEnumerable<string> Walk(string directory)
    {
        foreach (var file in Directory.EnumerateFiles(directory))
        {
            yield return file;
        }

        foreach (var subdirectory in Directory.EnumerateDirectories(directory))
        {
            if (SkippedDirectories.Contains(Path.GetFileName(subdirectory)))
            {
                continue;
            }

            foreach (var file in Walk(subdirectory))
            {
                yield return file;
            }
        }
    }
}
