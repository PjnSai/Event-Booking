# Fails if a locked package has a licence that isn't on the allow list.
# Reads the .nuspec of every package in every packages.lock.json, direct or not.
Set-StrictMode -Version 2
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

$allow = Get-Content -Raw (Join-Path $PSScriptRoot 'licence-allow.json') | ConvertFrom-Json

$cache = (& dotnet nuget locals global-packages --list) -replace '^global-packages:\s*', ''
if ($LASTEXITCODE -ne 0) { throw "Couldn't find the NuGet package folder." }

$locks = @(Get-ChildItem -Path (Join-Path $root 'src'), (Join-Path $root 'tests') -Recurse -Filter packages.lock.json)
if ($locks.Count -eq 0) { throw 'No packages.lock.json found, so no licence was checked.' }

$packages = @{}
foreach ($lock in $locks) {
    $json = Get-Content -Raw $lock.FullName | ConvertFrom-Json
    foreach ($framework in $json.dependencies.PSObject.Properties) {
        foreach ($package in $framework.Value.PSObject.Properties) {
            if ($package.Value.type -eq 'Project') { continue }
            $key = $package.Name + '/' + $package.Value.resolved
            $packages[$key] = @{ Id = $package.Name; Version = $package.Value.resolved }
        }
    }
}

$bad = @()
foreach ($key in ($packages.Keys | Sort-Object)) {
    $id = $packages[$key].Id
    $version = $packages[$key].Version
    $nuspec = Join-Path $cache ('{0}/{1}/{0}.nuspec' -f $id.ToLowerInvariant(), $version.ToLowerInvariant())
    if (-not (Test-Path -LiteralPath $nuspec)) { throw "Missing $nuspec. Restore first." }

    [xml]$xml = Get-Content -Raw -Encoding UTF8 -LiteralPath $nuspec
    $node = $xml.SelectSingleNode("//*[local-name()='metadata']/*[local-name()='license']")
    $licence = 'none declared'
    if ($node -ne $null) {
        if ($node.GetAttribute('type') -eq 'expression') { $licence = $node.InnerText.Trim() }
        else { $licence = 'licence file ' + $node.InnerText.Trim() }
    }

    if ($allow.licences -ccontains $licence) { continue }

    # A package without a plain licence name needs its own entry, with the reason, for that exact version.
    $approved = @($allow.packages | Where-Object { $_.id -eq $id -and $_.version -eq $version })
    if ($approved.Count -eq 0) { $bad += "$id $version : $licence" }
}

if ($bad.Count -gt 0) {
    Write-Host 'Packages whose licence is not allowed:'
    $bad | ForEach-Object { Write-Host "  $_" }
    exit 1
}
Write-Host ('Licences OK: {0} packages.' -f $packages.Count)
exit 0
