@echo off
chcp 65001 >nul
rem Entry point for the local packaging pipeline.
rem The actual work runs in deploy\package.ps1 because the project folder name
rem contains characters that are special to cmd.exe (! and %).
pwsh -NoProfile -ExecutionPolicy Bypass -File "%~dp0package.ps1"
exit /b %errorlevel%
