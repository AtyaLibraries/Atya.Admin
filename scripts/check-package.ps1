#!/usr/bin/env pwsh
<#
.SYNOPSIS
  Checks one packed Atya.Admin package against what the release publisher and nuget.org need.
.DESCRIPTION
  Used by scripts/publisher-dry-run.ps1 and by the "release-pack" CI job. Throws on the first problem.
  Checks the .nupkg (id, version, MIT licence, README, icon, licence file, repository URL and commit, XML docs, the
  third-party notices of the packages that bundle third-party files, the UI assets of Atya.Admin.Ui) and the .snupkg next
  to it (SymbolsPackage type, a portable PDB whose SourceLink points at the commit recorded in the .nupkg).
.PARAMETER Nupkg
  Path of the .nupkg. The .snupkg must be next to it with the same name.
.PARAMETER ExpectedVersion
  The version the package must carry (optional).
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Nupkg,
    [string]$ExpectedVersion
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Add-Type -AssemblyName System.IO.Compression.FileSystem

function Open-Zip([string]$path) { [System.IO.Compression.ZipFile]::OpenRead((Resolve-Path -LiteralPath $path).Path) }
function Read-Entry($zip, [string]$name) {
    $entry = $zip.Entries | Where-Object { $_.FullName -eq $name } | Select-Object -First 1
    if (-not $entry) { return $null }
    $ms = [System.IO.MemoryStream]::new()
    $stream = $entry.Open()
    try { $stream.CopyTo($ms) } finally { $stream.Dispose() }
    return , $ms.ToArray()
}
function ConvertTo-Text([byte[]]$bytes) { [System.Text.Encoding]::UTF8.GetString($bytes).TrimStart([char]0xFEFF) }
function Assert-That([bool]$condition, [string]$message) { if (-not $condition) { throw "$([IO.Path]::GetFileName($Nupkg)): $message" } }

$repositoryUrlPattern = '^https://github\.com/AtyaLibraries/Atya\.Admin(\.git)?/?$'
$siblings = 'AspNetCore', 'Ui', 'Users', 'Access', 'Settings', 'Audit', 'Email', 'SystemInfo' | ForEach-Object { "Atya.Admin.$_" }

$zip = Open-Zip $Nupkg
try {
    $names = @($zip.Entries | ForEach-Object { $_.FullName })
    $nuspecName = $names | Where-Object { $_ -like '*.nuspec' -and $_ -notlike '*/*' } | Select-Object -First 1
    Assert-That ($null -ne $nuspecName) 'has no nuspec.'
    [xml]$nuspec = (ConvertTo-Text (Read-Entry $zip $nuspecName))
    $ns = [System.Xml.XmlNamespaceManager]::new($nuspec.NameTable)
    $ns.AddNamespace('n', $nuspec.DocumentElement.NamespaceURI)
    $meta = $nuspec.SelectSingleNode('/n:package/n:metadata', $ns)
    $id = $meta.SelectSingleNode('n:id', $ns).InnerText
    $version = $meta.SelectSingleNode('n:version', $ns).InnerText
    Assert-That ($siblings -contains $id) "id '$id' is not one of the eight Atya.Admin packages."
    if ($ExpectedVersion) { Assert-That ($version -ceq $ExpectedVersion) "version is '$version', expected '$ExpectedVersion'." }

    # Metadata.
    foreach ($field in 'description', 'authors', 'tags', 'projectUrl', 'copyright') {
        $node = $meta.SelectSingleNode("n:$field", $ns)
        Assert-That ($node -and $node.InnerText.Trim()) "nuspec has no $field."
    }
    $license = $meta.SelectSingleNode('n:license', $ns)
    Assert-That ($license -and $license.InnerText -ceq 'MIT' -and $license.GetAttribute('type') -eq 'expression') 'licence is not the MIT expression.'
    $readme = $meta.SelectSingleNode('n:readme', $ns)
    Assert-That ($readme -and $names -contains $readme.InnerText) 'README is not declared or not in the package.'
    $icon = $meta.SelectSingleNode('n:icon', $ns)
    Assert-That ($icon -and $names -contains $icon.InnerText) 'icon is not declared or not in the package.'
    Assert-That ($names -contains 'LICENSE') 'has no LICENSE file.'
    $repository = $meta.SelectSingleNode('n:repository', $ns)
    Assert-That ($repository -and $repository.GetAttribute('url') -match $repositoryUrlPattern) "repository url '$($repository.GetAttribute('url'))' is not the Atya.Admin repository."
    $commit = $repository.GetAttribute('commit')
    Assert-That ($commit -cmatch '^[0-9a-f]{40}$') 'repository commit is missing (SourceLink did not run).'

    # Dependencies on sibling packages carry the same version.
    foreach ($dep in $nuspec.SelectNodes('//n:dependency', $ns)) {
        if ($siblings -contains $dep.GetAttribute('id')) {
            Assert-That ($dep.GetAttribute('version') -in $version, "[$version, )") "dependency $($dep.GetAttribute('id')) is '$($dep.GetAttribute('version'))', expected a minimum of $version."
        }
    }

    # Content. Atya.Admin.Ui has an assembly too (empty), so every package has a dll and XML docs.
    Assert-That ($names -contains "lib/net10.0/$id.dll") "has no lib/net10.0/$id.dll."
    Assert-That ($names -contains "lib/net10.0/$id.xml") "has no XML documentation lib/net10.0/$id.xml."
    if ($id -eq 'Atya.Admin.Ui') {
        Assert-That ($names -contains 'staticwebassets/index.html') 'has no UI (staticwebassets/index.html): the frontend was not built before the build.'
        Assert-That (@($names | Where-Object { $_ -like 'staticwebassets/assets/*.js' }).Count -ge 1) 'has no UI script.'
        Assert-That (@($names | Where-Object { $_ -like 'staticwebassets/assets/*.woff2' }).Count -ge 1) 'has no bundled font.'
        Assert-That ($names -contains 'THIRD-PARTY-NOTICES.md') 'has no THIRD-PARTY-NOTICES.md.'
        foreach ($f in 'licenses/OFL-ibm-plex-sans.txt', 'licenses/OFL-jetbrains-mono.txt') { Assert-That ($names -contains $f) "has no $f." }
        $ofl = ConvertTo-Text (Read-Entry $zip "licenses/OFL-ibm-plex-sans.txt")
        Assert-That ($ofl -match 'SIL OPEN FONT LICENSE Version 1\.1') 'the font licence text is not the OFL 1.1.'
        Assert-That (@($names | Where-Object { $_ -like 'content/*' -or $_ -like 'contentFiles/*' }).Count -eq 0) 'ships the UI as plain content files instead of static web assets.'
    }
    if ($id -eq 'Atya.Admin.AspNetCore') { Assert-That ($names -contains 'THIRD-PARTY-NOTICES.md') 'has no THIRD-PARTY-NOTICES.md.' }
}
finally { $zip.Dispose() }

# Symbol package.
$snupkg = [IO.Path]::ChangeExtension((Resolve-Path -LiteralPath $Nupkg).Path, '.snupkg')
Assert-That (Test-Path -LiteralPath $snupkg) 'has no .snupkg next to it.'
$sz = Open-Zip $snupkg
try {
    $snames = @($sz.Entries | ForEach-Object { $_.FullName })
    $pdbName = "lib/net10.0/$id.pdb"
    Assert-That ($snames -contains $pdbName) "the .snupkg has no $pdbName."
    $snuspecName = $snames | Where-Object { $_ -like '*.nuspec' -and $_ -notlike '*/*' } | Select-Object -First 1
    [xml]$snuspec = (ConvertTo-Text (Read-Entry $sz $snuspecName))
    $sns = [System.Xml.XmlNamespaceManager]::new($snuspec.NameTable)
    $sns.AddNamespace('n', $snuspec.DocumentElement.NamespaceURI)
    Assert-That ($snuspec.SelectNodes('//n:packageType[@name="SymbolsPackage"]', $sns).Count -eq 1) 'the .snupkg is not typed SymbolsPackage.'
    Assert-That ($snuspec.SelectSingleNode('//n:version', $sns).InnerText -ceq $version) 'the .snupkg version differs.'
    Assert-That ($snuspec.SelectSingleNode('//n:repository', $sns).GetAttribute('commit') -ceq $commit) 'the .snupkg commit differs from the .nupkg.'
    $pdb = Read-Entry $sz $pdbName
    Assert-That ($pdb.Length -gt 0 -and [System.Text.Encoding]::ASCII.GetString($pdb, 0, 4) -eq 'BSJB') 'the PDB is not a portable PDB.'
    # SourceLink is JSON stored in the PDB as UTF-8: {"documents":{"<build path>/*":"https://raw.githubusercontent.com/<owner>/<repo>/<commit>/*"}}
    $text = [System.Text.Encoding]::UTF8.GetString($pdb)
    Assert-That ($text.Contains("https://raw.githubusercontent.com/AtyaLibraries/Atya.Admin/$commit/*")) 'the PDB has no SourceLink mapping to the package commit.'
}
finally { $sz.Dispose() }

Write-Host ("OK  {0} {1}  commit {2}  ({3:N0} bytes, symbols {4:N0} bytes)" -f $id, $version, $commit.Substring(0, 12), (Get-Item $Nupkg).Length, (Get-Item $snupkg).Length)
