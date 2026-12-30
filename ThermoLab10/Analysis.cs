using System;
using System.Linq;
using System.Collections.Generic;
using System.Threading;

namespace RefpropQuery
{
    internal sealed class Track
    {
        internal string Kind;
        internal double Parameter;
        internal List<StatePoint> States=new List<StatePoint>();
        internal Track(string kind,double p=0){Kind=kind;Parameter=p;}
    }
    internal class DiagramInput
    {
        public string File;
        public double MinT;
        public int Count=64;
        public bool Envelope,Quality=true,Primary=true,Secondary;
        public double[] Isotherms,Isobars,Isentropes,Isenthalps,Qualities;
    }
    internal class DiagramData
    {
        public Boundary Limit;
        public double Floor;
        public List<Track> Tracks=new List<Track>();
        public SortedSet<string> Warnings=new SortedSet<string>();
        public int Dropped;
        public List<string> Problems=new List<string>();
        public void Notice(StatePoint r){foreach(var w in r.Warnings)Warnings.Add(w);}
        public void Miss(string note)
        {
            Dropped++;
            if(Problems.Count<20&&!Problems.Contains(note))Problems.Add(note);
        }
        public string Notes { get {return string.Join("\r\n",Warnings.Concat(Problems));} }
    }
    internal sealed class SweepRow
    {
        public double Fraction;
        public StatePoint State;
        public string Error;
        public double X,Y;
        public List<Azeotrope> Roots;
    }
    internal static class Analysis
    {
        static IEnumerable<double> Series(double a,double b,int n,bool log=false)
        {
            for(int i=0;i<n;i++){
                double f=(double)i/(n-1);
                yield return log?a*Math.Pow(b/a,f):a+(b-a)*f;
            }
        }
        static StatePoint TryPoint(DiagramData data,Func<StatePoint> query,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            try{
                var r=query();
                if(!(r.P>0&&r.T>0&&Number.Valid(r.H)&&Number.Valid(r.S)))throw new Exception("状态点无效。");
                data.Notice(r);return r;
            }catch(Exception e){data.Miss(e.Message);return null;}
        }
        static StatePoint Quick(string file,string pair,double a,double b)
        {
            return RefpropNative.Query(file,pair,a,b,false,true);
        }
        internal static DiagramData Build(DiagramInput req,CancellationToken token,Action<string> progress)
        {
            string file=req.File;
            var data=new DiagramData();
            progress("计算临界点与气液相边界…");
            var b=data.Limit=RefpropNative.Limits(file);
            data.Warnings.UnionWith(b.Notes);
            var c=b.Critical;
            bool mix=RefpropNative.Describe(file).Mole.Length>1;
            if(b.Estimate)data.Warnings.Add("混合物临界点为估算值，未使用估算点闭合边界。");
            double tc=c.T,pc=c.P;
            double low=req.MinT>0?req.MinT:Math.Max(b.MinT+.1,tc*(req.Envelope ? 0.52:.61));
            if(file=="WATER.FLD"&&req.MinT==0)low=req.Envelope?273.17:293.15;
            if(file=="CO2.FLD"&&req.MinT==0&&!req.Envelope)low=220.0;
            if(low>=tc||low<b.MinT)throw new Exception("最低温度超出模型范围或高于临界温度。有效起点为 "+Number.Show(b.MinT,7)+" 至 "+Number.Show(tc,7)+" K 之间。");
            StatePoint left=null,right=null;
            string reason="";
            for(int i=0;i<18;i++){
                token.ThrowIfCancellationRequested();
                try{
                    left=Quick(file,"TQ",low,0);right=Quick(file,"TQ",low,1);
                    if(left.P>0&&right.P>0)break;
                }catch(Exception e){reason=e.Message;}
                left=right=null;
                if(req.MinT>0)break;
                low+=(tc-low)*.08;
            }
            if(left==null||right==null)throw new Exception("无法在起始温度找到两条饱和边界，请调整最低温度。\r\n"+reason);
            data.Floor=low;data.Notice(left);data.Notice(right);
            var L=new Track("L");var V=new Track("V");data.Tracks.Add(L);data.Tracks.Add(V);
            foreach(var edge in new[]{L,V}){
                bool liquid=edge==L;
                var initial=liquid?left:right;
                edge.States.Add(initial);
                for(int i=1;i<req.Count;i++){
                    double u=(double)i/req.Count;
                    double t=tc-(tc-low)*(1-u)*(1-u);
                    StatePoint point;
                    if(mix&&!b.Estimate){
                        double d=liquid?initial.D+(c.D-initial.D)*u:initial.D*Math.Pow(c.D/initial.D,u);
                        point=TryPoint(data,()=>RefpropNative.Trace(file,d,liquid),token);
                    }else point=TryPoint(data,()=>Quick(file,"TQ",t,liquid?0:1),token);
                    edge.States.Add(point);
                }
                if(!b.Estimate)edge.States.Add(c);
                if(req.Envelope&&mix&&!b.Estimate)PhaseContinuation.Refine(file,edge,data,token);
            }
            if(req.Envelope)return data;
            int m=Math.Max(16,req.Count/2);
            if(req.Quality)
            {
                progress("计算质量等干度线…");
                foreach(double q in req.Qualities??new[]{.2,.4,.6,.8}){
                    var line=new Track("Q",q);
                    for(int i=0;i<m;i++){
                        double u=1-(double)i/m;
                        double t=tc-(tc-low)*u*u;
                        if(mix&&tc-t<.002*tc)break;
                        line.States.Add(TryPoint(data,()=>Quick(file,"TQ",t,q),token));
                    }
                    if(!b.Estimate&&!mix)line.States.Add(c);
                    data.Tracks.Add(line);
                }
            }
            double pLow=Math.Min(left.P,right.P),pHigh=Math.Min(b.MaxP*.98,pc*1.35);
            double tHigh=Math.Min(b.MaxT*.99,tc*1.14);
            if(req.Primary)
            {
                var ts=req.Isotherms??Series(low+.13*(tc-low),tc+.06*(tc-low),5).ToArray();
                var ps=req.Isobars??Series(pLow*Math.Pow(pc/pLow,.1),pc*1.06,5,true).ToArray();
                progress("计算压焓图等温线…");
                foreach(double t in ts){
                    var line=new Track("T",t);
                    StatePoint liq=null,vap=null;
                    if(t<tc){
                        liq=TryPoint(data,()=>Quick(file,"TQ",t,0),token);
                        vap=TryPoint(data,()=>Quick(file,"TQ",t,1),token);
                    }
                    if(liq!=null&&vap!=null)
                    {
                        if(liq.P<pHigh)foreach(double p in Series(pHigh,liq.P,m/2,true).Take(m/2-1))
                            line.States.Add(TryPoint(data,()=>Quick(file,"TP",t,p),token));
                        line.States.Add(liq);
                        if(mix)foreach(double q in new[]{.2,.4,.6,.8})line.States.Add(TryPoint(data,()=>Quick(file,"TQ",t,q),token));
                        line.States.Add(vap);
                        if(vap.P>pLow)foreach(double p in Series(vap.P,pLow,m/2,true).Skip(1))
                            line.States.Add(TryPoint(data,()=>Quick(file,"TP",t,p),token));
                    }
                    else if(t>=tc)foreach(double p in Series(pHigh,pLow,m,true))
                        line.States.Add(TryPoint(data,()=>Quick(file,"TP",t,p),token));
                    data.Tracks.Add(line);
                }
                progress("计算温熵图等压线…");
                foreach(double p in ps){
                    var line=new Track("P",p);
                    StatePoint liq=null,vap=null;
                    if(p<pc){
                        liq=TryPoint(data,()=>Quick(file,"PQ",p,0),token);
                        vap=TryPoint(data,()=>Quick(file,"PQ",p,1),token);
                    }
                    if(liq!=null&&vap!=null){
                        if(liq.T>low)foreach(double t in Series(low,liq.T,m/2).Take(m/2-1))
                            line.States.Add(TryPoint(data,()=>Quick(file,"TP",t,p),token));
                        line.States.Add(liq);
                        if(mix)foreach(double q in new[]{.2,.4,.6,.8})line.States.Add(TryPoint(data,()=>Quick(file,"PQ",p,q),token));
                        line.States.Add(vap);
                        if(vap.T<tHigh)foreach(double t in Series(vap.T,tHigh,m/2).Skip(1))
                            line.States.Add(TryPoint(data,()=>Quick(file,"TP",t,p),token));
                    }
                    else if(p>=pc)foreach(double t in Series(low,tHigh,m))
                        line.States.Add(TryPoint(data,()=>Quick(file,"TP",t,p),token));
                    data.Tracks.Add(line);
                }
            }
            if(req.Secondary)
            {
                progress("计算等熵线和等焓线…");
                foreach(bool isS in new[]{true,false}){
                    var levels=isS?req.Isentropes:req.Isenthalps;
                    double v1=isS?left.S:left.H,v2=isS?right.S:right.H;
                    foreach(double level in levels??Series(v1+.25*(v2-v1),v2,4).ToArray()){
                        var line=new Track(isS?"S":"H",level);
                        foreach(double p in Series(pLow,pHigh,m,true)){
                            var r=TryPoint(data,()=>Quick(file,isS?"PS":"PH",p,level),token);
                            line.States.Add(r==null||r.T<low-.01||r.T>tHigh?null:r);
                        }
                        data.Tracks.Add(line);
                    }
                }
            }
            return data;
        }

        // At each liquid composition, a bubble calculation also gives the paired vapor composition.
        internal static List<SweepRow> Sweep(string[] pair,string kind,double fixedInput,double pressure,bool mass,int count,CancellationToken token)
        {
            if(pair.Length!=2)throw new Exception("请选择二元混合物，或先在配方页添加两种组分。");
            var list=new List<SweepRow>();
            foreach(double f in Series(0,1,count)){
                token.ThrowIfCancellationRequested();
                var a=new SweepRow{Fraction=f,X=double.NaN,Y=double.NaN};
                try{
                    bool end=f==0||f==1;
                    string file=end?pair[f==0?1:0]+".FLD":RefpropNative.Key(pair,new[]{f,1-f},mass);
                    var r=RefpropNative.Query(file,kind,fixedInput,kind=="TP"?pressure:0,true,kind!="TP");
                    var s=r.Split;
                    if(s.Liquid!=null)a.X=end?f:(mass?s.Liquid.Mass[0]:s.Liquid.Mole[0]);
                    if(s.Vapor!=null)a.Y=end?f:(mass?s.Vapor.Mass[0]:s.Vapor.Mole[0]);
                    a.State=r;
                }catch(Exception e){a.Error=e.Message;}
                list.Add(a);
            }
            if(list.All(s=>s.State==null))throw new Exception("所有配比均无法求解，请检查温压条件。\r\n"+list.First().Error);
            list[0].Roots=PhaseContinuation.Find(pair,kind,fixedInput,mass,list,token);
            return list;
        }
    }
}
