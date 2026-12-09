#!/usr/bin/env pwsh
<#
.SYNOPSIS
  Writes one idempotent SQL migration script per database schema to artifacts/sql/{schema}.sql.
  Needs no database: dotnet ef uses the design-time factories.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$root = Split-Path -Parent $PSScriptRoot
$outDir = Join-Path $root 'artifacts/sql'
New-Item -ItemType Directory -Force -Path $outDir | Out-Null

# Explicit list: schema, project folder, DbContext class.
$contexts = @(
    @{ Schema = 'identity'; Project = 'src/Atya.Admin.AspNetCore'; Context = 'AdminIdentityDbContext' },
    @{ Schema = 'settings'; Project = 'src/Atya.Admin.Settings';   Context = 'SettingsDbContext' },
    @{ Schema = 'audit';    Project = 'src/Atya.Admin.Audit';      Context = 'AuditDbContext' },
    @{ Schema = 'email';    Project = 'src/Atya.Admin.Email';      Context = 'EmailDbContext' },
    @{ Schema = 'profile';  Project = 'src/Atya.Admin.Users';      Context = 'ProfileDbContext' }
)

Push-Location $root
try {
    dotnet tool restore | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'dotnet tool restore failed.' }

    foreach ($c in $contexts) {
        $file = Join-Path $outDir "$($c.Schema).sql"
        Write-Host "Generating $file"
        dotnet restore $c.Project | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "dotnet restore failed for $($c.Project)." }
        dotnet ef migrations script --idempotent `
            --project $c.Project --startup-project $c.Project --context $c.Context `
            --configuration Release --output $file | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "dotnet ef failed for schema '$($c.Schema)'." }
        if (-not (Test-Path $file) -or (Get-Item $file).Length -eq 0) { throw "No SQL written for schema '$($c.Schema)'." }
        # dotnet ef writes a UTF-8 BOM, which psql rejects; rewrite without it.
        [System.IO.File]::WriteAllText($file, [System.IO.File]::ReadAllText($file), [System.Text.UTF8Encoding]::new($false))
    }
}
finally {
    Pop-Location
}

Write-Host "SQL scripts written to $outDir"
