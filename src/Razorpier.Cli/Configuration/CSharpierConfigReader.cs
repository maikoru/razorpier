using System.Text.Json;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Razorpier.Cli.Configuration;

/// <summary>
/// Reads the <c>printWidth</c> of a CSharpier configuration file (<c>.csharpierrc</c>, JSON or YAML), so that C# blocks
/// in Razor files wrap at the width CSharpier uses for the project's .cs files.
/// </summary>
internal static class CSharpierConfigReader
{
    public static readonly string[] ConfigNames =
    [
        ".csharpierrc",
        ".csharpierrc.json",
        ".csharpierrc.yaml",
        ".csharpierrc.yml",
    ];

    private const int DefaultWidth = 100;

    private static readonly JsonDocumentOptions JsonOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>
    /// The <c>printWidth</c> in <paramref name="content"/> for the file at <paramref name="relativePath"/> (relative to
    /// the configuration file's directory, with <c>/</c> separators). As in CSharpier, the last entry of
    /// <c>overrides</c> whose <c>files</c> match it wins, with CSharpier's default (100) when it sets no
    /// <c>printWidth</c>; without a match, the top-level <c>printWidth</c>, else null. Throws when the file cannot be
    /// read as CSharpier configuration.
    /// </summary>
    public static int? PrintWidth(string content, string? relativePath = null)
    {
        var trimmed = content.TrimStart();
        if (trimmed.Length == 0)
        {
            return null;
        }

        var (width, overrides) = trimmed.StartsWith('{') ? ReadJson(content) : ReadYaml(content);
        if (relativePath is not null)
        {
            foreach (var entry in overrides)
            {
                if (
                    entry.Files.Any(glob =>
                        EditorConfigReader.GlobToRegex(glob).IsMatch(relativePath)
                    )
                )
                {
                    // A matching override replaces the options; without printWidth CSharpier uses its default.
                    width = entry.PrintWidth ?? DefaultWidth;
                }
            }
        }

        return width;
    }

    private static (int? Width, List<Override> Overrides) ReadJson(string content)
    {
        using var document = JsonDocument.Parse(content, JsonOptions);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new FormatException("The CSharpier configuration must be an object.");
        }

        int? width = null;
        var overrides = new List<Override>();
        foreach (var property in document.RootElement.EnumerateObject())
        {
            if (Is(property, "printWidth"))
            {
                width = JsonWidth(property.Value);
            }
            else if (Is(property, "overrides"))
            {
                if (property.Value.ValueKind != JsonValueKind.Array)
                {
                    throw new FormatException(
                        "overrides in the CSharpier configuration must be a list."
                    );
                }

                overrides.AddRange(property.Value.EnumerateArray().Select(JsonOverride));
            }
        }

        return (width, overrides);
    }

    private static Override JsonOverride(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new FormatException(
                "Each entry of overrides in the CSharpier configuration must be an object."
            );
        }

        IReadOnlyList<string> files = [];
        int? width = null;
        foreach (var property in element.EnumerateObject())
        {
            if (Is(property, "files"))
            {
                files = property.Value.ValueKind switch
                {
                    JsonValueKind.String => [property.Value.GetString()!],
                    JsonValueKind.Array
                        when property
                            .Value.EnumerateArray()
                            .All(item => item.ValueKind == JsonValueKind.String) => property
                        .Value.EnumerateArray()
                        .Select(item => item.GetString()!)
                        .ToList(),
                    _ => throw new FormatException(
                        "files in CSharpier overrides must be a pattern or a list of patterns."
                    ),
                };
            }
            else if (Is(property, "printWidth"))
            {
                width = JsonWidth(property.Value);
            }
        }

        return new Override(files, width);
    }

    private static int JsonWidth(JsonElement value) =>
        value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var width)
            ? Validate(width)
            : throw new FormatException(
                "printWidth in the CSharpier configuration must be a number."
            );

    private static bool Is(JsonProperty property, string name) =>
        property.Name.Equals(name, StringComparison.OrdinalIgnoreCase);

    private static (int? Width, List<Override> Overrides) ReadYaml(string content)
    {
        var deserializer = new DeserializerBuilder()
            .WithNamingConvention(CamelCaseNamingConvention.Instance)
            .IgnoreUnmatchedProperties()
            .Build();
        var config = deserializer.Deserialize<YamlConfig?>(content);
        if (config is null)
        {
            return (null, []);
        }

        var overrides = (config.Overrides ?? [])
            .Select(entry => new Override(
                entry.Files switch
                {
                    null => [],
                    string pattern => [pattern],
                    List<object> patterns when patterns.All(item => item is string) => patterns
                        .Cast<string>()
                        .ToList(),
                    _ => throw new FormatException(
                        "files in CSharpier overrides must be a pattern or a list of patterns."
                    ),
                },
                entry.PrintWidth is { } width ? Validate(width) : null
            ))
            .ToList();
        return (config.PrintWidth is { } top ? Validate(top) : null, overrides);
    }

    private static int Validate(int width) =>
        width > 0 ? width : throw new FormatException("printWidth must be at least 1.");

    private sealed record Override(IReadOnlyList<string> Files, int? PrintWidth);

    private sealed class YamlConfig
    {
        public int? PrintWidth { get; set; }

        public List<YamlOverride>? Overrides { get; set; }
    }

    private sealed class YamlOverride
    {
        public object? Files { get; set; }

        public int? PrintWidth { get; set; }
    }
}
