using System.Text;
using Razorpier.Core;

namespace Razorpier.Benchmarks;

/// <summary>Benchmark inputs: the repository's golden samples and generated documents of a given size.</summary>
internal static class Inputs
{
    public sealed record Input(string Name, string Code, RazorFileKind Kind);

    /// <summary>The unformatted golden samples under tests/Razorpier.Tests/Samples (not the .expected files).</summary>
    public static IReadOnlyList<Input> Samples()
    {
        var root = Path.Combine(RepositoryRoot(), "tests", "Razorpier.Tests", "Samples");
        return Directory
            .EnumerateFiles(root, "*.*", SearchOption.AllDirectories)
            .Where(path => !Path.GetFileName(path).Contains(".expected.", StringComparison.Ordinal))
            .Select(path => (path, kind: RazorFileKinds.FromPath(path)))
            .Where(file => file.kind is not null)
            .OrderBy(file => file.path, StringComparer.Ordinal)
            .Select(file => new Input(
                Path.GetRelativePath(root, file.path),
                File.ReadAllText(file.path),
                file.kind!.Value
            ))
            .ToList();
    }

    /// <summary>A component with a table of <paramref name="rows"/> rows mixing markup, attributes, expressions and code.</summary>
    public static string Table(int rows)
    {
        var builder = new StringBuilder();
        builder.Append(
            "@page \"/orders\"\n@inject IOrderService Orders\n\n<h1   class=\"title\" >Orders</h1>\n"
        );
        builder.Append(
            "<table class=\"table table-striped\"><thead><tr><th>Id</th><th>Customer</th><th>Total</th><th></th></tr></thead>\n<tbody>\n"
        );
        for (var i = 0; i < rows; i++)
        {
            builder.Append(
                $"<tr   @key=\"order{i}\" class=\"@(order{i}.IsLate?\"late\":\"\")\">\n"
            );
            builder.Append(
                $"<td>@order{i}.Id</td>  <td><a href=\"/customers/@order{i}.CustomerId\"   title=\"Open customer\">@order{i}.Customer.Name</a></td>\n"
            );
            builder.Append($"<td>@order{i}.Total.ToString(\"C\")</td>\n");
            builder.Append(
                $"<td>@if(order{i}.CanCancel){{<button class=\"btn btn-sm btn-danger\" @onclick=\"()=>Cancel(order{i})\">Cancel</button>}}else{{<span>-</span>}}</td></tr>\n"
            );
        }

        builder.Append(
            "</tbody></table>\n\n@code {\n    private async Task Cancel(Order order){await Orders.CancelAsync(order.Id);}\n}\n"
        );
        return builder.ToString();
    }

    /// <summary>A component with <paramref name="depth"/> nested elements and @if blocks.</summary>
    public static string Nested(int depth)
    {
        var builder = new StringBuilder();
        for (var i = 0; i < depth; i++)
        {
            builder.Append(i % 2 == 0 ? $"<div class=\"level{i}\">" : $"@if(show{i}){{");
        }

        builder.Append("<span>leaf</span>");
        for (var i = depth - 1; i >= 0; i--)
        {
            builder.Append(i % 2 == 0 ? "</div>" : "}");
        }

        return builder.Append('\n').ToString();
    }

    private static string RepositoryRoot()
    {
        for (
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            directory is not null;
            directory = directory.Parent
        )
        {
            if (File.Exists(Path.Combine(directory.FullName, "Razorpier.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException(
            "Run the benchmarks from inside the Razorpier repository."
        );
    }
}
