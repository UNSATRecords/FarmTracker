@echo off
setlocal
cd /d "%~dp0"
set "app=%CD%\bin\UNSAT\Unsat.exe"
if /i "%~1"=="update" goto build
if exist "%app%" goto launch
:build
powershell.exe -NoProfile -Command "if (Get-Process Unsat -ErrorAction SilentlyContinue) { Write-Host 'Close the running UNSAT window, then press Enter.'; [void](Read-Host); if (Get-Process Unsat -ErrorAction SilentlyContinue) { exit 1 } }"
if errorlevel 1 exit /b 1
set "sdk=dotnet"
if exist "%LOCALAPPDATA%\UnsatSDK\dotnet.exe" set "sdk=%LOCALAPPDATA%\UnsatSDK\dotnet.exe"
"%sdk%" build Unsat.csproj -c Release
if errorlevel 1 (pause & exit /b 1)
:launch
start "" "%app%"
