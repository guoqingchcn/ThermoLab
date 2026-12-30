"""Generate academic publication-style PDF monograph, three-line (booktabs) Excel/LaTeX/CSV
data tables, standalone vector figures, and technical documentation from verified FEM data.
"""
import csv
import json
import math
import os
import shutil
import subprocess
import sys
import xml.etree.ElementTree as ET
import zipfile
from pathlib import Path

import openpyxl
from openpyxl.styles import Alignment, Border, Font, PatternFill, Side
from pypdf import PdfReader
from reportlab.lib.colors import HexColor
from reportlab.pdfgen.canvas import Canvas

from fieldplots import (
    BLACK,
    DARK,
    GRAY,
    draw_pdf_mixed,
    fmt_num,
    measure_mixed,
    plane,
    profiles,
    register_academic_fonts,
    render_axial_case,
    render_co2_properties,
)

os.chdir(Path(__file__).parent)
register_academic_fonts()

out = Path('results')
tables_dir = out / 'tables'
tables_dir.mkdir(parents=True, exist_ok=True)

tabs = json.loads((out / 'report.json').read_text(encoding='utf-8-sig'))
su, me, ip, pr, prop, shape, gate, zone, dev = [x['rows'] for x in tabs]


def find(key, arr):
    return [v for v in arr if v[0] == key]


tube = 'Case1_ConjugateTube'
plug = 'Case1_Uniform'
co = 'Case2_SupercriticalCO2'
micro = 'Case3_3DMicrochannel'
turb_r134a = 'Case1_Turbulent'
gas = 'Case6_TurbulentSupercriticalCO2'
down = 'Case7_BuoyancySupercriticalCO2'
zero = 'Case7_ZeroGravity'

# Neutral academic designations replacing internal software brand names
CASE_LABELS = {
    tube: 'Case 1a 圆管层流 (充分发展入口)',
    plug: 'Case 1b 圆管层流 (均匀速度入口)',
    turb_r134a: 'Case 1c 圆管湍流 (Re = 16000)',
    co: 'Case 2 超临界 CO₂ 层流冷却',
    micro: 'Case 3 三维矩形微通道 (2:1)',
    gas: 'Case 4 超临界 CO₂ 湍流气冷',
    down: 'Case 5a 超临界竖直向下流 (含重力)',
    zero: 'Case 5b 超临界竖直流 (零重力基准)',
}

CASE_SHORT = {
    tube: '圆管层流 (抛物线入口)',
    plug: '圆管层流 (均匀入口)',
    turb_r134a: '圆管湍流 (k–ε)',
    co: '超临界 CO₂ 层流',
    micro: '三维矩形微通道',
    gas: '超临界 CO₂ 湍流',
    down: '竖直向下流 (含重力)',
    zero: '竖直流 (无重力基准)',
}

MODEL_ACADEMIC = {
    'COMSOL': '2D/3D FEM',
    'ThermoLab': '1D Baseline',
    'Shah-London': '1D Shah–London',
    'V9': '1D Stratified–Buoyancy',
}

MODEL_CN = {
    'COMSOL': '有限元基准 (FEM)',
    'ThermoLab': '一维逐段变物性基准',
    'Shah-London': '一维截面长宽比修正',
    'V9': '一维分层–浮升力模型',
}

peak = max(find(co, prop), key=lambda v: v[3])
L = find(tube, pr)
U = find(plug, pr)
C = find(co, pr)
D = find(micro, pr)
hi, low = find(co, su)[:2]
s3 = find(micro, su)

layers = []
mass_peaks = []
for row in ip:
    name = row[0]
    case_no = {tube: 1, plug: 5, co: 2, micro: 3, turb_r134a: 4, gas: 6, down: 7, zero: 8}[name]
    with (out / f'case{case_no}_comsol.csv').open(encoding='ascii') as f:
        stations = list(csv.DictReader(f))
    for j in range(2):
        err, pos = max(
            (100.0 * abs(float(v['m_kg_s']) / row[11] - 1.0), float(v['z_m']))
            for v in stations if int(v['fine']) == j
        )
        mass_peaks.append([name, '加密网格' if j else '标准网格', pos * 1000.0, err])
        if j and err >= 0.2:
            raise ValueError('Fine grid station mass imbalance ' + name)
    with Path('logs', name + '.trace').open(encoding='utf-8-sig') as trace:
        edges = [list(map(float, v.split()[2:])) for v in trace if v.startswith('first layers ')]
    assert len(edges) == 2
    for mesh_tag, (x, z, y) in zip(['标准网格', '加密网格'], edges):
        layers.append([name, mesh_tag, x * 1e6, y * 1e6 if y else None, z * 1e6])


def format_fixed(val, kind='g4', signed=False):
    """Academic fixed-decimal / scientific formatter with true Unicode minus sign (−)."""
    if val is None or val == '':
        return '—'
    if isinstance(val, str):
        return MODEL_ACADEMIC.get(val, CASE_SHORT.get(val, val))
    if not math.isfinite(val):
        return '—'
    if kind == 'int':
        s = f'{int(round(val)):d}'
    elif kind == 'f1':
        s = f'{val:+.1f}' if signed else f'{val:.1f}'
    elif kind == 'f2':
        s = f'{val:+.2f}' if signed else f'{val:.2f}'
    elif kind == 'f3':
        s = f'{val:+.3f}' if signed else f'{val:.3f}'
    elif kind == 'f4':
        s = f'{val:+.4f}' if signed else f'{val:.4f}'
    elif kind == 'sci':
        s = f'{val:.3e}'
    else:
        s = fmt_num(val, 5)
    return s.replace('-', '−')


def restyle_workbook_booktabs(xlsx_path):
    """Restyle COMSOL_vs_ThermoLab_Validation.xlsx into pure academic three-line (booktabs) format."""
    wb = openpyxl.load_workbook(xlsx_path)
    no_fill = PatternFill(fill_type=None)
    top_thick = Side(style='medium', color='000000')
    mid_thin = Side(style='thin', color='000000')
    bot_thick = Side(style='medium', color='000000')
    none_side = Side(style=None)

    font_header = Font(name='Times New Roman', size=10.5, bold=True, color='000000')
    font_body = Font(name='Times New Roman', size=10.0, bold=False, color='000000')

    header_Clean = {
        '算例': '工况标识 (Case)',
        '模型': '计算方法 (Method)',
        '散热 W': '换热量 Q (W)',
        '偏差 %': '相对偏差 δ (%)',
        '静压降 Pa': '静压降 Δp (Pa)',
        '出口 K': '出口温度 T_out (K)',
        '温差 K': '出口温差 ΔT_out (K)',
        '热阻 K/W': '总热阻 R_th (K/W)',
        '壁剪切或余项 Pa': '1D 壁剪切 / FEM 余项 (Pa)',
        '动量 Pa': '动量项 Δp_mom (Pa)',
    }

    for ws in wb.worksheets:
        ws.views.sheetView[0].showGridLines = True
        max_r = ws.max_row
        max_c = ws.max_column
        col_widths = [10] * (max_c + 1)

        for r in range(1, max_r + 1):
            ws.row_dimensions[r].height = 22 if r == 1 else 19
            for c_idx in range(1, max_c + 1):
                cell = ws.cell(row=r, column=c_idx)
                cell.fill = no_fill
                val = cell.value

                if r == 1 and isinstance(val, str):
                    # Keep clean academic header label
                    cell.value = header_Clean.get(val, val)
                    cell.font = font_header
                    cell.border = Border(top=top_thick, bottom=mid_thin, left=none_side, right=none_side)
                    cell.alignment = Alignment(
                        horizontal='left' if c_idx <= 2 else 'right',
                        vertical='center'
                    )
                else:
                    if isinstance(val, str):
                        if val in MODEL_ACADEMIC:
                            cell.value = MODEL_ACADEMIC[val]
                    cell.font = font_body
                    is_last = (r == max_r)
                    cell.border = Border(
                        top=none_side,
                        bottom=bot_thick if is_last else none_side,
                        left=none_side,
                        right=none_side,
                    )
                    if isinstance(cell.value, (int, float)):
                        cell.alignment = Alignment(horizontal='right', vertical='center')
                        av = abs(float(cell.value))
                        if isinstance(cell.value, int) or (av >= 100 and float(cell.value).is_integer()):
                            cell.number_format = '#,##0'
                        elif 0 < av < 1e-3 or av >= 1e5:
                            cell.number_format = '0.000E+00'
                        elif av >= 100:
                            cell.number_format = '0.000'
                        else:
                            cell.number_format = '0.0000'
                    else:
                        cell.alignment = Alignment(horizontal='left', vertical='center')

                disp = str(cell.value or '')
                w_est = sum(2 if ord(ch) > 127 else 1 for ch in disp) + 4
                if w_est > col_widths[c_idx]:
                    col_widths[c_idx] = min(36, w_est)

        for c_idx in range(1, max_c + 1):
            col_letter = openpyxl.utils.get_column_letter(c_idx)
            ws.column_dimensions[col_letter].width = col_widths[c_idx]

    wb.save(xlsx_path)


def export_academic_csv_and_latex():
    """Export standalone journal-ready CSV data tables and LaTeX booktabs tables."""
    # Table 1: Overall heat transfer & pressure drop validation (all 8 cases)
    t1_path = tables_dir / 'Table1_Overall_Validation.csv'
    with t1_path.open('w', newline='', encoding='utf-8') as f:
        w = csv.writer(f)
        w.writerow(['Case_ID', 'Regime', 'Method', 'Q_W', 'Err_Q_pct', 'dp_Pa', 'Err_dp_pct',
                    'T_out_K', 'dT_out_K', 'R_th_K_per_W', 'Err_R_th_pct', 'dp_wall_or_FEM_remainder_Pa', 'dp_mom_Pa', 'dp_gravity_reduced_Pa', 'dp_closure_Pa'])
        for r in su:
            w.writerow([
                r[0], CASE_SHORT[r[0]], MODEL_ACADEMIC.get(r[1], r[1]),
                f'{r[2]:.6f}', '' if r[3] is None else f'{r[3]:+.4f}',
                f'{r[4]:.6f}', '' if r[5] is None else f'{r[5]:+.4f}',
                f'{r[6]:.4f}', '' if r[7] is None else f'{r[7]:+.4f}',
                f'{r[8]:.6f}', '' if r[9] is None else f'{r[9]:+.4f}',
                f'{r[10]:.6f}', f'{r[11]:.6f}', f'{r[12]:.6f}', f'{r[13]:.6e}',
            ])

    # Table 2: Grid independence & conservation
    t2_path = tables_dir / 'Table2_Grid_Independence.csv'
    with t2_path.open('w', newline='', encoding='utf-8') as f:
        w = csv.writer(f)
        w.writerow(['Case_ID', 'Regime', 'Mesh_Level', 'Elements', 'Solve_Time_s',
                    'm_in_kg_s', 'm_out_kg_s', 'Mass_Imbalance_pct', 'dH_W', 'Q_wall_W',
                    'Energy_Imbalance_pct', 'dp_Pa', 'Grid_Diff_Q_pct', 'Grid_Diff_dp_pct'])
        for r in me:
            mesh_en = 'Refined' if r[1] == '加密' else 'Standard'
            w.writerow([
                r[0], CASE_SHORT[r[0]], mesh_en, int(round(r[2])), f'{r[3]:.2f}',
                f'{r[4]:.6e}', f'{r[5]:.6e}', f'{r[6]:.4f}', f'{r[7]:.6f}', f'{r[8]:.6f}',
                f'{r[9]:.4f}', f'{r[10]:.5f}',
                '' if r[11] is None else f'{r[11]:.4f}',
                '' if r[12] is None else f'{r[12]:.4f}',
            ])

    # Table 3: Boundary conditions & geometry
    t3_path = tables_dir / 'Table3_Operating_Conditions.csv'
    with t3_path.open('w', newline='', encoding='utf-8') as f:
        w = csv.writer(f)
        w.writerow(['Case_ID', 'Fluid', 'p_MPa', 'T_in_K', 'D_or_W_mm', 'H_mm', 't_wall_mm',
                    'L_mm', 'k_wall_W_mK', 'h_ext_W_m2K', 'T_ext_K', 'm_dot_kg_s', 'Re_in'])
        for r in ip:
            w.writerow([
                r[0], r[1].split('.')[0], f'{r[2] / 1e6:.3f}', f'{r[3]:.2f}',
                f'{r[4] * 1000:.3f}', f'{r[5] * 1000:.3f}', f'{r[6] * 1000:.3f}',
                f'{r[7] * 1000:.1f}', f'{r[8]:.1f}', f'{r[9]:.1f}', f'{r[10]:.2f}',
                f'{r[11]:.6e}', f'{r[12]:.1f}',
            ])

    # LaTeX booktabs manuscript file
    tex_lines = [
        '% Auto-generated academic booktabs tables for LaTeX manuscripts (Elsevier / ASME / Springer)',
        '% Requires: \\usepackage{booktabs, siunitx}',
        '',
        '\\begin{table}[htbp]',
        '  \\centering',
        '  \\caption{Comparison of overall heat transfer rate, static pressure drop, outlet temperature, and total thermal resistance between 2D/3D conjugate FEM and 1D distributed-parameter models.}',
        '  \\label{tab:overall_validation}',
        '  \\small',
        '  \\begin{tabular}{llrrrrrrr}',
        '    \\toprule',
        '    Case & Method & $Q$ (W) & $\\delta_Q$ (\\%) & $\\Delta p$ (Pa) & $\\delta_{\\Delta p}$ (\\%) & $T_{\\mathrm{out}}$ (K) & $R_{\\mathrm{th}}$ (K\\,W$^{-1}$) & $\\delta_{R}$ (\\%) \\\\',
        '    \\midrule',
    ]
    prev_case = None
    for r in su:
        if prev_case is not None and r[0] != prev_case:
            tex_lines.append('    \\addlinespace[3pt]')
        prev_case = r[0]
        c_tag = r[0].replace('_', '\\_')
        m_tag = MODEL_ACADEMIC.get(r[1], r[1]).replace('–', '--')
        dq_s = '---' if r[3] is None else f'${r[3]:+.2f}$'
        dp_s = '---' if r[5] is None else f'${r[5]:+.2f}$'
        dr_s = '---' if r[9] is None else f'${r[9]:+.2f}$'
        tex_lines.append(
            f'    {c_tag} & {m_tag} & ${r[2]:.4f}$ & {dq_s} & ${r[4]:.3f}$ & {dp_s} & ${r[6]:.3f}$ & ${r[8]:.4f}$ & {dr_s} \\\\'
        )
    tex_lines.extend([
        '    \\bottomrule',
        '  \\end{tabular}',
        '\\end{table}',
        '',
        '\\begin{table}[htbp]',
        '  \\centering',
        '  \\caption{Grid-independence verification and global mass/energy conservation across standard and refined finite-element meshes.}',
        '  \\label{tab:grid_independence}',
        '  \\small',
        '  \\begin{tabular}{llrrrrrrr}',
        '    \\toprule',
        '    Case & Mesh & $N_{\\mathrm{elem}}$ & $\\varepsilon_{\\dot{m}}$ (\\%) & $Q_{\\mathrm{wall}}$ (W) & $\\varepsilon_{E}$ (\\%) & $\\Delta p$ (Pa) & $\\Delta_{\\mathrm{grid}} Q$ (\\%) & $\\Delta_{\\mathrm{grid}} \\Delta p$ (\\%) \\\\',
        '    \\midrule',
    ])
    for r in me:
        c_tag = r[0].replace('_', '\\_')
        m_en = 'Refined' if r[1] == '加密' else 'Standard'
        gq = '---' if r[11] is None else f'${r[11]:.4f}$'
        gp = '---' if r[12] is None else f'${r[12]:.4f}$'
        tex_lines.append(
            f'    {c_tag} & {m_en} & {int(round(r[2]))} & ${r[6]:.4f}$ & ${r[8]:.4f}$ & ${r[9]:.4f}$ & ${r[10]:.3f}$ & {gq} & {gp} \\\\'
        )
    tex_lines.extend([
        '    \\bottomrule',
        '  \\end{tabular}',
        '\\end{table}',
        '',
    ])
    (tables_dir / 'academic_tables.tex').write_text('\n'.join(tex_lines), encoding='utf-8')


# 1. Restyle Excel workbook to pure academic booktabs style and verify XML row integrity
restyle_workbook_booktabs(out / 'COMSOL_vs_ThermoLab_Validation.xlsx')
with zipfile.ZipFile(out / 'COMSOL_vs_ThermoLab_Validation.xlsx') as z:
    for i, tab in enumerate(tabs, 1):
        root = ET.fromstring(z.read(f'xl/worksheets/sheet{i}.xml'))
        assert len(root.findall('.//{*}row')) == len(tab['rows']) + 1 and not root.findall('.//{*}c[@t="e"]')

export_academic_csv_and_latex()

# Locate bundled Poppler pdftoppm for high-DPI rasterization
poppler = Path(sys.executable).parent.parent / 'native/poppler/Library/bin/pdftoppm.exe'

# 2. Render standalone publication-style supercritical CO2 property figure (replacing UI Plot widget output)
render_co2_properties(find(co, prop), out, poppler)

# 3. Build 21-page Academic Monograph PDF (pure black & white booktabs tables + journal figures)
c = Canvas(str(out / 'COMSOL_Validation_Report.pdf'), pagesize=(840, 595))
c.setTitle('流固共轭传热一维分布参数模型与二/三维有限元基准解交叉验证报告')


def tx(x, y, s, size=9.5, color=BLACK, bold=False, italic=False, align='left'):
    draw_pdf_mixed(c, x, y, s, size=size, color=color, bold=bold, italic=italic, align=align, page_h=595.0)


def hrule(x1, y, x2, lw=0.75, color=BLACK):
    c.saveState()
    c.setLineWidth(lw)
    c.setStrokeColor(HexColor(color))
    c.line(x1, 595.0 - y, x2, 595.0 - y)
    c.restoreState()


def page_header(section_title, title_main=None, subtitle=None):
    pg = c.getPageNumber()
    tx(44, 28, '流固共轭传热一维分布参数模型与二/三维有限元基准解交叉验证', size=8.5, color=DARK)
    tx(796, 28, f'{section_title}  ·  第 {pg} 页', size=8.5, color=DARK, align='right')
    hrule(44, 34, 796, lw=0.5, color=BLACK)
    if title_main:
        tx(44, 62, title_main, size=14.5, color=BLACK, bold=True)
    if subtitle:
        tx(44, 80, subtitle, size=9.0, color=DARK)


def booktabs_table(y_top, caption, headers, rows, widths, row_h=19.5, group_breaks=None):
    """Draw authentic academic three-line table (booktabs: top 1.2pt, mid 0.6pt, bottom 1.2pt, zero fills)."""
    total_w = sum(widths)
    x0 = 0.5 * (840.0 - total_w)
    tx(420, y_top, caption, size=9.8, color=BLACK, bold=True, align='center')
    y = y_top + 11.0
    hrule(x0, y, x0 + total_w, lw=1.25, color=BLACK)

    # Header row
    hy = y + row_h + 2.0
    cx = x0
    for j, (hdr, wd) in enumerate(zip(headers, widths)):
        sz = 8.6
        mw = measure_mixed(hdr, size=sz, bold=True)
        if mw > wd - 6:
            sz = max(7.0, sz * (wd - 6) / mw)
        tx(cx + 3 if j <= 1 else cx + wd - 3, y + 0.68 * (row_h + 2.0), hdr,
           size=sz, color=BLACK, bold=True, align='left' if j <= 1 else 'right')
        cx += wd
    hrule(x0, hy, x0 + total_w, lw=0.65, color=BLACK)
    y = hy + 1.5

    # Body rows
    group_set = set(group_breaks or [])
    for r_idx, row in enumerate(rows):
        if r_idx in group_set and r_idx > 0:
            hrule(x0, y, x0 + total_w, lw=0.30, color='#BBBBBB')
            y += 1.5
        cx = x0
        for j, (val, wd) in enumerate(zip(row, widths)):
            txt = str(val)
            sz = 8.5
            mw = measure_mixed(txt, size=sz, bold=False)
            if mw > wd - 6:
                sz = max(7.0, sz * (wd - 6) / mw)
            tx(cx + 3 if j <= 1 else cx + wd - 3, y + 0.68 * row_h, txt,
               size=sz, color=BLACK, bold=False, align='left' if j <= 1 else 'right')
            cx += wd
        y += row_h

    hrule(x0, y + 1.0, x0 + total_w, lw=1.25, color=BLACK)
    return y + 14.0


# --- PAGE 1: Table 1 Overall Benchmark (Cases 1-3) ---
page_header('1. 整体换热与压降对标', '1  流固共轭传热与静压降数值对标汇总',
            '物性基准：NIST REFPROP 10.0 同源状态方程 (ΔT = 0.2 K 等压采样)；有限元基准值均取自加密网格收敛解。')

t1_rows = []
t1_breaks = []
last_k = None
for r in su:
    if r[0] in (gas, down, zero):
        continue
    if last_k is not None and r[0] != last_k:
        t1_breaks.append(len(t1_rows))
    last_k = r[0]
    t1_rows.append([
        CASE_SHORT[r[0]],
        MODEL_CN.get(r[1], r[1]),
        format_fixed(r[2], 'f4'),
        format_fixed(r[3], 'f2', signed=True),
        format_fixed(r[4], 'f3'),
        format_fixed(r[5], 'f2', signed=True),
        format_fixed(r[6], 'f3'),
        format_fixed(r[7], 'f3', signed=True),
        format_fixed(r[8], 'f4'),
        format_fixed(r[9], 'f2', signed=True),
    ])

y_after = booktabs_table(
    102,
    '表 1  基础层流、湍流、超临界层流与三维矩形微通道工况的整体传热与水力计算结果对比',
    ['算例工况', '计算模型', 'Q (W)', 'δQ (%)', 'Δp (Pa)', 'δΔp (%)', 'Tout (K)', 'ΔTout (K)', 'Rth (K/W)', 'δRth (%)'],
    t1_rows,
    [116, 114, 62, 54, 62, 56, 62, 62, 68, 56],
    row_h=20.0,
    group_breaks=t1_breaks,
)
tx(64, y_after + 6,
   '表注：(1) 相对偏差定义为 δX = 100 × (X_1D / X_FEM − 1)，出口温差 ΔTout = Tout,1D − Tout,FEM，正热量表示流体向管外放热；',
   size=8.4, color=DARK)
tx(64, y_after + 21,
   f'(2) Case 2 超临界 CO₂ (9.0 MPa) 引入径向积分比热与密度–黏度分层修正后，换热量偏差由 {format_fixed(low[3], "f2", True)}% 降至 {format_fixed(find(co, su)[2][3], "f2", True)}%，静压降偏差由 {format_fixed(low[5], "f2", True)}% 收敛至 {format_fixed(find(co, su)[2][5], "f2", True)}%；',
   size=8.4, color=DARK)
tx(64, y_after + 36,
   f'(3) Case 3 三维 2:1 矩形铜微通道引入 Shah–London 等温周向壁解析长宽比关联式后，换热量与总热阻相对偏差分别收敛至 {format_fixed(s3[2][3], "f2", True)}% 与 {format_fixed(s3[2][9], "f2", True)}%。',
   size=8.4, color=DARK)
c.showPage()

# --- PAGE 2: Table 2 Grid Independence & Conservation ---
page_header('2. 守恒性与网格无关性', '2  有限元离散网格无关性与全局质量/能量守恒检验',
            '两套结构化边界层加密网格：加密网格单元数 N_fine > 2 N_std；轴对称采用 2πr dr 积分，三维采用 1/4 对称截面 64×48 点积分。')

t2_rows = []
t2_breaks = []
last_k = None
for r in me:
    if last_k is not None and r[0] != last_k:
        t2_breaks.append(len(t2_rows))
    last_k = r[0]
    t2_rows.append([
        CASE_SHORT[r[0]],
        '加密' if r[1] == '加密' else '标准',
        format_fixed(r[2], 'int'),
        format_fixed(r[3], 'f1'),
        format_fixed(r[6], 'f4'),
        format_fixed(r[7], 'f4'),
        format_fixed(r[8], 'f4'),
        format_fixed(r[9], 'f4'),
        format_fixed(r[10], 'f3'),
        format_fixed(r[11], 'f4'),
        format_fixed(r[12], 'f4'),
    ])

y_after = booktabs_table(
    98,
    '表 2  全部八组有限元算例的标准网格与加密网格守恒残差及网格收敛性指标',
    ['算例工况', '网格', '单元数', '耗时 (s)', 'εm (%)', 'ΔH (W)', 'Qwall (W)', 'εE (%)', 'Δp (Pa)', 'Δgrid Q (%)', 'Δgrid p (%)'],
    t2_rows,
    [118, 42, 50, 52, 60, 66, 66, 58, 66, 68, 68],
    row_h=17.2,
    group_breaks=t2_breaks,
)
tx(64, y_after + 5,
   f'表注：质量守恒偏差 εm = max(|ṁ_in/ṁ_set − 1|, |ṁ_out/ṁ_set − 1|, |ṁ_out/ṁ_in − 1|) < 0.20% (全套加密网格最大局部截面偏差为 {max(r[3] for r in mass_peaks[1::2]):.4f}%)；',
   size=8.3, color=DARK)
tx(64, y_after + 19,
   f'能量守恒偏差 εE = |(H_in − H_out)/Q_wall − 1| < 0.50% (实测最大 {max(v[9] for v in me):.4f}%)；网格间散热量与压降最大离散差异分别为 {max(v[11] or 0 for v in me):.4f}% 与 {max(v[12] or 0 for v in me):.4f}% (< 1.50%)。',
   size=8.3, color=DARK)
c.showPage()

# --- PAGES 3..10: Figures 1..8 Axial Multi-Panel Validation Plots ---
for ii, row in enumerate(ip):
    key = row[0]
    prof_k = [v for v in pr if v[0] == key]
    sum_k = [v for v in su if v[0] == key]
    render_axial_case(c, key, CASE_SHORT[key], row, prof_k, sum_k, ii + 1, out)

# --- PAGE 11: Table 3 & Table 4 Downstream Zone & Identical-Inlet Local Check ---
page_header('3. 充分发展段局部校核', '3  中后段 (0.50 ≤ z/L ≤ 0.85) 传热/压降及同段初状态隔离校核',
            '分离热入口累积温差与局部充分发展关联式误差：表 3 为全管推进截取段，表 4 为以 z/L = 0.50 处 FEM 状态重初始化的独立校核。')

t3_rows = []
t3_breaks = []
last_k = None
for r in zone:
    if r[0] in (gas, down, zero):
        continue
    if last_k is not None and r[0] != last_k:
        t3_breaks.append(len(t3_rows))
    last_k = r[0]
    t3_rows.append([
        CASE_SHORT[r[0]],
        MODEL_CN.get(r[1], r[1]),
        f'{r[2]:.3f}–{r[3]:.3f}',
        format_fixed(r[4], 'f4'),
        format_fixed(r[5], 'f2', True),
        format_fixed(r[6], 'f3'),
        format_fixed(r[7], 'f2', True),
        format_fixed(r[8], 'f3'),
        format_fixed(r[9], 'f2', True),
    ])

y_mid = booktabs_table(
    98,
    '表 3  全程推进条件下中后段 (0.50 ≤ z/L ≤ 0.85) 分段换热量、静压降与算术平均 Nusselt 数对比',
    ['算例工况', '计算模型', '轴向区间 (m)', 'ΔQseg (W)', 'δQ (%)', 'Δpseg (Pa)', 'δΔp (%)', 'Nu_avg', 'δNu (%)'],
    t3_rows,
    [118, 114, 78, 72, 62, 72, 62, 68, 62],
    row_h=17.5,
    group_breaks=t3_breaks,
)

t4_rows = [
    [
        CASE_SHORT[r[0]],
        format_fixed(r[1], 'f3'),
        format_fixed(r[2], 'f3'),
        format_fixed(r[4], 'f4'),
        format_fixed(r[5], 'f4'),
        format_fixed(r[6], 'f3', True),
        format_fixed(r[7], 'f4'),
        format_fixed(r[8], 'f4'),
        format_fixed(r[9], 'f3', True),
        format_fixed(r[10], 'f2', True),
    ]
    for r in dev
]
y_bot = booktabs_table(
    y_mid + 10,
    '表 4  采用 z/L = 0.50 处有限元截面状态重初始化的圆管层流充分发展段局部关联式独立核验',
    ['算例工况', 'Tin,seg (K)', 'hin,seg (kJ/kg)', 'QFEM (W)', 'Q1D (W)', 'δQ,loc (%)', 'ΔpFEM (Pa)', 'Δp1D (Pa)', 'δp,loc (%)', 'δQ,cum (%)'],
    t4_rows,
    [116, 66, 82, 66, 66, 66, 68, 68, 66, 68],
    row_h=19.0,
)
tx(54, y_bot + 4,
   f'表注：消除入口段 (Nu > 3.66) 累积温差后，一维层流极限 Nu = 3.66 在中后段的局部换热偏差仅为 {format_fixed(dev[0][6], "f3", True)}% 与 {format_fixed(dev[1][6], "f3", True)}%，证实全程后段偏差源于入口热边界层发展。',
   size=8.3, color=DARK)
c.showPage()

# --- PAGE 12: Table 5 Supercritical Turbulent Gas Cooler & Buoyancy Mixed Convection ---
page_header('4. 超临界湍流与浮升力混合对流', '4  超临界 CO₂ 湍流气冷与竖直管非 Boussinesq 浮升力效应校核',
            'p = 9.0 MPa (拟临界温度 Tpc = 313.15 K，峰值比热 cp,max = 12.833 kJ/(kg·K))；竖直向下流显式施加体积力 Fz = g[ρ(T) − ρ(Tin)]。')

t5_rows = []
t5_breaks = []
last_k = None
for r in su:
    if r[0] not in (gas, down, zero):
        continue
    if last_k is not None and r[0] != last_k:
        t5_breaks.append(len(t5_rows))
    last_k = r[0]
    t5_rows.append([
        CASE_SHORT[r[0]],
        MODEL_CN.get(r[1], r[1]),
        format_fixed(r[2], 'f4'),
        format_fixed(r[3], 'f2', True),
        format_fixed(r[4], 'f3'),
        format_fixed(r[5], 'f2', True),
        format_fixed(r[6], 'f3'),
        format_fixed(r[7], 'f3', True),
        format_fixed(r[8], 'f4'),
        format_fixed(r[9], 'f2', True),
    ])

y_sc = booktabs_table(
    102,
    '表 5  超临界 CO₂ 湍流气冷器 (Case 4) 与竖直向下混合对流浮升力算例对 (Case 5a/5b) 对标结果',
    ['算例工况', '计算模型', 'Q (W)', 'δQ (%)', 'Δp (Pa)', 'δΔp (%)', 'Tout (K)', 'ΔTout (K)', 'Rth (K/W)', 'δRth (%)'],
    t5_rows,
    [118, 114, 62, 54, 62, 56, 62, 62, 66, 56],
    row_h=20.5,
    group_breaks=t5_breaks,
)


def table_value(key, temp, col):
    rows = find(key, prop)
    for ra, rb in zip(rows, rows[1:]):
        if ra[1] <= temp <= rb[1]:
            return ra[col] + (rb[col] - ra[col]) * (temp - ra[1]) / (rb[1] - ra[1])
    raise ValueError('Outside REFPROP table')


def required_heat(temp):
    c_row = find(gas, ip)[0]
    return c_row[11] * (table_value(gas, c_row[3], 6) - table_value(gas, temp, 6))


def ri_max():
    d_tube = find(down, ip)[0][4]

    def ri(row):
        rho = table_value(down, float(row['Th_K']), 2)
        wall = table_value(down, float(row['Twi_K']), 2)
        flux = 4.0 * float(row['m_kg_s']) / (math.pi * d_tube * d_tube)
        return 9.80665 * abs(wall - rho) * rho * d_tube / (flux ** 2), float(row['z_m'])

    with (out / 'case7_comsol.csv').open(encoding='ascii') as f:
        return max(ri(row) for row in csv.DictReader(f) if row['fine'] == '1')


rmax, zmax = ri_max()
gd, gn = find(down, su), find(zero, su)
gt = find(gas, su)
delta = lambda idx_m, idx_c: gd[idx_m][idx_c] - gn[idx_m][idx_c]

tx(64, y_sc + 8,
   f'讨论与物理解析：(1) 超临界湍流气冷 (Re_in = 18000, Di = 2.0 mm, L = 0.40 m)：引入 Jackson 型径向密度–积分比热分层关联式后，',
   size=8.6, color=BLACK)
tx(64, y_sc + 23,
   f'换热量偏差由逐段变物性基线关联式的 {format_fixed(gt[1][3], "f2", True)}% 收敛至 {format_fixed(gt[2][3], "f2", True)}%，静压降偏差由 {format_fixed(gt[1][5], "f2", True)}% 收敛至 {format_fixed(gt[2][5], "f2", True)}% (出口焓温 {gt[0][6]:.3f} K，已跨越 Tpc = 313.15 K)。',
   size=8.6, color=BLACK)
tx(64, y_sc + 40,
   f'(2) 非 Boussinesq 重力浮升力效应 (Di = 1.2 mm, Re_in = 2100, 局部峰值理查森数 Ri_max = Gr_ρ/Re² = {rmax:.4f} @ z = {zmax * 1000:.1f} mm)：',
   size=8.6, color=BLACK)
tx(64, y_sc + 55,
   f'顺浮升力使近壁冷重流体向下加速，有限元解相对零重力基准的散热量增量 ΔQ_FEM = {format_fixed(delta(0, 2), "f4", True)} W，折算静压降变化 Δ(Δp)_FEM = {format_fixed(delta(0, 4), "f3", True)} Pa；',
   size=8.6, color=BLACK)
tx(64, y_sc + 70,
   f'一维混合对流模型预测同向偏移 ΔQ_1D = {format_fixed(delta(2, 2), "f4", True)} W、Δ(Δp)_1D = {format_fixed(delta(2, 4), "f3", True)} Pa (注：含重力向下流扣除入口密度静液柱后负值代表轴向静压回升)。',
   size=8.6, color=DARK)
c.showPage()

# --- PAGES 13..20: Figures 9..16 2D/3D Contour & Iso-Contour Field Maps ---
for idx_f, row in enumerate(ip):
    plane(c, row[0], CASE_SHORT[row[0]], fig_idx=9 + idx_f)

# --- PAGE 21: Figure 17 Radial Velocity/Temperature/Density Mixed-Convection Matrix ---
profiles(c, down, zero, fig_idx=17)
c.save()

assert len(PdfReader(out / 'COMSOL_Validation_Report.pdf').pages) == 5 + 2 * len(ip)

# Rasterize 21 PDF pages to high-resolution PNG plates and sync field PNGs
subprocess.run([str(poppler), '-scale-to', '1400', '-png', str(out / 'COMSOL_Validation_Report.pdf'), str(out / 'validation')], check=True)
for j, key in enumerate([r[0] for r in ip] + ['Case7_profiles'], 13):
    shutil.copyfile(out / f'validation-{j:02d}.png', out / 'fields' / (key + '.png'))


# Verify length-sensitivity table via ComsolVerifier /sizing
with Path('logs/sizing.log').open('w', encoding='ascii') as log:
    subprocess.run(['bin/ComsolVerifier.exe', '/sizing'], stdout=log, check=True)
with (out / 'extended/v9_length.csv').open(encoding='ascii') as file:
    sizing = [list(map(float, r)) for r in list(csv.reader(file))[1:]]
assert len(sizing) == 18 and all(math.isfinite(x) for r in sizing for x in r)
sizing_table = [
    [f'{length:.2f}'] + [f'{next(r[2] for r in sizing if r[:2] == [n, length]):.3f}' for n in [64, 128, 256]] + [f'{q:.2f}', f'{p:.1f}']
    for n, length, temp, q, p, e in sizing if n == 256
]
assert abs(sizing[0][2] - gt[2][6]) < 1e-7


def mdrows(headers, rows):
    def fmt_cell(v):
        if v is None:
            return '—'
        if isinstance(v, float):
            return fmt_num(v, 5)
        return str(v)

    def line_str(vals):
        return '| ' + ' | '.join(fmt_cell(v) for v in vals) + ' |'

    aligns = ['---' if idx <= 1 else '---:' for idx in range(len(headers))]
    return '\n'.join([line_str(headers), '| ' + ' | '.join(aligns) + ' |'] + [line_str(r) for r in rows])


a_tube, b_plug = find(tube, su)[0], find(plug, su)[0]
pc = min(C, key=lambda r: abs(r[3] - peak[1]))
kpc = min(99, max(1, C.index(pc)))
slope = lambda k: (C[k + 1][3] - C[k - 1][3]) / (C[k + 1][1] - C[k - 1][1])
denratio = find(co, prop)[80][2] / find(co, prop)[195][2]
cap = json.loads((out / 'license_capabilities.json').read_text(encoding='utf-8-sig'))
original = json.loads(Path('case3_original.json').read_text(encoding='utf-8'))

md_cond = [
    [CASE_SHORT[r[0]], r[1].split('.')[0], f'{r[2] / 1e6:.2f}', f'{r[3]:.2f}',
     f'{r[4] * 1000:.2f}', '—' if r[5] == 0 else f'{r[5] * 1000:.2f}',
     f'{r[6] * 1000:.2f}', f'{r[7] * 1000:.0f}', f'{r[8]:.1f}', f'{r[9]:.0f}',
     f'{r[10]:.2f}', f'{r[11]:.4e}', f'{r[12]:.0f}']
    for r in ip
]

md_mesh = [
    [CASE_SHORT[r[0]], '加密' if r[1] == '加密' else '标准', int(round(r[2])), f'{r[3]:.1f}',
     f'{r[6]:.4f}', f'{r[7]:.4f}', f'{r[8]:.4f}', f'{r[9]:.4f}', f'{r[10]:.3f}',
     '—' if r[11] is None else f'{r[11]:.4f}', '—' if r[12] is None else f'{r[12]:.4f}']
    for r in me
]

md_overall = [
    [CASE_SHORT[r[0]], MODEL_ACADEMIC.get(r[1], r[1]),
     f'{r[2]:.4f}', '—' if r[3] is None else format_fixed(r[3], 'f2', True),
     f'{r[4]:.3f}', '—' if r[5] is None else format_fixed(r[5], 'f2', True),
     f'{r[6]:.3f}', '—' if r[7] is None else format_fixed(r[7], 'f3', True),
     f'{r[8]:.4f}', '—' if r[9] is None else format_fixed(r[9], 'f2', True)]
    for r in su
]

gallery_items = []
for idx_g, row in enumerate(ip):
    k = row[0]
    gallery_items.append(
        f'#### 图 {9 + idx_g}　{CASE_SHORT[k]} (`{k}`)\n\n'
        f'[原始场网格 CSV](results/fields/{k}.csv) · [矢量图 SVG](results/fields/{k}.svg) · [高分辨率 PNG](results/fields/{k}.png)\n\n'
        f'![{CASE_SHORT[k]}](results/fields/{k}.svg)'
    )
gallery = '\n\n'.join(gallery_items)

doc = f"""# 流固共轭传热一维分布参数模型与二/三维有限元基准解交叉验证研究

## 摘要与总体结论

本研究针对管内单相层流、$k\\text{{-}}\\varepsilon$ 湍流、三维矩形微通道共轭导热以及跨越拟临界峰的超临界 $\\text{{CO}}_2$ 强变物性与非 Boussinesq 重力浮升力混合对流共 **8 组边值问题**，建立了基于二维轴对称与三维六面体结构化边界层网格的流固共轭有限元（2D/3D Conjugate FEM）基准解集，并对一维分布参数逐段变物性基线模型（`1D Baseline`）、截面长宽比解析修正模型（`1D Shah–London`）及径向积分比热–密度分层与混合对流模型（`1D Stratified–Buoyancy`）进行了系统的定量交叉核验。

- **有限元基准解守恒性与网格收敛性**：全部 8 组算例均在标准网格与 $>2$ 倍单元数的近壁几何加密网格上独立求解。两套网格进出口最大质量流量残差 $\\varepsilon_{{\\dot{{m}}}} \\le {max(v[6] for v in me):.4f}\\%$（加密网格全部 101 个轴向截面的最大局部流量偏差为 ${max(r[3] for r in mass_peaks[1::2]):.4f}\\%$），全局焓流–外壁热流能量残差 $\\varepsilon_E \\le {max(v[9] for v in me):.4f}\\%$；标准与加密网格间总换热量 $Q$ 与静压降 $\\Delta p$ 的最大相对差异分别为 ${max(v[11] or 0 for v in me):.4f}\\%$ 与 ${max(v[12] or 0 for v in me):.4f}\\%$。
- **截面几何与超临界分层关联式精度**：三维 $2:1$ 矩形微通道采用 `Shah–London` 等温壁长宽比修正后，总换热量与总热阻相对三维共轭有限元解的偏差分别收敛至 `${format_fixed(s3[2][3], "f2", True)}%` 与 `${format_fixed(s3[2][9], "f2", True)}%`。$9.0\\text{{ MPa}}$ 超临界 $\\text{{CO}}_2$ 层流与湍流气冷工况引入跨边界层积分比热比 $\\overline{{c_p}}/c_{{p,b}}$ 及壁面/主体密度–黏度分层修正后，层流工况的换热量与压降偏差由逐段变物性基线模型的 `${format_fixed(low[3], "f2", True)}%` / `${format_fixed(low[5], "f2", True)}%` 收敛至 `${format_fixed(find(co, su)[2][3], "f2", True)}%` / `${format_fixed(find(co, su)[2][5], "f2", True)}%`，湍流气冷工况收敛至 `${format_fixed(gt[2][3], "f2", True)}%` / `${format_fixed(gt[2][5], "f2", True)}%`。

**学术图表与标准数据集索引**：
- [学术三线表 PDF 完整报告 (`COMSOL_Validation_Report.pdf`)](results/COMSOL_Validation_Report.pdf)
- [三线表格式 Excel 数据工作簿 (`COMSOL_vs_ThermoLab_Validation.xlsx`)](results/COMSOL_vs_ThermoLab_Validation.xlsx)
- [LaTeX `booktabs` 论文三线表源码 (`academic_tables.tex`)](results/tables/academic_tables.tex) · [表 1 CSV](results/tables/Table1_Overall_Validation.csv) · [表 2 CSV](results/tables/Table2_Grid_Independence.csv) · [表 3 CSV](results/tables/Table3_Operating_Conditions.csv)
- [超临界 $\\text{{CO}}_2$ 拟临界区热物性曲线 (`CO2_REFPROP.svg`)](results/CO2_REFPROP.svg) · [有限元归档模型目录 (`mph/`)](mph/) · [SHA-256 审计清单 (`evidence.json`)](results/evidence.json)

---

## 1　控制方程、物性耦合与边界条件

有限元基准模型在流体域求解稳态弱可压缩（`WeaklyCompressible`）质量、动量与能量守恒方程，在固体金属管壁域求解傅里叶导热方程，流固界面满足温度连续与法向热流密度连续（共节点结构化网格）。湍流工况（Case 1c、Case 4）采用标准 $k\\text{{-}}\\varepsilon$ 湍流模型及壁面函数；竖直混合对流工况（Case 5a）在轴向动量方程中显式引入非 Boussinesq 密度差体积力项 $F_z = g[\\rho(T) - \\rho(T_{{\\mathrm{{in}}}})]$（$g = 9.80665\\text{{ m/s}}^2$）。

流体热物性（$\\rho, c_p, \\mu, k, h$）均由 NIST REFPROP 10.0 在基准绝压下以 $\\Delta T = 0.2\\text{{ K}}$ 步长（$289.15\\text{{–}}333.15\\text{{ K}}$，共 221 节点）生成同源精确物性表；亚临界过热 R134a 采用分段线性插值，跨拟临界区 $\\text{{CO}}_2$ 采用分段三次插值以保证比热尖峰处的一阶导数连续性。图 S1 给出了 $9.0\\text{{ MPa}}$ 下 $\\text{{CO}}_2$ 的定压比热容与密度随温度的剧烈非线性变化（$T_{{pc}} = {peak[1]:.2f}\\text{{ K}}, c_{{p,\\max}} = {peak[3] / 1000:.3f}\\text{{ kJ/(kg\\cdot K)}}$）。

![9.0 MPa 超临界 CO2 热物性曲线](results/CO2_REFPROP.svg)

**表 1　八组验证算例的几何尺寸与热力水力边界条件**

{mdrows(['算例工况', '工质', 'p (MPa)', 'Tin (K)', 'Di 或 W (mm)', 'H (mm)', 'tw (mm)', 'L (mm)', 'kw (W/(m·K))', 'hext (W/(m²·K))', 'Text (K)', 'ṁ (kg/s)', 'Rein'], md_cond)}

---

## 2　网格无关性与守恒残差检验

轴对称算例沿径向在流体边界层采用几何级数加密，三维矩形微通道在 $1/4$ 对称横截面上采用双向近壁加密映射四边形并沿流向六面体扫掠（显式采用原生几何内核 `geomRep("comsol")`，确保模型文件不依赖任何外部 CAD 扩展模块）。截面物理量按以下积分严格提取：
- 质量流量 $\\dot{{m}}(z) = \\int_A \\rho w \\, \\mathrm{{d}}A$，焓流率 $H(z) = \\int_A \\rho w h(T) \\, \\mathrm{{d}}A$，外壁总换热量 $Q_{{\\mathrm{{wall}}}} = \\int_{{A_o}} h_{{\\mathrm{{ext}}}}(T_{{w,o}} - T_{{\\mathrm{{ext}}}}) \\, \\mathrm{{d}}A_o$。
- 硬性数值收敛判据：进出口质量守恒偏差 $\\varepsilon_{{\\dot{{m}}}} < 0.20\\%$（且加密网格全部 101 个截面均满足 $< 0.20\\%$），能量守恒偏差 $\\varepsilon_E = |(H_{{\\mathrm{{in}}}} - H_{{\\mathrm{{out}}}})/Q_{{\\mathrm{{wall}}}} - 1| < 0.50\\%$，两套网格间的 $Q$ 与 $\\Delta p$ 相对变化均 $< 1.50\\%$。

**表 2　标准网格与加密网格的离散规模、守恒残差及网格无关性指标**

{mdrows(['算例工况', '网格级别', '单元数', '求解时间 (s)', 'εm (%)', 'ΔH (W)', 'Qwall (W)', 'εE (%)', 'Δp (Pa)', 'Δgrid Q (%)', 'Δgrid p (%)'], md_mesh)}

**表 3　近壁首层网格厚度与轴向首层离散尺寸 (单位：μm)**

{mdrows(['算例标识', '网格级别', '径向/宽向首层 (μm)', '高向首层 (μm)', '轴向首层 (μm)'], [[CASE_SHORT[r[0]], r[1], f'{r[2]:.2f}', '—' if r[3] is None else f'{r[3]:.2f}', f'{r[4]:.2f}'] for r in layers])}

---

## 3　一维分布参数模型与有限元基准解定量对比

一维分布参数求解器将管长划分为 $N = 64$ 个控制容积，在每个微元内联立管内对流热阻、管壁导热热阻与外侧对流热阻，按局部解析指数积分推进比焓并迭代动量压降（壁剪切项 + 重力项 + 动量项 $G^2 \\Delta(1/\\rho)$）。层流圆管分层模型采用速度剖面动量修正系数。竖管物性按绝压推进，表中压差扣除入口密度静液柱。有限元余项为折算压降扣除动量及面积平均重力积分后的差值，含端部应力，不能直接解释为壁面摩擦。相对偏差统一以加密网格有限元解为基准：$\\delta_X = 100 \\times (X_{{\\mathrm{{1D}}}} / X_{{\\mathrm{{FEM}}}} - 1)$。

**表 4　整体换热量、静压降、出口温度与总对数平均温差热阻对比汇总**

{mdrows(['算例工况', '计算方法', 'Q (W)', 'δQ (%)', 'Δp (Pa)', 'δΔp (%)', 'Tout (K)', 'ΔTout (K)', 'Rth (K/W)', 'δRth (%)'], md_overall)}

### 3.1　热入口发展效应与充分发展段隔离核验

圆管层流工况（Case 1a 抛物线速度入口 vs. Case 1b 均匀速度入口）对比表明：均匀入口因速度边界层与热边界层同步发展，$z/L = 0.05$ 处的局部 $Nu$ 达 ${U[5][9]:.3f}$（抛物线入口为 ${L[5][9]:.3f}$），至 $z/L = 0.95$ 处二者均渐近收敛至恒壁温理论极限 ${L[95][9]:.3f} \\approx 3.66$。将 $z/L = 0.50$ 处的有限元截面比焓与静压作为一维模型入口重新计算 $0.50 \\le z/L \\le 0.85$ 区间，局部换热量偏差仅为 `${format_fixed(dev[0][6], "f3", True)}%`（抛物线入口）与 `${format_fixed(dev[1][6], "f3", True)}%`（均匀入口），严格验证了充分发展段极限的准确性。

### 3.2　矩形截面长宽比效应 (Shah–London 解析修正)

对于长宽比 $\\alpha = H/W = 0.5$ 的三维矩形微通道（Case 3），解析层流 Darcy 泊肃叶数为 $Po = 62.2293$，等温周向壁渐近努塞尔数为 $Nu_T = 3.3887$（有限元中后段折算泊肃叶数实测为 ${shape[0][-1]:.4f}$）。引入 `Shah–London` 截面修正后，全通道换热量相对偏差由 `${format_fixed(s3[1][3], "f2", True)}%` 降至 `${format_fixed(s3[2][3], "f2", True)}%`，总热阻相对偏差由 `${format_fixed(s3[1][9], "f2", True)}%` 降至 `${format_fixed(s3[2][9], "f2", True)}%`。

### 3.3　超临界径向物性分层与非 Boussinesq 浮升力效应

1. **超临界层流与湍流气冷（Case 2 & Case 4）**：$9.0\\text{{ MPa}}$ 下流体从 $328.15\\text{{ K}}$ 冷却跨越 $T_{{pc}} = {peak[1]:.2f}\\text{{ K}}$ 时，进出口密度比达 ${denratio:.3f}$，近壁冷层的高密度、高黏度与跨边界层高积分比热 $\\overline{{c_p}} = (h_w - h_b)/(T_w - T_b)$ 显著增强了壁面换热与剪切应力。采用径向分层关联式后，层流与湍流算例的换热及压降误差均大幅收敛。表 5 给出了湍流气冷器（Case 4）在不同管长与一维离散网格数（64/128/256 段）下的出口温度设计敏感性。
2. **竖直管顺浮升力混合对流（Case 5a vs. Case 5b）**：在 $D_i = 1.2\\text{{ mm}}, Re_{{\\mathrm{{in}}}} = 2100$ 竖直向下冷却管中，局部非 Boussinesq 理查森数 $Ri = Gr_\\rho / Re^2$ 峰值达 ${rmax:.4f}$（位于 $z = {zmax * 1000:.1f}\\text{{ mm}}$）。近壁重流体受向下浮升力加速使径向速度剖面发生特征性近壁前移畸变（见图 17），有限元与一维混合对流模型给出了完全一致的换热增强与折算压降偏移方向。

**表 5　超临界 $\\text{{CO}}_2$ 湍流气冷器管长与一维空间离散段数敏感性分析**

{mdrows(['管长 L (m)', 'Tout (64 段, K)', 'Tout (128 段, K)', 'Tout (256 段, K)', 'Q (256 段, W)', 'Δp (256 段, Pa)'], sizing_table)}

---

## 4　二维/三维物理场等值线云图与径向剖面图集

以下场分布图均采用感知均匀的学术顺序色标（避免彩虹色标造成的伪梯度视觉失真），叠加真实等值线并以 $45^\\circ$ 工程剖面线标识固体导热管壁域。各算例对应的四子图沿程对比矢量图详见 `results/Case*.svg`。

{gallery}

#### 图 17　超临界 $\\text{{CO}}_2$ 竖直向下冷却顺浮升力对径向速度、温度与密度剖面的影响 (`Case7_profiles`)

[含重力径向采样 CSV](results/fields/Case7_BuoyancySupercriticalCO2_radial.csv) · [无重力径向采样 CSV](results/fields/Case7_ZeroGravity_radial.csv) · [矢量图 SVG](results/fields/Case7_profiles.svg) · [高分辨率 PNG](results/fields/Case7_profiles.png)

![超临界浮升力径向剖面对比](results/fields/Case7_profiles.svg)

---

## 5　复现与独立审计命令

- **基于既有有限元归档解快速重新生成全部学术图表、三线表报告及 SHA-256 证据校验**（无需重跑有限元求解器）：
  ```bat
  run_verification.bat --audit-existing
  ```
- **从零执行完整 REFPROP 物性导出、COMSOL 6.3 批处理编译求解与全量审计**：
  ```bat
  run_verification.bat
  ```
"""
Path('README.md').write_text(doc, encoding='utf-8')

from audit import audit
audit(tabs, publish=True)
