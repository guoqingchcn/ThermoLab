@echo off
setlocal
cd /d "%~dp0"
if not exist bin mkdir bin
set "LAB=ThermoLab10"
echo Validation sources %LAB%
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0shape.ps1"
if errorlevel 1 exit /b 1
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /resource:..\%LAB%\English.tsv,ThermoLab.English.tsv /resource:..\%LAB%\assets\ThermoLab.png,ThermoLab.AppIcon.png /define:COMSOL_COMPARE /warnaserror+ /nologo /langversion:5 /codepage:65001 /optimize+ /platform:x64 /r:System.Web.Extensions.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /r:Microsoft.VisualBasic.dll /r:System.Xml.Linq.dll /main:RefpropQuery.Verifier /out:bin\ComsolVerifier.exe @bin\production.rsp *.cs
exit /b %errorlevel%
