using System.Text;

namespace Razorpier.Cli.Files;

/// <summary>
/// Reads and writes Razor files in their own encoding. A byte order mark selects UTF-8, UTF-16 or UTF-32 (little or
/// big endian), and the file is written back with the same mark; without one the file must be UTF-8. Decoding is
/// strict: invalid bytes are an error, never replaced.
/// </summary>
internal static class FileText
{
    private static readonly (byte[] Mark, Encoding Encoding, string Name)[] Marked =
    [
        // UTF-32 LE before UTF-16 LE: its mark starts with the UTF-16 LE mark.
        (
            [0xFF, 0xFE, 0x00, 0x00],
            new UTF32Encoding(
                bigEndian: false,
                byteOrderMark: true,
                throwOnInvalidCharacters: true
            ),
            "UTF-32 (little endian)"
        ),
        (
            [0x00, 0x00, 0xFE, 0xFF],
            new UTF32Encoding(bigEndian: true, byteOrderMark: true, throwOnInvalidCharacters: true),
            "UTF-32 (big endian)"
        ),
        (
            [0xEF, 0xBB, 0xBF],
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: true, throwOnInvalidBytes: true),
            "UTF-8"
        ),
        (
            [0xFF, 0xFE],
            new UnicodeEncoding(bigEndian: false, byteOrderMark: true, throwOnInvalidBytes: true),
            "UTF-16 (little endian)"
        ),
        (
            [0xFE, 0xFF],
            new UnicodeEncoding(bigEndian: true, byteOrderMark: true, throwOnInvalidBytes: true),
            "UTF-16 (big endian)"
        ),
    ];

    private static readonly Encoding Utf8 = new UTF8Encoding(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true
    );

    /// <summary>
    /// Decodes <paramref name="bytes"/>. On success <paramref name="encoding"/> writes the text back with the same byte
    /// order mark (or none); on failure <paramref name="error"/> says which encoding the bytes are not valid in.
    /// </summary>
    public static bool TryDecode(
        byte[] bytes,
        out string text,
        out Encoding encoding,
        out string error
    )
    {
        var (mark, selected, name) = Marked.FirstOrDefault(
            entry => bytes.AsSpan().StartsWith(entry.Mark),
            ([], Utf8, "UTF-8")
        );
        encoding = selected;
        try
        {
            text = selected.GetString(bytes, mark.Length, bytes.Length - mark.Length);
            error = "";
            return true;
        }
        catch (DecoderFallbackException)
        {
            text = "";
            error = $"File is not valid {name}.";
            return false;
        }
    }
}
