#!/usr/bin/env pwsh
<#
.SYNOPSIS
  Packs the platform as 0.0.0-local.pilot, then restores, builds and tests the help desk from those packages only.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function Invoke-DotNet {
    dotnet @args
    if ($LASTEXITCODE -ne 0) { throw "dotnet $args failed." }
}

$pilot = $PSScriptRoot
$root = Split-Path -Parent $pilot

& (Join-Path $root 'scripts/pack-local.ps1') -Version pilot

# A re-packed version keeps its number, so the cached copy must go.
Get-ChildItem -Path (Join-Path $pilot 'packages') -Filter 'atya.admin.*' -Directory -ErrorAction SilentlyContinue |
    Remove-Item -Recurse -Force

# The Docker build context is pilot/, which cannot see ../artifacts, so the image gets its own copy of the feed.
$feed = Join-Path $pilot '.feed'
if (Test-Path $feed) { Remove-Item -Recurse -Force $feed }
New-Item -ItemType Directory -Path $feed | Out-Null
Copy-Item -Path (Join-Path $root 'artifacts/packages/*.0.0.0-local.pilot.nupkg') -Destination $feed

# global.json and nuget.config are read from the current folder upwards.
Push-Location $pilot
try {
    Invoke-DotNet restore HelpDesk.slnx --force
    Invoke-DotNet build HelpDesk.slnx -c Release --no-restore
    Invoke-DotNet test --project HelpDesk.Tests -c Release --no-build
}
finally { Pop-Location }
