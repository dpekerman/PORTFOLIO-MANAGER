<#
.SYNOPSIS
    Scheduled Task action: ensures the Portfolio Manager backend is running, then triggers one
    EOD automation run. NOT elevated - runs as the logged-in user.

.DESCRIPTION
    1. GET /api/health. A healthy backend is reused as it is.
    2. If unreachable: checks whether a stale/hung process is already bound to port 5000 (e.g. a
       pre-sleep instance that survived a sleep/resume cycle in a broken, unresponsive state) and
       force-kills it, since the app's own single-instance Mutex would otherwise make a fresh
       Start-Process silently no-op against that zombie instead of actually recovering it.
    3. Starts the local build last run by start-backend.bat (`dotnet run --no-build --launch-profile
       http`), hidden and detached. Nothing is built or published here.
    4. Polls /api/health with bounded retries (2s interval, 90s cap). This readiness check is the
       SOLE authoritative success signal.
    5. Reads + DPAPI-unprotects the local automation secret and POSTs to /api/automation/trigger.
    Weekends exit immediately (neither exchange trades).

    On any failure exit, sends a best-effort alert email directly via SMTP (does not depend on the
    backend being reachable), deduped to at most one alert per Eastern-Time calendar day so a
    Task-Scheduler retry storm (see RestartCount in setup-eod-automation-task.ps1) doesn't spam
    the inbox. This is what makes a fully-missed day visible the SAME day instead of the next one.

.PARAMETER BaseUrl
    Base URL of the backend. Defaults to http://localhost:5000 (matches start-backend.bat).
#>
param(
    [string]$BaseUrl = "http://localhost:5000",
    [switch]$TestWake
)

$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "backend-port-ownership.ps1")
$logPrefix = "[EodAutomationTrigger]"
$repoDir = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$backendProjectDir = Join-Path $repoDir "backend\PortfolioManager.Api"
$correlationId = [Guid]::NewGuid().ToString("N")
$logDirectory = Join-Path $env:LOCALAPPDATA "PortfolioManager\logs"
$logFile = Join-Path $logDirectory "eod-automation-trigger-$(Get-Date -Format 'yyyy-MM-dd').log"

New-Item -ItemType Directory -Path $logDirectory -Force | Out-Null

function Write-Log($message) {
    $entry = "$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss.fff') $logPrefix [$correlationId] $message"
    Write-Host $entry
    Add-Content -LiteralPath $logFile -Value $entry -Encoding utf8
}

Write-Log "Trigger script started (test wake: $TestWake)."

# Neither exchange trades on weekends, so nothing needs starting. Holidays are left to the backend, which checks both calendars.
$easternToday = [System.TimeZoneInfo]::ConvertTimeBySystemTimeZoneId([DateTime]::UtcNow, "Eastern Standard Time")
if (-not $TestWake -and $easternToday.DayOfWeek -in @([DayOfWeek]::Saturday, [DayOfWeek]::Sunday)) {
    Write-Log "Weekend in Eastern time - nothing to do."
    exit 0
}

function Test-Healthy {
    try {
        $resp = Invoke-WebRequest -Uri "$BaseUrl/api/health" -UseBasicParsing -TimeoutSec 5
        return $resp.StatusCode -eq 200
    } catch {
        return $false
    }
}

# Detects a process already bound to the backend's port that is NOT answering /api/health (e.g. a
# pre-sleep instance left in a broken state by a sleep/resume cycle) and force-kills it. Without
# this, Start-Process below would spawn a redundant duplicate that immediately exits via the app's
# own single-instance Mutex, leaving the original unresponsive process still holding the port -
# exactly what happened on 2026-09-08 (health-check never passed within the 60s window).
function Clear-HungPortOwner {
    param([int]$Port)
    try {
        Stop-PortfolioManagerBackendPortOwners -Port $Port
    } catch {
        $reason = "Backend port ownership check failed: $($_.Exception.Message)"
        Write-Log "ERROR: $reason"
        throw $reason
    }
}

# Best-effort SMTP alert, independent of backend health (uses .NET's built-in SmtpClient - no
# MailKit dependency needed here). Reads the same EmailNotification/notification-recipients config
# the backend itself uses. Never throws - a failure to send the alert must not mask the original
# automation failure with a script crash.
function Send-FailureAlert {
    param([string]$Reason)

    try {
        $alertMarker = Join-Path $env:LOCALAPPDATA "PortfolioManager\last-trigger-failure-alert.txt"
        $etZone = [System.TimeZoneInfo]::FindSystemTimeZoneById("Eastern Standard Time")
        $todayEt = [System.TimeZoneInfo]::ConvertTimeFromUtc([DateTime]::UtcNow, $etZone).ToString("yyyy-MM-dd")

        if ((Test-Path $alertMarker) -and (Get-Content $alertMarker -Raw -ErrorAction SilentlyContinue).Trim() -eq $todayEt) {
            Write-Log "Failure alert already sent today ($todayEt) - skipping duplicate email."
            return
        }

        $cfgPath = Join-Path $backendProjectDir "appsettings.Development.json"
        if (-not (Test-Path $cfgPath)) { $cfgPath = Join-Path $backendProjectDir "appsettings.json" }
        $recipientsPath = Join-Path $env:LOCALAPPDATA "PortfolioManager\config\notification-recipients.json"
        if (-not (Test-Path $recipientsPath)) { $recipientsPath = Join-Path $backendProjectDir "notification-recipients.json" }

        if (-not (Test-Path $cfgPath) -or -not (Test-Path $recipientsPath)) {
            Write-Log "WARNING: Cannot send failure alert - config not found ($cfgPath or $recipientsPath)."
            return
        }

        $cfg = Get-Content $cfgPath -Raw | ConvertFrom-Json
        $email = $cfg.EmailNotification
        $recipients = (Get-Content $recipientsPath -Raw | ConvertFrom-Json).Emails

        if (-not $email -or -not $email.Enabled -or [string]::IsNullOrWhiteSpace($email.Username) `
                -or [string]::IsNullOrWhiteSpace($email.Password) -or -not $recipients -or $recipients.Count -eq 0) {
            Write-Log "WARNING: Email not configured/enabled - skipping failure alert."
            return
        }

        $mail = New-Object System.Net.Mail.MailMessage
        $mail.From = New-Object System.Net.Mail.MailAddress($email.FromAddress, $email.FromName)
        foreach ($to in $recipients) { $mail.To.Add($to) }
        $mail.Subject = "Portfolio Manager - EOD Automation FAILED ($todayEt)"
        $mail.IsBodyHtml = $false
        $mail.Body = @"
The scheduled EOD automation trigger failed on $todayEt and could not reach the backend.

Reason: $Reason

Today's data may be missing. Open Configuration -> Automation and click "Fix Missing Data"
to persist EOD Signals, Portfolio Snapshot and Value Screener for today in one click.

(This is an automated message from run-eod-automation-trigger.ps1. At most one alert is sent
per calendar day even if the Scheduled Task retries.)
"@

        $smtp = New-Object System.Net.Mail.SmtpClient($email.SmtpHost, [int]$email.SmtpPort)
        $smtp.EnableSsl = [bool]$email.UseStartTls
        $smtp.Credentials = New-Object System.Net.NetworkCredential($email.Username, $email.Password)
        $smtp.Send($mail)

        New-Item -ItemType Directory -Path (Split-Path $alertMarker) -Force -ErrorAction SilentlyContinue | Out-Null
        Set-Content -Path $alertMarker -Value $todayEt -NoNewline
        Write-Log "Failure alert email sent to $($recipients -join ', ')."
    } catch {
        Write-Log "WARNING: Failed to send failure alert email (non-fatal): $($_.Exception.Message)"
    }
}

# ── Step 1: reuse the running API, or start the local build that was last run ───
# Routine processing never builds, publishes or replaces a healthy API.
if (Test-Healthy) {
    $uri = [Uri]$BaseUrl
    Assert-NoBackendPortConflict -Port $uri.Port
    Write-Log "Backend already healthy at $BaseUrl."
} else {
    Write-Log "Backend not reachable - checking for a hung process before starting it."

    $uri = [Uri]$BaseUrl
    Clear-HungPortOwner -Port $uri.Port

    try {
        Start-PortfolioManagerBackend -ProjectDir $backendProjectDir
    } catch {
        $reason = "Backend could not be started: $($_.Exception.Message)"
        Write-Log "ERROR: $reason Aborting."
        Send-FailureAlert -Reason $reason
        exit 1
    }

    # ── Step 2/3: bounded health-check retries (2s interval, 90s cap) ────────
    $deadline = (Get-Date).AddSeconds(90)
    $healthy = $false
    while ((Get-Date) -lt $deadline) {
        Start-Sleep -Seconds 2
        if (Test-Healthy) { $healthy = $true; break }
    }

    if (-not $healthy) {
        $reason = "Backend did not become healthy within 90s after starting it."
        Write-Log "ERROR: $reason Aborting trigger."
        Send-FailureAlert -Reason $reason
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

# ── Step 4: read + DPAPI-unprotect the automation secret, POST the trigger ───
Add-Type -AssemblyName System.Security

$secretPath = Join-Path $env:LOCALAPPDATA "PortfolioManager\automation-secret.protected"
if (-not (Test-Path $secretPath)) {
    $reason = "No automation secret found at $secretPath. Run setup/rotate-secret from Configuration -> Automation first."
    Write-Log "ERROR: $reason Aborting."
    Send-FailureAlert -Reason $reason
    exit 1
}

$protectedBytes = [System.IO.File]::ReadAllBytes($secretPath)
$secretBytes = [System.Security.Cryptography.ProtectedData]::Unprotect(
    $protectedBytes, $null, [System.Security.Cryptography.DataProtectionScope]::CurrentUser)
$secretBase64 = [Convert]::ToBase64String($secretBytes)

try {
    $triggerEndpoint = if ($TestWake) { "trigger-test" } else { "trigger" }
    $resp = Invoke-WebRequest -Uri "$BaseUrl/api/automation/$triggerEndpoint" -Method Post `
        -Headers @{ "X-Automation-Key" = $secretBase64; "X-Automation-Correlation-Id" = $correlationId } `
        -UseBasicParsing -TimeoutSec 15
    Write-Log "Trigger POST returned $($resp.StatusCode): $($resp.Content)"
    if ($resp.Content -match '"reason"\s*:\s*"disabled"') {
        $reason = "The backend accepted the trigger but Automation is DISABLED, so no EOD run started. Enable it in Configuration -> Automation."
        Write-Log "ERROR: $reason"
        Send-FailureAlert -Reason $reason
        exit 1
    }
} catch {
    $reason = "Trigger POST failed: $($_.Exception.Message)"
    Write-Log "ERROR: $reason"
    Send-FailureAlert -Reason $reason
    exit 1
}
