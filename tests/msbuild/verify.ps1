$ErrorActionPreference = 'Stop'
$root = Resolve-Path "$PSScriptRoot/../.."
$id = Get-Random
$feed = Join-Path ([IO.Path]::GetTempPath()) "razorpier-feed-$id"
$work = Join-Path ([IO.Path]::GetTempPath()) "razorpier-msbuild-$id"
$version = "0.0.0-local$id"

dotnet pack "$root/src/Razorpier.MsBuild/Razorpier.MsBuild.csproj" -c Release -o $feed "-p:MinVerVersionOverride=$version"
if ($LASTEXITCODE -ne 0) { throw "pack failed" }

New-Item -ItemType Directory $work | Out-Null
Set-Content "$work/nuget.config" @"
<configuration>
  <packageSources>
    <clear />
    <add key="local" value="$feed" />
    <add key="nuget" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
</configuration>
"@
Set-Content "$work/Sample.csproj" @"
<Project Sdk="Microsoft.NET.Sdk.Razor">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
  </PropertyGroup>
  <ItemGroup>
    <SupportedPlatform Include="browser" />
    <PackageReference Include="Microsoft.AspNetCore.Components.Web" Version="10.0.0" />
    <PackageReference Include="Razorpier.MsBuild" Version="$version" PrivateAssets="all" />
  </ItemGroup>
</Project>
"@
[IO.File]::WriteAllText("$work/Widget.razor", "<div   class=`"x`"  >hi</div>`n")

dotnet build $work -p:ContinuousIntegrationBuild=true
if ($LASTEXITCODE -eq 0) { throw "Expected the CI (check) build to fail for an unformatted file" }

dotnet build $work
if ($LASTEXITCODE -ne 0) { throw "Expected the local (format) build to succeed" }

$content = [IO.File]::ReadAllText("$work/Widget.razor")
if ($content -ne "<div class=`"x`">hi</div>`n") { throw "Unexpected content after format build: $content" }

dotnet build $work -p:ContinuousIntegrationBuild=true
if ($LASTEXITCODE -ne 0) { throw "Expected the CI (check) build to pass once formatted" }

# Formatter errors: warnings in a local format build, errors in a CI check build.
# Razor compiles this file, but Razorpier rejects control flow at an attribute position in a component (RZP0001).
[IO.File]::WriteAllText("$work/Broken.razor", "<input @if (true) { <text>checked</text> } />`n")
$output = dotnet build $work --no-incremental | Out-String
Write-Host $output
if ($LASTEXITCODE -ne 0) { throw "Expected the local (format) build to succeed despite a file Razorpier cannot format" }
if ($output -notmatch 'warning RZP0001') { throw "Expected a RZP0001 warning from the local (format) build" }

dotnet build $work --no-incremental -p:ContinuousIntegrationBuild=true
if ($LASTEXITCODE -eq 0) { throw "Expected the CI (check) build to fail for a file Razorpier cannot format" }
Remove-Item "$work/Broken.razor"

# Design-time builds never touch files.
[IO.File]::WriteAllText("$work/Widget.razor", "<div   class=`"x`"  >hi</div>`n")
dotnet build $work --no-incremental -p:DesignTimeBuild=true
$content = [IO.File]::ReadAllText("$work/Widget.razor")
if ($content -ne "<div   class=`"x`"  >hi</div>`n") { throw "Design-time build changed Widget.razor: $content" }

# RazorpierFormatOnBuild=false: local builds only warn about unformatted files and never touch them.
$output = dotnet build $work --no-incremental -p:RazorpierFormatOnBuild=false | Out-String
if ($LASTEXITCODE -ne 0) { Write-Host $output; throw "Expected the local build with RazorpierFormatOnBuild=false to succeed" }
if ($output -notmatch 'warning RZP0002') { Write-Host $output; throw "Expected a RZP0002 warning with RazorpierFormatOnBuild=false" }
if ($output -match 'error RZP') { Write-Host $output; throw "Expected no RZP errors with RazorpierFormatOnBuild=false" }
$content = [IO.File]::ReadAllText("$work/Widget.razor")
if ($content -ne "<div   class=`"x`"  >hi</div>`n") { throw "RazorpierFormatOnBuild=false changed Widget.razor: $content" }

# CI builds still fail with RazorpierFormatOnBuild=false.
dotnet build $work --no-incremental -p:RazorpierFormatOnBuild=false -p:ContinuousIntegrationBuild=true
if ($LASTEXITCODE -eq 0) { throw "Expected the CI (check) build to fail with RazorpierFormatOnBuild=false" }

# Multi-target projects are formatted once (outer build), not once per target framework.
$multi = Join-Path ([IO.Path]::GetTempPath()) "razorpier-multi-$id"
New-Item -ItemType Directory $multi | Out-Null
Copy-Item "$work/nuget.config" "$multi/nuget.config"
Set-Content "$multi/Multi.csproj" @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFrameworks>net10.0;net8.0</TargetFrameworks>
    <RazorpierLogLevel>Information</RazorpierLogLevel>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Razorpier.MsBuild" Version="$version" PrivateAssets="all" />
  </ItemGroup>
</Project>
"@
[IO.File]::WriteAllText("$multi/Widget.razor", "<div   class=`"x`"  >hi</div>`n")
$output = dotnet build $multi -v:n | Out-String
if ($LASTEXITCODE -ne 0) { Write-Host $output; throw "Expected the multi-target build to succeed" }
$runs = ([regex]::Matches($output, 'Formatted \d+ of \d+ files')).Count
if ($runs -ne 1) { Write-Host $output; throw "Expected Razorpier to run once for a multi-target project, ran $runs times" }
$content = [IO.File]::ReadAllText("$multi/Widget.razor")
if ($content -ne "<div class=`"x`">hi</div>`n") { throw "Unexpected content after multi-target build: $content" }

# `dotnet build -f <tfm>` runs Razorpier exactly once too (a plain inner build, no outer build), for every target framework.
foreach ($tfm in @('net8.0', 'net10.0')) {
  [IO.File]::WriteAllText("$multi/Widget.razor", "<div   class=`"x`"  >hi</div>`n")
  $output = dotnet build $multi -f $tfm --no-incremental -v:n | Out-String
  if ($LASTEXITCODE -ne 0) { Write-Host $output; throw "Expected 'dotnet build -f $tfm' to succeed" }
  $runs = ([regex]::Matches($output, 'Formatted \d+ of \d+ files')).Count
  if ($runs -ne 1) { Write-Host $output; throw "Expected Razorpier to run once for 'dotnet build -f $tfm', ran $runs times" }
  $content = [IO.File]::ReadAllText("$multi/Widget.razor")
  if ($content -ne "<div class=`"x`">hi</div>`n") { throw "Unexpected content after 'dotnet build -f $tfm': $content" }
}

# The package ships no symbols or satellite resource folders.
$nupkg = Get-ChildItem $feed -Filter "Razorpier.MsBuild.$version.nupkg" | Select-Object -First 1
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::OpenRead($nupkg.FullName)
try {
  $unexpected = $zip.Entries | Where-Object { $_.FullName -like 'tools/cli/*' -and ($_.FullName -like '*.pdb' -or $_.FullName -match '^tools/cli/[a-zA-Z-]+/') }
  if ($unexpected) { throw "Unexpected package entries: $($unexpected.FullName -join ', ')" }

  # The bundled CLI is published for net10.0 but must start where no .NET 10 runtime is
  # installed (an SDK-11-only toolchain is common now). Framework-dependent apps default to
  # rollForward Minor, which never crosses major versions, so the package must carry the
  # major-rolling declaration — this assertion stands in for a runtime-10-less machine.
  $rcEntry = $zip.Entries | Where-Object { $_.FullName -eq 'tools/cli/Razorpier.Cli.runtimeconfig.json' }
  if (-not $rcEntry) { throw "Packed CLI is missing runtimeconfig.json" }
  $reader = New-Object IO.StreamReader($rcEntry.Open())
  $runtimeConfig = $reader.ReadToEnd()
  $reader.Dispose()
  if ($runtimeConfig -notmatch '"rollForward"\s*:\s*"Major"') {
    throw 'Packed CLI runtimeconfig.json lacks rollForward Major: it cannot start without the .NET 10 runtime installed'
  }
}
finally { $zip.Dispose() }

Write-Host "MSBuild integration OK"
