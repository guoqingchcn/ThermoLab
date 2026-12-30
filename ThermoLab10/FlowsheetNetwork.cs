using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;

namespace RefpropQuery
{
    // JSON ports and anchor indices are zero based. Id is a stable display label.
    internal sealed class NetStream
    {
        public int Id;
        public string Name,File;
        public double Flow,P,H;
        internal StatePoint State;
        internal double SpecificExergy;
    }

    internal sealed class NetAnchor
    {
        public string Kind;
        public int Stream;
        public double Value;
    }

    internal sealed class UnitSpec
    {
        public string Type,Name,Mode="Offset";
        public int[] In,Out;
        public bool CustomPos;
        public float PosX,PosY;
        public double Drop=0,ColdDrop=0,Efficiency=.75,Drive=1,Vol=.82,Rpm=2900,Displacement=0;
        public double Offset=5,Duty=0,UA=1,External=12,Capacity=2.1,Effect=.55,Ratio=0;
        public bool Evaporator=false,EqualPressure=false;
    }

    internal sealed class FlowsheetNetwork
    {
        public string Name,Reference;
        public double Auxiliary;
        public bool Fast;
        public bool Designed;
        public string DraftFile;
        internal bool Seeded;
        public NetStream[] Streams;
        public List<UnitSpec> Units=new List<UnitSpec>();
        public List<NetAnchor> Anchors=new List<NetAnchor>();
        internal NetComponent[] Components;
        internal int Iterations,Equations,Unknowns;
        internal double Norm,Cold,Heat,Work,Electric,ExergyResidual,EnergyResidual;
        internal bool Converged;
        internal double TotalDestroyed {get{return Auxiliary+Components.Sum(c=>c.ExergyLossKW);}}
        internal double COP {get{return Cold/(Electric+Auxiliary);}}
        internal FlowsheetNetwork Copy(){
            var json=new JavaScriptSerializer();
            return json.Deserialize<FlowsheetNetwork>(json.Serialize(this));
        }
        internal static readonly string[] Templates={"标准四部件","双温区并联双蒸发器","生活热水串联双冷凝器","分流内回热与副冷却"};
        internal void Anchor(string kind,int index,double value){
            Anchors.Add(new NetAnchor{Kind=kind,Stream=index,Value=value});
        }
        UnitSpec Add(string type,string name,int i,int o,int i2=-1,int o2=-1){
            var u=new UnitSpec{Type=type,Name=name,In=i2<0?new[]{i}:new[]{i,i2},Out=o2<0?new[]{o}:new[]{o,o2}};
            Units.Add(u);
            return u;
        }
        UnitSpec Exchange(string name,int i,int o,bool evap,double ext,double cap){
            var u=Add("Exchanger",name,i,o);
            u.Evaporator=evap;u.External=ext;u.Capacity=cap;
            return u;
        }

        internal static FlowsheetNetwork Create(int index,string file){
            var g=new FlowsheetNetwork{Name=Templates[index],Reference=RefpropNative.ReferenceState};
            bool dual=index==1,water=index==2;
            double lo=dual?-20:0,hi=water?60:40;
            var l=RefpropNative.Query(file,"TQ",lo+273.15,1,false,true);
            var h=RefpropNative.Query(file,"TQ",hi+273.15,0,false,true);
            var a=RefpropNative.Query(file,"TP",l.T+5,l.P,false,true);
            var c=RefpropNative.Query(file,"TP",h.T-5,h.P,false,true);
            double discharge=a.H+(RefpropNative.Query(file,"PS",h.P,a.S,false,true).H-a.H)/.75;
            var list=new List<NetStream>();
            Action<string,double,double,double> stream=(name,p,enthalpy,m)=>list.Add(
                new NetStream{Id=list.Count+1,Name=name,File=file,P=p,H=enthalpy,Flow=m});
            stream("吸气",l.P,a.H,.06);
            stream("排气",h.P,discharge,.06);
            stream("冷凝液",h.P,c.H,.06);
            g.Add("Compressor","压缩机",0,1);
            if(water){
                stream("回收器出口",h.P,discharge-25,.06);
                var recovery=g.Exchange("热水回收器",1,3,false,20,.05);
                recovery.Mode="Duty";recovery.Duty=-1.85;
            }
            g.Exchange(water?"主冷凝器":"冷凝器",water?3:1,2,false,25,2.8);
            g.Anchor("BubbleC",2,hi);
            if(dual){
                var mid=RefpropNative.Query(file,"TQ",275.15,1,false,true);
                var warm=RefpropNative.Query(file,"TP",mid.T+5,mid.P,false,true);
                stream("冷藏进液",h.P,c.H,.035);
                stream("冷冻进液",h.P,c.H,.025);
                stream("冷藏阀后",mid.P,c.H,.035);
                stream("冷藏回气",mid.P,warm.H,.035);
                stream("背压阀后",l.P,warm.H,.035);
                stream("冷冻阀后",l.P,c.H,.025);
                stream("冷冻回气",l.P,a.H,.025);
                g.Add("Splitter","分流器",2,3,-1,4);
                g.Add("Valve","冷藏膨胀阀",3,5);
                g.Exchange("冷藏蒸发器",5,6,true,12,1.8);
                g.Add("Regulator","背压调节阀",6,7);
                g.Add("Valve","冷冻膨胀阀",4,8);
                g.Exchange("冷冻蒸发器",8,9,true,-10,1.8);
                g.Add("Mixer","混合器",7,0,9).EqualPressure=true;
                g.Anchor("DewC",6,2);g.Anchor("DewC",9,lo);
                g.Anchor("Heat",6,4);g.Anchor("Heat",9,3);
            }else if(index==3){
                stream("回热进液",h.P,c.H,.036);
                stream("旁通液",h.P,c.H,.024);
                stream("回热出液",h.P,c.H-20,.036);
                stream("混合液",h.P,c.H-12,.06);
                stream("副冷出液",h.P,c.H-18,.06);
                stream("阀后",l.P,c.H-18,.06);
                stream("回热进气",l.P,a.H,.06);
                g.Add("Splitter","分流器",2,3,-1,4).Ratio=.6;
                g.Add("Regenerator","内回热器",3,5,9,0);
                g.Add("Mixer","混合器",5,6,4);
                var sub=g.Exchange("副冷却器",6,7,false,8,1);
                sub.Mode="Duty";sub.Duty=-.35;
                g.Add("Valve","膨胀阀",7,8);
                g.Exchange("蒸发器",8,9,true,12,2.1);
                g.Anchor("DewC",9,lo);g.Anchor("Heat",9,10);
            }else{
                int k=list.Count;
                stream("阀后",l.P,c.H,.06);
                g.Add("Valve","膨胀阀",2,k);
                g.Exchange("蒸发器",k,0,true,12,2.1);
                g.Anchor("DewC",0,lo);g.Anchor("Heat",0,10);
                if(!water){g.Auxiliary=.15;g.Units[0].Drive=.92;}
            }
            g.Streams=list.ToArray();
            return g;
        }
    }

    // Cache exact inputs only, local to a solve. Differencing unrelated columns
    // then costs no additional REFPROP calls.
    internal sealed class NetFlash
    {
        internal readonly CancellationToken Token;
        readonly int epoch=RefpropNative.ReferenceEpoch;
        readonly Dictionary<string,StatePoint> cache=new Dictionary<string,StatePoint>();
        readonly FastFluidTable table;
        internal NetFlash(CancellationToken token,FastFluidTable proxy=null){Token=token;table=proxy;}
        StatePoint Flash(string file,string pair,double x,double y){
            if(table!=null&&file==table.File){
                switch(pair){
                    case "PH":return table.EvalPH(x,y);
                    case "PS":return table.EvalPS(x,y);
                    case "PQ":return table.EvalPQ(x,y);
                    case "TP":return table.EvalTP(x,y);
                    case "TQ":return table.EvalTQ(x,y);
                }
            }
            return RefpropNative.Query(file,pair,x,y,false,true);
        }
        internal void ReleaseCache(){cache.Clear();}
        internal StatePoint Get(string file,string pair,double x,double y){
            Token.ThrowIfCancellationRequested();
            RefpropNative.EnsureEpoch(epoch);
            string key=file+"|"+pair+x.ToString("R",Number.Inv)+"/"+y.ToString("R",Number.Inv);
            StatePoint z;
            if(cache.TryGetValue(key,out z))return z;
            z=Flash(file,pair,x,y);
            if(!Number.Valid(z.S)||!Number.Valid(z.H)||!(z.D>0))throw new Exception("无效的物性状态 "+pair);
            if(cache.Count>10000)cache.Clear();
            cache.Add(key,z);return z;
        }
        internal StatePoint PH(NetStream a){return Get(a.File,"PH",a.P,a.H);}
    }

    internal abstract class NetComponent
    {
        internal UnitSpec U;
        internal NetFlash F;
        internal int[] In,Out;
        internal bool[] OmitMass=new bool[2];
        internal double WorkKW,HeatKW,SgenWK,ExergyLossKW,ShaftKW,ExternalExergy;
        internal Exchanger Detail;
        internal List<List<StatePoint>> Paths=new List<List<StatePoint>>();
        internal static NetComponent Make(UnitSpec u,NetFlash f){
            NetComponent c;
            switch(u.Type){
                case "Compressor":c=new CompressorUnit();break;
                case "Exchanger":c=new ExchangerUnit();break;
                case "Valve":c=new ValveUnit();break;
                case "Regenerator":c=new RegeneratorUnit();break;
                case "Splitter":c=new SplitterUnit();break;
                case "Mixer":c=new MixerUnit();break;
                case "Regulator":c=new PressureRegulatorUnit();break;
                default:throw new Exception("未知设备 "+u.Type);
            }
            c.U=u;c.In=u.In;c.Out=u.Out;c.F=f;
            if(u.In==null||u.Out==null||u.In.Length!=(c is MixerUnit||c is RegeneratorUnit?2:1)||
                u.Out.Length!=(c is SplitterUnit||c is RegeneratorUnit?2:1))throw new Exception(u.Name+" 端口数不匹配");
            if(u.Drop<0||u.ColdDrop<0)throw new Exception(u.Name+" 压降不能为负");
            return c;
        }
        internal abstract void AddEquations(NetStream[] streams,List<double> residuals);
        protected void Mass(List<double> r,double value,int side=0){if(!OmitMass[side])r.Add(value/.05);}
        internal virtual void Finish(NetStream[] s){
            var a=s[In[0]];var b=s[Out[0]];
            double entropy=Out.Sum(k=>s[k].Flow*s[k].State.S)-In.Sum(k=>s[k].Flow*s[k].State.S);
            if(this is CompressorUnit){
                if(b.P<=a.P||a.State.Q<.999999||b.State.Q<.999999)throw new Exception(U.Name+" 要求干蒸气压缩且排压高于吸压");
                ShaftKW=a.Flow*(b.H-a.H);WorkKW=ShaftKW/U.Drive;
                entropy+=(WorkKW-ShaftKW)/298.15;
            }
            if(this is ValveUnit&&b.P>a.P+1e-6)throw new Exception(U.Name+" 不能升压，请在高压支路降压汇合");
            if(this is ExchangerUnit){
                HeatKW=a.Flow*(b.H-a.H);
                Detail=((ExchangerUnit)this).Profile(a,b,true);
                if(!(Detail.Pinch>1e-7))throw new Exception(U.Name+" 逆流夹点非正，请调整外侧温度、热容流率或负荷");
                double ds=U.Capacity*Math.Log((Detail.Out+273.15)/(Detail.In+273.15));
                entropy+=ds;ExternalExergy=-HeatKW-298.15*ds;
            }
            SgenWK=entropy*1000;ExergyLossKW=298.15*entropy;
            if(!Number.Valid(entropy)||entropy< -1e-7)throw new Exception(U.Name+" 熵产为负或无效，请检查边界条件");
            if(Detail!=null)return;
            for(int j=0;j<Math.Max(In.Length,Out.Length);j++){
                var x=s[In[Math.Min(j,In.Length-1)]];var y=s[Out[Math.Min(j,Out.Length-1)]];
                var path=new List<StatePoint>{x.State};Paths.Add(path);
                if(this is CompressorUnit||this is ValveUnit||this is RegeneratorUnit)
                    for(int i=1;i<12;i++){
                        double t=i/12.0,p=x.P*Math.Pow(y.P/x.P,t);
                        double h=this is CompressorUnit?x.H+(F.Get(x.File,"PS",p,x.State.S).H-x.H)/U.Efficiency:x.H+t*(y.H-x.H);
                        path.Add(F.Get(x.File,"PH",p,h));
                    }
                path.Add(y.State);
            }
        }
    }

    internal sealed class CompressorUnit:NetComponent
    {
        internal override void AddEquations(NetStream[] s,List<double> r){
            if(!(U.Efficiency>0&&U.Efficiency<=1&&U.Drive>0&&U.Drive<=1&&U.Displacement>=0&&U.Vol>0&&U.Vol<=1&&U.Rpm>0))
                throw new Exception(U.Name+" 效率、转速或排量无效");
            var a=s[In[0]];var b=s[Out[0]];var z=F.PH(a);
            Mass(r,b.Flow-a.Flow);
            r.Add((b.H-a.H-(F.Get(a.File,"PS",b.P,z.S).H-a.H)/U.Efficiency)/100);
            if(U.Displacement>0)r.Add((a.Flow-U.Displacement*1e-6*U.Rpm/60*z.D*U.Vol)/.05);
        }
    }

    internal class ValveUnit:NetComponent
    {
        internal override void AddEquations(NetStream[] s,List<double> r){
            var a=s[In[0]];var b=s[Out[0]];
            Mass(r,b.Flow-a.Flow);r.Add((b.H-a.H)/100);
        }
    }
    // The back-pressure valve throttles the warmer branch to the suction header.
    internal sealed class PressureRegulatorUnit:ValveUnit {}

    internal sealed class SplitterUnit:NetComponent
    {
        internal override void AddEquations(NetStream[] s,List<double> r){
            var a=s[In[0]];
            Mass(r,a.Flow-s[Out[0]].Flow-s[Out[1]].Flow);
            foreach(int k in Out){r.Add((s[k].P-a.P)/500);r.Add((s[k].H-a.H)/100);}
            if(U.Ratio<0||U.Ratio>=1)throw new Exception("分流比例须在 [0,1) 内，0 表示由支路负荷决定");
            if(U.Ratio>0)r.Add((s[Out[0]].Flow-a.Flow*U.Ratio)/.05);
        }
    }
    internal sealed class MixerUnit:NetComponent
    {
        internal override void AddEquations(NetStream[] s,List<double> r){
            var a=s[In[0]];var b=s[In[1]];var c=s[Out[0]];
            Mass(r,a.Flow+b.Flow-c.Flow);
            r.Add((c.P-(U.EqualPressure?a.P:Math.Min(a.P,b.P)))/500);
            if(U.EqualPressure)r.Add((a.P-b.P)/500);
            r.Add((a.Flow*(a.H-c.H)+b.Flow*(b.H-c.H))/10);
        }
    }
    internal sealed class RegeneratorUnit:NetComponent
    {
        internal override void Finish(NetStream[] s){
            var h=s[In[0]];var c=s[In[1]];var x=s[Out[0]];var y=s[Out[1]];
            Func<double,double> gap=z=>F.Get(h.File,"PH",x.P+z*(h.P-x.P),x.H+z*(h.H-x.H)).T-
                F.Get(c.File,"PH",c.P+z*(y.P-c.P),c.H+z*(y.H-c.H)).T;
            double prev=gap(0),last=prev,min=prev;
            for(int j=1;j<=64;j++){
                double v=gap(j/64.0);
                if(j>1&&last<=prev&&last<v){
                    double z=AdvCycleSolver.Maximize(a=>-gap(a),(j-2)/64.0,j/64.0,(j-1)/64.0,1e-7);
                    min=Math.Min(min,gap(z));
                }
                min=Math.Min(min,v);prev=last;last=v;
            }
            if(!(min>1e-6))throw new InvalidOperationException(U.Name+" 回热夹点非正或裕量不足");
            base.Finish(s);
        }
        internal override void AddEquations(NetStream[] s,List<double> r){
            var h=s[In[0]];var c=s[In[1]];var x=s[Out[0]];var y=s[Out[1]];
            Mass(r,x.Flow-h.Flow);Mass(r,y.Flow-c.Flow,1);
            r.Add((x.P-h.P+U.Drop)/500);r.Add((y.P-c.P+U.ColdDrop)/500);
            double hot=h.Flow*(h.H-x.H),cold=c.Flow*(y.H-c.H);
            r.Add((hot-cold)/10);
            if(U.Effect<0||U.Effect>1)throw new Exception("回热效能须在 0 到 1 之间");
            double limit=Math.Min(h.Flow*(h.H-F.Get(h.File,"TP",F.PH(c).T,x.P).H),
                c.Flow*(F.Get(c.File,"TP",F.PH(h).T,y.P).H-c.H));
            if(limit<0)throw new Exception("回热器冷热侧入口条件无效");
            r.Add((hot-U.Effect*limit)/10);
        }
    }
    internal sealed class ExchangerUnit:NetComponent
    {
        internal override void AddEquations(NetStream[] s,List<double> r){
            var a=s[In[0]];var b=s[Out[0]];
            if(!(U.Capacity>0&&U.External> -273.15))throw new Exception(U.Name+" 外侧边界无效");
            Mass(r,b.Flow-a.Flow);r.Add((b.P-a.P+U.Drop)/500);
            switch(U.Mode){
                case "Offset":
                    if(U.Offset<0)throw new Exception("过热或过冷度不能为负");
                    var sat=F.Get(b.File,"PQ",b.P,U.Evaporator?1:0);
                    double goal=U.Offset==0?sat.H:F.Get(b.File,"TP",sat.T+(U.Evaporator?1:-1)*U.Offset,b.P).H;
                    r.Add((b.H-goal)/100);break;
                case "Duty":r.Add((a.Flow*(b.H-a.H)-U.Duty)/10);break;
                case "UA":
                    if(!(U.UA>0))throw new Exception("UA 必须为正");
                    r.Add(Profile(a,b,false).UA/U.UA-1);break;
                default:throw new Exception("换热边界须为 Offset、Duty 或 UA");
            }
        }

        // Integrate dQ/deltaT counter-currently, inserting saturation crossings
        // so the pinch and phase duties include partially condensed outlets.
        internal Exchanger Profile(NetStream a,NetStream b,bool save){
            double dh=b.H-a.H,dp=b.P-a.P,sign=U.Evaporator?1:-1;
            if(sign*dh<=0)throw new Exception(U.Name+" 换热方向与设备设定不符");
            var x=new Exchanger{Duty=Math.Abs(dh)*a.Flow,In=U.External,Out=U.External-dh*a.Flow/U.Capacity};
            var nodes=new SortedDictionary<double,StatePoint>();
            for(int i=0;i<=24;i++){
                double t=i/24.0;
                nodes[t]=F.Get(a.File,"PH",a.P+dp*t,a.H+dh*t);
            }
            double[] ends=new double[2];
            for(int j=0;j<2;j++){
                int q=U.Evaporator?j:1-j;
                double l=0,h=1;
                double fl=(F.Get(a.File,"PQ",a.P,q).H-a.H)/dh,fh=(F.Get(a.File,"PQ",b.P,q).H-b.H)/dh;
                if(fl<=0){ends[j]=0;continue;}
                if(fh>=0){ends[j]=1;continue;}
                for(int k=0;k<32;k++){
                    double t=l+(h-l)*fl/(fl-fh);
                    var z=F.Get(a.File,"PQ",a.P+t*dp,q);
                    double d=(z.H-a.H)/dh-t;
                    if(Math.Abs(d)<1e-9){nodes[t]=z;ends[j]=t;break;}
                    if(k==31)throw new Exception(U.Name+" 相界迭代失败");
                    if(d>0){l=t;fl=d;}else{h=t;fh=d;}
                }
            }
            x.Gas=x.Duty*(U.Evaporator?1-ends[1]:ends[0]);
            x.Liquid=x.Duty*(U.Evaporator?ends[0]:1-ends[1]);
            x.Latent=x.Duty*(ends[1]-ends[0]);
            double last=0,prev=0;
            foreach(var n in nodes){
                double ext=x.Out+n.Key*(x.In-x.Out),delta=sign*(ext+273.15-n.Value.T);
                x.Fraction.Add(n.Key);x.Other.Add(ext);
                x.Pinch=Math.Min(x.Pinch,delta);
                if(delta<=1e-7)throw new Exception(U.Name+" 外侧温差交叉，请调整入口温度、热容流率或初值");
                if(n.Key>0)x.UA+=x.Duty*(n.Key-last)*(Math.Abs(delta-prev)<1e-8?2/(delta+prev):Math.Log(delta/prev)/(delta-prev));
                last=n.Key;prev=delta;
            }
            if(save)Paths.Add(nodes.Values.ToList());
            return x;
        }
    }

    internal sealed class NetworkSolver
    {
        readonly FlowsheetNetwork g;
        readonly NetStream[] s;
        readonly NetFlash f;
        NetComponent[] source;
        internal NetworkSolver(FlowsheetNetwork graph,CancellationToken token,FastFluidTable proxy=null){
            g=graph;s=g.Streams;f=new NetFlash(token,proxy);
        }
        // In a closed circuit the sum of all continuity rows vanishes. Remove
        // one row per connected mass circuit, treating recuperator sides separately.
        internal void Prepare(bool requireSquare=true){
            if(s==null||s.Length<2||s.Length>300||g.Units==null||g.Anchors==null||!Number.Valid(g.Auxiliary)||g.Auxiliary<0)
                throw new Exception("检查流股数 (2–300)、设备、约束及辅机功率");
            if(s.Any(a=>a==null||string.IsNullOrWhiteSpace(a.File)||string.IsNullOrWhiteSpace(a.Name))||
                s.Select(a=>a.Id).Distinct().Count()!=s.Length)throw new Exception("流股编号须唯一，名称与工质不能为空");
            foreach(var u in g.Units)
                if(new[]{u.Drop,u.ColdDrop,u.Efficiency,u.Drive,u.Vol,u.Rpm,u.Displacement,u.Offset,u.Duty,
                    u.UA,u.External,u.Capacity,u.Effect,u.Ratio}.Any(v=>!Number.Valid(v)))
                    throw new ArgumentException(u.Name+" 参数非有限");
            if(s.Any(v=>!Number.Valid(v.Flow)||!Number.Valid(v.P)||!Number.Valid(v.H)))
                throw new ArgumentException("流股初值非有限");
            g.Components=g.Units.Select(u=>NetComponent.Make(u,f)).ToArray();
            source=new NetComponent[s.Length];
            var sink=new bool[s.Length];
            int[] group=Enumerable.Range(0,s.Length).ToArray();
            foreach(var c in g.Components){
                if(c.In.Concat(c.Out).Any(i=>i<0||i>=s.Length))throw new Exception(c.U.Name+" 流股索引越界");
                foreach(int i in c.In){if(sink[i])throw new Exception("重复入口流股 "+s[i].Id);sink[i]=true;}
                foreach(int i in c.Out){if(source[i]!=null)throw new Exception("重复出口流股 "+s[i].Id);source[i]=c;}
                for(int j=0;j<c.In.Length;j++)for(int k=0;k<c.Out.Length;k++){
                    if(c is RegeneratorUnit&&j!=k)continue;
                    int a=c.In[j],b=c.Out[k];
                    if(s[a].File!=s[b].File)throw new Exception(c.U.Name+" 同一流路工质不一致");
                    int old=group[b];
                    for(int l=0;l<s.Length;l++)if(group[l]==old)group[l]=group[a];
                }
            }
            if(source.Contains(null)||sink.Contains(false))throw new Exception("未闭合，每条流股必须各连接一个输出端口和一个输入端口");
            var seen=new HashSet<int>();
            int count=0;
            foreach(var c in g.Components){
                var u=c.U;
                for(int j=0;j<(c is RegeneratorUnit?2:1);j++)
                    if(seen.Add(group[c.In[j]]))c.OmitMass[j]=true;else count++;
                count+=c is CompressorUnit?(u.Displacement>0?2:1):c is ExchangerUnit?2:
                    c is RegeneratorUnit?4:c is SplitterUnit?(u.Ratio>0?5:4):c is MixerUnit?(u.EqualPressure?3:2):1;
            }
            foreach(var a in g.Anchors){
                if(a.Stream<0||a.Stream>=s.Length||!Number.Valid(a.Value))throw new Exception("锚点索引或值无效");
                if(a.Kind=="Heat"&&!(source[a.Stream] is ExchangerUnit))throw new Exception("负荷锚点须指向换热器出口");
                if(a.Kind=="Heat"&&source[a.Stream].U.Mode=="Duty")
                    throw new Exception(source[a.Stream].U.Name+" 已指定换热量，请把重复的负荷锚点改为流量或出口焓约束。");
            }
            g.Unknowns=3*s.Length;g.Equations=count+g.Anchors.Count;
            if(g.Unknowns==g.Equations)CheckIndependence();
            if(!requireSquare)return;
            if(g.Unknowns!=g.Equations)throw new Exception("网络自由度"+(g.Unknowns>g.Equations?"欠定":"超定")+
                "，未知数 "+g.Unknowns+"，独立方程 "+g.Equations+"，请"+(g.Unknowns>g.Equations?"增加":"移除")+
                Math.Abs(g.Unknowns-g.Equations)+" 个约束（压力、流量或负荷）");
        }
        // Eliminate linear equalities first, including the affine pressure
        // offsets. A zero row with a nonzero RHS is inconsistent.
        void CheckIndependence(){
            int n=s.Length;
            var basis=new double[3*n][];
            Action<double[],string> insert=delegate(double[] row,string label){
                for(int j=0;j<3*n;j++){
                    double v=row[j];
                    if(Math.Abs(v)<1e-12)continue;
                    if(basis[j]==null){
                        for(int k=j;k<=3*n;k++)row[k]/=v;
                        basis[j]=row;return;
                    }
                    for(int k=j;k<=3*n;k++)row[k]-=v*basis[j][k];
                }
                throw new InvalidOperationException(label+(Math.Abs(row[3*n])>1e-8?" 冲突":" 重复")+"约束，子图欠定");
            };
            Action<int,int,int,double> link=(i,j,col,offset)=>{
                var row=new double[3*n+1];row[3*i+col]++;row[3*j+col]--;row[3*n]=offset;
                insert(row,s[i].Name);
            };
            int[] groups=Enumerable.Range(0,n).ToArray();
            var balance=new int[n];
            foreach(var unit in g.Components){
                var u=unit.U;int i=u.In[0],j=u.Out[0];
                foreach(int port in u.In.Concat(u.Out)){
                    int old=groups[port];
                    for(int k=0;k<n;k++)if(groups[k]==old)groups[k]=groups[i];
                }
                for(int side=0;side<(unit is RegeneratorUnit?2:1);side++){
                    if(unit.OmitMass[side])continue;
                    var mass=new double[3*n+1];
                    if(unit is RegeneratorUnit){mass[3*u.In[side]]++;mass[3*u.Out[side]]--;}
                    else{foreach(int a in u.In)mass[3*a]++;foreach(int a in u.Out)mass[3*a]--;}
                    insert(mass,u.Name);balance[i]++;
                }
                if(unit is ExchangerUnit||unit is RegeneratorUnit)link(i,j,1,u.Drop);
                if(unit is RegeneratorUnit)link(u.In[1],u.Out[1],1,u.ColdDrop);
                if(unit is ValveUnit)link(i,j,2,0);
                if(unit is MixerUnit&&u.EqualPressure){link(i,j,1,0);link(i,u.In[1],1,0);}
                if(unit is SplitterUnit){
                    foreach(int k in u.Out){link(i,k,1,0);link(i,k,2,0);}
                    if(u.Ratio>0){
                        var row=new double[3*n+1];row[3*i]=u.Ratio;row[3*j]=-1;insert(row,u.Name);
                    }
                }
                balance[i]+=unit is CompressorUnit?(u.Displacement>0?2:1):unit is ExchangerUnit?2:
                    unit is RegeneratorUnit?4:unit is SplitterUnit?(u.Ratio>0?5:4):unit is MixerUnit?(u.EqualPressure?3:2):1;
            }
            var other=new Dictionary<string,double>();
            foreach(var a in g.Anchors){
                balance[a.Stream]++;
                double value=a.Value;
                if(a.Kind=="T"||a.Kind=="Heat"){
                    string key=a.Kind+a.Stream;
                    if(other.ContainsKey(key))throw new InvalidOperationException(key+(other[key]==value?" 重复":" 冲突")+"约束");
                    other.Add(key,value);continue;
                }
                if(a.Kind=="DewC"||a.Kind=="BubbleC")
                    value=f.Get(s[a.Stream].File,"TQ",value+273.15,a.Kind=="DewC"?1:0).P;
                else if(a.Kind!="Flow"&&a.Kind!="P"&&a.Kind!="H")throw new ArgumentException("未知锚点 "+a.Kind);
                var row=new double[3*n+1];
                row[3*a.Stream+(a.Kind=="Flow"?0:a.Kind=="H"?2:1)]=1;
                row[3*n]=value;insert(row,a.Kind+" "+a.Stream);
            }
            foreach(int id in groups.Distinct()){
                int diff=Enumerable.Range(0,n).Where(k=>groups[k]==id).Sum(k=>balance[k]-3);
                if(diff<0)throw new InvalidOperationException("子图欠定 "+s[id].Name);
            }
        }
        static double Finite(double value){
            if(!Number.Valid(value))throw new ArithmeticException("网络计算出现非有限值。");
            return value;
        }
        double[] Evaluate(double[] x){
            foreach(double value in x)Finite(value);
            f.Token.ThrowIfCancellationRequested();
            for(int k=0;k<s.Length;k++){
                var a=s[k];a.Flow=x[3*k];a.P=x[3*k+1];a.H=x[3*k+2];
                if(!(a.Flow>0&&a.P>0&&Number.Valid(a.H)))throw new Exception("流股 "+a.Id+" 的流量、绝压须为正，焓须有限");
            }
            var r=new List<double>();
            foreach(var c in g.Components)c.AddEquations(s,r);
            foreach(var v in g.Anchors){
                var a=s[v.Stream];double t=v.Value;
                switch(v.Kind){
                    case "P":r.Add((a.P-t)/500);break;
                    case "DewC":case "BubbleC":r.Add((a.P-f.Get(a.File,"TQ",t+273.15,v.Kind=="DewC"?1:0).P)/500);break;
                    case "Flow":r.Add((a.Flow-t)/.05);break;
                    case "H":r.Add((a.H-t)/100);break;
                    case "T":r.Add((f.PH(a).T-273.15-t)/30);break;
                    case "Heat":
                        var b=s[source[v.Stream].In[0]];
                        r.Add((b.Flow*(a.H-b.H)-t)/10);break;
                    default:throw new Exception("无法识别锚点 "+v.Kind);
                }
            }
            if(r.Count!=x.Length||r.Any(z=>!Number.Valid(z)))throw new Exception("残差方程数或数值异常");
            return r.ToArray();
        }
        static double[] Pivot(double[,] a,double[] b){
            int n=b.Length;
            for(int j=0;j<n;j++){
                int p=j;
                for(int i=j+1;i<n;i++)if(Math.Abs(a[i,j])>Math.Abs(a[p,j]))p=i;
                if(!(Math.Abs(a[p,j])>1e-12))throw new Exception("雅可比矩阵奇异，检查重复或缺失约束，流股索引 "+j/3+"，变量 "+"mPh"[j%3]);
                if(p!=j){
                    for(int k=j;k<n;k++){double t=a[j,k];a[j,k]=a[p,k];a[p,k]=t;}
                    double y=b[j];b[j]=b[p];b[p]=y;
                }
                for(int i=j+1;i<n;i++){
                    double m=a[i,j]/a[j,j];
                    if(m==0)continue;
                    for(int k=j+1;k<n;k++)a[i,k]=Finite(a[i,k]-m*a[j,k]);
                    b[i]=Finite(b[i]-m*b[j]);
                }
            }
            for(int i=n-1;i>=0;i--){
                for(int k=i+1;k<n;k++)b[i]-=a[i,k]*b[k];
                b[i]=Finite(b[i]/a[i,i]);
            }
            return b;
        }
        internal FlowsheetNetwork Solve(Action<string> report=null){
            g.Converged=false;
            int epoch=RefpropNative.ReferenceEpoch;
            try{
                SolveCore(report);
                RefpropNative.EnsureEpoch(epoch);
                g.Converged=true;
                return g;
            }
            catch{g.Norm=double.PositiveInfinity;throw;}
        }
        FlowsheetNetwork SolveCore(Action<string> report){
            Prepare();
            if(s.Any(stream=>stream.P<=0||stream.Flow<=0))
                FlowsheetDesigner.InitializeGuess(g,f);
            var x=s.SelectMany(a=>new[]{a.Flow,a.P,a.H}).ToArray();
            g.Seeded=false;
            if(g.Fast&&s.All(a=>a.File==s[0].File&&a.P>0)){
                try{
                    var table=FastFluidTable.ForCycle(s[0].File,s.Min(a=>a.P)*.8,s.Max(a=>a.P)*1.25,f.Token);
                    var approx=new NetworkSolver(g.Copy(),f.Token,table);
                    approx.Prepare();
                    var seed=approx.Iterate(x,null,true);
                    Iterate(seed,report,false);
                    g.Seeded=true;
                    return g;
                }catch(OperationCanceledException){throw;}
                catch(Exception ex){if(report!=null)report("恢复原始网络初值    "+ex.Message);}
            }
            Iterate(x,report,false);return g;
        }
        double[] Iterate(double[] x,Action<string> report,bool preview){
            int n=x.Length;
            for(int it=0;it<(preview?8:55);it++){
                var r=Evaluate(x);
                g.Iterations=it;g.Norm=r.Max(v=>Math.Abs(v));
                if(report!=null)report("网络迭代 "+it+"    最大归一残差 "+Number.Show(g.Norm,4));
                if(preview&&g.Norm<1e-5)return x;
                // Recheck numerical rank even if the initial state already solves the equations.
                var jac=new double[n,n];
                for(int j=0;j<n;j++){
                    double step=1e-6*Math.Max(j%3==0 ? .01 : 1,Math.Abs(x[j]));
                    var xx=(double[])x.Clone();xx[j]+=step;
                    double[] v;
                    try{v=Evaluate(xx);}catch(OperationCanceledException){throw;}
                    catch(Exception){step=-step;xx[j]=x[j]+step;v=Evaluate(xx);}
                    for(int k=0;k<n;k++)jac[k,j]=Finite((v[k]-r[k])/step);
                }
                var dx=Pivot(jac,r.Select(v=>-v).ToArray());
                if(g.Norm<1e-10){Evaluate(x);Finish();return x;}
                double alpha=1,merit=Finite(r.Sum(v=>v*v));
                for(int j=0;j<n;j+=3){
                    if(dx[j]<0)alpha=Math.Min(alpha,-.95*x[j]/dx[j]);
                    if(dx[j+1]!=0)alpha=Math.Min(alpha,.349*x[j+1]/Math.Abs(dx[j+1]));
                    if(dx[j+2]!=0)alpha=Math.Min(alpha,79.9/Math.Abs(dx[j+2]));
                }
                bool accepted=false;string reason="";
                for(;alpha>1e-9;alpha*=.5){
                    double[] trial=new double[n];
                    for(int j=0;j<n;j++)trial[j]=x[j]+alpha*dx[j];
                    try{
                        var v=Evaluate(trial);
                        if(Finite(v.Sum(y=>y*y))<=(1-2e-4*alpha)*merit){x=trial;accepted=true;break;}
                    }catch(OperationCanceledException){throw;}catch(Exception e){reason=e.Message;}
                }
                if(!accepted)throw new Exception("Armijo 回溯未找到下降步，残差 "+Number.Show(g.Norm)+"。请检查初值或边界 "+reason);
            }
            throw new Exception("网络未收敛，最大残差 "+Number.Show(g.Norm));
        }
        void Finish(){
            foreach(var a in s){
                var dead=f.Get(a.File,"TP",298.15,101.325);
                a.State=RefpropNative.Query(a.File,"PH",a.P,a.H,true,false);
                a.SpecificExergy=a.H-dead.H-298.15*(a.State.S-dead.S);
                if(!Number.Valid(a.SpecificExergy)||Math.Abs(a.State.H-a.H)>.002)throw new Exception(a.Name+" 物性回算失败");
            }
            foreach(var c in g.Components)c.Finish(s);
            g.Cold=g.Components.Sum(c=>Math.Max(0,c.HeatKW));
            g.Heat=g.Components.Sum(c=>Math.Max(0,-c.HeatKW));
            g.Work=g.Components.Sum(c=>c.ShaftKW);g.Electric=g.Components.Sum(c=>c.WorkKW);
            g.EnergyResidual=g.Heat-g.Cold-g.Work;
            g.ExergyResidual=g.Electric+g.Auxiliary-g.Components.Sum(c=>c.ExternalExergy)-g.TotalDestroyed;
            Finite(g.COP);Finite(g.EnergyResidual);Finite(g.ExergyResidual);
            if(Math.Abs(g.EnergyResidual)>1e-6||Math.Abs(g.ExergyResidual)>1e-5)throw new Exception("全网能量或㶲未闭合");
            g.Reference=RefpropNative.ReferenceState;
            f.ReleaseCache();
        }
    }
}
