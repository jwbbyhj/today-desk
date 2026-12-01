@echo off
pushd "%~dp0"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0build.ps1"
set "BUILD_EXIT=%ERRORLEVEL%"
popd
if not "%BUILD_EXIT%"=="0" (
  echo.
  echo Build failed. Exit code: %BUILD_EXIT%
  pause
)
exit /b %BUILD_EXIT%
