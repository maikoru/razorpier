namespace Razorpier.Core.Syntax;

internal sealed class RazorParseException(int line, int column, string reason)
    : Exception($"({line},{column}): {reason}")
{
    public int Line { get; } = line;
    public int Column { get; } = column;
    public string Reason { get; } = reason;

    public static RazorParseException At(string source, int index, string reason)
    {
        index = Math.Clamp(index, 0, source.Length);
        var line = 1;
        var lineStart = 0;
        for (var i = 0; i < index; i++)
        {
            if (source[i] == '\n')
            {
                line++;
                lineStart = i + 1;
            }
        }

        return new RazorParseException(line, index - lineStart + 1, reason);
    }
}
