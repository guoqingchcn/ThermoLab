# 2D/3D Conjugate Finite-Element Cross-Validation Suite (COMSOL)

**English** &nbsp;|&nbsp; [简体中文](README.md) &nbsp;|&nbsp; [Repository Home](../README.md)

---

## 1. Purpose & Physical Scope

This directory contains the independent **COMSOL Multiphysics 2D/3D conjugate heat-transfer verification suite** used to benchmark the one-dimensional (1D) distributed-parameter heat exchanger solvers in **ThermoLab 0.1.0**.

To eliminate thermophysical property discrepancies, all fluid properties ($\rho, c_p, \mu, k, h$) are generated from **NIST REFPROP 10.0** at identical reference absolute pressures on a uniform $\Delta T = 0.2\text{ K}$ grid ($289.15\text{–}333.15\text{ K}$, 221 points) and embedded verbatim into both the COMSOL Java models and the 1D solver.

Eight primary benchmark cases span four distinct physical regimes:
1. **Laminar Conjugate Circular Tube**: Parabolic (`Case1_ConjugateTube`) and uniform (`Case1_Uniform`) inlet velocity profiles (superheated R134a, $p = 0.40\text{ MPa}$).
2. **3D Rectangular Microchannel**: Aspect ratio $2:1$ conjugate copper microchannel (`Case3_3DMicrochannel`), isolating non-circular cross-section closures (Shah–London vs. circular baseline).
3. **Turbulent Conjugate Tube ($k\text{–}\varepsilon$)**: Subcritical R134a (`Case1_Turbulent`) and supercritical $\mathrm{CO_2}$ (`Case6_TurbulentSupercriticalCO2`, $p = 9.0\text{ MPa}$).
4. **Supercritical $\mathrm{CO_2}$ Laminar & Vertical Aiding Buoyancy**: Horizontal laminar cooling across the pseudocritical peak (`Case2_SupercriticalCO2`, $T_{\mathrm{pc}} = 313.15\text{ K}$) and paired vertical downward flow with gravity (`Case7_BuoyancySupercriticalCO2`) vs. zero-gravity reference (`Case7_ZeroGravity`).

## 2. Numerical Quality & Conservation Criteria

Every benchmark case is solved on both **Standard** and **Refined** finite-element meshes ($> 2.4\times$ element count):
- Global mass conservation error: $\varepsilon_{\dot{m}} < 0.05\%$ across all 8 refined meshes.
- Global energy conservation error: $\varepsilon_E < 0.25\%$ across all 8 refined meshes.
- Mesh-refinement sensitivity: $\Delta_{\mathrm{grid}} Q \le 0.0891\%$, $\Delta_{\mathrm{grid}} \Delta p \le 0.2015\%$.

## 3. Publication-Grade Deliverables

All figures and tables follow Elsevier (*Int. J. Heat Mass Transfer*) / ASME and GB/T scientific publication conventions (closed 4-sided axis frames, inward major/minor ticks, grayscale-compatible markers, perceptually uniform non-rainbow colormaps with iso-contours and $45^\circ$ hatched solid walls, and three-line `booktabs` tables):

- **21-Page Validation Monograph (PDF)**: [`results/COMSOL_Validation_Report.pdf`](results/COMSOL_Validation_Report.pdf)
- **LaTeX Three-Line Tables (`\usepackage{booktabs}`)**: [`results/tables/academic_tables.tex`](results/tables/academic_tables.tex)
- **Standardized SI CSV Tables**:
  - [`results/tables/Table1_Overall_Validation.csv`](results/tables/Table1_Overall_Validation.csv)
  - [`results/tables/Table2_Grid_Independence.csv`](results/tables/Table2_Grid_Independence.csv)
  - [`results/tables/Table3_Operating_Conditions.csv`](results/tables/Table3_Operating_Conditions.csv)
- **Booktabs-Styled Excel Workbook**: [`results/COMSOL_vs_ThermoLab_Validation.xlsx`](results/COMSOL_vs_ThermoLab_Validation.xlsx)
- **Vector Figures & Field Contours**: [`results/CO2_REFPROP.svg`](results/CO2_REFPROP.svg), [`results/Case1_ConjugateTube.svg`](results/Case1_ConjugateTube.svg) – [`results/Case7_ZeroGravity.svg`](results/Case7_ZeroGravity.svg), and [`results/fields/`](results/fields/)
- **SHA-256 Integrity Manifest (202 Artifacts)**: [`results/evidence.json`](results/evidence.json)

## 4. Pipeline & Integrity Audit

- `fieldplots.py`: Dual ReportLab PDF + SVG vector plotting and marching-squares contour engine.
- `report.py`: Generates the 21-page monograph, restyles the Excel workbook in `booktabs` format, exports LaTeX/CSV tables, and triggers `audit.py`.
- `audit.py`: Verifies conservation tolerances, XML/SVG syntax, workbook integrity, and SHA-256 hashes against `results/evidence.json`.

To audit all existing verification artifacts offline:

```bat
python audit.py
```

For the full Chinese technical methodology and detailed case-by-case error discussion, see [`README.md`](README.md).
