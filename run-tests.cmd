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

"%DOTNET%" build "%PROJECT%" -c Debug --no-restore --nologo -v q -p:IsTrimmable=false -p:IsAotCompatible=false -p:EnableTrimAnalyzer=false -p:EnableAotAnalyzer=false -p:UseSharedCompilation=false /nodeReuse:false
if errorlevel 1 (
  echo.
  echo Build failed. Run "dotnet restore WRoutes.sln" once, then rerun this script.
  exit /b 1
)

"%DOTNET%" "%ROOT%tests\WRoutes.Core.Checks\bin\Debug\net10.0\WRoutes.Core.Checks.dll"
exit /b %errorlevel%
