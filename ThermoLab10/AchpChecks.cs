using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using System.Xml.Linq;

namespace RefpropQuery
{
    internal static class AchpChecks
    {
        static readonly CancellationToken Token=CancellationToken.None;
        static void Check(bool ok,string test)
        {
            if(!ok)throw new InvalidOperationException("ACHP: "+test);
        }
        static void Plates()
        {
            foreach(bool counter in new[]{true,false})foreach(bool cond in new[]{false,true}){
                var s=new PlateSpec{Counter=counter,Beta=30};
                if(cond){s.Pressure=1000;s.Enthalpy=400;s.ExternalT=25;}
                var inlet=RefpropNative.Query(s.File,"PH",s.Pressure,s.Enthalpy);
                var shallow=PlateExchangerSolver.Run(s,Token);
                s.Beta=60;
                var b=PlateExchangerSolver.Run(s,Token);
                Check(b.MeanU>shallow.MeanU && b.Drop>shallow.Drop && b.ExternalDrop>shallow.ExternalDrop,"angle U and pressure");
                if(!cond)Check(b.MeanH>shallow.MeanH,"boiling film");
                Check(b.Cells.Count==s.Cells && b.Cells.All(v=>v.State.TwoPhase && v.Friction>0 && v.U>0),"plate two-phase cells");
                double heat=b.Cells.Sum(v=>v.Flux)*b.Area/s.Cells*.001;
                double ext=s.ExternalFlow*s.ExternalCp*(s.ExternalT-b.ExternalOut)*.001;
                double error=Math.Max(Math.Abs(heat-ext),Math.Abs(heat-s.Flow*(b.Outlet.H-s.Enthalpy)));
                Check(error<1e-5 && Math.Abs(heat-b.Duty)<1e-8 && (cond?heat<0:heat>0),"plate energy");
                double g=s.Flow/((s.Plates/2)*s.Gap*s.Width);
                double accel=.001*g*g*(1/b.Outlet.D-1/inlet.D);
                Check(Math.Abs(accel-b.Cells.Sum(v=>v.Accel))<1e-8 && (cond?accel<0:accel>0) &&
                    Math.Abs(b.Drop-b.Cells.Sum(v=>v.Friction)-accel)<1e-6,"momentum closure");
                Console.WriteLine("BPHE counter={0} cond={1} U={2:F4} drop={3:F6} kPa energy={4:E3} kW",counter,cond,b.MeanU,b.Drop,error);
            }
            var mix=new PlateSpec{File="R407C.MIX",Pressure=600,Cells=12,Length=.07};
            var glide=PlateExchangerSolver.Run(mix,Token);
            Check(glide.Outlet.T>glide.Cells[0].State.T+1 && glide.Outlet.TwoPhase &&
                Math.Abs(glide.Duty-mix.Flow*(glide.Outlet.H-mix.Enthalpy))<1e-5,"R407C boiling and glide");
            var single=new PlateSpec{Pressure=1000,Enthalpy=230,ExternalT=15,Beta=30};
            var low=PlateExchangerSolver.Run(single,Token);
            single.Beta=60;
            var high=PlateExchangerSolver.Run(single,Token);
            Check(high.MeanH>low.MeanH && high.Drop>low.Drop && !high.Outlet.TwoPhase,"Martin liquid");
        }
        static void Coils()
        {
            foreach(double rh in new[]{10.0,40,60,80}){
                var s=new WetCoilSpec{RH=rh,Pressure=rh==80?97:101.325};
                var w=WetCoilSolver.Run(s,Token);
                double m=s.Volume*w.AirIn.Density/3600;
                double balance=m*(w.AirIn.Omega-w.AirOut.Omega);
                double air=m*(w.AirIn.Enthalpy-w.AirOut.Enthalpy)-balance*w.DrainH;
                double fluid=s.Flow*(w.Outlet.H-w.Inlet.H);
                Check(Math.Abs(m-w.AirMass)<1e-12 && Math.Abs(w.OutletVolume*w.AirOut.Density/3600-m)<1e-12 && Math.Abs(m*(w.AirIn.Omega-w.AirOut.Omega)*3600-w.Condensate)<1e-8,"dry air and water");
                Check(Math.Abs(air/fluid-1)<1e-4 && Math.Abs(w.Duty/fluid-1)<1e-4 &&
                    Math.Abs(w.Sensible+w.Latent-air)<1e-8,"wet energy balance with condensate");
                Check(w.AirOut.Dew<=w.WetBulb && w.WetBulb<=w.AirOut.Dry && w.AirOut.Dry<s.Air,"psychrometric bounds");
                if(rh==10)Check(w.WetPercent==0 && w.SHR==1 && w.Condensate==0 && w.Latent==0,"dry limit");
                if(rh==40)Check(w.WetPercent>0 && w.WetPercent<100,"partial wet");
                if(rh==60)Check(w.SHR>.55 && w.SHR<.88 && w.Condensate>0,"summer");
                Console.WriteLine("Wet RH={0} SHR={1:F7} wet={2:F3}% drain={3:F6} kg/h energy={4:E3}",rh,w.SHR,w.WetPercent,w.Condensate,air/fluid-1);
            }
        }
        static void Charge()
        {
            const string id="R134A.FLD";
            var g=new ChargeSpec{Volumes=new[]{3.5,1.8,.4,.25,.12,.2,.25}};
            var solver=new ChargeDrivenSolver(id,g,Token);
            var s=new CycleSpec{Mode=3,Target=80};
            var reference=new CycleSolver(id,Token).Run(s,false);
            s.UE=reference.Evap.UA;s.UC=reference.Cond.UA;
            var rated=solver.Calibrate(s);
            double m=rated.Inventory.Total;
            var seed=s.Copy();seed.Low+=3;seed.High-=4;seed.SC+=4;
            var inv=solver.Solve(seed,m);
            Check(inv.Error<1e-4 && Math.Abs(inv.Te-s.Low)<.001 && Math.Abs(inv.Tc-s.High)<.001 &&
                Math.Abs(inv.SC-s.SC)<.001 && inv.Iterations>0,"3x3 inverse");
            var full=solver.Solve(s,m*1.15);
            Check(full.Error<1e-4 && full.SC>rated.SC && full.Cycle.C.P>rated.Cycle.C.P,"increasing charge");
            var empty=solver.Solve(s,m*.60);
            Check(empty.Diagnostic.Contains("充注不足·阀前带气") && empty.Error<1e-4 && empty.Fill==0 && empty.SC==0 &&
                empty.Cycle.C.Q>0 && empty.Cycle.C.Q<.25 && Math.Abs(empty.Cycle.C.H-empty.Cycle.D.H)<1e-5 &&
                Math.Abs(empty.Cycle.Residual)<1e-6 && empty.Cycle.Feasible && g.Receiver==.5,"undercharge flash");
            var edge=s.Copy();edge.SC=0;
            var sat=solver.Calibrate(edge);
            var mid=solver.Solve(s,sat.Inventory.Total-.03);
            Check(mid.Fill>0 && mid.Fill<g.Receiver && mid.Error<1e-4 && mid.Quality==0,"partial receiver");
            g.Receiver=0;
            double dryMass=solver.Calibrate(edge).Inventory.Total;
            g.Receiver=.5;
            var drained=solver.Solve(s,dryMass);
            Check(drained.Error<1e-4 && drained.Fill<.02 && drained.Quality<.001,"nearly empty receiver");
            Console.WriteLine("Charge rated={0:F7} kg inverse={1:E3} SC+15%={2:F5} x-40%={3:F6}",m,inv.Error,full.SC,empty.Quality);
            g.Model=VoidModel.RouhaniAxelsson;
            var other=solver.Calibrate(s);
            Check(other.Inventory.Total!=m && solver.Solve(seed,other.Inventory.Total).Error<1e-4,"drift flux model");
        }
        static void Wait(QueryForm f)
        {
            var timer=Stopwatch.StartNew();
            while(f.busy && timer.Elapsed.TotalSeconds<180){Application.DoEvents();Thread.Sleep(10);}
            Application.DoEvents();Check(!f.busy,"UI timeout");
        }
        static void Chart(Plot p,string name)
        {
            Check(p.Visible && p.Lines.Count>0 && p.Lines.All(c=>c.Points.Count>1),"plot "+name);
            p.Save(name+".svg");p.Save(name+".pdf");
            Check(XDocument.Load(name+".svg").Descendants().Any(z=>z.Name.LocalName=="line") &&
                new FileInfo(name+".pdf").Length>500,"SVG and PDF");
        }
        static void Report(QueryForm f,string root)
        {
            f.ExportReport(root+".xlsx");f.ExportReport(root+".pdf");
            var names=Files.Sheets(root+".xlsx");
            Check(names.Length>=3 && names.Last()=="图表" && new FileInfo(root+".pdf").Length>5000,"report "+root);
            foreach(string name in names)Check(Files.Import(root+".xlsx",name).Count>1,"read back "+name);
        }
        static void Forms(string dir)
        {
            Preferences.PathName=Path.Combine(dir,"achp-"+Guid.NewGuid().ToString("N")+".xml");
            using(var f=new QueryForm{ShowInTaskbar=false,Opacity=0}){
                f.Show();f.Size=f.MinimumSize;Application.DoEvents();f.Go(11);f.SelectDesign(3);
                for(int k=0;k<3;k++){
                    f.achpKind.SelectedIndex=k==2?1:0;
                    if(k<2)f.PlateExample(k==1);
                    f.RunDesign();Wait(f);
                    string path=Path.Combine(dir,"achp-design-"+k);
                    Check(f.designGrid.Data!=null && f.designGrid.Data.Rows.Count>=48,"component grid "+k);
                    for(int j=0;j<f.designView.Items.Count;j++){
                        f.designView.SelectedIndex=j;
                        Chart(f.designPlot,path+"-"+j);
                        if(j==0 && k==2)Check(f.designPlot.Lines.Count==4,"four coil traces");
                    }
                    f.designView.SelectedIndex=0;Report(f,path);Checks.Snap(f,"achp-design-"+k);
                }
                f.Go(12);f.SelectDynamics(4);f.DriftMass.Text="";
                f.driftCalibrate.PerformClick();Wait(f);
                Check(Number.Parse(f.DriftMass.Text,"mass")>0 && f.dynamicsView.Items.Count>1,"calibration");
                for(int k=0;k<=2;k++){
                    f.DynamicsMode.SelectedIndex=k;f.RunDynamics();Wait(f);
                    string path=Path.Combine(dir,"achp-drift-"+k);
                    Check(f.dynamicsView.Items.Count==4 && f.dynamicsGrid.Data!=null,"drift output "+k);
                    var sheet=f.dynamicsGrid.Data;
                    Check(sheet.Rows.Count==(k==0?1:7) && sheet.Rows.All(row=>row.Length==sheet.Header.Length &&
                        Math.Abs((double)row[19])<1e-4 && (double)row[15]>0 && (double)row[16]>0),"drift grid");
                    if(k>0)Check(sheet.Rows.Select(row=>(double)row[1]).Distinct().Count()>1 &&
                        sheet.Rows.All(row=>(double)row[2]==5),"adaptive vs fixed SC");
                    for(int j=1;j<f.dynamicsView.Items.Count;j++){
                        f.dynamicsView.SelectedIndex=j;
                        if(f.dynamicsPlot.Visible)Chart(f.dynamicsPlot,path+"-"+j);
                    }
                    Report(f,path);Checks.Snap(f,"achp-drift-"+k);
                }
                f.Close();
            }
            Console.WriteLine("ACHP UI, scans, SVG, XLSX and PDF OK");
        }
        internal static void Run(string dir)
        {
            Plates();Coils();Charge();Forms(dir);
        }
    }
}