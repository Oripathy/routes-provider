@echo off
rem Build WRoutes for delivery. Requires .NET 10 SDK (or .tools\dotnet10\dotnet.exe).
rem
rem   publish.cmd            single-file exe + native dlls + map folder in dist\WRoutes-exe
rem   publish.cmd folder     same, but assemblies in a folder (no single-file)
rem
rem MapLibre Native runtime (maplibre-native-c.dll, dxcompiler.dll) is taken from
rem .tools\maplibre-native-c\maplibre-native-c-windows-x64\bin (see docs\SETUP.md).
rem The offline map is copied from assets\map by the project.
rem The graph is not embedded: put it in dist\WRoutes-exe\data\*.graph.bin.

setlocal
set "ROOT=%~dp0"
set "DOTNET=dotnet"
if exist "%ROOT%.tools\dotnet10\dotnet.exe" set "DOTNET=%ROOT%.tools\dotnet10\dotnet.exe"
set "NUGET_PACKAGES=%ROOT%.nuget\packages"
set "DOTNET_CLI_HOME=%ROOT%.dotnet-home"
set "MSBUILDDISABLENODEREUSE=1"
set "DOTNET_CLI_USE_MSBUILD_SERVER=0"
set "PROJECT=%ROOT%src\WRoutes.App\WRoutes.App.csproj"
set "COMMON=-c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=false -p:IsTrimmable=false -p:IsAotCompatible=false -p:EnableTrimAnalyzer=false -p:EnableAotAnalyzer=false -p:DebugType=none -p:UseSharedCompilation=false"

if /I "%~1"=="folder" goto folder

set "OUT=%ROOT%dist\WRoutes-exe"
echo Building self-contained single-file exe to "%OUT%"
"%DOTNET%" publish "%PROJECT%" %COMMON% -o "%OUT%"
if errorlevel 1 exit /b 1
echo.
echo Done: %OUT%\WRoutes.App.exe
echo Graph goes to %OUT%\data\ (for example siberia.graph.bin).
exit /b 0

:folder
set "OUT=%ROOT%dist\WRoutes-folder"
echo Building self-contained folder to "%OUT%"
"%DOTNET%" publish "%PROJECT%" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -p:IsTrimmable=false -p:IsAotCompatible=false -p:EnableTrimAnalyzer=false -p:EnableAotAnalyzer=false -p:DebugType=none -o "%OUT%"
if errorlevel 1 exit /b 1
echo.
echo Done: %OUT%\WRoutes.App.exe
exit /b 0
