@echo off
setlocal
cd /d "%~dp0"
if not exist bin mkdir bin
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
set "OPTS=/nologo /warnaserror+ /langversion:5 /r:System.Web.Extensions.dll /optimize+ /codepage:65001 /platform:x64 /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /r:Microsoft.VisualBasic.dll /r:System.Xml.Linq.dll"
set "SRC=AdvancedCycle.cs AdvancedCyclePanel.cs Analysis.cs Batch.cs BlendOptimizer.cs CascadeAndTwoStage.cs Catalog.cs ChargeEstimator.cs Circuit.cs ContourAndTernaryPlot.cs Cycle.cs CyclePanel.cs CycleReport.cs DesignOptPanel.cs DetailedComponents.cs ExergyAndDropIn.cs Files.cs FluidSafety.cs FlowsheetNetwork.cs InteractivePfd.cs NetworkPanel.cs FrostAndTransient.cs MixEditor.cs Model.cs ParallelWorkerPool.cs PhaseContinuation.cs Plot.cs Professional.cs Program.cs ProjectCli.cs PropertyTableCache.cs HermiteAndRobustFlash.cs ChargeDrivenCycle.cs PlateAndWetCoil.cs QueryForm.cs RefpropAdvanced.cs RefpropNative.cs ReportExporter.cs SystemDynamicsPanel.cs Thermodynamics.cs UI.cs UnifiedReport.cs"
set "OPTS=%OPTS% /resource:English.tsv,ThermoLab.English.tsv /resource:assets\ThermoLab.png,ThermoLab.AppIcon.png /win32icon:assets\ThermoLab.ico"
set "SRC=%SRC% AssemblyInfo.cs FlowsheetDesigner.cs ModernUi.cs Workbench.cs SettingsCenter.cs CycleInspector.cs Locale.cs"
"%CSC%" %OPTS% /target:winexe /out:bin\ThermoLab10.exe %SRC%
if errorlevel 1 exit /b 1
if not exist bin\benchmarks mkdir bin\benchmarks
copy /Y benchmarks\benchmarks.json bin\benchmarks\benchmarks.json >nul
if errorlevel 1 exit /b 1
if /i not "%1"=="test" exit /b 0
"%CSC%" %OPTS% /define:CHECKS /target:exe /out:bin\Checks.exe /main:RefpropQuery.Checks %SRC% Checks.cs AuditRegressionChecks.cs CycleChecks.cs ProfessionalChecks.cs Stage2Checks.cs Stage3Checks.cs Stage4Checks.cs Stage5Checks.cs UnifiedChecks.cs BenchmarkChecks.cs AchpChecks.cs NetworkPfdChecks.cs V7IntegrationChecks.cs V8Checks.cs V9Checks.cs V10ModernUiChecks.cs
if errorlevel 1 exit /b 1
bin\Checks.exe %2
exit /b %errorlevel%

