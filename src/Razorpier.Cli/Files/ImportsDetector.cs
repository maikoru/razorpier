using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace Razorpier.Cli.Files;

/// <summary>
/// Finds out whether <c>Microsoft.AspNetCore.Components.Web</c> is imported for a component through an
/// <c>_Imports.razor</c> in its folder or a parent folder, up to and including the project folder.
/// </summary>
internal sealed partial class ImportsDetector
{
    private readonly ConcurrentDictionary<string, bool> _byDirectory = new(
        StringComparer.OrdinalIgnoreCase
    );

    [GeneratedRegex(@"^@using\s+Microsoft\.AspNetCore\.Components\.Web\s*;?$")]
    private static partial Regex WebUsing();

    public bool IsComponentsWebImported(string filePath)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(filePath));
        return directory is not null && Check(directory);
    }

    private bool Check(string directory)
    {
        if (_byDirectory.TryGetValue(directory, out var cached))
        {
            return cached;
        }

        var result = HasImport(directory);
        if (!result && !HasProject(directory) && Path.GetDirectoryName(directory) is { } parent)
        {
            result = Check(parent);
        }

        _byDirectory[directory] = result;
        return result;
    }

    private static bool HasImport(string directory)
    {
        try
        {
            var imports = Path.Combine(directory, "_Imports.razor");
            return File.Exists(imports)
                && File.ReadLines(imports).Any(line => WebUsing().IsMatch(line.Trim()));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool HasProject(string directory)
    {
        try
        {
            return Directory.EnumerateFiles(directory, "*.csproj").Any();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
