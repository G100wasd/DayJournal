@echo off
setlocal
if exist "%~dp0release\DayJournal.exe" (
    start "" "%~dp0release\DayJournal.exe" "%~1"
    exit /b
)
set "DAYJOURNAL_OPEN=%~1"
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoLogo -NoProfile -NonInteractive -STA -WindowStyle Hidden -File "%~dp0Start.ps1"
exit /b %errorlevel%
