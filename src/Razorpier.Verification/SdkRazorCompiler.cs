using System.Diagnostics;
using System.Runtime.Loader;

namespace Razorpier.Verification;

/// <summary>
/// Finds the Razor compiler of the installed .NET SDK (the one <c>dotnet --version</c> selects in the current
/// directory, so global.json is honoured, when it has the runtime's major version; otherwise the newest SDK with that
/// major version) and the ASP.NET Core shared framework, and makes the compiler loadable.
/// </summary>
internal static class SdkRazorCompiler
{
    private static readonly string[] CompilerAssemblies =
    [
        "Microsoft.CodeAnalysis.Razor.Compiler",
        "Microsoft.AspNetCore.Razor.Utilities.Shared",
    ];

    private static readonly Lazy<string?> DotnetRoot = new(FindDotnetRoot);
    private static readonly Lazy<string> CompilerDirectory = new(FindCompilerDirectory);
    private static readonly Lazy<string?> SharedFramework = new(FindAspNetCoreSharedFramework);
    private static readonly Lock RegistrationLock = new();
    private static bool _registered;

    /// <summary>
    /// Makes the SDK's Razor compiler assemblies loadable when they are not next to the application (the CLI). Throws
    /// <see cref="InvalidOperationException"/> when no SDK with a Razor compiler is found.
    /// </summary>
    public static void EnsureLoadable()
    {
        lock (RegistrationLock)
        {
            if (_registered)
            {
                return;
            }

            if (
                CompilerAssemblies.All(name =>
                    File.Exists(Path.Combine(AppContext.BaseDirectory, name + ".dll"))
                )
            )
            {
                // Copied next to the application (the oracle tests reference them directly).
                _registered = true;
                return;
            }

            var directory = CompilerDirectory.Value;
            AssemblyLoadContext.Default.Resolving += (context, name) =>
            {
                if (
                    name.Name is not { } simpleName
                    || !CompilerAssemblies.Contains(simpleName, StringComparer.Ordinal)
                )
                {
                    return null;
                }

                var path = Path.Combine(directory, simpleName + ".dll");
                return File.Exists(path) ? context.LoadFromAssemblyPath(path) : null;
            };
            _registered = true;
        }
    }

    /// <summary>The newest installed ASP.NET Core shared framework with the runtime's major version, or null.</summary>
    public static string? AspNetCoreSharedFrameworkDirectory() => SharedFramework.Value;

    private static string FindCompilerDirectory()
    {
        var root = DotnetRoot.Value
            ?? throw new InvalidOperationException(
                "The .NET installation directory was not found."
            );
        var sdks = Path.Combine(root, "sdk");
        var candidates = new List<string>();
        // Only an SDK of the runtime's major version: the Razor compiler API this assembly uses changes between them.
        if (
            SelectedSdkVersion(root) is { } selected
            && selected.StartsWith(Environment.Version.Major + ".", StringComparison.Ordinal)
        )
        {
            candidates.Add(selected);
        }

        if (Directory.Exists(sdks))
        {
            candidates.AddRange(
                Directory
                    .EnumerateDirectories(sdks)
                    .Select(Path.GetFileName)
                    .OfType<string>()
                    .Where(version =>
                        version.StartsWith(
                            Environment.Version.Major + ".",
                            StringComparison.Ordinal
                        )
                    )
                    .OrderByDescending(version => version, SdkVersionComparer.Instance)
            );
        }

        foreach (var version in candidates)
        {
            var directory = Path.Combine(
                sdks,
                version,
                "Sdks",
                "Microsoft.NET.Sdk.Razor",
                "source-generators"
            );
            if (File.Exists(Path.Combine(directory, CompilerAssemblies[0] + ".dll")))
            {
                return directory;
            }
        }

        throw new InvalidOperationException(
            $"No .NET {Environment.Version.Major} SDK with a Razor compiler was found under {sdks}. The compile check needs the .NET SDK."
        );
    }

    /// <summary>The SDK version <c>dotnet --version</c> reports in the current directory, or null.</summary>
    private static string? SelectedSdkVersion(string root)
    {
        var executable = Path.Combine(root, OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet");
        if (!File.Exists(executable))
        {
            return null;
        }

        try
        {
            using var process = Process.Start(
                new ProcessStartInfo(executable, "--version")
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                }
            );
            if (process is null)
            {
                return null;
            }

            var output = process.StandardOutput.ReadToEnd().Trim();
            process.StandardError.ReadToEnd();
            return process.WaitForExit(30_000) && process.ExitCode == 0 && output.Length > 0
                ? output
                : null;
        }
        catch (Exception exception)
            when (exception
                    is System.ComponentModel.Win32Exception
                        or InvalidOperationException
                        or IOException
            )
        {
            return null;
        }
    }

    private static string? FindAspNetCoreSharedFramework()
    {
        if (DotnetRoot.Value is not { } root)
        {
            return null;
        }

        var shared = Path.Combine(root, "shared", "Microsoft.AspNetCore.App");
        if (!Directory.Exists(shared))
        {
            return null;
        }

        return Directory
            .EnumerateDirectories(shared)
            .Where(directory =>
                Path.GetFileName(directory)
                    .StartsWith(Environment.Version.Major + ".", StringComparison.Ordinal)
            )
            .OrderByDescending(Path.GetFileName, SdkVersionComparer.Instance)
            .FirstOrDefault();
    }

    /// <summary>The .NET installation: <c>DOTNET_ROOT</c>, or the directory three levels above the running runtime.</summary>
    private static string? FindDotnetRoot()
    {
        if (
            Environment.GetEnvironmentVariable("DOTNET_ROOT") is { Length: > 0 } fromEnvironment
            && Directory.Exists(Path.Combine(fromEnvironment, "sdk"))
        )
        {
            return fromEnvironment;
        }

        // <root>/shared/Microsoft.NETCore.App/<version>/
        var runtime = Path.GetDirectoryName(typeof(object).Assembly.Location);
        var root = runtime is null
            ? null
            : Path.GetFullPath(Path.Combine(runtime, "..", "..", ".."));
        return root is not null && Directory.Exists(Path.Combine(root, "shared")) ? root : null;
    }

    /// <summary>Orders versions such as <c>10.0.404</c> and <c>10.0.100-rc.2</c> numerically, releases after previews.</summary>
    private sealed class SdkVersionComparer : IComparer<string?>
    {
        public static readonly SdkVersionComparer Instance = new();

        public int Compare(string? x, string? y)
        {
            var (xVersion, xPre) = Split(x);
            var (yVersion, yPre) = Split(y);
            var byVersion = xVersion.CompareTo(yVersion);
            if (byVersion != 0)
            {
                return byVersion;
            }

            return (xPre, yPre) switch
            {
                (null, null) => 0,
                (null, _) => 1,
                (_, null) => -1,
                _ => string.CompareOrdinal(xPre, yPre),
            };
        }

        private static (Version Version, string? Prerelease) Split(string? text)
        {
            var dash = text?.IndexOf('-') ?? -1;
            var core = dash >= 0 ? text![..dash] : text ?? "";
            return (
                Version.TryParse(core, out var version) ? version : new Version(),
                dash >= 0 ? text![(dash + 1)..] : null
            );
        }
    }
}
