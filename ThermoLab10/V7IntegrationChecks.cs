using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Row=System.Collections.Generic.Dictionary<string,object>;

namespace RefpropQuery
{
    internal static class V7IntegrationChecks
    {
        static readonly CancellationToken Token=CancellationToken.None;
        const string FluidId="R134A.FLD";
        static void Check(bool ok,string label){
            if(!ok)throw new InvalidOperationException("V7 "+label);
        }
        static double N(Row row,string name){return Convert.ToDouble(row[name],Number.Inv);}
        static double Compare(double actual,Row row,string key,double tolerance){
            double expected=N(row,key),err=Math.Abs(actual/expected-1);
            Console.WriteLine("  {0} actual={1:G11} reference={2:G11} rel={3:E5}",key,actual,expected,err);
            Check(err<=tolerance,key+" exceeds "+tolerance);
            return err;
        }
        static void Benchmarks(){
            string path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"benchmarks","benchmarks.json");
            var db=(Row)new JavaScriptSerializer().DeserializeObject(File.ReadAllText(path));
            var plates=((object[])db["plates"]).Cast<Row>().ToArray();
            var coils=((object[])db["wetCoils"]).Cast<Row>().ToArray();
            var networks=((object[])db["networks"]).Cast<Row>().ToArray();
            Check(plates.Select(r=>N(r,"P")).Distinct().Count()>=3&&coils.Select(r=>N(r,"RH")).Distinct().Count()>=3&&
                networks.Select(r=>N(r,"template")).OrderBy(x=>x).SequenceEqual(new[]{1.0,2}),"incomplete benchmark set");
            foreach(var row in plates){
                Console.WriteLine("HEOS / SciPy plate {0} kPa",row["P"]);
                Compare(PlateExchangerSolver.Cooper(N(row,"reduced"),N(row,"M"),N(row,"flux")),row,"cooper",1e-10);
                var s=new PlateSpec{Pressure=N(row,"P"),ExternalT=N(row,"external"),Counter=false};
                s.Enthalpy=RefpropNative.Query(s.File,"PQ",s.Pressure,N(row,"x")).H;
                var cell=PlateExchangerSolver.Run(s,Token).Cells.First();
                Compare(cell.Flux,row,"flux",.0001);
                Compare(cell.Htc,row,"film",.0001);
            }
            foreach(var row in coils){
                Console.WriteLine("HAPropsSI wet coil RH={0}",row["RH"]);
                var b=WetCoilSolver.Run(new WetCoilSpec{Pressure=N(row,"P"),RH=N(row,"RH")},Token);
                Compare(b.AirMass,row,"airMass",.003);
                Compare(b.AirIn.Omega,row,"omegaIn",.015);
                Compare(b.AirOut.Omega,row,"omegaOut",.015);
                Compare(b.Condensate,row,"condensate",.015);
                Compare(b.Duty,row,"duty",.005);
                Compare(b.DrainH*b.Condensate/3600,row,"drainKW",.015);
                Check(Math.Abs(b.AirOut.Dry-N(row,"dryOut"))<.25,"outlet dry bulb");
                double water=b.AirMass*(b.AirIn.Omega-b.AirOut.Omega);
                Check(Math.Abs(3600*water-b.Condensate)<1e-8&&
                    Math.Abs(b.AirMass*(b.AirIn.Enthalpy-b.AirOut.Enthalpy)-water*b.DrainH-b.Duty)<1e-8,"wet balances");
            }
            foreach(var row in networks){
                int kind=(int)N(row,"template");
                Console.WriteLine("TESPy network {0}",kind);
                var model=FlowsheetNetwork.Create(kind,(string)row["file"]);
                model.Fast=true;
                var g=new NetworkSolver(model,Token).Solve();
                Check(g.Seeded&&g.Norm<1e-10&&Math.Abs(g.EnergyResidual)<1e-6,"network EOS refinement "+kind);
                var branch=g.Streams[kind==1?6:3];
                Compare(g.Streams[0].Flow,row,"flow",.001);
                Compare(g.Streams[0].Flow,row,"scipyFlow",.001);
                Compare(branch.Flow,row,"branchFlow",.001);
                Compare(branch.H,row,"branchH",.001);
                Compare(g.Work,row,"work",.001);Compare(g.Work,row,"scipyWork",.001);
                Compare(g.COP,row,"COP",.00001);
                Compare(g.Streams[1].State.T,row,"discharge",.001);
                Compare(-g.Components[kind==1?1:2].HeatKW,row,"mainHeat",.001);
            }
        }
        static void Drift(){
            var geometry=new ChargeSpec{Volumes=new[]{3.5,1.8,.4,.25,.12,.2,.25}};
            var solver=new ChargeDrivenSolver(FluidId,geometry,Token);
            var s=new CycleSpec{Mode=3,Target=80};
            double mass=solver.Calibrate(s).Inventory.Total;
            foreach(bool speed in new[]{false,true}){
                double a=speed?2450:21,b=speed?3350:29;
                var watch=Stopwatch.StartNew();
                var native=solver.Scan(s,mass,speed,a,b,5,null);
                int calls=solver.NativeEvaluations;
                long before=watch.ElapsedMilliseconds;watch.Restart();
                var fast=solver.Scan(s,mass,speed,a,b,5,null,true);
                Console.WriteLine("Drift {0} seeded={1}/5 native evaluations {2} -> {3}, ms {4} -> {5}",
                    speed?"rpm":"ambient",solver.SeededPoints,calls,solver.NativeEvaluations,before,watch.ElapsedMilliseconds);
                Check(solver.SeededPoints>=4&&solver.NativeEvaluations<calls,"Hermite acceleration");
                for(int i=0;i<5;i++){
                    var p=fast[i].Actual;var q=native[i].Actual;
                    Check(p.Error<2e-5&&Math.Abs(p.Te-q.Te)<.002&&Math.Abs(p.Tc-q.Tc)<.002&&
                        Math.Abs(p.SC-q.SC)<.003&&Math.Abs(p.Cycle.COP/q.Cycle.COP-1)<.0002,"EOS drift "+i);
                }
            }
        }
        static void Wait(QueryForm f){
            var time=Stopwatch.StartNew();
            do{Application.DoEvents();Thread.Sleep(10);}while(f.busy&&time.Elapsed.TotalSeconds<120);
            Check(!f.busy,"UI timed out");f.Refresh();Application.DoEvents();
        }
        static void Disjoint(IEnumerable<Control> controls){
            var group=controls.Where(x=>x.Visible).ToArray();
            for(int i=0;i<group.Length;i++){
                var a=group[i];
                Check(a.Parent.ClientRectangle.Contains(a.Bounds),"out of bounds "+a.Text+" "+a.Bounds);
                for(int j=0;j<i;j++){
                    var b=group[j];
                    Check(!a.Bounds.IntersectsWith(b.Bounds),"collision "+a.Text+" "+a.Bounds+" / "+b.Text+" "+b.Bounds);
                }
            }
        }
        static void Hover(InteractivePfd p){
            foreach(var kind in new[]{PfdKind.Node,PfdKind.Device,PfdKind.Pipe}){
                var h=p.Hits.First(x=>x.Kind==kind&&p.Hit(x.Center)==x);
                p.Simulate(h.Center,0);p.Refresh();
                using(var image=new Bitmap(p.Width,p.Height)){
                    p.DrawToBitmap(image,p.ClientRectangle);
                    var r=p.CardBounds;
                    Check(p.Hover!=null&&p.Hover.Kind==kind&&r.Width>300&&r.Height>40&&p.ClientRectangle.Contains(r),"PFD card "+kind+" "+r);
                    var colors=new HashSet<int>();
                    for(int y=r.Top+3;y<r.Bottom-3;y+=3)for(int x=r.Left+3;x<r.Right-3;x+=3)
                        colors.Add(image.GetPixel(x,y).ToArgb());
                    Check(colors.Count>6,"empty card "+kind);
                }
            }
        }
        static void Forms(string dir){
            Preferences.PathName=Path.Combine(dir,"v7-"+Guid.NewGuid().ToString("N")+".xml");
            using(var f=new QueryForm{ShowInTaskbar=false,Opacity=0}){
                f.Show();Wait(f);
                Check(f.nav.Length==14&&f.nav[13].Text=="自由拓扑","navigation");
                foreach(var size in new[]{new Size(1160,738),new Size(1040,618)}){
                    f.ClientSize=size;Wait(f);
                    Check(f.ClientSize==size,"client size");
                    for(int i=0;i<14;i++){
                        f.Go(i);Wait(f);
                        Check(f.page==i&&f.navigation.NavCount==10&&f.networkPanel.Visible==(i==13),"page "+i);
                        Disjoint(f.header.Controls.Cast<Control>());
                        Disjoint(f.pills.Controls.Cast<Control>());
                        V10ModernUiChecks.Geometry(f);
                        if(i==9)Hover(f.circuit);
                        if(i==11){
                            f.SelectDesign(3);
                            for(int k=0;k<2;k++){
                                f.achpKind.SelectedIndex=k;f.RunDesign();Wait(f);
                                Disjoint(f.designPanel.Controls.Cast<Control>());
                                Check(f.designGrid.Data!=null&&f.designPlot.Lines.Count>0,"plate / coil "+k);
                            }
                        }
                        if(i==12){
                            f.SelectDynamics(4);
                            for(int k=0;k<3;k++){
                                f.DynamicsMode.SelectedIndex=k;f.driftFast.Checked=k>0;
                                f.RunDynamics();Wait(f);
                                Disjoint(f.dynamicsPanel.Controls.Cast<Control>());
                                Check(f.dynamicsGrid.Data!=null&&f.dynamicsGrid.Data.Rows.Count==(k==0?1:7),"drift mode "+k);
                            }
                        }
                        if(i==13){
                            Check(f.network!=null,"network UI");
                            for(int k=0;k<5;k++){
                                f.networkView.SelectedIndex=k;Wait(f);
                                Disjoint(f.networkPanel.Controls.Cast<Control>());
                                if(k==0)Hover(f.networkCanvas);
                                else Check(k<3?f.networkGrid.RowCount>0:f.networkPlot.Lines.Count>0,"network mode "+k);
                            }
                            f.networkView.SelectedIndex=0;
                        }
                    }
                    Console.WriteLine("V7 {0}x{1} 14/14 disjoint, modes and PFD cards OK",size.Width,size.Height);
                }
                string path=Path.Combine(dir,"network.tlab");
                f.saveNetwork.Checked=false;
                Check(f.CaptureProject().Network==null,"optional network exclusion");
                f.saveNetwork.Checked=true;
                f.CaptureProject().Save(path);
                var project=LabProject.Open(path);
                Check(project.NetworkKind==1&&project.Network.Streams.Length==10,"template capture");
                f.networkKind.SelectedIndex=2;Wait(f);
                f.RestoreProject(project);Wait(f);
                Check(f.networkKind.SelectedIndex==1&&f.network!=null&&f.network.Streams.Length==10,"template restore");
                string custom=Path.Combine(dir,"edited.json");
                project.Network.Name="自定义测试";project.Network.Units[0].Efficiency=.78;
                ProjectCli.Json(custom,project.Network);f.ImportNetwork(custom);Wait(f);
                f.CaptureProject().Save(path);f.RestoreProject(LabProject.Open(path));Wait(f);
                Check(f.networkKind.SelectedIndex==4&&f.network.Name=="自定义测试"&&f.network.Units[0].Efficiency==.78,"custom restore");
                f.Close();
            }
        }
        static int[] Running(){
            var ids=new List<int>();
            foreach(var p in Process.GetProcessesByName("ThermoLab10"))using(p){if(!p.HasExited)ids.Add(p.Id);}
            return ids.ToArray();
        }
        static void Cli(string dir){
            ProjectCli.Json(Path.Combine(dir,"net.json"),FlowsheetNetwork.Create(1,FluidId));
            foreach(var spec in new[]{"net.json","network.tlab"}){
                var existing=Running();
                string dest=spec=="net.json"?"net_report.xlsx":"tlab_report.xlsx";
                string path=Path.Combine(dir,dest);
                if(File.Exists(path))File.Delete(path);
                var info=new ProcessStartInfo(ParallelWorkerPool.Executable,"/cli network --spec "+spec+" --out "+dest){
                    WorkingDirectory=dir,UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true};
                using(var child=Process.Start(info)){
                    if(!child.WaitForExit(60000)){child.Kill();child.WaitForExit();throw new Exception("network CLI timeout");}
                    Check(child.ExitCode==0,"network CLI "+child.StandardError.ReadToEnd());
                }
                Check(!Running().Except(existing).Any(),"worker survived CLI");
                var sheets=Files.Sheets(path);
                var summary=Files.Import(path,sheets[0]);
                double cop=Number.Parse(summary.Single(r=>r[0]=="制冷 COP")[1],"network COP");
                Check(spec=="net.json"?Math.Abs(cop-2.4570942459)<1e-5:cop>2.5,"wrong network result");
                Check(sheets.SequenceEqual(new[]{"工况与概览","流股物性与比㶲","设备衡算","图表"})&&
                    Files.Import(path,sheets[1]).Count==11&&Files.Import(path,sheets[2]).Count==10,"network workbook");
                using(var zip=ZipFile.OpenRead(path))Check(zip.Entries.Count(e=>e.FullName.EndsWith(".png"))==3,"CLI charts");
                Console.WriteLine("/cli network {0} exit 0, 4 sheets, 3 charts, no residual processes",spec);
            }
        }
        internal static void Run(string dir){
            string reference=RefpropNative.ReferenceState,previous=Preferences.PathName;
            try{
                RefpropNative.ReferenceState="DEF";
                Benchmarks();Drift();Forms(dir);Cli(dir);
            }finally{Preferences.PathName=previous;RefpropNative.ReferenceState=reference;}
        }
    }
}
