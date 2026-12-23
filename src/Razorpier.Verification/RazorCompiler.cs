using System.Reflection;
using System.Text;
using Microsoft.AspNetCore.Razor.Language;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Razor;

namespace Razorpier.Verification;

/// <summary>Runs the Razor compiler from the installed .NET SDK on an in-memory file.</summary>
internal static class RazorCompiler
{
    private const string ImportsPath = "/_Imports.razor";
    private const string ViewImportsPath = "/_ViewImports.cshtml";

    /// <summary>What a Blazor project's _Imports.razor provides, so that @onclick, @bind and the Forms components resolve.</summary>
    private const string ComponentImports =
        "@using Microsoft.AspNetCore.Components\n@using Microsoft.AspNetCore.Components.Forms\n@using Microsoft.AspNetCore.Components.Web\n";

    /// <summary>
    /// The Blazor component tag helpers (components, @bind, @on..., @key, @ref, ...), discovered once from the ASP.NET
    /// Core shared framework this test project references, the way the SDK's Razor source generator discovers them.
    /// </summary>
    private static readonly Lazy<TagHelperCollection> ComponentTagHelpers = new(
        DiscoverComponentTagHelpers
    );

    /// <summary>What an MVC or Razor Pages project's _ViewImports.cshtml provides, so that asp-*, environment, partial... resolve.</summary>
    private const string ViewImports =
        "@using Microsoft.AspNetCore.Mvc\n@using Microsoft.AspNetCore.Mvc.Rendering\n@addTagHelper *, Microsoft.AspNetCore.Mvc.TagHelpers\n";

    /// <summary>
    /// The tag helpers of Microsoft.AspNetCore.Mvc.TagHelpers (selected by the in-memory _ViewImports.cshtml) and of
    /// Microsoft.AspNetCore.Mvc.Razor (the head, body and ~/ URL resolution tag helpers the MVC extensions import by
    /// default), discovered once from the ASP.NET Core shared framework.
    /// </summary>
    private static readonly Lazy<TagHelperCollection> ViewTagHelpers = new(DiscoverViewTagHelpers);

    public static string Generate(string source, bool isComponent) =>
        Generate(source, isComponent, withDefaultImports: true);

    /// <param name="withDefaultImports">False omits the default _Imports.razor (so nothing imports Microsoft.AspNetCore.Components.Web).</param>
    internal static string Generate(string source, bool isComponent, bool withDefaultImports)
    {
        var path = isComponent ? "/Test.razor" : "/Test.cshtml";
        var fileSystem = new InMemoryFileSystem(path, source, isComponent, withDefaultImports);
        var engine = RazorProjectEngine.Create(
            RazorConfiguration.Default,
            fileSystem,
            // Views need the MVC extensions (@section, @model, ...); components must not get them.
            builder =>
            {
                if (isComponent)
                {
                    builder.Features.Add(new FixedTagHelperFeature(ComponentTagHelpers.Value));
                }
                else
                {
                    Microsoft.AspNetCore.Mvc.Razor.Extensions.RazorExtensions.Register(builder);
                    builder.Features.Add(new FixedTagHelperFeature(ViewTagHelpers.Value));
                }
            }
        );
        var codeDocument = engine.Process(fileSystem.GetItem(path, fileKind: null));
        var csharpDocument = InvokeGetCSharpDocument(codeDocument);
        const BindingFlags flags =
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
        var textProperty = csharpDocument.GetType().GetProperty("Text", flags)
            ?? throw new InvalidOperationException(
                "Razor compiler API changed: RazorCSharpDocument.Text not found"
            );
        return textProperty.GetValue(csharpDocument)?.ToString()
            ?? throw new InvalidOperationException(
                "Razor compiler API changed: RazorCSharpDocument.Text is null"
            );
    }

    /// <summary>
    /// Gets the generated C# document through the compiler's own API, which changed shape between
    /// SDK majors: an instance method on the code document up to 10, a static extension method
    /// taking it in 11. The produced text is the same either way; this only finds it.
    /// </summary>
    private static object InvokeGetCSharpDocument(object codeDocument)
    {
        const BindingFlags instanceFlags =
            BindingFlags.Public
            | BindingFlags.NonPublic
            | BindingFlags.Instance
            | BindingFlags.DeclaredOnly;

        for (var type = codeDocument.GetType(); type is not null; type = type.BaseType)
        {
            var instance = type.GetMethod(
                "GetCSharpDocument",
                instanceFlags,
                null,
                Type.EmptyTypes,
                null
            );
            if (instance is not null)
            {
                return instance.Invoke(codeDocument, null)
                    ?? throw new InvalidOperationException(
                        "Razor compiler API changed: GetCSharpDocument returned null"
                    );
            }
        }

        Type[] types;
        try
        {
            types = codeDocument.GetType().Assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException exception)
        {
            types = [.. exception.Types.Where(type => type is not null)!];
        }

        foreach (var type in types)
        {
            MethodInfo? extension = null;
            try
            {
                extension = type.GetMethods(BindingFlags.Public | BindingFlags.Static)
                    .FirstOrDefault(method =>
                        method.Name == "GetCSharpDocument"
                        && method.GetParameters() is [{ } parameter]
                        && parameter.ParameterType.IsInstanceOfType(codeDocument)
                    );
            }
            catch (Exception exception)
            {
                // Probing an assembly built for another runtime: unloadable members are skipped,
                // the search continues, and a total miss still throws the API-changed error below.
                System.Diagnostics.Debug.WriteLine(exception);
            }

            if (extension is not null)
            {
                return extension.Invoke(null, [codeDocument])
                    ?? throw new InvalidOperationException(
                        "Razor compiler API changed: GetCSharpDocument returned null"
                    );
            }
        }

        throw new InvalidOperationException(
            "Razor compiler API changed: GetCSharpDocument not found"
        );
    }

    private static TagHelperCollection DiscoverComponentTagHelpers() =>
        Discover(
            name => name.StartsWith("Microsoft.AspNetCore.Components", StringComparison.Ordinal),
            "Microsoft.AspNetCore.Components.Web",
            isComponent: true,
            builder => { }
        );

    private static TagHelperCollection DiscoverViewTagHelpers()
    {
        // ITagHelper and the types the tag helpers' properties use live in these assemblies.
        string[] needed =
        [
            "Microsoft.AspNetCore.Mvc.TagHelpers",
            "Microsoft.AspNetCore.Mvc.Razor",
            "Microsoft.AspNetCore.Mvc.ViewFeatures",
            "Microsoft.AspNetCore.Mvc.Core",
            "Microsoft.AspNetCore.Mvc.Abstractions",
            "Microsoft.AspNetCore.Razor",
            "Microsoft.AspNetCore.Razor.Runtime",
            "Microsoft.AspNetCore.Html.Abstractions",
            "Microsoft.AspNetCore.Http.Abstractions",
            "Microsoft.AspNetCore.Routing",
            "Microsoft.AspNetCore.Routing.Abstractions",
            "Microsoft.AspNetCore.Hosting.Abstractions",
            "Microsoft.AspNetCore.Antiforgery",
            "Microsoft.Extensions.Primitives",
            "Microsoft.Extensions.Caching.Abstractions",
            "Microsoft.Extensions.Caching.Memory",
            "Microsoft.Extensions.FileProviders.Abstractions",
            "System.Text.Encodings.Web",
        ];
        var tagHelpers = Discover(
            name => needed.Contains(name, StringComparer.Ordinal),
            "Microsoft.AspNetCore.Mvc.TagHelpers",
            isComponent: false,
            Microsoft.AspNetCore.Mvc.Razor.Extensions.RazorExtensions.Register
        );
        var builder = new TagHelperCollection.Builder();
        foreach (var tagHelper in tagHelpers)
        {
            if (
                tagHelper.AssemblyName
                is "Microsoft.AspNetCore.Mvc.TagHelpers"
                    or "Microsoft.AspNetCore.Mvc.Razor"
            )
            {
                builder.Add(tagHelper);
            }
        }

        var result = builder.ToCollection();
        if (
            !result.Any(tagHelper =>
                tagHelper.AssemblyName == "Microsoft.AspNetCore.Mvc.TagHelpers"
            )
        )
        {
            throw new InvalidOperationException(
                "Razor tag helper discovery found no MVC tag helpers"
            );
        }

        return result;
    }

    private static TagHelperCollection Discover(
        Func<string, bool> include,
        string requiredAssembly,
        bool isComponent,
        Action<RazorProjectEngineBuilder> configure
    )
    {
        // The runtime's trusted platform assemblies, plus the installed ASP.NET Core shared framework when the process
        // does not load it (the CLI runs on Microsoft.NETCore.App only). They are read as metadata, never loaded.
        var trusted = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "").Split(
            Path.PathSeparator,
            StringSplitOptions.RemoveEmptyEntries
        );
        var trustedNames = trusted
            .Select(Path.GetFileName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var shared = SdkRazorCompiler.AspNetCoreSharedFrameworkDirectory() is { } directory
            ? Directory
                .EnumerateFiles(directory, "*.dll")
                .Where(path => !trustedNames.Contains(Path.GetFileName(path)))
            : [];
        var references = trusted
            .Concat(shared)
            .Where(path =>
            {
                var name = Path.GetFileNameWithoutExtension(path);
                return name
                        is "System.Runtime"
                            or "System.Private.CoreLib"
                            or "netstandard"
                            or "System.Linq.Expressions"
                            or "System.Collections"
                    || include(name);
            })
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToList();
        if (
            !references.Any(reference =>
                reference.Display?.EndsWith(
                    requiredAssembly + ".dll",
                    StringComparison.OrdinalIgnoreCase
                ) == true
            )
        )
        {
            throw new InvalidOperationException(
                $"{requiredAssembly}.dll not found: the ASP.NET Core shared framework is not loaded"
            );
        }

        var engine = RazorProjectEngine.Create(
            RazorConfiguration.Default,
            new InMemoryFileSystem(isComponent ? "/Test.razor" : "/Test.cshtml", "", isComponent),
            builder =>
            {
                CompilerFeatures.Register(builder);
                configure(builder);
                builder.Features.Add(
                    new DefaultMetadataReferenceFeature { References = references }
                );
                builder.Features.Add(new CompilationTagHelperFeature());
            }
        );
        var feature = engine.Engine.GetFeatures<ITagHelperFeature>().Single();
        var tagHelpers = feature.GetTagHelpers(CancellationToken.None);
        if (tagHelpers.IsEmpty)
        {
            throw new InvalidOperationException(
                $"Razor tag helper discovery found no tag helpers in {requiredAssembly}"
            );
        }

        return tagHelpers;
    }

    private sealed class FixedTagHelperFeature(TagHelperCollection tagHelpers)
        : RazorEngineFeatureBase,
            ITagHelperFeature
    {
        public TagHelperCollection GetTagHelpers(CancellationToken cancellationToken = default) =>
            tagHelpers;
    }

    private sealed class InMemoryFileSystem(
        string path,
        string source,
        bool isComponent,
        bool withDefaultImports = true
    ) : RazorProjectFileSystem
    {
        public override IEnumerable<RazorProjectItem> EnumerateItems(string basePath) => [];

        public override RazorProjectItem GetItem(string filePath, RazorFileKind? fileKind)
        {
            if (filePath == path)
            {
                return new InMemoryItem(
                    path,
                    source,
                    isComponent ? RazorFileKind.Component : RazorFileKind.Legacy,
                    exists: true
                );
            }

            // Each import is served only for its own path, never for the file under test.
            if (isComponent && withDefaultImports && filePath == ImportsPath)
            {
                return new InMemoryItem(
                    ImportsPath,
                    ComponentImports,
                    RazorFileKind.ComponentImport,
                    exists: true
                );
            }

            if (!isComponent && filePath == ViewImportsPath)
            {
                return new InMemoryItem(
                    ViewImportsPath,
                    ViewImports,
                    RazorFileKind.Legacy,
                    exists: true
                );
            }

            return new InMemoryItem(filePath, "", fileKind ?? RazorFileKind.Legacy, exists: false);
        }
    }

    private sealed class InMemoryItem(string path, string source, RazorFileKind kind, bool exists)
        : RazorProjectItem
    {
        public override string BasePath => "/";
        public override string FilePath => path;
        public override string PhysicalPath => path;
        public override bool Exists => exists;
        public override RazorFileKind FileKind => kind;

        public override Stream Read() => new MemoryStream(Encoding.UTF8.GetBytes(source));
    }
}
