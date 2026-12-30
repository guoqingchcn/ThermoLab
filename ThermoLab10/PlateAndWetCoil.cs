using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace RefpropQuery
{
    internal sealed class PlateSpec
    {
        // Lengths in m, viscosity in Pa s, secondary cp in J/(kg K), inlet in °C.
        internal string File="R134A.FLD";
        internal int Plates=15,Cells=48;
        internal bool Counter=true,ZeroGravity=false;
        internal double Inclination=0; // signed, positive upwards on refrigerant side
        internal double Width=.08,Length=.12,Gap=.002,Beta=60,Phi=1.17,Wall=.0004,Metal=16.2,
            Pressure=350,Enthalpy=250,Flow=.055,ExternalT=22,ExternalFlow=.35,ExternalCp=4180,
            ExternalMu=.001,ExternalK=.6,ExternalDensity=998;
    }
    internal sealed class PlateCell
    {
        internal StatePoint State;
        internal double Z,External,Flux,Htc,U,Friction,Accel,Gravity,Drop;
    }
    internal sealed class PlateResult
    {
        internal List<PlateCell> Cells=new List<PlateCell>();
        internal StatePoint Outlet;
        internal double Area,MeanU,MeanH,Duty,Drop,ExternalDrop,ExternalOut;
    }
    internal static class PlateExchangerSolver
    {
        // Martin (VDI), Darcy convention. Assume wall and bulk viscosities equal.
        static double Martin(double re,double beta)
        {
            double a=re<2000?64/re:1/Math.Pow(1.8*Math.Log(re)-1.5,2);
            double b=re<2000?597/re+3.85:39/Math.Pow(re,.289);
            double c=Math.Cos(beta);
            return Math.Pow(c/Math.Sqrt(.18*Math.Tan(beta)+.36*Math.Sin(beta)+a/c)
                +(1-c)/Math.Sqrt(3.8*b),-2);
        }
        static double Film(double re,double pr,double k,double dh,double beta)
        {
            return .122*k/dh*Math.Pow(pr,1.0/3)*Math.Pow(Martin(re,beta)*re*re*Math.Sin(2*beta),.374);
        }
        // Equivalent mass flux for the liquid reference channel. Longo j for
        // condensation, Cooper with a convective asymptote for evaporation.
        internal static double Cooper(double reduced,double molarMass,double flux){
            return 55*Math.Pow(reduced,.12)*Math.Pow(-Math.Log10(reduced),-.55)*Math.Pow(flux,.67)/Math.Sqrt(molarMass);
        }
        static double Refrigerant(PlateSpec s,StatePoint r,double g,double dh,double beta,double critical,
            bool blend,double dt,double resistance,out double gradient)
        {
            var l=r.TwoPhase?r.Split.L:r;
            if(!(l.Cp>0 && l.Conductivity>0 && l.Viscosity>0 && l.D>0))
                throw new InvalidOperationException("无有效的局部输运物性。");
            double geq=r.TwoPhase?g*(1-r.Q+r.Q*Math.Sqrt(l.D/r.Split.V.D)):g;
            double re=geq*dh*1e6/l.Viscosity,pr=l.Cp*l.Viscosity*.001/l.Conductivity;
            gradient=Martin(re,beta)*geq*geq/(2*l.D*dh);
            double conv=Film(re,pr,l.Conductivity,dh,beta);
            if(!r.TwoPhase)return conv;
            if(dt<=0)return (60+.012*Math.Max(0,re-1750))*l.Conductivity*Math.Pow(pr,1.0/3)/dh;
            double reduced=r.P/critical;
            if(!(reduced>0 && reduced<1))throw new InvalidOperationException("Cooper 关联式要求亚临界压力。");
            double factor=Cooper(reduced,r.M,1);
            // Local equilibrium glide: add the vapour-side mass transfer
            // resistance from the slope of the isobaric T(h) curve.
            double massResistance=0;
            if(blend){
                double q1=Math.Max(0,r.Q-.005),q2=Math.Min(1,r.Q+.005);
                var a=RefpropNative.Query(s.File,"PQ",r.P,q1,false,true);
                var b=RefpropNative.Query(s.File,"PQ",r.P,q2,false,true);
                var v=r.Split.V;
                double hv=Film(g*dh*1e6/v.Viscosity,v.Cp*v.Viscosity*.001/v.Conductivity,v.Conductivity,dh,beta);
                massResistance=r.Q*v.Cp*Math.Abs((b.T-a.T)/(b.H-a.H))/hv;
            }
            double extra=resistance+massResistance;
            double area=(s.Plates-2)*s.Width*s.Length*s.Phi/s.Cells;
            double capacity=s.ExternalFlow*s.ExternalCp;
            double flux=Heat(dt,area/extra,capacity,double.PositiveInfinity,s.Counter)/area;
            // Newton corrections use the same finite-area effectiveness as the
            // energy step. The frozen two-phase heat capacity is infinite.
            for(int i=0;i<3;i++){
                double nb=factor*Math.Pow(flux,.67);
                double h=Math.Sqrt(nb*nb+conv*conv);
                double u=1/(extra+1/h);
                double predicted=Heat(dt,u*area,capacity,double.PositiveInfinity,s.Counter)/area;
                double slope=dt*Math.Exp(-u*area/capacity)*u*u*.67*nb*nb/(h*h*h*flux);
                if(!(slope<1 && flux>0))break;
                flux-=(flux-predicted)/(1-slope);
            }
            return 1/(1/Math.Sqrt(conv*conv+Math.Pow(factor*Math.Pow(flux,.67),2))+
                massResistance);
        }
        static double ExternalFilm(PlateSpec s,double dh,double beta)
        {
            double g=s.ExternalFlow/((s.Plates-1)/2*s.Width*s.Gap);
            return Film(g*dh/s.ExternalMu,s.ExternalCp*s.ExternalMu/s.ExternalK,s.ExternalK,dh,beta);
        }
        static double Heat(double dt,double ua,double ca,double cb,bool counter)
        {
            double min=Math.Min(ca,cb),ratio=min/Math.Max(ca,cb),ntu=ua/min;
            if(counter && Math.Abs(1-ratio)<1e-7)return dt*min*ntu/(1+ntu);
            if(ntu<1e-9)return dt*ua;
            double z=Math.Exp(-ntu*(counter?1-ratio:1+ratio));
            return dt*min*(1-z)/(counter?1-ratio*z:1+ratio);
        }
        internal static PlateResult Run(PlateSpec s,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if(!(Math.Abs(s.Inclination)<=90)||s.Plates<3 || s.Cells<4 || s.Cells>2000 || !(s.Beta>=30 && s.Beta<=65 && s.Phi>=1) ||
                !Number.Valid(s.ExternalT) || !Number.Valid(s.Enthalpy) ||
                new[]{s.Width,s.Length,s.Gap,s.Phi,s.Wall,s.Metal,s.Pressure,s.Flow,s.ExternalFlow,
                s.ExternalCp,s.ExternalMu,s.ExternalK,s.ExternalDensity}.Any(v=>!Number.Valid(v)||v<=0))
                throw new ArgumentException("请核对板片数、几何、β (30–65°)、流量和微元数 (4–2000)。");
            int n=s.Cells;
            double area=(s.Plates-2)*s.Width*s.Length*s.Phi,dz=s.Length/n,dh=2*s.Gap/s.Phi;
            double beta=s.Beta*Math.PI/180,g=s.Flow/((s.Plates/2)*s.Width*s.Gap);
            double ge=s.ExternalFlow/(((s.Plates-1)/2)*s.Width*s.Gap);
            double resistance=s.Wall/s.Metal+1/ExternalFilm(s,dh,beta),cap=s.ExternalFlow*s.ExternalCp;
            double pc=RefpropNative.Limits(s.File).Critical.P;
            bool mix=RefpropNative.Describe(s.File).Names.Length>1;
            double head=s.ZeroGravity?0:9.80665*Math.Sin(s.Inclination*Math.PI/180)*dz*.001;
            var inlet=RefpropNative.TubeState(s.File,s.Pressure,s.Enthalpy);
            var profile=Enumerable.Repeat(s.ExternalT,n+1).ToArray();
            // For counterflow, march refrigerant forward and enforce the
            // secondary inlet boundary by a backward energy sweep.
            for(int pass=0;pass<100;pass++){
                var result=new PlateResult{Area=area,ExternalDrop=Martin(ge*dh/s.ExternalMu,beta)*
                    ge*ge*s.Length/(2000*s.ExternalDensity*dh)+(s.Counter?-1:1)*head*n*s.ExternalDensity};
                var r=inlet;
                var q=new double[n];
                for(int i=0;i<n;i++){
                    token.ThrowIfCancellationRequested();
                    double ext=profile[s.Counter?i+1:i],dt=ext-(r.T-273.15),gradient;
                    double h=Refrigerant(s,r,g,dh,beta,pc,mix,dt,resistance,out gradient);
                    double u=1/(resistance+1/h);
                    if(!(u>0 && Number.Valid(u)))throw new InvalidOperationException("板换局部传热系数无效。");
                    double cr=r.TwoPhase?double.PositiveInfinity:1000*s.Flow*r.Cp;
                    q[i]=Heat(dt,u*area/n,cap,cr,s.Counter);
                    result.Duty+=q[i]*.001;
                    double friction=gradient*dz*.001,drop=friction,accel=0,gravity=0;
                    StatePoint next=null;
                    for(int j=0;j<18;j++){
                        if(!(r.P>drop))throw new InvalidOperationException("制冷剂侧压降过大，请增加流通截面。");
                        next=RefpropNative.TubeState(s.File,r.P-drop,s.Enthalpy+result.Duty/s.Flow);
                        accel=.001*g*g*(1/next.D-1/r.D);
                        gravity=head*.5*(r.D+next.D);
                        if(Math.Abs(drop-friction-accel-gravity)<1e-9)break;
                        if(j==17)throw new InvalidOperationException("板换动量未收敛，请增加微元数。");
                        drop=friction+accel+gravity;
                    }
                    if(!s.Counter)profile[i+1]=ext-q[i]/cap;
                    result.Cells.Add(new PlateCell{Z=(i+1)*dz,State=next,External=profile[i+1],Flux=q[i]*n/area,
                        Htc=h,U=u,Friction=friction,Gravity=gravity,Accel=accel,Drop=s.Pressure-next.P});
                    result.MeanU+=u/n;result.MeanH+=h/n;r=next;
                }
                result.Outlet=r;result.Drop=s.Pressure-r.P;
                if(Math.Abs(s.Flow*(r.H-s.Enthalpy)-result.Duty)>1e-5)
                    throw new InvalidOperationException("板换出口焓未闭合，请检查工况和相态。");
                if(!s.Counter){result.ExternalOut=profile[n];return result;}
                double t=s.ExternalT,error=0;
                for(int j=n-1;j>=0;j--){
                    t-=q[j]/cap;
                    error=Math.Max(error,Math.Abs(t-profile[j]));
                    profile[j]+=.65*(t-profile[j]);
                }
                result.ExternalOut=t;
                if(error<1e-7)return result;
            }
            throw new InvalidOperationException("逆流温度场未收敛，请检查流量、相变区与分段数。");
        }
    }
    internal sealed class WetCoilSpec
    {
        internal string File="R134A.FLD";
        internal double Evap=7,Superheat=5,Flow=.055,Air=27,RH=60,Volume=1100,Pressure=101.325,
            Face=.24,Outer=18,Inner=1.7,FinFraction=.9,FinParameter=.75,AirH=52,RefH=650;
        internal int Rows=3,CellsPerRow=20;
    }
    internal sealed class WetCell
    {
        internal double Position,Dry,Dew,Surface,RefT,Omega,Duty,Efficiency,Condensate;
        internal bool Wet;
    }
    internal sealed class WetResult
    {
        internal readonly List<WetCell> Cells=new List<WetCell>();
        internal StatePoint Inlet,Outlet;
        internal MoistAir AirIn,AirOut;
        internal double AirMass,OutletVolume,Velocity,Duty,Sensible,Latent,SHR,Condensate,DrainH,WetPercent,RH,WetBulb;
    }
    internal static class WetCoilSolver
    {
        const double Lewis=.90,WaterCp=4.186;
        static double Saturated(double t,double p)
        {
            return MoistAir.H(t,MoistAir.Humidity(MoistAir.Saturation(t,false),p));
        }
        static double Invert(double lo,double hi,double p,double h,double w,bool bulb)
        {
            for(int i=0;i<42;i++){
                double mid=(lo+hi)/2;
                double ws=MoistAir.Humidity(MoistAir.Saturation(mid,false),p);
                double value=MoistAir.H(mid,ws)-(bulb?WaterCp*mid*(ws-w):0);
                if(value<h)lo=mid;else hi=mid;
            }
            return (lo+hi)/2;
        }
        static double Efficiency(WetCoilSpec s,double factor)
        {
            double m=s.FinParameter*Math.Sqrt(factor);
            return 1-s.FinFraction*(1-(m==0?1:Math.Tanh(m)/m));
        }
        internal static WetResult Run(WetCoilSpec s,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if(s.Rows<1 || s.Rows>50 || s.CellsPerRow<4 || s.CellsPerRow>200 || s.Rows*s.CellsPerRow>2000 ||
                !(s.Superheat>=0 && s.Evap>=-40 && s.Evap+s.Superheat<s.Air && s.RH>=0 && s.RH<=100 &&
                s.FinFraction>=0 && s.FinFraction<=1 && s.FinParameter>=0 && Number.Valid(s.FinParameter) &&
                s.Pressure>MoistAir.Saturation(s.Air,false)) ||
                new[]{s.Flow,s.Volume,s.Face,s.Pressure,s.Outer,s.Inner,s.AirH,s.RefH}.Any(v=>!Number.Valid(v)||v<=0))
                throw new ArgumentException("请核对风量、面积、排数、湿度、压力与入口温差。");
            var result=new WetResult();
            var air=result.AirIn=new MoistAir(s.Air,s.RH,s.Pressure);
            var dew=RefpropNative.Query(s.File,"TQ",s.Evap+273.15,1,false,true);
            var r=result.Outlet=s.Superheat==0?dew:RefpropNative.Query(s.File,"TP",dew.T+s.Superheat,dew.P,false,true);
            int n=s.Rows*s.CellsPerRow,wetCount=0;
            result.Velocity=s.Volume/(3600*s.Face);
            double m=result.AirMass=air.Density*s.Volume/3600;
            double ua=s.AirH*s.Outer/(1000*n),ur=s.RefH*s.Inner/(1000*n);
            double eta=Efficiency(s,1),dryUA=1/(1/(ua*eta)+1/ur);
            double t=air.Dry,w=air.Omega,p=s.Pressure,drain=0;
            // Both known boundaries lie at the air inlet. March against the
            // refrigerant flow, recovering its inlet enthalpy at the far end.
            for(int i=0;i<n;i++){
                token.ThrowIfCancellationRequested();
                double tr=r.T-273.15,cp=1.006+1.86*w,ha=MoistAir.H(t,w);
                double td=MoistAir.DewPoint(w,p);
                double dry=(t-tr)*(1-Math.Exp(-dryUA/(m*cp)));
                double ts=tr+m*cp*dry/ur;
                bool wet=ts<td;
                double tn=t-dry,wn=w,eff=eta;
                if(wet){
                    if(ts<0)throw new InvalidOperationException("表面结冰，请切换到结霜与除霜模型。");
                    // Braun enthalpy potential. Air-side conductance is in kg/s
                    // after division by humid cp and the Lewis correction.
                    double hr=Saturated(tr,p),dh=0;
                    // Update the tangent at the surface. Integrate its slope
                    // over the finite temperature lift to the refrigerant.
                    for(int j=0;j<6;j++){
                        double cs=(Saturated(ts+.01,p)-Saturated(ts-.01,p))/.02;
                        eff=Efficiency(s,cs/(cp*Lewis));
                        double mean=Math.Abs(ts-tr)<1e-5?cs:(Saturated(ts,p)-hr)/(ts-tr);
                        double ga=ua*eff/(cp*Lewis),gm=1/(1/ga+mean/ur);
                        dh=(ha-hr)*(1-Math.Exp(-gm/m));
                        double hs=ha-dh/(1-Math.Exp(-ga/m));
                        double next=Invert(tr,td,p,hs,0,false);
                        if(Math.Abs(next-ts)<1e-6){ts=next;break;}
                        ts=next;
                    }
                    if(ts<0)throw new InvalidOperationException("湿表面低于冰点，请校核结霜。");
                    tn=ts+(t-ts)*Math.Exp(-ua*eff/(m*cp));
                    wn=(ha-dh-1.006*tn)/(2501+1.86*tn);
                    if(wn>w){wn=w;tn=t-dh/cp;}
                    if(wn<0)throw new InvalidOperationException("微元含湿量异常，请增加分段数。");
                    if(tn<MoistAir.DewPoint(wn,p)){
                        tn=Invert(tr,t,p,ha-dh,0,false);
                        wn=MoistAir.Humidity(MoistAir.Saturation(tn,false),p);
                    }
                    wetCount++;
                }
                double water=m*(w-wn),hf=WaterCp*ts;
                double q=m*(ha-MoistAir.H(tn,wn))-water*hf;
                if(!(q>=0 && Number.Valid(q)))throw new InvalidOperationException("盘管发生温度交叉，请检查分段和流量。");
                result.Duty+=q;result.Sensible+=m*cp*(t-tn);
                result.Condensate+=water;drain+=water*hf;
                result.Cells.Add(new WetCell{Position=100.0*(i+.5)/n,Dry=(t+tn)/2,Dew=MoistAir.DewPoint((w+wn)/2,p),
                    Surface=ts,RefT=tr,Omega=wn,Duty=q,Efficiency=eff,Wet=wet,Condensate=water*3600});
                r=RefpropNative.Query(s.File,"PH",dew.P,result.Outlet.H-result.Duty/s.Flow,false,true);
                if(r.Q<0)throw new InvalidOperationException("所需入口焓低于饱和液焓，请增加制冷剂流量或减小风量。");
                t=tn;w=wn;
            }

            if(!(result.Duty>0))throw new InvalidOperationException("盘管冷量须大于零。");
            result.Inlet=r;
            result.DrainH=result.Condensate>0?drain/result.Condensate:0;
            result.Condensate*=3600;
            result.WetPercent=100.0*wetCount/n;
            if(wetCount==0)result.Sensible=result.Duty;
            result.Latent=result.Duty-result.Sensible;
            result.SHR=result.Sensible/result.Duty;
            result.RH=Math.Min(100,100*p*w/(.62198+w)/MoistAir.Saturation(t,false));
            result.AirOut=new MoistAir(t,result.RH,p);
            result.OutletVolume=3600*m/result.AirOut.Density;
            result.WetBulb=Invert(Math.Max(-80,result.AirOut.Dew),t,p,result.AirOut.Enthalpy,w,true);
            return result;
        }
    }
}