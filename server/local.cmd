@echo off
setlocal
chcp 65001 >nul
pushd "%~dp0" || exit /b 1
call scripts\runtime.cmd
if errorlevel 1 goto failed
set "CLOUDFLARE_CF_FETCH_ENABLED=false"
echo Local lobby: ws://127.0.0.1:8787/ws    Ctrl+C to stop
"%LAOWU_NODE%" node_modules\wrangler\wrangler-dist\cli.js dev --local --ip 127.0.0.1 --port 8787 --show-interactive-dev-session=false
if errorlevel 1 goto failed
popd
exit /b 0
:failed
echo Could not start. See the message above.
popd
pause
exit /b 1
