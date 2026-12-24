@echo off
setlocal
cd /d "%~dp0"
if exist "%USERPROFILE%\.dotnet\hunterpie10\dotnet.exe" (
    set "DOTNET_ROOT=%USERPROFILE%\.dotnet\hunterpie10"
    set "DOTNET_ROOT_X64=%USERPROFILE%\.dotnet\hunterpie10"
)
set "APP=src\HunterPie\bin\Release\net10.0-windows7.0\HunterPie.exe"
if not exist "%APP%" (
    echo Build the Release client first with dotnet build src\HunterPie\HunterPie.csproj -c Release
    pause
    exit /b 1
)
start "" "%APP%"
