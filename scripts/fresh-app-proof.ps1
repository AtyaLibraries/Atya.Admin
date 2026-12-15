#!/usr/bin/env pwsh
<#
.SYNOPSIS
  Proves the packages work in a brand-new app: packs them, creates an app with `dotnet new web`, installs the
  packages, uses the README "Quick start" Program.cs verbatim, writes its SQL scripts, runs it against PostgreSQL
  and smoke-tests it.

.DESCRIPTION
  Needs an EMPTY PostgreSQL database. Configuration comes from environment variables (nothing is hard-coded):
    ATYA_PROOF_CONNECTION_STRING  required, Npgsql connection string of an empty database
    ATYA_PROOF_ADMIN_EMAIL        optional, bootstrap admin e-mail (default proof-admin@example.test)
  The bootstrap password is generated randomly on every run and never printed.
  Exit code is non-zero on any failure. The app process is always stopped.

.PARAMETER Version
  The N in 0.0.0-local.N. Defaults to a UTC timestamp.
.PARAMETER KeepWorkDir
  Keep the temporary app folder (logs are printed on failure either way).
#>
[CmdletBinding()]
param(
    [string]$Version = (Get-Date -AsUTC -Format 'yyyyMMddHHmmss'),
    [switch]$KeepWorkDir
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$root = Split-Path -Parent $PSScriptRoot
$packageVersion = "0.0.0-local.$Version"
$feedDir = Join-Path $root 'artifacts/packages'
$expectedModules = @('system', 'users', 'access', 'settings', 'audit', 'email', 'notes')
$packages = @('Atya.Admin.AspNetCore', 'Atya.Admin.Ui', 'Atya.Admin.Users', 'Atya.Admin.Access', 'Atya.Admin.Settings', 'Atya.Admin.Audit', 'Atya.Admin.Email', 'Atya.Admin.SystemInfo')

$connectionString = $env:ATYA_PROOF_CONNECTION_STRING
if ([string]::IsNullOrWhiteSpace($connectionString)) { throw 'Set ATYA_PROOF_CONNECTION_STRING to the connection string of an empty PostgreSQL database.' }
$adminEmail = if ($env:ATYA_PROOF_ADMIN_EMAIL) { $env:ATYA_PROOF_ADMIN_EMAIL } else { 'proof-admin@example.test' }

function New-RandomPassword {
    $sets = @('ABCDEFGHJKLMNPQRSTUVWXYZ', 'abcdefghijkmnopqrstuvwxyz', '23456789', '!#$%*+-=?@')
    $all = -join $sets
    $chars = [System.Collections.Generic.List[char]]::new()
    foreach ($set in $sets) { $chars.Add($set[[System.Security.Cryptography.RandomNumberGenerator]::GetInt32($set.Length)]) }
    while ($chars.Count -lt 28) { $chars.Add($all[[System.Security.Cryptography.RandomNumberGenerator]::GetInt32($all.Length)]) }
    -join ($chars | Sort-Object { [System.Security.Cryptography.RandomNumberGenerator]::GetInt32(1000000) })
}

function Invoke-Step([string]$Name, [scriptblock]$Action) {
    Write-Host "::group::$Name"
    try { & $Action } finally { Write-Host '::endgroup::' }
}

function Invoke-Native([string]$Description, [scriptblock]$Command) {
    & $Command 2>&1 | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "$Description failed (exit code $LASTEXITCODE)." }
}

function Get-QuickStartProgram {
    $lines = Get-Content -LiteralPath (Join-Path $root 'README.md')
    $marker = [array]::IndexOf($lines, '<!-- quick-start -->')
    if ($marker -lt 0) { throw "README.md has no '<!-- quick-start -->' marker." }
    if ($lines[$marker + 1] -notmatch '^```csharp\s*$') { throw "The line after '<!-- quick-start -->' must open a ```csharp block." }
    $code = [System.Collections.Generic.List[string]]::new()
    for ($i = $marker + 2; $i -lt $lines.Count -and $lines[$i] -notmatch '^```\s*$'; $i++) { $code.Add($lines[$i]) }
    if ($code.Count -eq 0) { throw 'The quick-start code block is empty.' }
    ($code -join "`n") + "`n"
}

$workDir = Join-Path ([System.IO.Path]::GetTempPath()) ("atya-fresh-app-" + [guid]::NewGuid().ToString('N'))
$appDir = Join-Path $workDir 'FreshApp'
$outLog = Join-Path $workDir 'app.out.log'
$errLog = Join-Path $workDir 'app.err.log'
$process = $null
$failed = $false
$savedEnv = @{}
$envNames = 'ConnectionStrings__Admin', 'Admin__Bootstrap__Email', 'Admin__Bootstrap__Password', 'ASPNETCORE_URLS', 'ASPNETCORE_ENVIRONMENT', 'DOTNET_ENVIRONMENT'

try {
    New-Item -ItemType Directory -Force -Path $workDir | Out-Null

    Invoke-Step '1. Pack to the local feed' {
        & (Join-Path $PSScriptRoot 'pack-local.ps1') -Version $Version -OutputDir $feedDir
        if (-not $?) { throw 'pack-local.ps1 failed.' }
        foreach ($p in $packages) {
            if (-not (Test-Path (Join-Path $feedDir "$p.$packageVersion.nupkg"))) { throw "Package $p.$packageVersion.nupkg was not produced." }
        }
    }

    Invoke-Step '2. Create a brand-new web app' {
        Invoke-Native 'dotnet new web' { dotnet new web -n FreshApp -o $appDir --no-restore }
        $nugetConfig = @"
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="atya-local" value="$feedDir" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
</configuration>
"@
        Set-Content -LiteralPath (Join-Path $appDir 'nuget.config') -Value $nugetConfig -Encoding utf8
    }

    Invoke-Step '3. Add the packages' {
        foreach ($p in $packages) {
            Invoke-Native "dotnet add package $p" { dotnet add $appDir package $p --version $packageVersion }
        }
    }

    Invoke-Step '4. Use the README quick-start Program.cs verbatim' {
        Set-Content -LiteralPath (Join-Path $appDir 'Program.cs') -Value (Get-QuickStartProgram) -NoNewline -Encoding utf8
        Invoke-Native 'dotnet build' { dotnet build $appDir -c Release }
    }

    Invoke-Step '4b. Write the production SQL with the built app, without a database' {
        $sqlDir = Join-Path $workDir 'sql'
        $dll = Join-Path $appDir 'bin/Release/net10.0/FreshApp.dll'
        Invoke-Native 'atya-admin sql' { dotnet $dll atya-admin sql --output $sqlDir }
        foreach ($schema in @('identity', 'profile', 'settings', 'audit', 'email')) {
            if (-not (Test-Path (Join-Path $sqlDir "$schema.sql"))) { throw "atya-admin sql did not write $schema.sql." }
        }
    }

    $password = New-RandomPassword
    $listener = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
    $listener.Start(); $port = $listener.LocalEndpoint.Port; $listener.Stop()
    $baseUrl = "http://127.0.0.1:$port"

    Invoke-Step '5. Run the app' {
        foreach ($n in $envNames) { $savedEnv[$n] = [Environment]::GetEnvironmentVariable($n) }
        $env:ConnectionStrings__Admin = $connectionString
        $env:Admin__Bootstrap__Email = $adminEmail
        $env:Admin__Bootstrap__Password = $password
        $env:ASPNETCORE_URLS = $baseUrl
        # The README first run: Development, so the migrations create the schemas.
        $env:ASPNETCORE_ENVIRONMENT = 'Development'
        $env:DOTNET_ENVIRONMENT = 'Development'

        $dll = Join-Path $appDir 'bin/Release/net10.0/FreshApp.dll'
        if (-not (Test-Path $dll)) { throw "Built app not found at $dll." }
        $script:process = Start-Process dotnet -ArgumentList @($dll) -WorkingDirectory $appDir -PassThru `
            -RedirectStandardOutput $outLog -RedirectStandardError $errLog

        $deadline = (Get-Date).AddSeconds(120)
        $ready = $false
        while ((Get-Date) -lt $deadline) {
            if ($script:process.HasExited) { throw "The app exited with code $($script:process.ExitCode) before becoming ready." }
            try {
                $r = Invoke-WebRequest -Uri "$baseUrl/health/ready" -SkipHttpErrorCheck -TimeoutSec 5
                if ($r.StatusCode -eq 200) { $ready = $true; break }
            }
            catch { }
            Start-Sleep -Seconds 1
        }
        if (-not $ready) { throw '/health/ready did not return 200 within 120 seconds.' }
    }

    Invoke-Step '6. Smoke checks' {
        $ready = Invoke-WebRequest -Uri "$baseUrl/health/ready" -SkipHttpErrorCheck
        if ($ready.StatusCode -ne 200) { throw "/health/ready returned $($ready.StatusCode)." }
        Write-Host 'OK  /health/ready 200'

        $index = Invoke-WebRequest -Uri "$baseUrl/admin/" -SkipHttpErrorCheck
        if ($index.StatusCode -ne 200) { throw "/admin/ returned $($index.StatusCode)." }
        if ($index.Content -notmatch '<div id="root"|<html') { throw '/admin/ did not serve index.html.' }
        Write-Host 'OK  /admin/ serves index.html'
        $csp = $index.Headers['Content-Security-Policy']
        if ($csp) { Write-Host "OK  /admin/ has Content-Security-Policy" }
        else { throw '/admin/ has no Content-Security-Policy header.' }

        $headers = @{ 'X-Atya-Admin' = '1' }
        $body = @{ email = $adminEmail; password = $password; rememberMe = $false } | ConvertTo-Json -Compress
        $login = Invoke-WebRequest -Uri "$baseUrl/api/admin/auth/login" -Method Post -Headers $headers -ContentType 'application/json' `
            -Body $body -SessionVariable session -SkipHttpErrorCheck
        if ($login.StatusCode -ne 200) { throw "Login with the bootstrap admin returned $($login.StatusCode)." }
        Write-Host 'OK  login with the bootstrap admin'

        $manifest = Invoke-RestMethod -Uri "$baseUrl/api/admin/manifest" -WebSession $session -Headers $headers
        $ids = @($manifest.modules | ForEach-Object { $_.id })
        $missing = @($expectedModules | Where-Object { $_ -notin $ids })
        if ($missing.Count -gt 0) { throw "Manifest is missing modules: $($missing -join ', '). Found: $($ids -join ', ')." }
        Write-Host "OK  manifest lists $($ids -join ', ')"

        $page = @($manifest.pages | Where-Object { $_.id -eq 'notes.list' })
        if ($page.Count -ne 1) { throw 'Manifest does not list the page notes.list declared in Program.cs.' }
        if ($page[0].type -ne 'list' -or $page[0].route -ne '/notes' -or $page[0].list.endpoint -ne '/notes') {
            throw "The page notes.list is not the declared list page: $($page[0] | ConvertTo-Json -Depth 6 -Compress)"
        }
        Write-Host 'OK  manifest lists the page notes.list'

        $notes = Invoke-WebRequest -Uri "$baseUrl/api/admin$($page[0].list.endpoint)?page=1&pageSize=20" -WebSession $session -Headers $headers -SkipHttpErrorCheck
        if ($notes.StatusCode -ne 200) { throw "The endpoint of notes.list returned $($notes.StatusCode)." }
        $shape = $notes.Content | ConvertFrom-Json
        $missingKeys = @('items', 'pageNumber', 'pageSize', 'totalCount', 'totalPages' | Where-Object { $_ -notin $shape.PSObject.Properties.Name })
        if ($missingKeys.Count -gt 0 -or @($shape.items).Count -ne $shape.totalCount) { throw "The endpoint of notes.list did not answer in the page shape: $($notes.Content)" }
        Write-Host 'OK  the page endpoint answers 200 with the page shape'

        $audit = Invoke-RestMethod -Uri "$baseUrl/api/admin/audit?pageSize=50" -WebSession $session -Headers $headers
        $entry = @($audit.items | Where-Object { $_.action -eq 'auth.login' -and $_.actorEmail -eq $adminEmail -and $_.outcome -eq 'succeeded' })
        if ($entry.Count -eq 0) { throw 'The audit log has no successful auth.login entry for the bootstrap admin.' }
        Write-Host 'OK  audit log has the login entry'
    }

    Write-Host 'Fresh-app proof passed.'
}
catch {
    $failed = $true
    Write-Host "::error::Fresh-app proof FAILED: $($_.Exception.Message)"
    foreach ($log in @($outLog, $errLog)) {
        if (Test-Path $log) {
            Write-Host "---- $(Split-Path -Leaf $log) (last 80 lines) ----"
            Get-Content -LiteralPath $log -Tail 80 | Out-Host
        }
    }
}
finally {
    if ($process -and -not $process.HasExited) {
        Stop-Process -Id $process.Id -Force -ErrorAction SilentlyContinue
        $process.WaitForExit(10000) | Out-Null
    }
    foreach ($n in $savedEnv.Keys) { [Environment]::SetEnvironmentVariable($n, $savedEnv[$n]) }
    if (-not $KeepWorkDir -and (Test-Path $workDir)) { Remove-Item -Recurse -Force $workDir -ErrorAction SilentlyContinue }
}

if ($failed) { exit 1 }
