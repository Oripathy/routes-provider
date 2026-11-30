@echo off
rem Build the app for delivery.
rem
rem   publish.cmd            exe + native libraries in dist\WRoutes-exe (recommended)
rem   publish.cmd folder     full self-contained folder in dist\WRoutes (266 files)
rem   publish.cmd onefile    one exe in dist\WRoutes-single; extracts native libs to temp
rem                          on first run, so it fails where temp is locked
rem
rem Needs only the .NET SDK on the build machine.

setlocal
set "ROOT=%~dp0"
set "NUGET_PACKAGES=%ROOT%.nuget\packages"
set "DOTNET_CLI_HOME=%ROOT%.dotnet-home"
set "MSBUILDDISABLENODEREUSE=1"
set "DOTNET_CLI_USE_MSBUILD_SERVER=0"
set "PROJECT=%ROOT%src\WRoutes.App\WRoutes.App.csproj"

if /I "%~1"=="folder" goto folder
if /I "%~1"=="onefile" goto onefile
goto exe

:exe
set "OUT=%ROOT%dist\WRoutes-exe"
echo Building exe with native libraries beside it to "%OUT%"
dotnet publish "%PROJECT%" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=false -p:DebugType=none -o "%OUT%"
if errorlevel 1 exit /b 1
echo.
echo Done: %OUT%\WRoutes.App.exe
echo No extraction needed: run the exe from this folder as is.
exit /b 0

:folder
set "OUT=%ROOT%dist\WRoutes"
echo Building self-contained folder to "%OUT%"
dotnet publish "%PROJECT%" -c Release -r win-x64 --self-contained true -p:DebugType=none -o "%OUT%"
if errorlevel 1 exit /b 1
echo.
echo Done: %OUT%\WRoutes.App.exe
exit /b 0

:onefile
set "OUT=%ROOT%dist\WRoutes-single"
echo Building one exe to "%OUT%"
dotnet publish "%PROJECT%" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o "%OUT%"
if errorlevel 1 exit /b 1
echo.
echo Done: %OUT%\WRoutes.App.exe
echo Needs a writable temp folder, otherwise set DOTNET_BUNDLE_EXTRACT_BASE_DIR
exit /b 0
