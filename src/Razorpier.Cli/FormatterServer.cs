using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Razorpier.Cli.Configuration;
using Razorpier.Cli.Files;
using Razorpier.Core;
using Razorpier.Verification;

namespace Razorpier.Cli;

/// <summary>
/// Line-delimited JSON formatter server on stdin/stdout. Requests are
/// <c>{"id":1,"path":"Pages/Index.razor","text":"..."}</c> and responses are
/// <c>{"id":1,"ok":true,"text":"..."}</c> or <c>{"id":1,"ok":false,"error":"..."}</c>.
/// </summary>
internal sealed class FormatterServer(
    TextReader input,
    TextWriter output,
    TextWriter error,
    string? configPath = null,
    bool verifyCompile = false,
    Func<string, RazorFormatterOptions, RazorFileKind, RazorFormatterResult>? formatter = null
)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };
    private static readonly Regex NewLines = new(@"\s*[\r\n]+\s*");
    private static readonly Func<string, string, RazorFileKind, string?> CompileCheck =
        CompileVerifier.Verify;

    private readonly ImportsDetector _imports = new();
    private readonly Func<
        string,
        RazorFormatterOptions,
        RazorFileKind,
        RazorFormatterResult
    > _format = formatter ?? ((code, options, kind) => RazorFormatter.Format(code, options, kind));

    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        OptionsResolver resolver;
        try
        {
            resolver = new OptionsResolver(configPath);
        }
        catch (ConfigurationException exception)
        {
            await error.WriteLineAsync(
                FormatConfigurationError(exception).AsMemory(),
                cancellationToken
            );
            return 1;
        }

        while (true)
        {
            var line = await input.ReadLineAsync(cancellationToken);
            if (line is null)
            {
                return 0;
            }

            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            await HandleLineAsync(line, resolver, cancellationToken);
        }
    }

    private async Task HandleLineAsync(
        string line,
        OptionsResolver resolver,
        CancellationToken cancellationToken
    )
    {
        ServerRequest? request;
        try
        {
            request = JsonSerializer.Deserialize<ServerRequest>(line, JsonOptions);
        }
        catch (JsonException)
        {
            await RespondAsync(
                new ServerResponse
                {
                    Id = 0,
                    Ok = false,
                    Error = "Invalid JSON request.",
                },
                cancellationToken
            );
            return;
        }

        if (request is null || string.IsNullOrWhiteSpace(request.Path) || request.Text is null)
        {
            await RespondAsync(
                new ServerResponse
                {
                    Id = request?.Id ?? 0,
                    Ok = false,
                    Error = "Request must include 'path' and 'text'.",
                },
                cancellationToken
            );
            return;
        }

        ServerResponse response;
        try
        {
            var path = request.Path;
            var options = ForFile(resolver.Resolve(path), path);
            var kind = RazorFileKinds.FromPath(path) ?? RazorFileKind.Component;
            var result = _format(request.Text, options, kind);
            response = result.Succeeded
                ? new ServerResponse
                {
                    Id = request.Id,
                    Ok = true,
                    Text = result.Code,
                }
                : new ServerResponse
                {
                    Id = request.Id,
                    Ok = false,
                    Error = string.Join(
                        "\n",
                        result.Errors.Select(error => FormatProblem(path, error))
                    ),
                };
        }
        catch (ConfigurationException exception)
        {
            response = new ServerResponse
            {
                Id = request.Id,
                Ok = false,
                Error = FormatConfigurationError(exception),
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            response = new ServerResponse
            {
                Id = request.Id,
                Ok = false,
                Error = $"{request.Path}: error RZP0001: {SingleLine(exception.Message)}",
            };
        }

        await RespondAsync(response, cancellationToken);
    }

    private RazorFormatterOptions ForFile(RazorFormatterOptions options, string path)
    {
        var imported =
            RazorFileKinds.FromPath(path) == RazorFileKind.Component
                ? _imports.IsComponentsWebImported(path)
                : options.ComponentsWebImported;
        var verifier = verifyCompile ? CompileCheck : options.Verifier;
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

    private async Task RespondAsync(ServerResponse response, CancellationToken cancellationToken)
    {
        await output.WriteLineAsync(
            JsonSerializer.Serialize(response, JsonOptions).AsMemory(),
            cancellationToken
        );
        await output.FlushAsync(cancellationToken);
    }

    private static string FormatProblem(string path, RazorFormatterError error)
    {
        var (code, message) = FormatRunner.Describe(error);
        return $"{path}({error.Line},{error.Column}): error {code}: {SingleLine(message)}";
    }

    private static string FormatConfigurationError(ConfigurationException exception) =>
        $"{exception.ConfigPath}: error RZP0004: Invalid configuration: {SingleLine(exception.Message)}";

    private static string SingleLine(string message) => NewLines.Replace(message, " ");
}

internal sealed class ServerRequest
{
    public int Id { get; set; }
    public string? Path { get; set; }
    public string? Text { get; set; }
}

internal sealed class ServerResponse
{
    public int Id { get; init; }
    public bool Ok { get; init; }
    public string? Text { get; init; }
    public string? Error { get; init; }
}
