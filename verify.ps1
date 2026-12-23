# =============================================================================
#  Verify — Razorpier
# -----------------------------------------------------------------------------
#  Purpose: run the pull-request checks locally, as one command, with the same
#  steps the CI (light) workflow runs. Fix what it reports before opening or
#  updating a pull request. The PR pipeline runs this script.
#
#  Usage:
#    ./verify.ps1          # PR tier: format gate, Release build, unit tests
#    ./verify.ps1 -Full    # also the oracle tier (full CI tier)
#
#  Design:
#    - Deliberately not a git hook: a Release build with analyzer packs takes
#      minutes; hooks belong to the formatter, not to whole pipelines.
#    - Steps mirror .github/workflows/ci.yml (light) exactly; -Full adds what
#      ci-full.yml runs on main, release/** and hotfix/** pushes.
#    - The compile-check tests need a .NET SDK with each runtime's major
#      version. On a machine missing one those tests report as skipped; CI
#      installs both majors, so CI never does.
# =============================================================================

[CmdletBinding()]
param(
    [switch]$Full
)

$ErrorActionPreference = 'Stop'
$root = if ($PSScriptRoot) { $PSScriptRoot } else { (Get-Location).Path }
Set-Location $root

function Step($label) { Write-Host "`n=== $label ===" -ForegroundColor Yellow }
function Die($msg)    { Write-Host "Error: $msg" -ForegroundColor Red; exit 1 }

Step "CSharpier check"
dotnet tool restore | Out-Null
dotnet csharpier check .
if ($LASTEXITCODE -ne 0) {
    Die "Formatting check failed. Run 'dotnet csharpier format .', commit the result, and re-run."
}

Step "Release build (analyzers + format gate, warnings as errors)"
dotnet build Razorpier.slnx -c Release
if ($LASTEXITCODE -ne 0) { Die "Release build failed." }

Step "Unit tests"
dotnet test --project tests/Razorpier.Tests -c Release --no-build
if ($LASTEXITCODE -ne 0) { Die "Unit tests failed." }

if ($Full) {
    Step "Razor compiler oracle tests"
    dotnet test --project tests/Razorpier.Oracle.Tests -c Release --no-build
    if ($LASTEXITCODE -ne 0) { Die "Oracle tests failed." }
}

$tier = if ($Full) { 'Full' } else { 'PR' }
Write-Host "`n$tier checks green." -ForegroundColor Green
