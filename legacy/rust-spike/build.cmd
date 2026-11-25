@echo off
rem Build wrapper for this project. Usage:
rem   build.cmd build
rem   build.cmd test
rem   build.cmd clippy -- -D warnings
rem
rem Why a .cmd and not a .ps1: script execution is disabled system-wide,
rem and changing the policy needs admin rights.
rem
rem Why these paths:
rem  - cargo/rustup live inside the project: writing to the user profile is denied;
rem  - MinGW lives in E:\dev\mingw64: the GNU linker breaks on spaces in a path;
rem  - TMP/TEMP live inside the project: the system Temp is inaccessible.

setlocal
set "ROOT=%~dp0"
set "RUSTUP_HOME=%ROOT%.tools\rustup"
set "CARGO_HOME=%ROOT%.tools\cargo"
set "TMP=%ROOT%.tools\tmp"
set "TEMP=%TMP%"
if not exist "%TMP%" mkdir "%TMP%"
set "PATH=%CARGO_HOME%\bin;E:\dev\mingw64\bin;%PATH%"

if "%~1"=="" goto usage
cargo %*
exit /b %ERRORLEVEL%

:usage
echo Usage: build.cmd "cargo command" [args]
echo   build.cmd build
echo   build.cmd test
echo   build.cmd clippy
echo   build.cmd fmt
exit /b 2
