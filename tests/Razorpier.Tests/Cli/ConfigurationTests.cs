using Razorpier.Cli.Configuration;
using Razorpier.Core;

namespace Razorpier.Tests.Cli;

public class ConfigurationTests
{
    [Test]
    [Arguments("*.razor", "Index.razor", true)]
    [Arguments("*.razor", "Pages/Index.razor", true)]
    [Arguments("*.{razor,cshtml}", "Views/Home.cshtml", true)]
    [Arguments("src/*.razor", "src/a.razor", true)]
    [Arguments("src/*.razor", "other/src/a.razor", false)]
    [Arguments("**.razor", "a/b/c.razor", true)]
    [Arguments("[!a]*.razor", "b.razor", true)]
    [Arguments("[!a]*.razor", "a.razor", false)]
    [Arguments("*.cs", "a.razor", false)]
    public async Task Glob_matching_follows_editorconfig_rules(
        string pattern,
        string path,
        bool expected
    ) =>
        await Assert
            .That(EditorConfigReader.GlobToRegex(pattern).IsMatch(path))
            .IsEqualTo(expected);

    [Test]
    [Arguments("[z-a]*.razor")]
    [Arguments("*.{razor,cshtml")]
    public async Task Invalid_globs_never_match_and_do_not_throw(string pattern) =>
        await Assert.That(EditorConfigReader.GlobToRegex(pattern).IsMatch("a.razor")).IsFalse();

    [Test]
    public async Task Nearest_editorconfig_wins_and_root_stops_search()
    {
        using var dir = new TempDirectory();
        dir.Write(".editorconfig", "root = true\n[*]\nindent_size = 8\nmax_line_length = 120\n");
        dir.Write("sub/.editorconfig", "[*.razor]\nindent_size = 2\n");
        var file = dir.Write("sub/a.razor", "");
        var properties = EditorConfigReader.GetProperties(file);
        await Assert.That(properties["indent_size"]).IsEqualTo("2");
        await Assert.That(properties["max_line_length"]).IsEqualTo("120");
    }

    [Test]
    public async Task Editorconfig_values_map_to_options()
    {
        var options = EditorConfigReader.ToOptions(
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["indent_style"] = "tab",
                ["tab_width"] = "3",
                ["max_line_length"] = "off",
                ["end_of_line"] = "crlf",
            }
        );
        await Assert.That(options.IndentStyle).IsEqualTo(IndentStyle.Tabs);
        await Assert.That(options.IndentSize).IsEqualTo(3);
        await Assert.That(options.Width).IsEqualTo(100);
        await Assert.That(options.EndOfLine).IsEqualTo(EndOfLine.CRLF);
    }

    [Test]
    public async Task Parses_json_with_comments_and_trailing_commas()
    {
        var config = RazorpierConfig.Parse(
            "{\n // width\n \"printWidth\": 80,\n \"useTabs\": true,\n}"
        );
        await Assert.That(config.PrintWidth).IsEqualTo(80);
        await Assert.That(config.ToOptions().IndentStyle).IsEqualTo(IndentStyle.Tabs);
    }

    [Test]
    public async Task Parses_yaml()
    {
        var config = RazorpierConfig.Parse("printWidth: 90\nendOfLine: lf\n");
        await Assert.That(config.ToOptions().Width).IsEqualTo(90);
        await Assert.That(config.ToOptions().EndOfLine).IsEqualTo(EndOfLine.LF);
    }

    [Test]
    public async Task Empty_config_gives_defaults()
    {
        var options = RazorpierConfig.Parse("").ToOptions();
        await Assert.That(options.Width).IsEqualTo(100);
        await Assert.That(options.IndentSize).IsEqualTo(4);
    }

    [Test]
    public async Task Parses_preserve_content_from_json()
    {
        var options = RazorpierConfig
            .Parse("{ \"preserveContent\": [\"admin-list\", \"My-Select\"] }")
            .ToOptions();
        await Assert
            .That(options.PreserveContentElements)
            .IsEquivalentTo(["admin-list", "My-Select"]);
    }

    [Test]
    public async Task Parses_preserve_content_from_yaml()
    {
        var options = RazorpierConfig
            .Parse("printWidth: 90\npreserveContent:\n  - admin-list\n  - my-select\n")
            .ToOptions();
        await Assert
            .That(options.PreserveContentElements)
            .IsEquivalentTo(["admin-list", "my-select"]);
    }

    [Test]
    public async Task Preserve_content_defaults_to_empty()
    {
        await Assert
            .That(
                RazorpierConfig.Parse("{ \"printWidth\": 80 }").ToOptions().PreserveContentElements
            )
            .IsEmpty();
        await Assert.That(new RazorFormatterOptions().PreserveContentElements).IsEmpty();
    }

    [Test]
    [Arguments("{ \"preserveContent\": \"admin-list\" }")]
    [Arguments("{ \"preserveContent\": [1, 2] }")]
    [Arguments("{ \"preserveContent\": [\"\"] }")]
    [Arguments("preserveContent: admin-list\n")]
    [Arguments("preserveContent:\n  - [a]\n")]
    public async Task Invalid_preserve_content_is_rejected(string content) =>
        await Assert.That(() => RazorpierConfig.Parse(content).ToOptions()).Throws<Exception>();

    [Test]
    public async Task Parses_preserve_classes()
    {
        await Assert
            .That(
                RazorpierConfig
                    .Parse("{ \"preserveClasses\": [\"whitespace-pre*\"] }")
                    .ToOptions()
                    .PreserveContentClasses
            )
            .IsEquivalentTo(["whitespace-pre*"]);
        await Assert
            .That(
                RazorpierConfig
                    .Parse("preserveClasses:\n  - whitespace-pre*\n  - '*:whitespace-pre*'\n")
                    .ToOptions()
                    .PreserveContentClasses
            )
            .IsEquivalentTo(["whitespace-pre*", "*:whitespace-pre*"]);
        await Assert
            .That(
                RazorpierConfig.Parse("{ \"printWidth\": 80 }").ToOptions().PreserveContentClasses
            )
            .IsEmpty();
    }

    [Test]
    [Arguments("{ \"printWidth\": 120 }", 120)]
    [Arguments("{\n // C#\n \"PrintWidth\": 80,\n \"useTabs\": false,\n}", 80)]
    [Arguments("printWidth: 90\nuseTabs: false\n", 90)]
    [Arguments("{ \"useTabs\": true }", null)]
    [Arguments("useTabs: true\n", null)]
    [Arguments("", null)]
    public async Task Reads_csharpier_print_width(string content, int? expected) =>
        await Assert.That(CSharpierConfigReader.PrintWidth(content)).IsEqualTo(expected);

    [Test]
    [Arguments("{ \"printWidth\": \"wide\" }")]
    [Arguments("{ \"printWidth\": 0 }")]
    [Arguments("printWidth: [1]\n")]
    [Arguments("{ \"printWidth\": ")]
    public async Task Invalid_csharpier_print_width_is_rejected(string content) =>
        await Assert.That(() => CSharpierConfigReader.PrintWidth(content)).Throws<Exception>();

    [Test]
    public async Task Nearest_csharpierrc_sets_the_csharp_width()
    {
        using var dir = new TempDirectory();
        dir.Write(".razorpierrc", "{ \"printWidth\": 100 }");
        dir.Write(".csharpierrc", "{ \"printWidth\": 120 }");
        dir.Write("sub/.csharpierrc.yaml", "printWidth: 60\n");
        dir.Write("other/.csharpierrc", "{ \"useTabs\": false }");
        var resolver = new OptionsResolver(configPath: null);

        var top = resolver.Resolve(dir.Write("a.razor", ""));
        await Assert.That(top.Width).IsEqualTo(100);
        await Assert.That(top.CSharpWidth).IsEqualTo(120);
        await Assert.That(resolver.Resolve(dir.Write("sub/b.razor", "")).CSharpWidth).IsEqualTo(60);
        await Assert.That(resolver.Resolve(dir.Write("other/c.razor", "")).CSharpWidth).IsNull();
    }

    [Test]
    [Arguments("Pages/Index.cs", 60)]
    [Arguments("Shared/Nav.cs", 70)]
    [Arguments("Other/A.cs", 120)]
    public async Task Csharpier_overrides_set_the_print_width(string relativePath, int expected)
    {
        const string json = """
            {
              "printWidth": 120,
              "overrides": [
                { "files": "Pages/*.cs", "printWidth": 80 },
                { "files": ["**/Index.cs", "Shared/*.cs"], "printWidth": 60 },
                { "files": "Shared/Nav.cs", "printWidth": 70 }
              ]
            }
            """;
        const string yaml = """
            printWidth: 120
            overrides:
              - files: Pages/*.cs
                printWidth: 80
              - files:
                  - "**/Index.cs"
                  - Shared/*.cs
                printWidth: 60
              - files: Shared/Nav.cs
                printWidth: 70
            """;
        await Assert.That(CSharpierConfigReader.PrintWidth(json, relativePath)).IsEqualTo(expected);
        await Assert.That(CSharpierConfigReader.PrintWidth(yaml, relativePath)).IsEqualTo(expected);
    }

    [Test]
    public async Task Matching_csharpier_override_without_print_width_uses_the_default()
    {
        // CSharpier 1.3: a matching override replaces the options, so its missing printWidth is 100, not the top level.
        const string json =
            "{ \"printWidth\": 40, \"overrides\": [ { \"files\": \"*.cs\", \"formatter\": \"csharp\" } ] }";
        await Assert.That(CSharpierConfigReader.PrintWidth(json, "a.cs")).IsEqualTo(100);
        await Assert.That(CSharpierConfigReader.PrintWidth(json, "a.cst")).IsEqualTo(40);
    }

    [Test]
    [Arguments("{ \"overrides\": { \"files\": \"*.cs\" } }")]
    [Arguments("{ \"overrides\": [ { \"files\": 1 } ] }")]
    [Arguments("{ \"overrides\": [ { \"files\": \"*.cs\", \"printWidth\": 0 } ] }")]
    [Arguments("overrides:\n  - files:\n      - [a]\n")]
    public async Task Invalid_csharpier_overrides_are_rejected(string content) =>
        await Assert
            .That(() => CSharpierConfigReader.PrintWidth(content, "a.cs"))
            .Throws<Exception>();

    [Test]
    public async Task Csharpierrc_wins_over_editorconfig_for_the_csharp_width()
    {
        using var dir = new TempDirectory();
        dir.Write(
            ".editorconfig",
            "root = true\n[*]\nmax_line_length = 100\n[*.cs]\nmax_line_length = 130\n"
        );
        dir.Write(
            "rc/.csharpierrc",
            "{ \"printWidth\": 90, \"overrides\": [ { \"files\": \"Pages/*.cs\", \"printWidth\": 70 } ] }"
        );
        dir.Write("rc/both/.csharpierrc", "{ \"printWidth\": 50 }");
        dir.Write("rc/both/.editorconfig", "[*.cs]\nmax_line_length = 140\n");
        dir.Write("rc/ec/.editorconfig", "[*.cs]\nmax_line_length = 110\n");
        var resolver = new OptionsResolver(configPath: null);

        // Without a .csharpierrc: the max_line_length .editorconfig sets for .cs files ([*.cs] applies).
        await Assert.That(resolver.Resolve(dir.Write("a.razor", "")).CSharpWidth).IsEqualTo(130);
        await Assert.That(resolver.Resolve(dir.Write("rc/a.razor", "")).CSharpWidth).IsEqualTo(90);
        await Assert
            .That(resolver.Resolve(dir.Write("rc/Pages/a.razor", "")).CSharpWidth)
            .IsEqualTo(70);
        await Assert
            .That(resolver.Resolve(dir.Write("rc/both/a.razor", "")).CSharpWidth)
            .IsEqualTo(50);
        // As in CSharpier 1.3, a .csharpierrc further up wins over a closer .editorconfig.
        await Assert
            .That(resolver.Resolve(dir.Write("rc/ec/a.razor", "")).CSharpWidth)
            .IsEqualTo(90);
    }

    [Test]
    public async Task Without_csharpierrc_the_csharp_width_follows_the_width()
    {
        using var dir = new TempDirectory();
        var options = new OptionsResolver(configPath: null).Resolve(dir.Write("a.razor", ""));
        await Assert.That(options.CSharpWidth).IsNull();
    }

    [Test]
    public async Task Parses_keep_inline_text()
    {
        await Assert
            .That(RazorpierConfig.Parse("{ \"keepInlineText\": true }").ToOptions().KeepInlineText)
            .IsTrue();
        await Assert
            .That(RazorpierConfig.Parse("keepInlineText: true\n").ToOptions().KeepInlineText)
            .IsTrue();
        await Assert
            .That(RazorpierConfig.Parse("{ \"printWidth\": 80 }").ToOptions().KeepInlineText)
            .IsFalse();
    }

    [Test]
    public async Task Verify_compile_sets_the_compile_check()
    {
        await Assert
            .That(RazorpierConfig.Parse("{ \"verifyCompile\": true }").ToOptions().Verifier)
            .IsNotNull();
        await Assert
            .That(RazorpierConfig.Parse("verifyCompile: true\n").ToOptions().Verifier)
            .IsNotNull();
        await Assert
            .That(RazorpierConfig.Parse("{ \"verifyCompile\": false }").ToOptions().Verifier)
            .IsNull();
        await Assert
            .That(RazorpierConfig.Parse("{ \"printWidth\": 80 }").ToOptions().Verifier)
            .IsNull();
    }

    [Test]
    [Arguments("{ \"preserveClasses\": \"whitespace-pre\" }")]
    [Arguments("{ \"preserveClasses\": [\"\"] }")]
    [Arguments("{ \"preserveClasses\": [\"a b\"] }")]
    public async Task Invalid_preserve_classes_are_rejected(string content) =>
        await Assert.That(() => RazorpierConfig.Parse(content).ToOptions()).Throws<Exception>();
}
