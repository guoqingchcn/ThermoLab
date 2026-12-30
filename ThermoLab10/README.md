# ThermoLab 0.1.0 — Solver Architecture & Module Reference

**English** &nbsp;|&nbsp; [简体中文](README_CN.md) &nbsp;|&nbsp; [Repository Home](../README.md)

---

## 1. Overview

This directory contains the complete C# (.NET Framework 4.x) source tree for **ThermoLab 0.1.0**, a desktop scientific workbench for thermophysical property calculation, thermodynamic cycle modeling, process flowsheet simulation, and distributed-parameter conjugate heat exchanger design.

All thermodynamic and transport properties are evaluated via native P/Invoke calls to **NIST REFPROP 10.0** (`REFPRP64.DLL`), with dynamic runtime path resolution and optional bicubic Hermite / tensor-spline surrogate acceleration featuring automatic fallback in the near-critical region.

## 2. Core Computational Modules

| Functional Domain | Source Modules | Key Physical Models & Numerical Methods |
| :--- | :--- | :--- |
| **Multi-Parameter EoS & Surrogate** | `RefpropNative.cs`, `RefpropAdvanced.cs`, `PropertyTableCache.cs`, `HermiteAndRobustFlash.cs`, `PhaseContinuation.cs`, `Thermodynamics.cs` | Dynamic `REFPRP64.DLL` discovery (`SetDllDirectory`), multi-pair state flashes (`TP`, `PH`, `PS`, `PQ`, `TQ`, `TD`, `HS`), saturation & phase-envelope continuation, bicubic tensor-spline / Hermite interpolation with near-critical native fallback |
| **Fluid Catalog & Environmental Screening** | `Catalog.cs`, `FluidSafety.cs`, `MixEditor.cs` | Dynamic `.FLD` / `.MIX` catalog parsing, custom multicomponent mixture definition, ASHRAE 34 safety group, GWP100, and ODP screening |
| **Thermodynamic Cycles & Charge Inventory** | `Cycle.cs`, `AdvancedCycle.cs`, `CascadeAndTwoStage.cs`, `ChargeDrivenCycle.cs`, `ChargeEstimator.cs`, `ExergyAndDropIn.cs`, `FrostAndTransient.cs` | Vapor-compression, IHX, two-stage intercooled, cascade, and transcritical $\mathrm{CO_2}$ cycles; refrigerant charge inventory with multiple void-fraction closures; frost/defrost & startup transient integration; second-law exergy destruction $\dot{E}_D = T_0 \dot{S}_{\mathrm{gen}}$ |
| **Heat Exchangers & Equipment** | `Circuit.cs`, `DetailedComponents.cs`, `PlateAndWetCoil.cs`, `BlendOptimizer.cs` | 1D distributed-parameter conjugate tube heat exchanger (wall conduction, Shah–London rectangular microchannel closure, supercritical radial stratification & buoyancy correction), plate & wet-coil models, AHRI compressor maps, multi-objective blend optimization |
| **Flowsheet Network & Topology** | `FlowsheetNetwork.cs`, `InteractivePfd.cs`, `FlowsheetDesigner.cs`, `NetworkPanel.cs` | Free-topology drag-and-drop process flowsheet (PFD) editor, degree-of-freedom diagnostics, coupled network solver |
| **Workbench UI, Persistence & I/O** | `Workbench.cs`, `ModernUi.cs`, `SettingsCenter.cs`, `CycleInspector.cs`, `QueryForm.cs`, `Plot.cs`, `ContourAndTernaryPlot.cs`, `Model.cs`, `Files.cs`, `ReportExporter.cs`, `UnifiedReport.cs`, `Locale.cs`, `English.tsv` | Bilingual Chinese/English interface, per-user `%AppData%\ThermoLab\ThermoLab.settings.xml` persistence, vector SVG/PDF/PNG plotting, CSV/XLSX/PDF report generation, CLI (`/cli`, `/test`) & parallel worker pool (`/worker`) |

## 3. Runtime Dependencies & Configuration

1. **NIST REFPROP Resolution Order** (`RefpropNative.cs`):
   `REFPROP_ROOT` environment variable → `RPPREFIX` environment variable → `<AppDir>\REFPROP\` → `<AppDir>\` → `C:\` / `D:\` / `E:\Program Files (x86)\REFPROP` → `C:\` / `D:\` / `E:\Program Files\REFPROP`.
2. **User Configuration Storage** (`Model.cs`):
   Settings are stored at `%AppData%\ThermoLab\ThermoLab.settings.xml` (with automatic read fallback for legacy settings located alongside the executable).

## 4. Build & Verification

Requires Windows 10 / 11 (x64) with built-in .NET Framework 4.x (`csc.exe`):

```bat
build.bat
bin\ThermoLab10.exe /test
bin\ThermoLab10.exe
```

Built-in numerical benchmark data is maintained in [`benchmarks/benchmarks.json`](benchmarks/benchmarks.json) and can be executed via:

```bat
build.bat test /bench
```
