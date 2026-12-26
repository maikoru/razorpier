using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Razorpier.Cli.Configuration;
using Razorpier.Cli.Files;
using Razorpier.Core;
using Razorpier.Verification;

namespace Razorpier.Cli;

public enum LogLevel
{
    Error,
    Warning,
    Information,
    Debug,
}

/// <param name="ErrorsAsWarnings">
/// Report formatter, I/O and configuration errors (RZP0001, RZP0003, RZP0004, RZP0006, RZP0007) as warnings that do not
/// affect the exit code. Unformatted files in <c>check</c> (RZP0002) are still errors.
/// </param>
/// <param name="VerifyCompile">
/// Check every changed file with the Razor compiler of the installed SDK (<see cref="CompileVerifier"/>), as the
/// <c>verifyCompile</c> setting does.
/// </param>
/// <param name="Diff">Print unified formatting differences instead of writing files.</param>
internal sealed record FormatRequest(
    IReadOnlyList<string> Paths,
    bool Check,
    string? ConfigPath,
    string? StdinPath,
    bool ErrorsAsWarnings = false,
    bool VerifyCompile = false,
    bool Diff = false
);

internal sealed partial class FormatRunner(
    Stream stdin,
    Stream stdout,
    TextWriter stderr,
    LogLevel logLevel,
    Func<string, RazorFormatterOptions, RazorFileKind, RazorFormatterResult>? formatter = null
)
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, throwOnInvalidBytes: true);
    private static readonly Func<string, string, RazorFileKind, string?> CompileCheck =
        CompileVerifier.Verify;

    private readonly Lock _outputLock = new();

    /// <summary>The formatter; tests inject one whose output fails verification.</summary>
    private readonly Func<
        string,
        RazorFormatterOptions,
        RazorFileKind,
        RazorFormatterResult
    > _format = formatter ?? ((code, options, kind) => RazorFormatter.Format(code, options, kind));
    private readonly TextWriter _stdoutLog = new StreamWriter(
        stdout,
        new UTF8Encoding(false),
        leaveOpen: true
    )
    {
        AutoFlush = true,
    };
    private readonly ImportsDetector _imports = new();
    private bool _errorsAsWarnings;
    private bool _verifyCompile;

    /// <summary>
    /// For components, sets <see cref="RazorFormatterOptions.ComponentsWebImported"/> from the imports found next to the
    /// file; with <c>--verify-compile</c>, sets the compile check.
    /// </summary>
    private RazorFormatterOptions ForFile(RazorFormatterOptions options, string path)
    {
        var imported =
            RazorFileKinds.FromPath(path) == RazorFileKind.Component
                ? _imports.IsComponentsWebImported(path)
                : options.ComponentsWebImported;
        var verifier = _verifyCompile ? CompileCheck : options.Verifier;
        if (imported == options.ComponentsWebImported && verifier == options.Verifier)
        {
            return options;
        }

        return options with
        {
            Verifier = verifier,
            ComponentsWebImported = imported,
        };
    }

    private const string VerificationMessagePrefix =
        "Formatted output differs from the original; the file was left unchanged. Please report this: ";

    private const string CompileCheckMessagePrefix =
        "Compile check failed; the file was left unchanged: ";

    /// <summary>Maps a formatter error to its diagnostic code and message.</summary>
    internal static (string Code, string Message) Describe(RazorFormatterError error) =>
        error.Kind switch
        {
            RazorFormatterErrorKind.Verification => (
                "RZP0006",
                VerificationMessagePrefix + error.Message
            ),
            RazorFormatterErrorKind.ExternalVerification => (
                "RZP0007",
                CompileCheckMessagePrefix + error.Message
            ),
            _ => ("RZP0001", error.Message),
        };

    [GeneratedRegex(@"\s*[\r\n]+\s*")]
    private static partial Regex NewLines();

    public async Task<int> RunAsync(FormatRequest request, CancellationToken cancellationToken)
    {
        _errorsAsWarnings = request.ErrorsAsWarnings;
        _verifyCompile = request.VerifyCompile;
        OptionsResolver resolver;
        try
        {
            resolver = new OptionsResolver(request.ConfigPath);
        }
        catch (ConfigurationException exception)
        {
            LogConfigurationError(exception);
            return FailureExitCode;
        }

        if (request.StdinPath is not null)
        {
            return await RunStdinAsync(request.StdinPath, resolver, cancellationToken);
        }

        var stopwatch = Stopwatch.StartNew();
        List<string> files;
        try
        {
            files = FileDiscovery
                .Find(request.Paths.Count == 0 ? ["."] : request.Paths, new IgnoreMatcher())
                .ToList();
        }
        catch (FileNotFoundException exception)
        {
            LogProblem(exception.FileName ?? DescribePath(request), "RZP0003", exception.Message);
            return FailureExitCode;
        }
        catch (Exception exception)
            when (exception
                    is UnauthorizedAccessException
                        or DirectoryNotFoundException
                        or IOException
            )
        {
            LogProblem(DescribePath(request), "RZP0003", exception.Message);
            return FailureExitCode;
        }

        var failed = 0;
        var unformatted = 0;
        var changed = 0;
        await Parallel.ForEachAsync(files, cancellationToken, async (file, token) =>
        {
            try
            {
                var bytes = await File.ReadAllBytesAsync(file, token);
                if (
                    !FileText.TryDecode(
                        bytes,
                        out var original,
                        out var encoding,
                        out var decodeError
                    )
                )
                {
                    Interlocked.Increment(ref failed);
                    LogProblem(file, "RZP0003", decodeError);
                    return;
                }

                RazorFormatterOptions options;
                try
                {
                    options = ForFile(resolver.Resolve(file), file);
                }
                catch (ConfigurationException exception)
                {
                    Interlocked.Increment(ref failed);
                    LogConfigurationError(exception);
                    return;
                }

                var result = _format(original, options, RazorFileKinds.FromPath(file)!.Value);

                if (!result.Succeeded)
                {
                    Interlocked.Increment(ref failed);
                    foreach (var error in result.Errors)
                    {
                        var (code, message) = Describe(error);
                        LogProblem($"{file}({error.Line},{error.Column})", code, message);
                    }

                    return;
                }

                if (result.Code == original)
                {
                    Log(LogLevel.Debug, $"{file}: already formatted.");
                    return;
                }

                if (request.Check)
                {
                    Interlocked.Increment(ref unformatted);
                    Log(LogLevel.Error, $"{file}: error RZP0002: File is not formatted.");
                    LogLines(LogLevel.Error, LineDiff.Format(file, original, result.Code));
                    return;
                }

                if (request.Diff)
                {
                    Interlocked.Increment(ref unformatted);
                    WriteStdout(UnifiedDiff.Format(file, original, result.Code));
                    return;
                }

                await WriteAtomicallyAsync(file, result.Code, encoding, token);
                Interlocked.Increment(ref changed);
            }
            catch (Exception exception)
                when (exception is IOException or UnauthorizedAccessException)
            {
                Interlocked.Increment(ref failed);
                LogProblem(file, "RZP0003", exception.Message);
            }
        });

        if (!request.Diff)
        {
            Log(
                LogLevel.Information,
                request.Check
                    ? $"Checked {files.Count} files in {stopwatch.ElapsedMilliseconds}ms."
                    : $"Formatted {changed} of {files.Count} files in {stopwatch.ElapsedMilliseconds}ms."
            );
        }

        return unformatted > 0 || (failed > 0 && !_errorsAsWarnings) ? 1 : 0;
    }

    private int FailureExitCode => _errorsAsWarnings ? 0 : 1;

    private async Task<int> RunStdinAsync(
        string stdinPath,
        OptionsResolver resolver,
        CancellationToken cancellationToken
    )
    {
        using var buffer = new MemoryStream();
        await stdin.CopyToAsync(buffer, cancellationToken);
        var bytes = buffer.ToArray();

        if (!TryDecode(bytes, out var input))
        {
            LogProblem(stdinPath, "RZP0003", "Input is not valid UTF-8.");
            await stdout.WriteAsync(bytes, cancellationToken);
            await stdout.FlushAsync(cancellationToken);
            return FailureExitCode;
        }

        var kind = RazorFileKinds.FromPath(stdinPath) ?? RazorFileKind.Component;
        RazorFormatterOptions options;
        try
        {
            options = ForFile(resolver.Resolve(stdinPath), stdinPath);
        }
        catch (ConfigurationException exception)
        {
            LogConfigurationError(exception);
            return FailureExitCode;
        }

        var result = _format(input, options, kind);
        foreach (var error in result.Errors)
        {
            var (code, message) = Describe(error);
            LogProblem($"{stdinPath}({error.Line},{error.Column})", code, message);
        }

        await stdout.WriteAsync(new UTF8Encoding(false).GetBytes(result.Code), cancellationToken);
        await stdout.FlushAsync(cancellationToken);
        return result.Succeeded ? 0 : FailureExitCode;
    }

    private static bool HasBom(byte[] bytes) =>
        bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;

    /// <summary>Decodes strict UTF-8 (stdin), ignoring a leading UTF-8 byte order mark.</summary>
    private static bool TryDecode(byte[] bytes, out string text)
    {
        var offset = HasBom(bytes) ? 3 : 0;
        try
        {
            text = StrictUtf8.GetString(bytes, offset, bytes.Length - offset);
            return true;
        }
        catch (DecoderFallbackException)
        {
            text = "";
            return false;
        }
    }

    /// <summary>Writes to a temporary file in the same directory, then replaces the target.</summary>
    private static async Task WriteAtomicallyAsync(
        string file,
        string content,
        Encoding encoding,
        CancellationToken cancellationToken
    )
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(file))!;
        var temp = Path.Combine(
            directory,
            $".{Path.GetFileName(file)}.{Guid.NewGuid():N}.razorpier.tmp"
        );
        try
        {
            await File.WriteAllTextAsync(temp, content, encoding, cancellationToken);
            File.Move(temp, file, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }
    }

    private static string DescribePath(FormatRequest request) =>
        request.Paths.Count == 0 ? "." : string.Join(", ", request.Paths);

    private void LogConfigurationError(ConfigurationException exception) =>
        LogProblem(exception.ConfigPath, "RZP0004", $"Invalid configuration: {exception.Message}");

    /// <summary>Logs an RZP0001/0003/0004/0006/0007 problem as an error, or as a warning with <c>--errors-as-warnings</c>.</summary>
    private void LogProblem(string location, string code, string message) =>
        Log(
            _errorsAsWarnings ? LogLevel.Warning : LogLevel.Error,
            $"{location}: {(_errorsAsWarnings ? "warning" : "error")} {code}: {message}"
        );

    private void Log(LogLevel level, string message)
    {
        if (level > logLevel)
        {
            return;
        }

        message = NewLines().Replace(message, " ");

        lock (_outputLock)
        {
            (level <= LogLevel.Warning ? stderr : _stdoutLog).WriteLine(message);
        }
    }

    private void WriteStdout(string text)
    {
        if (text.Length == 0)
        {
            return;
        }

        lock (_outputLock)
        {
            _stdoutLog.Write(text);
        }
    }

    private void LogLines(LogLevel level, IReadOnlyList<string> messages)
    {
        if (level > logLevel)
        {
            return;
        }

        lock (_outputLock)
        {
            var writer = level <= LogLevel.Warning ? stderr : _stdoutLog;
            foreach (var message in messages)
            {
                writer.WriteLine(NewLines().Replace(message, " "));
            }
        }
    }
}
