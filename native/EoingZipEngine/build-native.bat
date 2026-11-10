@echo off
chcp 65001 >nul
setlocal EnableExtensions DisableDelayedExpansion
rem Builds the native 7-Zip adapter.
rem The official 7-Zip C API sources (public domain) are compiled in so the
rem product can call the archive API locally without relying on 7z.dll exports.
rem Output: native\EoingZipEngine\bin\x64\Release\EoingZipEngine.dll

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
if not exist "build" mkdir "build"

rem Official 7-Zip C API sources (public domain, shipped as the corresponding
rem source archive in deploy\vendor\7zip\26.06\x64\licenses\7zip).
set "SEVENSRC=..\..\deploy\vendor\7zip\26.06\x64\src\C"
if not exist "%SEVENSRC%\7zArcIn.c" (
    echo SEVENZIP_C_API_SOURCE_MISSING: %SEVENZIP_C_API_SOURCE%
    popd
    exit /b 1
)

cl.exe /nologo /LD /O2 /EHsc /MT /W3 /utf-8 ^
    /DUNICODE /D_UNICODE /D_7ZIP_ST /D_WIN32 ^
    /I. /I"%SEVENSRC%" ^
    /Fobuild\ ^
    /Febuild\EoingZipEngine.dll ^
    EoingZipEngine.cpp ^
    "%SEVENSRC%\7zAlloc.c" ^
    "%SEVENSRC%\7zArcIn.c" ^
    "%SEVENSRC%\7zBuf.c" ^
    "%SEVENSRC%\7zBuf2.c" ^
    "%SEVENSRC%\7zCrc.c" ^
    "%SEVENSRC%\7zCrcOpt.c" ^
    "%SEVENSRC%\7zDec.c" ^
    "%SEVENSRC%\7zFile.c" ^
    "%SEVENSRC%\7zStream.c" ^
    "%SEVENSRC%\LzmaDec.c" ^
    "%SEVENSRC%\Lzma2Dec.c" ^
    "%SEVENSRC%\Bra.c" ^
    "%SEVENSRC%\Bra86.c" ^
    "%SEVENSRC%\Bcj2.c" ^
    "%SEVENSRC%\Delta.c" ^
    "%SEVENSRC%\CpuArch.c" ^
    /link /DLL

if errorlevel 1 (
    echo NATIVE_BUILD_FAILED
    popd
    exit /b 1
)

echo NATIVE_BUILD_OK=bin/build/EoingZipEngine.dll
popd
exit /b 0
