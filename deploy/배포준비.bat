@echo off
chcp 65001 >nul
setlocal EnableExtensions DisableDelayedExpansion
rem Local package generation only. No application installation or upload.
pushd "%~dp0.." || exit /b 1
pwsh -NoProfile -File "deploy\verify-packaging-policy.ps1" -SelfTest
if errorlevel 1 goto failed

pwsh -NoProfile -File "deploy\준비7z.ps1"
if errorlevel 1 goto failed
python deploy\prepare-icon.py
if errorlevel 1 goto failed

dotnet publish EoingZip/EoingZip.csproj -c Release -r win-x64 --self-contained false -o publish
if errorlevel 1 goto failed
pwsh -NoProfile -File "deploy\verify-engine.ps1"
if errorlevel 1 goto failed

set "EOING_ISCC="
for /f "delims=" %%I in ('where ISCC.exe 2^>nul') do if not defined EOING_ISCC set "EOING_ISCC=%%I"
if not defined EOING_ISCC if exist "%LOCALAPPDATA%\Programs\Inno Setup 7\ISCC.exe" set "EOING_ISCC=%LOCALAPPDATA%\Programs\Inno Setup 7\ISCC.exe"
if not defined EOING_ISCC if exist "%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe" set "EOING_ISCC=%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe"
if not defined EOING_ISCC if exist "%ProgramFiles%\Inno Setup 7\ISCC.exe" set "EOING_ISCC=%ProgramFiles%\Inno Setup 7\ISCC.exe"
if not defined EOING_ISCC if exist "%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe" set "EOING_ISCC=%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe"
if not defined EOING_ISCC if exist "%ProgramFiles%\Inno Setup 6\ISCC.exe" set "EOING_ISCC=%ProgramFiles%\Inno Setup 6\ISCC.exe"
if not defined EOING_ISCC goto missing_compiler

"%EOING_ISCC%" "/DProductRoot=%CD%" "deploy\EoingZipSetup.iss"
if errorlevel 1 goto failed
if not exist "deploy\output\EoingZipSetup.exe" goto failed
echo INSTALLER_COMPILED=deploy\output\EoingZipSetup.exe
echo ENGINE_INCLUDED=7z.exe+7z.dll+LICENSE+CORRESPONDING_SOURCE
echo INSTALLER_NOT_EXECUTED_AND_NOT_UPLOADED
echo LOCAL_TEST_PACKAGE_ONLY: .NET Desktop Runtime x64 and full product verification remain separate.
popd
exit /b 0

:missing_compiler
echo PACKAGING_BLOCKED: Inno Setup compiler is not available in checked locations.
goto failed

:failed
echo PACKAGING_FAILED: Do not report an installer or a completed release.
popd
exit /b 1
