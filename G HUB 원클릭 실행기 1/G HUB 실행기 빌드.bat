@echo off
setlocal EnableExtensions

rem Build script lives in the project root. Discover paths without hard-coded Korean text.
set "ROOT=%~dp0"
set "SOURCE="
set "OUTPUT_MARKER="
set "INTERNAL="
set "ONCLICK="

for /r "%ROOT%" %%F in (GHubOneClick.cs) do if not defined SOURCE set "SOURCE=%%~fF"
for /r "%ROOT%" %%F in (.ghub-output-folder) do if not defined OUTPUT_MARKER set "OUTPUT_MARKER=%%~fF"

if not defined SOURCE (
  echo [ERROR] GHubOneClick.cs was not found under the project folder.
  if not defined CI pause
  exit /b 1
)
if not defined OUTPUT_MARKER (
  echo [ERROR] Output-folder marker was not found. Restore the .ghub-output-folder file.
  if not defined CI pause
  exit /b 1
)

for %%I in ("%SOURCE%") do set "INTERNAL=%%~dpI"
for %%I in ("%OUTPUT_MARKER%") do set "ONCLICK=%%~dpI"
set "MANIFEST=%INTERNAL%app.manifest"
set "OUTPUT=%ONCLICK%GHubOneClick.exe"
set "TEMP_OUTPUT=%ONCLICK%GHubOneClick.exe.new"

echo [CHECK] Checking project files...
if not exist "%SOURCE%" (
  echo [ERROR] Source file is missing.
  if not defined CI pause
  exit /b 1
)
if not exist "%MANIFEST%" (
  echo [ERROR] Manifest file is missing.
  if not defined CI pause
  exit /b 1
)
if not exist "%ONCLICK%" mkdir "%ONCLICK%" >nul 2>&1

set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
  echo [ERROR] .NET Framework C# compiler was not found.
  echo Install or repair the .NET Framework 4.x compiler components.
  if not defined CI pause
  exit /b 1
)

if exist "%TEMP_OUTPUT%" del /q "%TEMP_OUTPUT%" >nul 2>&1
echo [BUILD] Building GHubOneClick.exe...
"%CSC%" /nologo /target:winexe /platform:anycpu /optimize+ /out:"%TEMP_OUTPUT%" /win32manifest:"%MANIFEST%" /reference:System.dll /reference:System.Core.dll /reference:System.Windows.Forms.dll "%SOURCE%"
if errorlevel 1 (
  if exist "%TEMP_OUTPUT%" del /q "%TEMP_OUTPUT%" >nul 2>&1
  echo [BUILD FAILED] Existing working EXE, if any, was preserved.
  if not defined CI pause
  exit /b 1
)
if not exist "%TEMP_OUTPUT%" (
  echo [BUILD FAILED] Compiler returned success but no temporary EXE was created.
  if not defined CI pause
  exit /b 1
)

move /y "%TEMP_OUTPUT%" "%OUTPUT%" >nul
if errorlevel 1 (
  echo [BUILD FAILED] Could not replace the output EXE. Close any file lock and retry.
  if not defined CI pause
  exit /b 1
)
if not exist "%OUTPUT%" (
  echo [BUILD FAILED] Final EXE was not found after replacement.
  if not defined CI pause
  exit /b 1
)
echo [BUILD OK] "%OUTPUT%"
echo Run GHubOneClick.exe from the output folder.
if not defined CI pause
exit /b 0
