@echo off
setlocal
chcp 65001 >nul
if not "%~2"=="" goto usage
set "MODE="
if /i "%~1"=="--publish" set "MODE=-Publish"
if not "%~1"=="" if /i not "%~1"=="--check" if /i not "%~1"=="--publish" goto usage
powershell.exe -NoProfile -NonInteractive -File "%~dp0publish.ps1" %MODE%
exit /b %ERRORLEVEL%
:usage
echo Usage: publish.cmd [--check ^| --publish]
exit /b 2
