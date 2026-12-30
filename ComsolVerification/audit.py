"""Cross-check raw COMSOL output, saved MPH solutions and report artifacts."""
import hashlib
import math
import csv
import json
import re
import zipfile
from pathlib import Path
from xml.etree import ElementTree


def require(test, context):
    if not test:
        raise ValueError('Verification failed for ' + str(context))


def read(file):
    return Path(file).read_text(encoding='utf-8-sig')


def digest(file):
    return hashlib.sha256(Path(file).read_bytes()).hexdigest()


def verify_source(ids):
    """Preserve only lines issued by this project, never unrelated session data."""
    pending = dict(ids)
    extract = {token: [] for token in pending}
    for token, (_, key) in ids.items():
        saved = Path(f'logs/{key}.{token}.source')
        if saved.exists():
            extract[token] = read(saved).splitlines()
            del pending[token]
    if pending:
        directory = Path.home() / '.comsol/v63/logs'
        for path in directory.glob('batch*.log'):
            if not re.fullmatch(r'batch\d+\.log', path.name):
                continue
            with path.open(encoding='utf-8-sig', errors='replace') as infile:
                for line in infile:
                    if ' CV' not in line:
                        continue
                    for token, (prefix, _) in pending.items():
                        if prefix + token + ' ' in line:
                            extract[token].append(line.rstrip('\r\n'))
    for token, (prefix, key) in ids.items():
        rows = [line.split(prefix + token + ' ', 1)[1].removesuffix(' [com.comsol.util]')
                for line in extract[token]]
        require(rows == read(f'logs/{key}.trace').splitlines(), key + ' COMSOL server log')
        saved = Path(f'logs/{key}.{token}.source')
        if token in pending:
            saved.write_text('\n'.join(extract[token]) + '\n', encoding='utf-8')
        yield saved


def audit(tabs, publish=False):
    schema=json.dumps([(x["name"],x["header"]) for x in tabs],ensure_ascii=False).encode()
    require(hashlib.sha256(schema).hexdigest()=="9e978d6ac3da22271a1d7ceff9c41d019475e8cdd98898b2c710e71161cf6c51","nine worksheet schemas")
    design={}
    local_mass={}
    
    cap = json.loads(read('results/license_capabilities.json'))
    require(cap['coreSolved'] and '6.3' in cap['version'], 'LicenseProbe')
    files = ['results/extended/v9_length.csv','results/license_capabilities.json', 'java/LicenseProbe.java',
             'logs/LicenseProbe.trace', 'logs/run_LicenseProbe.log', 'jobs/LicenseProbe.java',
             'bin/production.rsp', 'bin/baseline.txt',
             'bin/ComsolVerifier.exe', 'case3_original.json', 'fieldplots.py', 'java/Conjugate.in',
             'Verifier.cs', 'Compare.cs', 'pipeline.ps1', 'solve.ps1',
             'build.bat', 'shape.ps1', 'run_verification.bat', 'audit.py',
             'report.py', 'results/report.json', 'README.md',
             'results/COMSOL_Validation_Report.pdf',
             'results/COMSOL_vs_ThermoLab_Validation.xlsx',
             'results/CO2_REFPROP.svg', 'results/CO2_REFPROP.png']
    baseline = read('bin/baseline.txt').strip()
    sources = [Path(line.strip('"')) for line in read('bin/production.rsp').splitlines()]
    require(all(path.parent.name == baseline for path in sources), 'source paths')
    require(baseline=="ThermoLab10" and set(p.resolve() for p in sources)==
            set(p.resolve() for p in Path("../ThermoLab10").glob("*.cs") if not p.name.endswith("Checks.cs")), "production inputs")
    files.extend(["../ThermoLab10/English.tsv","../ThermoLab10/assets/ThermoLab.png"])
    files.extend(sources)
    files.extend(sorted(Path("results/tables").glob("*.csv")))
    files.append("results/tables/academic_tables.tex")
    records = []
    probe = re.search(r'CV ([0-9a-f]{32}) ', read('jobs/LicenseProbe.java'))
    require(probe and json.loads(read('logs/LicenseProbe.trace').splitlines()[-1]) == cap, 'probe trace')
    ids = {probe.group(1): ('CV ', 'LicenseProbe')}
    require(cap['turbulence'], 'CFD probe')
    identifiers = [1, 5, 2, 3, 4, 6, 7, 8]
    expected = {row[0] for row in tabs[2]['rows']}
    require(len(expected)==8 and {p.stem for p in Path('mph').glob('*.mph')}==expected, 'MPH set')
    current=tabs[1]['rows']
    old=json.loads(read('case3_original.json'))
    original=old['mesh']
    micro=next(r for r in current if r[:2]==['Case3_3DMicrochannel','加密'])
    changes=[100*abs(micro[k]/original[k]-1) for k in (8,10)]
    changes.append(100*abs(tabs[5]['rows'][0][-1]/old['shape'][-1]-1))
    require(max(changes)<.05,'Case3 original Q, pressure, Po')
    require(len(current)==16 and tabs[6]['rows']==[['PASS','']], 'numerical checks')
    require(len(identifiers) == len(tabs[2]['rows']), 'case count')
    for i, entry in zip(identifiers, tabs[2]['rows']):
        key = entry[0]
        case = 1 if i == 5 else i
        src = f'java/{key}.java'
        trace = f'logs/{key}.trace'
        log = f'logs/run_{key}.log'
        mph = f'mph/{key}.mph'
        csvfile = f'results/case{i}_comsol.csv'
        props = f'props/case{case}.txt'
        cfg = f'props/case{case}.cfg'
        raw = read(trace).splitlines()
        rows = read(csvfile).splitlines()[1:]
        require(raw[-1] == 'DONE' and len(rows) == 202, key + ' completion')
        require(rows == [line[4:] for line in raw if line.startswith('ROW ')], csvfile)
        source = read(src)
        require(source == read(f'jobs/{key}.java'), key + ' compiled source')
        match = re.search(r'CV"\+id\+" ([0-9a-f]{32}) ', source)
        require(match and f'int id={i};' in source, src)
        require(match.group(1) not in ids, 'duplicate run ID')
        ids[match.group(1)] = (f'CV{i} ', key)
        require(read(cfg).strip() in source, cfg)
        lines = read(props).splitlines()[1:]
        require(len(lines) == 221 and all('{' + ln.replace(' ', ',') + '}' in source
                                          for ln in lines), props)
        require(key + '.class' in read(log), log)
        if i in (2,6,7,8):
            loads = re.findall(r'loadfac\s*=\s*([0-9.]+)', read(log))
            require(loads and float(loads[-1].rstrip('.'))==1.0 and sum(float(v.rstrip('.'))==1 for v in loads)>=2, 'CO2 both meshes full load')
        with zipfile.ZipFile(mph) as z:
            require(z.testzip() is None, mph)
            require(z.getinfo('solution1.mphbin').file_size > 0 and
                    z.getinfo('solutionstatic1.mphbin').file_size > 1024, mph)
            text = z.read('dmodel.xml')
            licenses=z.read("usedlicenses.txt").decode().split()
            if i in (4,6):
                require("COMSOL" in licenses and set(licenses)<={"COMSOL","CFD"}, mph+" CFD license")
            else:
                require(licenses==["COMSOL"],mph+" base-only license")
            require(match.group(1).encode() in text and b'run_id' in text, mph+" run_id")
            if i==3:
                require('if(rect)g.geomRep("comsol");' in source and b'cadps' not in text, 'native 3D kernel')
            if i in (7,8):
                require((b'VolumeForce' in text)==(i==7), 'gravity feature')
                if i==7:require(b'9.80665' in text and b'denf(Tb0)' in text, 'density gravity')
            fields = ['HeatTransfer', 'NonIsothermalFlow', 'WeaklyCompressible',
                      'Interpolation', 'denf', 'muf', 'cpf', 'hf', 'kf',
                      'fieldT', 'fieldspfU', 'fieldp',
                      'TurbulentFlowkeps' if i in (4,6) else 'LaminarFlow',
                      'PlotGroup3D' if i == 3 else 'PlotGroup2D']
            require(all(word.encode() in text for word in fields), mph + ' fields')
            records.append(dict(case=key, run_id=match.group(1), stations=len(rows),
                                version=z.read('fileversion').decode().strip(),
                                modules=z.read('usedlicenses.txt').decode().split()))
        plane=Path('results/fields')/key
        data=read(plane.with_suffix('.csv')).splitlines()[1:]
        require(len(data)==(6161 if i==3 else 16281) and data==[r for ln in raw if ln.startswith('FIELD ') for r in ln[6:].split(';')],key+" Interp")
        for sample in data:
            values=sample.split(',')
            require(len(values)==8 and all(math.isfinite(float(x)) for x in values[:7]) and (float(values[5])<1500 if values[-1]=='fluid' else float(values[5])==8500) and float(values[3])>0 and float(values[5])>0,key+' finite field')
        for ext in ['.csv','.png','.svg']:
            path=plane.with_suffix(ext)
            require(path.stat().st_size>1024,path)
            files.append(path)
        if i>=7:
            path=plane.with_name(key+'_radial.csv')
            require(read(path).splitlines()[1:]==[data[j*81+k] for j in [50,100,150] for k in range(65)],path)
            files.append(path)
        for j in (0,1):
            points=[list(map(float,line.rstrip(',').split(','))) for line in rows if int(line[0])==j]
            require(len(points)==101,key+' grid stations')
            x,y=points[0],points[-1]
            q,p=x[10],x[8]-y[8]
            mass=max(abs(x[15]/entry[11]-1),abs(y[4]/entry[11]-1),abs(y[4]/x[15]-1))
            require(mass<.002 and abs((x[16]-y[5])/q-1)<.005,key+' balances')
            r=next(r for r in current if r[:2]==[key,['标准','加密'][j]])
            require(all(math.isclose(r[k],v,rel_tol=1e-10) for k,v in [(2,x[1]),(8,q),(10,p)]),key+' raw to report')
            if j==0:n0,q0,p0=x[1],q,p
            else:
                require(x[1]>2*n0 and abs(q0/q-1)<.015 and abs(p0/p-1)<.015,key+' mesh independence')
                peak=max(abs(row[4]/entry[11]-1) for row in points)
                local_mass[key]=100*peak
                require(peak<.002,key+' fine mass')
                reported=next(r for r in tabs[0]["rows"] if r[:2]==[key,"COMSOL"])
                outlet=y[7 if i in (2,6,7,8) else 6]
                require(all(math.isclose(reported[k],v,rel_tol=1e-10) for k,v in [(2,q),(4,p),(6,outlet)]),key+" summary")
                for item in tabs[0]["rows"]:
                    if item[0]!=key:continue
                    require(abs(item[4]-sum(item[10:14]))<1e-7 and abs(item[13])<1e-5,key+" pressure decomposition")
                    rt=(entry[3]-item[6])/math.log((entry[3]-entry[10])/(item[6]-entry[10]))/item[2]
                    require(math.isclose(item[8],rt,rel_tol=1e-8),key+" thermal resistance")
                    if item[1]!="COMSOL":
                        require(all(abs(item[k+1]-100*(item[k]/reported[k]-1))<1e-8 for k in (2,4,8))
                                and abs(item[7]-item[6]+outlet)<1e-8,key+" signed deviations")
                if i==7:
                    def integral(values):
                        return (values[0]+values[-1]+4*sum(values[1::2])+2*sum(values[2:-1:2]))/(3*(len(values)-1))
                    density=[float(line.split(",")[5]) for line in data]
                    mean=[integral([k/32*density[j*81+k] for k in range(65)]) for j in range(201)]
                    require(abs(reported[12]+9.80665*entry[7]*(integral(mean)-density[0]))<1e-7,"FEM gravity")
                if i==6:
                    reference={2:9e6,3:328.15,4:.002,5:0,6:.0005,7:.4,8:16.2,9:2500,10:298.15,12:18000}
                    require(all(math.isclose(entry[k],v,rel_tol=1e-7) for k,v in reference.items()),"Case6 design inputs")
                    peak_t=max((v for v in tabs[4]["rows"] if v[0]==key),key=lambda v:v[3])[1]
                    require(outlet<peak_t<entry[3],"Case6 pseudocritical crossing")
                    design=dict(length_m=entry[7],outlet_K=outlet,target_K=[303,308],target_met=303<=outlet<=308,peak_table_K=peak_t)
                    print("Case6 outlet design target", "MET" if design["target_met"] else "UNMET", f"{outlet:.5f} K")
        files.extend([src, trace, log, mph, csvfile, props, cfg, f'results/{key}.svg'])
    files.extend(verify_source(ids))
    files.extend(['results/fields/Case7_profiles.svg','results/fields/Case7_profiles.png'])
    files.extend(f'results/validation-{n:02d}.png' for n in range(1, 22))
    for path in files:
        if str(path).endswith('.svg'):
            ElementTree.parse(path)
    summary = dict(case6_design=design,fine_peak_mass_pct=local_mass,case3_delta_pct=changes,baseline=baseline, probe_id=probe.group(1), cases=records, gates=tabs[6]['rows'],
                   sha256={Path(file).as_posix(): digest(file) for file in files})
    manifest=Path('results/evidence.json')
    if publish:
        manifest.write_text(json.dumps(summary, ensure_ascii=False, indent=2), encoding='utf-8')
    else:
        require(json.loads(read(manifest))==summary,'evidence mismatch (audit is read-only)')
    print('Verified MPH solutions, CSV traces, embedded SI tables and reports for',
          len(records), 'cases.')


if __name__ == '__main__':
    audit(json.loads(read('results/report.json')))
    print('COMSOL VALIDATION PASS')
