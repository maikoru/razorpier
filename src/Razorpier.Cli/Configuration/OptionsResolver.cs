using System.Collections.Concurrent;
using Razorpier.Core;

namespace Razorpier.Cli.Configuration;

internal sealed class ConfigurationException(string configPath, string message) : Exception(message)
{
    public string ConfigPath { get; } = configPath;
}

internal sealed class OptionsResolver
{
    private static readonly string[] ConfigNames =
    [
        ".razorpierrc",
        ".razorpierrc.json",
        ".razorpierrc.yaml",
        ".razorpierrc.yml",
    ];

    private readonly ConcurrentDictionary<string, string?> _configByDirectory = new(
        StringComparer.OrdinalIgnoreCase
    );
    private readonly ConcurrentDictionary<string, string?> _csharpierConfigByDirectory = new(
        StringComparer.OrdinalIgnoreCase
    );
    private readonly ConcurrentDictionary<string, Lazy<string>> _csharpierContentByConfig = new(
        StringComparer.OrdinalIgnoreCase
    );
    private readonly ConcurrentDictionary<string, Lazy<RazorFormatterOptions>> _optionsByConfig =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly RazorFormatterOptions? _explicitOptions;

    public OptionsResolver(string? configPath)
    {
        if (configPath is not null)
        {
            _explicitOptions = Load(configPath);
        }
    }

    /// <summary>
    /// The options for <paramref name="filePath"/>: from the explicit configuration file, the nearest
    /// <c>.razorpierrc</c> or <c>.editorconfig</c>, with <see cref="RazorFormatterOptions.CSharpWidth"/> from
    /// CSharpier's configuration (see <see cref="CSharpWidth"/>).
    /// </summary>
    public RazorFormatterOptions Resolve(string filePath)
    {
        var fullPath = Path.GetFullPath(filePath);
        var options = ResolveRazorpier(fullPath);
        var width = CSharpWidth(fullPath);
        return width is null || width == options.CSharpWidth
            ? options
            : options with
            {
                CSharpWidth = width,
            };
    }

    /// <summary>
    /// The width CSharpier would use for a .cs file next to <paramref name="fullPath"/>, so C# in the Razor file wraps
    /// like the project's .cs files. As in CSharpier, the nearest <c>.csharpierrc</c> wins (its <c>printWidth</c>, or
    /// that of the last matching entry of <c>overrides</c>), even over a closer <c>.editorconfig</c>; without one, the
    /// <c>max_line_length</c> that <c>.editorconfig</c> sets for the .cs file. Null when neither sets a width.
    /// </summary>
    private int? CSharpWidth(string fullPath)
    {
        var csPath = Path.ChangeExtension(fullPath, ".cs");
        if (
            FindConfig(
                _csharpierConfigByDirectory,
                CSharpierConfigReader.ConfigNames,
                Path.GetDirectoryName(fullPath)
            ) is
            { } csharpierConfig
        )
        {
            return LoadCSharpWidth(csharpierConfig, csPath);
        }

        return
            EditorConfigReader.GetProperties(csPath).TryGetValue("max_line_length", out var text)
            && int.TryParse(text, System.Globalization.CultureInfo.InvariantCulture, out var width)
            && width > 0
            ? width
            : null;
    }

    private RazorFormatterOptions ResolveRazorpier(string fullPath)
    {
        if (_explicitOptions is not null)
        {
            return _explicitOptions;
        }

        var configFile = FindConfig(
            _configByDirectory,
            ConfigNames,
            Path.GetDirectoryName(fullPath)
        );
        if (configFile is not null)
        {
            return _optionsByConfig
                .GetOrAdd(configFile, f => new Lazy<RazorFormatterOptions>(() => Load(f)))
                .Value;
        }

        return EditorConfigReader.ToOptions(EditorConfigReader.GetProperties(fullPath));
    }

    private int? LoadCSharpWidth(string configPath, string csPath)
    {
        try
        {
            var content = _csharpierContentByConfig
                .GetOrAdd(configPath, f => new Lazy<string>(() => File.ReadAllText(f)))
                .Value;
            var relativePath = Path.GetRelativePath(Path.GetDirectoryName(configPath)!, csPath)
                .Replace('\\', '/');
            return CSharpierConfigReader.PrintWidth(content, relativePath);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw new ConfigurationException(configPath, exception.Message);
        }
    }

    private static RazorFormatterOptions Load(string configPath)
    {
        try
        {
            return RazorpierConfig.Parse(File.ReadAllText(configPath)).ToOptions();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw new ConfigurationException(configPath, exception.Message);
        }
    }

    private static string? FindConfig(
        ConcurrentDictionary<string, string?> cache,
        string[] names,
        string? directory
    )
    {
        if (directory is null)
        {
            return null;
        }

        return cache.GetOrAdd(directory, d =>
        {
            foreach (var name in names)
            {
                var candidate = Path.Combine(d, name);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }

            return FindConfig(cache, names, Path.GetDirectoryName(d));
        });
    }
}
