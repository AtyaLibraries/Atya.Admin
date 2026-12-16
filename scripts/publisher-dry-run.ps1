#!/usr/bin/env pwsh
<#
.SYNOPSIS
  Reproduces the central publisher's build job (AtyaLibraries/publisher, publish.yml) for one package, locally.
.DESCRIPTION
  Clones a ref of this repository into a temporary folder (so nothing from your working tree leaks in: no wwwroot, no
  bin/obj, no node_modules), then runs what the publisher's "Build and pack" action runs, with the same arguments:

      dotnet restore <solution> --verbosity minimal --locked-mode -p:RestoreLockedMode=true -m:1
      dotnet build   <solution> --configuration Release --no-restore --verbosity minimal -m:1 -p:Version=... -p:PackageVersion=...
      dotnet pack    <project>  --configuration Release --no-build --output ./artifacts/packages -p:EnablePackageValidation=true ...

  with CI=true and GITHUB_ACTIONS=true, the version taken from the tag the way the publisher does (<PackageId>/v<SemVer>),
  and the same package selection (exactly one .nupkg of that version, at most one .snupkg). It then checks the result
  with scripts/check-package.ps1. Not reproduced: the SBOM (anchore/sbom-action) and the trusted job that seals and
  pushes the bundle.

  The solution and package_project inputs are the package project itself (as for the monorepo packages), so only that
  project and its project references are restored and built, and only their lock files are needed.
.PARAMETER Package
  The package id, e.g. Atya.Admin.AspNetCore.
.PARAMETER Ref
  What to clone and check out: a branch, tag or commit of this repository (default: the commit you are on, HEAD).
  Only committed content is tested.
.PARAMETER Tag
  The release tag the publisher would receive (default: <Package>/v0.1.0-preview.1). It is only parsed for the version
  and the package prefix; it does not have to exist. If it exists in the clone, it must point at the checked-out commit.
.PARAMETER Keep
  Keep the temporary folder (its path is printed) instead of deleting it.
.EXAMPLE
  pwsh scripts/publisher-dry-run.ps1 -Package Atya.Admin.Ui
.EXAMPLE
  pwsh scripts/publisher-dry-run.ps1 -Package Atya.Admin.AspNetCore -Ref main -Tag Atya.Admin.AspNetCore/v0.1.0-preview.2
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Atya.Admin.AspNetCore', 'Atya.Admin.Ui', 'Atya.Admin.Users', 'Atya.Admin.Access',
        'Atya.Admin.Settings', 'Atya.Admin.Audit', 'Atya.Admin.Email', 'Atya.Admin.SystemInfo')][string]$Package,
    [string]$Ref = 'HEAD',
    [string]$Tag,
    [switch]$Keep
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$repoRoot = Split-Path -Parent $PSScriptRoot
if (-not $Tag) { $Tag = "$Package/v0.1.0-preview.1" }

# Same rules as the publisher's ConvertTo-CanonicalReleaseRef: v<semver> or <PackageId>/v<semver>, optional refs/tags/.
$tagName = if ($Tag -cmatch '^refs/tags/(.+)$') { $Matches[1] } else { $Tag }
if ($tagName -cnotmatch '^([^/]+)/v(.+)$') { throw "The tag '$Tag' is not <PackageId>/v<SemVer>." }
$tagPrefix = $Matches[1]
$version = $Matches[2]
$num = '(?:0|[1-9][0-9]*)'
$pre = '(?:0|[1-9][0-9]*|[0-9A-Za-z-]*[A-Za-z-][0-9A-Za-z-]*)'
if ($version -cnotmatch "^$num\.$num\.$num(?:-$pre(?:\.$pre)*)?$") { throw "The tag '$Tag' has no supported semantic version." }
if ($tagPrefix -cne $Package) { throw "The tag prefix '$tagPrefix' does not equal the package id '$Package'." }

# The inputs for the publisher, and the commands, as the README ("Releasing") lists them.
$projectPath = "src/$Package/$Package.csproj"
$solution = $projectPath
$packageProject = $projectPath
$globalJson = 'global.json'

$work = Join-Path ([IO.Path]::GetTempPath()) ("atya-admin-dryrun-" + [Guid]::NewGuid().ToString('N').Substring(0, 8))
$source = Join-Path $work 'source'
New-Item -ItemType Directory -Path $work | Out-Null
$started = Get-Date

try {
    Write-Host "== Publisher dry run: $Package $version (tag $Tag, ref $Ref)"
    Write-Host "   solution=$solution package_project=$packageProject global_json=$globalJson"

    Write-Host '== Checkout package source (clean clone, like actions/checkout with fetch-depth 0)'
    git clone --quiet --no-local $repoRoot $source
    if ($LASTEXITCODE -ne 0) { throw 'git clone failed.' }
    Push-Location $source
    try {
        # The tags of the source repository are fetched by the publisher; HEAD of a local ref is enough here.
        $resolved = (git -C $repoRoot rev-parse --verify "$Ref^{commit}").Trim()
        if ($LASTEXITCODE -ne 0) { throw "Cannot resolve ref '$Ref' in $repoRoot." }
        git checkout --quiet --detach $resolved
        if ($LASTEXITCODE -ne 0) { throw "The clone does not have commit $resolved (is it committed?)." }
        $tagCommit = (git rev-list -n 1 "refs/tags/$tagName" 2>$null)
        if ($LASTEXITCODE -eq 0 -and $tagCommit -and $tagCommit.Trim() -ne $resolved) { throw "The tag $tagName exists but points at $tagCommit, not at $resolved." }
        # The real checkout comes from GitHub, so origin is the GitHub URL; SourceLink reads it.
        git remote set-url origin https://github.com/AtyaLibraries/Atya.Admin
        $commit = (git rev-parse HEAD).Trim()
        Write-Host "   commit $commit"

        Write-Host '== Setup .NET (global.json)'
        $sdkPin = (Get-Content -Raw $globalJson | ConvertFrom-Json).sdk.version
        Write-Host "   global.json pins SDK $sdkPin; using $(dotnet --version)"

        # Like a GitHub-hosted runner.
        $env:CI = 'true'
        $env:GITHUB_ACTIONS = 'true'
        $env:PACKAGE_VERSION = $version
        $versionArgs = @("-p:Version=$version", "-p:PackageVersion=$version", "-p:MinVerVersionOverride=$version")

        Write-Host '== Restore'
        dotnet restore $solution --verbosity minimal --locked-mode -p:RestoreLockedMode=true -m:1
        if ($LASTEXITCODE -ne 0) { throw 'dotnet restore failed.' }

        Write-Host '== Build'
        dotnet build $solution --configuration Release --no-restore --verbosity minimal -m:1 @versionArgs
        if ($LASTEXITCODE -ne 0) { throw 'dotnet build failed.' }

        Write-Host '== Pack'
        $outputPath = './artifacts/packages'
        if (Test-Path -LiteralPath $outputPath) { Remove-Item -LiteralPath $outputPath -Recurse -Force }
        New-Item -ItemType Directory -Path $outputPath -Force | Out-Null
        dotnet pack $packageProject --configuration Release --no-build --output $outputPath --verbosity minimal -p:EnablePackageValidation=true @versionArgs
        if ($LASTEXITCODE -ne 0) { throw 'dotnet pack failed.' }

        Write-Host '== Locate package artifacts'
        $escaped = [regex]::Escape($version)
        $packages = @(Get-ChildItem -Path $outputPath -Filter '*.nupkg' | Where-Object { $_.Name -match "\.$escaped\.nupkg$" })
        $symbols = @(Get-ChildItem -Path $outputPath -Filter '*.snupkg' | Where-Object { $_.Name -match "\.$escaped\.snupkg$" })
        if ($packages.Count -ne 1) { throw "Expected exactly one .nupkg package, found $($packages.Count)." }
        if ($symbols.Count -ne 1) { throw "Expected exactly one .snupkg for a package with code, found $($symbols.Count)." }
        Get-ChildItem -Path $outputPath | ForEach-Object { '   {0,-52} {1,12:N0} bytes' -f $_.Name, $_.Length }

        Write-Host '== Validate (what the trusted job and nuget.org need)'
        & (Join-Path $PSScriptRoot 'check-package.ps1') -Nupkg $packages[0].FullName -ExpectedVersion $version
        if (-not $?) { throw 'Package check failed.' }
        $nupkgPath = $packages[0].FullName
        if (-not ($packages[0].Name -ceq "$Package.$version.nupkg")) { throw "Unexpected package file name $($packages[0].Name)." }

        # Keep the packages when asked; they are inside the temporary clone.
        $summary = [pscustomobject]@{
            Package = $Package; Version = $version; Tag = $Tag; Commit = $commit
            Nupkg = $packages[0].Name; Snupkg = $symbols[0].Name
            Seconds = [int]((Get-Date) - $started).TotalSeconds
        }
        if ($Keep) { $summary | Add-Member -NotePropertyName Folder -NotePropertyValue $source }
        Write-Host "== DRY RUN PASSED for $Package $version in $($summary.Seconds) s"
        $summary
    }
    finally { Pop-Location }
}
finally {
    if ($Keep) { Write-Host "Kept: $work" }
    else { Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue }
}
