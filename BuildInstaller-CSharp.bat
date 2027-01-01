@echo off
setlocal
echo ================================================
echo  ChatGate 1.0 (C#) - Build + Package
echo ================================================

:: ---- Step 1: publish the self-contained app ----
echo.
echo [1/3] Publishing src\ChatGate with dotnet publish...
echo.

dotnet publish src\ChatGate\ChatGate.csproj -c Release -o dist\app
if errorlevel 1 (
    echo.
    echo ERROR: dotnet publish failed. See output above.
    pause
    exit /b 1
)

echo.
echo Publish output: dist\app\

:: ---- Step 2: build the private Python runtime for TikTok ----
echo.
echo [2/3] Building the private TikTok Python runtime...
echo.

powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0build-tiktok-runtime.ps1"
if errorlevel 1 (
    echo.
    echo ERROR: TikTok runtime build failed. See output above.
    pause
    exit /b 1
)

:: ---- Step 3: build the installer with NSIS ----
echo.
echo [3/3] Building installer with NSIS...
echo.

set "NSIS_EXE="
set "NSIS_PATH1=%ProgramFiles(x86)%\NSIS\makensis.exe"
set "NSIS_PATH2=%ProgramFiles%\NSIS\makensis.exe"

if exist "%NSIS_PATH1%" set "NSIS_EXE=%NSIS_PATH1%"
if exist "%NSIS_PATH2%" set "NSIS_EXE=%NSIS_PATH2%"

if "%NSIS_EXE%"=="" (
    where makensis >nul 2>&1
    if not errorlevel 1 set "NSIS_EXE=makensis"
)

if "%NSIS_EXE%"=="" (
    echo.
    echo WARNING: NSIS not found. Skipping installer packaging.
    echo Install NSIS from https://nsis.sourceforge.io, then run:
    echo   makensis installer\ChatGate-CSharp.nsi
    echo.
    echo The published app is still available in dist\app\
    pause
    exit /b 0
)

echo Using NSIS: %NSIS_EXE%
if not exist dist mkdir dist
"%NSIS_EXE%" installer\ChatGate-CSharp.nsi
if errorlevel 1 (
    echo.
    echo ERROR: NSIS failed. See output above.
    pause
    exit /b 1
)

echo.
echo ================================================
echo  Done!
echo   Published app : dist\app\ChatGate.exe
echo   Installer     : dist\ChatGate_Setup.exe
echo ================================================
pause
