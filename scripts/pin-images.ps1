# Fills in every "@sha256:PIN-ME" with the digest the registry gives for that tag today.
# Run this yourself in your own terminal, from any folder. It reads public registries
# and changes Dockerfile, compose.yaml and scripts/images.json. Check 'git diff' after.
# Nothing is written unless every lookup works and the Trivy signature verifies.
Set-StrictMode -Version 2
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$files = 'Dockerfile', 'compose.yaml', 'scripts/images.json' | ForEach-Object { Join-Path $root $_ }

$pins = @{}
foreach ($file in $files) {
    foreach ($match in [regex]::Matches([IO.File]::ReadAllText($file), '([A-Za-z0-9._/-]+:[A-Za-z0-9._-]+)@sha256:PIN-ME')) {
        $pins[$match.Groups[1].Value] = $null
    }
}
if ($pins.Count -eq 0) { Write-Host 'Nothing to pin.'; exit 0 }

foreach ($image in @($pins.Keys)) {
    $digest = & docker buildx imagetools inspect $image --format '{{.Manifest.Digest}}'
    if ($LASTEXITCODE -ne 0 -or $digest -cnotmatch '^sha256:[0-9a-f]{64}$') { throw "Couldn't get a digest for $image." }
    $pins[$image] = $digest
    Write-Host "$image $digest"
}

# Check Trivy was signed by its own repository's release workflow before trusting the digest.
$trivy = @($pins.Keys | Where-Object { $_ -like 'aquasec/trivy:*' })
if ($trivy.Count -eq 1) {
    $cosignTag = 'ghcr.io/sigstore/cosign/cosign:v3.1.7'
    $cosignDigest = $pins[$cosignTag]
    if (-not $cosignDigest) { $cosignDigest = & docker buildx imagetools inspect $cosignTag --format '{{.Manifest.Digest}}' }
    & docker run --rm "$cosignTag@$cosignDigest" verify "aquasec/trivy@$($pins[$trivy[0]])" `
        --certificate-identity-regexp '^https://github\.com/aquasecurity/trivy/\.github/workflows/.+' `
        --certificate-oidc-issuer 'https://token.actions.githubusercontent.com'
    if ($LASTEXITCODE -ne 0) { throw 'The Trivy signature did not verify. Nothing was changed.' }
}

$utf8 = New-Object System.Text.UTF8Encoding $false
foreach ($file in $files) {
    $text = [IO.File]::ReadAllText($file)
    foreach ($image in $pins.Keys) { $text = $text.Replace("$image@sha256:PIN-ME", "$image@$($pins[$image])") }
    [IO.File]::WriteAllText($file, $text, $utf8)
}
Write-Host 'Pinned. Check git diff.'
