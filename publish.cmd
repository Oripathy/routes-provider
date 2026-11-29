@echo off
rem Build the app for delivery.
rem
rem   publish.cmd          folder dist\WRoutes (12 files, no .NET needed on target)
rem   publish.cmd single   one exe in dist\WRoutes-single (extracts native libs to temp
rem                        on first run; set DOTNET_BUNDLE_EXTRACT_BASE_DIR if temp is locked)
rem
rem Needs only the .NET SDK on the build machine.

setlocal
set "ROOT=%~dp0"
set "NUGET_PACKAGES=%ROOT%.nuget\packages"
set "DOTNET_CLI_HOME=%ROOT%.dotnet-home"
set "MSBUILDDISABLENODEREUSE=1"
set "DOTNET_CLI_USE_MSBUILD_SERVER=0"
set "PROJECT=%ROOT%src\WRoutes.App\WRoutes.App.csproj"

if /I "%~1"=="single" goto single
goto folder

:folder
set "OUT=%ROOT%dist\WRoutes"
echo Building folder to "%OUT%"
dotnet publish "%PROJECT%" -c Release -r win-x64 --self-contained true -p:DebugType=none -o "%OUT%"
if errorlevel 1 exit /b 1
echo.
echo Done: %OUT%\WRoutes.App.exe
exit /b 0

:single
set "OUT=%ROOT%dist\WRoutes-single"
echo Building single exe to "%OUT%"
dotnet publish "%PROJECT%" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o "%OUT%"
if errorlevel 1 exit /b 1
echo.
echo Done: %OUT%\WRoutes.App.exe
echo If the temp folder is unavailable, set DOTNET_BUNDLE_EXTRACT_BASE_DIR
exit /b 0
