using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Row=System.Collections.Generic.Dictionary<string,object>;

namespace RefpropQuery
{
    internal static class BenchmarkChecks
    {
        static void Require(bool ok,string label)
        {
            if(!ok)throw new InvalidOperationException("Benchmark: "+label);
        }
        static void Log(string format,params object[] args)
        {
            Console.WriteLine(string.Format(Number.Inv,format,args));
        }
        static double N(Row r,string k){return Convert.ToDouble(r[k],Number.Inv);}
        static double Near(double value,double expected,double limit,string label)
        {
            double err=Math.Abs(value-expected);
            Require(err<limit,label+" "+Number.Show(value)+" vs "+Number.Show(expected)+" limit "+Number.Show(limit));
            return err;
        }
        static double Rel(double value,double expected,double tol,string label)
        {
            return Near(value,expected,Math.Max(1e-12,Math.Abs(expected)*tol),label)/Math.Max(1e-12,Math.Abs(expected));
        }
        static Row[] Rows(Row db,string name,int count)
        {
            var rows=((object[])db[name]).Cast<Row>().ToArray();
            Require(rows.Length>=count,name+" count");
            return rows;
        }
        internal static void Run(string dir)
        {
            string root=AppDomain.CurrentDomain.BaseDirectory;
            string file=new[]{root,Path.Combine(root,"benchmarks"),Path.Combine(root,"..","benchmarks")}
                .Select(x=>Path.Combine(x,"benchmarks.json")).First(File.Exists);
            var db=(Row)new JavaScriptSerializer().DeserializeObject(File.ReadAllText(file));
            Log("Frozen references {0}",string.Join(", ",((Row)db["versions"]).Select(x=>x.Key+" "+x.Value)));
            string old=RefpropNative.ReferenceState;
            try{
                RefpropNative.ReferenceState="DEF";
                Points(Rows(db,"points",15));
                Air(Rows(db,"air",8));
                Cycles(Rows(db,"cycles",6),(Row)db["cycleInputs"]);
                Tubes(Rows(db,"tubes",12));
                Accuracy();
                Stress();
            }finally{RefpropNative.ReferenceState=old;}
        }

        static void Points(Row[] rows)
        {
            double worst=0,independent=0;
            var transport=new double[4];
            foreach(var row in rows){
                string file=(string)row["file"],id=file+" "+Number.Show(N(row,"T"));
                var s=RefpropNative.Query(file,"TP",N(row,"T"),N(row,"P"));
                var sat=RefpropNative.Query(file,"PQ",N(row,"sigmaP"),0);
                string[] keys={"T","P","D","H","S","Cp","Cv","W","JT","KappaT","Beta","mu","k","sigma","sigmaT"};
                double[] values={s.T,s.P,s.D,s.H,s.S,s.Cp,s.Cv,s.W,s.JT,s.KappaT,s.Beta,
                    s.Viscosity,s.Conductivity,sat.Surface,sat.T};
                for(int i=0;i<keys.Length;i++){
                    string key=keys[i];
                    worst=Math.Max(worst,Rel(values[i],N((Row)row["REFPROP"],key),2e-5,id+" REFPROP "+key));
                    // HEOS uses different transport fits, especially R32 conductivity.
                    double tol=key=="mu"?.04:key=="k"?(file=="R32.FLD"?.15:.03):key=="sigma"?.03:5e-4;
                    double err=Rel(values[i],N((Row)row["HEOS"],key),tol,id+" HEOS "+key);
                    if(i<11)independent=Math.Max(independent,err);
                    else{
                        transport[i-11]=Math.Max(transport[i-11],err);
                        if(err>.03)Log("HEOS model discrepancy {0} {1}: {2:G9} vs {3:G9}, {4:P5}",id,key,values[i],N((Row)row["HEOS"],key),err);
                    }
                }
            }
            Log("HEOS max mu {0:P5}, k {1:P5}, sigma {2:P5}, sigmaT {3:P5}",transport[0],transport[1],transport[2],transport[3]);
            Log("A {0} x 15 fields, max relative REFPROP {1:G4}, HEOS thermodynamics {2:G4}",rows.Length,worst,independent);
        }

        static void Air(Row[] rows)
        {
            double dew=0,w=0,h=0,rho=0;
            foreach(var row in rows){
                double t=N(row,"dryC"),rh=N(row,"RH")*100;
                Near(N(row,"P"),101.325,1e-10,"air pressure");
                // HAPropsSI uses ice saturation below freezing. MoistAir accepts
                // RH over liquid water and reports a water dew point. Preserve
                // vapor partial pressure in both conversions (Magnus fits).
                if(t<0)rh*=Math.Exp(22.587*t/(273.86+t)-17.625*t/(243.04+t));
                var m=new MoistAir(t,rh);
                double td=m.Dew;
                if(td<0){
                    double log=17.625*td/(243.04+td);
                    td=273.86*log/(22.587-log);
                }
                string label="air "+Number.Show(t);
                dew=Math.Max(dew,Near(td+273.15,N(row,"T_dew"),.15,label+" dew/frost"));
                w=Math.Max(w,Near(m.Omega,N(row,"W"),1e-4,label+" W"));
                h=Math.Max(h,Near(m.Enthalpy,N(row,"Hda"),.26,label+" Hda"));
                rho=Math.Max(rho,Near(m.Density,N(row,"rho_da"),.0015,label+" density"));
            }
            Log("B {0} air, water/ice conventions aligned. Max dew/frost {1:G5} K, W {2:G5}, h {3:G5} kJ/kg, rho {4:G5} kg/m3",rows.Length,dew,w,h,rho);
        }

        static void Cycles(Row[] rows,Row input)
        {
            foreach(var row in rows){
                string kind=(string)row["kind"],file=(string)row["file"],id=file+" "+kind;
                var spec=new AdvCycleSpec{
                    Kind=kind.StartsWith("gas")?Topology.GasCooler:kind=="flash"?Topology.Flash:Topology.IHX,
                    Evap=N(row,"evap"),Cond=N(row,"cond"),Effect=N(row,"effect"),Optimize=kind=="gas_opt",
                    High=kind=="gas"?9500:0,Outlet=N(input,"outlet"),Capacity=N(input,"capacity"),
                    SH=N(input,"SH"),SC=N(input,"SC"),Efficiency=N(input,"efficiency"),Drive=N(input,"drive"),
                    T0=N(input,"T0")-273.15,P0=N(input,"P0"),Source=N(row,"evap")+N(input,"sourceAboveEvap"),
                    Sink=N(input,"sink"),CE=N(input,"CE"),CC=N(input,"CC")};
                var r=new AdvCycleSolver(file,CancellationToken.None).Run(spec,false);
                double worst=0;
                foreach(string backend in new[]{"REFPROP","HEOS"}){
                    var a=(Row)row[backend];
                    string label=id+" "+backend+" ";
                    double[] actual={r.High,r.Main,r.Flow,r.Injected,r.COP,r.Discharge.T,r.Exergy.Destroyed};
                    string[] keys={"high","main","flow","injection","COP","discharge","destroyed"};
                    for(int k=0;k<keys.Length;k++)
                        worst=Math.Max(worst,Rel(actual[k],N(a,keys[k]),5e-4,label+keys[k]));
                    var parts=(Row)a["parts"];
                    Require(parts.Count==r.Exergy.Parts.Count,label+"component count");
                    foreach(var part in r.Exergy.Parts){
                        double e=N(parts,part.Name);
                        Near(part.Loss,e,Math.Max(1e-7,Math.Abs(e)*5e-4),label+part.Name);
                    }
                    if(backend=="HEOS"){
                        Rel(r.COP,N(a,"tespyCOP"),5e-4,id+" TESPy COP");
                        var legs=Rows(a,"tespy",r.Evi?2:1);
                        for(int k=0;k<legs.Length;k++){
                            Rel(k==0?r.Main:r.Flow,N(legs[k],"flow"),5e-4,id+" TESPy flow");
                            Rel(r.Evi&&k==0?r.First.T:r.Discharge.T,N(legs[k],"T"),5e-4,id+" TESPy T");
                        }
                    }
                }
                Log("C {0} high {1:F3} kPa, COP {2:F7}, flow {3:G7}, Ed {4:G7} kW, max relative {5:G4}",id,r.High,r.COP,r.Flow,r.Exergy.Destroyed,worst);
            }
        }

        // Exercise the actual private production kernels at controlled inputs
        // without making changes to DetailedComponents.cs or duplicating them.
        internal static void CheckRoundTubes(){
            var path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"benchmarks","benchmarks.json");
            Tubes(Rows((Row)new JavaScriptSerializer().DeserializeObject(File.ReadAllText(path)),"tubes",12));
        }
        static void Tubes(Row[] rows)
        {
            const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
            var solver=typeof(TubeExchangerSolver);
            var single=solver.GetMethod("Single",flags);
            var htc=solver.GetMethod("Htc",flags);
            var friction=solver.GetMethod("Friction",flags);
            double worst=0;
            foreach(var row in rows){
                double d=N(row,"d"),g=N(row,"G"),x=N(row,"x"),sigma=N(row,"sigma");
                var s=new TubeInput{Diameter=d,Flow=g*Math.PI*d*d/4,Tubes=1,
                    Wall=N(row,"wall"),Metal=N(row,"metal"),ExternalH=N(row,"ext"),Roughness=N(row,"rough")};
                var tube=new TubeExchangerSolver(s);
                solver.GetField("critical",flags).SetValue(tube,4000.0);
                var l=new StatePoint{D=N(row,"l"),Cp=N(row,"cp")/1000,Conductivity=N(row,"k"),Viscosity=N(row,"muL")*1e6};
                var v=new StatePoint{D=N(row,"v"),Cp=1,Conductivity=.015,Viscosity=N(row,"muV")*1e6,H=N(row,"latent")/1000};
                var r=new StatePoint{P=4000*N(row,"reduced"),T=290,M=N(row,"M"),Q=x,Split=new PhaseSplit{L=l,V=v}};
                var node=new TubeNode{State=r,Outer=r.T-N(row,"dt")};
                double shah=(double)htc.Invoke(tube,new object[]{node});
                node.Outer=r.T+N(row,"dt");
                double[] values={(double)single.Invoke(tube,new object[]{l,g}),shah,
                    (double)htc.Invoke(tube,new object[]{node}),(double)friction.Invoke(tube,new object[]{r}),
                    ChargeEstimator.Alpha(VoidModel.Zivi,x,l.D,v.D,d,g,sigma),
                    ChargeEstimator.Alpha(VoidModel.RouhaniAxelsson,x,l.D,v.D,d,g,sigma)};
                string[] keys={"Gnielinski","Shah","GungorWinterton","LockhartMartinelli","Zivi","RouhaniAxelsson"};
                for(int i=0;i<keys.Length;i++)
                    worst=Math.Max(worst,Rel(values[i],N(row,keys[i]),1e-4,keys[i]));
            }
            Log("D {0} x 6 correlations, max relative {1:G5}",rows.Length,worst);
        }
        static void Accuracy()
        {
            Accuracy("R134A.FLD");
            Accuracy("R407C.MIX");
        }

        static void Accuracy(string file)
        {
            Log("100 deterministic single-phase PH points, {0}",file);
            var h=FastFluidTable.Build(file,90,3000);
            var old=new FastFluidTable(file,90,3000,48,64,CancellationToken.None,true);
            var random=new Random(7021);
            var max=new double[2,3];
            var rms=new double[3];
            var states=new StatePoint[100];
            for(int i=0;i<states.Length;i++){
                double p=100+2800*random.NextDouble(),sign=i%2==0?-1:1;
                var sat=RefpropNative.Query(file,"PQ",p,sign<0?0:1,false,true);
                var a=states[i]=RefpropNative.Query(file,"TP",sat.T+sign*(1+40*random.NextDouble()),p,false,true);
                for(int k=0;k<2;k++){
                    var b=(k==0?old:h).EvalPH(p,a.H);
                    double[] e={Math.Abs(b.T-a.T),Math.Abs(b.D-a.D),Math.Abs(b.S-a.S)};
                    for(int m=0;m<3;m++){
                        max[k,m]=Math.Max(max[k,m],e[m]);
                        if(k==1)rms[m]+=e[m]*e[m];
                    }
                }
            }
            for(int i=0;i<3;i++){
                double error=Math.Sqrt(rms[i]/states.Length);
                Log("{0} max B-spline {1:G6}, Hermite {2:G6}, RMS {3:G6}",new[]{"K","kg/m3","kJ/(kg K)"}[i],max[0,i],max[1,i],error);
                Require(error<1e-4&&max[1,i]<.75*max[0,i],"Hermite improvement");
            }
            var results=new double[50000];
            var timer=Stopwatch.StartNew();
            Parallel.For(0,results.Length,delegate(int i){
                var a=states[i%states.Length];results[i]=h.EvalPH(a.P,a.H).D;
            });
            timer.Stop();
            double speed=results.Length/timer.Elapsed.TotalSeconds;
            Log("Hermite Parallel.For 50000: {0:F0}/s, fallback {1}",speed,h.FallbackCount);
            Require(speed>=200000&&h.FallbackCount==0,"throughput");
            for(int i=0;i<results.Length;i++)Require(results[i]>0&&results[i]==results[i%100],"concurrency");
            bool stale=false;
            RefpropNative.ReferenceState="ASH";
            try{h.EvalPH(states[0].P,states[0].H);}
            catch(InvalidOperationException){stale=true;}
            finally{RefpropNative.ReferenceState="DEF";}
            Require(stale,"stale reference");
        }

        static void Stress()
        {
            string id=RefpropNative.Key(new[]{"CO2","PROPANE","R134A"},new[]{.25,.4,.35},false);
            int before=RefpropNative.RobustRecoveryCount;
            for(int phase=0;phase<2;phase++){
                if(phase==1)RefpropNative.Limits(id);
                var samples=new List<StatePoint>();
                int total=0,good=0,wet=0,inverse=0,inverseOk=0;
                double worst=0;
                string example="";
                for(int i=0;i<12;i++){
                    double p=450+175*i;
                    var l=RefpropNative.Query(id,"PQ",p,0,false,true);
                    var v=RefpropNative.Query(id,"PQ",p,1,false,true);
                    foreach(double t in new[]{225,235,245,l.T-1,l.T-.01,l.T+.01,l.T+.2,
                        .75*l.T+.25*v.T,(l.T+v.T)*.5,.25*l.T+.75*v.T,v.T-.2,v.T-.01,v.T+.01,v.T+2}){
                        total++;
                        StatePoint a;
                        try{a=RefpropNative.Query(id,"TP",t,p,true,true);}
                        catch(InvalidOperationException e){example=e.Message;continue;}
                        Near(a.T,t,1e-4,"TP temperature");
                        if(t>l.T+.001&&t<v.T-.001)Require(a.TwoPhase,"missed glide");
                        if(a.TwoPhase){
                            wet++;
                            worst=Math.Max(worst,a.Split.Residual);
                            Require(a.Split.Residual<1e-6,"mole closure");
                        }
                        good++;
                        samples.Add(a);
                    }
                }
                bool spline=RefpropNative.ActiveSpline==id;
                Require(spline==(phase==1),"expected spline state after TP sweep");
                foreach(var a in samples){
                    double t=a.T,p=a.P;
                    foreach(string pair in new[]{"PH","PS"}){
                        inverse++;
                        StatePoint z;
                        try{z=RefpropNative.Query(id,pair,p,pair=="PH"?a.H:a.S,true,true);}
                        catch(InvalidOperationException e){example=e.Message;Log("failed {0} T={1:G10} p={2} Q={3:G8} {4}",pair,t,p,a.Q,e.Message);continue;}
                        if(z.TwoPhase){
                            Require(z.Split.Residual<1e-6,"inverse split");
                            worst=Math.Max(worst,z.Split.Residual);
                        }
                        if(Math.Abs(z.T-a.T)<.002&&Math.Abs(z.D/a.D-1)<.0001)inverseOk++;else Log("wrong {0} T={1:G10} p={2} Q={3:G8} Tnew={4:G10} dD={5:G9} dH={6:G8} dS={7:G8}",pair,t,p,a.Q,z.T,z.D/a.D-1,z.H-a.H,z.S-a.S);
                    }
                }
                Log("Mixture phase {0}, TP {1}/{2}, wet {3}, max mole {4:G4}, spline {5}, sample error {6}",
                    phase,good,total,wet,worst,spline,example);
                Log("PH/PS closure {0}/{1}",inverseOk,inverse);
                Require(good==total&&wet>=72&&inverseOk==inverse,"mixture grid");
            }
            Log("Actual recovery count delta {0}",RefpropNative.RobustRecoveryCount-before);
            // Independently exercise all nine bracket branches even on DLL
            // versions where the first ABFLSH succeeds everywhere.
            const double pressure=1150;
            var bubble=RefpropNative.Query(id,"PQ",pressure,0);
            var dew=RefpropNative.Query(id,"PQ",pressure,1);
            foreach(double t in new[]{bubble.T-6,.4*bubble.T+.6*dew.T,dew.T+6}){
                var a=RefpropNative.Query(id,"TP",t,pressure,true);
                foreach(string pair in new[]{"TP","PH","PS"}){
                    var r=RefpropNative.CheckBracket(id,pair,pair=="TP"?t:pressure,
                        pair=="TP"?pressure:pair=="PH"?a.H:a.S);
                    Near(r.T,t,2e-4,"bracket "+pair);
                    Rel(r.D,a.D,2e-5,"bracket density");
                    Require(r.TwoPhase==a.TwoPhase&&(!a.TwoPhase||r.Split.Residual<1e-6),"bracket phase");
                }
            }
            bool invalid=false;
            try{RefpropNative.CheckBracket(id,"TP",50,pressure);}
            catch(InvalidOperationException e){invalid=e.Message.Contains("REFPROP");}
            Require(invalid,"out of range");
            Log("TP/PH/PS bubble-dew, liquid and vapor recovery paths OK");
        }
    }
}
