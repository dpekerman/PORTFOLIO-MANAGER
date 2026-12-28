@echo off
echo ================================================
echo  Starting .NET Backend - PortfolioManager.Api
echo  API    : http://localhost:5000
echo  Swagger: http://localhost:5000/swagger
echo ================================================
echo.

:: Stop only Portfolio Manager-owned backend listeners; refuse to kill unrelated processes.
powershell -NoProfile -ExecutionPolicy Bypass -Command ". '%~dp0scripts\backend-port-ownership.ps1'; Stop-PortfolioManagerBackendPortOwners -Port 5000"
if errorlevel 1 (
    echo ERROR: Port 5000 could not be safely released. No backend was started.
    pause
    exit /b 1
)

cd /d "%~dp0backend\PortfolioManager.Api"
dotnet run --launch-profile http

pause
