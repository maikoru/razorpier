using System.Text;
using System.Text.RegularExpressions;
using Razorpier.Core;

namespace Razorpier.Cli.Configuration;

internal static class EditorConfigReader
{
    public static IReadOnlyDictionary<string, string> GetProperties(string filePath)
    {
        var fullPath = Path.GetFullPath(filePath);
        var configFiles = new List<string>();
        var directory = Path.GetDirectoryName(fullPath);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory, ".editorconfig");
            if (File.Exists(candidate))
            {
                configFiles.Add(candidate);
                if (IsRoot(candidate))
                {
                    break;
                }
            }

            directory = Path.GetDirectoryName(directory);
        }

        var properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = configFiles.Count - 1; i >= 0; i--)
        {
            Apply(configFiles[i], fullPath, properties);
        }

        return properties;
    }

    public static RazorFormatterOptions ToOptions(IReadOnlyDictionary<string, string> properties)
    {
        var useTabs =
            properties.TryGetValue("indent_style", out var style)
            && style.Equals("tab", StringComparison.OrdinalIgnoreCase);
        var indentSize = 4;
        var hasTabWidth =
            properties.TryGetValue("tab_width", out var tabWidthText)
            && int.TryParse(
                tabWidthText,
                System.Globalization.CultureInfo.InvariantCulture,
                out var tabWidth
            )
            && tabWidth > 0;
        if (
            properties.TryGetValue("indent_size", out var sizeText)
            && int.TryParse(
                sizeText,
                System.Globalization.CultureInfo.InvariantCulture,
                out var size
            )
            && size > 0
        )
        {
            indentSize = size;
        }
        else if (hasTabWidth && (useTabs || sizeText == "tab"))
        {
            indentSize = int.Parse(
                tabWidthText!,
                System.Globalization.CultureInfo.InvariantCulture
            );
        }

        var width =
            properties.TryGetValue("max_line_length", out var maxText)
            && int.TryParse(maxText, System.Globalization.CultureInfo.InvariantCulture, out var max)
            && max > 0
                ? max
                : 100;
        var endOfLine = properties.TryGetValue("end_of_line", out var eol)
            ? eol.ToLowerInvariant() switch
            {
                "lf" => EndOfLine.LF,
                "crlf" => EndOfLine.CRLF,
                _ => EndOfLine.Auto,
            }
            : EndOfLine.Auto;

        return new RazorFormatterOptions
        {
            Width = width,
            IndentStyle = useTabs ? IndentStyle.Tabs : IndentStyle.Spaces,
            IndentSize = indentSize,
            EndOfLine = endOfLine,
        };
    }

    internal static Regex GlobToRegex(string pattern)
    {
        if (!pattern.Contains('/'))
        {
            pattern = "**/" + pattern;
        }
        else if (pattern.StartsWith('/'))
        {
            pattern = pattern[1..];
        }

        var regex = new StringBuilder("^");
        var braceDepth = 0;
        for (var i = 0; i < pattern.Length; i++)
        {
            var c = pattern[i];
            switch (c)
            {
                case '*':
                    if (i + 1 < pattern.Length && pattern[i + 1] == '*')
                    {
                        i++;
                        if (i + 1 < pattern.Length && pattern[i + 1] == '/')
                        {
                            i++;
                            regex.Append("(?:.*/)?");
                        }
                        else
                        {
                            regex.Append(".*");
                        }
                    }
                    else
                    {
                        regex.Append("[^/]*");
                    }

                    break;
                case '?':
                    regex.Append("[^/]");
                    break;
                case '{':
                    braceDepth++;
                    regex.Append("(?:");
                    break;
                case '}' when braceDepth > 0:
                    braceDepth--;
                    regex.Append(')');
                    break;
                case ',' when braceDepth > 0:
                    regex.Append('|');
                    break;
                case '[':
                    var close = pattern.IndexOf(']', i + 1);
                    if (close < 0)
                    {
                        regex.Append("\\[");
                        break;
                    }

                    var set = pattern[(i + 1)..close];
                    if (set.StartsWith('!'))
                    {
                        set = "^" + set[1..];
                    }

                    regex.Append('[').Append(set.Replace("\\", "\\\\")).Append(']');
                    i = close;
                    break;
                default:
                    regex.Append(Regex.Escape(c.ToString()));
                    break;
            }
        }

        regex.Append('$');
        try
        {
            return new Regex(regex.ToString(), RegexOptions.CultureInvariant);
        }
        catch (ArgumentException)
        {
            // Invalid section globs are tolerated and never match.
            return new Regex("(?!)");
        }
    }

    private static bool IsRoot(string configPath)
    {
        foreach (var raw in File.ReadLines(configPath))
        {
            var line = raw.Trim();
            if (line.StartsWith('['))
            {
                return false;
            }

            var equals = line.IndexOf('=');
            if (
                equals > 0
                && line[..equals].Trim().Equals("root", StringComparison.OrdinalIgnoreCase)
            )
            {
                return line[(equals + 1)..]
                    .Trim()
                    .Equals("true", StringComparison.OrdinalIgnoreCase);
            }
        }

        return false;
    }

    private static void Apply(
        string configPath,
        string filePath,
        Dictionary<string, string> properties
    )
    {
        var configDirectory = Path.GetDirectoryName(configPath)!;
        var relativePath = Path.GetRelativePath(configDirectory, filePath).Replace('\\', '/');
        var inSection = false;
        var sectionMatches = false;
        foreach (var raw in File.ReadLines(configPath))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] is '#' or ';')
            {
                continue;
            }

            if (line[0] == '[' && line[^1] == ']')
            {
                inSection = true;
                sectionMatches = GlobToRegex(line[1..^1]).IsMatch(relativePath);
                continue;
            }

            if (!inSection || !sectionMatches)
            {
                continue;
            }

            var equals = line.IndexOf('=');
            if (equals > 0)
            {
                properties[line[..equals].Trim()] = line[(equals + 1)..].Trim();
            }
        }
    }
}
