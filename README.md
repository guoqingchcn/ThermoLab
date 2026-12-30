# ThermoLab 0.1.0

<p align="center">
  <img src="assets/icons/ThermoLab_Light.png" alt="ThermoLab Icon" width="128" />
</p>

**ThermoLab 0.1.0** 是一款基于 **NIST REFPROP** 物性内核的桌面热物性查询、热力学循环仿真与换热器工程设计工作台，配套提供与 **COMSOL Multiphysics** 二/三维共轭传热有限元解的学术级交叉验证套件。

## 目录结构

| 目录 | 说明 |
| --- | --- |
| `ThermoLab10/` | ThermoLab 0.1.0 完整 C# WinForms 源码、内置基准点、图标资源与构建脚本 (`build.bat`) |
| `ComsolVerification/` | COMSOL 二/三维共轭传热交叉验证脚本、学术期刊级矢量图/云图引擎 (`fieldplots.py`)、三线表 PDF 报告 (`results/COMSOL_Validation_Report.pdf`)、Excel 工作簿与 LaTeX/CSV 标准数据表 |
| `assets/icons/` | 应用图标资源（浅色工学风 `ThermoLab_Light.ico/.png` 与深色精密相图风 `ThermoLab_Dark.ico/.png`） |

## 核心功能

- **高精度热物性计算**：单点状态查询、饱和线与相包络、批量范围扫描、自定义混合工质配比与多工质对比。
- **制冷与热力学循环仿真**：基础蒸气压缩循环、回热/多级/复叠/跨临界 $\mathrm{CO_2}$ 循环、充注量驱动模型、结霜除霜与启停瞬态仿真、自由拖拽流程网络建模（PFD）。
- **换热器与设备设计**：管式流固共轭换热器分布参数求解（含超临界径向分层与浮升力修正）、板式/湿表冷器、AHRI 压缩机性能图谱与多目标优化。
- **COMSOL 学术级交叉验证**：覆盖圆管层流、湍流、三维矩形微通道、超临界 $\mathrm{CO_2}$ 层流/湍流与竖直向顺浮升力等 8 组工况，提供三线表 PDF 报告与可直接用于论文排版的 LaTeX `booktabs` 源码。

## 环境依赖与本地构建

1. **操作系统**：Windows 10 / 11 (x64)，内置 .NET Framework 4.x（无需安装 Visual Studio）。
2. **物性运行库**：本机需自行安装 **NIST REFPROP**（默认路径 `D:\Program Files (x86)\REFPROP`，包含 `REFPRP64.DLL`、`FLUIDS\` 与 `MIXTURES\`；本仓库不包含任何 NIST REFPROP 商业授权文件）。
3. **编译运行**：
   ```bat
   cd ThermoLab10
   build.bat
   bin\ThermoLab10.exe
   ```
