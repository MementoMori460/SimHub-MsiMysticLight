@echo off
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0deploy.ps1"
if %ERRORLEVEL% NEQ 0 (
    echo.
    pause
    exit /b %ERRORLEVEL%
)
echo.
pause
