@echo off
chcp 65001 >nul
setlocal EnableExtensions DisableDelayedExpansion
rem Builds the Windows 11 file Explorer context menu COM server.
rem The server only builds the menu and forwards paths; all heavy work stays
rem in EoingZip.exe.
rem Output: native\EoingZipShellExt\bin\x64\Release\EoingZipShellExt.dll

pushd "%~dp0" || exit /b 1

set "VSDIR="
for /f "delims=" %%I in ('dir /b /ad "%ProgramFiles%\Microsoft Visual Studio\2022" 2^>nul') do (
    if not defined VSDIR set "VSDIR=%ProgramFiles%\Microsoft Visual Studio\2022\%%I"
)
if not defined VSDIR (
    echo MSVC_NOT_FOUND: Visual Studio 2022 installation directory not found.
    popd
    exit /b 1
)

call "%VSDIR%\VC\Auxiliary\Build\vcvars64.bat" >nul
if errorlevel 1 (
    echo VCVARS_FAILED: could not initialize the MSVC environment.
    popd
    exit /b 1
)

if not exist "bin\x64\Release" mkdir "bin\x64\Release"

cl.exe /nologo /LD /O2 /EHsc /MT /W3 /utf-8 /D_CRT_SECURE_NO_WARNINGS ^
    /DUNICODE /D_UNICODE /D_WIN32_WINNT=0x0A00 ^
    /Fobin\x64\Release\ ^
    /Febin\x64\Release\EoingZipShellExt.dll ^
    EoingZipShellExt.cpp ^
    /link /DLL ole32.lib uuid.lib shell32.lib user32.lib advapi32.lib /DEF:EoingZipShellExt.def

if errorlevel 1 (
    echo SHELL_EXT_BUILD_FAILED
    popd
    exit /b 1
)

echo SHELL_EXT_BUILD_OK=bin/x64/Release/EoingZipShellExt.dll
popd
exit /b 0
