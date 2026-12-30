@echo off
setlocal
cd /d "%~dp0"
for %%D in (bin java props mph logs results results\fields results\extended) do if not exist %%D mkdir %%D
call build.bat || exit /b 1
bin\ComsolVerifier.exe /export-props || exit /b 1
if /i "%~1"=="--audit-existing" goto comparison
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0pipeline.ps1"
if errorlevel 1 exit /b 1
:comparison
bin\ComsolVerifier.exe /compare
set rc=%ERRORLEVEL%
if not "%rc%"=="0" if not "%rc%"=="3" exit /b 1
set "dep=C:\Program Files\WindowsApps\OpenAI.CodexPrimaryRuntime.v26-1221-1159-0_26.1221.1159.0_x64__3k8sg7r9htsxt\dependencies"
"%dep%\python\python.exe" report.py || exit /b 1
if not "%rc%"=="0" (
 echo COMSOL VALIDATION FAIL
 exit /b %rc%
)
"%dep%\python\python.exe" audit.py || exit /b 1
echo COMSOL VALIDATION PASS
