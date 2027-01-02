<#
.SYNOPSIS
    Registers the Windows Scheduled Task that runs run-swing-alert-check.ps1 every 5 minutes on weekdays
    during the market window (09:30-16:00 ET). NOT run automatically - an explicit, opt-in step.

.DESCRIPTION
    Windows Task Scheduler is the only scheduling authority for Swing STOP/TARGET monitoring.
    Requirements for it to actually monitor: the PC is on and awake, the backend is running, the network and Yahoo
    are reachable, Automation is enabled and "SwingAlerts:Enabled" is true in the backend configuration.
    The task does not wake the machine: a sleeping or powered-off PC means no monitoring (the EOD run reports it).
    The 5-minute repetition is a monitoring target, not a delivery guarantee. Holidays are skipped by the backend.
    DST: the trigger is a floating local-time trigger on an Eastern machine, so Windows follows daylight-saving changes
    automatically; no re-registration is needed.

    Remove with: Unregister-ScheduledTask -TaskName PortfolioManagerSwingAlerts
#>
param(
    [string]$TaskName = "PortfolioManagerSwingAlerts",
    [string]$StartTimeEt = "09:30",
    [int]$IntervalMinutes = 5,
    [int]$DurationMinutes = 390,
    [string]$BaseUrl = "http://localhost:5000"
)

$ErrorActionPreference = "Stop"
$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$checkScript = Join-Path $scriptDir "run-swing-alert-check.ps1"
if (-not (Test-Path $checkScript)) { Write-Error "Check script not found: $checkScript"; exit 1 }

try { $easternTz = [System.TimeZoneInfo]::FindSystemTimeZoneById("Eastern Standard Time") }
catch { $easternTz = [System.TimeZoneInfo]::FindSystemTimeZoneById("America/New_York") }

# DST-safe: the trigger is a FLOATING local-time trigger (no UTC offset), so Windows applies Eastern daylight-saving
# changes by itself and no re-registration is ever needed. That is only correct while this machine's own time zone is
# Eastern, so refuse to register otherwise. (The backend still re-checks Eastern market hours and the trading calendar.)
if ([System.TimeZoneInfo]::Local.BaseUtcOffset -ne $easternTz.BaseUtcOffset -or
    [System.TimeZoneInfo]::Local.SupportsDaylightSavingTime -ne $easternTz.SupportsDaylightSavingTime) {
    Write-Error "This machine's time zone ($([System.TimeZoneInfo]::Local.Id)) is not US Eastern. A DST-safe local-time schedule requires an Eastern machine time zone."
    exit 1
}

$timeOfDay = [DateTime]::ParseExact($StartTimeEt, "HH:mm", $null).TimeOfDay
$startLocal = [DateTime]::Today.Add($timeOfDay)

$trigger = New-ScheduledTaskTrigger -Weekly -DaysOfWeek Monday, Tuesday, Wednesday, Thursday, Friday -At $startLocal
# New-ScheduledTaskTrigger converts -At to a UTC instant ("...Z"), which pins the trigger to a fixed UTC time and drifts an
# hour at every DST change. A StartBoundary WITHOUT any offset is a floating local-time trigger that Windows keeps at 09:30 local.
$trigger.StartBoundary = $startLocal.ToString("yyyy-MM-ddTHH:mm:ss")
$trigger.Repetition = (New-ScheduledTaskTrigger -Once -At $startLocal `
    -RepetitionInterval (New-TimeSpan -Minutes $IntervalMinutes) -RepetitionDuration (New-TimeSpan -Minutes $DurationMinutes)).Repetition

$action = New-ScheduledTaskAction -Execute "powershell.exe" `
    -Argument "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$checkScript`" -BaseUrl `"$BaseUrl`""
# No WakeToRun on purpose; IgnoreNew prevents overlapping invocations (the backend also enforces a single run).
# AllowStartIfOnBatteries/DontStopIfGoingOnBatteries: Task Scheduler's default refuses to start on battery, which would silently
# skip every check on an unplugged laptop (the task would sit "Queued").
$settings = New-ScheduledTaskSettingsSet -StartWhenAvailable -MultipleInstances IgnoreNew `
    -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit (New-TimeSpan -Minutes 4)
$principal = New-ScheduledTaskPrincipal -UserId $env:USERNAME -LogonType S4U -RunLevel Limited
$task = New-ScheduledTask -Action $action -Trigger $trigger -Settings $settings -Principal $principal

if (Get-ScheduledTask -TaskName $TaskName -ErrorAction SilentlyContinue) {
    Set-ScheduledTask -TaskName $TaskName -Action $action -Trigger $trigger -Settings $settings -Principal $principal -ErrorAction Stop | Out-Null
    Write-Host "Updated task '$TaskName'."
} else {
    Register-ScheduledTask -TaskName $TaskName -InputObject $task -ErrorAction Stop | Out-Null
    Write-Host "Registered task '$TaskName' (every $IntervalMinutes min from $StartTimeEt local Eastern time, weekdays, $DurationMinutes min window)."
}
Write-Host "Monitoring stays inert until Automation is enabled AND SwingAlerts:Enabled = true in the backend configuration."
