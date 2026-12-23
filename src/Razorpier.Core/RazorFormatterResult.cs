namespace Razorpier.Core;

public enum RazorFormatterErrorKind
{
    /// <summary>The input could not be parsed.</summary>
    Parse,

    /// <summary>The formatted output did not verify as equivalent to the input (a Razorpier bug).</summary>
    Verification,

    /// <summary>Invalid options or an unexpected exception.</summary>
    Internal,

    /// <summary>
    /// <see cref="RazorFormatterOptions.Verifier"/> rejected the formatted output, or could not run. The original code
    /// is returned.
    /// </summary>
    ExternalVerification,
}

public sealed record RazorFormatterError(
    int Line,
    int Column,
    string Message,
    RazorFormatterErrorKind Kind = RazorFormatterErrorKind.Parse
);

public sealed class RazorFormatterResult
{
    internal RazorFormatterResult(string code, IReadOnlyList<RazorFormatterError> errors)
    {
        Code = code;
        Errors = errors;
    }

    /// <summary>The formatted code, or the original code when <see cref="Errors"/> is not empty.</summary>
    public string Code { get; }

    public IReadOnlyList<RazorFormatterError> Errors { get; }

    public bool Succeeded => Errors.Count == 0;
}
