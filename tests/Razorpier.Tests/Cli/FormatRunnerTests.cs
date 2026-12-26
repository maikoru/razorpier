using System.Text;
using Razorpier.Cli;
using Razorpier.Core;
using Razorpier.Verification;

namespace Razorpier.Tests.Cli;

public class FormatRunnerTests
{
    private const string Unformatted = "<div   class=\"x\"  >hi</div>\n";
    private const string Formatted = "<div class=\"x\">hi</div>\n";

    /// <summary>
    /// The compile check needs a .NET SDK with the runtime's major version (SdkRazorCompiler).
    /// When the machine has none, the tests skip with that reason instead of failing on the
    /// "could not run" RZP0007 they would otherwise produce; CI installs both majors, so these
    /// tests always run for real there.
    /// </summary>
    private static bool HasSdkCompiler()
    {
        try
        {
            SdkRazorCompiler.EnsureLoadable();
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> Run(
        FormatRequest request,
        string stdin = ""
    )
    {
        var (exitCode, stdout, stderr) = await RunBytes(request, Encoding.UTF8.GetBytes(stdin));
        return (exitCode, Encoding.UTF8.GetString(stdout), stderr);
    }

    private static async Task<(int ExitCode, byte[] Stdout, string Stderr)> RunBytes(
        FormatRequest request,
        byte[] stdin
    )
    {
        using var stdout = new MemoryStream();
        var stderr = new StringWriter();
        var runner = new FormatRunner(
            new MemoryStream(stdin),
            stdout,
            stderr,
            LogLevel.Information
        );
        var exitCode = await runner.RunAsync(request, CancellationToken.None);
        return (exitCode, stdout.ToArray(), stderr.ToString());
    }

    private static FormatRequest Stdin(TempDirectory dir) =>
        new([], Check: false, ConfigPath: null, StdinPath: Path.Combine(dir.Path, "x.razor"));

    [Test]
    public async Task Stdin_mode_reads_and_writes_utf8_without_bom()
    {
        using var dir = new TempDirectory();
        byte[] input = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("<p   >café 中文</p>")];
        var (exitCode, stdout, _) = await RunBytes(Stdin(dir), input);
        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(stdout).IsEquivalentTo(Encoding.UTF8.GetBytes("<p>café 中文</p>"));
    }

    [Test]
    public async Task Stdin_mode_rejects_invalid_utf8_and_echoes_input()
    {
        using var dir = new TempDirectory();
        byte[] input = [(byte)'<', (byte)'p', (byte)'>', 0xFF, (byte)'\n'];
        var (exitCode, stdout, stderr) = await RunBytes(Stdin(dir), input);
        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(stderr).Contains("error RZP0003");
        await Assert.That(stdout).IsEquivalentTo(input);
    }

    [Test]
    public async Task Errors_as_warnings_reports_warnings_and_succeeds()
    {
        using var dir = new TempDirectory();
        dir.Write("a.razor", "@(oops");
        var request = Format(dir.Path) with { ErrorsAsWarnings = true };
        var (exitCode, _, stderr) = await Run(request);
        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(stderr).Contains("warning RZP0001");
        await Assert.That(stderr).DoesNotContain("error");
    }

    [Test]
    public async Task Errors_as_warnings_still_fails_check_for_unformatted_files()
    {
        using var dir = new TempDirectory();
        dir.Write("a.razor", Unformatted);
        var request = Check(dir.Path) with { ErrorsAsWarnings = true };
        var (exitCode, _, stderr) = await Run(request);
        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(stderr).Contains("error RZP0002");
    }

    [Test]
    public async Task Format_replaces_files_without_leaving_temporary_files()
    {
        using var dir = new TempDirectory();
        dir.Write("a.razor", Unformatted);
        await Run(Format(dir.Path));
        await Assert.That(dir.Read("a.razor")).IsEqualTo(Formatted);
        var files = Directory
            .GetFiles(dir.Path)
            .Select(path => Path.GetFileName(path))
            .Where(name => name != ".editorconfig");
        await Assert.That(files).IsEquivalentTo(["a.razor"]);
    }

    private static FormatRequest Format(string path) =>
        new([path], Check: false, ConfigPath: null, StdinPath: null);

    private static FormatRequest Check(string path) =>
        new([path], Check: true, ConfigPath: null, StdinPath: null);

    private static FormatRequest Diff(string path) =>
        new([path], Check: false, ConfigPath: null, StdinPath: null, Diff: true);

    [Test]
    public async Task Format_rewrites_unformatted_files()
    {
        using var dir = new TempDirectory();
        dir.Write("a.razor", Unformatted);
        var (exitCode, _, _) = await Run(Format(dir.Path));
        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(dir.Read("a.razor")).IsEqualTo(Formatted);
    }

    [Test]
    public async Task Check_reports_unformatted_files_without_changing_them()
    {
        using var dir = new TempDirectory();
        dir.Write("a.razor", Unformatted);
        var (exitCode, _, stderr) = await Run(Check(dir.Path));
        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(stderr).Contains("a.razor: error RZP0002: File is not formatted.");
        await Assert.That(dir.Read("a.razor")).IsEqualTo(Unformatted);
    }

    [Test]
    public async Task Check_prints_compact_diff_for_unformatted_files()
    {
        using var dir = new TempDirectory();
        dir.Write("a.razor", Unformatted);
        var (exitCode, _, stderr) = await Run(Check(dir.Path));
        var file = Path.Combine(dir.Path, "a.razor");
        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(stderr).Contains($"  {file}:1: - <div   class=\"x\"  >hi</div>");
        await Assert.That(stderr).Contains($"  {file}:1: + <div class=\"x\">hi</div>");
    }

    [Test]
    public async Task Check_passes_for_formatted_files()
    {
        using var dir = new TempDirectory();
        dir.Write("a.razor", Formatted);
        dir.Write("b.cshtml", Formatted);
        var (exitCode, stdout, _) = await Run(Check(dir.Path));
        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(stdout).Contains("Checked 2 files");
    }

    [Test]
    public async Task Diff_prints_unified_diff_without_changing_files()
    {
        using var dir = new TempDirectory();
        dir.Write("a.razor", Unformatted);
        var file = Path.Combine(dir.Path, "a.razor");
        var (exitCode, stdout, stderr) = await Run(Diff(dir.Path));
        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(stderr).IsEmpty();
        await Assert.That(stdout).Contains($"--- {file}\n+++ {file}\n@@ -1,1 +1,1 @@");
        await Assert.That(stdout).Contains("-<div   class=\"x\"  >hi</div>");
        await Assert.That(stdout).Contains("+<div class=\"x\">hi</div>");
        await Assert.That(dir.Read("a.razor")).IsEqualTo(Unformatted);
    }

    [Test]
    public async Task Diff_is_empty_for_formatted_files()
    {
        using var dir = new TempDirectory();
        dir.Write("a.razor", Formatted);
        var (exitCode, stdout, stderr) = await Run(Diff(dir.Path));
        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(stdout).IsEmpty();
        await Assert.That(stderr).IsEmpty();
    }

    [Test]
    public async Task Skips_bin_and_obj_folders()
    {
        using var dir = new TempDirectory();
        dir.Write("bin/a.razor", Unformatted);
        dir.Write("obj/b.razor", Unformatted);
        var (exitCode, _, _) = await Run(Check(dir.Path));
        await Assert.That(exitCode).IsEqualTo(0);
    }

    [Test]
    public async Task Honors_ignore_file()
    {
        using var dir = new TempDirectory();
        dir.Write(".razorpierignore", "Generated/\n");
        dir.Write("Generated/a.razor", Unformatted);
        var (exitCode, _, _) = await Run(Check(dir.Path));
        await Assert.That(exitCode).IsEqualTo(0);
    }

    [Test]
    public async Task Uses_json_config()
    {
        using var dir = new TempDirectory();
        dir.Write(".razorpierrc", "{ \"printWidth\": 20 }");
        dir.Write("a.razor", "<Modal Title=\"Hello\" IsOpen=\"true\" />\n");
        await Run(Format(dir.Path));
        await Assert
            .That(dir.Read("a.razor"))
            .IsEqualTo("<Modal\n    Title=\"Hello\"\n    IsOpen=\"true\" />\n");
    }

    [Test]
    public async Task Uses_yaml_config()
    {
        using var dir = new TempDirectory();
        dir.Write(".razorpierrc.yaml", "printWidth: 20\nindentSize: 2\n");
        dir.Write("a.razor", "<Modal Title=\"Hello\" IsOpen=\"true\" />\n");
        await Run(Format(dir.Path));
        await Assert
            .That(dir.Read("a.razor"))
            .IsEqualTo("<Modal\n  Title=\"Hello\"\n  IsOpen=\"true\" />\n");
    }

    [Test]
    [Arguments(".razorpierrc", "{ \"preserveContent\": [\"Admin-List\"] }")]
    [Arguments(".razorpierrc.yaml", "preserveContent:\n  - admin-list\n")]
    public async Task Preserve_content_config_keeps_element_content_exact(
        string name,
        string config
    )
    {
        using var dir = new TempDirectory();
        dir.Write(name, config);
        dir.Write("a.razor", "<admin-list>  a   b  </admin-list>\n<span>  c   d  </span>\n");
        dir.Write("b.cshtml", "<admin-list>\n a \n</admin-list>\n<p>  x   y  </p>\n");
        var (exitCode, _, stderr) = await Run(Format(dir.Path));
        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(stderr).IsEmpty();
        await Assert
            .That(dir.Read("a.razor"))
            .IsEqualTo("<admin-list>  a   b  </admin-list>\n<span> c d </span>\n");
        await Assert
            .That(dir.Read("b.cshtml"))
            .IsEqualTo("<admin-list>\n a \n</admin-list>\n<p>x y</p>\n");
    }

    [Test]
    public async Task Preserve_classes_config_keeps_element_content_exact()
    {
        using var dir = new TempDirectory();
        dir.Write(".razorpierrc", "{ \"preserveClasses\": [\"whitespace-pre*\"] }");
        dir.Write(
            "a.razor",
            "<span class=\"whitespace-pre-wrap\">  a   b  </span>\n<span>  c   d  </span>\n"
        );
        var (exitCode, _, stderr) = await Run(Format(dir.Path));
        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(stderr).IsEmpty();
        await Assert
            .That(dir.Read("a.razor"))
            .IsEqualTo(
                "<span class=\"whitespace-pre-wrap\">  a   b  </span>\n<span> c d </span>\n"
            );
    }

    [Test]
    public async Task Invalid_preserve_content_config_reports_rzp0004()
    {
        using var dir = new TempDirectory();
        dir.Write(".razorpierrc", "{ \"preserveContent\": \"admin-list\" }");
        dir.Write("a.razor", Unformatted);
        var (exitCode, _, stderr) = await Run(Check(dir.Path));
        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(stderr).Contains("error RZP0004");
    }

    [Test]
    public async Task Uses_editorconfig_when_no_razorpierrc()
    {
        using var dir = new TempDirectory();
        dir.Write(".editorconfig", "root = true\n\n[*.razor]\nindent_size = 2\n");
        dir.Write("a.razor", "<div>\n<p>x</p>\n</div>\n");
        await Run(Format(dir.Path));
        await Assert.That(dir.Read("a.razor")).IsEqualTo("<div>\n  <p>x</p>\n</div>\n");
    }

    [Test]
    public async Task Stdin_mode_writes_formatted_code_to_stdout()
    {
        using var dir = new TempDirectory();
        var request = new FormatRequest(
            [],
            Check: false,
            ConfigPath: null,
            StdinPath: Path.Combine(dir.Path, "x.razor")
        );
        var (exitCode, stdout, _) = await Run(request, "<p   >x</p>");
        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(stdout).IsEqualTo("<p>x</p>");
    }

    [Test]
    public async Task Parse_errors_fail_with_msbuild_style_message()
    {
        using var dir = new TempDirectory();
        dir.Write("a.razor", "@(oops");
        var (exitCode, _, stderr) = await Run(Format(dir.Path));
        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(stderr).Contains("a.razor(1,1): error RZP0001:");
        await Assert.That(dir.Read("a.razor")).IsEqualTo("@(oops");
    }

    [Test]
    public async Task Missing_path_fails()
    {
        var (exitCode, _, stderr) = await Run(
            Check(Path.Combine(Path.GetTempPath(), "razorpier-does-not-exist"))
        );
        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(stderr).Contains("error RZP0003");
        await Assert.That(stderr).Contains("Path not found");
    }

    [Test]
    public async Task Invalid_utf8_fails_without_rewriting_the_file()
    {
        using var dir = new TempDirectory();
        var path = System.IO.Path.Combine(dir.Path, "a.razor");
        byte[] bytes = [.. "<p>caf"u8, 0xE9, .. "</p>\n"u8];
        await File.WriteAllBytesAsync(path, bytes);
        var (exitCode, _, stderr) = await Run(Format(dir.Path));
        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(stderr).Contains("error RZP0003");
        await Assert.That(await File.ReadAllBytesAsync(path)).IsEquivalentTo(bytes);
    }

    [Test]
    public async Task Utf8_bom_is_preserved()
    {
        using var dir = new TempDirectory();
        var path = System.IO.Path.Combine(dir.Path, "a.razor");
        await File.WriteAllBytesAsync(
            path,
            [0xEF, 0xBB, 0xBF, .. System.Text.Encoding.UTF8.GetBytes(Unformatted)]
        );
        var (exitCode, _, _) = await Run(Format(dir.Path));
        var result = await File.ReadAllBytesAsync(path);
        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(result.Take(3).ToArray()).IsEquivalentTo(new byte[] { 0xEF, 0xBB, 0xBF });
        await Assert
            .That(System.Text.Encoding.UTF8.GetString(result, 3, result.Length - 3))
            .IsEqualTo(Formatted);
    }

    // Files with a UTF-16 or UTF-32 byte order mark are read and written back in that encoding, with the mark.
    [Test]
    [Arguments("utf-16")]
    [Arguments("utf-16BE")]
    [Arguments("utf-32")]
    [Arguments("utf-32BE")]
    public async Task Unicode_byte_order_mark_encodings_are_preserved(string name)
    {
        using var dir = new TempDirectory();
        var path = System.IO.Path.Combine(dir.Path, "a.razor");
        var encoding = Encoding.GetEncoding(name);
        byte[] preamble = encoding.GetPreamble();
        await File.WriteAllBytesAsync(
            path,
            [.. preamble, .. encoding.GetBytes("<p   >café 中文 😀</p>\n")]
        );
        var (exitCode, _, stderr) = await Run(Format(dir.Path));
        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(stderr).IsEmpty();
        await Assert
            .That(await File.ReadAllBytesAsync(path))
            .IsEquivalentTo(
                new byte[][] { preamble, encoding.GetBytes("<p>café 中文 😀</p>\n") }
                    .SelectMany(b => b)
                    .ToArray()
            );
        await Assert.That((await Run(Check(dir.Path))).ExitCode).IsEqualTo(0);
    }

    [Test]
    public async Task Invalid_utf16_fails_without_rewriting_the_file()
    {
        using var dir = new TempDirectory();
        var path = System.IO.Path.Combine(dir.Path, "a.razor");
        // A lone high surrogate (0xD800) after the little-endian byte order mark.
        byte[] bytes = [0xFF, 0xFE, (byte)'<', 0, (byte)'p', 0, 0x00, 0xD8, (byte)'>', 0];
        await File.WriteAllBytesAsync(path, bytes);
        var (exitCode, _, stderr) = await Run(Format(dir.Path));
        await Assert.That(exitCode).IsEqualTo(1);
        await Assert
            .That(stderr)
            .Contains("error RZP0003: File is not valid UTF-16 (little endian).");
        await Assert.That(await File.ReadAllBytesAsync(path)).IsEquivalentTo(bytes);
    }

    [Test]
    public async Task Invalid_editorconfig_glob_is_treated_as_non_matching()
    {
        using var dir = new TempDirectory();
        dir.Write(
            ".editorconfig",
            "root = true\n[*.{razor,cshtml]\nindent_size = 2\n[*.razor]\nindent_size = 3\n"
        );
        dir.Write("a.razor", "<div>\n<p>x</p>\n</div>\n");
        var (exitCode, _, _) = await Run(Format(dir.Path));
        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(dir.Read("a.razor")).IsEqualTo("<div>\n   <p>x</p>\n</div>\n");
    }

    [Test]
    public async Task Malformed_config_reports_rzp0004()
    {
        using var dir = new TempDirectory();
        dir.Write(".razorpierrc", "{ \"printWidth\": ");
        dir.Write("a.razor", Unformatted);
        var (exitCode, _, stderr) = await Run(Check(dir.Path));
        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(stderr).Contains("error RZP0004");
        await Assert
            .That(stderr.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length)
            .IsEqualTo(1);
    }

    [Test]
    public async Task Missing_explicit_config_reports_rzp0004()
    {
        using var dir = new TempDirectory();
        dir.Write("a.razor", Unformatted);
        var request = new FormatRequest(
            [dir.Path],
            Check: false,
            ConfigPath: System.IO.Path.Combine(dir.Path, "nope.json"),
            StdinPath: null
        );
        var (exitCode, _, stderr) = await Run(request);
        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(stderr).Contains("error RZP0004");
        await Assert.That(dir.Read("a.razor")).IsEqualTo(Unformatted);
    }

    [Test]
    public async Task Verification_errors_are_reported_as_rzp0006()
    {
        var (code, message) = FormatRunner.Describe(
            new RazorFormatterError(
                1,
                1,
                "expected 'a' but found 'b'.",
                RazorFormatterErrorKind.Verification
            )
        );
        await Assert.That(code).IsEqualTo("RZP0006");
        await Assert
            .That(message)
            .IsEqualTo(
                "Formatted output differs from the original; the file was left unchanged. Please report this: expected 'a' but found 'b'."
            );
    }

    [Test]
    [Arguments(RazorFormatterErrorKind.Parse)]
    [Arguments(RazorFormatterErrorKind.Internal)]
    public async Task Parse_and_internal_errors_are_reported_as_rzp0001(
        RazorFormatterErrorKind kind
    )
    {
        var (code, message) = FormatRunner.Describe(new RazorFormatterError(1, 1, "oops", kind));
        await Assert.That(code).IsEqualTo("RZP0001");
        await Assert.That(message).IsEqualTo("oops");
    }

    /// <summary>A formatter whose output fails verification, as a printer bug would.</summary>
    private static RazorFormatterResult BreakingFormatter(
        string code,
        RazorFormatterOptions options,
        RazorFileKind kind
    ) => RazorFormatter.FormatCore(code, options, kind, output => output.Replace("hi", "bye"));

    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunBreaking(
        FormatRequest request,
        string stdin = ""
    )
    {
        using var stdout = new MemoryStream();
        var stderr = new StringWriter();
        var runner = new FormatRunner(
            new MemoryStream(Encoding.UTF8.GetBytes(stdin)),
            stdout,
            stderr,
            LogLevel.Information,
            BreakingFormatter
        );
        var exitCode = await runner.RunAsync(request, CancellationToken.None);
        return (exitCode, Encoding.UTF8.GetString(stdout.ToArray()), stderr.ToString());
    }

    [Test]
    public async Task Verification_failure_reports_rzp0006_and_keeps_the_file()
    {
        using var dir = new TempDirectory();
        dir.Write("a.razor", Unformatted);
        var (exitCode, _, stderr) = await RunBreaking(Format(dir.Path));
        await Assert.That(exitCode).IsEqualTo(1);
        await Assert
            .That(stderr)
            .Contains("error RZP0006: Formatted output differs from the original");
        await Assert.That(dir.Read("a.razor")).IsEqualTo(Unformatted);
    }

    [Test]
    public async Task Verification_failure_is_a_warning_with_errors_as_warnings()
    {
        using var dir = new TempDirectory();
        dir.Write("a.razor", Unformatted);
        var (exitCode, _, stderr) = await RunBreaking(
            Format(dir.Path) with
            {
                ErrorsAsWarnings = true,
            }
        );
        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(stderr).Contains("warning RZP0006");
        await Assert.That(stderr).DoesNotContain("error");
        await Assert.That(dir.Read("a.razor")).IsEqualTo(Unformatted);
    }

    [Test]
    public async Task Verification_failure_in_stdin_mode_echoes_the_input()
    {
        using var dir = new TempDirectory();
        var (exitCode, stdout, stderr) = await RunBreaking(Stdin(dir), Unformatted);
        await Assert.That(exitCode).IsEqualTo(1);
        await Assert.That(stderr).Contains("error RZP0006");
        await Assert.That(stdout).IsEqualTo(Unformatted);
    }

    [Test]
    public async Task Compile_check_errors_are_reported_as_rzp0007()
    {
        var (code, message) = FormatRunner.Describe(
            new RazorFormatterError(1, 1, "differs.", RazorFormatterErrorKind.ExternalVerification)
        );
        await Assert.That(code).IsEqualTo("RZP0007");
        await Assert
            .That(message)
            .IsEqualTo("Compile check failed; the file was left unchanged: differs.");
    }

    [Test]
    public async Task Verify_compile_formats_files_that_compile_the_same()
    {
        Skip.Unless(
            HasSdkCompiler(),
            "no .NET SDK with the runtime's major version: the compile check cannot run"
        );
        using var dir = new TempDirectory();
        dir.Write("a.razor", Unformatted);
        dir.Write("b.cshtml", "<p>\n  hi   <a asp-action=\"X\"   class=\"y\">there</a></p>\n");
        var (exitCode, _, stderr) = await Run(Format(dir.Path) with { VerifyCompile = true });
        await Assert.That(stderr).IsEmpty();
        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(dir.Read("a.razor")).IsEqualTo(Formatted);
        await Assert
            .That(dir.Read("b.cshtml"))
            .IsEqualTo("<p>\n    hi <a asp-action=\"X\" class=\"y\">there</a></p>\n");
    }

    /// <summary>
    /// The real formatter, but the compile check is handed output that renders differently, as a formatter bug that
    /// Razorpier's own verification misses would produce.
    /// </summary>
    private static RazorFormatterResult FormatterWithUnsoundOutput(
        string code,
        RazorFormatterOptions options,
        RazorFileKind kind
    ) =>
        RazorFormatter.Format(
            code,
            new RazorFormatterOptions
            {
                Verifier = options.Verifier is { } verifier
                    ? (original, formatted, k) =>
                        verifier(original, formatted.Replace("hi", "bye"), k)
                    : null,
            },
            kind
        );

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Compile_check_failure_reports_rzp0007_and_keeps_the_file(bool fromConfig)
    {
        Skip.Unless(
            HasSdkCompiler(),
            "no .NET SDK with the runtime's major version: the compile check cannot run"
        );
        using var dir = new TempDirectory();
        dir.Write("a.razor", Unformatted);
        if (fromConfig)
        {
            dir.Write(".razorpierrc", "{ \"verifyCompile\": true }");
        }

        using var stdout = new MemoryStream();
        var stderr = new StringWriter();
        var runner = new FormatRunner(
            new MemoryStream(),
            stdout,
            stderr,
            LogLevel.Information,
            FormatterWithUnsoundOutput
        );
        var exitCode = await runner.RunAsync(
            Format(dir.Path) with
            {
                VerifyCompile = !fromConfig,
            },
            CancellationToken.None
        );
        await Assert.That(exitCode).IsEqualTo(1);
        await Assert
            .That(stderr.ToString())
            .Contains(
                "error RZP0007: Compile check failed; the file was left unchanged: The Razor compiler generates different code"
            );
        await Assert.That(dir.Read("a.razor")).IsEqualTo(Unformatted);
    }

    private const string WebHandler = "<button @onclick=\"()=>Count++\">Add</button>\n";
    private const string WebHandlerFormatted = "<button @onclick=\"() => Count++\">Add</button>\n";
    private const string WebUsing = "@using Microsoft.AspNetCore.Components.Web\n";

    [Test]
    public async Task Imports_in_the_project_folder_enable_web_formatting()
    {
        using var dir = new TempDirectory();
        dir.Write("p/App.csproj", "<Project />");
        dir.Write("p/_Imports.razor", WebUsing);
        dir.Write("p/Pages/A.razor", WebHandler);
        await Run(Format(Path.Combine(dir.Path, "p")));
        await Assert.That(dir.Read("p/Pages/A.razor")).IsEqualTo(WebHandlerFormatted);
    }

    [Test]
    public async Task Without_imports_web_attributes_are_kept()
    {
        using var dir = new TempDirectory();
        dir.Write("q/App.csproj", "<Project />");
        dir.Write("q/A.razor", WebHandler);
        await Run(Format(Path.Combine(dir.Path, "q")));
        await Assert.That(dir.Read("q/A.razor")).IsEqualTo(WebHandler);
    }

    [Test]
    public async Task Imports_search_stops_at_the_project_folder()
    {
        using var dir = new TempDirectory();
        dir.Write("r/_Imports.razor", WebUsing);
        dir.Write("r/proj/App.csproj", "<Project />");
        dir.Write("r/proj/A.razor", WebHandler);
        await Run(Format(Path.Combine(dir.Path, "r", "proj")));
        await Assert.That(dir.Read("r/proj/A.razor")).IsEqualTo(WebHandler);
    }

    [Test]
    public async Task Stdin_path_uses_imports_detection()
    {
        using var dir = new TempDirectory();
        dir.Write("p/App.csproj", "<Project />");
        dir.Write("p/_Imports.razor", WebUsing);
        var request = new FormatRequest(
            [],
            Check: false,
            ConfigPath: null,
            StdinPath: Path.Combine(dir.Path, "p", "Pages", "B.razor")
        );
        var (_, stdout, _) = await Run(request, WebHandler);
        await Assert.That(stdout).IsEqualTo(WebHandlerFormatted);
    }
}
