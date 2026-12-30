using System;
using System.Linq;
using System.Threading;
using System.Collections.Generic;

namespace RefpropQuery
{
    internal sealed class ExergyPart
    {
        internal string Name;
        internal double Loss,Share,Efficiency;
    }
    internal sealed class ExergyResult
    {
        internal StatePoint Dead;
        internal Dictionary<string,double> Physical=new Dictionary<string,double>();
        internal List<ExergyPart> Parts=new List<ExergyPart>();
        internal double ColdGain,HotGain,Destroyed,Residual,Efficiency;
        internal double RejectionLoss=double.NaN,ColdResidual=double.NaN;
        internal double Useful {get{return ColdGain+HotGain;}}
    }
    internal static class ExergyAnalyzer
    {
        // Constant-capacity counterflows. Heat rejected by the motor goes to T0.
        // A common feed datum is retained across the separator and mixer so the
        // species reference offsets cancel on recombination.
        internal static ExergyResult Analyze(AdvCycleResult r)
        {
            var s=r.Spec;
            double t=s.T0+273.15,m=r.Main,j=r.Injected,g=r.Flow;
            var d=RefpropNative.Query(r.File,"TP",t,s.P0,false,true);
            var result=new ExergyResult{Dead=d};
            StatePoint liquidDead=d,vaporDead=d;
            if(s.Kind==Topology.Flash&&r.Throttle.Split.Feed.Mole.Length>1){
                liquidDead=RefpropNative.QueryComposition(r.File,"TP",t,s.P0,false,true,r.Throttle.Split.Liquid);
                vaporDead=RefpropNative.QueryComposition(r.File,"TP",t,s.P0,false,true,r.Throttle.Split.Vapor);
            }
            Func<StatePoint,double> ex=delegate(StatePoint v){
                StatePoint dead=v==r.Injection?vaporDead:
                    v==r.Liquid||v==r.Four||v==r.One||v==r.Suction||v==r.First?liquidDead:d;
                return v.H-dead.H-t*(v.S-dead.S);
            };
            foreach(var point in r.Points)result.Physical.Add(point.Key,ex(point.Value));
            Action<string,double,double> add=delegate(string name,double entropy,double fuel){
                double loss=t*entropy;
                if(!Number.Valid(loss))throw new InvalidOperationException("熵产计算无效，请核对外侧流体温度。");
                if(loss< -1e-7 && r.Feasible)throw new InvalidOperationException(name+" 熵产为负，请检查换热方向或物性。");
                if(loss<0 && loss>=-1e-7)loss=0;
                result.Parts.Add(new ExergyPart{Name=name,Loss=loss,
                    Efficiency=fuel>1e-10&&loss>=-1e-6?1-loss/fuel:double.NaN});
            };
            add("驱动电机",(r.Total-s.Aux-r.Work)/t,r.Total-s.Aux);
            if(s.Aux>0)add("辅机",s.Aux/t,s.Aux);
            StatePoint first=r.Evi?r.First:r.Discharge;
            add(r.Evi?"一级压缩":"压缩机",m*(first.S-r.Suction.S),m*(first.H-r.Suction.H));
            if(r.Evi){
                add("二级压缩",g*(r.Discharge.S-r.Mix.S),g*(r.Discharge.H-r.Mix.H));
                add("补气混合",g*r.Mix.S-m*r.First.S-j*r.Injection.S,m*ex(r.First)+j*ex(r.Injection));
                bool flash=s.Kind==Topology.Flash;
                double flow=flash?g:j;
                add("中压节流",flow*(r.Throttle.S-r.Three.S),flow*ex(r.Three));
                if(flash)add("闪蒸分离",m*r.Liquid.S+j*r.Injection.S-g*r.Throttle.S,g*ex(r.Throttle));
                else add("经济器",m*(r.Liquid.S-r.Three.S)+j*(r.Injection.S-r.Throttle.S),
                    m*Math.Max(0,ex(r.Three)-ex(r.Liquid))+j*Math.Max(0,ex(r.Throttle)-ex(r.Injection)));
            }else if(r.Suction!=r.One){
                add("内回热器",m*(r.Suction.S-r.One.S+r.Liquid.S-r.Three.S),
                    m*(Math.Max(0,ex(r.Three)-ex(r.Liquid))+Math.Max(0,ex(r.One)-ex(r.Suction))));
            }
            add(r.Evi?"二次节流":"膨胀阀",m*(r.Four.S-r.Liquid.S),m*ex(r.Liquid));
            if(r.Evap.Out<=-273.15)throw new ArgumentException("外侧出口温度低于绝对零度。");
            double dsCold=s.CE*Math.Log((r.Evap.Out+273.15)/(s.Source+273.15));
            double dsHot=s.CC*Math.Log((r.Cond.Out+273.15)/(s.Sink+273.15));
            result.ColdGain=-r.Cold-t*dsCold;
            result.HotGain=r.Heat-t*dsHot;
            add("蒸发器",m*(r.One.S-r.Four.S)+dsCold,
                m*Math.Max(0,ex(r.Four)-ex(r.One))+Math.Max(0,-result.ColdGain));
            add(r.Gas?"气体冷却器":"冷凝器",g*(r.Three.S-r.Discharge.S)+dsHot,
                g*Math.Max(0,ex(r.Discharge)-ex(r.Three))+Math.Max(0,-result.HotGain));
            result.Destroyed=result.Parts.Sum(k=>k.Loss);
            result.Residual=r.Total-result.Useful-result.Destroyed;
            if(Math.Abs(result.Residual)>=1e-5)throw new InvalidOperationException("整机㶲衡算未通过。");
            foreach(var k in result.Parts)k.Share=result.Destroyed>0?k.Loss/result.Destroyed:double.NaN;
            // With no heat recovery, return the hot secondary stream to its inlet
            // temperature by rejecting heat to T0. This requires Sink >= T0.
            if(s.Sink>=s.T0){
                result.RejectionLoss=t*(r.Heat/t-dsHot);
                result.ColdResidual=r.Total-result.ColdGain-result.Destroyed-result.RejectionLoss;
                if(Math.Abs(result.ColdResidual)>=1e-5)throw new InvalidOperationException("仅制冷㶲衡算未通过。");
            }
            if(!r.Feasible){
                r.Notes.Add("不可行点仅供夹点诊断，不报告㶲损与效率。");
                foreach(var part in result.Parts)part.Loss=part.Share=part.Efficiency=double.NaN;
                result.Residual=result.ColdResidual=result.Destroyed=result.RejectionLoss=double.NaN;
            }
            result.Efficiency=r.Feasible?result.Useful/r.Total:double.NaN;
            return result;
        }
    }

    internal sealed class DropInRow
    {
        internal Fluid Fluid;
        internal AdvCycleResult Result;
        internal string Error;
        internal bool Hot {get{return Result!=null&&Result.Discharge.T-273.15>Result.Spec.Alarm;}}
        internal double[] Metrics(){
            var r=Result;
            return new[]{r.Cold,r.COP,r.Heat,r.Total,r.Discharge.T-273.15,r.Low,r.High,r.High/r.Low,
                r.Volumetric,r.Exergy.Efficiency*100,r.Evap.Pinch,r.Cond.Pinch,r.Displacement,
                r.Evap.UA,r.Cond.UA,r.Spec.Rpm};
        }
    }
    internal static class DropInComparator
    {
        internal static List<DropInRow> Run(Fluid basis,IEnumerable<Fluid> candidates,AdvCycleSpec design,
            bool fixedCapacity,bool fixedUA,CancellationToken token,Action<string> progress)
        {
            var spec=design.Copy();spec.Displacement=0;
            var anchor=new AdvCycleSolver(basis.FileName,token).Run(spec,false);
            if(fixedUA&&!anchor.Feasible)throw new ArgumentException("基准工况存在温差交叉，无法固定 UA。");
            var rows=new List<DropInRow>{new DropInRow{Fluid=basis,Result=anchor}};
            spec.Displacement=fixedCapacity?0:anchor.Displacement;
            foreach(var fluid in candidates){
                token.ThrowIfCancellationRequested();
                if(rows.Any(x=>x.Fluid.FileName==fluid.FileName))continue;
                var row=new DropInRow{Fluid=fluid};rows.Add(row);
                if(progress!=null)progress("同机型对比    "+fluid.Code);
                try{
                    var solver=new AdvCycleSolver(fluid.FileName,token);
                    row.Result=fixedUA?Match(solver,spec.Copy(),anchor):solver.Run(spec,false);
                }catch(OperationCanceledException){throw;}
                catch(Exception ex){row.Error=ex.Message;}
            }
            return rows;
        }

        static double Error(AdvCycleResult r,AdvCycleResult basis){
            return !r.Feasible?double.PositiveInfinity:Math.Max(Math.Abs(r.Evap.UA/basis.Evap.UA-1),
                Math.Abs(r.Cond.UA/basis.Cond.UA-1));
        }
        static void Adjust(AdvCycleSpec s,bool gas,double dx,double dy){
            s.Evap+=dx;
            if(gas)s.Outlet+=dy;else s.Cond+=dy;
        }
        // Re-evaluate the full topology (including pressure search) at each trial.
        static AdvCycleResult Match(AdvCycleSolver solver,AdvCycleSpec s,AdvCycleResult basis)
        {
            var r=solver.Run(s,false);
            for(int k=0;k<12&&!r.Feasible;k++){
                Adjust(s,r.Gas,Math.Min(0,r.Evap.Pinch-1),Math.Max(0,1-r.Cond.Pinch));
                r=solver.Run(s,false);
            }
            for(int k=0;k<24&&r.Feasible;k++){
                double err=Error(r,basis);
                if(err<1e-4)return r;
                const double dt=.02;
                var a=s.Copy();Adjust(a,r.Gas,-dt,0);
                var b=s.Copy();Adjust(b,r.Gas,0,dt);
                var left=solver.Run(a,false);var right=solver.Run(b,false);
                double ex=(r.Evap.UA-left.Evap.UA)/dt,ey=(right.Evap.UA-r.Evap.UA)/dt;
                double cx=(r.Cond.UA-left.Cond.UA)/dt,cy=(right.Cond.UA-r.Cond.UA)/dt;
                double det=ex*cy-ey*cx;
                if(!Number.Valid(det)||Math.Abs(det)<1e-14)break;
                double e=basis.Evap.UA-r.Evap.UA,c=basis.Cond.UA-r.Cond.UA;
                double dx=(e*cy-c*ey)/det,dy=(ex*c-cx*e)/det;
                bool moved=false;
                for(double scale=Math.Min(1,10/Math.Max(Math.Abs(dx),Math.Abs(dy)));scale>1e-5;scale/=2){
                    var next=s.Copy();Adjust(next,r.Gas,scale*dx,scale*dy);
                    try{
                        var trial=solver.Run(next,false);
                        if(Error(trial,basis)<err){s=next;r=trial;moved=true;break;}
                    }catch(OperationCanceledException){throw;}
                    catch(ArgumentException){continue;}
                    catch(InvalidOperationException){continue;}
                }
                if(!moved)break;
            }
            throw new InvalidOperationException("两器 UA 未能同时匹配，请检查换热温差或机型负荷。");
        }

        internal static Sheet Matrix(List<DropInRow> rows,bool relative)
        {
            string[] names={"制冷量","COP","制热量","总电功率","排气温度","蒸发绝压","高侧绝压","压比",
                "容积制冷量","冷热㶲效率","蒸发夹点","高侧夹点","每转排量","蒸发 UA","高侧 UA","转速"};
            string[] units={"kW","","kW","kW","°C","kPa","kPa","","kJ/m³","%","K","K","cm³/rev","kW/K","kW/K","rpm"};
            var labels=new List<string>{"工质","状态"};
            for(int i=0;i<names.Length;i++){
                labels.Add(names[i]+(relative?" Δ%":" "+units[i]));
                if(!relative&&i<2)labels.Add(names[i]+" Δ%");
            }
            labels.Add("GWP100");labels.Add("安全等级");
            var sheet=new Sheet(labels.ToArray());
            double[] basis=rows[0].Metrics();
            foreach(var row in rows){
                var cells=new List<object>{row.Fluid.Code};
                if(row.Result==null){
                    cells.Add(row.Error);while(cells.Count<labels.Count-2)cells.Add("");
                }else{
                    cells.Add((row==rows[0]?"基准 ":"")+(row.Hot?"排气超温 ":"")+(row.Result.Feasible?"":"温差交叉"));
                    var v=row.Metrics();
                    for(int i=0;i<v.Length;i++){
                        if(!relative)cells.Add(v[i]);
                        if(relative||i<2)cells.Add(Math.Abs(basis[i])<1e-10?double.NaN:(v[i]-basis[i])*100/Math.Abs(basis[i]));
                    }
                }
                var safety=FluidSafety.For(row.Fluid);
                cells.Add(safety.Gwp);cells.Add(safety.Group);
                sheet.Add(cells.ToArray());
            }
            return sheet;
        }
    }
}
