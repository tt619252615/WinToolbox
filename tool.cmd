@echo off
powershell.exe -NoProfile -STA -ExecutionPolicy RemoteSigned -File "%~dp0scripts\tool.ps1" %*
exit /b %ERRORLEVEL%
