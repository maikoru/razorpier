using System.Text.Json;
using Razorpier.Core;
using Razorpier.Verification;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;
using CoreEndOfLine = Razorpier.Core.EndOfLine;

namespace Razorpier.Cli.Configuration;

internal sealed class RazorpierConfig
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public int? PrintWidth { get; set; }
    public bool? UseTabs { get; set; }
    public int? IndentSize { get; set; }
    public string? EndOfLine { get; set; }
    public List<string>? PreserveContent { get; set; }
    public List<string>? PreserveClasses { get; set; }
    public bool? KeepInlineText { get; set; }
    public bool? VerifyCompile { get; set; }

    public static RazorpierConfig Parse(string content)
    {
        var trimmed = content.TrimStart();
        if (trimmed.Length == 0)
        {
            return new RazorpierConfig();
        }

        if (trimmed.StartsWith('{'))
        {
            return JsonSerializer.Deserialize<RazorpierConfig>(content, JsonOptions)
                ?? new RazorpierConfig();
        }

        var deserializer = new DeserializerBuilder()
            .WithNamingConvention(CamelCaseNamingConvention.Instance)
            .IgnoreUnmatchedProperties()
            .Build();
        return deserializer.Deserialize<RazorpierConfig?>(content) ?? new RazorpierConfig();
    }

    public RazorFormatterOptions ToOptions() =>
        new()
        {
            PreserveContentElements = ValidateNames(
                PreserveContent,
                "preserveContent must be an array of element names."
            ),
            PreserveContentClasses = ValidateNames(
                PreserveClasses,
                "preserveClasses must be an array of class names or patterns."
            ),
            KeepInlineText = KeepInlineText == true,
            Verifier = VerifyCompile == true ? CompileVerifier.Verify : null,
            Width = PrintWidth is > 0 ? PrintWidth.Value : 100,
            IndentStyle = UseTabs == true ? IndentStyle.Tabs : IndentStyle.Spaces,
            IndentSize = IndentSize is > 0 ? IndentSize.Value : 4,
            EndOfLine = EndOfLine?.ToLowerInvariant() switch
            {
                "lf" => CoreEndOfLine.LF,
                "crlf" => CoreEndOfLine.CRLF,
                _ => CoreEndOfLine.Auto,
            },
        };

    private static string[] ValidateNames(List<string>? names, string error)
    {
        if (names is null)
        {
            return [];
        }

        var trimmed = names.Select(name => name?.Trim() ?? "").ToList();
        if (trimmed.Any(name => name.Length == 0 || name.Any(char.IsWhiteSpace)))
        {
            throw new FormatException(error);
        }

        return [.. trimmed];
    }
}
