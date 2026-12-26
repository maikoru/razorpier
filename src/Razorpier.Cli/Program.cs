using System.CommandLine;
using System.Text;
using Razorpier.Cli;

var root = new RootCommand("Razorpier: an opinionated formatter for .razor and .cshtml files.");
root.Subcommands.Add(CreateCommand("format", "Format files in place.", check: false));
root.Subcommands.Add(
    CreateCommand("check", "Check that files are formatted without changing them.", check: true)
);
root.Subcommands.Add(
    CreateCommand(
        "diff",
        "Print unified formatting differences without changing files.",
        check: false,
        diff: true
    )
);
root.Subcommands.Add(CreateServeCommand());
return await root.Parse(args).InvokeAsync();

static Command CreateCommand(string name, string description, bool check, bool diff = false)
{
    var paths = new Argument<string[]>("paths")
    {
        Arity = ArgumentArity.ZeroOrMore,
        Description = "Files or directories to process. Defaults to the current directory.",
    };
    var configPath = new Option<string?>("--config-path")
    {
        Description = "Use this configuration file instead of searching for one.",
    };
    var logLevel = new Option<LogLevel>("--log-level")
    {
        Description = "Error, Warning, Information or Debug.",
        DefaultValueFactory = _ => LogLevel.Information,
    };
    var errorsAsWarnings = new Option<bool>("--errors-as-warnings")
    {
        Description =
            "Report parse, I/O and configuration errors as warnings and do not fail because of them.",
    };
    var verifyCompile = new Option<bool>("--verify-compile")
    {
        Description =
            "Also compile each changed file before and after formatting with the Razor compiler of the installed .NET SDK, and leave it unchanged (RZP0007) if the generated code differs.",
    };
    var stdinPath = new Option<string?>("--stdin-path")
    {
        Description =
            "Read code from stdin and write the result to stdout. The path selects configuration and file kind.",
    };

    var command = new Command(name, description);
    command.Arguments.Add(paths);
    command.Options.Add(configPath);
    command.Options.Add(logLevel);
    command.Options.Add(errorsAsWarnings);
    command.Options.Add(verifyCompile);
    if (!check && !diff)
    {
        command.Options.Add(stdinPath);
    }

    command.SetAction(
        async (parseResult, cancellationToken) =>
        {
            using var stdin = Console.OpenStandardInput();
            using var stdout = Console.OpenStandardOutput();
            using var stderr = new StreamWriter(
                Console.OpenStandardError(),
                new UTF8Encoding(false)
            )
            {
                AutoFlush = true,
            };
            var runner = new FormatRunner(stdin, stdout, stderr, parseResult.GetValue(logLevel));
            var request = new FormatRequest(
                parseResult.GetValue(paths) ?? [],
                check,
                parseResult.GetValue(configPath),
                check || diff ? null : parseResult.GetValue(stdinPath),
                parseResult.GetValue(errorsAsWarnings),
                parseResult.GetValue(verifyCompile),
                diff
            );
            return await runner.RunAsync(request, cancellationToken);
        }
    );
    return command;
}

static Command CreateServeCommand()
{
    var configPath = new Option<string?>("--config-path")
    {
        Description = "Use this configuration file instead of searching for one.",
    };
    var verifyCompile = new Option<bool>("--verify-compile")
    {
        Description =
            "Also compile each changed file before and after formatting with the Razor compiler of the installed .NET SDK, and leave it unchanged (RZP0007) if the generated code differs.",
    };

    var command = new Command(
        "serve",
        "Run a line-delimited JSON formatter server on stdin and stdout."
    );
    command.Options.Add(configPath);
    command.Options.Add(verifyCompile);
    command.SetAction(
        async (parseResult, cancellationToken) =>
        {
            using var stdin = Console.OpenStandardInput();
            using var stdout = Console.OpenStandardOutput();
            using var reader = new StreamReader(
                stdin,
                new UTF8Encoding(false),
                detectEncodingFromByteOrderMarks: true,
                bufferSize: 4096,
                leaveOpen: true
            );
            using var writer = new StreamWriter(
                stdout,
                new UTF8Encoding(false),
                bufferSize: 4096,
                leaveOpen: true
            )
            {
                AutoFlush = true,
            };
            using var stderr = new StreamWriter(
                Console.OpenStandardError(),
                new UTF8Encoding(false)
            )
            {
                AutoFlush = true,
            };
            var server = new FormatterServer(
                reader,
                writer,
                stderr,
                parseResult.GetValue(configPath),
                parseResult.GetValue(verifyCompile)
            );
            return await server.RunAsync(cancellationToken);
        }
    );
    return command;
}
