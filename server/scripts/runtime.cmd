@echo off
rem The caller sets its current directory to the server directory.
set "WRANGLER_HIDE_BANNER=true"
set "WRANGLER_SEND_METRICS=false"
set "LAOWU_NODE=%CD%\node_modules\node-win-x64\bin\node.exe"
if exist "%LAOWU_NODE%" if exist "node_modules\wrangler\bin\wrangler.js" exit /b 0
where npm.cmd >nul 2>&1
if errorlevel 1 (
  echo Install Node.js LTS for Windows x64 from https://nodejs.org/ and then retry.
  exit /b 1
)
echo Preparing local tools for this folder. This may take a few minutes...
call npm.cmd ci --include=dev --include=optional --no-audit --no-fund --loglevel=error
if errorlevel 1 exit /b 1
if not exist "%LAOWU_NODE%" (
  echo Missing Windows x64 Node.js runtime. Check your network and retry.
  exit /b 1
)
exit /b 0
