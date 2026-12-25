# One command that checks everything, the same on a PC and in GitHub Actions.
#   scripts/verify.ps1              build, tests and scans
#   scripts/verify.ps1 -Container   also build the container, scan it and start it
# Works on Windows PowerShell 5.1 and pwsh. Stops at the first failure.
param([switch]$Container)

Set-StrictMode -Version 2
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding $false

$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:TESTINGPLATFORM_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'

function Write-Step([string]$name) { Write-Host "`n== $name" }

# Native commands don't throw, so every one is followed by this.
function Assert-Ok([string]$what) {
    if ($LASTEXITCODE -ne 0) { throw "$what failed (exit code $LASTEXITCODE)." }
}

function Get-ToolImage([string]$name) {
    $image = (Get-Content -Raw (Join-Path $PSScriptRoot 'images.json') | ConvertFrom-Json).$name
    if ($image -cnotmatch '@sha256:[0-9a-f]{64}$') {
        throw "The $name image isn't pinned by digest. Run scripts/pin-images.ps1 in your own terminal."
    }
    return $image
}

$temp = Join-Path ([System.IO.Path]::GetTempPath()) ('verify-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $temp | Out-Null

try {
    Write-Step 'Lock files'
    $projects = @(Get-ChildItem -Path src, tests -Recurse -Filter *.csproj)
    if ($projects.Count -eq 0) { throw 'No projects found under src or tests.' }
    foreach ($project in $projects) {
        if (-not (Test-Path -LiteralPath (Join-Path $project.DirectoryName 'packages.lock.json'))) {
            throw "$($project.Name) has no packages.lock.json. Run 'dotnet restore EventBooking.slnx' and commit it."
        }
    }

    Write-Step 'Restore (locked, vulnerable packages fail)'
    & dotnet restore EventBooking.slnx --locked-mode
    Assert-Ok 'Restore'

    Write-Step 'Format'
    & dotnet format EventBooking.slnx --verify-no-changes --no-restore
    Assert-Ok 'Format check'

    Write-Step 'Build'
    & dotnet build EventBooking.slnx -c Release --no-restore
    Assert-Ok 'Build'

    Write-Step 'Browser for the end-to-end tests'
    # Playwright ships its own Node, so this works without pwsh.
    $playwright = Join-Path $root 'tests/EventBooking.EndToEndTests/bin/Release/net10.0/.playwright'
    $nodeName = 'linux-x64/node'
    if ($env:OS -eq 'Windows_NT') { $nodeName = 'win32_x64/node.exe' }
    $node = Join-Path $playwright "node/$nodeName"
    if (-not (Test-Path -LiteralPath $node)) { throw "Playwright's driver wasn't found at $node." }
    if ($env:OS -ne 'Windows_NT') {
        & chmod +x $node
        Assert-Ok 'chmod'
    }
    $install = @((Join-Path $playwright 'package/cli.js'), 'install', 'chromium')
    if ($env:GITHUB_ACTIONS -eq 'true') { $install += '--with-deps' }
    & $node $install
    Assert-Ok 'Browser install'

    Write-Step 'Tests'
    & dotnet test --solution EventBooking.slnx -c Release --no-build --minimum-expected-tests 1
    Assert-Ok 'Tests'

    Write-Step 'Secret scan'
    $gitleaks = Get-ToolImage 'gitleaks'
    $shallow = & git rev-parse --is-shallow-repository
    Assert-Ok 'git rev-parse'
    if ($shallow -ne 'false') { throw 'This clone is shallow, so history would be missed.' }

    # Scan a copy of the files git would take, never the whole folder.
    $files = @(& git -c core.quotePath=false ls-files -co --exclude-standard)
    Assert-Ok 'git ls-files'
    $copy = Join-Path $temp 'files'
    New-Item -ItemType Directory -Path $copy | Out-Null
    foreach ($file in $files) {
        # Secret files are refused by name, without being opened.
        if ($file -match '(^|/)(\.env(\.[^/]*)?|\.envrc|id_(rsa|ed25519|ecdsa))$|\.(pem|key|pfx|p12)$|\.tfstate(\.backup)?$|\.tfvars(\.json)?$|(^|/)secrets/' -and $file -notmatch '(^|/)\.env\.(example|test)$') {
            throw "A possible secret file isn't ignored: $file"
        }
        if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { continue }  # deleted but not yet committed
        $target = Join-Path $copy $file
        New-Item -ItemType Directory -Path (Split-Path -Parent $target) -Force | Out-Null
        Copy-Item -LiteralPath $file -Destination $target
    }
    & docker run --rm --network none -v "${copy}:/scan:ro" $gitleaks dir /scan --redact --no-banner
    Assert-Ok 'Secret scan of the files'

    $gitFolder = Join-Path $root '.git'
    & docker run --rm --network none -v "${gitFolder}:/repo/.git:ro" -e GIT_CONFIG_COUNT=1 -e GIT_CONFIG_KEY_0=safe.directory -e "GIT_CONFIG_VALUE_0=*" $gitleaks git /repo --redact --no-banner
    Assert-Ok 'Secret scan of the history'

    Write-Step 'Licences'
    & (Join-Path $PSScriptRoot 'licence-check.ps1')
    Assert-Ok 'Licence check'

    Write-Step 'Repository rules'
    & (Join-Path $PSScriptRoot 'repo-checks.ps1')
    Assert-Ok 'Repository rules'

    if ($Container) {
        $trivy = Get-ToolImage 'trivy'
        $tag = 'eventbooking:verify'

        Write-Step 'Container build'
        & docker build --pull -t $tag .
        Assert-Ok 'Container build'

        $user = & docker image inspect --format '{{.Config.User}}' $tag
        Assert-Ok 'Reading the image user'
        if (-not $user -or $user -match '^(0|root)(:|$)') { throw "The container runs as root (user '$user')." }
        $ports = & docker image inspect --format '{{len .Config.ExposedPorts}}' $tag
        Assert-Ok 'Reading the image ports'
        if ($ports -ne '1') { throw "The image opens $ports ports, not 1." }

        Write-Step 'Container scan (fixable HIGH and CRITICAL fail)'
        # Trivy reads a saved copy of the image, so it never gets the Docker socket.
        & docker save -o (Join-Path $temp 'app.tar') $tag
        Assert-Ok 'docker save'
        & docker run --rm -v "${temp}:/scan:ro" -v eventbooking-trivy-cache:/root/.cache/trivy $trivy image --input /scan/app.tar --severity HIGH,CRITICAL --ignore-unfixed --exit-code 1 --exit-on-eol 1 --scanners vuln,secret --no-progress --skip-version-check --disable-telemetry
        Assert-Ok 'Container scan'

        Write-Step 'Smoke test of /health'
        $id = & docker run -d -p 127.0.0.1::8080 --read-only --tmpfs /tmp --cap-drop ALL --security-opt no-new-privileges $tag
        Assert-Ok 'docker run'
        try {
            $address = @(& docker port $id 8080/tcp)[0]
            Assert-Ok 'docker port'
            $healthy = $false
            for ($attempt = 1; $attempt -le 30 -and -not $healthy; $attempt++) {
                try {
                    $response = Invoke-WebRequest -Uri "http://$address/health" -UseBasicParsing -TimeoutSec 5
                    $healthy = $response.StatusCode -eq 200 -and ([string]$response.Content).Trim() -eq 'ok'
                } catch {
                    Start-Sleep -Seconds 1
                }
            }
            if (-not $healthy) {
                & docker logs $id
                throw "/health didn't answer 'ok' within 30 tries."
            }
            Write-Host 'Health check OK.'
        } finally {
            & docker rm -f $id | Out-Null
        }
    }

    Write-Host "`nverify passed."
} finally {
    Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue
}
