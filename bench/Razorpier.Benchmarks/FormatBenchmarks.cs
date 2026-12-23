using BenchmarkDotNet.Attributes;
using Razorpier.Core;

namespace Razorpier.Benchmarks;

/// <summary>Formats every golden sample once per operation.</summary>
[MemoryDiagnoser]
public class SampleBenchmarks
{
    private IReadOnlyList<Inputs.Input> _samples = [];

    [GlobalSetup]
    public void Setup()
    {
        _samples = Inputs.Samples();
        foreach (var sample in _samples)
        {
            if (!RazorFormatter.Format(sample.Code, kind: sample.Kind).Succeeded)
            {
                throw new InvalidOperationException($"Sample {sample.Name} does not format.");
            }
        }
    }

    [Benchmark]
    public int AllSamples()
    {
        var length = 0;
        foreach (var sample in _samples)
        {
            length += RazorFormatter.Format(sample.Code, kind: sample.Kind).Code.Length;
        }

        return length;
    }
}

/// <summary>Formats a generated component with a table of growing size: time should grow linearly with the rows.</summary>
[MemoryDiagnoser]
public class TableBenchmarks
{
    private string _code = "";

    [Params(100, 1000)]
    public int Rows { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _code = Inputs.Table(Rows);
        if (!RazorFormatter.Format(_code).Succeeded)
        {
            throw new InvalidOperationException("The generated table does not format.");
        }
    }

    [Benchmark]
    public string Table() => RazorFormatter.Format(_code).Code;
}

/// <summary>Formats generated components with growing nesting depth of elements and @if blocks.</summary>
[MemoryDiagnoser]
public class NestedBenchmarks
{
    private string _code = "";

    [Params(20, 100)]
    public int Depth { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _code = Inputs.Nested(Depth);
        if (!RazorFormatter.Format(_code).Succeeded)
        {
            throw new InvalidOperationException("The generated nested component does not format.");
        }
    }

    [Benchmark]
    public string Nested() => RazorFormatter.Format(_code).Code;
}
