using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace RefpropQuery
{
    internal sealed class StageSpec
    {
        internal string LowFile="R23.FLD",HighFile="R134A.FLD";
        internal bool Cascade=true,Complete=true,Auto=true;
        internal double Evap=-50,Cond=35,Gap=5,Mid=-10,Cold=10,SH=5,SC=3,Efficiency=75,Drive=92;
        internal StageSpec Copy(){return (StageSpec)MemberwiseClone();}
    }

    internal sealed class Machine
    {
        internal StatePoint Inlet,Outlet;
        internal double Flow,Electric;
        internal double Ratio {get{return Outlet.P/Inlet.P;}}
        internal double Shaft {get{return Flow*(Outlet.H-Inlet.H);}}
        internal Machine(StatePoint a,StatePoint b,double flow,double drive)
        {
            Inlet=a;Outlet=b;Flow=flow;Electric=Shaft*100/drive;
            if(!(Ratio>1 && flow>0 && Electric>0 && Number.Valid(Electric)))throw new ArgumentException("压缩级流量、压比或功率异常。");
        }
    }

    internal sealed class StageResult
    {
        internal Machine Low,High;
        internal CycleResult Lower,Upper;
        internal StatePoint Liquid,FlashFeed,FlashLiquid,FlashGas,EvapIn;
        internal double Cold,Heat,Mid,Pinch,HX,Residual,HXError,Geometric,GeoCOP,MassError;
        internal double Electric {get{return Low.Electric+High.Electric;}}
        internal double COP {get{return Cold/Electric;}}
        internal double FlowRatio {get{return High.Flow/Low.Flow;}}
        internal StageResult Balance()
        {
            // Drive losses leave to ambient, outside the two refrigerant circuits.
            Residual=Heat-Cold-Low.Shaft-High.Shaft;
            if(!(Math.Abs(Residual)<1e-6 && Math.Abs(HXError)<1e-6 && Math.Abs(MassError)<1e-9 && COP>0))
                throw new InvalidOperationException("双级流量或能量衡算未闭合，请检查工况。");
            return this;
        }
    }

    internal sealed class StageSolver
    {
        readonly CancellationToken token;
        internal StageSolver(CancellationToken t){token=t;}

        // Bounded Brent minimization. Sample the domain first because a trial can
        // cross a critical point, the triple point or a wet compression limit.
        double Minimum(double left,double right,Func<double,StageResult> solve)
        {
            string reason="";
            Func<double,double> value=delegate(double t){
                token.ThrowIfCancellationRequested();
                try{return solve(t).Electric;}
                catch(OperationCanceledException){throw;}
                catch(Exception e){token.ThrowIfCancellationRequested();reason=e.Message;return double.PositiveInfinity;}
            };
            double step=(right-left)/20,x=left,fx=double.PositiveInfinity;
            for(int i=0;i<=20;i++){
                double y=left+i*step,fy=value(y);
                if(fy<fx){fx=fy;x=y;}
            }
            if(!Number.Valid(fx))throw new InvalidOperationException("未找到可行的中间工况。"+reason);
            double a=Math.Max(left,x-step),b=Math.Min(right,x+step);
            double w=x,v=x,fw=fx,fv=fx,d=0,e0=0;
            for(int i=0;i<80;i++){
                double m=.5*(a+b),tol=1e-7+1e-8*Math.Abs(x);
                if(Math.Abs(x-m)<=2*tol-(b-a)*.5)return x;
                bool useParabola=false;
                if(Math.Abs(e0)>tol && Number.Valid(fv) && Number.Valid(fw)){
                    double r=(x-w)*(fx-fv),q=(x-v)*(fx-fw),p=(x-v)*q-(x-w)*r;
                    q=2*(q-r);
                    if(q>0)p=-p;
                    q=Math.Abs(q);
                    double previous=e0;e0=d;
                    if(Math.Abs(p)<Math.Abs(.5*q*previous) && p>q*(a-x) && p<q*(b-x)){
                        d=p/q;useParabola=true;
                        if(x+d-a<2*tol || b-x-d<2*tol)d=m>=x?tol:-tol;
                    }
                }
                if(!useParabola){e0=x<m?b-x:a-x;d=.3819660112501051*e0;}
                double u=x+(Math.Abs(d)>=tol?d:(d>=0?tol:-tol)),fu=value(u);
                if(fu<=fx){
                    if(u<x)b=x;else a=x;
                    v=w;fv=fw;w=x;fw=fx;x=u;fx=fu;
                }else{
                    if(u<x)a=u;else b=u;
                    if(fu<=fw || w==x){v=w;fv=fw;w=u;fw=fu;}
                    else if(fu<=fv || v==x || v==w){v=u;fv=fu;}
                }
            }
            throw new InvalidOperationException("中间工况寻优未收敛。");
        }

        static double Temperature(List<StatePoint> states,List<double> f,double x)
        {
            for(int i=1;i<f.Count;i++)if(x<=f[i])
                return states[i-1].T+(states[i].T-states[i-1].T)*(x-f[i-1])/(f[i]-f[i-1]);
            return states.Last().T;
        }
        // Counterflow common heat coordinate, including both saturation breakpoints.
        static double Approach(CycleResult lo,CycleResult hi)
        {
            double min=double.PositiveInfinity;
            var a=lo.Cond.Fraction;var b=hi.Evap.Fraction;
            foreach(double f in a.Concat(b.Select(z=>1-z)))
                min=Math.Min(min,Temperature(lo.Paths[1],a,f)-Temperature(hi.Paths[3],b,1-f));
            return min;
        }
        StageResult Cascade(StageSpec s,double mid,bool plot)
        {
            if(!(mid>s.Evap && mid<s.Cond+s.Gap))throw new ArgumentException("低温级冷凝温度超出耦合范围。");
            var l=new CycleSpec{Code=s.LowFile,Low=s.Evap,High=mid,SH=s.SH,SC=0,Target=s.Cold,Aux=0,Isen=s.Efficiency,Drive=s.Drive};
            var lo=new CycleSolver(s.LowFile,token).Run(l,plot);
            var h=new CycleSpec{Code=s.HighFile,Low=mid-s.Gap,High=s.Cond,SH=0,SC=s.SC,Target=lo.Heat,Aux=0,Isen=s.Efficiency,Drive=s.Drive};
            for(int i=0;i<12;i++){
                var hi=new CycleSolver(s.HighFile,token).Run(h,plot);
                double dt=Approach(lo,hi);
                if(dt>1e-6&&Math.Abs(dt-s.Gap)<1e-6)
                    return new StageResult{Lower=lo,Upper=hi,Mid=mid,Cold=lo.Cold,Heat=hi.Heat,Pinch=dt,
                        Low=new Machine(lo.A,lo.B,lo.Flow,s.Drive),High=new Machine(hi.A,hi.B,hi.Flow,s.Drive),
                        HX=lo.Heat,HXError=lo.Heat-hi.Cold}.Balance();
                h=h.Copy();h.Low+=dt-s.Gap;
            }
            throw new InvalidOperationException("复叠换热器夹点迭代未收敛。");
        }
        StatePoint Point(string file,string pair,double a,double b)
        {
            token.ThrowIfCancellationRequested();
            return RefpropNative.Query(file,pair,a,b,false,true);
        }
        StatePoint Compress(StageSpec s,StatePoint inlet,double p)
        {
            var ideal=Point(s.LowFile,"PS",p,inlet.S);
            double h=inlet.H+(ideal.H-inlet.H)*100/s.Efficiency;
            var outlet=Point(s.LowFile,"PH",p,h);
            if(!(outlet.Q>=1 && outlet.Q!=999 && outlet.S>=inlet.S-1e-5 && Math.Abs(outlet.H-h)<1e-4))
                throw new ArgumentException("实际压缩结果无效或排气带液。");
            return outlet;
        }
        StageResult Flash(StageSpec s,StatePoint suction,StatePoint liquid,double p)
        {
            if(!(suction.P<p && p<liquid.P))throw new ArgumentException("中间绝压必须位于蒸发与冷凝压力之间。");
            string id=s.LowFile;
            var l=Point(id,"PQ",p,0);
            var g=Point(id,"PQ",p,1);
            var feed=Point(id,"PH",p,liquid.H);
            var inlet=Point(id,"PH",suction.P,l.H);
            var discharge=Compress(s,suction,p);
            if(!(feed.TwoPhase && inlet.Q<1 && suction.H>inlet.H && discharge.H>=g.H))
                throw new ArgumentException("中冷器无法闪蒸分离或低压排气带液。");
            double ml=s.Cold/(suction.H-inlet.H);
            // Full contact submerges the LP discharge. Incomplete cooling mixes
            // only separated flash vapor with superheated LP discharge.
            double ratio=s.Complete?(discharge.H-l.H)/(g.H-feed.H):1/(1-feed.Q);
            if(!(ratio>1))throw new InvalidOperationException("中冷流量比无效。");
            double mh=ratio*ml;
            var mix=s.Complete?g:Point(id,"PH",p,(discharge.H+(ratio-1)*g.H)/ratio);
            if(mix.Q<1)throw new InvalidOperationException("高压级吸气带液。");
            var exhaust=Compress(s,mix,liquid.P);
            double evaporated=s.Complete?ml*(discharge.H-g.H)/(g.H-l.H):0;
            return new StageResult{Mid=p,Cold=s.Cold,Heat=mh*(exhaust.H-liquid.H),
                Low=new Machine(suction,discharge,ml,s.Drive),High=new Machine(mix,exhaust,mh,s.Drive),
                Liquid=liquid,FlashFeed=feed,FlashLiquid=l,FlashGas=g,EvapIn=inlet,
                HX=ml*(discharge.H-mix.H),MassError=mh*(1-feed.Q)-ml-evaporated,
                HXError=ml*(discharge.H-l.H)-mh*(mix.H-feed.H)}.Balance();
        }

        internal StageResult Run(StageSpec s,bool plot=false)
        {
            if(new[]{s.Evap,s.Cond,s.Cold,s.Efficiency,s.Drive,s.SH,s.SC,s.Gap,s.Mid}.Any(z=>!Number.Valid(z)) ||
               !(s.Evap<s.Cond && s.Cold>0 && s.Efficiency>0 && s.Efficiency<=100 && s.Drive>0 && s.Drive<=100 && s.SH>=0 && s.SC>=0))
                throw new ArgumentException("请检查温度、过热过冷度、制冷量及效率。");
            if(s.Cascade){
                if(s.Gap<=1e-6)throw new ArgumentException("复叠夹点须为正。");
                double mid=s.Auto?Minimum(s.Evap+.01,s.Cond+s.Gap-.01,t=>Cascade(s,t,false)):s.Mid;
                return Cascade(s,mid,plot);
            }
            string id=s.LowFile;
            if(!id.EndsWith(".FLD",StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("闪蒸中冷要求纯工质，混合物分离时两级组成不同。");
            var dew=Point(id,"TQ",s.Evap+273.15,1);
            var bubble=Point(id,"TQ",s.Cond+273.15,0);
            var a=s.SH==0?dew:Point(id,"TP",dew.T+s.SH,dew.P);
            var c=s.SC==0?bubble:Point(id,"TP",bubble.T-s.SC,bubble.P);
            if(a.Q<1 || c.Q>0)throw new ArgumentException("吸气或冷凝出口相态无效。");
            double geo=Math.Sqrt(a.P*c.P);
            double pressure=s.Auto?Math.Exp(Minimum(Math.Log(a.P)+1e-6,Math.Log(c.P)-1e-6,t=>Flash(s,a,c,Math.Exp(t)))):s.Mid;
            var result=Flash(s,a,c,pressure);
            result.Geometric=geo;
            try{result.GeoCOP=Flash(s,a,c,geo).COP;}
            catch(ArgumentException){result.GeoCOP=double.NaN;}
            return result;
        }
    }
}
