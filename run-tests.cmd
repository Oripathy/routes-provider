@echo off
rem Builds and runs the WRoutes checks (console runner, no xUnit).
rem Works both with a system .NET 10 SDK and with the local .tools\dotnet10.
setlocal
set "ROOT=%~dp0"
set "DOTNET=dotnet"
if exist "%ROOT%.tools\dotnet10\dotnet.exe" set "DOTNET=%ROOT%.tools\dotnet10\dotnet.exe"
if exist "%ROOT%.tools\dotnet10\dotnet.exe" set "DOTNET_ROOT=%ROOT%.tools\dotnet10"
set "NUGET_PACKAGES=%ROOT%.nuget\packages"
set "DOTNET_CLI_HOME=%ROOT%.dotnet-home"
if not exist "%ROOT%.tools\tmp" mkdir "%ROOT%.tools\tmp"
set "TMP=%ROOT%.tools\tmp"
set "TEMP=%ROOT%.tools\tmp"
set "MSBUILDDISABLENODEREUSE=1"
set "DOTNET_CLI_USE_MSBUILD_SERVER=0"
set "PROJECT=%ROOT%tests\WRoutes.Core.Checks\WRoutes.Core.Checks.csproj"
set "LOG=%ROOT%tests-last-run.log"

chcp 65001 >nul
"%DOTNET%" build "%PROJECT%" -c Debug --no-restore --nologo -v q -p:IsTrimmable=false -p:IsAotCompatible=false -p:EnableTrimAnalyzer=false -p:EnableAotAnalyzer=false -p:UseSharedCompilation=false /nodeReuse:false > "%LOG%" 2>&1
set "BUILD_CODE=%errorlevel%"
type "%LOG%"
if not "%BUILD_CODE%"=="0" goto build_failed

"%DOTNET%" "%ROOT%tests\WRoutes.Core.Checks\bin\Debug\net10.0\WRoutes.Core.Checks.dll" > "%LOG%" 2>&1
set "CHECK_CODE=%errorlevel%"
type "%LOG%"
echo.
if "%CHECK_CODE%"=="0" (
  echo All checks passed. Log: %LOG%
) else (
  echo CHECKS FAILED - see FAIL lines above. Log: %LOG%
)
goto finish

:build_failed
echo.
echo Build failed - log: %LOG%
echo Run: dotnet restore WRoutes.sln
set "CHECK_CODE=1"
goto finish

:finish
if /i "%~1"=="--no-pause" exit /b %CHECK_CODE%
echo %cmdcmdline% | find /i "run-tests.cmd" >nul
if not errorlevel 1 pause
exit /b %CHECK_CODE%
