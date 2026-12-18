@echo off
cd /d "%~dp0"
set "REFLEX_RUNTIME_DIR=%~dp0.runtime"
set "APP=native\App\bin\Release\net10.0-windows10.0.19041.0\win-x64\Reflex.exe"
if not exist "%APP%" (
  echo Run pwsh -File windows\build.ps1 from the repository root first.
  pause
  exit /b 1
)
start "" "%APP%"
