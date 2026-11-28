@echo off
setlocal EnableExtensions

set "TIER=%~1"
if "%TIER%"=="" set "TIER=all"

set "SCREENSHOT_DIR=%~2"
if "%SCREENSHOT_DIR%"=="" set "SCREENSHOT_DIR=%TEMP%\SonarAutoSwitch_Screenshots"

pushd "%~dp0.." >nul
set "REPO_ROOT=%CD%"
popd >nul

set "CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe"

if not exist "%CSC%" (
    echo [ERROR] .NET Framework C# compiler csc.exe not found!
    exit /b 1
)

set "BUILD_DIR=%TEMP%\SonarAutoSwitch_TestBuild_%RANDOM%_%RANDOM%"
mkdir "%BUILD_DIR%" >nul 2>&1
if not exist "%BUILD_DIR%" (
    echo [ERROR] Failed to create temporary test build directory: %BUILD_DIR%
    exit /b 1
)

set "TEST_EXE=%BUILD_DIR%\SonarTests.exe"

echo ==============================================
echo   Compiling SonarAutoSwitch E2E Test Suite...
echo ==============================================

"%CSC%" /nologo /target:exe /main:SonarAutoSwitch.Tests.TestRunner /out:"%TEST_EXE%" /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:Microsoft.CSharp.dll "%REPO_ROOT%\src\*.cs" "%REPO_ROOT%\tests\*.cs"
set "COMPILE_ERR=%ERRORLEVEL%"

if not "%COMPILE_ERR%"=="0" (
    echo [ERROR] Test suite compilation failed with exit code %COMPILE_ERR%.
    rmdir /s /q "%BUILD_DIR%" >nul 2>&1
    exit /b %COMPILE_ERR%
)

:strip_trail
if "%SCREENSHOT_DIR%"=="" goto after_strip
if "%SCREENSHOT_DIR%"=="\" goto after_strip
if "%SCREENSHOT_DIR:~1%"==":\" goto after_strip
if not "%SCREENSHOT_DIR:~-1%"=="\" goto after_strip
set "SCREENSHOT_DIR=%SCREENSHOT_DIR:~0,-1%"
goto strip_trail
:after_strip
if "%SCREENSHOT_DIR:~-1%"=="\" set "SCREENSHOT_DIR=%SCREENSHOT_DIR%."

if not exist "%SCREENSHOT_DIR%" mkdir "%SCREENSHOT_DIR%" >nul 2>&1

"%TEST_EXE%" "%TIER%" "%SCREENSHOT_DIR%" "%REPO_ROOT%"
set "TEST_ERR=%ERRORLEVEL%"

rmdir /s /q "%BUILD_DIR%" >nul 2>&1
exit /b %TEST_ERR%
