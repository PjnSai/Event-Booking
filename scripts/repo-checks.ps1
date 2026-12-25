# Rules about the repository itself: no private documents, and everything we run is pinned.
Set-StrictMode -Version 2
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

$problems = @()

$tracked = @(& git ls-files)
if ($LASTEXITCODE -ne 0) { throw 'git ls-files failed.' }
foreach ($file in $tracked) {
    if ($file -match '\.(md|markdown)$' -and $file -cne 'README.md') {
        $problems += "Tracked document that must stay private: $file"
    }
}

# Actions: only these two, each pinned to a full commit.
$allowedActions = '^(actions/checkout|actions/setup-dotnet)@[0-9a-f]{40}$'
$workflows = @(Get-ChildItem -Path .github -Recurse -File -Include *.yml, *.yaml)
if ($workflows.Count -eq 0) { $problems += 'No workflow found in .github.' }
foreach ($workflow in $workflows) {
    foreach ($line in (Get-Content -LiteralPath $workflow.FullName)) {
        if ($line -match '^\s*#') { continue }
        if ($line -match '\buses\s*:\s*["'']?([^\s"''#}]+)') {
            if ($Matches[1] -cnotmatch $allowedActions) {
                $problems += "$($workflow.Name): action not allowed or not pinned by commit: $($Matches[1])"
            }
        }
        if ($line -match 'pull_request_target|\bsecrets\.|\bsecrets\s*:') {
            $problems += "$($workflow.Name): secrets and pull_request_target aren't allowed: $($line.Trim())"
        }
        if ($line -match '\b(image|container)\s*:\s*\S|docker://') {
            $problems += "$($workflow.Name): run images from scripts/images.json instead: $($line.Trim())"
        }
    }
}

# Container images: the Dockerfile, compose.yaml and the scan tools.
$images = @()
$stages = @()
foreach ($line in (Get-Content Dockerfile)) {
    if ($line -match '^\s*FROM\s+(?:--\S+\s+)*(\S+)(?:\s+AS\s+(\S+))?') {
        if ($stages -notcontains $Matches[1]) { $images += $Matches[1] }
        if ($Matches.ContainsKey(2)) { $stages += $Matches[2] }
    }
    if ($line -match '(?:--from=|,from=)([^\s,]+)') {
        if ($stages -notcontains $Matches[1]) { $images += $Matches[1] }
    }
    if ($line -match '^\s*#\s*syntax\s*=\s*(\S+)') { $images += $Matches[1] }
}
foreach ($line in (Get-Content compose.yaml)) {
    if ($line -match '^\s*image\s*:\s*["'']?([^\s"''#]+)') { $images += $Matches[1] }
}
$tools = Get-Content -Raw scripts/images.json | ConvertFrom-Json
foreach ($tool in $tools.PSObject.Properties) { $images += $tool.Value }

if ($images.Count -eq 0) { $problems += 'No container image found, so none was checked.' }
foreach ($image in $images) {
    if ($image -cnotmatch '@sha256:[0-9a-f]{64}$') {
        $problems += "Image not pinned by digest: $image"
    }
}

# Trivy 0.69.4 to 0.69.6 were published by an attacker (GHSA-69fq-xp46-6x23).
$badTrivy = '0\.69\.[456](?![0-9])|27f446230c60bbf0b70e008db798bd4f33b7826f9f76f756606f5417100beef3|5aaa1d7cfa9ca4649d6ffad165435c519dc836fa6e21b729a2174ad10b057d2b|425cd3e1a2846ac73944e891250377d2b03653e6f028833e30fc00c1abbc6d33'
foreach ($image in $images) {
    if ($image -match 'trivy' -and $image -match $badTrivy) { $problems += "Compromised Trivy image: $image" }
}

if ($problems.Count -gt 0) {
    $problems | ForEach-Object { Write-Host $_ }
    if ($problems -match 'PIN-ME') { Write-Host 'To pin the images, run scripts/pin-images.ps1 in your own terminal.' }
    exit 1
}
Write-Host ('Repository checks OK: {0} workflow, {1} images pinned.' -f $workflows.Count, $images.Count)
exit 0
