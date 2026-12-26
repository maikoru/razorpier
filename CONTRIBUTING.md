# Contributing

Thanks for helping. Bug reports, fixes and documentation are all welcome.

## Ground rules

Razorpier's promise is that formatted output renders exactly like the input — verified, not
assumed. The whole project bends around that promise:

- The printer's output is re-parsed and compared structurally before a file is written
  (`src/Razorpier.Verification`); if a change makes a formatted file render differently,
  that is a bug here, even when Razor's own behavior surprised us.
- Never weaken the verifier, the oracle comparison, or a golden sample to make a test pass.
  If verification rejects an output, the printer (or the verifier's model of Razor) is wrong.
- A behavior change updates its README section in the same commit; when the README and the
  code disagree, the code is authoritative and the README is fixed.
- Files that cannot be parsed or formatted are skipped with `RZP0001`/`RZP0006` — an
  unsupported file costs a skip, never a broken file. Keep it that way.

## Layout

```
src/Razorpier.Core/           parser + printer + validation (the formatter itself)
src/Razorpier.Verification/   structural verification and the Razor compiler oracle layer
src/Razorpier.Cli/            the dotnet tool (format/check/stdin)
src/Razorpier.MsBuild/        build integration package (no C# of its own beyond targets)
tests/Razorpier.Tests/        unit tier: parser, printer, options, CLI, idempotence
tests/Razorpier.Oracle.Tests/ oracle tier: formatted output must compile to equivalent code
tests/msbuild/                end-to-end script for the MSBuild package
bench/Razorpier.Benchmarks/   BenchmarkDotNet suite + corpus throughput reporter
editors/vscode/               VS Code extension (drives the CLI through --stdin-path)
```

## Setup

You need the .NET 11 SDK (`global.json`) — the projects multi-target `net10.0;net11.0` — and
`dotnet tool restore` for CSharpier. The unit tier's compile-check tests additionally need a
.NET 10 SDK (the check uses the SDK whose major matches the runtime) and report as skipped
without it; the oracle tier tests the SDK that built it and always runs. CI installs both
majors, so no compile-check test ever passes through a skip there.

```sh
dotnet build
./verify.ps1        # exactly the PR checks: format gate, Release build, unit tests
./verify.ps1 -Full  # plus the oracle tier
```

## Formatting and analyzers

[CSharpier](https://csharpier.com) owns the layout of this repository's own C# (and its
build XML); nothing hand-tunes against it. Apply with `dotnet csharpier format .`; the
Release build and CI *check* it (Debug skips the check). Irony acknowledged, rule applied:
Razorpier is formatted by the tool it delegates C# to.

Analyzer packages (NetAnalyzers, SonarAnalyzer, Meziantou, Roslynator, AsyncFixer — versions
in `Directory.Packages.props`, wiring in `Directory.Build.props`) run in every build with
warnings-as-errors. Policy for a new finding: fix it in code, or add a line to
`.editorconfig` with a one-sentence reason. Suppressions without reasons do not get merged.
Rules that fight the codebase's structure (file-name-per-type, method length, scanner loop
shapes) are silenced with reasons, not obeyed.

## Tests

Three tiers, each existing for what the tier below cannot see:

- **Unit** (`tests/Razorpier.Tests`): parser, printer, options, CLI behavior, golden samples
  with verbatim expected output, and idempotence over every sample.
- **Oracle** (`tests/Razorpier.Oracle.Tests`): every golden formatted file is compiled with
  the real Razor compiler before and after; the generated code must render the same.
  `EmittedCode.Compare` normalizes only what Razor itself makes irrelevant.
- **Corpus** (opt-in, in both suites): set `RAZORPIER_CORPUS` to a directory of Razor files;
  every file must format without errors and idempotently, and (oracle suite) compile to
  equivalent code.

Plus `tests/msbuild/verify.ps1`, which builds a throwaway project against the packed
MSBuild integration, and the VS Code extension's own `npm test`. A change to the engine must
keep all of them green; golden samples and upstream expectations are not editable to fit code.

## Pipelines

OneFlow branching (`.github/workflows/`): `main` is the only eternal branch. Work
happens on short-lived `feature/<name>`, `fix/<name>`, `release/<version>` and
`hotfix/<version>` branches; every release is a tag. `ci.yml` (pull requests and manual dispatch)
equals `./verify.ps1`. `ci-full.yml` (main, `release/**` and `hotfix/**` pushes,
manual dispatch) runs both suites on Linux and Windows, the MSBuild end-to-end, the
VS Code tests and the corpora. Feature-branch pushes trigger nothing here. Tag
pushes run `release.yml` (see below).

## Releasing

OneFlow with MinVer: versions come from git tags, not from project files
(`release.ps1` refuses to run if a `<Version>` appears). `main` is the only permanent
branch. Release preparation and hotfixes happen on short-lived branches cut from
`main` or a release tag; the tag marks the release commit, the branch is merged
back, and publishing runs through the Release workflow on any `v*` tag - no local
`dotnet nuget push` needed.

One-time setup, in order:

1. Reserve the package IDs `Razorpier.Core`, `Razorpier.Cli` and `Razorpier.MsBuild` on
   nuget.org (first owner wins).
2. On each package ID: create a GitHub OIDC trusted publishing policy bound to
   `MaiKoru/Razorpier` and the `release.yml` workflow.
3. In this repo: Settings → Environments → create `release`, add required reviewers so a tag
   alone cannot publish; set the repository variable `NUGET_ACCOUNT` to the NuGet.org username of the
   account that created the trusted publishing policy. For this repository that is `tanhtran`, not
   the package owner display name or organization.

### Starting a release

From clean `main`, synced with `origin/main`, with entries under `## [Unreleased]`
in `CHANGELOG.md`:

```sh
./release.ps1 -DryRun          # preview target version, branch and changelog diff
./release.ps1                  # release from main (start + finish)
./release.ps1 -Version 1.2.0   # explicit version
./release.ps1 -Preview 1       # release/X.Y.Z-preview.1, tag vX.Y.Z-preview.1
```

`release.ps1` creates `release/X.Y.Z` from `main` and commits the changelog move as
`chore(release): X.Y.Z`. It runs `./verify.ps1 -Full`, tags the release branch tip
`vX.Y.Z`, merges the branch into `main` with `--no-ff`, pushes `main` and the tag
atomically, and deletes the release branch. Pushing the tag is what triggers
`release.yml`; the `release` environment must approve publishing.

To run QA or fixes on the release branch before tagging:

```sh
./release.ps1 -PrepareOnly     # creates release/X.Y.Z and commits the changelog, then stops
# test, commit fixes on release/X.Y.Z
./release.ps1                  # run on the branch: verify, tag, merge into main, push
```

Pushing a release branch runs `ci-full.yml` for QA there too. No version bump commit
exists; MinVer reads the tag.

### Hotfixes

Cut a hotfix from the release tag that needs the fix, then run the driver on it:

```sh
git switch -c hotfix/1.2.1 v1.2.0
# fix and commit; add changelog entries under [Unreleased] (or a ## [1.2.1] section)
./release.ps1 -DryRun
./release.ps1                  # verify, tag v1.2.1, merge into main, push
```

If a `release/X.Y.Z` branch for the next version is already active, merge the hotfix
into that branch instead so the next release includes the fix; the fix reaches
`main` when that release merges:

```sh
./release.ps1 -Into release/1.3.0
```

Both flows follow OneFlow: `release/*` and `hotfix/*` are short-lived, the tag marks
the released commit, and `main` remains the only long-lived branch.

The CHANGELOG is hand-written (Keep a Changelog): each `## [x.y.z]` section is the release's
announcement draft - write it the way the release should read, including migration notes for
breaking changes. Breaking changes before 1.0 ship freely, each flagged and small, with a
plain-language note (`release.ps1` refuses an empty `[Unreleased]` section when starting,
unless it can carry the previous preview's notes forward).

## Pull requests

- Branch from `main` as `feature/<name>` or `fix/<name>`; open a pull request back to
  `main`, merge (squash or rebase), and delete the branch.
- One logical change per commit, each green on its own; conventional commit messages
  (`release.ps1` derives the next release version from them).
- `./verify.ps1` passes locally; unformatted code and new warnings do not merge.
- A behavior change updates its README section in the same pull request.

By contributing you agree that your contribution is licensed under the MIT license in
`LICENSE`.
