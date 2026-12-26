@echo off
setlocal
chcp 65001 >nul
set "MODE=--check"
if /i "%~1"=="--publish" set "MODE=--publish"
if not "%~1"=="" if /i not "%~1"=="--check" if /i not "%~1"=="--publish" (
  echo Usage: deploy.cmd [--check^|--publish]
  exit /b 2
)
pushd "%~dp0" || exit /b 1
call scripts\runtime.cmd
if errorlevel 1 goto failed
"%LAOWU_NODE%" scripts\deploy.mjs %MODE%
if errorlevel 1 goto failed
popd
if "%~1"=="" pause
exit /b 0
:failed
echo Could not finish. See the message above.
popd
if "%~1"=="" pause
exit /b 1
