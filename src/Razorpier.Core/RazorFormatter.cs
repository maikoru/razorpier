using Razorpier.Core.Docs;
using Razorpier.Core.Printing;
using Razorpier.Core.Syntax;
using Razorpier.Core.Validation;

namespace Razorpier.Core;

public static class RazorFormatter
{
    public static RazorFormatterResult Format(
        string code,
        RazorFormatterOptions? options = null,
        RazorFileKind kind = RazorFileKind.Component
    ) => FormatCore(code, options ?? new RazorFormatterOptions(), kind);

    public static Task<RazorFormatterResult> FormatAsync(
        string code,
        RazorFormatterOptions? options = null,
        RazorFileKind kind = RazorFileKind.Component,
        CancellationToken cancellationToken = default
    ) => Task.Run(() => Format(code, options, kind), cancellationToken);

    internal static RazorFormatterResult FormatCore(
        string code,
        RazorFormatterOptions options,
        RazorFileKind kind,
        Func<string, string>? postProcess = null
    )
    {
        if (options.Width < 1)
        {
            return Failure(
                code,
                1,
                1,
                $"Invalid option: Width must be at least 1 (was {options.Width}).",
                RazorFormatterErrorKind.Internal
            );
        }

        if (options.CSharpWidth < 1)
        {
            return Failure(
                code,
                1,
                1,
                $"Invalid option: CSharpWidth must be at least 1 (was {options.CSharpWidth}).",
                RazorFormatterErrorKind.Internal
            );
        }

        if (options.IndentSize < 1)
        {
            return Failure(
                code,
                1,
                1,
                $"Invalid option: IndentSize must be at least 1 (was {options.IndentSize}).",
                RazorFormatterErrorKind.Internal
            );
        }

        try
        {
            return FormatValidated(code, options, kind, postProcess);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return Failure(
                code,
                1,
                1,
                $"Internal error: {exception.GetType().Name}: {exception.Message}",
                RazorFormatterErrorKind.Internal
            );
        }
    }

    private static RazorFormatterResult FormatValidated(
        string code,
        RazorFormatterOptions options,
        RazorFileKind kind,
        Func<string, string>? postProcess
    )
    {
        // A whitespace-only file (a partial, say) renders exactly that whitespace: there is nothing to format. A file
        // with a razorpier-ignore-file comment is kept as written, even when it does not parse.
        if (code.All(RazorParser.IsWhitespace) || IgnoreMarkers.IgnoresFile(code))
        {
            return new RazorFormatterResult(code, []);
        }

        var lineEnding = options.ResolveLineEnding(code);
        var normalized = code.Replace("\r\n", "\n");

        try
        {
            return FormatNormalized(
                code,
                normalized,
                options,
                kind,
                postProcess,
                lineEnding,
                PreflightNesting
            );
        }
        catch (RazorParseException exception) when (exception.IsNestingLimit)
        {
            return OnLargeStack(() =>
                FormatNormalized(
                    code,
                    normalized,
                    options,
                    kind,
                    postProcess,
                    lineEnding,
                    DeepNestingLimit
                )
            );
        }
    }

    // A normal caller's stack comfortably reaches far below this depth. Files that go past it
    // retry on a dedicated worker with a large stack instead of imposing a 256-level syntax limit.
    private const int PreflightNesting = 128;
    private const int DeepNestingLimit = RazorParser.DefaultMaxNesting;
    private const int LargeStackBytes = 32 * 1024 * 1024;

    private static RazorFormatterResult OnLargeStack(Func<RazorFormatterResult> format)
    {
        RazorFormatterResult? result = null;
        Exception? failure = null;
        var thread = new Thread(
            () =>
            {
                try
                {
                    result = format();
                }
                catch (Exception exception)
                {
                    failure = exception;
                }
            },
            LargeStackBytes
        )
        {
            IsBackground = true,
            Name = "Razorpier deep nesting",
        };
        thread.Start();
        thread.Join();
        if (failure is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }

        return result!;
    }

    private static RazorFormatterResult FormatNormalized(
        string code,
        string normalized,
        RazorFormatterOptions options,
        RazorFileKind kind,
        Func<string, string>? postProcess,
        string lineEnding,
        int maxNesting
    )
    {
        RazorDocument document;
        try
        {
            document = RazorParser.Parse(normalized, kind, maxNesting);
        }
        catch (RazorParseException exception)
            when (exception.IsNestingLimit && maxNesting == PreflightNesting)
        {
            throw;
        }
        catch (RazorParseException exception)
        {
            return Failure(
                code,
                exception.Line,
                exception.Column,
                exception.Reason,
                RazorFormatterErrorKind.Parse
            );
        }

        var doc = new RazorPrinter(normalized, options, kind).Print(document);
        var output = DocPrinter.Print(
            doc,
            new PrinterSettings(
                options.Width,
                options.IndentStyle == IndentStyle.Tabs,
                options.IndentSize,
                "\n",
                !EndsWithNonWhitespace(normalized),
                DocumentEdges.Compute(document).KeepTrailingBlankLine
            )
        );

        if (postProcess is not null)
        {
            output = postProcess(output);
        }

        RazorDocument reparsed;
        try
        {
            reparsed = RazorParser.Parse(output, kind, maxNesting);
        }
        catch (RazorParseException exception)
        {
            return Failure(
                code,
                1,
                1,
                $"Formatted output could not be parsed ({exception.Line},{exception.Column}): {exception.Reason}",
                RazorFormatterErrorKind.Verification
            );
        }

        var difference = RazorTreeComparer.Compare(
            document,
            reparsed,
            PreservedContent.From(options)
        );
        if (difference is not null)
        {
            return Failure(code, 1, 1, difference, RazorFormatterErrorKind.Verification);
        }

        if (options.Verifier is { } verifier && output != normalized)
        {
            string? rejection;
            try
            {
                rejection = verifier(normalized, output, kind);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                rejection =
                    $"The check could not run: {exception.GetType().Name}: {exception.Message}";
            }

            if (rejection is not null)
            {
                return Failure(code, 1, 1, rejection, RazorFormatterErrorKind.ExternalVerification);
            }
        }

        if (lineEnding != "\n")
        {
            output = output.Replace("\n", lineEnding);
        }

        return new RazorFormatterResult(output, []);
    }

    // Razor renders a trailing newline as output, so a file that ends in text keeps ending in text.
    private static bool EndsWithNonWhitespace(string source) =>
        source.Length > 0 && !char.IsWhiteSpace(source[^1]);

    private static RazorFormatterResult Failure(
        string code,
        int line,
        int column,
        string message,
        RazorFormatterErrorKind kind
    ) => new(code, [new RazorFormatterError(line, column, message, kind)]);
}
