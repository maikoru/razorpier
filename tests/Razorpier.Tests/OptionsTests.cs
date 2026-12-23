using Razorpier.Core;

namespace Razorpier.Tests;

public class OptionsTests
{
    [Test]
    public async Task Defaults_match_csharpier()
    {
        var options = new RazorFormatterOptions();
        await Assert.That(options.Width).IsEqualTo(100);
        await Assert.That(options.IndentStyle).IsEqualTo(IndentStyle.Spaces);
        await Assert.That(options.IndentSize).IsEqualTo(4);
        await Assert.That(options.EndOfLine).IsEqualTo(EndOfLine.Auto);
    }

    [Test]
    public async Task Auto_line_ending_is_detected_from_first_line()
    {
        var options = new RazorFormatterOptions();
        await Assert.That(options.ResolveLineEnding("a\r\nb\n")).IsEqualTo("\r\n");
        await Assert.That(options.ResolveLineEnding("a\nb\r\n")).IsEqualTo("\n");
        await Assert.That(options.ResolveLineEnding("no newline")).IsEqualTo("\n");
    }

    [Test]
    public async Task Explicit_line_ending_wins()
    {
        await Assert
            .That(
                new RazorFormatterOptions { EndOfLine = EndOfLine.CRLF }.ResolveLineEnding("a\nb")
            )
            .IsEqualTo("\r\n");
        await Assert
            .That(
                new RazorFormatterOptions { EndOfLine = EndOfLine.LF }.ResolveLineEnding("a\r\nb")
            )
            .IsEqualTo("\n");
    }

    [Test]
    public async Task File_kind_comes_from_extension()
    {
        await Assert
            .That(RazorFileKinds.FromPath("Pages/Index.razor"))
            .IsEqualTo(RazorFileKind.Component);
        await Assert
            .That(RazorFileKinds.FromPath("Views/Home/Index.CSHTML"))
            .IsEqualTo(RazorFileKind.View);
        await Assert.That(RazorFileKinds.FromPath("Program.cs")).IsNull();
    }
}
