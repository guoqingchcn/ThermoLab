using System;
using System.Linq;
using System.Collections.Generic;
using System.Threading;

namespace RefpropQuery
{
    internal enum Topology { IHX, GasCooler, Flash, Economizer }

    // Temperatures in °C, pressures in kPa absolute, efficiencies as fractions.
    internal sealed class AdvCycleSpec
    {
        public Topology Kind=Topology.IHX;
        public double Evap=0,Cond=40,SH=5,SC=5,Efficiency=.75,Drive=.92,Vol=.82,Rpm=2900;
        public double Capacity=10,Displacement=0,Effect=.45,Outlet=35,High=0,MidFactor=1;
        public double Approach=5,InjectionSH=4,Source=12,Sink=25,CE=2.1,CC=2.8;
        public double T0=25,P0=101.325,Alarm=120;
        public bool Optimize=true;
        public double DropE,DropC,Aux;
        internal AdvCycleSpec Copy(){return (AdvCycleSpec)MemberwiseClone();}
        internal void Validate()
        {
            if(new[]{Evap,Cond,SH,SC,Efficiency,Drive,Vol,Rpm,Capacity,Displacement,Effect,Outlet,High,
                MidFactor,Approach,InjectionSH,Source,Sink,CE,CC,T0,P0,Alarm,DropE,DropC,Aux}.Any(v=>!Number.Valid(v)))
                throw new ArgumentException("参数应为有限数值。");
            if(DropE<0||DropC<0||Aux<0)throw new ArgumentException("压降和辅机功率不能为负。");
            if(Evap<=-273.15||Sink<=-273.15||Source<=-273.15||T0<=-273.15||P0<=0||
                Capacity<=0||Rpm<=0||CE<=0||CC<=0||Displacement<0||High<0||MidFactor<=0)
                throw new ArgumentException("请检查绝对温度、压力、负荷、排量、转速和热容流率。");
            if(new[]{Efficiency,Drive,Vol}.Any(x=>x<=0||x>1)||Effect<0||Effect>.95||
                SH<0||SC<0||Approach<=0||InjectionSH<0)
                throw new ArgumentException("效率须在 (0, 1]，回热效能在 [0, 0.95]，端差须为正，过热、过冷不能为负。");
        }
    }

    internal sealed class AdvPath
    {
        internal string Name;
        internal List<StatePoint> States=new List<StatePoint>();
    }
    internal sealed class AdvCycleResult
    {
        internal string File;
        internal AdvCycleSpec Spec;
        internal StatePoint One,Suction,First,Mix,Discharge,Three,Liquid,Four,Throttle,Injection;
        internal double Low,High,Mid,Main,Injected,Flow,Displacement,Work,Total,Cold,Heat,Residual,SpeciesError;
        internal double IHXLimit,InternalPinch=double.NaN,PinchFraction,PeakFraction=double.NaN,PeakCp=double.NaN,PeakT=double.NaN;
        internal Exchanger Evap,Cond;
        internal double COP {get{return Cold/Total;}}
        internal double Volumetric {get{return Cold*Suction.D/Main;}}
        internal bool Gas {get{return Spec.Kind==Topology.GasCooler;}}
        internal bool Evi {get{return Spec.Kind==Topology.Flash||Spec.Kind==Topology.Economizer;}}
        internal bool Feasible {get{return Cond.Pinch>1e-6&&Evap.Pinch>1e-6;}}
        internal SortedDictionary<double,double> Search=new SortedDictionary<double,double>();
        internal Dictionary<string,StatePoint> Points=new Dictionary<string,StatePoint>();
        internal List<AdvPath> Paths=new List<AdvPath>();
        internal SortedSet<string> Notes=new SortedSet<string>();
        internal List<StatePoint> Cooler;
        internal ExergyResult Exergy;
    }

    internal sealed class AdvCycleSolver
    {
        const double K=273.15;
        readonly string file;
        readonly CancellationToken token;
        Boundary limits;
        AdvCycleSpec s;
        AdvCycleResult r;
        StatePoint dew,bubble,exit;
        Composition branch;
        bool detail;
        internal AdvCycleSolver(string id,CancellationToken cancel){file=id;token=cancel;}

        StatePoint F(string pair,double a,double b,Composition z=null,bool split=false)
        {
            token.ThrowIfCancellationRequested();
            StatePoint v=RefpropNative.QueryComposition(file,pair,a,b,split,true,z);
            if(pair=="PH"){
                double target=b;
                for(int i=0;i<5 && Math.Abs(v.H-b)>2e-8;i++){
                    target+=b-v.H;
                    var q=RefpropNative.QueryComposition(file,pair,a,target,split,true,z);
                    if(Math.Abs(q.H-b)>=Math.Abs(v.H-b))break;
                    v=q;
                }
                if(Math.Abs(v.H-b)>1e-5)throw new InvalidOperationException("等焓闪蒸未收敛。");
            }
            if(!Number.Valid(v.H)||!Number.Valid(v.S)||!Number.Valid(v.D))throw new InvalidOperationException("物性无效。");
            if(r!=null)r.Notes.UnionWith(v.Warnings);
            return v;
        }

        // Bounded Brent maximization. Keep the best three distinct samples for a
        // parabolic trial. A step crossing the bracket falls back to golden section.
        internal static double Maximize(Func<double,double> score,double a,double b,double start,double tol)
        {
            double x=start,w=x,v=x,fx=score(x),fw=fx,fv=fx,d=0,e=0;
            for(int i=0;i<100;i++){
                if(b-a<tol)return x;
                double mid=(a+b)*.5,step=tol*.12;
                bool fit=false;
                if(Math.Abs(e)>step && Number.Valid(fx+fw+fv)){
                    double r1=(x-w)*(fx-fv),q=(x-v)*(fx-fw);
                    double p=(x-v)*q-(x-w)*r1;
                    q=2*(q-r1);
                    if(q>0)p=-p;
                    q=Math.Abs(q);
                    double prior=e;e=d;
                    if(Math.Abs(p)<Math.Abs(.5*q*prior)&&p>q*(a-x)&&p<q*(b-x)){
                        d=p/q;fit=true;
                        if(x+d-a<2*step||b-x-d<2*step)d=mid>x?step:-step;
                    }
                }
                if(!fit){e=(x<mid?b:a)-x;d=.3819660112501051*e;}
                double u=x+(Math.Abs(d)>=step?d:(d>0?step:-step)),fu=score(u);
                if(fu>=fx){
                    if(u<x)b=x;else a=x;
                    v=w;fv=fw;w=x;fw=fx;x=u;fx=fu;
                }else{
                    if(u<x)a=u;else b=u;
                    if(fu>=fw||w==x){v=w;fv=fw;w=u;fw=fu;}
                    else if(fu>=fv||v==x||v==w){v=u;fv=fu;}
                }
            }
            throw new InvalidOperationException("一维极值搜索未收敛。");
        }

        internal AdvCycleResult Run(AdvCycleSpec input,bool paths=true)
        {
            int epoch=RefpropNative.ReferenceEpoch;
            s=input.Copy();s.Validate();
            r=null;branch=null;detail=false;
            if(limits==null)limits=RefpropNative.Limits(file);
            var crit=limits.Critical;
            if(s.Evap+K>=crit.T)throw new ArgumentException("蒸发露点须低于临界温度。");
            dew=F("TQ",s.Evap+K,1);
            if(s.High>crit.P||s.Sink+K>=crit.T)s.Kind=Topology.GasCooler;
            bool gas=s.Kind==Topology.GasCooler;
            bool mid=s.Kind==Topology.Flash||s.Kind==Topology.Economizer;
            double p=s.High;
            if(!gas){
                if(s.Cond+K>=crit.T)throw new ArgumentException("冷凝泡点超过临界温度，请选用跨临界气冷。");
                bubble=F("TQ",s.Cond+K,0);
                if(bubble.P<=dew.P)throw new ArgumentException("冷凝压力必须高于蒸发压力。");
                exit=s.SC==0?bubble:F("TP",bubble.T-s.SC,bubble.P);
                if(exit.Q>0)throw new ArgumentException("冷凝器出口须为液体。");
                p=Math.Sqrt(dew.P*bubble.P)*s.MidFactor;
            }
            var trace=new SortedDictionary<double,double>();
            if(s.Optimize&&(gas||mid)){
                double a=gas?Math.Max(1.01*crit.P,dew.P*1.5):dew.P*1.005;
                double b=gas?Math.Min(.95*limits.MaxP,2.2*crit.P):bubble.P*.995;
                if(!(a<b))throw new ArgumentException("可用寻优压力区间为空。");
                string error="";
                Func<double,double> score=delegate(double trial){
                    double val;
                    if(trace.TryGetValue(trial,out val))return val;
                    try{
                        detail=true;
                        Evaluate(trial);
                        External(false);
                        val=r.Feasible?r.COP:double.NegativeInfinity;
                        if(!r.Feasible)error="外侧温差交叉";
                    }
                    catch(OperationCanceledException){throw;}
                    catch(Exception ex){error=ex.Message;val=double.NegativeInfinity;}
                    trace[trial]=val;return val;
                };
                if(mid)score(Math.Sqrt(dew.P*bubble.P));
                int n=gas?96:24;
                for(int i=0;i<=n;i++)score(a+(b-a)*i/n);
                var seed=trace.OrderByDescending(t=>t.Value).First();
                if(!Number.Valid(seed.Value))throw new InvalidOperationException("没有可行压力点。"+error);
                double width=(b-a)/n;
                var grid=trace.ToArray();
                for(int k=0;k<grid.Length;k++){
                    var point=grid[k];
                    if(!Number.Valid(point.Value))continue;
                    if(k>0&&grid[k-1].Value>point.Value||k+1<grid.Length&&grid[k+1].Value>point.Value)continue;
                    Maximize(score,Math.Max(a,point.Key-width),Math.Min(b,point.Key+width),point.Key,.001);
                }
                p=trace.OrderByDescending(t=>t.Value).First().Key;
            }
            else if(gas && !(p>crit.P && p<=limits.MaxP))throw new ArgumentException("手动高压须高于临界压力且不超过模型上限。");
            if(!s.Optimize && s.Kind==Topology.Flash &&
               (file.EndsWith(".MIX",StringComparison.OrdinalIgnoreCase)||file.StartsWith("@"))){
                for(int i=0;i<12;i++){
                    var trial=Evaluate(p);
                    double next=Math.Sqrt(trial.Low*trial.High)*s.MidFactor;
                    if(Math.Abs(next-p)<.001)break;
                    if(i==11)throw new InvalidOperationException("混合物中压系数迭代未收敛。");
                    p=next;
                }
            }
            detail=true;
            Evaluate(p);
            r.Search=trace;
            r.Notes.UnionWith(limits.Notes);
            if(input.Kind!=s.Kind)r.Notes.Add("工况已自动切换至跨临界气体冷却器。");
            External(paths);
            if(paths)Connect();
            if(!r.Feasible)r.Notes.Add("外侧温差交叉，负荷不可实现。请调整入口温度或热容流率。");
            r.Exergy=ExergyAnalyzer.Analyze(r);
            RefpropNative.EnsureEpoch(epoch);
            return r;
        }

        StatePoint Compress(StatePoint a,double p,Composition z)
        {
            if(a.Q<1||p<=a.P)throw new ArgumentException("压缩机应吸入干蒸气且压比大于 1。");
            var ideal=F("PS",p,a.S,z);
            var b=F("PH",p,a.H+(ideal.H-a.H)/s.Efficiency,z);
            if(b.Q<1||b.H<=a.H||b.S<a.S-1e-6)throw new InvalidOperationException("压缩排气相态或熵增无效。");
            return b;
        }

        AdvCycleResult Evaluate(double p)
        {
            r=new AdvCycleResult{File=file,Spec=s};
            branch=null;
            r.High=r.Gas?p:bubble.P+s.DropC;
            if(r.Gas&&p-s.DropC<=limits.Critical.P)throw new ArgumentException("气冷出口绝压须高于临界压力。");
            r.Three=r.Gas?F("TP",s.Outlet+K,p-s.DropC):exit;
            r.Liquid=r.Three;
            double fraction=0;
            StatePoint lowDew=dew;
            if(r.Evi){
                r.Mid=p;
                if(p<=dew.P||p>=r.High)throw new ArgumentException("补气压力应在蒸发与冷凝压力之间。");
                if(s.Kind==Topology.Flash){
                    r.Throttle=F("PH",p,r.Three.H,null,true);
                    if(!r.Throttle.TwoPhase)throw new ArgumentException("闪蒸罐入口须为两相。");
                    var split=r.Throttle.Split;
                    r.Liquid=split.L;r.Injection=split.V;
                    fraction=r.Throttle.Q;
                    r.SpeciesError=split.Residual;
                    for(int k=0;k<split.Feed.Mass.Length;k++){
                        double recombined=(1-fraction)*split.Liquid.Mass[k]+fraction*split.Vapor.Mass[k];
                        r.SpeciesError=Math.Max(r.SpeciesError,Math.Abs(recombined-split.Feed.Mass[k]));
                    }
                    if(!Number.Valid(r.SpeciesError))throw new InvalidOperationException("分相组分衡算无效。");
                    if(split.Liquid.Names.Length>1){
                        branch=split.Liquid;
                        lowDew=F("TQ",s.Evap+K,1,branch);
                    }
                }else{
                    r.Throttle=F("PH",p,r.Three.H);
                    var vapor=F("PQ",p,1);
                    r.Injection=s.InjectionSH==0?vapor:F("TP",vapor.T+s.InjectionSH,p);
                    if(r.Injection.T>=r.Three.T||r.Throttle.T+s.Approach>=r.Three.T||r.Injection.H<=r.Throttle.H)
                        throw new ArgumentException("经济器端差不足，请降低中压、端差或补气过热度。");
                    r.Liquid=F("TP",r.Throttle.T+s.Approach,r.Three.P);
                    fraction=(r.Three.H-r.Liquid.H)/(r.Injection.H-r.Liquid.H);
                    if(!(fraction>0&&fraction<1))throw new ArgumentException("经济器分流无效。");
                    CheckCounterflow(r.Throttle,r.Injection,r.Liquid,r.Three);
                }
            }
            r.Low=lowDew.P;
            r.One=s.SH==0?lowDew:F("TP",lowDew.T+s.SH,r.Low,branch);
            r.Suction=r.One;
            if(s.Kind==Topology.IHX && s.Effect>0){
                if(r.Three.T<=r.One.T)throw new ArgumentException("回热器热端入口温度过低。");
                r.IHXLimit=Math.Min(F("TP",r.Three.T,r.Low).H-r.One.H,r.Three.H-F("TP",r.One.T,r.Three.P).H);
                double q=s.Effect*r.IHXLimit;
                if(!(q>0))throw new InvalidOperationException("回热极限焓差无效。");
                r.Suction=F("PH",r.Low,r.One.H+q);
                r.Liquid=F("PH",r.Three.P,r.Three.H-q);
                CheckCounterflow(r.One,r.Suction,r.Liquid,r.Three);
            }
            if(r.Low+s.DropE>=r.Liquid.P)throw new ArgumentException("蒸发器入口压力过高。");
            r.Four=F("PH",r.Low+s.DropE,r.Liquid.H,branch);
            double qc=r.One.H-r.Four.H;
            if(qc<=0||r.Four.Q>=1)throw new ArgumentException("阀后无液相或制冷量非正。");
            r.Main=s.Displacement>0?s.Displacement*1e-6*s.Rpm/60*r.Suction.D*s.Vol:s.Capacity/qc;
            r.Displacement=r.Main/r.Suction.D*60/s.Rpm*1e6/s.Vol;
            r.Flow=r.Main/(1-fraction);r.Injected=r.Flow*fraction;
            if(r.Evi){
                r.First=Compress(r.Suction,p,branch);
                r.Mix=F("PH",p,(1-fraction)*r.First.H+fraction*r.Injection.H);
                r.Discharge=Compress(r.Mix,r.High,null);
                r.Work=r.Main*(r.First.H-r.Suction.H)+r.Flow*(r.Discharge.H-r.Mix.H);
            }else{
                r.Discharge=Compress(r.Suction,r.High,null);
                r.Work=r.Flow*(r.Discharge.H-r.Suction.H);
            }
            r.Total=r.Work/s.Drive+s.Aux;r.Cold=r.Main*qc;r.Heat=r.Flow*(r.Discharge.H-r.Three.H);
            r.Residual=r.Heat-r.Cold-r.Work;
            if(!Number.Valid(r.COP)||!(r.Heat>0&&r.Work>0)||Math.Abs(r.Residual)>=1e-6*r.Heat||
               Math.Abs(r.Flow-r.Main-r.Injected)>1e-9||r.SpeciesError>1e-6)
                throw new InvalidOperationException("质量、组分或能量衡算未通过。");
            if(detail){
                r.Points.Add("1  蒸发出口",r.One);
                if(r.Suction!=r.One)r.Points.Add("1′  回热吸气",r.Suction);
                if(r.Evi){
                    r.Points.Add("2a  一级排气",r.First);
                    r.Points.Add("i  补气",r.Injection);
                    r.Points.Add("m  中间混合",r.Mix);
                }
                r.Points.Add("2  排气",r.Discharge);
                r.Points.Add("3  高压出口",r.Three);
                if(r.Evi)r.Points.Add("5  中压节流",r.Throttle);
                if(r.Liquid!=r.Three)r.Points.Add("3′  主路液体",r.Liquid);
                r.Points.Add("4  蒸发入口",r.Four);
            }
            return r;
        }
        static double Interpolate(double a,double b,double f){return a+f*(b-a);}
        void CheckCounterflow(StatePoint cold,StatePoint warm,StatePoint cool,StatePoint hot)
        {
            Func<double,double> gap=f=>F("PH",hot.P,Interpolate(cool.H,hot.H,f)).T-
                F("PH",cold.P,Interpolate(cold.H,warm.H,f)).T;
            int n=detail?64:12;
            double last=cool.T-cold.T,prev=last;
            double min=Math.Min(last,hot.T-warm.T);
            for(int i=1;i<=n;i++){
                double next=i==n?hot.T-warm.T:gap((double)i/n);
                if(i>1&&last<prev&&last<next){
                    double x=Maximize(f=>-gap(f),(i-2.0)/n,(double)i/n,(i-1.0)/n,1e-5);
                    min=Math.Min(min,gap(x));
                }
                min=Math.Min(min,next);prev=last;last=next;
            }
            if(!(min>1e-6))throw new ArgumentException("内部换热温差交叉，请降低效能或提高端差。");
            r.InternalPinch=min;
        }

        void External(bool paths)
        {
            var evap=new List<StatePoint>();
            r.Cooler=new List<StatePoint>();
            r.Evap=Profile(true,r.Four,r.One,s.Source,s.CE,branch,evap);
            r.Cond=Profile(false,r.Discharge,r.Three,s.Sink,s.CC,null,r.Cooler);
            if(paths){
                r.Paths.Add(new AdvPath{Name="蒸发",States=evap});
                r.Paths.Add(new AdvPath{Name=r.Gas?"气冷":"冷凝",States=r.Cooler});
            }
        }

        // f follows refrigerant duty from inlet to outlet. The secondary stream
        // flows from f=1 to f=0. Refine Cp maximum and approach minimum separately.
        Exchanger Profile(bool evap,StatePoint a,StatePoint b,double input,double cap,Composition z,List<StatePoint> path)
        {
            bool gas=!evap&&r.Gas;
            int n=gas?96:24;
            double sign=evap?1:-1,duty=evap?r.Cold:r.Heat;
            var hx=new Exchanger{In=input,Out=input-sign*duty/cap,Duty=duty};
            var nodes=new SortedDictionary<double,StatePoint>{{0,a},{1,b}};
            if(!gas){
                foreach(int q in new[]{0,1}){
                    var sat=F("PQ",a.P,q,z);
                    double f=(sat.H-a.H)/(b.H-a.H);
                    // Locate the phase change along the pressure gradient independently by bisection.
                    if(Math.Abs(b.P-a.P)>1e-8){
                        double left=0,right=1;
                        for(int j=0;j<40;j++){
                            f=(left+right)*.5;
                            sat=F("PQ",Interpolate(a.P,b.P,f),q,z);
                            double residual=(sat.H-a.H)/(b.H-a.H)-f;
                            if(Math.Abs(residual)<1e-10)break;
                            if(residual>0)left=f;else right=f;
                        }
                    }
                    if(f>1e-7&&f<1-1e-7)nodes[f]=sat;
                }
            }
            Func<double,StatePoint> sample=delegate(double f){
                StatePoint point;
                if(!nodes.TryGetValue(f,out point))
                    nodes[f]=point=F("PH",Interpolate(a.P,b.P,f),Interpolate(a.H,b.H,f),z);
                return point;
            };
            Func<double,double> secondary=f=>input-sign*(1-f)*duty/cap;
            Func<double,double> gap=f=>sign*(secondary(f)+K-sample(f).T);
            for(int i=1;i<n;i++)sample((double)i/n);
            if(gas){
                double peak=nodes.OrderByDescending(v=>v.Value.Cp).First().Key;
                if(peak>0&&peak<1){
                    peak=Maximize(f=>sample(f).Cp,peak-1.0/n,peak+1.0/n,peak,1e-6);
                    r.PeakFraction=peak;r.PeakT=sample(peak).T-K;r.PeakCp=sample(peak).Cp;
                }
                for(int i=1;i<n;i++){
                    double x=(double)i/n,l=(i-1.0)/n,h=(i+1.0)/n;
                    if(gap(x)<=gap(l)&&gap(x)<gap(h))Maximize(f=>-gap(f),l,h,x,1e-7);
                }
            }
            double prev=0,last=0;
            foreach(var pair in nodes){
                double f=pair.Key,delta=gap(f);
                path.Add(pair.Value);hx.Fraction.Add(f);hx.Other.Add(secondary(f));
                if(delta<hx.Pinch){hx.Pinch=delta;if(!evap)r.PinchFraction=f;}
                if(delta<=0)hx.UA=double.NaN;
                else if(f>0&&prev>0){
                    double lm=Math.Abs(delta-prev)<1e-8?(delta+prev)*.5:(delta-prev)/Math.Log(delta/prev);
                    hx.UA+=duty*(f-last)/lm;
                }
                last=f;prev=delta;
            }
            return hx;
        }

        void Segment(string name,StatePoint a,StatePoint b,Composition z,bool compressor,bool straight)
        {
            var path=new AdvPath{Name=name};
            path.States.Add(a);
            if(!straight)for(int i=1;i<16;i++){
                double f=i/16.0,p=a.P*Math.Pow(b.P/a.P,f);
                double h=compressor?a.H+(F("PS",p,a.S,z).H-a.H)/s.Efficiency:Interpolate(a.H,b.H,f);
                path.States.Add(F("PH",p,h,z));
            }
            path.States.Add(b);r.Paths.Add(path);
        }
        void Connect()
        {
            Segment("压缩",r.Suction,r.Evi?r.First:r.Discharge,branch,true,false);
            Segment("主阀",r.Liquid,r.Four,branch,false,false);
            if(r.Suction!=r.One){
                Segment("回热",r.One,r.Suction,null,false,false);
                Segment("回热",r.Three,r.Liquid,null,false,false);
            }
            if(r.Evi){
                bool flash=s.Kind==Topology.Flash;
                Segment("二级压缩",r.Mix,r.Discharge,null,true,false);
                Segment("中压节流",r.Three,r.Throttle,null,false,false);
                Segment(flash?"闪蒸":"经济器",flash?r.Throttle:r.Three,r.Liquid,null,false,flash);
                Segment(flash?"闪蒸":"经济器",r.Throttle,r.Injection,null,false,flash);
                Segment("混合",r.First,r.Mix,null,false,true);
                Segment("混合",r.Injection,r.Mix,null,false,true);
            }
        }
    }
}

