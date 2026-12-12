<#
.SYNOPSIS
    Scheduled Task action: one intraday Swing STOP/TARGET alert check. NOT elevated - runs as the logged-in user.

.DESCRIPTION
    POSTs to /api/automation/swing-alert-check (loopback-only + DPAPI automation secret, same guards as the EOD trigger).
    The backend fetches fresh listing quotes, evaluates planned stops, broker stops and targets, and sends at most one
    email per breach. It never starts the EOD workflow, snapshot refresh or RSI scan.

    This script does NOT start or restart the backend. If the backend is unreachable the check is simply missed, the
    failure is logged, and the EOD coverage check reports a session without a healthy check. Silence is never "healthy".

    The backend only acts when BOTH Automation is enabled (Configuration -> Automation) and "SwingAlerts:Enabled" is true.
    Exit code 0 = the backend executed (or deliberately skipped) the check; non-zero = the check could not run.
#>
param(
    [string]$BaseUrl = "http://localhost:5000"
)

$ErrorActionPreference = "Stop"
$correlationId = [Guid]::NewGuid().ToString("N")
$logDirectory = Join-Path $env:LOCALAPPDATA "PortfolioManager\logs"
$logFile = Join-Path $logDirectory "swing-alert-check-$(Get-Date -Format 'yyyy-MM-dd').log"
New-Item -ItemType Directory -Path $logDirectory -Force | Out-Null

function Write-Log($message) {
    $entry = "$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss.fff') [SwingAlertCheck] [$correlationId] $message"
    Write-Host $entry
    Add-Content -LiteralPath $logFile -Value $entry -Encoding utf8
}

try {
    $health = Invoke-WebRequest -Uri "$BaseUrl/api/health" -UseBasicParsing -TimeoutSec 5
    if ($health.StatusCode -ne 200) { throw "health returned $($health.StatusCode)" }
} catch {
    Write-Log "ERROR: backend not reachable at $BaseUrl ($($_.Exception.Message)). Check missed."
    exit 1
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
