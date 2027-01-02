<#
  On-demand test runner. Pick only what you need:
    .\scripts\run-tests.ps1 -Scope Watchlist     # #27 Technical Status (backend + Angular), ~20s
    .\scripts\run-tests.ps1 -Scope Backend -Filter "Pm025"   # any xUnit filter fragment
    .\scripts\run-tests.ps1 -Scope Frontend -Filter "technical-status"  # any vitest file pattern
    .\scripts\run-tests.ps1 -Scope Full          # everything + production build (slow)
  Backend builds go to a persistent artifacts folder, so a running API (locked bin\) never blocks tests and builds stay incremental.
#>
param(
  [ValidateSet('Watchlist', 'Backend', 'Frontend', 'Full')][string]$Scope = 'Watchlist',
  [string]$Filter = ''
)

$root = Split-Path $PSScriptRoot -Parent
$artifacts = Join-Path $env:LOCALAPPDATA 'pm-test-artifacts'
$failed = $false

function Invoke-Backend([string]$filter) {
  Push-Location (Join-Path $root 'backend')
  $args = @('test', 'PortfolioManager.Tests', '--artifacts-path', $artifacts, '--nologo', '-v', 'q')
  if ($filter) { $args += @('--filter', "FullyQualifiedName~$filter") }
  & dotnet @args
  if ($LASTEXITCODE -ne 0) { $script:failed = $true }
  Pop-Location
}

function Invoke-Frontend([string]$filter) {
  Push-Location (Join-Path $root 'frontend\portfolio-manager-ui')
  $args = @('ng', 'test', '--watch=false')
  if ($filter) { $args += @('--include', "**/*$filter*.spec.ts") }
  & npx @args
  if ($LASTEXITCODE -ne 0) { $script:failed = $true }
  Pop-Location
}

switch ($Scope) {
  'Watchlist' { Invoke-Backend 'Pm027'; Invoke-Frontend 'technical-status' }
  'Backend'   { Invoke-Backend $Filter }
  'Frontend'  { Invoke-Frontend $Filter }
  'Full' {
    Invoke-Backend ''
    Invoke-Frontend ''
    Push-Location (Join-Path $root 'frontend\portfolio-manager-ui')
    npx ng build
    if ($LASTEXITCODE -ne 0) { $failed = $true }
    Pop-Location
  }
}

if ($failed) { Write-Host 'TESTS FAILED' -ForegroundColor Red; exit 1 }
Write-Host 'ALL SELECTED TESTS PASSED' -ForegroundColor Green
