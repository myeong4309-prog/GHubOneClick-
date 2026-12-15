@echo off
setlocal
rem Keep this wrapper ASCII-only. PowerShell resolves Korean paths safely.
powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%~dp0build.ps1"
set "BUILD_EXIT=%ERRORLEVEL%"
if not "%BUILD_EXIT%"=="0" (
  echo [BUILD FAILED] See the PowerShell error above.
  if not defined CI pause
  exit /b %BUILD_EXIT%
)
echo [BUILD OK] EXE and single-folder ZIP package created.
echo [OUTPUT] dist\G HUB 원클릭 실행기.zip
if not defined CI pause
exit /b 0
