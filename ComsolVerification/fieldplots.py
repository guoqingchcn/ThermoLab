"""Academic publication-grade vector plotting and contour field renderer.

Follows Elsevier (Int. J. Heat Mass Transfer / Appl. Thermal Eng.) & ASME standards:
- Typography: Times New Roman (Latin, numerals, symbols, italic variables) + SimSun (CJK serif)
- Axes: Closed 4-sided 0.75 pt black frame, inward major & minor ticks on all 4 sides
- Line styles: Black solid + open circles (FEM), brick-red dashed + open squares (1D baseline),
  deep-blue dash-dot/solid + open triangles (1D corrected) — grayscale & colorblind safe
- Contour maps: Perceptually uniform scientific colormaps (YlOrRd thermal, YlGnBu velocity,
  GnBu density — zero COMSOL rainbow), marching-squares iso-contours, hatched solid walls.
"""
import csv
import math
import subprocess
from pathlib import Path
from xml.sax.saxutils import escape
import numpy as np
from reportlab.lib.colors import HexColor
from reportlab.pdfbase import pdfmetrics
from reportlab.pdfbase.ttfonts import TTFont
from reportlab.pdfgen.canvas import Canvas

FOLDER = Path('results/fields')
BLACK = '#000000'
DARK = '#222222'
GRAY = '#555555'
GRID_GRAY = '#DFDFDF'
RED_ACADEMIC = '#A50F15'
BLUE_ACADEMIC = '#08519C'
WALL_BG = '#EFEFEF'
WALL_HATCH = '#A8A8A8'

SVG_FONT_FAMILY = "'Times New Roman', 'SimSun', 'STSong', serif"


def register_academic_fonts():
    """Register Times New Roman and SimSun/SimHei fonts once for ReportLab."""
    registered = set(pdfmetrics.getRegisteredFontNames())
    specs = [
        ('Times', r'C:\Windows\Fonts\times.ttf', None),
        ('TimesBd', r'C:\Windows\Fonts\timesbd.ttf', None),
        ('TimesIt', r'C:\Windows\Fonts\timesi.ttf', None),
        ('TimesBI', r'C:\Windows\Fonts\timesbi.ttf', None),
        ('SimSun', r'C:\Windows\Fonts\simsun.ttc', 0),
        ('SimHei', r'C:\Windows\Fonts\simhei.ttf', None),
    ]
    for name, path, sub in specs:
        if name not in registered and Path(path).exists():
            font = TTFont(name, path, subfontIndex=sub) if sub is not None else TTFont(name, path)
            pdfmetrics.registerFont(font)


def _is_cjk(ch):
    code = ord(ch)
    return (0x2E80 <= code <= 0x9FFF) or (0xF900 <= code <= 0xFAFF) or (0x3000 <= code <= 0x303F) or (0xFF00 <= code <= 0xFFEF)


def split_script_runs(text):
    """Split text into (is_cjk, substring) runs so ASCII uses Times and CJK uses SimSun."""
    s = str(text)
    if not s:
        return []
    runs = []
    cur_cjk = _is_cjk(s[0])
    buf = [s[0]]
    for ch in s[1:]:
        flag = _is_cjk(ch)
        if flag == cur_cjk:
            buf.append(ch)
        else:
            runs.append((cur_cjk, ''.join(buf)))
            cur_cjk = flag
            buf = [ch]
    runs.append((cur_cjk, ''.join(buf)))
    return runs


def _font_for(is_cjk, bold=False, italic=False):
    if is_cjk:
        return 'SimHei' if bold else 'SimSun'
    if bold and italic:
        return 'TimesBI'
    if bold:
        return 'TimesBd'
    if italic:
        return 'TimesIt'
    return 'Times'


def measure_mixed(text, size=10.0, bold=False, italic=False):
    register_academic_fonts()
    total = 0.0
    for is_cjk, seg in split_script_runs(text):
        total += pdfmetrics.stringWidth(seg, _font_for(is_cjk, bold, italic), size)
    return total


def draw_pdf_mixed(c, x, y_top, text, size=10.0, color=BLACK, bold=False, italic=False, align='left', page_h=595.0):
    """Draw mixed Times New Roman + SimSun text on ReportLab Canvas using top-down y coordinate."""
    register_academic_fonts()
    runs = split_script_runs(text)
    if not runs:
        return
    w = sum(pdfmetrics.stringWidth(seg, _font_for(cjk, bold, italic), size) for cjk, seg in runs)
    if align in ('right', 'end'):
        cx = x - w
    elif align in ('center', 'middle'):
        cx = x - 0.5 * w
    else:
        cx = x
    c.setFillColor(HexColor(color))
    py = page_h - y_top
    for cjk, seg in runs:
        fn = _font_for(cjk, bold, italic)
        c.setFont(fn, size)
        c.drawString(cx, py, seg)
        cx += pdfmetrics.stringWidth(seg, fn, size)


def draw_pdf_rotated(c, x, y_top, text, size=10.0, color=BLACK, bold=False, italic=False, angle=90.0, page_h=595.0):
    """Draw rotated mixed-script axis title centered at (x, y_top)."""
    register_academic_fonts()
    runs = split_script_runs(text)
    if not runs:
        return
    w = sum(pdfmetrics.stringWidth(seg, _font_for(cjk, bold, italic), size) for cjk, seg in runs)
    c.saveState()
    c.translate(x, page_h - y_top)
    c.rotate(angle)
    c.setFillColor(HexColor(color))
    cx = -0.5 * w
    for cjk, seg in runs:
        fn = _font_for(cjk, bold, italic)
        c.setFont(fn, size)
        c.drawString(cx, 0, seg)
        cx += pdfmetrics.stringWidth(seg, fn, size)
    c.restoreState()


def fmt_num(val, sig=4):
    """Format tick/table number with true Unicode minus sign (−) and clean trailing zeros."""
    if val is None or (isinstance(val, float) and not math.isfinite(val)):
        return '—'
    if abs(val) < 1e-13:
        return '0'
    av = abs(val)
    if av >= 1e5 or av < 1e-3:
        s = f'{val:.{max(1, sig - 1)}e}'
    else:
        s = f'{val:.{sig}g}'
    return s.replace('-', '−')


def nice_ticks(vmin, vmax, target=5):
    """Compute publication-grade round major ticks and minor ticks covering [vmin, vmax]."""
    if not math.isfinite(vmin) or not math.isfinite(vmax):
        return 0.0, 1.0, [0.0, 0.5, 1.0], [0.25, 0.75]
    if abs(vmax - vmin) < 1e-12:
        span = max(1e-3, abs(vmin) * 0.05 or 1.0)
        vmin -= 0.5 * span
        vmax += 0.5 * span
    raw_span = vmax - vmin
    pad = 0.04 * raw_span
    lo_in = vmin - pad
    hi_in = vmax + pad
    rough = (hi_in - lo_in) / max(2, target - 1)
    mag = 10.0 ** math.floor(math.log10(rough))
    residual = rough / mag
    if residual <= 1.25:
        step, sub = 1.0 * mag, 5
    elif residual <= 2.2:
        step, sub = 2.0 * mag, 4
    elif residual <= 3.2:
        step, sub = 2.5 * mag, 5
    elif residual <= 6.0:
        step, sub = 5.0 * mag, 5
    else:
        step, sub = 10.0 * mag, 5
    lo = math.floor(lo_in / step + 1e-9) * step
    hi = math.ceil(hi_in / step - 1e-9) * step
    if vmin >= 0.0 and lo < 0.0 and vmin <= 0.25 * step:
        lo = 0.0
    n_steps = max(1, int(round((hi - lo) / step)))
    majors = [lo + i * step for i in range(n_steps + 1)]
    minor_step = step / sub
    minors = []
    for i in range(n_steps * sub + 1):
        mv = lo + i * minor_step
        if all(abs(mv - M) > 1e-7 * step for M in majors) and lo - 1e-9 <= mv <= hi + 1e-9:
            minors.append(mv)
    return lo, hi, majors, minors


def _build_cmap(hex_stops, n=128):
    arr = np.array([list(bytes.fromhex(h)) for h in hex_stops], dtype=float)
    xs = np.linspace(0.0, len(hex_stops) - 1, n)
    idx = np.arange(len(hex_stops), dtype=float)
    cols = []
    for x in xs:
        rgb = [int(round(np.interp(x, idx, arr[:, c]))) for c in range(3)]
        cols.append('#{:02x}{:02x}{:02x}'.format(*rgb))
    return cols


# Perceptually uniform scientific sequential colormaps (ColorBrewer / Matplotlib derived, non-rainbow)
CMAP_THERMAL = _build_cmap(['fff7ec', 'fee8c8', 'fdd49e', 'fdbb84', 'fc8d59', 'ef6548', 'd7301f', 'b30000', '7f0000'])
CMAP_VELOCITY = _build_cmap(['f7fbff', 'deebf7', 'c6dbef', '9ecae1', '6baed6', '4292c6', '2171b5', '08519c', '08306b'])
CMAP_DENSITY = _build_cmap(['f7fcf0', 'e0f3db', 'ccebc5', 'a8ddb5', '7bccc4', '4eb3d3', '2b8cbe', '0868ac', '084081'])


def marching_squares(X, Y, Z, mask, levels):
    """Extract iso-contour line segments [(x1, y1, x2, y2), ...] on a 2D structured grid."""
    ny, nx = Z.shape
    segments = []
    # Edge lookup table for marching squares (bits: bl=1, br=2, tr=4, tl=8)
    edge_map = {
        1: [(3, 0)], 2: [(0, 1)], 3: [(3, 1)], 4: [(1, 2)],
        5: [(3, 2), (0, 1)], 6: [(0, 2)], 7: [(3, 2)],
        8: [(2, 3)], 9: [(0, 2)], 10: [(0, 3), (1, 2)],
        11: [(1, 2)], 12: [(1, 3)], 13: [(0, 1)], 14: [(3, 0)],
    }
    for lv in levels:
        for j in range(ny - 1):
            for i in range(nx - 1):
                if not (mask[j, i] and mask[j, i + 1] and mask[j + 1, i + 1] and mask[j + 1, i]):
                    continue
                v0, v1, v2, v3 = Z[j, i], Z[j, i + 1], Z[j + 1, i + 1], Z[j + 1, i]
                if not (math.isfinite(v0) and math.isfinite(v1) and math.isfinite(v2) and math.isfinite(v3)):
                    continue
                code = (1 if v0 >= lv else 0) | (2 if v1 >= lv else 0) | (4 if v2 >= lv else 0) | (8 if v3 >= lv else 0)
                if code == 0 or code == 15:
                    continue
                x0, x1 = X[i], X[i + 1]
                y0, y1 = Y[j], Y[j + 1]

                def interp_pt(edge_id):
                    if edge_id == 0:
                        t = (lv - v0) / (v1 - v0) if abs(v1 - v0) > 1e-15 else 0.5
                        return x0 + np.clip(t, 0.0, 1.0) * (x1 - x0), y0
                    if edge_id == 1:
                        t = (lv - v1) / (v2 - v1) if abs(v2 - v1) > 1e-15 else 0.5
                        return x1, y0 + np.clip(t, 0.0, 1.0) * (y1 - y0)
                    if edge_id == 2:
                        t = (lv - v3) / (v2 - v3) if abs(v2 - v3) > 1e-15 else 0.5
                        return x0 + np.clip(t, 0.0, 1.0) * (x1 - x0), y1
                    t = (lv - v0) / (v3 - v0) if abs(v3 - v0) > 1e-15 else 0.5
                    return x0, y0 + np.clip(t, 0.0, 1.0) * (y1 - y0)

                for e_a, e_b in edge_map.get(code, []):
                    xa, ya = interp_pt(e_a)
                    xb, yb = interp_pt(e_b)
                    segments.append((xa, ya, xb, yb))
    return segments


class DualVectorCanvas:
    """Simultaneously emits vector graphics to ReportLab PDF Canvas (optional) and pure SVG."""

    def __init__(self, pdf_canvas, width=840, height=595, svg_width=None, svg_height=None, page_h=595.0):
        register_academic_fonts()
        self.c = pdf_canvas
        self.w = width
        self.h = height
        self.page_h = page_h
        sw = svg_width or int(round(width * 1.5))
        sh = svg_height or int(round(height * 1.5))
        self.svg = [
            f'<svg xmlns="http://www.w3.org/2000/svg" width="{sw}" height="{sh}" '
            f'viewBox="0 0 {width} {height}" font-family="{SVG_FONT_FAMILY}">'
            f'<rect width="{width}" height="{height}" fill="#FFFFFF"/>'
        ]

    def text(self, x, y, label, size=9.5, col=BLACK, bold=False, italic=False, align='left', pdf_only=False):
        if self.c is not None:
            draw_pdf_mixed(self.c, x, y, label, size=size, color=col, bold=bold, italic=italic, align=align, page_h=self.page_h)
        if pdf_only:
            return
        anchor = {'left': 'start', 'start': 'start', 'right': 'end', 'end': 'end', 'center': 'middle', 'middle': 'middle'}[align]
        fw = '700' if bold else '400'
        fs = 'italic' if italic else 'normal'
        self.svg.append(
            f'<text x="{x:.2f}" y="{y:.2f}" font-size="{size}" font-weight="{fw}" '
            f'font-style="{fs}" text-anchor="{anchor}" fill="{col}">{escape(str(label))}</text>'
        )

    def rotated_text(self, x, y, label, size=9.5, col=BLACK, bold=False, italic=False, angle=90.0):
        if self.c is not None:
            draw_pdf_rotated(self.c, x, y, label, size=size, color=col, bold=bold, italic=italic, angle=angle, page_h=self.page_h)
        fw = '700' if bold else '400'
        fs = 'italic' if italic else 'normal'
        svg_angle = -angle
        self.svg.append(
            f'<text x="{x:.2f}" y="{y:.2f}" font-size="{size}" font-weight="{fw}" font-style="{fs}" '
            f'text-anchor="middle" fill="{col}" transform="rotate({svg_angle:.1f} {x:.2f} {y:.2f})">{escape(str(label))}</text>'
        )

    def line(self, pts, color=BLACK, width=0.75, dash=None, pdf_only=False):
        if len(pts) < 2:
            return
        if self.c is not None:
            self.c.saveState()
            self.c.setStrokeColor(HexColor(color))
            self.c.setLineWidth(width)
            if dash:
                self.c.setDash(dash)
            p = self.c.beginPath()
            for idx, (x, y) in enumerate(pts):
                (p.lineTo if idx else p.moveTo)(x, self.page_h - y)
            self.c.drawPath(p)
            self.c.restoreState()
        if pdf_only:
            return
        da = f' stroke-dasharray="{" ".join(map(str, dash))}"' if dash else ''
        coords = ' '.join(f'{x:.2f},{y:.2f}' for x, y in pts)
        self.svg.append(f'<polyline points="{coords}" stroke="{color}" stroke-width="{width}" fill="none"{da}/>')

    def rect(self, x, y, w, h, fill=None, stroke=None, stroke_width=0.75):
        if self.c is not None:
            self.c.saveState()
            if fill:
                self.c.setFillColor(HexColor(fill))
            if stroke:
                self.c.setStrokeColor(HexColor(stroke))
                self.c.setLineWidth(stroke_width)
            self.c.rect(x, self.page_h - y - h, w, h, fill=1 if fill else 0, stroke=1 if stroke else 0)
            self.c.restoreState()
        f_attr = fill if fill else 'none'
        s_attr = f' stroke="{stroke}" stroke-width="{stroke_width}"' if stroke else ''
        self.svg.append(f'<rect x="{x:.2f}" y="{y:.2f}" width="{w:.2f}" height="{h:.2f}" fill="{f_attr}"{s_attr}/>')

    def marker(self, x, y, kind, color=BLACK, size=2.6, fill='#FFFFFF'):
        """Draw open/filled scientific data markers: circle, square, triangle, diamond."""
        if kind == 'circle':
            if self.c is not None:
                self.c.saveState()
                self.c.setFillColor(HexColor(fill))
                self.c.setStrokeColor(HexColor(color))
                self.c.setLineWidth(0.85)
                self.c.circle(x, self.page_h - y, size, stroke=1, fill=1)
                self.c.restoreState()
            self.svg.append(f'<circle cx="{x:.2f}" cy="{y:.2f}" r="{size:.2f}" fill="{fill}" stroke="{color}" stroke-width="0.85"/>')
        elif kind == 'square':
            s = size * 0.92
            self.rect(x - s, y - s, 2 * s, 2 * s, fill=fill, stroke=color, stroke_width=0.85)
        elif kind == 'triangle':
            r = size * 1.18
            pts = [(x, y - r), (x - r * 0.92, y + r * 0.72), (x + r * 0.92, y + r * 0.72)]
            if self.c is not None:
                self.c.saveState()
                self.c.setFillColor(HexColor(fill))
                self.c.setStrokeColor(HexColor(color))
                self.c.setLineWidth(0.85)
                p = self.c.beginPath()
                p.moveTo(pts[0][0], self.page_h - pts[0][1])
                p.lineTo(pts[1][0], self.page_h - pts[1][1])
                p.lineTo(pts[2][0], self.page_h - pts[2][1])
                p.close()
                self.c.drawPath(p, stroke=1, fill=1)
                self.c.restoreState()
            coords = ' '.join(f'{px:.2f},{py:.2f}' for px, py in pts)
            self.svg.append(f'<polygon points="{coords}" fill="{fill}" stroke="{color}" stroke-width="0.85"/>')

    def hatch_rect(self, x, y, w, h, step=7.0):
        """Fill solid metal wall region with light neutral gray and clipped 45-degree hatch rules."""
        self.rect(x, y, w, h, fill=WALL_BG, stroke=None)
        span = w + h
        d = step
        while d < span:
            # 45-deg line u + v = d inside [0, w] x [0, h]
            u0 = max(0.0, d - h)
            u1 = min(w, d)
            if u1 > u0 + 0.2:
                v0 = d - u0
                v1 = d - u1
                self.line([(x + u0, y + v0), (x + u1, y + v1)], color=WALL_HATCH, width=0.38)
            d += step

    def save_svg(self, path):
        Path(path).write_text(''.join(self.svg) + '</svg>', encoding='utf-8')


def draw_academic_axes(v, left, top, w, h, xlo, xhi, xmaj, xmin, ylo, yhi, ymaj, ymin,
                       xlabel='', ylabel='', panel_tag='', show_grid=True, right_ticks=True):
    """Draw closed 4-sided 0.75 pt black box with inward major/minor ticks on all sides."""
    if show_grid:
        for xv in xmaj:
            px = left + w * (xv - xlo) / (xhi - xlo)
            if left + 0.5 < px < left + w - 0.5:
                v.line([(px, top), (px, top + h)], color=GRID_GRAY, width=0.32, dash=[2, 2])
        for yv in ymaj:
            py = top + h - h * (yv - ylo) / (yhi - ylo)
            if top + 0.5 < py < top + h - 0.5:
                v.line([(left, py), (left + w, py)], color=GRID_GRAY, width=0.32, dash=[2, 2])

    # Outer 4-sided black axis box
    v.rect(left, top, w, h, fill=None, stroke=BLACK, stroke_width=0.75)

    # Inward X ticks (bottom & top) + bottom labels
    for xv in xmaj:
        px = left + w * (xv - xlo) / (xhi - xlo)
        if left - 1e-6 <= px <= left + w + 1e-6:
            v.line([(px, top + h), (px, top + h - 4.4)], BLACK, 0.65)
            v.line([(px, top), (px, top + 4.4)], BLACK, 0.65)
            v.text(px, top + h + 11.5, fmt_num(xv, 4), size=8.3, col=BLACK, align='center')
    for xv in xmin:
        px = left + w * (xv - xlo) / (xhi - xlo)
        if left < px < left + w:
            v.line([(px, top + h), (px, top + h - 2.3)], BLACK, 0.45)
            v.line([(px, top), (px, top + 2.3)], BLACK, 0.45)

    # Inward Y ticks (left & optional mirrored right) + left labels
    for yv in ymaj:
        py = top + h - h * (yv - ylo) / (yhi - ylo)
        if top - 1e-6 <= py <= top + h + 1e-6:
            v.line([(left, py), (left + 4.4, py)], BLACK, 0.65)
            if right_ticks:
                v.line([(left + w, py), (left + w - 4.4, py)], BLACK, 0.65)
            v.text(left - 4.8, py + 2.8, fmt_num(yv, 4), size=8.3, col=BLACK, align='right')
    for yv in ymin:
        py = top + h - h * (yv - ylo) / (yhi - ylo)
        if top < py < top + h:
            v.line([(left, py), (left + 2.3, py)], BLACK, 0.45)
            if right_ticks:
                v.line([(left + w, py), (left + w - 2.3, py)], BLACK, 0.45)

    if xlabel:
        v.text(left + 0.5 * w, top + h + 24.0, xlabel, size=9.2, col=BLACK, align='center')
    if ylabel:
        v.rotated_text(left - 35.0, top + 0.5 * h, ylabel, size=9.2, col=BLACK, angle=90.0)
    if panel_tag:
        v.text(left, top - 6.0, panel_tag, size=9.5, col=BLACK, bold=True, align='left')


def draw_Running_Header(v, section_right, page_num=None):
    """Subtle academic monograph running header (pdf_only so standalone SVGs remain pure figures)."""
    v.text(44, 28, '流固共轭传热一维分布参数模型与二/三维有限元基准解交叉验证', size=8.5, col=DARK, pdf_only=True)
    right = section_right if page_num is None else f'{section_right}  ·  第 {page_num} 页'
    v.text(796, 28, right, size=8.5, col=DARK, align='right', pdf_only=True)
    v.line([(44, 34), (796, 34)], color=BLACK, width=0.5, pdf_only=True)


def render_co2_properties(prop_rows, out_dir, poppler_exe):
    """Generate publication-style dual-axis supercritical CO2 thermophysical property figure (9.0 MPa)."""
    pts = [(r[1], r[3] / 1000.0, r[2]) for r in prop_rows if 298.0 <= r[1] <= 329.0]
    pts.sort(key=lambda t: t[0])
    peak_t, peak_cp, _ = max(pts, key=lambda t: t[1])

    tmp_pdf = Path(out_dir) / '_co2_tmp.pdf'
    w_pt, h_pt = 560, 340
    c = Canvas(str(tmp_pdf), pagesize=(w_pt, h_pt))
    v = DualVectorCanvas(c, width=w_pt, height=h_pt, svg_width=1120, svg_height=680, page_h=h_pt)

    left, top, pw, ph = 66, 34, 424, 242
    xlo, xhi, xmaj, xmin = 298.0, 330.0, [300, 305, 310, 315, 320, 325, 330], [298, 299, 301, 302, 303, 304, 306, 307, 308, 309, 311, 312, 313, 314, 316, 317, 318, 319, 321, 322, 323, 324, 326, 327, 328, 329]
    ylo1, yhi1, ymaj1, ymin1 = 2.0, 14.0, [2, 4, 6, 8, 10, 12, 14], [3, 5, 7, 9, 11, 13]
    ylo2, yhi2, ymaj2, ymin2 = 200.0, 900.0, [200, 300, 400, 500, 600, 700, 800, 900], [250, 350, 450, 550, 650, 750, 850]

    draw_academic_axes(v, left, top, pw, ph, xlo, xhi, xmaj, xmin, ylo1, yhi1, ymaj1, ymin1,
                       xlabel='温度, T (K)', ylabel='定压比热容, cp (kJ/(kg·K))',
                       panel_tag='', show_grid=True, right_ticks=False)

    # Right axis ticks & label for density
    for yv in ymaj2:
        py = top + ph - ph * (yv - ylo2) / (yhi2 - ylo2)
        v.line([(left + pw, py), (left + pw - 4.4, py)], BLUE_ACADEMIC, 0.65)
        v.text(left + pw + 5.0, py + 2.8, fmt_num(yv, 4), size=8.3, col=BLUE_ACADEMIC, align='left')
    for yv in ymin2:
        py = top + ph - ph * (yv - ylo2) / (yhi2 - ylo2)
        v.line([(left + pw, py), (left + pw - 2.3, py)], BLUE_ACADEMIC, 0.45)
    v.rotated_text(left + pw + 42.0, top + 0.5 * ph, '密度, ρ (kg/m³)', size=9.2, col=BLUE_ACADEMIC, angle=-90.0)

    # Pseudocritical vertical reference line
    x_pc = left + pw * (peak_t - xlo) / (xhi - xlo)
    v.line([(x_pc, top), (x_pc, top + ph)], color=GRAY, width=0.65, dash=[3, 2.5])
    v.text(x_pc + 5.0, top + 16.0, f'Tpc = {peak_t:.2f} K', size=8.4, col=DARK, italic=True)
    v.text(x_pc + 5.0, top + 27.5, f'cp,max = {peak_cp:.3f} kJ/(kg·K)', size=8.2, col=DARK)

    # Plot cp (solid black + sparse open circles) and rho (dashed blue + sparse open squares)
    cp_xy = [(left + pw * (t - xlo) / (xhi - xlo), top + ph - ph * (cp - ylo1) / (yhi1 - ylo1)) for t, cp, _ in pts]
    rho_xy = [(left + pw * (t - xlo) / (xhi - xlo), top + ph - ph * (rho - ylo2) / (yhi2 - ylo2)) for t, _, rho in pts]
    v.line(cp_xy, color=BLACK, width=1.35)
    v.line(rho_xy, color=BLUE_ACADEMIC, width=1.25, dash=[5, 2.5])
    for idx in range(0, len(pts), 12):
        v.marker(cp_xy[idx][0], cp_xy[idx][1], 'circle', color=BLACK, size=2.4)
        v.marker(rho_xy[idx][0], rho_xy[idx][1], 'square', color=BLUE_ACADEMIC, size=2.3)

    # Framed academic legend inside upper-right empty quadrant (below peak annotation)
    lx, ly, lw, lh = left + pw - 158, top + 48, 148, 38
    v.rect(lx, ly, lw, lh, fill='#FFFFFF', stroke=BLACK, stroke_width=0.55)
    v.line([(lx + 8, ly + 12), (lx + 28, ly + 12)], BLACK, 1.35)
    v.marker(lx + 18, ly + 12, 'circle', color=BLACK, size=2.3)
    v.text(lx + 34, ly + 15, '定压比热容 cp (左轴)', size=8.2, col=BLACK)
    v.line([(lx + 8, ly + 27), (lx + 28, ly + 27)], BLUE_ACADEMIC, 1.25, dash=[4, 2])
    v.marker(lx + 18, ly + 27, 'square', color=BLUE_ACADEMIC, size=2.2)
    v.text(lx + 34, ly + 30, '流体密度 ρ (右轴)', size=8.2, col=BLUE_ACADEMIC)

    v.text(0.5 * w_pt, h_pt - 14.0,
           '9.0 MPa 超临界 CO₂ 跨越拟临界区的定压比热容 cp 与密度 ρ 物性变化 (NIST REFPROP 10.0)',
           size=8.8, col=BLACK, bold=True, align='center')

    v.save_svg(Path(out_dir) / 'CO2_REFPROP.svg')
    c.showPage()
    c.save()
    prefix = Path(out_dir) / '_co2_png'
    subprocess.run([str(poppler_exe), '-r', '240', '-png', '-singlefile', str(tmp_pdf), str(prefix)], check=True)
    gen_png = Path(out_dir) / '_co2_png.png'
    target_png = Path(out_dir) / 'CO2_REFPROP.png'
    if target_png.exists():
        target_png.unlink()
    gen_png.rename(target_png)
    tmp_pdf.unlink()


def render_axial_case(pdf_canvas, key, title_cn, u_row, prof_rows, sum_rows, fig_idx, out_dir):
    """Draw 2x2 academic multi-panel axial profile comparison onto PDF page and standalone SVG."""
    v = DualVectorCanvas(pdf_canvas, width=840, height=595, svg_width=1260, svg_height=892, page_h=595.0)
    page_no = pdf_canvas.getPageNumber() if pdf_canvas is not None else None
    draw_Running_Header(v, f'沿程分布对比 ({key})', page_no)

    is3 = key.startswith('Case3')
    is_sc = key in ('Case2_SupercriticalCO2', 'Case6_TurbulentSupercriticalCO2',
                     'Case7_BuoyancySupercriticalCO2', 'Case7_ZeroGravity')
    L_mm = u_row[7] * 1000.0
    p_mpa = u_row[2] / 1e6
    fluid_name = u_row[1].split('.')[0]
    fem_row = sum_rows[0]
    eval_row = sum_rows[-1]

    # Top centered legend box (shared across panels a-d)
    has_alt = is3 or is_sc
    alt_label = '一维 Shah–London 截面修正' if is3 else '一维分层–浮升力修正模型'
    leg_items = [
        ('二维/三维共轭有限元解 (FEM)', BLACK, None, 'circle'),
        ('一维逐段变物性基准', RED_ACADEMIC, [4.5, 2.2], 'square'),
    ]
    if has_alt:
        leg_items.append((alt_label, BLUE_ACADEMIC, [7, 2, 1.5, 2], 'triangle'))

    leg_w = 520 if has_alt else 355
    leg_x = 0.5 * (840 - leg_w)
    v.rect(leg_x, 46, leg_w, 22, fill='#FFFFFF', stroke=BLACK, stroke_width=0.55)
    for idx, (lbl, col, dsh, mk) in enumerate(leg_items):
        ix = leg_x + 14 + idx * (172 if has_alt else 175)
        v.line([(ix, 57), (ix + 24, 57)], color=col, width=1.25, dash=dsh)
        v.marker(ix + 12, 57, mk, color=col, size=2.3)
        v.text(ix + 30, 60.2, lbl, size=8.4, col=BLACK)

    panels = [
        ('(a) 流体截面平均温度', 'Tb (K)', 3 if is_sc else 2, 4, 13),
        ('(b) 流道内壁面温度', 'Tw,i (K)', 5, 6, 19),
        ('(c) 沿程累计静压降', 'Δp (Pa)', 7, 8, 14),
        ('(d) 局部 Nusselt 数', 'Nu (—)', 9, 10, 20),
    ]
    xlo, xhi, xmaj, xmin = nice_ticks(0.0, L_mm, target=6)
    xlo, xhi = 0.0, L_mm
    xmaj = [xv for xv in xmaj if 0.0 - 1e-9 <= xv <= L_mm + 1e-9]
    if abs(xmaj[-1] - L_mm) > 1e-6:
        xmaj = [round(L_mm * k / 5.0, 4) for k in range(6)]
    xmin = [L_mm * k / 25.0 for k in range(26) if all(abs(L_mm * k / 25.0 - M) > 1e-5 * L_mm for M in xmaj)]

    for j, (ptag, ylabel, c_fem, c_base, c_alt) in enumerate(panels):
        col_i, row_i = j % 2, j // 2
        left = 86 + col_i * 388
        top = 92 + row_i * 212
        pw, ph = 312, 148

        s_fem = [(r[1] * 1000.0, r[c_fem]) for r in prof_rows if r[c_fem] is not None]
        s_base = [(r[1] * 1000.0, r[c_base]) for r in prof_rows if r[c_base] is not None]
        s_alt = [(r[1] * 1000.0, r[c_alt]) for r in prof_rows if has_alt and r[c_alt] is not None]

        all_y = [val for _, val in (s_fem + s_base + s_alt)]
        ylo, yhi, ymaj, ymin = nice_ticks(min(all_y), max(all_y), target=5)

        draw_academic_axes(v, left, top, pw, ph, xlo, xhi, xmaj, xmin, ylo, yhi, ymaj, ymin,
                           xlabel='轴向位置, z (mm)', ylabel=ylabel, panel_tag=ptag, show_grid=True)

        def to_px(series):
            return [(left + pw * (zx - xlo) / (xhi - xlo), top + ph - ph * (yv - ylo) / (yhi - ylo)) for zx, yv in series]

        p_fem = to_px(s_fem)
        p_base = to_px(s_base)
        v.line(p_fem, color=BLACK, width=1.25)
        v.line(p_base, color=RED_ACADEMIC, width=1.1, dash=[4.5, 2.2])
        if has_alt and s_alt:
            p_alt = to_px(s_alt)
            v.line(p_alt, color=BLUE_ACADEMIC, width=1.2, dash=[7, 2, 1.5, 2])
            for k in range(4, len(p_alt), 12):
                v.marker(p_alt[k][0], p_alt[k][1], 'triangle', color=BLUE_ACADEMIC, size=2.3)
        for k in range(0, len(p_fem), 12):
            v.marker(p_fem[k][0], p_fem[k][1], 'circle', color=BLACK, size=2.3)
        for k in range(8, len(p_base), 12):
            v.marker(p_base[k][0], p_base[k][1], 'square', color=RED_ACADEMIC, size=2.2)

    # Academic figure caption & quantitative footnote at bottom
    model_tag = '一维修正模型' if has_alt else '一维基准模型'
    cap1 = (f'图 {fig_idx}  {title_cn}工况 ({fluid_name}, p = {p_mpa:g} MPa, Re_in = {u_row[12]:.0f}, '
            f'L = {L_mm:g} mm) 沿程热力与水力参数对比。')
    cap2 = (f'注：FEM 基准散热量 Q = {fem_row[2]:.4f} W，静压降 Δp = {fem_row[4]:.4f} Pa；'
            f'{model_tag}相对偏差 δQ = {fmt_num(eval_row[3], 3)}%，δ(Δp) = {fmt_num(eval_row[5], 3)}%，'
            f'出口温差 ΔT_out = {fmt_num(eval_row[7], 3)} K，总热阻偏差 δR_th = {fmt_num(eval_row[9], 3)}%。')
    v.text(420, 528, cap1, size=9.3, col=BLACK, bold=True, align='center')
    v.text(420, 545, cap2, size=8.4, col=DARK, align='center')

    v.save_svg(Path(out_dir) / f'{key}.svg')
    if pdf_canvas is not None:
        pdf_canvas.showPage()


def load(key):
    with (FOLDER / (key + '.csv')).open(encoding='ascii') as f:
        rows = list(csv.reader(f))[1:]
    a = np.array([list(map(float, r[:7])) + [r[-1] == 'fluid'] for r in rows])
    if not np.isfinite(a).all():
        raise ValueError(key + ' non-finite interpolation')
    return a


def _draw_colorbar(v, x, y, w, h, lo, hi, cmap, horizontal=False, unit_label=''):
    n = len(cmap)
    if horizontal:
        for i, col in enumerate(cmap):
            v.rect(x + w * i / n, y, w / n + 0.25, h, fill=col)
        v.rect(x, y, w, h, fill=None, stroke=BLACK, stroke_width=0.65)
        _, _, tmaj, _ = nice_ticks(lo, hi, target=5)
        ticks = [tv for tv in tmaj if lo <= tv <= hi]
        if len(ticks) < 3:
            ticks = [lo + (hi - lo) * k / 4.0 for k in range(5)]
        else:
            ticks = [lo] + [tv for tv in ticks if lo + 0.12 * (hi - lo) < tv < hi - 0.12 * (hi - lo)] + [hi]
        for tv in ticks:
            px = x + w * (tv - lo) / (hi - lo)
            v.line([(px, y + h), (px, y + h - 3.2)], BLACK, 0.55)
            v.line([(px, y), (px, y + 3.2)], BLACK, 0.55)
            v.text(px, y + h + 11.5, fmt_num(tv, 4), size=8.0, col=BLACK, align='center')
    else:
        for i, col in enumerate(cmap):
            v.rect(x, y + h - (i + 1) * h / n, w, h / n + 0.22, fill=col)
        v.rect(x, y, w, h, fill=None, stroke=BLACK, stroke_width=0.65)
        ticks = [lo + (hi - lo) * k / 4.0 for k in range(5)]
        for tv in ticks:
            py = y + h - h * (tv - lo) / (hi - lo)
            v.line([(x + w, py), (x + w - 3.2, py)], BLACK, 0.55)
            v.line([(x, py), (x + 3.2, py)], BLACK, 0.55)
            v.text(x + w + 5.0, py + 2.8, fmt_num(tv, 4), size=8.0, col=BLACK, align='left')
        if unit_label:
            v.text(x, y - 6.0, unit_label, size=8.2, col=BLACK, align='left')


def plane(c, key, title, fig_idx=13):
    """Render academic 2D axisymmetric or 3D cross-sectional field maps with iso-contours & wall hatching."""
    rect = key.startswith('Case3')
    a = load(key).reshape((61, 101, 8) if rect else (201, 81, 8))
    if (a[:, :, 5][a[:, :, 7] > 0] > 1500).any():
        raise ValueError(key + ' solid contamination')

    v = DualVectorCanvas(c, width=840, height=595, svg_width=1260, svg_height=892, page_h=595.0)
    page_no = c.getPageNumber() if c is not None else None
    draw_Running_Header(v, f'物理场空间分布 ({key})', page_no)

    if rect:
        a = np.pad(a, ((60, 0), (100, 0), (0, 0)), mode='reflect')
        x = np.linspace(-1.0, 1.0, 201)
        y = np.linspace(-0.6, 0.6, 121)
        layouts = [(64, 112, 326, 206), (456, 112, 326, 206)]
        specs = [
            (3, CMAP_THERMAL, '(a) 固体与流体域温度场, T (K)', 'T (K)'),
            (4, CMAP_VELOCITY, '(b) 流道截面轴向速度场, |u| (m/s)', '|u| (m/s)'),
        ]
    else:
        x = a[:, 0, 2] * 1000.0
        y = a[0, :, 0] * 1000.0
        a = a.transpose(1, 0, 2)
        layouts = [(86, 70 + i * 150, 588, 96) for i in range(3)]
        specs = [
            (3, CMAP_THERMAL, '(a) 流固共轭温度场分布, T (K)', 'T (K)'),
            (4, CMAP_VELOCITY, '(b) 流体域速度模分布, |u| (m/s)', '|u| (m/s)'),
            (5, CMAP_DENSITY, '(c) 流体域密度场分布, ρ (kg/m³)', 'ρ (kg/m³)'),
        ]

    for (k, cmap, panel_title, unit_lbl), (left, top, w, h) in zip(specs, layouts):
        q = a[:, :, k]
        fluid = a[:, :, 7] > 0
        valid_q = q if k == 3 else q[fluid]
        lo, hi = float(np.min(valid_q)), float(np.max(valid_q))
        if abs(hi - lo) < 1e-12:
            hi = lo + 1e-6
        n_col = len(cmap)
        vals = 0.25 * (q[1:, 1:] + q[1:, :-1] + q[:-1, 1:] + q[:-1, :-1])
        cell_fluid = fluid[1:, 1:] & fluid[1:, :-1] & fluid[:-1, 1:] & fluid[:-1, :-1]
        colors = np.clip(np.rint((vals - lo) / (hi - lo) * (n_col - 1)), 0, n_col - 1).astype(int)
        if k != 3:
            colors[~cell_fluid] = -1

        xx = left + w * (x - x[0]) / (x[-1] - x[0])
        yy = top + h - h * (y - y[0]) / (y[-1] - y[0])

        # Draw hatched solid wall background first when solid domain is masked
        if k != 3:
            if rect:
                v.hatch_rect(left, top, w, h, step=8.0)
            else:
                y_wall = float(yy[64])
                v.hatch_rect(left, top, w, y_wall - top, step=7.5)

        # Draw run-length compressed fluid/temperature cells
        for j, row in enumerate(colors):
            m = 0
            for n in [*list(np.flatnonzero(np.diff(row)) + 1), len(row)]:
                c_idx = row[m]
                if c_idx >= 0:
                    v.rect(float(xx[m]), float(yy[j + 1]),
                           float(xx[n] - xx[m] + 0.22), float(yy[j] - yy[j + 1] + 0.22),
                           fill=cmap[c_idx])
                m = n

        # Overlay real marching-squares iso-contour lines (6 internal levels)
        levels = [lo + (hi - lo) * frac for frac in (0.15, 0.30, 0.45, 0.60, 0.75, 0.88)]
        c_mask = np.ones_like(fluid, dtype=bool) if k == 3 else fluid
        for x1, y1, x2, y2 in marching_squares(x, y, q, c_mask, levels):
            px1 = left + w * (x1 - x[0]) / (x[-1] - x[0])
            py1 = top + h - h * (y1 - y[0]) / (y[-1] - y[0])
            px2 = left + w * (x2 - x[0]) / (x[-1] - x[0])
            py2 = top + h - h * (y2 - y[0]) / (y[-1] - y[0])
            v.line([(px1, py1), (px2, py2)], color='#2B2B2B', width=0.38)

        # Fluid-solid interface boundary line & closed 4-sided black axis box + inward ticks
        if rect:
            ix0, ix1 = float(xx[20]), float(xx[-21])
            iy0, iy1 = float(yy[-21]), float(yy[20])
            v.rect(ix0, iy0, ix1 - ix0, iy1 - iy0, fill=None, stroke=BLACK, stroke_width=0.75)
            xmaj = [-1.0, -0.5, 0.0, 0.5, 1.0]
            xmin = [-0.75, -0.25, 0.25, 0.75]
            ymaj = [-0.6, -0.3, 0.0, 0.3, 0.6]
            ymin = [-0.45, -0.15, 0.15, 0.45]
            draw_academic_axes(v, left, top, w, h, -1.0, 1.0, xmaj, xmin, -0.6, 0.6, ymaj, ymin,
                               xlabel='横向坐标, x (mm)', ylabel='高度坐标, y (mm)',
                               panel_tag=panel_title, show_grid=False)
            _draw_colorbar(v, left, top + h + 40, w, 10, lo, hi, cmap, horizontal=True)
        else:
            y_wall = float(yy[64])
            v.line([(left, y_wall), (left + w, y_wall)], color=BLACK, width=0.7, dash=[4, 2] if k == 3 else None)
            xmaj = [round(x[0] + (x[-1] - x[0]) * m / 5.0, 4) for m in range(6)]
            xmin = [x[0] + (x[-1] - x[0]) * m / 25.0 for m in range(26) if m % 5 != 0]
            ymaj = [round(y[0] + (y[-1] - y[0]) * m / 3.0, 4) for m in range(4)]
            ymin = [y[0] + (y[-1] - y[0]) * m / 6.0 for m in range(7) if m % 2 != 0]
            draw_academic_axes(v, left, top, w, h, float(x[0]), float(x[-1]), xmaj, xmin,
                               float(y[0]), float(y[-1]), ymaj, ymin,
                               xlabel='轴向坐标, z (mm)' if k == 5 else '',
                               ylabel='径向坐标, r (mm)',
                               panel_tag=panel_title, show_grid=False)
            _draw_colorbar(v, 700, top, 12, h, lo, hi, cmap, horizontal=False, unit_label=unit_lbl)

    if rect:
        cap = (f'图 {fig_idx}  {title}在 z = L/2 = 75 mm 横截面的二维场分布与等值线 '
               f'(流道净尺寸 1.6 mm × 0.8 mm，铜壁厚 0.2 mm；剖面线区域表示固体金属管壁)。')
        v.text(420, 430, cap, size=9.2, col=BLACK, bold=True, align='center')
        v.text(420, 448, '注：基于双对称面 1/4 三维有限元加密网格解镜像重构；黑实线框表示流固共轭内壁界面，细灰黑线为等值线。',
               size=8.4, col=DARK, align='center')
    else:
        cap = (f'图 {fig_idx}  {title}轴向子午面 (r–z) 有限元加密网格物理场云图与等值线分布 '
               f'(底部 r = 0 为对称中心轴线，剖面线区域为固体管壁)。')
        v.text(420, 548, cap, size=9.2, col=BLACK, bold=True, align='center')
        v.text(420, 565, '注：轴向与径向按各自物理尺度独立标定以清晰解析边界层梯度；温度场含固体导热管壁，速度与流体密度场对固体域进行剖面遮罩。',
               size=8.2, col=DARK, align='center')

    v.save_svg(FOLDER / (key + '.svg'))
    if c is not None:
        c.showPage()


def profiles(c, down, zero, fig_idx=21):
    """Render 3x3 academic radial profile comparison matrix for buoyancy mixed convection."""
    v = DualVectorCanvas(c, width=840, height=595, svg_width=1260, svg_height=892, page_h=595.0)
    page_no = c.getPageNumber() if c is not None else None
    draw_Running_Header(v, '超临界重力浮升力径向剖面畸变分析 (Case 7)', page_no)

    a, b = [load(key + '_radial').reshape(3, 65, 8) for key in (down, zero)]

    # Top centered legend
    lx, ly, lw, lh = 225, 44, 390, 22
    v.rect(lx, ly, lw, lh, fill='#FFFFFF', stroke=BLACK, stroke_width=0.55)
    v.line([(lx + 16, ly + 11), (lx + 42, ly + 11)], BLACK, 1.3)
    v.marker(lx + 29, ly + 11, 'circle', color=BLACK, size=2.3)
    v.text(lx + 48, ly + 14.2, '竖直向下流 (含真实密度差重力浮升力)', size=8.4, col=BLACK)
    v.line([(lx + 236, ly + 11), (lx + 262, ly + 11)], RED_ACADEMIC, 1.15, dash=[4.5, 2.2])
    v.marker(lx + 249, ly + 11, 'square', color=RED_ACADEMIC, size=2.2)
    v.text(lx + 268, ly + 14.2, '无重力强制对流基准', size=8.4, col=BLACK)

    row_specs = [
        (6, '轴向速度, w (m/s)'),
        (3, '温度, T (K)'),
        (5, '密度, ρ (kg/m³)'),
    ]
    sub_letters = 'abcdefghi'
    xmaj = [0.0, 0.25, 0.5, 0.75, 1.0]
    xmin = [0.125, 0.375, 0.625, 0.875]

    for j, (col_idx, ylabel) in enumerate(row_specs):
        q_all = np.stack([a[:, :, col_idx], b[:, :, col_idx]])
        qmin = 0.0 if (col_idx == 6 and q_all.min() >= 0) else float(q_all.min())
        ylo, yhi, ymaj, ymin = nice_ticks(qmin, float(q_all.max()), target=4)
        if col_idx == 6 and qmin == 0.0:
            ylo = 0.0
            ymaj = [yv for yv in ymaj if yv >= -1e-9]

        for z_idx in range(3):
            left = 78 + z_idx * 254
            top = 90 + j * 144
            pw, ph = 198, 98
            letter = sub_letters[j * 3 + z_idx]
            ptag = f'({letter}) z/L = {(z_idx + 1) * 0.25:.2f}'
            draw_academic_axes(
                v, left, top, pw, ph, 0.0, 1.0, xmaj, xmin, ylo, yhi, ymaj, ymin,
                xlabel='无量纲径向坐标, r/Ri' if j == 2 else '',
                ylabel=ylabel if z_idx == 0 else '',
                panel_tag=ptag, show_grid=True
            )

            R_max = float(a[z_idx, -1, 0])
            pts_down = [(left + pw * (r / R_max), top + ph - ph * (val - ylo) / (yhi - ylo))
                        for r, val in a[z_idx][:, [0, col_idx]]]
            pts_zero = [(left + pw * (r / R_max), top + ph - ph * (val - ylo) / (yhi - ylo))
                        for r, val in b[z_idx][:, [0, col_idx]]]

            v.line(pts_zero, color=RED_ACADEMIC, width=1.15, dash=[4.5, 2.2])
            v.line(pts_down, color=BLACK, width=1.3)
            for m in range(4, len(pts_zero), 12):
                v.marker(pts_zero[m][0], pts_zero[m][1], 'square', color=RED_ACADEMIC, size=2.1)
            for m in range(0, len(pts_down), 12):
                v.marker(pts_down[m][0], pts_down[m][1], 'circle', color=BLACK, size=2.2)

    peaks = [float(row[np.argmax(row[:, 6]), 0] / row[-1, 0]) for row in a]
    cap1 = f'图 {fig_idx}  超临界 CO₂ 竖直向下冷却 (p = 9.0 MPa, Di = 1.2 mm, Re_in = 2100) 顺浮升力引起的径向速度、温度与密度剖面演变。'
    cap2 = ('注：近壁低温高密度流体受向下重力体积力加速，速度剖面由抛物线型畸变为近壁加速型 (M 型拐点特征)，'
            f'z/L = 0.25、0.50、0.75 截面最大轴向速度位置依次移至 r/Ri = {peaks[0]:.3f}、{peaks[1]:.3f}、{peaks[2]:.3f}。')
    v.text(420, 544, cap1, size=9.2, col=BLACK, bold=True, align='center')
    v.text(420, 561, cap2, size=8.3, col=DARK, align='center')

    v.save_svg(FOLDER / 'Case7_profiles.svg')
    if c is not None:
        c.showPage()
