<p align="center">
  <img src="assets/icons/ThermoLab_Light.png" alt="ThermoLab 0.1.0" width="112" />
</p>

<h1 align="center">ThermoLab</h1>

<p align="center">
  <strong>An Open-Source Engineering Workbench for Multi-Parameter Thermophysical Properties, Thermodynamic Cycle Simulation, and Conjugate Heat Transfer Modeling</strong>
</p>

<p align="center">
  <strong>English</strong> &nbsp;|&nbsp; <a href="README_CN.md">简体中文</a>
</p>

<p align="center">
  <img src="https://img.shields.io/badge/Version-0.1.0-1D4ED8?style=flat-square" alt="Version 0.1.0" />
  <img src="https://img.shields.io/badge/Platform-Windows%20x64%20%7C%20.NET%204.x-0F172A?style=flat-square" alt="Windows x64" />
  <img src="https://img.shields.io/badge/EoS%20Backend-NIST%20REFPROP%2010.0-0E7490?style=flat-square" alt="NIST REFPROP 10.0" />
  <img src="https://img.shields.io/badge/FEM%20Verification-8%20Benchmarks%20PASS-15803D?style=flat-square" alt="FEM Verified" />
</p>

---

## 1. Abstract & Scientific Motivation

Accurate modeling of vapor-compression refrigeration cycles, transcritical $\mathrm{CO_2}$ systems, and compact conjugate heat exchangers requires tight coupling between high-accuracy multi-parameter Helmholtz equations of state (EoS) and reduced-order transport solvers. Near the pseudocritical temperature ($T \approx T_{\mathrm{pc}}$) of supercritical fluids, pronounced radial gradients in isobaric heat capacity $c_p(T,p)$, density $\rho(T,p)$, and dynamic viscosity $\mu(T,p)$ invalidate constant-property one-dimensional (1D) heat-transfer correlations and can induce buoyancy-driven radial velocity distortion (M-shaped velocity profiles).

**ThermoLab (v0.1.0)** provides a unified desktop scientific workbench and numerical cross-validation suite comprising:

1. **Multi-Parameter EoS Evaluation & Accelerated Surrogates**: Native P/Invoke coupling to NIST REFPROP (`REFPRP64.DLL`) with dynamic installation-path resolution, bicubic Hermite / tensor-spline property caching, and automatic fallback in the near-critical region.
2. **Modular Thermodynamic Cycle & Process Flowsheet Solvers**: Single-stage, internal heat exchanger (IHX), two-stage intercooled, cascade, transcritical $\mathrm{CO_2}$, charge-driven inventory (multiple void-fraction closures), frost/defrost transient, and free-topology process flowsheet (PFD) solvers with second-law exergy destruction accounting.
3. **1D Distributed-Parameter Conjugate Heat Exchanger Solvers**: Axial finite-volume marching incorporating radial wall conduction, Shah–London aspect-ratio closures for non-circular microchannels, and radial property-stratification / buoyancy corrections for supercritical $\mathrm{CO_2}$.
4. **Independent 2D/3D Conjugate FEM Cross-Validation**: Eight fully converged COMSOL Multiphysics laminar, turbulent ($k\text{–}\varepsilon$), 3D rectangular microchannel, and supercritical buoyancy benchmark cases sharing identical NIST REFPROP 10.0 property tables, accompanied by publication-grade figures, a 21-page validation monograph, and LaTeX `booktabs` data tables.

---

## 2. Governing Formulations & Numerical Closures

### 2.1 One-Dimensional Conjugate Heat Transfer Conservation

Along an axial control volume $\Delta z$ of a channel with hydraulic diameter $D_h = 4A_c / P_w$, wetted perimeter $P_w$, and solid wall (thermal conductivity $k_w$, inner/outer radii $r_i, r_o$), the steady distributed-parameter conservation equations are discretized as:

$$\dot{m} = \rho u_m A_c = \text{const.}$$

$$-\frac{\mathrm{d}p}{\mathrm{d}z} = \underbrace{f \frac{\rho u_m^2}{2 D_h}}_{\text{viscous friction}} + \underbrace{\frac{\mathrm{d}}{\mathrm{d}z}\left(\beta_m \rho u_m^2\right)}_{\text{momentum acceleration}} + \underbrace{\bar{\rho}_A g \sin\theta}_{\text{hydrostatic head}}$$

$$\dot{m}\frac{\mathrm{d}h}{\mathrm{d}z} = -q''_w P_w, \qquad q''_w = \frac{T_b - T_\infty}{R''_{\mathrm{conv,i}} + R''_{\mathrm{wall}} + R''_{\mathrm{conv,o}}}$$

where the cylindrical wall radial conduction resistance per unit inner surface area is $R''_{\mathrm{wall}} = \frac{r_i}{k_w}\ln\!\left(\frac{r_o}{r_i}\right)$.

### 2.2 Non-Circular Microchannel & Supercritical Closures

- **Rectangular Microchannel Aspect-Ratio Closure (Shah & London, 1978)**: For laminar flow in rectangular ducts of aspect ratio $\alpha^* = H / W \in (0, 1]$, aspect-ratio-dependent Poiseuille numbers $\mathrm{Po}(\alpha^*) = f\mathrm{Re}$ and fully developed Nusselt numbers $\mathrm{Nu}_{\mathrm{fd}}(\alpha^*)$ replace circular-tube baselines.
- **Supercritical Radial Property Stratification & Buoyancy Correction**: Across the pseudocritical region ($p = 9.0\text{ MPa}$, $T_{\mathrm{pc}} = 313.15\text{ K}$ for $\mathrm{CO_2}$, with $c_{p,\max} = 12.833\text{ kJ}\cdot\text{kg}^{-1}\cdot\text{K}^{-1}$), bulk-to-wall property ratios $\left(\bar{c}_p / c_{p,b}\right)^n$, $\left(\rho_w / \rho_b\right)^m$, and the buoyancy parameter $\mathrm{Bo}^* = \mathrm{Gr}_{\rho,w} / (\mathrm{Re}^{2.7}\mathrm{Pr}^{0.5})$ account for radial property stratification and buoyancy-assisted flow distortion.

A positive pressure drop is inlet minus outlet. Inclination is positive uphill. $\bar{\rho}_A$ denotes area-mean density and $\beta_m$ the momentum correction factor. For stratified laminar supercritical flow in round tubes, $x=(r/R)^2$ and $u/U=2(1-x)[1+a(x-1/3)]$ give $\beta_m=4/3-2a/9+8a^2/135$. Axial buoyancy and viscous development determine $a$, which vanishes in zero gravity. The export distinguishes wall-density, temperature-integrated and gravity-enabled buoyancy indicators.

<p align="center">
  <img src="ComsolVerification/results/CO2_REFPROP.png" alt="Supercritical CO2 Thermophysical Properties at 9.0 MPa" width="82%" />
  <br/>
  <em>Figure 1. Isobaric specific heat capacity c<sub>p</sub> and density &rho; of supercritical CO<sub>2</sub> at p = 9.0 MPa across the pseudocritical peak (T<sub>pc</sub> = 313.15 K, NIST REFPROP 10.0).</em>
</p>

### 2.3 Second-Law Exergy Accounting

Component-level irreversibility and cycle exergy efficiency are evaluated consistently relative to the dead state $(T_0, p_0)$ with specific enthalpy $h_0$ and entropy $s_0$:

$$e_x = (h - h_0) - T_0(s - s_0), \qquad \dot{E}_{D,k} = T_0 \dot{S}_{\mathrm{gen},k} \ge 0$$

---

## 3. Cross-Validation Against 2D/3D Conjugate FEM

To evaluate reduced-order model fidelity independently of empirical scatter, **8 conjugate fluid–solid benchmark cases** were solved in COMSOL Multiphysics (Weakly Compressible Non-Isothermal Flow + Conjugate Solid Heat Transfer) on both **Standard** and **Refined** meshes using identical NIST REFPROP 10.0 property tables ($\Delta T = 0.2\text{ K}$).

### 3.1 Grid Independence & Global Conservation

All refined FEM reference solutions satisfy strict conservation and mesh-independence criteria:
- Global mass imbalance: $\varepsilon_{\dot{m}} \in [0.0009\%,\; 0.0475\%]$ ($< 0.05\%$)
- Global energy imbalance: $\varepsilon_E \in [0.0135\%,\; 0.2247\%]$ ($< 0.25\%$)
- Mesh-refinement sensitivity (Standard vs. Refined, $> 2.4\times$ elements): $\Delta_{\mathrm{grid}} Q \le 0.0891\%$, $\Delta_{\mathrm{grid}} \Delta p \le 0.2015\%$

### 3.2 Overall Quantitative Comparison (Refined FEM Reference)

Relative deviation is defined as $\delta_X = 100 \times (X_{\mathrm{1D}} / X_{\mathrm{FEM}} - 1)$.

| Benchmark Case | Physical Regime | Model | $Q$ (W) | $\delta_Q$ (%) | $\Delta p$ (Pa) | $\delta_{\Delta p}$ (%) | $T_{\mathrm{out}}$ (K) | $R_{\mathrm{th}}$ ($\text{K}\cdot\text{W}^{-1}$) | $\delta_{R}$ (%) |
| :--- | :--- | :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| `Case1_ConjugateTube` | Laminar tube (parabolic inlet) | 2D FEM (Refined) | 1.1115 | — | 3.290 | — | 296.357 | 9.5471 | — |
| | | 1D Baseline | 1.0825 | −2.61 | 3.513 | +6.77 | 296.927 | 10.3739 | +8.66 |
| `Case1_Uniform` | Laminar tube (uniform inlet) | 2D FEM (Refined) | 1.1225 | — | 3.978 | — | 296.124 | 9.2162 | — |
| | | 1D Baseline | 1.0825 | −3.57 | 3.513 | −11.69 | 296.927 | 10.3739 | +12.56 |
| `Case2_SupercriticalCO2` | Supercritical $\mathrm{CO_2}$ laminar (9 MPa) | 2D FEM (Refined) | 1.9849 | — | 65.665 | — | 304.482 | 7.6654 | — |
| | | 1D Baseline | 1.7011 | −14.30 | 50.871 | −22.53 | 308.782 | 10.9762 | +43.19 |
| | | **1D Stratified–Buoyancy** | **2.0087** | **+1.20** | **64.551** | **−1.70** | **304.048** | **7.3769** | **−3.76** |
| `Case3_3DMicrochannel` | 3D rectangular microchannel (2:1) | 3D FEM (Refined) | −0.1196 | — | 28.572 | — | 308.393 | 119.2911 | — |
| | | 1D Baseline | −0.1221 | +2.08 | 28.791 | +0.77 | 308.604 | 115.7429 | −2.97 |
| | | **1D Shah–London** | **−0.1205** | **+0.71** | **27.978** | **−2.08** | **308.464** | **118.0729** | **−1.02** |
| `Case1_Turbulent` | Turbulent tube ($k\text{–}\varepsilon$) | 2D FEM (Refined) | 19.9398 | — | 34.951 | — | 301.059 | 0.7447 | — |
| | | 1D Baseline | 18.7647 | −5.89 | 34.750 | −0.58 | 302.067 | 0.8314 | +11.64 |
| `Case6_TurbulentSupercriticalCO2` | Supercritical $\mathrm{CO_2}$ turbulent | 2D FEM (Refined) | 67.8614 | — | 219.290 | — | 311.073 | 0.2988 | — |
| | | 1D Baseline | 64.1490 | −5.47 | 212.548 | −3.07 | 311.675 | 0.3224 | +7.89 |
| | | **1D Stratified–Buoyancy** | **69.1497** | **+1.90** | **219.471** | **+0.08** | **310.840** | **0.2909** | **−2.63** |
| `Case7_BuoyancySupercriticalCO2` | Vertical downward supercritical $\mathrm{CO_2}$ | 2D FEM (Refined) | 1.2869 | — | −26.261 | — | 319.912 | 19.9407 | — |
| | | 1D Baseline | 0.9701 | −24.62 | 11.650 | −144.36 | 321.533 | 27.3739 | +37.28 |
| | | **1D Stratified–Buoyancy** | **1.2658** | **−1.64** | **−25.610** | **−2.48** | **320.014** | **20.3173** | **+1.89** |
| `Case7_ZeroGravity` | Vertical zero-gravity reference | 2D FEM (Refined) | 1.2021 | — | 11.449 | — | 320.321 | 21.5360 | — |
| | | 1D Baseline | 0.9701 | −19.30 | 11.650 | +1.75 | 321.533 | 27.3739 | +27.11 |
| | | **1D Stratified–Buoyancy** | **1.2175** | **+1.28** | **11.927** | **+4.18** | **320.244** | **21.2284** | **−1.43** |

The 1D baseline updates bulk properties in every cell. Reported vertical pressure differences subtract the inlet-density column. The property solver uses absolute pressure. The FEM remainder after removing momentum and reduced gravity includes end effects. The refined Case 6 outlet of 311.073 K falls outside the 303–308 K design range.

### 3.3 Representative Field Contours & Radial Buoyancy Distortion

<p align="center">
  <img src="ComsolVerification/results/fields/Case2_SupercriticalCO2.png" alt="Case 2 Supercritical CO2 Conjugate Field Contours" width="88%" />
  <br/>
  <em>Figure 2. Axisymmetric conjugate temperature T, fluid velocity magnitude |u|, and density &rho; distributions with iso-contours and hatched metal wall for Case 2 (supercritical CO<sub>2</sub>, 9.0 MPa).</em>
</p>

<p align="center">
  <img src="ComsolVerification/results/fields/Case7_profiles.png" alt="Case 7 Radial Buoyancy Profiles" width="88%" />
  <br/>
  <em>Figure 3. Buoyancy-induced evolution of radial axial-velocity (M-shaped distortion), temperature, and density profiles at z/L = 0.25, 0.50, and 0.75 under aiding buoyancy vs. zero-gravity reference (Case 7).</em>
</p>

### 3.4 Publication-Ready Verification Artifacts

- **Detailed FEM Methodology**: [ComsolVerification/README_EN.md](ComsolVerification/README_EN.md) · [简体中文](ComsolVerification/README.md)
- **21-Page Validation Monograph (PDF, Three-Line `booktabs` Tables & Vector Figures)**: [COMSOL_Validation_Report.pdf](ComsolVerification/results/COMSOL_Validation_Report.pdf)
- **LaTeX Manuscript Tables (`\usepackage{booktabs}`)**: [academic_tables.tex](ComsolVerification/results/tables/academic_tables.tex)
- **Standardized SI CSV Datasets**: [Table1_Overall_Validation.csv](ComsolVerification/results/tables/Table1_Overall_Validation.csv) · [Table2_Grid_Independence.csv](ComsolVerification/results/tables/Table2_Grid_Independence.csv) · [Table3_Operating_Conditions.csv](ComsolVerification/results/tables/Table3_Operating_Conditions.csv)
- **Booktabs-Formatted Excel Workbook**: [COMSOL_vs_ThermoLab_Validation.xlsx](ComsolVerification/results/COMSOL_vs_ThermoLab_Validation.xlsx)
- **SHA-256 Evidence Manifest (202 Artifacts)**: [evidence.json](ComsolVerification/results/evidence.json)

---

## 4. Repository Architecture

```text
ThermoLab/
├── README.md / README_CN.md        # Bilingual repository overview (EN / ZH)
├── ThermoLab10/                    # ThermoLab 0.1.0 C# (.NET Framework 4.x) application source
│   ├── README.md / README_CN.md    # Bilingual solver architecture & module reference
│   ├── RefpropNative.cs            # Dynamic P/Invoke bridge to NIST REFPROP (REFPRP64.DLL)
│   ├── PropertyTableCache.cs       # Bicubic spline & Hermite surrogate with critical fallback
│   ├── Cycle.cs / AdvancedCycle.cs / CascadeAndTwoStage.cs
│   ├── ChargeDrivenCycle.cs / ChargeEstimator.cs / FrostAndTransient.cs
│   ├── DetailedComponents.cs / PlateAndWetCoil.cs / FlowsheetNetwork.cs
│   ├── ModernUi.cs / Workbench.cs / SettingsCenter.cs / FlowsheetDesigner.cs
│   ├── AssemblyInfo.cs             # Version 0.1.0.0 PE metadata
│   ├── assets/                     # Embedded multi-resolution ICO & header PNG
│   └── build.bat                   # Zero-dependency csc.exe build & verification driver
├── ComsolVerification/             # Independent FEM cross-validation & publishing pipeline
│   ├── README.md / README_CN.md    # Bilingual FEM methodology & error analysis
│   ├── java/                       # COMSOL API Java model sources (8 benchmarks + extended study)
│   ├── fieldplots.py               # Publication-grade PDF/SVG vector plot & contour engine
│   ├── report.py                   # 21-page monograph, booktabs Excel & LaTeX/CSV exporter
│   ├── audit.py                    # Conservation, schema & SHA-256 integrity verifier
│   └── results/                    # PDF monograph, SVG/PNG figures, CSV/XLSX/LaTeX tables
├── installer/                      # Offline Windows x64 MSI packaging pipeline
│   ├── build_msi.py                # Standard per-user MSI builder (Python 3.12 msilib + makecab)
│   └── dist/ThermoLab-0.1.0-x64.msi
└── assets/icons/                   # Multi-resolution Windows .ico & 512x512 RGBA .png icon sets
```

---

## 5. Installation, Build & Reproducibility

### Prerequisites & Installation
- **Windows Installer (Recommended)**: Download **`ThermoLab-0.1.0-x64.msi`** from [GitHub Releases (`v0.1.0`)](https://github.com/guoqingchcn/ThermoLab/releases/tag/v0.1.0). The installer performs a per-user installation to `%LocalAppData%\Programs\ThermoLab` (no administrator privileges required), creates Start Menu and Desktop shortcuts, and stores user configuration in `%AppData%\ThermoLab\ThermoLab.settings.xml`.
- **OS & Compiler (Build from Source)**: Windows 10 / 11 (x64) with built-in .NET Framework 4.x (`csc.exe`; Visual Studio is not required).
- **Thermophysical Property Backend**: Licensed installation of **NIST REFPROP 10.0** (providing `REFPRP64.DLL`, `FLUIDS\`, and `MIXTURES\`). At startup, ThermoLab resolves REFPROP automatically in priority order: `REFPROP_ROOT` → `RPPREFIX` → `<AppDir>\REFPROP\` → `<AppDir>\` → `C:\` / `D:\` / `E:\Program Files (x86)\REFPROP` → `Program Files\REFPROP`. *No proprietary NIST REFPROP binaries or fluid files are redistributed in this repository.*
- **Optional Pipelines**: `python installer/build_msi.py` rebuilds the x64 MSI package (Python 3.12 + Windows `makecab.exe`); `ComsolVerification/report.py` regenerates the academic figures and monograph (`numpy`, `reportlab`, `pypdf`, `Pillow`, `openpyxl`, `pdftoppm`).

Point and batch queries default to strict solid-phase checks. Use --solid research for metastable states. Single-phase quality is blank and the phase code is separate. The defrost duration is a minimum and increases when heat input is insufficient. Inventory integration assumes uniform duty per unit internal volume. Use an ASCII installation path for REFPROP.

Use Python 3.12 x64 and `python installer/build_msi.py --verify-only` to verify the four embedded files and the [installer SHA-256](installer/dist/ThermoLab-0.1.0-x64.msi.sha256).

### Build & Self-Test

```bat
cd ThermoLab10
build.bat
bin\ThermoLab10.exe /test
bin\ThermoLab10.exe
```

### Audit COMSOL Validation Artifacts

```bat
cd ComsolVerification
python audit.py
```

---

## 6. References & Citation

1. Lemmon, E. W., Bell, I. H., Huber, M. L., & McLinden, M. O. (2018). *NIST Standard Reference Database 23: Reference Fluid Thermodynamic and Transport Properties—REFPROP, Version 10.0*. National Institute of Standards and Technology.
2. Shah, R. K., & London, A. L. (1978). *Laminar Flow Forced Convection in Ducts*. Academic Press, New York.
3. Gnielinski, V. (1976). New equations for heat and mass transfer in turbulent pipe and channel flow. *International Chemical Engineering*, 16(2), 359–368.
4. Jackson, J. D. (2013). Fluid flow and convective heat transfer to fluids at supercritical pressure. *Nuclear Engineering and Design*, 264, 24–40.

If you reference **ThermoLab** or its conjugate heat-transfer validation benchmark dataset in academic work, please cite:

```bibtex
@software{ThermoLab_2026,
  title   = {ThermoLab: An Open-Source Engineering Workbench for Multi-Parameter Thermophysical Properties, Thermodynamic Cycle Simulation, and Conjugate Heat Transfer Modeling},
  version = {0.1.0},
  year    = {2026},
  url     = {https://github.com/guoqingchcn/ThermoLab}
}
```
