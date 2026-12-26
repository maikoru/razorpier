using System.Text.Json;
using Razorpier.Cli;

namespace Razorpier.Tests.Cli;

public class FormatterServerTests
{
    [Test]
    public async Task Formats_requests_and_reports_errors_over_one_stream()
    {
        using var dir = new TempDirectory();
        var path = System.IO.Path.Combine(dir.Path, "a.razor");
        var input =
            JsonSerializer.Serialize(
                new
                {
                    id = 1,
                    path,
                    text = "<div   class=\"x\"  >hi</div>\n",
                }
            )
            + "\n"
            + JsonSerializer.Serialize(
                new
                {
                    id = 2,
                    path,
                    text = "@(oops",
                }
            )
            + "\n";
        var (exitCode, responses, stderr) = await Run(input);

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(stderr).IsEmpty();
        await Assert.That(responses.Length).IsEqualTo(2);
        await Assert.That(responses[0].GetProperty("id").GetInt32()).IsEqualTo(1);
        await Assert.That(responses[0].GetProperty("ok").GetBoolean()).IsTrue();
        await Assert
            .That(responses[0].GetProperty("text").GetString())
            .IsEqualTo("<div class=\"x\">hi</div>\n");
        await Assert.That(responses[1].GetProperty("id").GetInt32()).IsEqualTo(2);
        await Assert.That(responses[1].GetProperty("ok").GetBoolean()).IsFalse();
        await Assert.That(responses[1].GetProperty("error").GetString()).Contains("error RZP0001");
    }

    [Test]
    public async Task Reports_invalid_configuration_without_stopping()
    {
        using var dir = new TempDirectory();
        dir.Write(".razorpierrc", "{ \"printWidth\": ");
        var path = System.IO.Path.Combine(dir.Path, "a.razor");
        var input =
            JsonSerializer.Serialize(
                new
                {
                    id = 1,
                    path,
                    text = "<p>x</p>\n",
                }
            ) + "\n";
        var (exitCode, responses, stderr) = await Run(input);

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(stderr).IsEmpty();
        await Assert.That(responses.Length).IsEqualTo(1);
        await Assert.That(responses[0].GetProperty("ok").GetBoolean()).IsFalse();
        await Assert.That(responses[0].GetProperty("error").GetString()).Contains("error RZP0004");
    }

    [Test]
    public async Task Rejects_malformed_requests_and_continues()
    {
        using var dir = new TempDirectory();
        var path = System.IO.Path.Combine(dir.Path, "a.razor");
        var input =
            "{oops\n"
            + JsonSerializer.Serialize(
                new
                {
                    id = 3,
                    path,
                    text = "<p>x</p>\n",
                }
            )
            + "\n";
        var (exitCode, responses, stderr) = await Run(input);

        await Assert.That(exitCode).IsEqualTo(0);
        await Assert.That(stderr).IsEmpty();
        await Assert.That(responses.Length).IsEqualTo(2);
        await Assert.That(responses[0].GetProperty("ok").GetBoolean()).IsFalse();
        await Assert.That(responses[1].GetProperty("id").GetInt32()).IsEqualTo(3);
        await Assert.That(responses[1].GetProperty("ok").GetBoolean()).IsTrue();
    }

    private static async Task<(int ExitCode, JsonElement[] Responses, string Stderr)> Run(
        string input
    )
    {
        using var reader = new StringReader(input);
        using var output = new StringWriter();
        using var error = new StringWriter();
        var server = new FormatterServer(reader, output, error);
        var exitCode = await server.RunAsync(CancellationToken.None);
        var responses = output
            .ToString()
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => JsonDocument.Parse(line).RootElement.Clone())
            .ToArray();
        return (exitCode, responses, error.ToString());
    }
}
