using System;
using System.Linq;
using System.Threading;
using R=RefpropQuery.RefpropNative;

namespace RefpropQuery
{
    internal static class AuditRegressionChecks
    {
        const string A="R134A.FLD", B="R407C.MIX", C="CO2.FLD", W="WATER.FLD";
        static readonly CancellationToken Token=CancellationToken.None;
        static void Check(bool ok,string message){
            if(!ok)throw new InvalidOperationException("Audit regression: "+message);
        }
        static void Reject(Action action,string message){
            try{action();}
            catch(Exception e){
                Check(e.Message.Contains(message),e.ToString());
                Console.WriteLine("Rejected: "+e.Message);return;
            }
            throw new InvalidOperationException("Expected rejection: "+message);
        }
        static void Grid(bool legacy){
            var g=new FastFluidTable(C,2000,12000,48,64,Token,legacy);
            double[] max=new double[4];int count=0;
            Action<double,double> probe=(p,t)=>{
                var u=R.Query(C,"TP",t,p,false,true);
                var v=g.EvalTP(t,p);
                var ph=g.EvalPH(p,u.H);
                var ps=g.EvalPS(p,u.S);
                Check(Math.Abs(ph.T-t)<1e-5&&Math.Abs(ps.T-t)<1e-5,"PH/PS "+p+" "+t);
                Check(u.Q==v.Q&&v.D>0&&v.Cp>0,"phase and positivity "+p+" "+t);
                double[] e={v.D/u.D-1,v.H/u.H-1,v.S/u.S-1,v.Cp/u.Cp-1};
                for(int k=0;k<4;k++)max[k]=Math.Max(max[k],Math.Abs(e[k]));
                count++;
            };
            foreach(double p in new[]{3000,5000,6900,7200}){
                double ts=R.Query(C,"PQ",p,0,false,true).T;
                foreach(double dt in new[]{-.05,-.001,.001,.05})probe(p,ts+dt);
            }
            foreach(double p in new[]{7380,7500,7900,8000,8500,9000,10000})
                for(int j=0;j<=100;j++)probe(p,302.15+.2*j);
            Console.WriteLine("Grid legacy={0}, n={1}, max D,H,S,Cp={2}, native calls={3}",
                legacy,count,string.Join(",",max.Select(x=>x.ToString("G12"))),g.FallbackCount);
            Check(max.All(x=>x<1e-6),"critical region");
            R.ReferenceState="ASH";R.ReferenceState="DEF";
            Reject(()=>g.EvalTP(315,9000),"reference");
        }
        static void Cycles(){
            try{
                foreach(string code in R.References){
                    R.ReferenceState=code;
                    var a=new AdvCycleSolver(B,Token).Run(new AdvCycleSpec{Kind=Topology.Flash,Optimize=false,Source=15},false);
                    Check(a.Feasible&&Math.Abs(a.Exergy.Residual)<1e-7&&a.Exergy.Parts.All(p=>p.Loss>=0)&&
                        Math.Abs(a.Residual/a.Heat)<1e-6&&a.SpeciesError<1e-8,"split balances");
                    foreach(var pair in a.Points.Where(p=>p.Value==a.Liquid||p.Value==a.Injection)){
                        var z=pair.Value==a.Liquid?a.Throttle.Split.Liquid:a.Throttle.Split.Vapor;
                        var dead=R.QueryComposition(B,"TP",298.15,101.325,false,true,z);
                        double expected=pair.Value.H-dead.H-298.15*(pair.Value.S-dead.S);
                        double actual=a.Exergy.Physical[pair.Key];
                        Console.WriteLine("{0} {1} e={2:G13} independent={3:G13} balance={4:G8} species={5:G8}",
                            code,pair.Key,actual,expected,a.Exergy.Residual,a.SpeciesError);
                        Check(Math.Abs(actual-expected)<1e-8,"composition dead state");
                    }
                }
            }finally{R.ReferenceState="DEF";}
            var v=new AdvCycleSolver(C,Token).Run(new AdvCycleSpec{Kind=Topology.GasCooler,CC=.32},false);
            Console.WriteLine("Gas P={0:G12} COP={1:G12} pinch={2:G12}",v.High,v.COP,v.Cond.Pinch);
            Check(v.Feasible&&v.Cond.Pinch>1e-6&&v.COP>2.41,"feasible optimum");
            var invalid=new AdvCycleSolver(A,Token).Run(new AdvCycleSpec{Source=-10},false);
            Check(!invalid.Feasible&&double.IsNaN(invalid.Exergy.Destroyed)&&double.IsNaN(invalid.Exergy.Efficiency),"infeasible ranking");
            Reject(()=>new StageSolver(Token).Run(new StageSpec{Gap=1e-9,Auto=false,Mid=-10}),"夹点");
        }
        static void Dynamics(){
            double amount=new MoistAir(-10,95).Available(-10.2);
            Console.WriteLine("Ice available={0:G12}",amount);
            Check(Math.Abs(amount-.00010768882)<1e-10,"ice frost point");
            var solver=new DynamicsSolver(Token);
            foreach(double d in new[]{1,5}){
                var spec=new FrostSpec{Defrost=d};
                var run=solver.Frost(spec);var r=run.Best;
                double supply=(run.Cycle.Last().Time-r.Time)*60*(spec.WattsKW+spec.ReverseKW);
                double residual=supply-r.Metal-r.Ice-r.Fusion-r.Vapor-r.Loss-r.Surplus;
                Console.WriteLine("Defrost min={0} trigger={1} m={2:G10} sec={3:G10} in={4:G10} metal={5:G10} ice={6:G10} latent={7:G10} vapor={8:G10} losses={9:G10} surplus={10:G10} residual={11:G8}",
                    d,r.Time,r.Mass,r.Seconds,supply,r.Metal,r.Ice,r.Fusion,r.Vapor,r.Loss,r.Surplus,residual);
                Check(Math.Abs(residual)<1e-6&&supply>=333.55*r.Mass&&
                    Math.Abs(r.RetainedKg+r.EvapKg+r.DrainKg-r.Mass)<1e-10,"defrost budget");
                var last=run.Rows.Last();
                Console.WriteLine("Fan {0:G10} Pa, {1:G10} m3/h",last.PressurePa,last.Airflow);
                Check(Math.Abs(last.PressurePa-spec.ShutoffPa+(spec.ShutoffPa-spec.DesignPa)*
                    Math.Pow(last.Airflow/spec.Volume,2))<1e-8,"fan operating point");
            }
            Reject(()=>solver.Frost(new FrostSpec{WattsKW=0}),"净除霜");
            var coarse=solver.Load(new LoadSpec()).Rows.Last();
            var fine=solver.Load(new LoadSpec{Step=7.5}).Rows.Last();
            double diff=coarse.Energy/fine.Energy-1;
            Console.WriteLine("Thermostat dE={0:G12}, dT={1:G12}",diff,coarse.Temperature-fine.Temperature);
            Check(Math.Abs(diff)<.002&&Math.Abs(coarse.Temperature-fine.Temperature)<.05,"event time");
        }
        static void Charge(){
            var cycle=new CycleSolver(B,Token).Run(new CycleSpec(),false);
            var geometry=new ChargeSpec();
            var full=ChargeEstimator.Run(B,cycle,geometry,Token);
            var table=ChargeEstimator.Run(B,cycle,geometry,Token,null,FastFluidTable.Build(B,90,3000));
            Console.WriteLine("R407C charge={0:G12} liquid={1:G12} errors={2:G8},{3:G8}",
                table.Total,table.LiquidKg,table.Total-full.Total,table.LiquidKg-full.LiquidKg);
            Check(Math.Abs(table.Total-full.Total)<1e-8&&Math.Abs(table.LiquidKg-full.LiquidKg)<1e-8,"local split");
            var s=new CycleSpec{Mode=3,Target=80,SC=0};
            var solver=new ChargeDrivenSolver(A,new ChargeSpec{Volumes=new[]{3.5,1.8,.4,.25,.12,.2,.25}},Token);
            double edge=solver.Calibrate(s).Inventory.Total;
            s.SC=.01;
            double mid=(edge+solver.Calibrate(s).Inventory.Total)/2;
            var p=solver.Solve(s,mid);
            Console.WriteLine("Charge edge {0:G12} mid {1:G12} SC {2:G12} fill {3:G12} err {4:G12}",edge,mid,p.SC,p.Fill,p.Error);
            Check(p.SC>0&&p.SC<.01&&p.Fill==.5&&p.Error<2e-5,"continuous SC");
        }
        static void Gravity(){
            double rho=R.Query(W,"TP",300,300).D;
            foreach(bool layer in new[]{false,true})
                foreach(int direction in new[]{0,1,2,3}){
                    var spec=new TubeInput{File=W,Length=1,Orientation=direction==3?1:direction,ZeroGravity=direction==3,
                        Tubes=1,Diameter=.01,Flow=.001,ExternalT=300,Pressure=300,
                        Enthalpy=R.Query(W,"TP",300,300).H,SupercriticalStratification=layer};
                    var result=new TubeExchangerSolver(spec).Run(Token);
                    double grav=result.Nodes.Sum(n=>n.Gravity)*1000;
                    Console.WriteLine("Tube layered={0} direction={1} Pa head={2:G10} total={3:G10} reduced={4:G10}",
                        layer,direction,grav,result.Drop*1000,result.ReducedDrop*1000);
                    Check(Math.Abs(grav-(direction==1?-1:direction==2?1:0)*rho*9.80665)<.04&&
                        Math.Abs(result.Drop-result.Nodes.Sum(n=>n.Gravity+n.Friction+n.Accel))<1e-8,"water column");
                }
            foreach(double angle in new[]{-90,0,90}){
                var s=new PlateSpec{Inclination=angle};
                var result=PlateExchangerSolver.Run(s,Token);
                double head=result.Cells.Sum(n=>n.Gravity);
                Console.WriteLine("Plate angle={0} head={1:G10} kPa",angle,head);
                Check(Math.Sign(head)==Math.Sign(angle)&&
                    Math.Abs(result.Drop-result.Cells.Sum(n=>n.Gravity+n.Friction+n.Accel))<1e-7,"plate momentum");
            }
        }
        static void Network(){
            var dup=FlowsheetNetwork.Create(0,A);dup.Anchors[1]=dup.Anchors[0];
            Check(FlowsheetDesigner.Diagnose(dup).Contains("重复"),"DOF");
            Reject(()=>new NetworkSolver(dup,Token).Solve(),"重复");
            dup.Anchors[1]=new NetAnchor{Kind=dup.Anchors[0].Kind,Stream=dup.Anchors[0].Stream,Value=30};
            Reject(()=>new NetworkSolver(dup,Token).Solve(),"冲突");
            var r=FlowsheetNetwork.Create(3,A);
            r.Units.First(z=>z.Type=="Regenerator").Effect=1;r.Units.Last().Offset=0;
            Reject(()=>new NetworkSolver(r,Token).Solve(),"回热夹点");
            var g=FlowsheetNetwork.Create(0,A);g.Auxiliary=.15;
            new NetworkSolver(g,Token).Solve();
            Console.WriteLine("Network auxiliary={0} total exergy residual={1:G12}",g.Auxiliary,g.ExergyResidual);
            Check(g.Converged&&Math.Abs(g.Electric+g.Auxiliary-g.TotalDestroyed-g.Components.Sum(c=>c.ExternalExergy))<1e-8,"auxiliary");
            foreach(double v in new[]{double.NaN,double.PositiveInfinity}){
                g.Auxiliary=v;Reject(()=>new NetworkSolver(g,Token).Solve(),"辅机");
                Check(!g.Converged&&double.IsInfinity(g.Norm),"failure flag");
            }
        }
        internal static void Run(){
            R.ReferenceState="DEF";
            Reject(()=>R.Field("新A",6),"ASCII");
            Grid(false);Grid(true);Cycles();Gravity();Network();Charge();Dynamics();
            Console.WriteLine("AuditRegressionChecks PASS");
        }
    }
}
