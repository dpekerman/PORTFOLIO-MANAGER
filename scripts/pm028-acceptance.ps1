<#
  PM-028 acceptance environment. Everything runs against an ISOLATED copy of the database on a private LocalDB instance
  (default "PM028Iso") named PM028Acceptance. The live database (localhost / PortfolioManagerLocal) is never touched:
  every action re-checks the connection string and refuses anything that is not (localdb)\... + a database starting with PM028.

  Usage (from the repository root, PowerShell):
    .\scripts\pm028-acceptance.ps1 -Action Prepare         # create instance, restore the backup copy, apply the #28 schema, seed
    .\scripts\pm028-acceptance.ps1 -Action Reset           # re-seed: back to the documented starting dataset (repeatable)
    .\scripts\pm028-acceptance.ps1 -Action Backend         # publish + start the API on http://localhost:5000 against the copy (stop your normal API first)
    .\scripts\pm028-acceptance.ps1 -Action Frontend        # ng serve on http://localhost:4200 (proxies /api to localhost:5000)
    .\scripts\pm028-acceptance.ps1 -Action Replay -Session 1..5   # feed one deterministic EOD session for ACCZ.TO through the real producer
    .\scripts\pm028-acceptance.ps1 -Action VerifyCounts    # asserts the documented KPI / filter counts of the seeded dataset
    .\scripts\pm028-acceptance.ps1 -Action Drop            # delete the acceptance database and instance

  Sign in with your normal account: the copy contains your users (credentials unchanged, nothing is exposed or modified).
#>
param(
  [Parameter(Mandatory)][ValidateSet('Prepare', 'Reset', 'Backend', 'Frontend', 'Replay', 'VerifyCounts', 'Drop')][string]$Action,
  [ValidateRange(1, 5)][int]$Session = 1,
  [string]$Instance = 'PM028Iso',
  [string]$Backup = 'artifacts\PortfolioManagerLocal_pre-mho-fix_20261118.bak',
  [switch]$Force
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$Server = "(localdb)\$Instance"
$Database = 'PM028Acceptance'
$ConnectionString = "Server=$Server;Database=$Database;Trusted_Connection=True;TrustServerCertificate=True"
$sql = Join-Path $root 'database\SQL'

function Assert-Isolated([string]$cs) {
  $server = if ($cs -match '(?i)(?:Server|Data Source)=([^;]+)') { $Matches[1] } else { '' }
  $dbname = if ($cs -match '(?i)(?:Database|Initial Catalog)=([^;]+)') { $Matches[1] } else { '' }
  if ($server -notlike '(localdb)\*' -or $dbname -notlike 'PM028*') {
    throw "Refused: '$server/$dbname' is not an isolated (localdb)\* database named PM028*."
  }
}
Assert-Isolated $ConnectionString

function Invoke-Sql([string]$db, [string[]]$extra) { & sqlcmd -S $Server -d $db -E -I -b @extra; if ($LASTEXITCODE -ne 0) { throw "sqlcmd failed ($LASTEXITCODE)" } }

switch ($Action) {
  'Prepare' {
    & sqllocaldb create $Instance -s 2>$null | Out-Null; & sqllocaldb start $Instance | Out-Null
    $exists = & sqlcmd -S $Server -d master -E -h -1 -W -Q "SET NOCOUNT ON; SELECT COUNT(*) FROM sys.databases WHERE name = '$Database'"
    if ([int]$exists[0] -eq 0) {
      $dir = Join-Path $env:TEMP 'pm028iso'; New-Item -ItemType Directory -Force $dir | Out-Null
      $bak = Join-Path $root $Backup
      Invoke-Sql master @('-Q', "RESTORE DATABASE $Database FROM DISK=N'$bak' WITH MOVE 'PortfolioManagerDb' TO N'$dir\$Database.mdf', MOVE 'PortfolioManagerDb_log' TO N'$dir\$Database.ldf'")
    }
    # Bring the copy to the current schema with the EF migration script (the backup predates the last migrations).
    $script = Join-Path $env:TEMP 'pm028-ef-acceptance.sql'
    Push-Location (Join-Path $root 'backend\PortfolioManager.Api')
    dotnet ef migrations script 20261114154319_AddPm029TradingOpportunities 20261205131310_AddRecordKindAndTechnicalStatusHistory -o $script | Out-Null
    Pop-Location
    $applied = & sqlcmd -S $Server -d $Database -E -h -1 -W -Q "SET NOCOUNT ON; SELECT COUNT(*) FROM __EFMigrationsHistory WHERE MigrationId = '20261205131310_AddRecordKindAndTechnicalStatusHistory'"
    if ([int]$applied[0] -eq 0) { Invoke-Sql $Database @('-i', $script) }
    Invoke-Sql $Database @('-i', (Join-Path $sql 'acceptance\PM028_AcceptanceSeed.sql'))
    "Acceptance database ready: $Server / $Database"
  }
  'Reset' { Invoke-Sql $Database @('-i', (Join-Path $sql 'acceptance\PM028_AcceptanceSeed.sql')); 'Acceptance dataset reset to its documented starting state.' }
  'Backend' {
    if (Get-Process -Name 'PortfolioManager.Api' -ErrorAction SilentlyContinue) { throw 'Your normal PortfolioManager.Api is running (single-instance lock). Stop it first, then start the acceptance backend.' }
    $et = [System.TimeZoneInfo]::ConvertTimeBySystemTimeZoneId([DateTime]::UtcNow, 'Eastern Standard Time')
    if (-not $Force -and $et.DayOfWeek -notin 'Saturday', 'Sunday' -and $et.TimeOfDay -ge [TimeSpan]'15:00' -and $et.TimeOfDay -le [TimeSpan]'18:00') {
      throw 'US market close window (15:00-18:00 ET): scheduled EOD services could start. Re-run outside it, or pass -Force (the data is still the isolated copy).'
    }
    $out = Join-Path $env:TEMP 'pm028-acceptance-api'      # a private build output: no automation-config.json, so scheduled automation stays off
    dotnet publish (Join-Path $root 'backend\PortfolioManager.Api') -c Debug -o $out --nologo -v q | Out-Null
    $env:ASPNETCORE_ENVIRONMENT = 'Development'
    $env:ASPNETCORE_URLS = 'http://localhost:5000'
    $env:ConnectionStrings__DefaultConnection = $ConnectionString
    $env:EmailNotification__Enabled = 'false'               # no real e-mail from the acceptance copy
    $env:ScannerSettings__EodWindowEnabled = 'false'        # no scheduled EOD scan
    Assert-Isolated $env:ConnectionStrings__DefaultConnection
    "Starting API against $Server / $Database on http://localhost:5000 (Ctrl+C to stop)"
    dotnet (Join-Path $out 'PortfolioManager.Api.dll')
  }
  'Frontend' { Push-Location (Join-Path $root 'frontend\portfolio-manager-ui'); npx ng serve --port 4200; Pop-Location }
  'Replay' {
    $env:PM028_ACCEPTANCE_CONNECTION = $ConnectionString; $env:PM028_REPLAY_SESSION = "$Session"
    Push-Location (Join-Path $root 'backend\PortfolioManager.Tests')
    dotnet test --nologo --filter 'FullyQualifiedName~Acceptance_ReplayOneEod' --logger 'console;verbosity=detailed' 2>&1 | Select-String 'PM028 replay|Passed!|Failed!|error'
    Pop-Location
  }
  'VerifyCounts' {
    $env:PM028_ACCEPTANCE_CONNECTION = $ConnectionString; $env:PM028_ACCEPTANCE_COUNTS = '1'
    Push-Location (Join-Path $root 'backend\PortfolioManager.Tests')
    dotnet test --nologo --filter 'FullyQualifiedName~Acceptance_DatasetCounts' 2>&1 | Select-String 'Passed!|Failed!|error'
    Pop-Location
  }
  'Drop' { & sqlcmd -S $Server -d master -E -Q "ALTER DATABASE $Database SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE $Database"; & sqllocaldb stop $Instance | Out-Null; & sqllocaldb delete $Instance | Out-Null; 'Acceptance database and instance removed.' }
}
