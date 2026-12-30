# ThermoLab 0.1.0 — 求解器架构与模块说明

[English](README.md) &nbsp;|&nbsp; **简体中文** &nbsp;|&nbsp; [返回仓库首页](../README_CN.md)

---

## 1. 概述

本目录包含 **ThermoLab 0.1.0** 的完整 C#（.NET Framework 4.x）源码，面向热物性查询、热力学循环仿真、流程网络建模与一维分布参数流固共轭换热器设计。

所有热力学与输运物性均通过原生 P/Invoke 调用 **NIST REFPROP 10.0**（`REFPRP64.DLL`）计算，支持启动时动态探测运行库路径，并内置双三次 Hermite / 张量样条物性代理加速与近临界区自动原生回退机制。

## 2. 核心计算模块

| 功能领域 | 核心源码模块 | 物理模型与数值方法 |
| :--- | :--- | :--- |
| **多参数状态方程与代理加速** | `RefpropNative.cs`, `RefpropAdvanced.cs`, `PropertyTableCache.cs`, `HermiteAndRobustFlash.cs`, `PhaseContinuation.cs`, `Thermodynamics.cs` | `REFPRP64.DLL` 动态路径探测与 `SetDllDirectory` 加载，多对状态变量闪蒸（`TP/PH/PS/PQ/TQ/TD/HS`），饱和线与相包络延拓，双三次样条/Hermite 插值与近临界区自动回退 |
| **工质目录与环保安全筛选** | `Catalog.cs`, `FluidSafety.cs`, `MixEditor.cs` | 动态扫描 `.FLD` / `.MIX` 工质库、自定义多元混合工质配比、ASHRAE 34 安全分级及 GWP100/ODP 筛选 |
| **热力学循环与充注量模型** | `Cycle.cs`, `AdvancedCycle.cs`, `CascadeAndTwoStage.cs`, `ChargeDrivenCycle.cs`, `ChargeEstimator.cs`, `ExergyAndDropIn.cs`, `FrostAndTransient.cs` | 单级、回热（IHX）、双级中冷、复叠与跨临界 $\mathrm{CO_2}$ 循环；多空泡份额制冷剂充注量估算；结霜除霜与启停瞬态积分；第二定律㶲损核算 $\dot{E}_D = T_0 \dot{S}_{\mathrm{gen}}$ |
| **换热器与关键设备设计** | `Circuit.cs`, `DetailedComponents.cs`, `PlateAndWetCoil.cs`, `BlendOptimizer.cs` | 一维分布参数流固共轭管式换热器（壁面径向导热、Shah–London 矩形微通道闭合、超临界径向分层与浮升力修正），板式/湿表冷器模型，AHRI 压缩机性能图谱，多元工质多目标优化 |
| **流程网络拓扑求解** | `FlowsheetNetwork.cs`, `InteractivePfd.cs`, `FlowsheetDesigner.cs`, `NetworkPanel.cs` | 自由拖拽流程网络（PFD）建模、自由度实时诊断与耦合流程求解 |
| **工作台界面、持久化与导出** | `Workbench.cs`, `ModernUi.cs`, `SettingsCenter.cs`, `CycleInspector.cs`, `QueryForm.cs`, `Plot.cs`, `ContourAndTernaryPlot.cs`, `Model.cs`, `Files.cs`, `ReportExporter.cs`, `UnifiedReport.cs`, `Locale.cs`, `English.tsv` | 中英双语界面切换、`%AppData%\ThermoLab\ThermoLab.settings.xml` 权限安全存储、SVG/PDF/PNG 矢量绘图、CSV/XLSX/PDF 报告导出、命令行模式（`/cli`, `/test`）与并行计算池（`/worker`） |

## 3. 运行依赖与路径配置

1. **NIST REFPROP 自动探测顺序**（`RefpropNative.cs`）：
   `REFPROP_ROOT` 环境变量 → `RPPREFIX` 环境变量 → `<程序目录>\REFPROP\` → `<程序目录>\` → `C:\` / `D:\` / `E:\Program Files (x86)\REFPROP` → `C:\` / `D:\` / `E:\Program Files\REFPROP`。
2. **用户配置存储路径**（`Model.cs`）：
   默认保存于 `%AppData%\ThermoLab\ThermoLab.settings.xml`（兼容自动读取旧版程序同级目录下的配置文件）。

## 4. 编译与基准校验

需 Windows 10 / 11 (x64) 与系统内置 .NET Framework 4.x（`csc.exe`）：

```bat
build.bat
bin\ThermoLab10.exe /test
bin\ThermoLab10.exe
```

内置数值对标基准库位于 [`benchmarks/benchmarks.json`](benchmarks/benchmarks.json)，可执行以下命令运行基准核对：

```bat
build.bat test /bench
```
