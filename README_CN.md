<p align="center">
  <img src="assets/icons/ThermoLab_Light.png" alt="ThermoLab 0.1.0" width="112" />
</p>

<h1 align="center">ThermoLab</h1>

<p align="center">
  <strong>多参数状态方程热物性计算、热力学循环仿真与流固共轭传热建模开源工程工作台</strong>
</p>

<p align="center">
  <a href="README.md">English</a> &nbsp;|&nbsp; <strong>简体中文</strong>
</p>

<p align="center">
  <img src="https://img.shields.io/badge/版本-0.1.0-1D4ED8?style=flat-square" alt="版本 0.1.0" />
  <img src="https://img.shields.io/badge/平台-Windows%20x64%20%7C%20.NET%204.x-0F172A?style=flat-square" alt="Windows x64" />
  <img src="https://img.shields.io/badge/物性内核-NIST%20REFPROP%2010.0-0E7490?style=flat-square" alt="NIST REFPROP 10.0" />
  <img src="https://img.shields.io/badge/有限元对标-8%20组基准工况通过-15803D?style=flat-square" alt="有限元对标通过" />
</p>

---

## 1. 研究背景与摘要

蒸气压缩制冷循环、跨临界 $\mathrm{CO_2}$ 热泵系统以及紧凑式流固共轭换热器的高精度仿真，需要将多参数亥姆霍兹状态方程（Helmholtz EoS）与降阶传热传质求解器紧密耦合。当超临界流体处于拟临界温度（$T \approx T_{\mathrm{pc}}$）附近时，定压比热容 $c_p(T,p)$、密度 $\rho(T,p)$ 与动力黏度 $\mu(T,p)$ 在径向呈现剧烈梯度，致使常规一维常物性传热关联式显著失真，并在竖直流道中诱发浮升力主导的 M 型轴向速度剖面畸变。

**ThermoLab（v0.1.0）** 提供集桌面热物理工程计算与独立有限元交叉验证于一体的开源研究平台，包含以下四个核心层次：

1. **多参数状态方程调用与代理加速**：通过原生 P/Invoke 动态探测并调用 NIST REFPROP（`REFPRP64.DLL`），结合双三次 Hermite / 张量样条物性缓存与近临界区自动原生回退机制，兼顾求解效率与相变/临界区精度。
2. **模块化热力学循环与流程网络求解**：覆盖单级蒸气压缩、回热（IHX）、双级中冷、复叠、跨临界 $\mathrm{CO_2}$、充注量驱动（多空泡份额模型）、结霜除霜瞬态及自由拓扑流程网络（PFD）求解，并提供基于第二定律的设备级㶲损核算。
3. **一维分布参数流固共轭换热器求解**：沿程有限容积离散耦合金属壁面径向导热，针对矩形微通道引入 Shah–London 截面长宽比闭合，针对超临界 $\mathrm{CO_2}$ 引入径向变物性分层与浮升力修正。
4. **独立二/三维共轭有限元交叉验证**：在 COMSOL Multiphysics 中完成 8 组同源 NIST REFPROP 10.0 物性基准工况（层流、$k\text{–}\varepsilon$ 湍流、三维矩形微通道及超临界顺浮升力），输出期刊级矢量图、21 页三线表 PDF 验证专著及 LaTeX `booktabs` 标准数据表。

---

## 2. 控制方程与物理闭合模型

### 2.1 一维分布参数流固共轭传热守恒方程

对水力直径为 $D_h = 4A_c / P_w$、湿周为 $P_w$、固体金属壁面导热系数为 $k_w$（内外半径 $r_i, r_o$）的微元控制体 $\Delta z$，稳态质量、动量与能量守恒方程离散形式为：

$$\dot{m} = \rho u_m A_c = \text{const.}$$

$$-\frac{\mathrm{d}p}{\mathrm{d}z} = \underbrace{f \frac{\rho u_m^2}{2 D_h}}_{\text{黏性摩擦压降}} + \underbrace{\frac{\mathrm{d}}{\mathrm{d}z}\left(\beta_m \rho u_m^2\right)}_{\text{动量加速压降}} + \underbrace{\bar{\rho}_A g \sin\theta}_{\text{静水重力压头}}$$

$$\dot{m}\frac{\mathrm{d}h}{\mathrm{d}z} = -q''_w P_w, \qquad q''_w = \frac{T_b - T_\infty}{R''_{\mathrm{conv,i}} + R''_{\mathrm{wall}} + R''_{\mathrm{conv,o}}}$$

其中单位内壁面积对应的圆筒壁径向导热热阻为 $R''_{\mathrm{wall}} = \frac{r_i}{k_w}\ln\!\left(\frac{r_o}{r_i}\right)$。

### 2.2 非圆微通道与超临界变物性/浮升力闭合

- **矩形微通道截面长宽比闭合（Shah & London, 1978）**：针对长宽比 $\alpha^* = H / W \in (0, 1]$ 的矩形层流微通道，采用依赖 $\alpha^*$ 的 Poiseuille 数 $\mathrm{Po}(\alpha^*) = f\mathrm{Re}$ 与充分发展 Nusselt 数 $\mathrm{Nu}_{\mathrm{fd}}(\alpha^*)$ 替代圆管基准解。
- **超临界径向物性分层与浮升力修正**：针对跨越拟临界区（$p = 9.0\text{ MPa}$，$T_{\mathrm{pc}} = 313.15\text{ K}$，$c_{p,\max} = 12.833\text{ kJ}\cdot\text{kg}^{-1}\cdot\text{K}^{-1}$）的超临界 $\mathrm{CO_2}$，引入主流-壁面物性比 $\left(\bar{c}_p / c_{p,b}\right)^n$、$\left(\rho_w / \rho_b\right)^m$ 与浮升力无量纲准则数 $\mathrm{Bo}^* = \mathrm{Gr}_{\rho,w} / (\mathrm{Re}^{2.7}\mathrm{Pr}^{0.5})$，修正近壁强变物性分层与重力诱导速度畸变对换热和压降的影响。

压降取入口减出口，倾角上升为正。$\bar{\rho}_A$ 为面积平均密度，$\beta_m$ 为动量修正系数。分层模型对超临界圆管层流使用 $x=(r/R)^2$ 与 $u/U=2(1-x)[1+a(x-1/3)]$。积分得到 $\beta_m=4/3-2a/9+8a^2/135$。参数 $a$ 取决于轴向浮力和黏性发展长度，零重力时退化为抛物线速度分布。导出表分别给出壁面密度、温度积分平均密度和计及重力开关的浮升力指标。

<p align="center">
  <img src="ComsolVerification/results/CO2_REFPROP.png" alt="9.0 MPa 超临界 CO2 拟临界区热物性变化" width="82%" />
  <br/>
  <em>图 1. 9.0 MPa 超临界 CO<sub>2</sub> 跨越拟临界峰（T<sub>pc</sub> = 313.15 K）的定压比热容 c<sub>p</sub> 与密度 &rho; 分布（NIST REFPROP 10.0）。</em>
</p>

### 2.3 第二定律㶲分析

以环境死态 $(T_0, p_0)$ 下的比焓 $h_0$、比熵 $s_0$ 为基准，统一计算比㶲与部件不可逆㶲损：

$$e_x = (h - h_0) - T_0(s - s_0), \qquad \dot{E}_{D,k} = T_0 \dot{S}_{\mathrm{gen},k} \ge 0$$

---

## 3. 与二/三维共轭有限元基准解（COMSOL）交叉验证

为在统一物性前提下独立评估一维降阶模型的计算保真度，在 COMSOL Multiphysics 中针对 **8 组流固共轭传热基准工况**（弱可压非等温流动耦合固体传热），采用与一维求解器完全同源的 NIST REFPROP 10.0 等压物性表（$\Delta T = 0.2\text{ K}$），分别在**标准网格**与**加密网格**上完成求解。

### 3.1 网格无关性与全局守恒校核

全部 8 组加密网格有限元基准解均满足严格的数值守恒与网格无关性判据：
- 进出口质量守恒误差：$\varepsilon_{\dot{m}} \in [0.0009\%,\; 0.0475\%]$（全部 $< 0.05\%$）
- 整体能量守恒误差：$\varepsilon_E \in [0.0135\%,\; 0.2247\%]$（全部 $< 0.25\%$）
- 标准/加密网格敏感性（单元数增幅 $> 2.4\times$）：$\Delta_{\mathrm{grid}} Q \le 0.0891\%$，$\Delta_{\mathrm{grid}} \Delta p \le 0.2015\%$

### 3.2 整体传热与水力特性定量对比（加密有限元基准）

相对偏差定义为 $\delta_X = 100 \times (X_{\mathrm{1D}} / X_{\mathrm{FEM}} - 1)$。

| 算例工况 | 流动与传热机制 | 计算模型 | $Q$ (W) | $\delta_Q$ (%) | $\Delta p$ (Pa) | $\delta_{\Delta p}$ (%) | $T_{\mathrm{out}}$ (K) | $R_{\mathrm{th}}$ ($\text{K}\cdot\text{W}^{-1}$) | $\delta_{R}$ (%) |
| :--- | :--- | :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| `Case1_ConjugateTube` | 圆管层流（抛物线入口） | 二维有限元基准 (FEM) | 1.1115 | — | 3.290 | — | 296.357 | 9.5471 | — |
| | | 一维逐段变物性基准 | 1.0825 | −2.61 | 3.513 | +6.77 | 296.927 | 10.3739 | +8.66 |
| `Case1_Uniform` | 圆管层流（均匀入口） | 二维有限元基准 (FEM) | 1.1225 | — | 3.978 | — | 296.124 | 9.2162 | — |
| | | 一维逐段变物性基准 | 1.0825 | −3.57 | 3.513 | −11.69 | 296.927 | 10.3739 | +12.56 |
| `Case2_SupercriticalCO2` | 超临界 $\mathrm{CO_2}$ 层流（9 MPa） | 二维有限元基准 (FEM) | 1.9849 | — | 65.665 | — | 304.482 | 7.6654 | — |
| | | 一维逐段变物性基准 | 1.7011 | −14.30 | 50.871 | −22.53 | 308.782 | 10.9762 | +43.19 |
| | | **一维分层–浮升力修正** | **2.0087** | **+1.20** | **64.551** | **−1.70** | **304.048** | **7.3769** | **−3.76** |
| `Case3_3DMicrochannel` | 三维矩形微通道（2:1） | 三维有限元基准 (FEM) | −0.1196 | — | 28.572 | — | 308.393 | 119.2911 | — |
| | | 一维逐段变物性基准 | −0.1221 | +2.08 | 28.791 | +0.77 | 308.604 | 115.7429 | −2.97 |
| | | **一维 Shah–London 修正** | **−0.1205** | **+0.71** | **27.978** | **−2.08** | **308.464** | **118.0729** | **−1.02** |
| `Case1_Turbulent` | 圆管湍流（$k\text{–}\varepsilon$） | 二维有限元基准 (FEM) | 19.9398 | — | 34.951 | — | 301.059 | 0.7447 | — |
| | | 一维逐段变物性基准 | 18.7647 | −5.89 | 34.750 | −0.58 | 302.067 | 0.8314 | +11.64 |
| `Case6_TurbulentSupercriticalCO2` | 超临界 $\mathrm{CO_2}$ 湍流 | 二维有限元基准 (FEM) | 67.8614 | — | 219.290 | — | 311.073 | 0.2988 | — |
| | | 一维逐段变物性基准 | 64.1490 | −5.47 | 212.548 | −3.07 | 311.675 | 0.3224 | +7.89 |
| | | **一维分层–浮升力修正** | **69.1497** | **+1.90** | **219.471** | **+0.08** | **310.840** | **0.2909** | **−2.63** |
| `Case7_BuoyancySupercriticalCO2` | 竖直向下流（含重力浮升力） | 二维有限元基准 (FEM) | 1.2869 | — | −26.261 | — | 319.912 | 19.9407 | — |
| | | 一维逐段变物性基准 | 0.9701 | −24.62 | 11.650 | −144.36 | 321.533 | 27.3739 | +37.28 |
| | | **一维分层–浮升力修正** | **1.2658** | **−1.64** | **−25.610** | **−2.48** | **320.014** | **20.3173** | **+1.89** |
| `Case7_ZeroGravity` | 竖直流（无重力对照基准） | 二维有限元基准 (FEM) | 1.2021 | — | 11.449 | — | 320.321 | 21.5360 | — |
| | | 一维逐段变物性基准 | 0.9701 | −19.30 | 11.650 | +1.75 | 321.533 | 27.3739 | +27.11 |
| | | **一维分层–浮升力修正** | **1.2175** | **+1.28** | **11.927** | **+4.18** | **320.244** | **21.2284** | **−1.43** |

一维基线逐段更新主体物性。对标表中的竖管压差已扣除入口密度对应的静液柱，物性计算采用绝压。FEM 表中扣除动量与折算重力后的余项含端部效应。Case 6 的加密网格出口温度为 311.073 K，超出 303–308 K 设计区间。

### 3.3 代表性流固共轭物理场云图与径向剖面畸变

<p align="center">
  <img src="ComsolVerification/results/fields/Case2_SupercriticalCO2.png" alt="Case 2 超临界 CO2 流固共轭物理场云图" width="88%" />
  <br/>
  <em>图 2. Case 2（超临界 CO<sub>2</sub>，9.0 MPa）轴对称流固共轭温度场 T、速度模 |u| 与密度场 &rho; 分布（含等值线与固体壁面剖面线）。</em>
</p>

<p align="center">
  <img src="ComsolVerification/results/fields/Case7_profiles.png" alt="Case 7 顺浮升力径向速度、温度与密度剖面演变" width="88%" />
  <br/>
  <em>图 3. Case 7 竖直向下冷却工况下顺浮升力引起的径向轴向速度（M 型畸变）、温度与密度剖面沿程演变（z/L = 0.25, 0.50, 0.75）。</em>
</p>

### 3.4 学术验证产物清单

- **有限元验证方法与完整误差评定**：[ComsolVerification/README.md](ComsolVerification/README.md) · [English](ComsolVerification/README_EN.md)
- **21 页黑白学术专著版 PDF 报告（三线表与矢量图）**：[COMSOL_Validation_Report.pdf](ComsolVerification/results/COMSOL_Validation_Report.pdf)
- **LaTeX 论文三线表源码（`\usepackage{booktabs}`）**：[academic_tables.tex](ComsolVerification/results/tables/academic_tables.tex)
- **标准 SI 学术 CSV 数据表**：[Table1_Overall_Validation.csv](ComsolVerification/results/tables/Table1_Overall_Validation.csv) · [Table2_Grid_Independence.csv](ComsolVerification/results/tables/Table2_Grid_Independence.csv) · [Table3_Operating_Conditions.csv](ComsolVerification/results/tables/Table3_Operating_Conditions.csv)
- **三线表排版 Excel 工作簿**：[COMSOL_vs_ThermoLab_Validation.xlsx](ComsolVerification/results/COMSOL_vs_ThermoLab_Validation.xlsx)
- **SHA-256 证据校验清单（202 项产物）**：[evidence.json](ComsolVerification/results/evidence.json)

---

## 4. 仓库目录结构

```text
ThermoLab/
├── README.md / README_CN.md        # 中英双语项目总览（EN / ZH）
├── ThermoLab10/                    # ThermoLab 0.1.0 C# (.NET Framework 4.x) 核心源码
│   ├── README.md / README_CN.md    # 中英双语求解器架构与模块说明
│   ├── RefpropNative.cs            # NIST REFPROP (REFPRP64.DLL) 动态路径探测与 P/Invoke 封装
│   ├── PropertyTableCache.cs       # 双三次样条 / Hermite 代理加速与近临界区自动回退
│   ├── Cycle.cs / AdvancedCycle.cs / CascadeAndTwoStage.cs
│   ├── ChargeDrivenCycle.cs / ChargeEstimator.cs / FrostAndTransient.cs
│   ├── DetailedComponents.cs / PlateAndWetCoil.cs / FlowsheetNetwork.cs
│   ├── ModernUi.cs / Workbench.cs / SettingsCenter.cs / FlowsheetDesigner.cs
│   ├── AssemblyInfo.cs             # 0.1.0.0 程序集与 PE 版本元数据
│   ├── assets/                     # 内嵌多分辨率 .ico 与顶栏品牌图标 .png
│   └── build.bat                   # 零外部依赖 csc.exe 编译与测试脚本
├── ComsolVerification/             # 独立有限元交叉验证与学术图表/报告生成套件
│   ├── README.md / README_CN.md    # 中英双语有限元建模方法与误差评定说明
│   ├── java/                       # COMSOL API Java 模型源码（8 组主工况与补充算例）
│   ├── fieldplots.py               # 期刊级 PDF/SVG 矢量图与非彩虹云图引擎
│   ├── report.py                   # 21 页 PDF 专著、三线表 Excel 与 LaTeX/CSV 导出器
│   ├── audit.py                    # 守恒误差、数据结构与 SHA-256 证据链审计器
│   └── results/                    # 报告 PDF、矢量图、云图、CSV/XLSX/LaTeX 数据表
├── installer/                      # Windows x64 MSI 离线打包流水线
│   ├── build_msi.py                # 标准 Per-User MSI 构建脚本（Python 3.12 msilib + makecab）
│   └── dist/ThermoLab-0.1.0-x64.msi
└── assets/icons/                   # 多分辨率 Windows .ico 与 512x512 透明 .png 图标集
```

---

## 5. 安装、构建与可复现验证

### 运行前提与安装方式
- **Windows 安装包（推荐）**：从 [GitHub Releases (`v0.1.0`)](https://github.com/guoqingchcn/ThermoLab/releases/tag/v0.1.0) 下载 **`ThermoLab-0.1.0-x64.msi`**。安装包采用当前用户（Per-User）模式安装至 `%LocalAppData%\Programs\ThermoLab`（无需管理员权限），自动创建开始菜单与桌面快捷方式，并将用户配置安全保存至 `%AppData%\ThermoLab\ThermoLab.settings.xml`。
- **源码编译环境**：Windows 10 / 11 (x64)，内置 .NET Framework 4.x（直接使用系统自带 `csc.exe`，无需安装 Visual Studio）。
- **热物性计算后端**：目标计算机需自行安装正版 **NIST REFPROP 10.0**（提供 `REFPRP64.DLL`、`FLUIDS\` 与 `MIXTURES\`）。启动时程序按以下优先级自动探测路径：`REFPROP_ROOT` 环境变量 → `RPPREFIX` → `<程序目录>\REFPROP\` → `<程序目录>\` → `C:\` / `D:\` / `E:\Program Files (x86)\REFPROP` → `Program Files\REFPROP`。*本仓库不包含也不分发任何 NIST REFPROP 商业授权文件。*
- **可选复现脚本**：执行 `python installer/build_msi.py` 可离线重建 x64 MSI 安装包（Python 3.12 + 系统 `makecab.exe`）；执行 `ComsolVerification/report.py` 可重绘全部学术图表与 21 页 PDF 报告（依赖 `numpy`, `reportlab`, `pypdf`, `Pillow`, `openpyxl`, `pdftoppm`）。

点查询和批处理默认采用严格固相检查。研究亚稳态时可指定 --solid research。单相干度留空，相代码另列。除霜时长为下限，供热不足时延长。充注积分默认假定单位容积热负荷均匀。请使用 ASCII 路径安装 REFPROP。

使用 Python 3.12 x64 执行 `python installer/build_msi.py --verify-only` 核验四个嵌入文件和[安装包 SHA-256](installer/dist/ThermoLab-0.1.0-x64.msi.sha256)。

### 本地编译与物性自检

```bat
cd ThermoLab10
build.bat
bin\ThermoLab10.exe /test
bin\ThermoLab10.exe
```

### 审计 COMSOL 验证证据链

```bat
cd ComsolVerification
python audit.py
```

---

## 6. 参考文献与引用格式

1. Lemmon, E. W., Bell, I. H., Huber, M. L., & McLinden, M. O. (2018). *NIST Standard Reference Database 23: Reference Fluid Thermodynamic and Transport Properties—REFPROP, Version 10.0*. National Institute of Standards and Technology.
2. Shah, R. K., & London, A. L. (1978). *Laminar Flow Forced Convection in Ducts*. Academic Press, New York.
3. Gnielinski, V. (1976). New equations for heat and mass transfer in turbulent pipe and channel flow. *International Chemical Engineering*, 16(2), 359–368.
4. Jackson, J. D. (2013). Fluid flow and convective heat transfer to fluids at supercritical pressure. *Nuclear Engineering and Design*, 264, 24–40.

如在学术研究或论文中引用 **ThermoLab** 或其流固共轭传热有限元对标基准数据集，可使用以下 BibTeX 格式：

```bibtex
@software{ThermoLab_2026,
  title   = {ThermoLab: An Open-Source Engineering Workbench for Multi-Parameter Thermophysical Properties, Thermodynamic Cycle Simulation, and Conjugate Heat Transfer Modeling},
  version = {0.1.0},
  year    = {2026},
  url     = {https://github.com/guoqingchcn/ThermoLab}
}
```
