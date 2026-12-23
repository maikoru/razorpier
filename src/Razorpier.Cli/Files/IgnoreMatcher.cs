using System.Collections.Concurrent;

namespace Razorpier.Cli.Files;

internal sealed class IgnoreMatcher
{
    private readonly ConcurrentDictionary<string, Ignore.Ignore?> _byDirectory = new(
        StringComparer.OrdinalIgnoreCase
    );

    public bool IsIgnored(string filePath)
    {
        var fullPath = Path.GetFullPath(filePath);
        var directory = Path.GetDirectoryName(fullPath);
        while (directory is not null)
        {
            var ignore = _byDirectory.GetOrAdd(directory, Load);
            if (
                ignore is not null
                && ignore.IsIgnored(Path.GetRelativePath(directory, fullPath).Replace('\\', '/'))
            )
            {
                return true;
            }

            directory = Path.GetDirectoryName(directory);
        }

        return false;
    }

    private static Ignore.Ignore? Load(string directory)
    {
        var path = Path.Combine(directory, ".razorpierignore");
        if (!File.Exists(path))
        {
            return null;
        }

        var ignore = new Ignore.Ignore();
        ignore.Add(File.ReadAllLines(path));
        return ignore;
    }
}
