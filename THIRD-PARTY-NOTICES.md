# Third-party notices

Razorpier uses or is derived from the following projects.

## CSharpier

- https://github.com/belav/csharpier — MIT License, Copyright (c) Bela VanderVoort.
- Razorpier depends on the `CSharpier.Core` package to format C# regions and uses `CSharpier.MsBuild` for its
  build-time format check.
- Razorpier's Doc IR and DocPrinter (`src/Razorpier.Core/Docs`) are modeled on CSharpier's DocPrinter.

## Prettier

- https://github.com/prettier/prettier — MIT License, Copyright (c) James Long and contributors.
- The Doc IR, `fill` algorithm and HTML whitespace handling follow Prettier's design.

## Packages

- Microsoft.CodeAnalysis.CSharp (MIT), System.CommandLine (MIT), YamlDotNet (MIT), Ignore (MIT), TUnit (MIT), BenchmarkDotNet (MIT).
