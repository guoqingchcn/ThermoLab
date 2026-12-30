using System;
using System.Linq;
using System.Collections.Generic;
using System.Threading;

namespace RefpropQuery
{
    internal sealed class TubeInput
    {
        // Parallel passages, co-current external stream. SI, kPa and kJ/kg.
        // Height=0 denotes a round tube. For rectangular channels Diameter is the clear width.
        internal double Height=0;
        internal bool EntranceAndViscosity=false;
        internal bool SupercriticalStratification=false,ZeroGravity=false;
        internal int Orientation=0;
        internal double Inclination=90; // magnitude in degrees from horizontal
        internal double AxialG {get{return ZeroGravity||Orientation==0?0:
            (Orientation==1?-1:1)*9.80665*Math.Sin(Inclination*Math.PI/180);}}
#if COMSOL_COMPARE
        internal bool CircularReference=false;
#endif
        internal string File="R134A.FLD";
        internal int Tubes=4,Cells=64;
        internal double Diameter=.008,Wall=.0006,Length=10,Roughness=1.5e-6,Metal=385,
            ExternalH=1800,ExternalT=291.15,ExternalFlow=.4,ExternalCp=4180,
            Flow=.04,Pressure=1000,Enthalpy=450;
        internal void Validate()
        {
            if(!(Inclination>=0&&Inclination<=90)||Orientation<0||Orientation>2||Tubes<1||Cells<2||Cells>2000||Roughness<0||Roughness>=Diameter||Height<0||!Number.Valid(Height)||Height>0&&Roughness>=Height||
                !Number.Valid(Roughness)||!Number.Valid(Enthalpy)||
                new[]{Diameter,Wall,Length,Metal,ExternalH,ExternalT,ExternalFlow,ExternalCp,Flow,Pressure}
                .Any(v=>!Number.Valid(v)||v<=0))throw new ArgumentException("请检查几何、流量、压力和分段数（2–2000）。");
        }
    }
    internal sealed class TubeNode
    {
        internal StatePoint State;
        internal double WallDensity=double.NaN,CpBarRatio=double.NaN,RhoWallRatio=double.NaN,
            Richardson=double.NaN,BuoyancyBo=double.NaN,Tpc=double.NaN,Gravity,PropertyTemperature=double.NaN;
        internal double MomentumFactor=1,IntegralBo,EffectiveBo,AreaExcess,ShearGradient;
        internal bool Aiding,Deterioration,Clamped;
        internal double HeatKW,MassFlux,Z,Outer,Wall,Htc,Gradient,Accel,Friction,MassResistance;
    }
    internal sealed class TubeResult
    {
        internal readonly List<TubeNode> Nodes=new List<TubeNode>();
        internal StatePoint Outlet {get{return Nodes.Last().State;}}
        internal double Duty,Drop,UA,MeanH,Residual,RawResidual,ReferenceHead,OuterResidual;
        internal double ReducedDrop {get{return Drop-ReferenceHead;}}
        internal readonly SortedSet<string> Notes=new SortedSet<string>();
    }
    internal sealed class TubeExchangerSolver
    {
        readonly TubeInput s;
        readonly double g,d,dz,area,capacity,resistance;
        readonly double po=64,nuFullyDeveloped=3.66;
        double critical,tc;
        bool mix;
        internal TubeExchangerSolver(TubeInput spec)
        {
            s=spec;s.Validate();
            dz=s.Length/s.Cells;
            double width=s.Diameter;
            bool rect=s.Height>0;
            if(rect
#if COMSOL_COMPARE
                &&!s.CircularReference
#endif
            ){
                double ratio=Math.Min(width,s.Height)/Math.Max(width,s.Height);
                po=96*(1+ratio*(-1.3553+ratio*(1.9467+ratio*(-1.7012+ratio*(.9564-.2537*ratio)))));
                nuFullyDeveloped=7.541*(1+ratio*(-2.610+ratio*(4.970+ratio*(-5.119+ratio*(2.702-.548*ratio)))));
            }
            double cross=rect?width*s.Height:Math.PI*width*width/4;
            double perimeter=rect?2*(width+s.Height):Math.PI*width;
            d=4*cross/perimeter;
            g=s.Flow/(s.Tubes*cross);
            area=perimeter*dz*s.Tubes;
            double od=d+2*s.Wall;
            resistance=rect?s.Wall/s.Metal+perimeter/((perimeter+8*s.Wall)*s.ExternalH):
                d*Math.Log(od/d)/(2*s.Metal)+d/(od*s.ExternalH);
            capacity=s.ExternalFlow*s.ExternalCp;
        }
        static double Re(StatePoint r,double flux)
        {
            if(!(r.Viscosity>0&&r.Conductivity>0&&r.Cp>0&&r.D>0))
                throw new InvalidOperationException("当前相缺少有效的输运物性或热容。");
            return flux*1e6/r.Viscosity;
        }
        double Darcy(double re)
        {
            if(re<2300)return po/re;
            double z=-1.8*Math.Log10(Math.Pow(s.Roughness/(3.7*d),1.11)+6.9/re);
            return 1/(z*z);
        }
        double Gradient(StatePoint a,double flux)
        {
            return Darcy(Re(a,flux*d))*flux*flux/(2*d*a.D);
        }
        double Single(StatePoint a,double flux)
        {
            double re=Re(a,flux*d),pr=a.Cp*a.Viscosity*.001/a.Conductivity;
            double f=Darcy(re)/8;
            double nu=re<2300?nuFullyDeveloped:f*(re-1000)*pr/(1+12.7*Math.Sqrt(f)*(Math.Pow(pr,2.0/3)-1));
            return nu*a.Conductivity/d;
        }
        double CorrectSingle(TubeNode node,ref double h)
        {
            var bulk=node.State;
            double re=Re(bulk,g*d);
            if(re<2300){
                double pr=bulk.Cp*bulk.Viscosity*.001/bulk.Conductivity;
                double gz=re*pr*d/(node.Z+.5*dz);
                h+=.0668*gz/(1+.04*Math.Pow(gz,2.0/3))*bulk.Conductivity/d;
            }
            double entrance=h,ratio=1;
            StatePoint boundary=null;
            bool vapor=bulk.Q>=1;
            if(bulk.P<critical&&((node.Outer<bulk.T)==vapor))
                boundary=RefpropNative.Query(s.File,"PQ",bulk.P,vapor?1:0);
            for(int step=0;step<2;step++){
                double wall=bulk.T+(node.Outer-bulk.T)/(1+h*resistance);
                var state=boundary!=null&&(vapor?wall<=boundary.T:wall>=boundary.T)
                    ?boundary:RefpropNative.Query(s.File,"TP",wall,bulk.P);
                if(state.TwoPhase)state=boundary??RefpropNative.Query(s.File,"PQ",bulk.P,vapor?1:0);
                if(!(state.Viscosity>0))throw new InvalidOperationException("壁面流体黏度无效。");
                ratio=state.Viscosity/bulk.Viscosity;
                h=entrance*Math.Pow(ratio,-.14);
            }
            return Math.Pow(ratio,re<2300 ? .25 : .14);
        }
        // Search at the station pressure, without pressure binning near the critical point.
        double Peak(double pressure)
        {
            double a=.95*tc,b=1.35*tc;
            const double tau=.6180339887498949;
            Func<double,double> cp=t=>RefpropNative.Query(s.File,"TP",t,pressure,false,true).Cp;
            double x=b-tau*(b-a),y=a+tau*(b-a),u=cp(x),v=cp(y);
            while(b-a>1e-5){
                if(u<v){a=x;x=y;u=v;y=a+tau*(b-a);v=cp(y);}
                else{b=y;y=x;v=u;x=b-tau*(b-a);u=cp(x);}
            }
            return (a+b)/2;
        }
        static double Exponent(double tw,double tb,double tpc)
        {
            if(tw<=tpc||tb>=1.2*tpc)return .4;
            return .4+.2*(tw/tpc-1)*Math.Min(1,1-5*(tb/tpc-1));
        }
        // Mixed-convection factors are bounded engineering closures, not universal laws.
        double Mixed(TubeNode n,bool laminar,double rayleigh,ref double shear)
        {
            if(s.ZeroGravity)return 1;
            if(s.Orientation==0)
                return 1+.08*rayleigh/(rayleigh+1e6)*n.Richardson/(.1+n.Richardson);
            n.Aiding=(n.RhoWallRatio>1)==(s.Orientation==1);
            double sign=n.Aiding?1:-1;
            if(laminar){
                double strength=sign*n.Richardson/(.45+n.Richardson);
                shear*=1+.55*strength;
                return 1+.32*strength;
            }
            double bo=n.BuoyancyBo;
            shear*=1+.08*sign*bo/(bo+.00005);
            if(!n.Aiding)return 1+.16*bo/(bo+.00005);
            n.Deterioration=bo>=1.5e-5&&bo<=2e-4;
            if(!n.Deterioration)return 1;
            double phase=Math.Log(bo/1.5e-5)/Math.Log(2e-4/1.5e-5);
            return 1-.32*Math.Pow(Math.Sin(Math.PI*phase),2);
        }
        double Stratified(TubeNode n,ref double h)
        {
            var b=n.State;
            double re=Re(b,g*d),pr=b.Cp*b.Viscosity*.001/b.Conductivity;
            bool lam=re<2300,sc=b.P>critical,vapor=b.Q>=1;
            if(sc)n.Tpc=Peak(b.P);
            StatePoint sat=null;
            if(b.P<critical&&((n.Outer<b.T)==vapor))
                sat=RefpropNative.Query(s.File,"PQ",b.P,vapor?1:0);
            double z=n.Z+.5*dz,baseH=h;
            if(lam){
                double gz=re*pr*d/z;
                baseH+=.0668*gz/(1+.04*Math.Pow(gz,2.0/3))*b.Conductivity/d;
            }else if(sc)baseH*=1+Math.Pow(Math.Min(1,d/z),2.0/3);
            // Bracket the temperature between bulk and external fluid. Close the
            // thermal resistance equation even when the cp peak defeats iteration.
            double lo=Math.Min(b.T,n.Outer),hi=Math.Max(b.T,n.Outer);
            double guess=b.T+(n.Outer-b.T)/(1+baseH*resistance);
            for(int step=0;step<50;step++){
                bool clamp=sat!=null&&(vapor?guess<=sat.T:guess>=sat.T);
                var w=clamp?sat:RefpropNative.Query(s.File,"TP",guess,b.P);
                if(w.TwoPhase&&sat!=null){w=sat;clamp=true;}
                if(w.TwoPhase||!(w.D>0&&w.Viscosity>0&&w.Conductivity>0))
                    throw new InvalidOperationException("壁面物性不可用，请检查相区和边界温度。");
                double dt=w.T-b.T;
                double cp=Math.Abs(dt)>1e-4?(w.H-b.H)/(dt*b.Cp):1;
                if(!(cp>0&&Number.Valid(cp)))throw new InvalidOperationException("壁面焓差积分比热无效。");
                double rho=w.D/b.D,mu=w.Viscosity/b.Viscosity;
                n.WallDensity=w.D;n.RhoWallRatio=rho;n.CpBarRatio=cp;
                double gr=9.80665*Math.Abs(w.D-b.D)*b.D*d*d*d/Math.Pow(b.Viscosity*1e-6,2);
                n.Richardson=gr/(re*re);
                n.BuoyancyBo=gr/(Math.Pow(re,2.7)*Math.Sqrt(pr));
                double shear=Math.Pow(mu,lam ? .25 : .2)*Math.Pow(rho,lam ? .20 : .4);
                // Turbulent mixing reduces the fraction of shear at wall properties.
                if(!lam&&sc)shear=Math.Pow(shear,.28);
                double strat=lam?Math.Pow(mu,-.14)*Math.Pow(cp,.25)*Math.Pow(rho,.15):
                    sc?Math.Pow(mu,-.14)*Math.Pow(rho,.30)*Math.Pow(cp,Exponent(w.T,b.T,n.Tpc)):Math.Pow(mu,-.14);
                if(lam&&sc&&s.Height==0){
                    // Laminar round tube. Axial body force is linear in x=(r/R)^2.
                    // u/U=2(1-x)[1+a(x-1/3)] conserves flow, shifts cup x by a/18.
                    // Match the x coefficient of mu*Laplacian(u)+rho*g=const.
                    double drive=-s.AxialG*(w.D-b.D)*d*b.D/(g*g);
                    // First-order rational saturation at the no-reversal limits.
                    // Film-mean density forcing, trapezoidal over [Tb,Tw].
                    // Viscous development of the first zero-flow radial mode
                    // (first nonzero J2 root for a no-slip tube).
                    const double mode=5.135622301840683;
                    double development=1-Math.Exp(-4*mode*mode*z/(re*d));
                    double linear=.5*drive*re*1.5/128*development;
                    double a=linear/(1+Math.Abs(linear)/(linear>0?3:1.5));
                    double slope=(w.D-b.D)/(2.0/3-a/18);
                    n.AreaExcess=slope*(1.0/6-a/18);
                    n.ShearGradient=-s.AxialG*slope/6;
                    // Leveque entrance scaling with wall velocity gradient.
                    h=baseH*strat*Math.Pow(1+2*a/3,1.0/3);
                    // Integrate the laminar momentum flux with Poiseuille beta.
                    // Density at the wall affects body force, not mass flux.
                    // Log viscosity profile ln(mu/mub) ~ x^m with slope fixed
                    // by Nu at the wall. Hydraulic resistance weight is 2x dx.
                    // Subtract the Poiseuille cup mean 2/[(m+1)(m+2)]
                    // then normalize at x=1. The weighted exponent is 2/(m+3).
                    double exponent=h*d/(4*b.Conductivity);
                    shear=Math.Pow(mu,2/(3+exponent));
                    n.MomentumFactor=4.0/3-2*a/9+8*a*a/135;
                    if(a<0)h=Math.Max(nuFullyDeveloped*b.Conductivity/d,h);
                    n.Aiding=drive>0;
                }else h=baseH*strat*Mixed(n,lam,gr*pr,ref shear);
                double target=b.T+(n.Outer-b.T)/(1+h*resistance);
                if(Math.Abs(target-guess)<1e-7){
                    n.Clamped=clamp;n.PropertyTemperature=w.T;
                    double mean=b.D+w.D;
                    for(int j=1;j<8;j++)mean+=(j%2==0?2:4)*RefpropNative.Query(s.File,"TP",b.T+dt*j/8,b.P,false,true).D;
                    n.IntegralBo=dt==0?0:n.BuoyancyBo*Math.Abs(mean/24-b.D)/Math.Max(1e-16,Math.Abs(w.D-b.D));
                    n.EffectiveBo=s.ZeroGravity?0:n.IntegralBo;
                    return shear;
                }
                if(target>guess)lo=guess;else hi=guess;
                double next=guess+.8*(target-guess);
                guess=step<10&&next>lo&&next<hi?next:(lo+hi)/2;
            }
            throw new InvalidOperationException("壁温残差未收敛，请检查工况。");
        }
        void Risk(TubeResult result)
        {
            var nodes=result.Nodes.Where(n=>!n.State.TwoPhase).ToArray();
            if(nodes.Length==0)return;
            if(nodes.Any(n=>n.Clamped))result.Notes.Add("壁面物性已限制在主体侧饱和边界，跨相段请另行校核。");
            if(s.ZeroGravity)return;
            var r=nodes.OrderByDescending(n=>n.Richardson).First();
            var b=nodes.OrderByDescending(n=>n.BuoyancyBo).First();
            if(r.Richardson<=.05&&b.BuoyancyBo<=1e-5)return;
            string mode=s.Orientation==0?"水平二次流":r.Aiding?"顺浮升力":"逆浮升力";
            var dip=nodes.FirstOrDefault(n=>n.Deterioration);
            result.Notes.Add(string.Format(Number.Inv,
                "浮升力预警 · {0}  Ri_max={1:G5} (z={2:G5} m)  Bo*_max={3:G5} (z={4:G5} m)。{5}",
                mode,r.Richardson,r.Z,b.BuoyancyBo,b.Z,dip==null?"需校核混合对流。":
                "顺浮升力层流化及传热恶化风险，起点 z="+Number.Show(dip.Z,5)+" m。"));
        }
        // Local Lockhart-Martinelli multiplier, C by the two phase Reynolds numbers.
        double Friction(StatePoint r)
        {
            if(!r.TwoPhase)return Gradient(r,g);
            var l=r.Split.L;var v=r.Split.V;
            double gl=g*(1-r.Q),gv=g*r.Q;
            bool lt=Re(l,gl*d)>=2300,vt=Re(v,gv*d)>=2300;
            double c=lt?(vt?20:10):(vt?12:5);
            double fl=Gradient(l,gl),fv=Gradient(v,gv);
            return fl+c*Math.Sqrt(fl*fv)+fv;
        }
        double Htc(TubeNode node)
        {
            var r=node.State;
            if(!r.TwoPhase)return Single(r,g);
            var l=r.Split.L;var v=r.Split.V;
            double x=r.Q,pr=r.P/critical,latent=1000*(v.H-l.H);
            if(!(latent>0&&pr>0&&pr<1))throw new InvalidOperationException("当前两相状态超出关联式范围。");
            double prl=l.Cp*l.Viscosity*.001/l.Conductivity;
            double hLo=.023*Math.Pow(Re(l,g*d),.8)*Math.Pow(prl,.4)*l.Conductivity/d;
            if(node.Outer<r.T){
                double shah=hLo*(Math.Pow(1-x,.8)+3.8*Math.Pow(x,.76)*Math.Pow(1-x,.04)/Math.Pow(pr,.38));
                if(mix){
                    // Silver-Bell-Ghaly: sensible vapor fraction x Cp_v |dT/dh|, at constant pressure.
                    double eps=Math.Min(.002,.45*Math.Min(x,1-x));
                    var a=RefpropNative.Query(s.File,"PQ",r.P,x-eps,false,true);
                    var b=RefpropNative.Query(s.File,"PQ",r.P,x+eps,false,true);
                    node.MassResistance=x*v.Cp*Math.Abs((b.T-a.T)/(b.H-a.H))/Single(v,g*x);
                }
                return 1/(1/shah+node.MassResistance);
            }
            // Gungor-Winterton (1986) + Cooper pool boiling, implicit local heat flux.
            double xtt=Math.Pow((1-x)/x,.9)*Math.Sqrt(v.D/l.D)*Math.Pow(l.Viscosity/v.Viscosity,.1);
            double reL=Re(l,g*(1-x)*d),hl=hLo*Math.Pow(1-x,.8);
            double fr=g*g/(9.80665*d*l.D*l.D),h=hl;
            for(int k=0;k<30;k++){
                double q=Math.Abs(node.Outer-r.T)/(1/h+resistance);
                double e=1+24000*Math.Pow(q/(g*latent),1.16)+1.37*Math.Pow(xtt,-.86);
                double suppress=1/(1+1.15e-6*e*e*Math.Pow(reL,1.17));
                if(fr<.05){e*=Math.Pow(fr,.1-2*fr);suppress*=Math.Sqrt(fr);}
                double pool=55*Math.Pow(pr,.12)*Math.Pow(-Math.Log10(pr),-.55)*Math.Pow(r.M,-.5)*Math.Pow(q,.67);
                double next=e*hl+suppress*pool;
                if(Math.Abs(next-h)<1e-6*next)return next;
                h=next;
            }
            throw new InvalidOperationException("沸腾热流密度未收敛，请检查工况。");
        }
        internal TubeResult Run(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var result=new TubeResult();
            mix=RefpropNative.Describe(s.File).Names.Length>1;
            var bounds=RefpropNative.Limits(s.File);
            critical=bounds.Critical.P;tc=bounds.Critical.T;
            result.Notes.UnionWith(bounds.Notes);
            if(s.Height>0)result.Notes.Add("已启用 Shah-London 矩形截面长宽比层流修正（等温周向壁）。");
            if(d<.003)result.Notes.Add("小通道采用水力直径，需校核受限沸腾和干涸。");
            var r=RefpropNative.TubeState(s.File,s.Pressure,s.Enthalpy);
            double outer=s.ExternalT,outerDelta=0;
            result.ReferenceHead=s.AxialG*r.D*s.Length*.001;
            for(int i=0;i<=s.Cells;i++){
                token.ThrowIfCancellationRequested();
                var node=new TubeNode{MassFlux=g,Z=i*dz,Outer=outer,State=r};
                result.Notes.UnionWith(r.Warnings);
                double h=Htc(node);
                bool layered=s.SupercriticalStratification&&!r.TwoPhase;
                double factor=layered?Stratified(node,ref h):s.EntranceAndViscosity&&!r.TwoPhase?CorrectSingle(node,ref h):1;
                node.Htc=h;
                if(!(h>0&&Number.Valid(h)))throw new InvalidOperationException("局部传热系数无效。");
                double ua=area/(1/h+resistance);
                node.Wall=r.T+(outer-r.T)*ua/(area*h);
                result.Nodes.Add(node);
                if(i==s.Cells){
                    node.Gradient=result.Nodes[i-1].Gradient;
                    break;
                }
                // Exact co-current integration for frozen local heat capacities.
                double inv=1/capacity+(r.TwoPhase?0:1/(1000*s.Flow*r.Cp));
                double q=(outer-r.T)*(1-Math.Exp(-ua*inv))/inv;
                double friction=(Friction(r)*factor+node.ShearGradient)*dz*.001;
                double head=s.AxialG*dz*.001;
                node.Gravity=head*(r.D+node.AreaExcess);
                double loss=friction+node.Gravity,drop=loss;
                StatePoint next=null;
                for(int k=0;k<16;k++){
                    token.ThrowIfCancellationRequested();
                    if(!(r.P>drop))throw new InvalidOperationException("管内压力耗尽，请增大流通面积或减小流量。");
                    next=RefpropNative.TubeState(s.File,r.P-drop,s.Enthalpy+(result.Duty+q*.001)/s.Flow);
                    // Homogeneous momentum flux. Condensation may recover static pressure.
                    node.Gravity=head*(.5*(r.D+next.D)+node.AreaExcess);
                    loss=friction+node.Gravity;
                    double momentum=node.MomentumFactor;
                    double incoming=i==0?(momentum==1?1:4.0/3):result.Nodes[i-1].MomentumFactor;
                    double accel=g*g*(momentum/next.D-incoming/r.D)*.001;
                    if(Math.Abs(loss+accel-drop)<(head==0?1e-7:1e-10))break;
                    if(k==15)throw new InvalidOperationException("动量迭代未收敛，请增加分段数。");
                    drop=loss+accel;
                }
                outerDelta-=q/capacity;
                outer-=q/capacity;
                if((outer-next.T)*(node.Outer-r.T)<0&&Math.Abs(outer-next.T)>.05)
                    throw new InvalidOperationException("微元跨越夹点，请增加分段数或调整工况。");
                node.Friction=friction;node.Accel=drop-loss;node.Gradient=drop/dz;
                node.HeatKW=q*.001;result.Duty+=node.HeatKW;result.UA+=ua;result.MeanH+=h/s.Cells;
                r=next;
            }
            if(s.SupercriticalStratification)Risk(result);
            result.Drop=s.Pressure-r.P;
            double scale=Math.Max(1e-12,Math.Abs(result.Duty));
            double inner=Math.Abs(result.Duty-s.Flow*(r.H-s.Enthalpy));
            result.RawResidual=Math.Max(inner,Math.Abs(result.Duty+capacity*(outer-s.ExternalT)*.001))/scale;
            result.OuterResidual=Math.Abs(result.Duty+capacity*outerDelta*.001)/scale;
            result.Residual=Math.Max(inner/scale,result.OuterResidual);
            return result;
        }
    }

    internal sealed class MapPrediction
    {
        internal double Flow,Power,Isentropic,Volumetric,DensityRatio;
    }
    internal sealed class AhriCompressorMap
    {
        internal readonly double[][] Coeff={new double[10],new double[10]};
        internal readonly double[] R2=new double[2],MaxPercent=new double[2];
        internal readonly List<double[]> Data;
        internal static readonly string[] Terms={"1","Ts","Td","Ts²","Ts Td","Td²","Ts³","Ts² Td","Ts Td²","Td³"};
        static double[] Basis(double x,double y)
        {
            return new[]{1,x,y,x*x,x*y,y*y,x*x*x,x*x*y,x*y*y,y*y*y};
        }
        static double Dot(double[] a,double[] b){return a.Zip(b,(x,y)=>x*y).Sum();}
        internal double Predict(double te,double tc,int target)
        {
            return Dot(Coeff[target],Basis(te,tc));
        }
        internal static Sheet Example()
        {
            // Synthetic scroll surface in °C, kg/s and W. Not manufacturer data.
            var table=new Sheet("T_evap","T_cond","Flow","Power");
            double[] m={.024,.0008,-.0001,9e-6,-2e-6,3e-7,6e-8,-1e-8,2e-9,-8e-10};
            double[] w={370,6,9,-.28,.28,.12,-.004,-.002,.001,.0005};
            for(int x=-20;x<=10;x+=5)for(int y=30;y<=55;y+=5)
                table.Add(x,y,Dot(m,Basis(x,y)),Dot(w,Basis(x,y)));
            return table;
        }
        internal static List<double[]> Parse(IEnumerable<string[]> rows)
        {
            var data=new List<double[]>();int index=0;
            foreach(var row in rows){
                if(row.All(string.IsNullOrWhiteSpace))continue;
                index++;
                double temp;
                if(index==1&&row.Length>=4&&row.Take(4).All(v=>!Number.Try(v,out temp)))continue;
                if(row.Length<4)throw new ArgumentException("需要四列数据，依次为蒸发温度、冷凝温度、流量和功率。");
                var values=row.Take(4).Select(v=>Number.Parse(v,"样本行 "+index.ToString(Number.Inv))).ToArray();
                data.Add(values);
            }
            return data;
        }
        internal AhriCompressorMap(List<double[]> data)
        {
            if(data.Count<10||data.Any(v=>v.Length!=4||v.Any(t=>!Number.Valid(t))||v[0]>=v[1]||v[2]<=0||v[3]<=0))
                throw new ArgumentException("至少需要 10 行有效工况，蒸发温度低于冷凝温度，流量与功率须为正。");
            Data=data;
            int n=data.Count;
            double[,] a=new double[n,12];
            double[] scale=new double[10];
            for(int i=0;i<n;i++){
                double[] b=Basis(data[i][0],data[i][1]);
                for(int j=0;j<10;j++){a[i,j]=b[j];scale[j]+=b[j]*b[j];}
                for(int j=0;j<2;j++)a[i,10+j]=data[i][2+j];
            }
            // Normalize columns, then apply each Householder reflector to both responses.
            for(int j=0;j<10;j++){
                scale[j]=Math.Sqrt(scale[j]);
                if(!(scale[j]>0))throw new ArgumentException("样本矩阵有零列。");
                for(int i=0;i<n;i++)a[i,j]/=scale[j];
            }
            for(int k=0;k<10;k++){
                double norm=0;
                var v=new double[n];
                for(int i=k;i<n;i++){v[i]=a[i,k];norm+=v[i]*v[i];}
                if(!(norm>1e-22))throw new ArgumentException("样本秩不足或病态，请增加独立的蒸发与冷凝温度组合。");
                v[k]+=(v[k]<0?-1:1)*Math.Sqrt(norm);
                double factor=2/Dot(v,v);
                for(int j=k;j<12;j++){
                    double sum=0;
                    for(int i=k;i<n;i++)sum+=v[i]*a[i,j];
                    for(int i=k;i<n;i++)a[i,j]-=factor*v[i]*sum;
                }
            }
            for(int t=0;t<2;t++){
                var c=Coeff[t];
                for(int i=9;i>=0;i--){
                    double rhs=a[i,10+t];
                    for(int j=i+1;j<10;j++)rhs-=a[i,j]*c[j];
                    c[i]=rhs/a[i,i];
                }
                for(int i=0;i<10;i++)c[i]/=scale[i];
                double avg=data.Average(v=>v[t+2]),ss=0,se=0;
                foreach(var row in data){
                    double actual=row[t+2],err=Predict(row[0],row[1],t)-actual;
                    ss+=(actual-avg)*(actual-avg);se+=err*err;
                    MaxPercent[t]=Math.Max(MaxPercent[t],100*Math.Abs(err/actual));
                }
                R2[t]=ss>0?1-se/ss:double.NaN;
            }
        }
        internal Sheet Coefficients()
        {
            var table=new Sheet("系数","基函数 (°C)","Flow (kg/s)","Power (W)");
            for(int i=0;i<10;i++)table.Add("c"+i.ToString(Number.Inv),Terms[i],Coeff[0][i],Coeff[1][i]);
            return table;
        }
        internal MapPrediction Simulate(string file,double te,double tc,double rated,double actual,double cc,double rpm)
        {
            if(!(tc>te&&rated>=0&&actual>=0&&cc>0&&rpm>0))throw new ArgumentException("请检查温度、过热度、排量及转速。");
            var dew=RefpropNative.Query(file,"TQ",te+273.15,1,false,true);
            var high=RefpropNative.Query(file,"TQ",tc+273.15,1,false,true);
            Func<double,StatePoint> suction=sh=>sh==0?dew:RefpropNative.Query(file,"TP",dew.T+sh,dew.P,false,true);
            var a=suction(actual);
            double ratio=a.D/suction(rated).D;
            double m=Predict(te,tc,0)*ratio,w=Predict(te,tc,1);
            var ideal=RefpropNative.Query(file,"PS",high.P,a.S,false,true);
            if(!(m>0&&w>0&&ideal.H>a.H))throw new ArgumentException("预测值无效，请检查样本工作范围。");
            return new MapPrediction{Flow=m,Power=w,DensityRatio=ratio,
                Isentropic=m*(ideal.H-a.H)*1000/w,Volumetric=m/(a.D*cc*1e-6*rpm/60)};
        }
    }
}
