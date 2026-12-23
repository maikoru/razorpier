using BenchmarkDotNet.Running;
using Razorpier.Benchmarks;

if (args is ["corpus", .. var rest])
{
    return CorpusThroughput.Run(rest);
}

BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args);
return 0;
