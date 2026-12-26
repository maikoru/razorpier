# =============================================================================
#  Release driver - Razorpier (OneFlow)
# -----------------------------------------------------------------------------
#  Follows OneFlow: one permanent branch (main), short-lived feature,
#  release/<version> and hotfix/<version> branches, and a git tag for every
#  release. No version lives in project files: MinVer derives it from tags.
#
#  Flow:
#    - ./release.ps1 on main starts release/<next-version>: cuts the branch,
#      moves [Unreleased] in CHANGELOG.md to a dated version header, verifies,
#      tags the release branch tip, merges the branch into main and deletes it.
#    - ./release.ps1 -PrepareOnly on main stops after creating release/<version>
#      and committing the changelog. QA/fixes happen on that branch; run
#      ./release.ps1 on the branch to verify, tag, merge and push.
#    - A hotfix/<version> branch cut from a release tag is finished the same
#      way. With -Into release/<next>, it merges into that active release
#      branch instead of main; the next release carries the fix to main.
#    - Tags are vX.Y.Z (MinVerTagPrefix=v). A tag push triggers release.yml
#      (NuGet OIDC publish, GitHub release) behind the `release` environment.
#
#  Usage:
#    ./release.ps1 -DryRun           # preview version, branch and changelog
#    ./release.ps1                   # start + finish a release from main
#    ./release.ps1 -PrepareOnly      # create release branch and changelog only
#    ./release.ps1 -Version 1.2.0    # explicit version when starting
#    ./release.ps1 -Preview 1        # vX.Y.Z-preview.1
#    ./release.ps1 -SkipBuild -Yes   # skip verification / confirmation
#    ./release.ps1 -Into release/1.3.0   # finish hotfix into active release
#
#  Guards:
#    - clean tree; main matches origin/main when starting; origin reachable
#    - no <Version> property anywhere: versions come from tags only (MinVer)
#    - release branch must be release/<X.Y.Z[-preview.N]> or hotfix/<X.Y.Z>
#    - no duplicate tag; non-empty [Unreleased] or existing version section
#    - ./verify.ps1 -Full is green before any tag, merge or push
#    - tag + merged target branch pushed atomically; source branch deleted
# =============================================================================

[CmdletBinding()]
param(
    [switch]$DryRun,
    [string]$Version,
    [string]$Preview,
    [switch]$SkipBuild,
    [switch]$Yes,
    [switch]$PrepareOnly,
    [string]$Into
)

$ErrorActionPreference = 'Stop'

$root = if ($PSScriptRoot) { $PSScriptRoot } else { (Get-Location).Path }
Set-Location $root

function Step($label) { Write-Host "`n=== $label ===" -ForegroundColor Yellow }
function Info($msg)   { Write-Host $msg -ForegroundColor Gray }
function Ok($msg)     { Write-Host $msg -ForegroundColor Green }
function Die($msg)    { Write-Host "Error: $msg" -ForegroundColor Red; exit 1 }

function Test-SemVer($text) { $text -match '^\d+\.\d+\.\d+(-preview\.\d+)?$' }
function ConvertTo-SemVerTag($tag) {
    if ($tag -notmatch '^v(\d+)\.(\d+)\.(\d+)(?:-preview\.(\d+))?$') { return $null }
    $preview = if ($Matches[4]) { [int]$Matches[4] } else { [int]::MaxValue }
    return [pscustomobject]@{
        Tag = $tag
        Major = [int]$Matches[1]
        Minor = [int]$Matches[2]
        Patch = [int]$Matches[3]
        Preview = $preview
    }
}
function Get-LatestTag {
    $versions = @(
        git tag --list 'v*' |
            ForEach-Object { ConvertTo-SemVerTag $_ } |
            Where-Object { $null -ne $_ }
    )
    if ($versions.Count -eq 0) { return $null }
    return ($versions | Sort-Object Major, Minor, Patch, Preview -Descending | Select-Object -First 1).Tag
}
function Test-VersionHeading($v) {
    $escaped = [regex]::Escape($v)
    return [bool](Get-Content CHANGELOG.md | Where-Object { $_ -match "^## \[$escaped\]" } | Select-Object -First 1)
}

function Reset-Changelog { git checkout -- CHANGELOG.md 2>$null | Out-Null }

# Copies the latest preview section for the same version train. Preview retries
# (0.1.0-preview.1 -> 0.1.0-preview.2) and stable promotion after previews have
# no new [Unreleased] entries, but their release notes should still carry the
# changes already listed under the preceding preview.
function Get-PreviousPreviewChangelog($v) {
    $base = $v -replace '-preview\.\d+$', ''
    $previewTag = git tag --list "v$base-preview.*" --sort=-v:refname | Select-Object -First 1
    if (-not $previewTag) { return $null }

    $prevVersion = $previewTag.Substring(1)
    $escaped = [regex]::Escape($prevVersion)
    $lines = Get-Content CHANGELOG.md
    $index = -1
    for ($i = 0; $i -lt $lines.Count; $i++) {
        if ($lines[$i] -match "^## \[$escaped\]") { $index = $i; break }
    }
    if ($index -lt 0) { return $null }

    $end = $lines.Count - 1
    for ($i = $index + 1; $i -lt $lines.Count; $i++) {
        if ($lines[$i] -match '^## ') { $end = $i - 1; break }
    }
    if ($index + 1 -gt $end) { return $null }

    $body = $lines[($index + 1)..$end]
    if (($body | Where-Object { $_.Trim() -ne '' -and $_ -notmatch '^_' }).Count -eq 0) {
        return $null
    }
    return ,$body
}

# Moves the non-empty [Unreleased] body under a dated version heading, or
# carries forward the previous preview body when [Unreleased] is empty.
function Move-UnreleasedChangelog($v, $today, $fallbackBody) {
    $lines = Get-Content CHANGELOG.md
    $unreleasedHeader = $lines | Where-Object { $_ -match '^## \[Unreleased\]' } | Select-Object -First 1
    if (-not $unreleasedHeader) { return $false }
    $unreleasedIndex = [Array]::IndexOf($lines, $unreleasedHeader)
    if ($unreleasedIndex -lt 0) { return $false }

    $unreleasedEndIndex = $lines.Count - 1
    for ($i = $unreleasedIndex + 1; $i -lt $lines.Count; $i++) {
        if ($lines[$i] -match '^## ') { $unreleasedEndIndex = $i - 1; break }
    }

    $body = @()
    if ($unreleasedIndex + 1 -le $unreleasedEndIndex) {
        $body = @($lines[($unreleasedIndex + 1)..$unreleasedEndIndex])
    }
    $hasBody = @($body | Where-Object { $_.Trim() -ne '' -and $_ -notmatch '^_' }).Count -gt 0
    if (-not $hasBody) {
        if ($fallbackBody -and @($fallbackBody).Count -gt 0) {
            $body = @($fallbackBody)
        }
        else {
            return $false
        }
    }

    $new = @()
    $new += $lines[0..$unreleasedIndex]
    $new += ''
    $new += "## [$v] - $today"
    $new += $body
    if ($unreleasedEndIndex + 1 -lt $lines.Count) {
        $new += $lines[($unreleasedEndIndex + 1)..($lines.Count - 1)]
    }
    [System.IO.File]::WriteAllText(
        (Join-Path (Get-Location) 'CHANGELOG.md'),
        (($new -join "`n") + "`n")
    )
    return $true
}

# -----------------------------------------------------------------------------
# Preconditions and mode
# -----------------------------------------------------------------------------
Step "Preconditions"

if (-not (Get-Command git -ErrorAction SilentlyContinue)) { Die "'git' is not installed or not in PATH." }

git rev-parse --verify --quiet HEAD | Out-Null
if ($LASTEXITCODE -ne 0) { Die "Repository has no commits yet." }

$branch = (git rev-parse --abbrev-ref HEAD).Trim()
if ((git status --porcelain).Length -gt 0) { Die "Working tree is not clean. Commit or stash first." }

if (-not (Test-Path Directory.Build.props)) { Die "Directory.Build.props missing - run from the repository root." }
$versionTargets = @('Directory.Build.props', 'Directory.Packages.props') + @(Get-ChildItem src, tests, bench -Recurse -Filter *.csproj -ErrorAction SilentlyContinue | ForEach-Object FullName) |
    Where-Object { Test-Path $_ }
$versioned = Select-String -Path $versionTargets -Pattern '<Version>' -SimpleMatch
if ($versioned) {
    Die "Found explicit <Version> properties (versions come from tags only):`n$($versioned | ForEach-Object { "  $($_.Path):$($_.LineNumber)" } | Out-String)"
}

if ($branch -eq 'main') {
    $mode = 'Start'
} elseif ($branch -match '^(release|hotfix)/(.+)$') {
    $mode = 'Finish'
    $branchKind = $Matches[1]
    $branchVersion = $Matches[2]
} else {
    Die "Must be on 'main', 'release/<version>' or 'hotfix/<version>' (currently on '$branch')."
}

if ($PrepareOnly -and $mode -ne 'Start') {
    Die "-PrepareOnly applies only on main; run ./release.ps1 without it to finish '$branch'."
}
if ($Into -and $mode -ne 'Finish') {
    Die "-Into applies only when finishing a release/ or hotfix/ branch."
}

if (-not $DryRun) {
    git fetch origin --prune --quiet
    if ($LASTEXITCODE -ne 0) { Die "origin is not reachable; push the repository first." }
}

Info "Branch: $branch ($mode, clean, tag-driven versions)"

# -----------------------------------------------------------------------------
# Resolve target version / release branch
# -----------------------------------------------------------------------------
Step "Resolve release version"

if ($mode -eq 'Start') {
    if ($Version -and $Version -notmatch '^\d+\.\d+\.\d+$') {
        Die "-Version must look like 1.2.3 (got '$Version')."
    }
    if ($Preview -and $Preview -notmatch '^\d+$') {
        Die "-Preview must be a positive integer (got '$Preview')."
    }

    if (-not $DryRun) {
        git rev-parse --verify --quiet refs/remotes/origin/main | Out-Null
        if ($LASTEXITCODE -ne 0) { Die "origin/main does not exist; push main first." }
        $ahead = [int](git rev-list origin/main..HEAD --count)
        $behind = [int](git rev-list HEAD..origin/main --count)
        if ($ahead -ne 0 -or $behind -ne 0) {
            Die "Local main differs from origin/main (ahead $ahead, behind $behind). Sync main before releasing."
        }
    }

    $lastTag = Get-LatestTag
    if ($Version) {
        $stableNext = $Version
        Info "Explicit -Version given; skipping the conventional-commit bump scan."
    }
    elseif (-not $lastTag) {
        $stableNext = '1.0.0'
        Info "No tags yet: first release defaults to 1.0.0. Use -Version to choose otherwise."
    }
    else {
        if (-not (Test-SemVer $lastTag.Substring(1))) {
            Die "Last tag '$lastTag' is not vX.Y.Z[-preview.N]; refusing to guess."
        }
        $parts = $lastTag.Substring(1) -split '[-.]'
        $major = [int]$parts[0]; $minor = [int]$parts[1]; $patch = [int]$parts[2]
        $wasPreview = $lastTag -match '-preview\.\d+$'

        if ($wasPreview) {
            # A preview tag is the base release in preparation: stable continues the base.
            $stableNext = "$major.$minor.$patch"
            Info "Last tag is a preview; stable release continues the $major.$minor.$patch train."
        }
        else {
            $subjects = git log "$lastTag..HEAD" --pretty=%s
            $bodies = git log "$lastTag..HEAD" --pretty=%B
            if (($bodies | Select-String -Pattern '^BREAKING[ -]CHANGE' -Quiet) -or ($subjects | Where-Object { $_ -match '^[a-z]+(\([^)]*\))?!:' })) {
                $major++; $minor = 0; $patch = 0
            }
            elseif ($subjects | Where-Object { $_ -match '^feat(\([^)]*\))?:' }) {
                $minor++; $patch = 0
            }
            else {
                $patch++
            }
            $stableNext = "$major.$minor.$patch"
        }
    }

    $v = if ($Preview) { "$stableNext-preview.$Preview" } else { $stableNext }
    $sourceBranch = "release/$v"
    $tag = "v$v"

    if (git branch --list $sourceBranch) { Die "Branch '$sourceBranch' already exists." }
    if (-not $DryRun -and (git ls-remote --heads origin $sourceBranch)) {
        Die "Remote branch 'origin/$sourceBranch' already exists."
    }
}
else {
    if ($Version -or $Preview) {
        Die "Branch '$branch' already names the version; do not pass -Version or -Preview."
    }
    if (-not (Test-SemVer $branchVersion)) {
        Die "Branch '$branch' is not $branchKind/<X.Y.Z[-preview.N]>."
    }
    $v = $branchVersion
    $sourceBranch = $branch
    $tag = "v$v"
    if ($branchKind -eq 'hotfix' -and $v -match '-preview\.') {
        Die "Hotfix branches carry a stable patch version, not a preview version."
    }
}

if (git tag --list $tag) { Die "Tag '$tag' already exists." }

$targetBranch = if ($Into) { $Into } else { 'main' }
if ($Into) {
    if ($targetBranch -eq $sourceBranch) { Die "-Into cannot name the branch being finished." }
    git show-ref --verify --quiet "refs/heads/$targetBranch"
    if ($LASTEXITCODE -ne 0) { Die "Target branch '$targetBranch' does not exist locally." }
}

Ok "Target version: $v"
Info "Source branch: $sourceBranch -> target: $targetBranch; tag: $tag"

# -----------------------------------------------------------------------------
# CHANGELOG.md: version section
# -----------------------------------------------------------------------------
Step "Update CHANGELOG.md"

if (-not (Test-Path CHANGELOG.md)) { Die "CHANGELOG.md missing." }

$today = Get-Date -Format 'yyyy-MM-dd'
$changelogMoved = $false

if (-not (Test-VersionHeading $v)) {
    $fallbackBody = Get-PreviousPreviewChangelog $v
    $changelogMoved = Move-UnreleasedChangelog $v $today $fallbackBody
    if (-not $changelogMoved) {
        if ($mode -eq 'Start') {
            Die "Add entries under [Unreleased] in CHANGELOG.md first; it is empty and no previous preview section exists to carry forward."
        }
        Die "CHANGELOG.md has no '## [$v]' section, no non-empty [Unreleased] entries and no previous preview section to carry forward."
    }
    Info "Diff:"
    git --no-pager diff --stat CHANGELOG.md
    Write-Host ''
    git --no-pager diff CHANGELOG.md | Select-Object -First 60
}

if ($DryRun) {
    if ($changelogMoved) { Reset-Changelog }
    Ok "`nDryRun - no commits, tags, merges or pushes; any preview diff was reverted."
    exit 0
}

# -----------------------------------------------------------------------------
# Confirm
# -----------------------------------------------------------------------------
if (-not $Yes) {
    Write-Host ''
    if ($mode -eq 'Start' -and $PrepareOnly) {
        $answer = Read-Host "Create $sourceBranch and commit the changelog? [y/N]"
    }
    elseif ($mode -eq 'Start') {
        $answer = Read-Host "Start $sourceBranch, verify, tag $tag, merge into $targetBranch and push? [y/N]"
    }
    else {
        $answer = Read-Host "Finish ${branch}: verify, tag $tag, merge into $targetBranch and push? [y/N]"
    }
    if ($answer -notmatch '^(y|yes)$') {
        Info "Aborted. Reverting CHANGELOG.md..."
        if ($changelogMoved) { Reset-Changelog }
        exit 1
    }
}

# -----------------------------------------------------------------------------
# Start: create release branch and commit changelog
# -----------------------------------------------------------------------------
if ($mode -eq 'Start') {
    Step "Create $sourceBranch"
    git switch -c $sourceBranch 2>&1 | Out-Null
    if ($LASTEXITCODE -ne 0) {
        if ($changelogMoved) { Reset-Changelog }
        Die "Could not create branch '$sourceBranch'."
    }
    if ($changelogMoved) {
        git add CHANGELOG.md
        git commit -q -m "chore(release): $v"
        if ($LASTEXITCODE -ne 0) { Die "git commit failed on '$sourceBranch'." }
    }
    Info "On branch $sourceBranch at $(git rev-parse --short HEAD)."

    if ($PrepareOnly) {
        Ok "`nPrepared $sourceBranch. Do QA/fixes on this branch, then run:"
        Info "  ./release.ps1                  # verify, tag, merge into main and push"
        Info "  ./release.ps1 -Into release/X  # only when finishing a hotfix into an active release"
        Info "If you push this branch, CI (full) runs there too: git push -u origin $sourceBranch"
        exit 0
    }
}
elseif ($changelogMoved) {
    git add CHANGELOG.md
    git commit -q -m "chore(release): $v"
    if ($LASTEXITCODE -ne 0) { Die "git commit failed on '$sourceBranch'." }
}

# -----------------------------------------------------------------------------
# Verify
# -----------------------------------------------------------------------------
if (-not $SkipBuild) {
    Step "Verify (./verify.ps1 -Full)"
    & ./verify.ps1 -Full
    if ($LASTEXITCODE -ne 0) {
        Die "Verification failed. '$sourceBranch' is left in place for fixes."
    }

    $changed = @(git status --porcelain)
    if ($changed.Count -gt 0) {
        Die "Verification changed files; nothing was tagged, merged or pushed:`n$($changed -join "`n")"
    }
}
else {
    Info "Skipping verification (-SkipBuild)."
}

# -----------------------------------------------------------------------------
# Tag on the release branch tip, merge back, push atomically, delete branch
# -----------------------------------------------------------------------------
Step "Tag, merge and push"

$releaseTip = (git rev-parse HEAD).Trim()

git fetch origin --prune --quiet
if ($LASTEXITCODE -ne 0) { Die "git fetch failed; '$sourceBranch' is left ready." }

git switch $targetBranch 2>&1 | Out-Null
if ($LASTEXITCODE -ne 0) { Die "Could not switch to target branch '$targetBranch'." }

git show-ref --verify --quiet "refs/remotes/origin/$targetBranch"
if ($LASTEXITCODE -eq 0) {
    git merge --ff-only "origin/$targetBranch" 2>&1 | Out-Null
    if ($LASTEXITCODE -ne 0) {
        git merge --abort 2>$null
        git switch $sourceBranch 2>&1 | Out-Null
        Die "Target branch '$targetBranch' cannot fast-forward to origin/$targetBranch."
    }
}

$mergeMessage = "Merge $sourceBranch into $targetBranch"
git merge --no-ff $sourceBranch -m $mergeMessage 2>&1 | Out-Null
if ($LASTEXITCODE -ne 0) {
    git merge --abort 2>$null
    git switch $sourceBranch 2>&1 | Out-Null
    Die "Merge of $sourceBranch into $targetBranch failed or conflicted; resolve on $sourceBranch and retry."
}

$msg = if ($v -match '-preview\.') { "Pre-release $v" } else { "Release $v" }
git tag -a $tag -m $msg $releaseTip
if ($LASTEXITCODE -ne 0) { Die "git tag failed; the merge into $targetBranch is local only." }

git push --atomic origin $targetBranch "refs/tags/$tag"
if ($LASTEXITCODE -ne 0) {
    Die "git push failed. Tag $tag and merge into $targetBranch exist locally but were not published.`nReconcile and push with: git push --atomic origin $targetBranch refs/tags/$tag"
}

git branch -d $sourceBranch 2>&1 | Out-Null
if ($LASTEXITCODE -ne 0) { Info "Warning: local branch '$sourceBranch' was not deleted; delete it manually." }

$remoteSource = git ls-remote --heads origin $sourceBranch
if ($remoteSource) {
    git push origin --delete $sourceBranch 2>&1 | Out-Null
    if ($LASTEXITCODE -ne 0) { Info "Warning: remote branch 'origin/$sourceBranch' was not deleted." }
}

Ok "`nReleased $v ($tag) - tag pushed and merged into $targetBranch."
Info "Watch it:  gh run watch  -  or Actions tab. The 'release' environment pauses for approval before publishing."
Info "Prerelease tags (...-preview.N) publish as NuGet prereleases; no config differs."
