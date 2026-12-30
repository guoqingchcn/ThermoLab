using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using System.Xml.Linq;

namespace RefpropQuery
{
    internal static class Stage5Checks
    {
        static readonly CancellationToken token=CancellationToken.None;
        static void Test(bool ok,string name){if(!ok)throw new Exception("Stage5 "+name);}
        static void Charge()
        {
            var c=new CycleSolver("R134A.FLD",token).Run(new CycleSpec{DropC=8,DropE=5},false);
            var opt=new ChargeSpec();
            double liquid=0;
            foreach(VoidModel model in Enum.GetValues(typeof(VoidModel))){
                for(int j=1;j<1000;j++){
                    double x=j*.001;
                    double a=ChargeEstimator.Alpha(model,x,1180,15,.008,220,.009);
                    Test(a>0 && a<1,"void range");
                    if(model==VoidModel.Zivi)Test(a<ChargeEstimator.Alpha(VoidModel.Homogeneous,x,1180,15,.008,220,.009),"Zivi slip");
                }
                opt.Model=model;
                var r=ChargeEstimator.Run("R134A.FLD",c,opt,token);
                if(model==VoidModel.Homogeneous)liquid=r.LiquidKg;
                if(model==VoidModel.Zivi)Test(r.LiquidKg>liquid,"integrated liquid mass");
                Test(r.Kg.Take(7).All(z=>z>0),"charge distribution");
                Console.WriteLine("Stage5 "+model+" kg "+Number.Show(r.Total,8)+" two-phase liquid "+Number.Show(r.LiquidKg,8));
            }
            opt.OilKg=.6;opt.LineDeltaT=new[]{2.0,-3.0,-1.0};
            var lines=ChargeEstimator.Run("R134A.FLD",c,opt,token);
            Test(lines.Kg[2]<.001*c.A.D*opt.Volumes[2] && lines.Kg[3]>.001*c.B.D*opt.Volumes[3] &&
                 lines.Kg[4]>.001*c.C.D*opt.Volumes[4] && Math.Abs(lines.Kg[7]-.048)<1e-10,"line quadrature and oil");
            Test(lines.Liquid.All(z=>z>0) && lines.Liquid[1]>lines.Liquid[0],"model comparison");
            var sample=new ChargeResult();sample.Kg[0]=.16;
            ChargeEstimator.Screen("PROPANE.FLD",opt,sample);
            Test(sample.Notice.Contains("超过 150") && sample.AreaLimit>0,"R290 warning");
            ChargeEstimator.Screen("R32.FLD",opt,sample);
            Test(sample.Notice.Contains("A2L"),"R32 warning");
        }
        static void Stages()
        {
            var solver=new StageSolver(token);
            var s=new StageSpec();
            var best=solver.Run(s);
            Test(Math.Abs(best.Residual)<1e-6 && Math.Abs(best.HXError)<1e-6 && Math.Abs(best.Pinch-s.Gap)<1e-5,"cascade balance");
            s.Auto=false;
            foreach(double shift in new[]{-8.0,8.0}){
                s.Mid=best.Mid+shift;var side=solver.Run(s);
                Console.WriteLine("Stage5 R23/R134A "+Number.Show(s.Mid,7)+" C COP "+Number.Show(side.COP,9));
                Test(best.COP>side.COP,"optimum vs both sides");
            }
            Console.WriteLine("Stage5 optimum "+Number.Show(best.Mid,9)+" C COP "+Number.Show(best.COP,9)+" balance kW "+Number.Show(best.Residual,6)+" HX "+Number.Show(best.HXError,6));
            foreach(var pair in new[]{new[]{"CO2.FLD","PROPANE.FLD"},new[]{"ETHANE.FLD","AMMONIA.FLD"},new[]{"R23.FLD","R404A.MIX"}}){
                var trial=solver.Run(new StageSpec{Auto=false,Mid=-10,Cond=40,LowFile=pair[0],HighFile=pair[1]});
                Test(Math.Abs(trial.Residual)<1e-6 && Math.Abs(trial.Pinch-5)<1e-5,"alternative cascade");
                Console.WriteLine("Stage5 "+pair[0]+" / "+pair[1]+" COP "+Number.Show(trial.COP,6));
            }
            s=new StageSpec{Cascade=false,LowFile="R134A.FLD",Evap=-25};
            foreach(bool full in new[]{true,false}){
                s.Complete=full;s.Auto=true;
                var b=solver.Run(s);
                Test(b.FlowRatio>1 && Math.Abs(b.MassError)<1e-9 && Math.Abs(b.HXError)<1e-6 && Math.Abs(b.Residual)<1e-6,"flash balance");
                Test(full?b.High.Inlet.Q==1:b.High.Inlet.T>b.FlashGas.T,"intercooling mode");
                var charge=ChargeEstimator.Run(s.LowFile,null,new ChargeSpec(),token,b);
                Test(Math.Abs(charge.CondFlux/charge.Flux-b.FlowRatio)<1e-8 && charge.Total>0,"stage-specific mass flux");
                s.Auto=false;s.Mid=b.Geometric;
                Test(b.COP>=solver.Run(s).COP-1e-8,"Brent vs geometric");
                Console.WriteLine("Stage5 flash full="+full+" kPa "+Number.Show(b.Mid,8)+" ratio "+Number.Show(b.FlowRatio,7)+" COP "+Number.Show(b.COP,8)+" vs "+Number.Show(b.GeoCOP,8));
            }
        }
        static void Dynamics()
        {
            var solver=new DynamicsSolver(token);
            var spec=new FrostSpec();
            var frost=solver.Frost(spec);
            var a=frost.Rows.First();var b=frost.Rows.Last();
            Console.WriteLine("Stage5 frost mm "+Number.Show(b.Thickness*1000,6)+" UA "+Number.Show(a.UA,6)+" -> "+Number.Show(b.UA,6)+" Qh "+Number.Show(a.Heat,6)+" -> "+Number.Show(b.Heat,6));
            Test(a.Wall<0 && a.Wall<frost.Air.Dew && b.Mass>0,"wet surface");
            for(int i=1;i<frost.Rows.Count;i++){
                var r=frost.Rows[i];var prev=frost.Rows[i-1];
                Test(r.Thickness>prev.Thickness && r.UA<prev.UA && r.Heat<prev.Heat && r.Evap<prev.Evap && Math.Abs(r.Error)<1e-6,"decay "+Number.Show(i));
            }
            Test(frost.Best!=null && frost.Best.Time>spec.Step && frost.Best.Time<spec.Minutes && frost.Best.Average==frost.Rows.Skip(1).Max(z=>z.Average),"defrost optimum");
            Console.WriteLine("Stage5 defrost min "+Number.Show(frost.Best.Time)+" integrated COP "+Number.Show(frost.Best.Cyclic,7));
            double q=0,p=0;
            for(int i=1;i<frost.Cycle.Count;i++){
                var prev=frost.Cycle[i-1];var cur=frost.Cycle[i];
                q+=(prev.Heat+cur.Heat)*.5*(cur.Time-prev.Time);
                p+=(prev.Power+cur.Power)*.5*(cur.Time-prev.Time);
            }
            Test(frost.Cycle.Last().Mass==0 && frost.Cycle.Last().Defrost &&
                Math.Abs(q/p-frost.Best.Cyclic)<1e-9 && Math.Abs(q/frost.Cycle.Last().Time-frost.Best.Average)<1e-9,"reverse-cycle energy");
            spec.RH=10;
            var dry=solver.Frost(spec);
            Test(dry.Best==null && dry.Rows.All(z=>z.Wall>dry.Air.Dew && z.Mass==0 && z.Rate==0),"dry coil");
            foreach(var s in new[]{new LoadSpec(),new LoadSpec{Heating=true,Ambient=12,Initial=20,Set=48,Capacity=850,Leak=.045}}){
                var load=solver.Load(s);var end=load.Rows.Last();
                double net=3600*(end.Ingress+(s.Heating?1:-1)*end.Delivered);
                double stored=s.Capacity*(end.Temperature-s.Initial);
                Console.WriteLine("Stage5 heating="+s.Heating+" starts "+Number.Show(load.Starts)+" duty "+Number.Show(end.Duty,5)+" kWh "+Number.Show(end.Energy,6)+" residual kJ "+Number.Show(net-stored,6));
                Test(Math.Abs(net-stored)<1e-3*Math.Abs(stored) && Math.Abs(load.Error)<1e-3*Math.Abs(stored),"load energy");
                Test(load.Starts>1 && end.Duty>0 && end.Duty<100 && end.COP>0,"thermostat cycling");
                double last=0,integrated=0,secondsOn=0;
                for(int j=1;j<load.Rows.Count;j++){
                    var r=load.Rows[j];
                    var prior=load.Rows[j-1];double dt=r.Seconds-prior.Seconds;
                    if(prior.On)secondsOn+=dt;
                    integrated+=.5*dt*(prior.Ambient+r.Ambient);
                    if(r.On==prior.On)continue;
                    Test(r.Seconds-last>=s.Interval && (s.Heating?1:-1)*(s.Set-r.Temperature)*(r.On?1:-1)>=s.Band,"deadband and dwell");
                    last=r.Seconds;
                }
                Test(Math.Abs(100*secondsOn/end.Seconds-end.Duty)<1e-9 &&
                    Math.Abs(integrated+3600*(s.Heating?1:-1)*end.Delivered-stored)<.001*Math.Abs(stored),"independent leak and duty integration");
            }
        }
        static void Wait(QueryForm f)
        {
            var sw=Stopwatch.StartNew();
            while(f.busy && sw.Elapsed.TotalSeconds<180){Application.DoEvents();Thread.Sleep(10);}
            Application.DoEvents();
            Test(!f.busy,"UI timeout");
            Console.WriteLine(f.Controls.OfType<Label>().Last().Text);
        }
        static void Forms(string dir)
        {
            Preferences.PathName=Path.Combine(dir,"stage5-"+Guid.NewGuid().ToString("N")+".xml");
            using(var f=new QueryForm{ShowInTaskbar=false,Opacity=0}){
                f.Show();Application.DoEvents();f.Go(9);Wait(f);f.Go(12);
                for(int i=0;i<4;i++){
                    f.SelectDynamics(i);f.RunDynamics();Wait(f);
                    Test(f.dynamicsView.Items.Count>1,"workbench result "+Number.Show(i));
                    var exported=new System.Collections.Generic.HashSet<Sheet>();
                    for(int j=0;j<f.dynamicsView.Items.Count;j++){
                        f.dynamicsView.SelectedIndex=j;Application.DoEvents();
                        string name="stage5-"+i.ToString(Number.Inv)+"-"+j.ToString(Number.Inv);
                        string path=Path.Combine(dir,name);
                        if(j==0 || (i==1 && (j==2 || j==3)))Checks.Snap(f,name);
                        if(f.dynamicsGrid.Visible){
                            var data=f.dynamicsGrid.Data;
                            Test(data.Rows.Count>0 && data.Rows.All(row=>row.Length==data.Header.Length),"grid width");
                            if(exported.Add(data))foreach(string ext in new[]{".csv",".xlsx"}){
                                Files.Export(path+ext,data);Test(new FileInfo(path+ext).Length>50,"sheet export");
                            }
                        }else{
                            var p=f.dynamicsPlot;
                            Test(p.Visible && p.Lines.Count>0 && p.Lines.All(line=>line.Points.Count>0),"series "+name);
                            if(i==1)Test(p.Lines.Count==8 && p.LogY==(j==2),"overlay");
                            foreach(string ext in new[]{".svg",".png",".pdf"}){
                                p.Save(path+"-plot"+ext);
                                Test(new FileInfo(path+"-plot"+ext).Length>500,"plot export");
                            }
                            Test(XDocument.Load(path+"-plot.svg").Descendants().Any(z=>z.Name.LocalName=="line"),"svg lines");
                        }
                    }
                }
                f.SelectDynamics(1);f.DynamicsMode.SelectedIndex=1;f.RunDynamics();Wait(f);
                Test(f.dynamicsGrid.Visible && f.dynamicsGrid.Data.Rows.Count==2,"two-stage page");
                foreach(int source in new[]{1,2,3,4}){
                    f.SelectDynamics(0);f.DynamicsMode.SelectedIndex=source;f.RunDynamics();Wait(f);
                    Test(f.dynamicsView.Items.Count==4,"charge source "+Number.Show(source));
                    f.dynamicsView.SelectedIndex=1;
                    if(source==4)Test((string)f.dynamicsGrid.Data.Rows[6][0]=="闪蒸中冷器","flash vessel");
                    f.dynamicsView.SelectedIndex=2;
                    Test(f.dynamicsGrid.Data.Rows.Count==4 && f.dynamicsGrid.Data.Rows.All(row=>(double)row[1]>0),"charge table");
                }
                f.SelectDynamics(2);f.RunDynamics();f.RunDynamics();Wait(f);
                Test(f.dynamicsView.Items.Count==0,"cancel stale output");
                f.Go(9);Test(f.cycle!=null,"original cycle retained");f.Close();
            }
            Console.WriteLine("Stage5 workbench, tables, plots, cancellation and navigation OK");
        }
        internal static void Run(string dir)
        {
            Charge();
            Stages();
            Dynamics();
            Forms(dir);
        }
    }
}
