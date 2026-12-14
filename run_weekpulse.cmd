@echo off
setlocal
cd /d "%~dp0"
if exist "D:\Cache" (
    set "DOTNET_CLI_HOME=D:\Cache\dotnet-cli"
    set "DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1"
    set "NUGET_PACKAGES=D:\Cache\nuget"
)

set "DOTNET_CMD=dotnet"
if exist "D:\Soft\dotnet\dotnet.exe" set "DOTNET_CMD=D:\Soft\dotnet\dotnet.exe"

set "EXE_PATH=%~dp0src\WeekPulse\bin\Release\net8.0-windows\WeekPulse.exe"
if not exist "%EXE_PATH%" (
    "%DOTNET_CMD%" build "%~dp0WeekPulse.sln" -c Release
    if errorlevel 1 exit /b 1
)

if "%~1"=="" (
    start "" "%EXE_PATH%" --mode widget
) else (
    start "" "%EXE_PATH%" %*
)
