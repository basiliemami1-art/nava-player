@echo off
setlocal
pushd "%~dp0..\.."
set "NAVA_STATS_URL="
set "PORT=7482"
pwsh -NoProfile -File .github\scripts\build-site.ps1 -Out _site
if errorlevel 1 goto failed
echo Use Ctrl+Click on the local links below. Press Ctrl+C to stop.
node tools\insights\insights.mjs preview
if errorlevel 1 goto failed
popd
exit /b 0
:failed
popd
pause
exit /b 1
