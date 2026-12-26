@echo off
setlocal
pushd "%~dp0..\.."
node tools\insights\insights.mjs snapshot
if errorlevel 1 (
  echo Could not update. The previous report is unchanged.
  pause
  popd
  exit /b 1
)
popd
start "" "%USERPROFILE%\.nava-insights\player\report.html"
