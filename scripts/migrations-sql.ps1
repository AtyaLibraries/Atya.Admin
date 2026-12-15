#!/usr/bin/env pwsh
<#
.SYNOPSIS
  Writes one idempotent SQL migration script per database schema of the demo host, which has every platform module,
  to artifacts/sql/{schema}.sql. It runs the app's own command ("atya-admin sql") and needs no database.
  An app of your own has the same command: dotnet run -- atya-admin sql --output ./sql
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$root = Split-Path -Parent $PSScriptRoot
$outDir = Join-Path $root 'artifacts/sql'

dotnet run --project (Join-Path $root 'samples/Atya.Admin.DemoHost') --configuration Release --no-launch-profile -- atya-admin sql --output $outDir | Out-Host
if ($LASTEXITCODE -ne 0) { throw "atya-admin sql failed (exit code $LASTEXITCODE)." }

Write-Host "SQL scripts written to $outDir"
