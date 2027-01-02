Set-StrictMode -Version Latest

function Test-PortfolioManagerBackendProcess {
    param($Process)
    if ($Process.ProcessName -like 'PortfolioManager.Api*') { return $true }
    if ($Process.ProcessName -ne 'dotnet') { return $false }
    $commandLine = (Get-CimInstance Win32_Process -Filter "ProcessId=$($Process.Id)" -ErrorAction SilentlyContinue).CommandLine
    return $commandLine -like '*PortfolioManager.Api.dll*'
        -or $commandLine -like '*PORTFOLIO-MANAGER\backend\PortfolioManager.Api*'
}

function Get-BackendPortOwners {
    param([int]$Port)
    Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue |
        Select-Object -ExpandProperty OwningProcess -Unique |
        ForEach-Object {
            $process = Get-Process -Id $_ -ErrorAction SilentlyContinue
            if ($process) {
                [pscustomobject]@{
                    Process = $process
                    IsPortfolioManager = Test-PortfolioManagerBackendProcess $process
                }
            }
        }
}

function Stop-PortfolioManagerBackendPortOwners {
    param([int]$Port)
    $owners = @(Get-BackendPortOwners -Port $Port)
    $unknown = @($owners | Where-Object { -not $_.IsPortfolioManager })
    if ($unknown.Count -gt 0) {
        $ids = ($unknown.Process | ForEach-Object { "$($_.ProcessName):$($_.Id)" }) -join ', '
        throw "Port $Port is owned by unrelated process(es): $ids. Refusing to terminate them."
    }

    foreach ($owner in $owners) {
        Stop-Process -Id $owner.Process.Id -Force -ErrorAction Stop
    }

    $deadline = (Get-Date).AddSeconds(15)
    while ((Get-Date) -lt $deadline) {
        if (-not (Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue)) {
            return
        }
        Start-Sleep -Milliseconds 250
    }
    throw "Port $Port is still owned after application backend processes were stopped."
}

function Start-PortfolioManagerBackend {
    param([string]$ProjectDir)
    # The profile start-backend.bat uses, without rebuilding: exactly the build last run there. Never builds or publishes.
    $dll = Join-Path $ProjectDir 'bin\Debug\net10.0\PortfolioManager.Api.dll'
    if (-not (Test-Path -LiteralPath $dll)) {
        throw "No local build found at $dll. Run start-backend.bat once, then retry."
    }
    Start-Process -FilePath 'dotnet' -ArgumentList 'run --no-build --launch-profile http' -WorkingDirectory $ProjectDir -WindowStyle Hidden
}

function Assert-NoBackendPortConflict {
    param([int]$Port)
    $owners = @(Get-BackendPortOwners -Port $Port)
    $unknown = @($owners | Where-Object { -not $_.IsPortfolioManager })
    if ($unknown.Count -gt 0) {
        $ids = ($unknown.Process | ForEach-Object { "$($_.ProcessName):$($_.Id)" }) -join ', '
        throw "Port $Port is owned by unrelated process(es): $ids."
    }
    if ($owners.Count -gt 1) {
        $ids = ($owners.Process | ForEach-Object { $_.Id }) -join ', '
        throw "Port $Port has multiple Portfolio Manager backend listeners (PIDs $ids)."
    }
}
