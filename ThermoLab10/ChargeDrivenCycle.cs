using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace RefpropQuery
{
    internal partial class CycleSolver
    {
        // The compressor is displacement driven. A wet valve inlet changes both
        // heat duties and the positions of the phase boundaries, but not suction.
        internal CycleResult WithFlash(CycleSpec spec,double quality)
        {
            if(!(quality>0 && quality<.25 && spec.Mode==3 && spec.SC==0))
                throw new ArgumentException("闪蒸支路要求 0 < x < 0.25。");
            Run(spec,false);
            step="充注不足·阀前带气";
            var c=r.C=Flash("PQ",r.Bubble.P,quality);
            var d=r.D=Flash("PH",r.D.P,c.H);
            if(!(d.Q<1 && d.S>=c.S-1e-5 && Math.Abs(d.H-c.H)<.0001))
                throw new InvalidOperationException("带气节流无效或蒸发器断液。");
            r.Cold=r.Flow*(r.A.H-d.H);
            r.Heat=r.Flow*(r.B.H-c.H);
            r.Residual=r.Heat-r.Cold-r.Work;
            if(!(r.Cold>0 && Math.Abs(r.Residual)<1e-6*Math.Max(1,r.Heat)))
                throw new InvalidOperationException("带气循环能量不平衡。");
            r.Paths[1].Clear();r.Paths[3].Clear();
            r.Cond=Exchange(false,r.B,c,spec.Sink,spec.CC,24);
            r.Evap=Exchange(true,d,r.A,spec.Source,spec.CE,24);
            r.Notes.Remove("饱和液体进阀，未留过冷裕度。");
            r.Notes.Add("充注不足·阀前带气");
            return r;
        }
    }

    internal sealed class ChargePoint
    {
        internal CycleResult Cycle;
        internal ChargeResult Inventory;
        internal double Quality,Fill;
        internal string Diagnostic="";
        internal int Iterations;
        internal double[] Residual;
        internal double Error {get{return Residual.Max(v=>Math.Abs(v));}}
        internal double Te {get{return Cycle.Dew.T-273.15;}}
        internal double Tc {get{return Cycle.Bubble.T-273.15;}}
        internal double SC {get{return Cycle.Spec.SC;}}
    }
    internal sealed class DriftRow
    {
        internal double X;
        internal ChargePoint Actual,Ideal;
    }
    internal sealed class ChargeDrivenSolver
    {
        readonly string file;
        readonly CancellationToken token;
        readonly ChargeSpec geometry;
        FastFluidTable preview;
        internal int SeededPoints,NativeEvaluations;
        const double MinSC=.01, Accuracy=2e-5;
        internal ChargeDrivenSolver(string id,ChargeSpec hardware,CancellationToken cancel)
        {
            file=id;geometry=hardware;token=cancel;
        }
        ChargeSpec Vessel(double fill)
        {
            var g=geometry;
            return new ChargeSpec{Volumes=g.Volumes,Receiver=fill,Separator=g.Separator,OilKg=g.OilKg,
                Solubility=g.Solubility,Diameter=g.Diameter,Area=g.Area,Height=g.Height,Circuits=g.Circuits,
                LineDeltaT=g.LineDeltaT,Model=g.Model};
        }
        ChargePoint Inventory(CycleResult c,double mass,double fill,double x)
        {
            if(!c.Feasible)throw new InvalidOperationException("两器须保持正夹点。");
            var inv=ChargeEstimator.Run(file,c,Vessel(fill),token,null,preview);
            var s=c.Spec;
            return new ChargePoint{Cycle=c,Inventory=inv,Fill=fill,Quality=x,
                Residual=new[]{c.Evap.UA/s.UE-1,c.Cond.UA/s.UC-1,mass>0?inv.Total/mass-1:0}};
        }
        static CycleSpec Hardware(CycleSpec input)
        {
            var s=input.Copy();s.Mode=3;s.Boundary=2;s.Fast=false;s.Validate();
            return s;
        }
        internal ChargePoint Calibrate(CycleSpec input)
        {
            var s=Hardware(input);
            var c=new CycleSolver(file,token).Run(s,false);
            return Inventory(c,0,geometry.Receiver,0);
        }
        ChargePoint Evaluate(CycleSpec s,double mass,double[] z,bool gas)
        {
            token.ThrowIfCancellationRequested();
            if(gas?z[2]<=0 || z[2]>=.25:z[2]<MinSC)return null;
            var a=s.Copy();a.Boundary=0;a.Low=z[0];a.High=z[1];a.SC=gas?0:z[2];
            if(preview==null)NativeEvaluations++;
            var solver=new CycleSolver(file,token,preview);
            var c=preview!=null?solver.Preview(a):gas?solver.WithFlash(a,z[2]):solver.Run(a,false);
            return c.Feasible?Inventory(c,mass,gas?0:geometry.Receiver,gas?z[2]:0):null;
        }
        ChargePoint Trial(CycleSpec s,double mass,double[] z,bool gas)
        {
            try{return Evaluate(s,mass,z,gas);}
            catch(OperationCanceledException){throw;}
            catch(Exception){token.ThrowIfCancellationRequested();return null;}
        }
        // Augmented matrix. Select the largest magnitude pivot in each column.
        static double[] Step(double[,] a)
        {
            var dx=new double[3];
            for(int i=0;i<3;i++){
                int k=i;
                for(int j=i+1;j<3;j++)if(Math.Abs(a[j,i])>Math.Abs(a[k,i]))k=j;
                if(!(Math.Abs(a[k,i])>1e-11))throw new InvalidOperationException("充注量雅可比矩阵奇异，请检查两器容积。");
                for(int j=i;j<4;j++){double v=a[k,j];a[k,j]=a[i,j];a[i,j]=v;}
                for(int j=i+1;j<3;j++){
                    double scale=a[j,i]/a[i,i];
                    for(int m=i;m<4;m++)a[j,m]-=scale*a[i,m];
                }
            }
            for(int i=2;i>=0;i--){
                double b=a[i,3];
                for(int j=i+1;j<3;j++)b-=a[i,j]*dx[j];
                dx[i]=b/a[i,i];
            }
            return dx;
        }
        ChargePoint Newton(CycleSpec s,double mass,double[] z,bool gas,ChargePoint initial=null)
        {
            var cur=initial??Evaluate(s,mass,z,gas);
            if(cur==null)return null;
            for(int it=0;it<=25;it++){
                if(cur.Error<Accuracy){
                    cur.Iterations=it;
                    if(gas)cur.Diagnostic="充注不足·阀前带气";
                    return cur;
                }
                var a=new double[3,4];
                for(int j=0;j<3;j++){
                    double h=gas && j==2 ? .0001 : .012;
                    var y=(double[])z.Clone();y[j]+=h;
                    var test=Trial(s,mass,y,gas);
                    if(test==null){h=-h;y[j]=z[j]+h;test=Trial(s,mass,y,gas);}
                    if(test==null)return null;
                    for(int i=0;i<3;i++)a[i,j]=(test.Residual[i]-cur.Residual[i])/h;
                    a[j,3]=-cur.Residual[j];
                }
                var step=Step(a);
                if(!gas && z[2]+step[2]<MinSC && cur.Residual[2]>0)return null;
                bool accepted=false;
                for(double f=1;f>=1.0/2048;f*=.5){
                    var y=new[]{z[0]+f*step[0],z[1]+f*step[1],z[2]+f*step[2]};
                    var test=Trial(s,mass,y,gas);
                    if(test!=null && test.Error<cur.Error){
                        z=y;cur=test;accepted=true;break;
                    }
                }
                if(!accepted)break;
            }
            return null;
        }
        internal ChargePoint Solve(CycleSpec input,double mass)
        {
            if(!(mass>0 && Number.Valid(mass)))throw new ArgumentException("指定总充注量须为有限正数。");
            var s=Hardware(input);
            s.SC=Math.Max(MinSC,s.SC);
            var z=new[]{s.Low,s.High,s.SC};
            var first=Trial(s,mass,z,false);
            if(first==null){
                var seed=Calibrate(s);
                z=new[]{seed.Te,seed.Tc,s.SC};
            }
            var result=Newton(s,mass,z,false,first);
            if(result!=null)return result;
            // Resolve the boundary at matched UAs before declaring a shortage.
            var edge=s.Copy();edge.SC=MinSC;
            var limit=Calibrate(edge);
            if(limit.Inventory.Total<=mass){
                result=Newton(s,mass,new[]{limit.Te,limit.Tc,MinSC},false);
                if(result!=null)return result;
                throw new InvalidOperationException("定充注量未收敛，请检查充注量、UA 和夹点。");
            }
            edge.SC=0;
            var sat=Calibrate(edge);
            // Between the saturation state and the 0.01 K numerical floor,
            // allow the receiver to supply the small mass adjustment at the floor.
            if(mass>sat.Inventory.Total)sat=limit;
            var empty=Inventory(sat.Cycle,mass,0,0);
            if(empty.Error<Accuracy){
                empty.Diagnostic="充注不足·储液器已排空";
                return empty;
            }
            double reserve=sat.Inventory.Total-empty.Inventory.Total;
            if(empty.Inventory.Total<=mass && reserve>0){
                double fill=geometry.Receiver*Math.Min(1,(mass-empty.Inventory.Total)/reserve);
                result=Inventory(sat.Cycle,mass,fill,0);
                if(result.Error<1e-4){
                    result.Diagnostic=sat.SC==0?"充注不足·阀前过冷消失，储液器液位下降":"过冷度处于 0.01 K 下限，储液器液位下降";
                    return result;
                }
            }
            if(empty.Inventory.Total>mass && sat.SC==0){
                result=Newton(edge,mass,new[]{sat.Te,sat.Tc,.00001},true);
                if(result!=null)return result;
                throw new InvalidOperationException("充注不足·阀前带气，0 < x < 0.25 内无收敛解，请检查充注量。");
            }
            throw new InvalidOperationException("阀前过冷低于 0.01 K，处于饱和边界的数值容差带。");
        }
        FastFluidTable ScanTable(CycleSpec s,bool speed,double from,double to,Action<string> report)
        {
            try{
                // Drift-flux needs local surface tension from the full phase split.
                if(geometry.Model==VoidModel.RouhaniAxelsson)return null;
                double upper=s.High+15+(speed?0:Math.Max(0,Math.Max(from,to)-s.Sink));
                double lo=RefpropNative.Query(file,"TQ",s.Low+258.15,1,false,true).P;
                double hi=RefpropNative.Query(file,"TQ",upper+273.15,0,false,true).P;
                return FastFluidTable.ForCycle(file,.95*lo,1.03*(hi+s.DropC),token);
            }catch(OperationCanceledException){throw;}
            catch(Exception ex){if(report!=null)report("采用原生 EOS   "+ex.Message);return null;}
        }
        ChargePoint SeededSolve(CycleSpec s,double mass,FastFluidTable table)
        {
            if(table!=null){
                try{
                    ChargePoint seed;
                    preview=table;
                    try{seed=Newton(Hardware(s),mass,new[]{s.Low,s.High,s.SC},false);}
                    finally{preview=null;}
                    // Never carry approximate states, paths or residuals into the EOS solve.
                    if(seed!=null){
                        var exact=Newton(Hardware(s),mass,new[]{seed.Te,seed.Tc,seed.SC},false);
                        if(exact!=null){SeededPoints++;return exact;}
                    }
                }catch(OperationCanceledException){throw;}
                catch(Exception){token.ThrowIfCancellationRequested();}
            }
            return Solve(s,mass);
        }
        internal List<DriftRow> Scan(CycleSpec input,double mass,bool speed,double from,double to,int count,Action<string> report,bool fast=false)
        {
            if(count<1 || count>101 || count>1 && (from==to || !Number.Valid(from) || !Number.Valid(to)))throw new ArgumentException("请核对扫描范围与点数（2–101）。");
            if(!(mass>0&&Number.Valid(mass)))throw new ArgumentException("指定总充注量须为有限正数。");
            SeededPoints=NativeEvaluations=0;
            var table=fast&&count>1?ScanTable(input,speed,from,to,report):null;
            var rows=new List<DriftRow>();
            for(int i=0;i<count;i++){
                token.ThrowIfCancellationRequested();
                double x=count==1?(speed?input.Rpm:input.Sink):from+(to-from)*i/(count-1);
                if(report!=null)report("定充注量    "+(i+1)+" / "+count);
                var s=input.Copy();
                if(speed)s.Rpm=x;else{s.High+=x-s.Sink;s.Sink=x;}
                ChargePoint ideal;
                if(table==null)ideal=Calibrate(s);
                else{
                    try{ideal=Inventory(new CycleSolver(file,token,table).Run(Hardware(s),false),0,geometry.Receiver,0);}
                    catch(OperationCanceledException){throw;}
                    catch(Exception){ideal=Calibrate(s);}
                }
                s.Low=ideal.Te;s.High=ideal.Tc;
                var actual=SeededSolve(s,mass,table);
                rows.Add(new DriftRow{X=x,Actual=actual,Ideal=ideal});
            }
            return rows;
        }
    }
}