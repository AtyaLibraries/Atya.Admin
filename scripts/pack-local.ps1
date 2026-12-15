#!/usr/bin/env pwsh
<#
.SYNOPSIS
  Builds the admin UI, then packs every project under src/ to artifacts/packages as version 0.0.0-local.{N}.
.PARAMETER Version
  The N in 0.0.0-local.N. Defaults to a UTC timestamp (yyyyMMddHHmmss).
.PARAMETER OutputDir
  Where the .nupkg files go. Defaults to artifacts/packages.
#>
[CmdletBinding()]
param(
    [string]$Version = (Get-Date -AsUTC -Format 'yyyyMMddHHmmss'),
    [string]$OutputDir
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$root = Split-Path -Parent $PSScriptRoot
if (-not $OutputDir) { $OutputDir = Join-Path $root 'artifacts/packages' }
$packageVersion = "0.0.0-local.$Version"

# Explicit list of packable projects.
$projects = @(
    'Atya.Admin.AspNetCore',
    'Atya.Admin.Ui',
    'Atya.Admin.Users',
    'Atya.Admin.Access',
    'Atya.Admin.Settings',
    'Atya.Admin.Audit',
    'Atya.Admin.Email',
    'Atya.Admin.SystemInfo'
)

Push-Location $root
try {
    Write-Host 'Building the admin UI'
    Push-Location (Join-Path $root 'frontend/admin')
    try {
        npm ci --ignore-scripts | Out-Host
        if ($LASTEXITCODE -ne 0) { throw 'npm ci failed.' }
        npm run build | Out-Host
        if ($LASTEXITCODE -ne 0) { throw 'npm run build failed.' }
    }
    finally { Pop-Location }

    if (-not (Test-Path (Join-Path $root 'src/Atya.Admin.Ui/wwwroot/index.html'))) {
        throw 'The UI build did not produce src/Atya.Admin.Ui/wwwroot/index.html.'
    }

    New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null
    # Remove packages of the same version only, so reruns are clean.
    Get-ChildItem -Path $OutputDir -Filter "*.$packageVersion.*" -ErrorAction SilentlyContinue | Remove-Item -Force

    foreach ($project in $projects) {
        Write-Host "Packing $project $packageVersion"
        dotnet pack "src/$project/$project.csproj" -c Release -p:Version=$packageVersion --output $OutputDir | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "dotnet pack failed for $project." }

        # The XML documentation must ship, or IntelliSense explains nothing (Atya.Admin.Ui has no assembly).
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $nupkg = Join-Path $OutputDir "$project.$packageVersion.nupkg"
        $zip = [System.IO.Compression.ZipFile]::OpenRead($nupkg)
        try {
            if ($project -ne 'Atya.Admin.Ui' -and -not ($zip.Entries | Where-Object { $_.FullName -like "lib/*/$project.xml" })) { throw "$project.$packageVersion.nupkg has no $project.xml." }
        }
        finally { $zip.Dispose() }
    }
}
finally { Pop-Location }

Write-Host "Packages written to $OutputDir (version $packageVersion)"
Get-ChildItem -Path $OutputDir -Filter "*.$packageVersion.nupkg" | ForEach-Object { '{0,-60} {1,10:N0} bytes' -f $_.Name, $_.Length }
