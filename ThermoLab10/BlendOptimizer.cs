using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace RefpropQuery
{
    internal sealed class BlendProblem
    {
        internal string[] Codes={"R32","R125","R1234YF"};
        internal string Reference="R410A.MIX";
        internal double Evap=0,Cond=40,SH=5,SC=5,Efficiency=.75,Minimum=.01,
            MaxGwp=750,MaxDischarge=115,MaxGlide=6,Tolerance=double.PositiveInfinity;
    }
    internal sealed class BlendPoint
    {
        internal Composition Blend;
        internal double Gwp,Glide,Cop,Qv,Discharge,Ratio,Mismatch,Score,Penalty;
        internal double[] Coordinates;
        internal double Cost {get{return Score+100*Penalty;}}
        internal bool Dominates(BlendPoint b)
        {
            return Cop>=b.Cop&&Gwp<=b.Gwp&&Glide<=b.Glide&&Mismatch<=b.Mismatch&&
                (Cop>b.Cop||Gwp<b.Gwp||Glide<b.Glide||Mismatch<b.Mismatch);
        }
    }
    internal sealed class BlendOptimizer
    {
        readonly BlendProblem p;
        readonly CancellationToken token;
        readonly Action<int,double> progress;
        readonly List<BlendPoint> valid=new List<BlendPoint>();
        internal readonly List<double[]> Compositions=new List<double[]>();
        internal string[] Components {get{return p.Codes;}}
        internal readonly List<double> History=new List<double>();
        internal BlendPoint Reference;
        internal int Failures;
        string lastFailure;
        double best=double.PositiveInfinity;
        internal BlendOptimizer(BlendProblem problem,CancellationToken cancel,Action<int,double> update=null)
        {
            p=problem;token=cancel;progress=update;
        }
        StatePoint Flash(string file,string pair,double a,double b)
        {
            token.ThrowIfCancellationRequested();
            return RefpropNative.Query(file,pair,a,b,false,true);
        }
        // Saturated suction dew / liquid bubble reference. COP is based on shaft work.
        internal BlendPoint Evaluate(string file)
        {
            var dew=Flash(file,"TQ",p.Evap+273.15,1);
            var liquid=Flash(file,"TQ",p.Cond+273.15,0);
            var low=Flash(file,"PQ",dew.P,0);
            var a=p.SH==0?dew:Flash(file,"TP",dew.T+p.SH,dew.P);
            var c=p.SC==0?liquid:Flash(file,"TP",liquid.T-p.SC,liquid.P);
            var ideal=Flash(file,"PS",liquid.P,a.S);
            double work=(ideal.H-a.H)/p.Efficiency;
            var b=Flash(file,"PH",liquid.P,a.H+work);
            // Isenthalpic expansion, positive duty and liquid remaining at low pressure.
            var outlet=Flash(file,"PH",dew.P,c.H);
            double cold=a.H-c.H;
            if(!(liquid.P>dew.P&&a.Q>=1&&a.Q!=999&&c.Q<=0&&b.Q>=1&&b.Q!=999&&
                 work>0&&cold>0&&outlet.Q<1&&outlet.S>=c.S-1e-5&&Math.Abs(outlet.H-c.H)<.001&&c.H<dew.H&&b.S>=a.S-1e-5&&Math.Abs(b.H-a.H-work)<.001))
                throw new InvalidOperationException("循环相态或压缩功无效。");
            var blend=RefpropNative.Describe(file);
            return new BlendPoint{Blend=blend,Cop=cold/work,Qv=cold*a.D,Discharge=b.T-273.15,
                Ratio=b.P/a.P,Glide=Math.Abs(dew.T-low.T),Gwp=FluidSafety.Weighted(blend.Names,blend.Mass).Gwp};
        }
        BlendPoint Test(double[] u)
        {
            token.ThrowIfCancellationRequested();
            // Last log ratio fixed to zero to remove translation degeneracy.
            double max=Math.Max(0,u.Max());
            var e=u.Concat(new[]{0.0}).Select(x=>Math.Exp(x-max)).ToArray();
            double scale=(1-p.Minimum*e.Length)/e.Sum();
            var z=e.Select(x=>p.Minimum+scale*x).ToArray();
            BlendPoint r;
            try{
                string file=RefpropNative.SelectBlend(p.Codes,z);
                r=Evaluate(file);
                r.Mismatch=Math.Abs(r.Qv/Reference.Qv-1);
                r.Penalty=Math.Max(0,r.Gwp-p.MaxGwp)/Math.Max(1,p.MaxGwp)
                    +Math.Max(0,r.Discharge-p.MaxDischarge)/40+Math.Max(0,r.Glide-p.MaxGlide)/5
                    +Math.Max(0,r.Mismatch-p.Tolerance);
                r.Score=-r.Cop/Reference.Cop+.55*r.Mismatch+.04*r.Gwp/Math.Max(1,p.MaxGwp)+.005*r.Glide;
                if(!Number.Valid(r.Cost))throw new InvalidOperationException("无有效目标值。");
                if(r.Penalty==0){
                    valid.Add(r);
                    best=Math.Min(best,r.Score);
                }
            }catch(OperationCanceledException){throw;}
            catch(InvalidOperationException ex){Failures++;lastFailure=ex.Message;r=new BlendPoint{Score=1e10};}
            r.Coordinates=u;
            Compositions.Add(z);History.Add(best);
            if(progress!=null)progress(History.Count,best);
            return r;
        }
        static double[] Move(double[] a,double[] b,double f)
        {
            return a.Zip(b,(x,y)=>x+f*(y-x)).ToArray();
        }
        void Refine(BlendPoint seed)
        {
            int n=seed.Coordinates.Length;
            var simplex=new List<BlendPoint>{seed};
            for(int i=0;i<n;i++){
                var v=(double[])seed.Coordinates.Clone();v[i]+=.8;simplex.Add(Test(v));
            }
            for(int k=0;k<12+4*n;k++){
                simplex.Sort((x,y)=>x.Cost.CompareTo(y.Cost));
                if(simplex[n].Cost-simplex[0].Cost<1e-7)break;
                var center=Enumerable.Range(0,n).Select(i=>simplex.Take(n).Average(s=>s.Coordinates[i])).ToArray();
                var worst=simplex[n];
                var reflected=Test(Move(center,worst.Coordinates,-1));
                if(reflected.Cost<simplex[0].Cost){
                    var expanded=Test(Move(center,reflected.Coordinates,2));
                    simplex[n]=expanded.Cost<reflected.Cost?expanded:reflected;
                }else if(reflected.Cost<simplex[n-1].Cost)simplex[n]=reflected;
                else{
                    var side=reflected.Cost<worst.Cost?reflected:worst;
                    var contracted=Test(Move(center,side.Coordinates,.5));
                    if(contracted.Cost<side.Cost)simplex[n]=contracted;
                    else for(int i=1;i<=n;i++)simplex[i]=Test(Move(simplex[0].Coordinates,simplex[i].Coordinates,.5));
                }
            }
        }
        internal List<BlendPoint> Run()
        {
            token.ThrowIfCancellationRequested();
            int n=p.Codes.Length;
            if(n<2||n>5||p.Codes.Distinct().Count()!=n||p.Codes.Any(c=>!Number.Valid(FluidSafety.Lookup(c).Gwp)))
                throw new ArgumentException("请选择 2–5 种不同且 GWP 已知的纯组分。");
            if(!(p.Minimum>=0&&n*p.Minimum<1&&p.SH>=0&&p.SC>=0&&p.Cond>p.Evap&&
                 p.Efficiency>0&&p.Efficiency<=1&&p.MaxGwp>=0&&p.MaxGlide>=0&&p.Tolerance>=0))
                throw new ArgumentException("循环工况、效率或约束范围无效。");
            valid.Clear();Compositions.Clear();History.Clear();Failures=0;best=double.PositiveInfinity;
            Reference=Evaluate(p.Reference);
            var random=new Random(540);
            var starts=new List<BlendPoint>{Test(new double[n-1])};
            for(int i=0;i<n;i++){
                var v=new double[n];v[i]=4;
                starts.Add(Test(v.Take(n-1).Select(x=>x-v[n-1]).ToArray()));
            }
            // Include binary edges with other components near their lower bounds.
            for(int i=0;i<n;i++)for(int j=0;j<n;j++)if(i!=j){
                var v=new double[n];v[i]=6;v[j]=4;
                starts.Add(Test(v.Take(n-1).Select(x=>x-v[n-1]).ToArray()));
            }
            for(int i=0;i<7*n;i++){
                // Independent unit exponentials, normalized by softmax, give Dirichlet(1,...,1).
                var w=Enumerable.Range(0,n).Select(j=>-Math.Log(Math.Max(1e-15,random.NextDouble()))).ToArray();
                starts.Add(Test(w.Take(n-1).Select(x=>Math.Log(x/w[n-1])).ToArray()));
            }
            foreach(var seed in starts.Where(s=>s.Blend!=null).OrderBy(s=>s.Cost).Take(2))Refine(seed);
            token.ThrowIfCancellationRequested();
            var front=valid.Where(x=>!valid.Any(y=>y.Dominates(x))).OrderBy(x=>x.Score)
                .GroupBy(x=>string.Join("/",x.Blend.Mole.Select(z=>Number.Show(z,8)))).Select(g=>g.First()).ToList();
            if(front.Count==0)throw new InvalidOperationException("未找到可行配方，请检查工况或约束。"+lastFailure);
            return front;
        }
    }
}
