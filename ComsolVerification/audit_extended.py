"""Audit the optional longer tube independently of the seven validation groups."""
import re
import json
import math
import zipfile
from pathlib import Path
from audit import read, require, verify_source, digest

def check(suffix="_LongStudy"):
    key="Case6_TurbulentSupercriticalCO2"+suffix
    out=Path("results/extended")
    src=Path("java",key+".java")
    model=out/(key+".mph")
    grid=out/(key+".csv")
    stations=Path("results/case6"+suffix+"_comsol.csv")
    trace=Path("logs",key+".trace")
    log=Path("logs","run_"+key+".log")
    cfg=read("props/case9.cfg").strip()
    values=list(map(float,cfg.split(",")))
    base=list(map(float,read("props/case6.cfg").split(",")))
    base[4]=.68
    require(base==values and cfg in read(src),"length only")
    source=read(src)
    require(source==read("jobs/"+src.name),"compiled source")
    token=re.search(r'CV"\+id\+" ([0-9a-f]{32}) ',source)[1]
    files=list(verify_source({token:("CV6 ",key)}))
    require(read("props/case6.txt")==read("props/case9.txt") and all("{"+l.replace(" ",",")+"}" in source for l in read("props/case9.txt").splitlines()[1:]),"REFPROP")
    with zipfile.ZipFile(model) as z:
        xml=z.read("dmodel.xml")
        require(z.testzip() is None and z.getinfo("solutionstatic1.mphbin").file_size>1024,"solution")
        modules=z.read("usedlicenses.txt").decode().split()
        require(set(modules)=={"COMSOL","CFD"} and all(s.encode() in xml for s in (token,"run_id","TurbulentFlowkeps","WeaklyCompressible","NonIsothermalFlow")),"MPH")
    raw=read(trace).splitlines()
    require(raw[-1]=="DONE" and key+".class" in read(log) and re.findall(r"loadfac\s*=\s*([0-9.]+)",read(log)).count("1")>=2,"both grids full load")
    rows=read(stations).splitlines()[1:]
    require(len(rows)==202 and rows==[l[4:] for l in raw if l.startswith("ROW ")],"stations")
    data=read(grid).splitlines()[1:]
    require(len(data)==16281 and data==[r for l in raw if l.startswith("FIELD ") for r in l[6:].split(";")],"Interp")
    for row in data:
        v=row.split(",")
        require(all(math.isfinite(float(x)) for x in v[:7]) and (0<float(v[5])<1500 if v[-1]=="fluid" else float(v[5])==8500),"domain")
    md=values[7]
    meshes=[]
    for j in (0,1):
        points=[list(map(float,l.rstrip(",").split(","))) for l in rows if int(l[0])==j]
        x,y=points[0],points[-1]
        require(len(points)==101 and all(abs(v[3]-k*.0068)<1e-10 for k,v in enumerate(points)),"mesh")
        mass=max(abs(x[15]/md-1),abs(y[4]/md-1),abs(y[4]/x[15]-1))*100
        peak=max(abs(row[4]/md-1) for row in points)*100
        energy=abs((x[16]-y[5])/x[10]-1)*100
        meshes.append(dict(elements=int(x[1]),Q_W=x[10],dp_Pa=x[8]-y[8],outlet_K=y[7],mass_pct=mass,peak_mass_pct=peak,energy_pct=energy))
        print(meshes[-1])
    a,b=meshes
    diffs=[abs(a[k]/b[k]-1)*100 for k in ("Q_W","dp_Pa")]
    valid=all(v["mass_pct"]<.2 and v["energy_pct"]<.5 for v in meshes) and b["peak_mass_pct"]<.2 and b["elements"]>2*a["elements"] and max(diffs)<1.5
    files.extend([src,model,grid,stations,trace,log,"solve.ps1","jobs/"+src.name,"props/case9.cfg","props/case9.txt","audit_extended.py"])
    result=dict(case=key,run_id=token,modules=modules,length_m=.68,relative_solver_tolerance=.0035,grids=meshes,delta_pct=diffs,numerical_pass=valid,target_met=303<=b["outlet_K"]<=308,sha256={Path(f).as_posix():digest(f) for f in files})
    (out/"evidence.json").write_text(json.dumps(result,indent=2),encoding="utf8")
    lines=[
        "# 0.68 m 加长管补充试算",
        "",
        "与主模型相比，仅改变物理长度。使用 135 / 214 个轴向分段，几何比 30，湍流子步阻尼 0.23，相对求解容差 0.0035。主模型容差 0.00085。两次较严容差试算在中间载荷振荡后停止，未输出有效结果。该补充试算独立于 0.40 m 原工况。",
        "",
        "| 网格 | 单元数 | 出口 K | 散热 W | 折算压降 Pa | 进出口质量误差 | 101 截面最大流量偏差 | 能量误差 |",
        "|---|---:|---:|---:|---:|---:|---:|---:|"]
    for title,v in zip(("标准","加密"),meshes):
        lines.append(f"| {title} | {v['elements']} | {v['outlet_K']:.4f} | {v['Q_W']:.5f} | {v['dp_Pa']:.4f} | {v['mass_pct']:.4f}% | {v['peak_mass_pct']:.4f}% | {v['energy_pct']:.4f}% |")
    lines.extend(["",f"网格间散热量、压降差异为 {diffs[0]:.4f}% 和 {diffs[1]:.4f}%。标准与加密网格均要求进出口质量误差小于 0.2%、能量误差小于 0.5%。加密网格另要求全部 101 个截面流量偏差均小于 0.2%，网格间差异均小于 1.5%，单元数超过标准的两倍。","",
        "补充计算数值校核"+("通过。标准网格局部偏差较大，局部分析仅采用加密解。" if valid else "**未通过**。只保留探索记录，不能用作合格设计。"),
        "",f"[原始轴向截面](../case6{suffix}_comsol.csv) · [场采样]({key}.csv) · [模型]({key}.mph) · [证据](evidence.json) · [一维扫描](v9_length.csv)",
        "", "复算时在 ComsolVerification 先生成物性，再运行 "+chr(96)+"powershell.exe -NoProfile -ExecutionPolicy Bypass -File solve.ps1 6 "+suffix+chr(96)+"，最后运行 "+chr(96)+"python audit_extended.py"+chr(96)+"。"])
    (out/"README.md").write_text("\n".join(lines)+"\n",encoding="utf8")
    require(valid,"extended mesh or conservation")
    return result

if __name__=="__main__":
    check()
    print("EXTENDED VALIDATION PASS")
