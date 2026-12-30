"""Run with uv run --with CoolProp --with tespy --with scipy python tools/gen_benchmarks.py"""
import json
import math
import os
import platform
from importlib.metadata import version
from pathlib import Path
from types import SimpleNamespace

import CoolProp.CoolProp as CP
from CoolProp.HumidAirProp import HAPropsSI
from scipy.constants import g
from scipy.optimize import brentq, minimize_scalar
from tespy.components import Source, Sink, Compressor, SimpleHeatExchanger, Valve
from tespy.connections import Connection
from tespy.networks import Network

CP.set_config_string(CP.ALTERNATIVE_REFPROP_PATH,
                     os.environ.get('RPPREFIX', r'D:\Program Files (x86)\REFPROP'))
ROOT = Path(__file__).resolve().parents[1]
POINTS = {
    'Water': [(298.15, 101.325), (420, 1500), (520, 300)],
    'R134a': [(280, 900), (310, 350), (350, 1600)],
    'CO2': [(260, 3500), (290, 2000), (307, 8000), (308, 8000), (315, 9500)],
    'R32': [(275, 1300), (315, 850)],
    'Propane': [(270, 900), (330, 500)],
    'R410A': [(278, 1600), (320, 500)],
    'R407C': [(275, 1400), (320, 500)],
}


def points():
    for name, cases in POINTS.items():
        blend = name in ('R410A', 'R407C')
        for t, p in cases:
            # A homogeneous state has no interface. Use a separate bubble flash.
            sat = 5000 if name == 'CO2' and p > 7377 else p
            row = dict(file=name.upper()+('.MIX' if blend else '.FLD'), T=t, P=p, sigmaP=sat)
            for backend in ('REFPROP', 'HEOS'):
                fluid = name + ('.MIX' if blend and backend == 'REFPROP' else '')
                a = CP.AbstractState(backend, fluid)
                a.update(CP.PT_INPUTS, p*1000, t)
                data = dict(fluid=backend+'::'+fluid, z=a.get_mole_fractions(),
                            T=a.T(), P=a.p()/1000, D=a.rhomass(), H=a.hmass()/1000,
                            S=a.smass()/1000, Cp=a.cpmass()/1000, Cv=a.cvmass()/1000,
                            W=a.speed_sound(), mu=a.viscosity()*1e6, k=a.conductivity(),
                            JT=1000*a.first_partial_deriv(CP.iT, CP.iP, CP.iHmass),
                            KappaT=1000*a.isothermal_compressibility(),
                            Beta=a.isobaric_expansion_coefficient())
                if blend and backend == 'HEOS':
                    # Real mixture for thermodynamics. HEOS mixture transport
                    # may be undefined for dense liquids, use the named
                    # pseudo-pure fluid for transport and interface only.
                    components = 'R32&R125' if name == 'R410A' else 'R32&R125&R134a'
                    mix = CP.AbstractState('HEOS', components)
                    mix.set_mole_fractions(row['REFPROP']['z'])
                    mix.update(CP.PT_INPUTS, p*1000, t)
                    data.update(fluid='HEOS::'+components, transportFluid='HEOS::'+name,
                                z=mix.get_mole_fractions(), T=mix.T(), P=mix.p()/1000,
                                D=mix.rhomass(), H=mix.hmass()/1000, S=mix.smass()/1000,
                                Cp=mix.cpmass()/1000, Cv=mix.cvmass()/1000, W=mix.speed_sound(),
                                JT=1000*mix.first_partial_deriv(CP.iT, CP.iP, CP.iHmass),
                                KappaT=1000*mix.isothermal_compressibility(),
                                Beta=mix.isobaric_expansion_coefficient())
                a.update(CP.PQ_INPUTS, sat*1000, 0.)
                data.update(sigma=a.surface_tension(), sigmaT=a.T())
                row[backend] = data
            yield row


def air():
    for t, rh in [(-15, .45), (-10, .8), (-5, .65), (0, .9), (5, .6),
                  (10, .75), (15, .85), (20, .5), (25, .65), (30, .4), (35, .3), (40, .25)]:
        def prop(key):
            return HAPropsSI(key, 'T', 273.15+t, 'P', 101325., 'R', rh)
        yield dict(dryC=t, RH=rh, P=101.325, T_dew=prop('D'), W=prop('W'),
                   Hda=prop('Hda')/1000, rho_da=1/prop('Vda'))


def network(fluid, start, pressure, flow, end, simple):
    """Independent HEOS network. Close standard/gas loops across a cut at suction.
    For IHX and flash networks verify each compression leg with prescribed inlet."""
    n = Network(iterinfo=False)
    c = Compressor('compressor')
    c.set_attr(eta_s=.75)
    chain = [Source('inlet'), c]
    if simple:
        cooler, valve, evap = SimpleHeatExchanger('cooler'), Valve('valve'), SimpleHeatExchanger('evap')
        cooler.set_attr(pr=1)
        evap.set_attr(pr=1, Q=10000)
        chain += [cooler, valve, evap]
    chain += [Sink('outlet')]
    links = [Connection(i, 'out1', j, 'in1') for i, j in zip(chain, chain[1:])]
    n.add_conns(*links)
    links[0].set_attr(fluid={fluid: 1}, p=start.p, h=start.h)
    links[1].set_attr(p=pressure)
    if simple:
        links[2].set_attr(T=end.t)
        links[-1].set_attr(p=start.p, h=start.h)
    else:
        links[0].set_attr(m=flow)
    n.solve('design')
    if not n.converged or abs(links[0].m.val_SI/flow-1) > 1e-5:
        raise RuntimeError('TESPy mass balance failed')
    return dict(power=c.P.val_SI/1000, flow=links[0].m.val_SI, T=links[1].T.val_SI)


def cycle(name, kind, backend, high=None, check=False):
    # SI internally. Equipment losses via entropy generation, with finite
    # secondary-stream capacities. Reference h0,s0 cancel for each balance.
    a = CP.AbstractState(backend, name)
    def state(pair, x, y):
        a.update(pair, float(x), float(y))
        return SimpleNamespace(t=a.T(), p=a.p(), h=a.hmass(), s=a.smass())

    def ph(p, h):
        return state(CP.HmassP_INPUTS, h, p)

    def compress(inlet, p):
        iso = state(CP.PSmass_INPUTS, p, inlet.s)
        return ph(p, inlet.h+(iso.h-inlet.h)/.75)

    evi, ihx, gas = kind == 'flash', kind == 'ihx', kind.startswith('gas')
    te, tc = (248.15, 318.15) if evi else (273.15, 313.15)
    low = state(CP.QT_INPUTS, 1, te).p
    if not gas:
        high = state(CP.QT_INPUTS, 0, tc).p
    one = suction = state(CP.PT_INPUTS, low, te+5)
    three = liquid = state(CP.PT_INPUTS, high, 308.15 if gas else tc-5)
    ratio = 0.
    if evi:
        mid = math.sqrt(high*low)
        liquid = state(CP.PQ_INPUTS, mid, 0)
        vapor = state(CP.PQ_INPUTS, mid, 1)
        throttle = ph(mid, three.h)
        ratio = (three.h-liquid.h)/(vapor.h-liquid.h)
    if ihx:
        dh = .6*min(state(CP.PT_INPUTS, low, three.t).h-one.h,
                    three.h-state(CP.PT_INPUTS, high, one.t).h)
        suction, liquid = ph(low, one.h+dh), ph(high, three.h-dh)
    four = ph(low, liquid.h)
    m = 10000/(one.h-four.h)
    flow = m/(1-ratio)
    j = flow-m
    legs = []
    entropy = {}
    if evi:
        first = compress(one, mid)
        mix = ph(mid, (m*first.h+j*vapor.h)/flow)
        two = compress(mix, high)
        legs = [(one, mid, m), (mix, high, flow)]
        entropy.update({'一级压缩': m*(first.s-one.s), '二级压缩': flow*(two.s-mix.s),
                        '补气混合': flow*mix.s-m*first.s-j*vapor.s,
                        '中压节流': flow*(throttle.s-three.s),
                        '闪蒸分离': m*liquid.s+j*vapor.s-flow*throttle.s})
    else:
        two = compress(suction, high)
        legs = [(suction, high, m)]
        entropy['压缩机'] = m*(two.s-suction.s)
        if ihx:
            entropy['内回热器'] = m*(suction.s+liquid.s-one.s-three.s)
    hot = flow*(two.h-three.h)
    work = hot-10000
    t0 = 298.15
    entropy['驱动电机'] = work*(1/.92-1)/t0
    entropy['二次节流' if evi else '膨胀阀'] = m*(four.s-liquid.s)
    entropy['蒸发器'] = m*(one.s-four.s)+2100*math.log1p(-10000/(2100*(te+12)))
    entropy['气体冷却器' if gas else '冷凝器'] = flow*(three.s-two.s)+2800*math.log1p(hot/(2800*t0))
    parts = {k: v*t0/1000 for k, v in entropy.items()}
    result = dict(high=high/1000, main=m, flow=flow, injection=j, COP=9200/work,
                  discharge=two.t, parts=parts, destroyed=sum(parts.values()))
    if check:
        nets = [network(name, u, p, f, three, not (ihx or evi)) for u, p, f in legs]
        cop = 9.2/sum(n['power'] for n in nets)
        if abs(cop/result['COP']-1) > 1e-5 or abs(nets[-1]['T']-two.t) > .001:
            raise RuntimeError('TESPy compressor mismatch')
        result.update(tespy=nets, tespyCOP=cop)
    return result


def cycles():
    for fluid, kind in [('R134a', 'single'), ('R32', 'single'), ('R134a', 'ihx'),
                        ('R32', 'flash'), ('CO2', 'gas'), ('CO2', 'gas_opt')]:
        row = dict(file=fluid.upper()+'.FLD', kind=kind, evap=-25 if kind=='flash' else 0,
                   cond=45 if kind=='flash' else 40, effect=.6 if kind=='ihx' else 0)
        for backend in ('REFPROP', 'HEOS'):
            high = 9500000
            if kind == 'gas_opt':
                opt = minimize_scalar(lambda p: -cycle(fluid, kind, backend, p)['COP'],
                                      bounds=(7.5e6, 16e6), method='bounded', options={'xatol': .1})
                if not opt.success:
                    raise RuntimeError(opt.message)
                high = opt.x
            row[backend] = cycle(fluid, kind, backend, high, backend=='HEOS')
        yield row


def tubes():
    # SI except molar mass (g/mol). Haaland Darcy friction, horizontal tubes.
    for i in range(12):
        x = [.07, .23, .48, .79][i%4]
        d = [.006, .008, .012][i//4]
        G = [180, 300, 520][i//4]+15*(i%4)
        l, v = 1180-15*i, 15+2*i
        mu, nu, cp, k = .00019-i*4e-6, .000011+i*2e-7, 1410+8*i, .084-.001*i
        pr, latent, sigma, M = .09+.025*i, 200000-3000*i, .011-.0004*i, 102.03
        rough, wall, metal, ext, dt = 1.5e-6, .0006, 385, 1800, 5+i*.5
        row = dict(x=x, d=d, G=G, l=l, v=v, muL=mu, muV=nu, cp=cp, k=k, reduced=pr,
                   latent=latent, sigma=sigma, M=M, rough=rough, wall=wall, metal=metal,
                   ext=ext, dt=dt)
        def darcy(re):
            if re < 2300:
                return 64/re
            return (-1.8*math.log10(6.9/re+(rough/d/3.7)**1.11))**-2
        re, Pr = G*d/mu, cp*mu/k
        f = darcy(re)/8
        row['Gnielinski'] = k/d*f*(re-1000)*Pr/(1+12.7*math.sqrt(f)*(Pr**(2/3)-1))
        rel, rev = re*(1-x), G*x*d/nu
        hl = .023*k/d*rel**.8*Pr**.4
        # Shah (1979), expressed through the correlating parameter Z.
        Z = ((1-x)/x)**.8*pr**.4
        row['Shah'] = hl*(1+3.8/Z**.95)
        # Gungor & Winterton (1986), DOI 10.1016/0017-9310(86)90205-X.
        # Solve for heat flux directly instead of fixed-point iteration on h.
        resistance = d/2/metal*math.log1p(2*wall/d)+d/(d+2*wall)/ext
        xtt = ((1-x)/x)**.9*(v/l)**.5*(mu/nu)**.1
        Fr = (G/l)**2/(g*d)
        def boiling(q):
            E = 1+24000*(q/G/latent)**1.16+1.37/xtt**.86
            S = 1/(1+1.15e-6*E**2*rel**1.17)
            if Fr < .05:
                E *= Fr**(.1-2*Fr)
                S *= Fr**.5
            return E*hl+S*55*pr**.12*(-math.log10(pr))**(-.55)*q**.67/math.sqrt(M)
        q = brentq(lambda q: q*(resistance+1/boiling(q))-dt, 0, dt/resistance)
        row['GungorWinterton'] = boiling(q)
        # Lockhart-Martinelli, Chisholm multiplier in liquid coordinates.
        dl = darcy(rel)*(G*(1-x))**2/(2*d*l)
        dv = darcy(rev)*(G*x)**2/(2*d*v)
        X = math.sqrt(dl/dv)
        C = {(False, False): 5, (False, True): 12, (True, False): 10, (True, True): 20}
        row['LockhartMartinelli'] = dl*(1+C[rel>=2300, rev>=2300]/X+1/X**2)
        row['Zivi'] = 1/(1+(1-x)/x*(v/l)**(2/3))
        # Rouhani-Axelsson (1970), flux-dependent distribution parameter.
        jv, jl = G*x/v, G*(1-x)/l
        drift = 1.18*(1-x)*(g*sigma*(l-v))**.25/math.sqrt(l)
        row['RouhaniAxelsson'] = jv/((1+.2*(1-x)/Fr**.25)*(jv+jl)+drift)
        yield row


def plate_cases():
    """First boiling cell, co-current inlet. SI throughout. Solve flux by bracketing."""
    fluid = 'HEOS::R134a'
    gap, phi, beta = .002, 1.17, math.pi/3
    dh = 2*gap/phi
    area = 13*.08*.12*phi/48
    cap = .35*4180
    def film(G, mu, k, cp):
        re = G*dh/mu
        f0 = 64/re if re < 2000 else (1.8*math.log(re)-1.5)**-2
        f1 = 597/re+3.85 if re < 2000 else 39/re**.289
        c = math.cos(beta)
        drag = (c/math.sqrt(.18*math.tan(beta)+.36*math.sin(beta)+f0/c)
                +(1-c)/math.sqrt(3.8*f1))**-2
        return .122*k/dh*(mu*cp/k)**(1/3)*(drag*re**2*math.sin(2*beta))**.374
    other = .0004/16.2+1/film(.35/(7*.08*gap), .001, .6, 4180)
    for p, x, ext in [(280, .12, 15), (350, .25, 22), (450, .42, 29)]:
        def sat(key, q=0):
            return CP.PropsSI(key, 'P', p*1000, 'Q', q, fluid)
        pr = p*1000/CP.PropsSI('pcrit', fluid)
        mol = CP.PropsSI('molar_mass', fluid)*1000
        dt = ext+273.15-sat('T')
        geq = .055/(7*.08*gap)*(1-x+x*math.sqrt(sat('D')/sat('D', 1)))
        conv = film(geq, sat('V'), sat('L'), sat('C'))
        def cooper(q):
            return 55*pr**.12*(-math.log10(pr))**(-.55)*q**.67/mol**.5
        def residual(q):
            ua = area/(other+1/math.hypot(conv, cooper(q)))
            return q+dt*cap/area*math.expm1(-ua/cap)
        flux = brentq(residual, 0, dt/other)
        yield dict(P=p, x=x, external=ext, flux=flux, cooper=cooper(flux),
                   film=math.hypot(conv, cooper(flux)), reduced=pr, M=mol)


def coil_cases():
    """HEOS refrigerant, real humid air, implicit surface balance, 60 sections."""
    fluid = 'HEOS::R134a'
    pref = CP.PropsSI('P','T',280.15,'Q',1,fluid)
    href = CP.PropsSI('H','T',285.15,'P',pref,fluid)
    ua, ur = 52*18/60000, 650*1.7/60000
    def fin(f):
        z = .75*math.sqrt(f)
        return .1+.9*math.tanh(z)/z
    for rh, p in [(.50,101325.), (.60,101325.), (.80,97000.)]:
        def ha(key, t, w=None):
            return HAPropsSI(key,'T',t+273.15,'P',p,'R' if w is None else 'W',
                             1. if w is None else w)
        def hs(t):
            return ha('Hda',t)/1000
        t = 27.
        w0 = w = HAPropsSI('W','T',300.15,'P',p,'R',rh)
        m = 1100/3600/ha('Vda',t,w)
        h0 = ha('Hda',t,w)/1000
        drain = duty = 0.
        for _ in range(60):
            tr = CP.PropsSI('T','H',href-duty*1000/.055,'P',pref,fluid)-273.15
            h = ha('Hda',t,w)/1000
            cp = ha('C',t,w)/1000
            td = ha('D',t,w)-273.15
            ntu = 1/(1/(ua*fin(1))+1/ur)/(m*cp)
            tn, wn = tr+(t-tr)*math.exp(-ntu), w
            ts = tr+m*cp*(t-tn)/ur
            if ts < td:
                hr = hs(tr)
                def surface(z):
                    cs = (hs(z+.01)-hs(z-.01))/.02
                    eta = fin(cs/(cp*.90))
                    ga = ua*eta/(cp*.90)
                    slope = (hs(z)-hr)/(z-tr) if z-tr>1e-6 else cs
                    gm = 1/(1/ga+slope/ur)
                    dh = -(h-hr)*math.expm1(-gm/m)
                    return hs(z)-h-dh/math.expm1(-ga/m), eta, dh
                ts = brentq(lambda z: surface(z)[0],tr,td) if surface(td)[0]>0 else td
                _, eta, dh = surface(ts)
                tn = ts+(t-ts)*math.exp(-ua*eta/(m*cp))
                hn = h-dh
                if hn > hs(tn):
                    tn = brentq(lambda z: hs(z)-hn,tr,t)
                    wn = ha('W',tn)
                else:
                    wn = HAPropsSI('W','T',tn+273.15,'P',p,'Hda',hn*1000)
                    if wn>w:
                        wn = w
                        tn = brentq(lambda z: ha('Hda',z,w)/1000-hn,tr,t)
            drain += m*(w-wn)*4.186*ts
            t,w = tn,wn
            duty = m*(h0-ha('Hda',t,w)/1000)-drain
        yield dict(RH=rh*100,P=p/1000,airMass=m,omegaIn=w0,omegaOut=w,dryOut=t,
                   drainKW=drain,condensate=3600*m*(w0-w),duty=duty)


def net_cases():
    """TESPy closed refrigerant circuits checked against independent HEOS balances."""
    from tespy.components import CycleCloser, Splitter, Merge
    from scipy.optimize import root
    fluid = 'R134a'
    for dual in (True, False):
        te, tc = (253.15,313.15) if dual else (273.15,333.15)
        def prop(key, a, x, b, y):
            return CP.PropsSI(key,a,x,b,y,'HEOS::'+fluid)
        lo = prop('P','T',te,'Q',1)
        hi = prop('P','T',tc,'Q',0)
        mid = prop('P','T',275.15,'Q',1)
        hl = prop('H','T',tc-5,'P',hi)
        hc = prop('H','T',te+5,'P',lo)
        hw = prop('H','T',280.15,'P',mid)
        loads = [4000,3000] if dual else [10000]
        dh = [hw-hl,hc-hl] if dual else [hc-hl]
        sol = root(lambda m: m*dh-loads,[.03]*len(loads))
        if not sol.success:
            raise ValueError(sol.message)
        mass = float(sum(sol.x))
        hsuc = hl+sum(loads)/mass
        ssuc = prop('S','P',lo,'H',hsuc)
        hdis = hsuc+(prop('H','P',hi,'S',ssuc)-hsuc)/.75
        work = mass*(hdis-hsuc)
        n = Network(iterinfo=False)
        def link(a,b,out=1,into=1,**spec):
            c = Connection(a,'out'+str(out),b,'in'+str(into))
            n.add_conns(c)
            c.set_attr(**spec)
            return c
        def hx(label, **kw):
            return SimpleHeatExchanger(label,pr=1,**kw)
        cut = CycleCloser('closure')
        comp = Compressor('compressor',eta_s=.75)
        cond = hx('main condenser')
        valve = Valve('cold valve')
        evap = hx('cold evaporator',Q=loads[-1])
        suction = link(cut,comp,fluid={fluid:1},p=lo,h0=hsuc)
        if dual:
            discharge = link(comp,cond,p=hi)
            split,merge = Splitter('split',num_out=2),Merge('merge',num_in=2)
            link(cond,split,T=tc-5)
            warm,reg = Valve('warm valve'),Valve('regulator')
            wx = hx('warm evaporator',Q=loads[0])
            link(split,warm)
            link(warm,wx,p=mid)
            branch = link(wx,reg,T=280.15)
            link(reg,merge)
            link(split,valve,out=2)
            link(evap,merge,into=2,T=te+5)
            link(merge,cut)
        else:
            recovery = hx('heat recovery',Q=-1850)
            discharge = link(comp,recovery,p=hi)
            branch = link(recovery,cond)
            link(cond,valve,T=tc-5)
            link(evap,cut,T=te+5)
        link(valve,evap)
        n.solve('design')
        if not n.converged or abs(comp.P.val_SI/work-1)>1e-5 or abs(suction.m.val_SI/mass-1)>1e-5:
            raise RuntimeError('TESPy vs HEOS/SciPy network mismatch')
        yield dict(template=1 if dual else 2, file='R134A.FLD', flow=suction.m.val_SI,
                   branchFlow=branch.m.val_SI, branchH=branch.h.val_SI/1000,
                   work=comp.P.val_SI/1000, discharge=discharge.T.val_SI,
                   COP=sum(loads)/comp.P.val_SI, mainHeat=-cond.Q.val_SI/1000,
                   scipyWork=work/1000, scipyFlow=mass)


if __name__ == '__main__':
    versions = {k: version(k) for k in ('CoolProp', 'tespy', 'scipy')}
    versions.update(Python=platform.python_version(), REFPROP=CP.get_global_param_string('REFPROP_version'))
    data = dict(versions=versions, units='K, kPa, kg/m3, kJ/kg, kJ/(kg K), m/s, uPa s, W/(m K), N/m, K/kPa, 1/kPa, 1/K, kg/s, kW. Tubes SI except M in g/mol.',
                cycleInputs=dict(T0=298.15, P0=101.325, capacity=10, SH=5, SC=5, efficiency=.75,
                                 drive=.92, outlet=35, sourceAboveEvap=12, sink=25, CE=2.1, CC=2.8),
                points=list(points()), air=list(air()), cycles=list(cycles()), tubes=list(tubes()),
                plates=list(plate_cases()), wetCoils=list(coil_cases()), networks=list(net_cases()))
    dest = ROOT/'benchmarks'/'benchmarks.json'
    dest.parent.mkdir(exist_ok=True)
    dest.write_text(json.dumps(data, indent=2, ensure_ascii=False, allow_nan=False)+'\n', encoding='utf-8')
    print(dest, versions)
