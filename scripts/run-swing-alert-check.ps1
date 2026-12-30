<#
.SYNOPSIS
    Scheduled Task action: one intraday Swing STOP/TARGET alert check. NOT elevated - runs as the logged-in user.

.DESCRIPTION
    POSTs to /api/automation/swing-alert-check (loopback-only + DPAPI automation secret, same guards as the EOD trigger).
    The backend fetches fresh listing quotes, evaluates planned stops, broker stops and targets, and sends at most one
    email per breach. It never starts the EOD workflow, snapshot refresh or RSI scan.

    This script starts the published backend (hidden) when it is not reachable on the default local URL, then runs the check.
    If it cannot be started the check is logged as missed, and the EOD coverage check reports a session without a healthy
    check. Silence is never "healthy". The task's execution limit (4 min) covers the startup wait.

    The backend only acts when BOTH Automation is enabled (Configuration -> Automation) and "SwingAlerts:Enabled" is true.
    Exit code 0 = the backend executed (or deliberately skipped) the check; non-zero = the check could not run.
#>
param(
    [string]$BaseUrl = "http://localhost:5000"
)

$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "backend-port-ownership.ps1")
$correlationId = [Guid]::NewGuid().ToString("N")
$logDirectory = Join-Path $env:LOCALAPPDATA "PortfolioManager\logs"
$logFile = Join-Path $logDirectory "swing-alert-check-$(Get-Date -Format 'yyyy-MM-dd').log"
New-Item -ItemType Directory -Path $logDirectory -Force | Out-Null

function Write-Log($message) {
    $entry = "$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss.fff') [SwingAlertCheck] [$correlationId] $message"
    Write-Host $entry
    Add-Content -LiteralPath $logFile -Value $entry -Encoding utf8
}

function Test-Healthy {
    try { return (Invoke-WebRequest -Uri "$BaseUrl/api/health" -UseBasicParsing -TimeoutSec 5).StatusCode -eq 200 }
    catch { return $false }
}

$uri = [Uri]$BaseUrl
if ($BaseUrl -eq "http://localhost:5000") {
    try {
        $owners = @(Get-BackendPortOwners -Port $uri.Port)
        if ($owners.Count -gt 1) {
            Write-Log "Multiple backend listeners detected on port $($uri.Port); replacing application-owned instances."
            Stop-PortfolioManagerBackendPortOwners -Port $uri.Port
        } else {
            Assert-NoBackendPortConflict -Port $uri.Port
        }
    } catch {
        Write-Log "ERROR: backend port ownership check failed: $($_.Exception.Message)"
        exit 1
    }
}

if (-not (Test-Healthy)) {
    # Start the PUBLISHED build hidden and detached (same approach as the EOD trigger). Development environment is required so
    # user-secrets (Jwt, SwingAlerts:Enabled) load. Only for the local default backend; a custom BaseUrl is never started.
    $dll = Join-Path (Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)) "backend\PortfolioManager.Api\publish\PortfolioManager.Api.dll"
    if ($BaseUrl -ne "http://localhost:5000" -or -not (Test-Path $dll)) {
        Write-Log "ERROR: backend not reachable at $BaseUrl and it cannot be started automatically. Check missed."
        exit 1
    }
    Write-Log "Backend not reachable - starting the published build."
    $env:ASPNETCORE_ENVIRONMENT = "Development"
    Start-Process -FilePath "dotnet" -ArgumentList "`"$dll`"" -WorkingDirectory (Split-Path -Parent $dll) -WindowStyle Hidden
    $deadline = (Get-Date).AddSeconds(90)
    while ((Get-Date) -lt $deadline -and -not (Test-Healthy)) { Start-Sleep -Seconds 3 }
    if (-not (Test-Healthy)) {
        Write-Log "ERROR: backend did not become healthy within 90s. Check missed."
        exit 1
    }
    Write-Log "Backend became healthy."
}

$uri = [Uri]$BaseUrl
Assert-NoBackendPortConflict -Port $uri.Port
$owners = @(Get-BackendPortOwners -Port $uri.Port)
$owner = $owners | Select-Object -First 1
if ($owner) {
    Write-Log "Backend identity: PID $($owner.Process.Id), started $($owner.Process.StartTime.ToString('o')), executable $($owner.Process.Path)."
}

Add-Type -AssemblyName System.Security
$secretPath = Join-Path $env:LOCALAPPDATA "PortfolioManager\automation-secret.protected"
if (-not (Test-Path $secretPath)) {
    Write-Log "ERROR: no automation secret at $secretPath. Run setup/rotate-secret from Configuration -> Automation."
    exit 1
}
$secretBytes = [System.Security.Cryptography.ProtectedData]::Unprotect(
    [System.IO.File]::ReadAllBytes($secretPath), $null, [System.Security.Cryptography.DataProtectionScope]::CurrentUser)
$secretBase64 = [Convert]::ToBase64String($secretBytes)

try {
    $resp = Invoke-WebRequest -Uri "$BaseUrl/api/automation/swing-alert-check" -Method Post `
        -Headers @{ "X-Automation-Key" = $secretBase64; "X-Automation-Correlation-Id" = $correlationId } `
        -UseBasicParsing -TimeoutSec 120
    Write-Log "Check returned $($resp.StatusCode): $($resp.Content)"
} catch {
    $status = if ($_.Exception.Response) { [int]$_.Exception.Response.StatusCode } else { 0 }
    if ($status -eq 409) {
        Write-Log "Previous check still running; this invocation was skipped."
        exit 0
    }
    Write-Log "ERROR: check failed: $($_.Exception.Message)"
    exit 1
}
