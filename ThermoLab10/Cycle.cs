using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace RefpropQuery
{
    // All cycle inputs use the explicitly displayed engineering units, independent of query preferences.
    public class CycleSpec
    {
        public string Code="R134A";
        public string ValveData="",ValveFluid="";
        public double ValveHigh,ValveLow,ValveTemperature;
        public int Boundary,Mode;
        public bool Fast;
        public double Low=0,High=40,SH=5,SC=5,Isen=75,Drive=92,Vol=82,Rpm=2900;
        public double Target=10,Aux=0.15,DropE=0,DropC=0;
        public double Source=12,Sink=25,CE=2.1,CC=2.8,UE=1.1,UC=1.0;
        public CycleSpec Copy(){return (CycleSpec)MemberwiseClone();}
        internal static readonly string[] Boundaries={"指定温度  ·  °C","指定绝压  ·  kPa","匹配两器 UA  ·  °C 初值"};
        internal static readonly string[] Modes={"制冷量  kW","制热量  kW","质量流量  kg/s","每转排量  cm³/rev","压缩机电功率  kW","阀门开度  %（需标定）"};
        internal static readonly double[] Defaults={10,12,.06,100,2.5,50};
        internal static readonly string[] Variables={"蒸发露点 °C","冷凝泡点 °C","吸气过热 K","液体过冷 K","等熵效率 %","转速 rpm","蒸发压降 kPa","冷凝压降 kPa","蒸发外侧入口 °C","冷凝外侧入口 °C","蒸发器 UA kW/K","冷凝器 UA kW/K","容积效率 %","驱动效率 %","蒸发绝压 kPa","冷凝绝压 kPa","阀门开度 %"};
        internal bool Allowed(int i){
            if(i==16)return Mode==5;
            if(Mode==5&&(i<=1||i==3||i==6||i>=14))return false;
            if(i<=1)return Boundary==0;
            if(i==5||i==12)return Mode==3;
            if(i==10||i==11)return Boundary==2;
            if(i>=14)return Boundary==1;
            return true;
        }
        internal void Vary(int i,double value){
            switch(i){
                case 0:case 14:Low=value;break;
                case 1:case 15:High=value;break;
                case 2:SH=value;break;case 3:SC=value;break;case 4:Isen=value;break;
                case 5:Rpm=value;break;case 6:DropE=value;break;case 7:DropC=value;break;
                case 8:Source=value;break;case 9:Sink=value;break;case 10:UE=value;break;
                case 11:UC=value;break;case 12:Vol=value;break;case 13:Drive=value;break;
                case 16:Target=value;break;
                default:throw new ArgumentException("未知变量");
            }
        }
        internal double Get(int i){
            return new[]{Low,High,SH,SC,Isen,Rpm,DropE,DropC,Source,Sink,UE,UC,Vol,Drive,Low,High,Target}[i];
        }
        internal void Validate(){
            if(Mode<0||Mode>=Modes.Length||Boundary<0||Boundary>=Boundaries.Length)throw new ArgumentException("循环参数模式无效。");
            if(Mode==5){
                if(Boundary==2)throw new ArgumentException("按开度计算时请指定温度或绝压，以保持标定工况。");
                if(Target>100||Target<=0)throw new ArgumentException("开度须大于 0 且不超过 100%。");
                if(string.IsNullOrWhiteSpace(ValveData))throw new ArgumentException("请先按制冷量计算，点击「阀门标定」填写同工况数据，再切换到开度模式。");
            }
            if(new[]{Low,High,SH,SC,Isen,Drive,Vol,Rpm,Target,Aux,DropE,DropC,Source,Sink,CE,CC,UE,UC}.Any(v=>!Number.Valid(v)))
                throw new ArgumentException("输入须为有限数值。");
            if(Low>=High||Low<=(Boundary==1?0:-273.15))throw new ArgumentException("蒸发侧设定须低于冷凝侧，请核对温度或绝压。");
            if(SH<0||SC<0||DropE<0||DropC<0||Aux<0)throw new ArgumentException("过热、过冷、压降和辅机功率不能为负。");
            if(new[]{Isen,Drive,Vol}.Any(v=>v<=0||v>100))throw new ArgumentException("效率应大于 0 且不超过 100%。");
            if(Target<=0||Rpm<=0||CE<=0||CC<=0||Source<=-273.15||Sink<=-273.15)throw new ArgumentException("目标、转速和热容流率须为正，入口温度须高于绝对零度。");
            if(Boundary==2&&(UE<=0||UC<=0))throw new ArgumentException("两器匹配要求两个 UA 均为正。");
        }
    }

    internal class Exchanger
    {
        internal double Duty,In,Out,Pinch=double.PositiveInfinity,UA,Gas,Latent,Liquid;
        internal List<double> Other=new List<double>();
        internal List<double> Fraction=new List<double>();
    }

    internal class CycleResult
    {
        internal CycleSpec Spec;
        internal double Opening=double.NaN;
        internal string ValveNote="";
        internal StatePoint A,B,C,D,Ideal,Dew,Bubble;
        internal double Flow,Cold,Heat,Work,Electric,Total,Displacement,Residual;
        internal double COP{get{return Cold/Total;}}
        internal double HP{get{return Heat/Total;}}
        internal double Ratio{get{return B.P/A.P;}}
        internal double Quality{get{return D.Q>=0&&D.Q<=1?D.Q:double.NaN;}}
        internal bool Feasible{get{return Evap.Pinch>1e-7&&Cond.Pinch>1e-7;}}
        internal Exchanger Evap,Cond;
        internal int Iterations;
        internal double MatchError;
        internal List<StatePoint>[] Paths=Enumerable.Range(0,4).Select(i=>new List<StatePoint>()).ToArray();
        internal SortedSet<string> Notes=new SortedSet<string>();
        internal DiagramData Dome;
        internal static string[] Components={"压缩机","冷凝器","膨胀阀","蒸发器"};
        internal static string[] Metrics={"制冷 COP","制热 COP","制冷量 (kW)","制热量 (kW)","总电功率 (kW)","排气温度 (°C)","流量 (kg/s)","压力比","阀后干度","蒸发露点 (°C)","冷凝泡点 (°C)","蒸发夹点 (K)","冷凝夹点 (K)","蒸发 UA (kW/K)","冷凝 UA (kW/K)"};
        internal double[] Values(){return new[]{COP,HP,Cold,Heat,Total,B.T-273.15,Flow,Ratio,Quality,Dew.T-273.15,Bubble.T-273.15,Evap.Pinch,Cond.Pinch,Evap.UA,Cond.UA};}
    }
    internal class CycleRow
    {
        internal double X;
        internal CycleSpec Spec;
        internal CycleResult Result;
        internal string Error;
    }

    internal partial class CycleSolver
    {
        readonly string file;
        readonly CancellationToken token;
        CycleResult r;
        string step;
        internal CycleSolver(string id,CancellationToken cancel){file=id;token=cancel;}
        StatePoint Flash(string pair,double a,double b)
        {
            token.ThrowIfCancellationRequested();
            try{
                if(interpolate)return Approximate(pair,a,b);
                var state=RefpropNative.Query(file,pair,a,b,false,true);
                // Mixture PH iterations can return a small enthalpy residual. Reflash with
                // a corrected input and retain only improvements, preserving native results.
                if(pair=="PH"&&state.TwoPhase){
                    double target=b;
                    for(int j=0;j<4&&Math.Abs(state.H-b)>1e-6;j++){
                        target+=b-state.H;
                        var trial=RefpropNative.Query(file,pair,a,target,false,true);
                        if(!trial.TwoPhase||Math.Abs(trial.H-b)>=Math.Abs(state.H-b))break;
                        state=trial;
                    }
                }
                if(!Number.Valid(state.H)||!Number.Valid(state.S)||!Number.Valid(state.D)||!(state.D>0))throw new Exception("物性无效。");
                foreach(string warning in state.Warnings)r.Notes.Add(warning);
                return state;
            }catch(Exception e){throw new InvalidOperationException(step+"    "+e.Message,e);}
        }

        // Reference planes are the two exchanger outlets. The imposed pressure losses are positive.
        CycleResult Evaluate(CycleSpec s,double low,double high,int n)
        {
            token.ThrowIfCancellationRequested();
            r=new CycleResult{Spec=s};
            if(low>=high)throw new Exception("蒸发侧设定须低于冷凝侧。");
            step="蒸发器出口露点";
            var dew=r.Dew=s.Boundary==1?Flash("PQ",low,1):Flash("TQ",low+273.15,1);
            step="冷凝器出口泡点";
            var bubble=r.Bubble=s.Boundary==1?Flash("PQ",high,0):Flash("TQ",high+273.15,0);
            double p2=bubble.P+s.DropC,p4=dew.P+s.DropE;
            if(!(bubble.P>p4&&bubble.T>dew.T))throw new Exception("阀前压力或温度层级无效，请减小蒸发压降或调整工况。");
            step="压缩机吸气";
            var a=r.A=s.SH==0?dew:Flash("TP",dew.T+s.SH,dew.P);
            if(a.Q<1||a.Q==999)throw new Exception("吸气须为饱和蒸气或过热蒸气。");
            step="压缩机等熵排气";
            var ideal=r.Ideal=Flash("PS",p2,a.S);
            if(!(ideal.H>a.H)||Math.Abs(ideal.S-a.S)>.0001)throw new Exception("等熵压缩求解失败。");
            step="压缩机实际排气";
            double h2=a.H+(ideal.H-a.H)*100/s.Isen;
            var b=r.B=Flash("PH",p2,h2);
            if(b.Q<1||b.Q==999||b.S<a.S-1e-5||Math.Abs(b.H-h2)>.001)throw new Exception("排气非干蒸气或压缩过程无效。请检查过热度、压比和效率。");
            step="冷凝器出口";
            var c=r.C=s.SC==0?bubble:Flash("TP",bubble.T-s.SC,bubble.P);
            if(c.Q>0)throw new Exception("阀前未达到液态。");
            step="膨胀阀出口";
            var d=r.D=Flash("PH",p4,c.H);
            if(Math.Abs(d.H-c.H)>.0001||d.S<c.S-1e-5||d.Q>=1)throw new Exception("节流结果无效，阀后须保留液相且满足等焓降压。 Δh="+(d.H-c.H)+" Δs="+(d.S-c.S)+" Q="+d.Q);
            double qc=a.H-d.H,qh=b.H-c.H,w=b.H-a.H;
            if(!(qc>0&&qh>0&&w>0))throw new Exception("单位制冷量、放热量及压缩功均须为正。");
            double flow=r.Flow=s.Mode==0?s.Target/qc:s.Mode==1?s.Target/qh:s.Mode==2?s.Target:
                s.Mode==3?s.Target*1e-6*s.Rpm/60*a.D*s.Vol/100:s.Mode==4?s.Target*s.Drive/100/w:ValveFlow(r,file);
            r.Displacement=flow/a.D*60/s.Rpm*1e6*100/s.Vol;
            r.Cold=flow*qc;r.Heat=flow*qh;r.Work=flow*w;
            r.Electric=r.Work*100/s.Drive;r.Total=r.Electric+s.Aux;
            r.Residual=r.Heat-r.Cold-r.Work;
            if(!Number.Valid(r.Total)||!Number.Valid(r.Heat)||!Number.Valid(r.Displacement)||!(r.Total>0&&flow>0)||Math.Abs(r.Residual)>1e-6*Math.Max(1,r.Heat))
                throw new Exception("流量无效或能量衡算未通过。");
            if(d.Q<0)r.Notes.Add("阀后为过冷液体，干度无定义。");
            if(s.SH==0)r.Notes.Add("饱和吸气，未留过热裕度。");
            if(s.SC==0)r.Notes.Add("饱和液体进阀，未留过冷裕度。");
            r.Cond=Exchange(false,b,c,s.Sink,s.CC,n);
            r.Evap=Exchange(true,d,a,s.Source,s.CE,n);
            if(!r.Feasible)r.Notes.Add("二次侧存在温差交叉或零夹点。当前负荷无法在给定外部条件下实现，相关 UA 无效。");
            return r;
        }

        // f is the fraction of duty transferred along refrigerant flow. Locate the exact saturation
        // transitions under the linear p(f) assumption, including zeotropic glide.
        double Transition(StatePoint start,StatePoint end,int q,SortedDictionary<double,StatePoint> nodes)
        {
            double lo=0,hi=1,dh=end.H-start.H;
            double fl=(Flash("PQ",start.P,q).H-start.H)/dh;
            double fh=(Flash("PQ",end.P,q).H-end.H)/dh;
            if(fl<=1e-8)return 0;
            if(fh>=-1e-8)return 1;
            for(int i=0;i<32;i++){
                double f=lo+(hi-lo)*fl/(fl-fh);
                var sat=Flash("PQ",start.P+f*(end.P-start.P),q);
                double err=(sat.H-start.H)/dh-f;
                if(Math.Abs(err)<1e-8){nodes[f]=sat;return f;}
                if(err>0){lo=f;fl=err;}else{hi=f;fh=err;}
            }
            throw new Exception(step+" 相区分界迭代未收敛。");
        }
        Exchanger Exchange(bool evap,StatePoint start,StatePoint end,double input,double cap,int n)
        {
            step=evap?"蒸发器分段":"冷凝器分段";
            double sign=evap?1:-1;
            var x=new Exchanger{Duty=evap?r.Cold:r.Heat,In=input};
            x.Out=input-sign*x.Duty/cap;
            var path=r.Paths[evap?3:1];
            var nodes=new SortedDictionary<double,StatePoint>{{0,start},{1,end}};
            double f1=Transition(start,end,evap?0:1,nodes);
            double f2=Transition(start,end,evap?1:0,nodes);
            if(f2<f1)throw new Exception(step+" 相区顺序异常，请检查压力。");
            x.Gas=x.Duty*(evap?1-f2:f1);x.Liquid=x.Duty*(evap?f1:1-f2);x.Latent=x.Duty*(f2-f1);
            StatePoint liq=null,vap=null;
            if((interpolate||exactPass)&&Math.Abs(start.P-end.P)<1e-9&&file.EndsWith(".FLD",StringComparison.OrdinalIgnoreCase)){
                liq=Flash("PQ",start.P,0);vap=Flash("PQ",start.P,1);
                if(Math.Abs(liq.T-vap.T)>1e-7)liq=null;
            }
            for(int i=1;i<n;i++){
                double f=(double)i/n;
                if(Math.Abs(f-f1)<1e-7||Math.Abs(f-f2)<1e-7)continue;
                nodes[f]=Interior(start.P+f*(end.P-start.P),start.H+f*(end.H-start.H),liq,vap);
            }
            double prev=0,last=0;
            foreach(var node in nodes){
                double f=node.Key,other=input-sign*(1-f)*x.Duty/cap;
                double delta=sign*(other-(node.Value.T-273.15));
                path.Add(node.Value);x.Other.Add(other);x.Fraction.Add(f);
                x.Pinch=Math.Min(x.Pinch,delta);
                if(delta<=1e-7)x.UA=double.NaN;
                else if(f>0&&prev>0){
                    double lm=Math.Abs(delta-prev)<1e-8?(delta+prev)/2:(delta-prev)/Math.Log(delta/prev);
                    x.UA+=(f-last)*x.Duty/lm;
                }
                prev=delta;last=f;
            }
            return x;
        }
        static double Error(CycleResult v,CycleSpec s){
            if(!v.Feasible)return double.PositiveInfinity;
            return Math.Max(Math.Abs(v.Evap.UA/s.UE-1),Math.Abs(v.Cond.UA/s.UC-1));
        }

        // Solve two positive-UA equations with a finite-difference Jacobian and a damped step.
        CycleResult Match(CycleSpec s,int n,Action<string> report)
        {
            double t=s.Low,u=s.High;
            CycleResult cur=null;
            for(int j=0;j<9;j++){
                cur=Evaluate(s,t,u,n);
                if(cur.Feasible)break;
                if(cur.Evap.Pinch<=1e-7)t-=Math.Min(10,1-cur.Evap.Pinch);
                if(cur.Cond.Pinch<=1e-7)u+=Math.Min(10,1-cur.Cond.Pinch);
            }
            if(!cur.Feasible)throw new Exception("未找到正传热温差初值，请调整外侧流率、入口温度或负荷。");
            for(int it=0;it<24;it++){
                double err=Error(cur,s);
                if(err<.0001){cur.Iterations=it;cur.MatchError=err;return cur;}
                if(report!=null)report("两器匹配    第 "+(it+1)+" 次迭代    最大 UA 相对偏差 "+Number.Show(err*100,4)+" %");
                const double dt=.02;
                var e=Evaluate(s,t-dt,u,n);var c=Evaluate(s,t,u+dt,n);
                double a=(cur.Evap.UA-e.Evap.UA)/dt,b=(c.Evap.UA-cur.Evap.UA)/dt;
                double g=(cur.Cond.UA-e.Cond.UA)/dt,d=(c.Cond.UA-cur.Cond.UA)/dt;
                double det=a*d-b*g;
                if(!Number.Valid(det)||Math.Abs(det)<1e-14)break;
                double m=s.UE-cur.Evap.UA,k=s.UC-cur.Cond.UA;
                double dx=(d*m-b*k)/det,dy=(a*k-g*m)/det;
                bool ok=false;
                for(double f=Math.Min(1,12/Math.Max(Math.Abs(dx),Math.Abs(dy)));f>1e-5;f/=2){
                    try{
                        var trial=Evaluate(s,t+dx*f,u+dy*f,n);
                        if(Error(trial,s)<err){cur=trial;t+=dx*f;u+=dy*f;ok=true;break;}
                    }catch(OperationCanceledException){throw;}catch(Exception){continue;}
                }
                if(!ok)break;
            }
            throw new Exception("两器 UA 匹配未收敛，请先用指定温度模式核对所需 UA、负荷及初值。");
        }

        internal CycleResult Run(CycleSpec s,bool plots,Action<string> report=null)
        {
            int epoch=RefpropNative.ReferenceEpoch;
            s.Validate();
            r=s.Boundary==2?Matched(s,report):Evaluate(s,s.Low,s.High,24);
            CheckValve(r,file);
            RefpropNative.EnsureEpoch(epoch);
            if(!plots)return r;
            if(report!=null)report("追踪压缩、等焓节流路径与相界线…");
            r.Paths[0].Add(r.A);r.Paths[2].Add(r.C);
            for(int i=1;i<20;i++){
                double f=i/20.0;
                step="压缩路径";
                double p=r.A.P*Math.Pow(r.Ratio,f);
                double h=r.A.H+(Flash("PS",p,r.A.S).H-r.A.H)*100/s.Isen;
                var mid=Flash("PH",p,h);
                if(mid.Q<1)r.Notes.Add("估算压缩路径经过湿区，请提高吸气过热度并检查工质。");
                r.Paths[0].Add(mid);
                step="节流路径";
                r.Paths[2].Add(Flash("PH",r.C.P*Math.Pow(r.D.P/r.C.P,f),r.C.H));
            }
            r.Paths[0].Add(r.B);r.Paths[2].Add(r.D);
            try{
                var cfg=new DiagramInput{File=file,Envelope=true,Count=56,MinT=Math.Max(1,Math.Min(r.D.T,r.Dew.T)-12)};
                r.Dome=Analysis.Build(cfg,token,msg=>{});
                if(r.Dome.Dropped>0)r.Notes.Add("部分饱和边界未收敛，图中已断开。");
                r.Notes.UnionWith(r.Dome.Warnings);
            }catch(OperationCanceledException){throw;}catch(Exception ex){r.Notes.Add("未绘制背景饱和线    "+ex.Message);}
            RefpropNative.EnsureEpoch(epoch);
            return r;
        }
        internal static List<double[]> ValveCurve(string text){
            var data=new List<double[]>();
            foreach(var row in text.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)){
                if(string.IsNullOrWhiteSpace(row))continue;
                var fields=row.Split(new[]{' ','\t',',','，',';'},StringSplitOptions.RemoveEmptyEntries);
                if(fields.Length!=2)throw new Exception("每行应有两列数字，分别为开度 % 和流量 kg/h。");
                double x=Number.Parse(fields[0],"开度"),y=Number.Parse(fields[1],"流量");
                if(x<0||x>100||y<0||data.Count>0&&(x<=data.Last()[0]||y<=data.Last()[1]))
                    throw new Exception("开度须在 0 到 100 之间，流量非负，两列均须严格递增。");
                data.Add(new[]{x,y});
            }
            if(data.Count<2||data.Count>500)throw new Exception("请提供 2 到 500 行标定点。");
            return data;
        }
        internal static bool SameValve(CycleResult v,string file){
            return v.Spec.ValveFluid==file&&Math.Abs(v.Spec.ValveHigh-v.C.P)<=.01&&Math.Abs(v.Spec.ValveLow-v.D.P)<=.01&&Math.Abs(v.Spec.ValveTemperature-v.C.T)<=.01;
        }
        static double ValveFlow(CycleResult v,string file){
            if(!SameValve(v,file))throw new Exception("请切换到制冷量模式，按当前工质和阀前后工况重新标定。");
            var points=ValveCurve(v.Spec.ValveData);
            double x=v.Spec.Target;
            for(int i=1;i<points.Count;i++){
                var a=points[i-1];var b=points[i];
                if(x<a[0]||x>b[0])continue;
                double flow=(a[1]+(x-a[0])*(b[1]-a[1])/(b[0]-a[0]))/3600;
                if(flow<=0)throw new Exception("阀门流量为零，无法形成循环。");
                return flow;
            }
            throw new Exception("设定开度超出阀门标定范围，请调整输入。");
        }
        internal static void CheckValve(CycleResult v,string file){
            var s=v.Spec;v.Opening=double.NaN;v.ValveNote="";
            if(string.IsNullOrWhiteSpace(s.ValveData))return;
            if(s.Mode==5){v.Opening=s.Target;return;}
            if(!SameValve(v,file)){
                v.ValveNote="阀前后工况或工质与标定条件不符，未估算开度。";
            }else{
                var data=ValveCurve(s.ValveData);
                double flow=v.Flow*3600;
                for(int i=1;i<data.Count;i++){
                    var a=data[i-1];var b=data[i];
                    if(flow<a[1]||flow>b[1])continue;
                    v.Opening=a[0]+(flow-a[1])*(b[0]-a[0])/(b[1]-a[1]);
                    return;
                }
                v.ValveNote="所需流量超出阀门标定范围，未外推开度。";
            }
            v.Notes.Add(v.ValveNote);
        }
        internal List<CycleRow> Sweep(CycleSpec s,int index,double from,double to,int count,Action<string> report)
        {
            if(!s.Allowed(index)||count<2||count>101||from==to)throw new Exception("请核对扫描变量、起止值和点数。");
            var rows=new List<CycleRow>();
            for(int i=0;i<count;i++){
                token.ThrowIfCancellationRequested();
                var row=new CycleRow{X=from+(to-from)*i/(count-1),Spec=s.Copy()};
                row.Spec.Vary(index,row.X);rows.Add(row);
                report("变工况计算    "+(i+1)+" / "+count);
                try{row.Result=Run(row.Spec,false);}
                catch(OperationCanceledException){throw;}catch(Exception ex){row.Error=ex.Message;}
            }
            return rows;
        }
    }
}


