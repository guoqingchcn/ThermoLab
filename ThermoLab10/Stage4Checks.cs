using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Diagnostics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Windows.Forms;
using System.Xml.Linq;
using System.Text.RegularExpressions;

namespace RefpropQuery
{
    internal static class Stage4Checks
    {
        static string root;
        static string FileAt(string name){return Path.Combine(root,name);}
        static void Check(bool test,string detail){if(!test)throw new Exception("Stage4 "+detail);}
        static void Log(string text,params object[] values){Console.WriteLine(string.Format(Number.Inv,text,values));}
        static void Compare(StatePoint approx,StatePoint reference,double[] errors,string name){
            double[] e={Math.Abs(approx.T-reference.T),Math.Abs(approx.D/reference.D-1),Math.Abs(approx.S-reference.S)};
            for(int i=0;i<3;i++)errors[i]=Math.Max(errors[i],e[i]);
            Check(e[0]<.03&&e[1]<.001&&e[2]<.0005,name+" "+string.Join(" ",e.Select(x=>Number.Show(x))));
        }
        static void Table(string file){
            var timer=Stopwatch.StartNew();
            var tab=FastFluidTable.Build(file,90,3000);
            double ms=timer.Elapsed.TotalMilliseconds;
            Log("{0} build {1:F1} ms",file,ms);
            Check(ms<400,"table build exceeded 400 ms");
            var errors=new double[3];var rng=new Random(407);
            for(int i=0;i<60;i++){
                double p=100+2800*rng.NextDouble(),q=rng.NextDouble();
                var sat=RefpropNative.Query(file,"PQ",p,q);
                Compare(tab.EvalPQ(p,q),sat,errors,"PQ");
                int side=i%3-1;
                var a=side==0?sat:RefpropNative.Query(file,"TP",RefpropNative.Query(file,"PQ",p,side<0?0:1).T+side*(1+40*q),p);
                var ph=tab.EvalPH(p,a.H);var ps=tab.EvalPS(p,a.S);
                Compare(ph,RefpropNative.Query(file,"PH",p,a.H),errors,"PH");
                Compare(ps,RefpropNative.Query(file,"PS",p,a.S),errors,"PS");
                Check(Math.Abs(tab.EvalPH(p,ps.H).S-a.S)<1e-8,"PS-PH closure");
            }
            const int count=50000;
            var states=new double[count];
            timer.Restart();
            Parallel.For(0,count,i=>states[i]=tab.EvalPH(100+i%2700,300).D);
            double seconds=timer.Elapsed.TotalSeconds;
            Check(states.All(d=>d>0)&&seconds<1&&count/seconds>=200000,"parallel table");
            for(int i=0;i<count;i++)Check(states[i]==tab.EvalPH(100+i%2700,300).D,"deterministic");
            timer.Restart();
            for(int i=0;i<200;i++)RefpropNative.Query(file,"PH",100+(i*137)%2700,300,false,true);
            double ratio=timer.Elapsed.TotalSeconds/200*count/seconds;
            Log("60 x PH/PS/PQ max |dT|={0:G5} relD={1:G5} |dS|={2:G5}; 50k {3:F2} ms, {4:F0}/s, vs native serial PH {5:F1}x",errors[0],errors[1],errors[2],seconds*1000,count/seconds,ratio);
            foreach(double low in new[]{0d,-12d}){
                var s=new CycleSpec{Boundary=2,Low=low,High=low<0?52:40,Code=Path.GetFileNameWithoutExtension(file),Mode=3,Target=100};
                var solver=new CycleSolver(file,CancellationToken.None);
                var fast=new CycleSolver(file,CancellationToken.None,tab);
                int repeats=file.EndsWith(".FLD")?24:1;
                CycleResult normal=null,accelerated=null;
                timer.Restart();for(int i=0;i<repeats;i++)normal=solver.Run(s,false);
                double native=timer.Elapsed.TotalMilliseconds/repeats;
                timer.Restart();for(int i=0;i<repeats;i++)accelerated=fast.Run(s,false);
                double elapsed=timer.Elapsed.TotalMilliseconds/repeats;
                Check(accelerated.MatchError<.0001&&Math.Abs(accelerated.COP-normal.COP)<.001,"UA match");
                Check(Math.Abs(RefpropNative.Query(file,"PH",accelerated.B.P,accelerated.B.H).T-accelerated.B.T)<1e-6,"native discharge");
                Log("UA initial {4}/{5} native {0:F2} ms, warm table + native final {1:F2} ms ({2:F2}x), COP delta {3:G4}",native,elapsed,native/elapsed,accelerated.COP-normal.COP,s.Low,s.High);
            }
        }
        static void CriticalBands(){
            foreach(string f in new[]{"R134A.FLD","R407C.MIX"}){
                var watch=Stopwatch.StartNew();
                var table=FastFluidTable.Build(f,90,6500);
                watch.Stop();
                Log("{0} extended range 90-6500 kPa build {1:F1} ms",f,watch.Elapsed.TotalMilliseconds);
                Check(watch.Elapsed.TotalMilliseconds<400,"extended build time");
                var errors=new double[3];
                foreach(double p in new[]{3500d,5000,6000}){
                    var pt=RefpropNative.Query(f,"TP",410,p);
                    Compare(table.EvalPH(p,pt.H),pt,errors,"cross PH");
                    Compare(table.EvalPS(p,pt.S),pt,errors,"cross PS");
                }
                foreach(double ratio in new[]{.1,.55,.85,.95}){
                    double p=table.CriticalP*ratio;
                    foreach(double q in new[]{.07,.41,.83}){
                        var native=RefpropNative.Query(f,"PQ",p,q);
                        Compare(table.EvalPQ(p,q),native,errors,"extended PQ");
                        Compare(table.EvalPH(p,native.H),native,errors,"extended wet PH");
                        Compare(table.EvalPS(p,native.S),native,errors,"extended wet PS");
                    }
                }
                bool rejected=false;
                try{table.EvalPQ(6000,.5);}catch(ArgumentOutOfRangeException){rejected=true;}
                Check(rejected,"supercritical PQ");
                Log("{0} sub/supercritical PH,PS,PQ max dT {1:G4} K",f,errors[0]);
            }
        }
        static void Reaped(List<int> ids){
            Check(ids.Count>0,"no worker");
            foreach(int id in ids){
                try{using(var p=Process.GetProcessById(id))Check(p.HasExited,"worker survived");}
                catch(ArgumentException){}
            }
        }
        static void Workers(){
            var fluids=new[]{new Fluid{FileName="WATER.FLD"},new Fluid{FileName="R134A.FLD"}};
            var rows=Enumerable.Range(0,1200).Select(i=>new Sample{Fluid=fluids[i/600],A=280+i%60*.31,B=100+i*.45}).ToList();
            var ids=new List<int>();int done=0;
            ParallelWorkerPool.Run(rows,"TP",CancellationToken.None,n=>{Check(n>done,"progress");done=n;},ids.Add);
            Check(done==1200&&ids.Count==ParallelWorkerPool.Degree,"worker count");Reaped(ids);
            var fields=typeof(StatePoint).GetFields().Where(f=>f.FieldType==typeof(double)).ToList();
            foreach(var row in rows){
                var serial=RefpropNative.Query(row.Fluid.FileName,"TP",row.A,row.B);
                Check(row.Error==null&&row.State.Warnings.SequenceEqual(serial.Warnings),"worker status "+row.Error);
                foreach(var f in fields)Check(BitConverter.DoubleToInt64Bits((double)f.GetValue(row.State))==
                    BitConverter.DoubleToInt64Bits((double)f.GetValue(serial)),"worker bits "+f.Name);
            }
            ids.Clear();
            using(var cts=new CancellationTokenSource()){
                bool cancelled=false;
                try{ParallelWorkerPool.Run(rows,"TP",cts.Token,n=>cts.Cancel(),ids.Add);}
                catch(OperationCanceledException){cancelled=true;}
                Check(cancelled,"worker cancellation");Reaped(ids);
            }
            using(var child=Process.Start(new ProcessStartInfo(ParallelWorkerPool.Executable,"/worker"){
                RedirectStandardInput=true,RedirectStandardOutput=true,CreateNoWindow=true,UseShellExecute=false})){
                child.StandardInput.Close();
                if(!child.WaitForExit(4000)){child.Kill();child.WaitForExit();throw new Exception("worker EOF");}
            }
            Log("1200 rows x {0} fields bitwise equal; workers {1}, clean cancellation and EOF",fields.Count,ParallelWorkerPool.Degree);
        }
        static void Wait(QueryForm f){
            var t=Stopwatch.StartNew();
            while(f.busy&&t.Elapsed.TotalSeconds<60){Application.DoEvents();Thread.Sleep(5);}
            Check(!f.busy,"UI timeout");
        }
        static void Plots(){
            var map=OperatingMap.Scan("R134A.FLD",new CycleSpec(),CancellationToken.None,21);
            using(var c=new ContourPlot()){
                c.SetData(map.Values[0],-30,15,25,60,"制冷 COP",map.Ban);
                Check(c.SegmentCount>20&&Math.Abs(c.Interpolate(.5,.5)-map.Values[0][10,10])<1e-9,"Marching Squares");
                foreach(string ext in new[]{"svg","pdf","png"}){
                    var name=FileAt("contour."+ext);c.Save(name);
                    Check(new FileInfo(name).Length>10000,"cloud "+ext);
                    if(ext=="svg")Check(XDocument.Load(name).Descendants().Any(n=>n.Name.LocalName=="linearGradient"),"vector");
                }
                Log("21x21 contours {0}",c.SegmentCount);
            }
            var comp=TernaryProjector.Inverse(TernaryProjector.Project(.2,.35,.45));
            Check(Math.Abs(comp[0]-.2)+Math.Abs(comp[1]-.35)<1e-6,"ternary");
            using(var bmp=new Bitmap(650,590))
            using(var g=Graphics.FromImage(bmp)){
                g.Clear(Color.White);
                TernaryProjector.Draw(g,new RectangleF(40,40,570,500),"R32","R125","R134a");
                bmp.Save(FileAt("ternary.png"),System.Drawing.Imaging.ImageFormat.Png);
            }
            Preferences.PathName=FileAt("stage4-"+Guid.NewGuid().ToString("N")+".xml");
            using(var f=new QueryForm{Opacity=0,ShowInTaskbar=false}){
                f.Show();Application.DoEvents();
                var prefs=new Preferences{Code="R134A",Group="R134A,自定义",Units="T=K;P=MPa",Multi=true,
                    Cycle=new CycleSpec{Low=-5,Fast=true}};
                prefs.Recipes.Add(new Recipe{Name="自定义",Codes=new[]{"R32","R125"},Mole=new[]{.4,.6}});
                prefs.Pins.Add(new Pin{Fluid="R134A",Label="A",Pair="TP",A=310,B=400});
                prefs.Pins.Add(new Pin{Fluid="R134A",Label="B",Pair="PQ",A=800,B=1});
                var p=LabProject.Capture(prefs);p.Save(FileAt("sample.tlab"));
                var restored=LabProject.Open(FileAt("sample.tlab"));
                restored.Save(FileAt("copy.tlab"));
                Check(File.ReadAllBytes(FileAt("sample.tlab")).SequenceEqual(File.ReadAllBytes(FileAt("copy.tlab"))),"project roundtrip");
                f.RestoreProject(restored);
                Check(f.fluid.Code=="R134A"&&f.group.Count==2&&f.group.Last().Custom&&f.CurrentPins().Count==2&&
                    f.props["P"].Unit=="MPa"&&f.cycleInput.Low==-5&&f.batchMulti.Checked,"restore UI");
                f.Go(7);Wait(f);f.view.SelectedIndex=3;f.isoExtra.Checked=true;Wait(f);
                var lines=f.chart.Lines;
                var pin=RefpropNative.Query("R134A.FLD","TP",310,400);
                f.MakePin("h-s","HS",pin.H,pin.S);
                double xs=f.chart.X.Span,ys=f.chart.Y.Span;
                f.chart.ZoomAt(.5,.5,.8,Keys.Shift);
                Check(f.chart.X.Span<xs&&f.chart.Y.Span==ys,"horizontal zoom");
                xs=f.chart.X.Span;f.chart.ZoomAt(.5,.5,.8,Keys.Control);
                Check(f.chart.X.Span==xs&&f.chart.Y.Span<ys,"vertical zoom");
                f.chart.Reset();
                Check(lines.Any(c=>c.Title.Contains("等温"))&&lines.Any(c=>c.Title.Contains("等压"))&&lines.Any(c=>c.Title.Contains("等干度"))&&
                    lines.Last().Points.Count==2&&f.chart.XName.Contains("熵")&&f.chart.YName.Contains("焓"),"Mollier curves");
                foreach(string ext in new[]{"svg","pdf","png"})f.chart.Save(FileAt("mollier."+ext));
                XDocument.Load(FileAt("mollier.svg"));
                Checks.Snap(f,"stage4-hs");
                f.Go(9);Wait(f);var clock=Stopwatch.StartNew();
                f.cycleView.SelectedIndex=10;Wait(f);
                Check(f.operating!=null&&f.operating.Data.Rows.Count==625&&f.cloud.SegmentCount>0,"625 map");
                Check(f.operating.Values.All(grid=>grid.Cast<double>().All(Number.Valid)),"all 4 metrics");
                var center=new CycleSolver("R134A.FLD",CancellationToken.None).Run(new CycleSpec{Low=-7.5,High=42.5},false);
                Check(Math.Abs(center.COP-f.operating.Values[0][12,12])<.001,"map vs native");
                Log("25x25 UI map {0:F2} ms, finite {1}, masked {2}",clock.Elapsed.TotalMilliseconds,
                    f.operating.Values[0].Cast<double>().Count(Number.Valid),f.operating.Ban.Cast<bool>().Count(v=>v));
                Checks.Snap(f,"stage4-map");
                f.Go(2);f.batchMulti.Checked=false;f.fluid=f.FindFluid("R407C");
                f.Use(BatchInput.Scan(f.props,"PH",new[]{.4,1.4,.0005,300.0,300.0,1.0}));
                var children=new List<int>();
                int started=0;
                f.WorkerStarted=id=>{children.Add(id);Interlocked.Increment(ref started);};
                f.StartBatch();
                var deadline=Stopwatch.StartNew();
                while(f.busy&&deadline.ElapsedMilliseconds<5000&&Interlocked.CompareExchange(ref started,0,0)==0){Application.DoEvents();Thread.Sleep(5);}
                f.Close();Wait(f);
                Check(f.IsDisposed,"pending batch close");Reaped(children);
                Log("Batch window close reaped {0} processes",children.Count);
            }
        }
        static void Pdf(string path){
            var text=Encoding.ASCII.GetString(File.ReadAllBytes(path));
            var match=Regex.Match(text,@"/Count (\d+)");
            Check(text.Length>50000&&text.StartsWith("%PDF-1.4")&&match.Success&&int.Parse(match.Groups[1].Value,Number.Inv)>=2&&
                text.Contains("/Kids [")&&text.TrimEnd().EndsWith("%%EOF"),"pdf structure");
            Log("PDF {0} pages {1} bytes",match.Groups[1].Value,text.Length);
        }
        static void Reports(){
            var fluid=Fluid.Read().First(f=>f.Code=="R134A");
            var solver=new CycleSolver(fluid.FileName,CancellationToken.None);
            var s=new CycleSpec();var v=solver.Run(s,true);
            var scan=CycleReport.Sweep(0,solver.Sweep(s,0,-10,2,7,t=>{}));
            var tabs=ReportExporter.CycleSheets(v,fluid,scan);
            string path=FileAt("cycle.xlsx");
            ReportExporter.ExportWorkbook(path,tabs);
            Check(tabs.Count==5&&Files.Sheets(path).SequenceEqual(tabs.Select(t=>t.Key)),"tab names");
            foreach(var tab in tabs){
                var rows=Files.Import(path,tab.Key);
                Check(rows.Count==tab.Value.Rows.Count+1&&rows[0].SequenceEqual(tab.Value.Header),"sheet length");
                int count=0;
                for(int i=1;i<rows.Count;i++){
                    var original=tab.Value.Rows[i-1];
                    for(int k=0;k<original.Length;k++)if(original[k] is double&&Number.Valid((double)original[k])){
                        Check(Number.Parse(rows[i][k],"xlsx")== (double)original[k],"cell");count++;
                    }
                }
                Check(count>0,"numeric");Log("{0} {1} rows {2} numbers",tab.Key,rows.Count-1,count);
            }
            var dirty=tabs.Select(t=>new KeyValuePair<string,Sheet>("a&b'/[]:*?"+new string('x',38),t.Value)).ToList();
            ReportExporter.ExportWorkbook(FileAt("names.xlsx"),dirty);
            var names=Files.Sheets(FileAt("names.xlsx"));
            Check(names.Distinct().Count()==5&&names.All(n=>n.Length<=31&&!n.Contains("/")),"sheet names");
            ReportExporter.CyclePdf(FileAt("cycle.pdf"),v,tabs);Pdf(FileAt("cycle.pdf"));
        }
        static void Cli(string command,bool ok=true){
            var info=new ProcessStartInfo(ParallelWorkerPool.Executable,"/cli "+command){WorkingDirectory=root,
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true};
            using(var p=Process.Start(info)){
                if(!p.WaitForExit(60000)){p.Kill();p.WaitForExit();throw new Exception("CLI timeout");}
                string err=p.StandardError.ReadToEnd();
                Check(ok?p.ExitCode==0:p.ExitCode!=0&&err.Length>0,"CLI "+command+" "+err);
                Log("CLI {0} exit {1}",command.Split(' ')[0],p.ExitCode);
            }
        }
        internal static void Run(string dir){
            root=dir;
            Table("R134A.FLD");Table("R407C.MIX");CriticalBands();Workers();Plots();Reports();
            Cli("point --fluid WATER --pair TP --a 270 --b 101.325 --out ice-rejected.json",false);
            Cli("point --fluid WATER --pair TP --a 270 --b 101.325 --solid research --out ice.json");
            var ice=ProjectCli.Read<Dictionary<string,object>>(FileAt("ice.json"));
            Check((bool)ice["Metastable"]&&Convert.ToDouble(ice["SolidMarginK"])< -3,"ice flag");
            Cli("point --fluid WATER --pair TP --a 300 --b 101.325 --out water.json");
            var liquid=ProjectCli.Read<Dictionary<string,object>>(FileAt("water.json"));
            Check(liquid["Q"]==null&&Convert.ToDouble(liquid["PhaseCode"])<0,"undefined Q");
            Log("Water solid margin {0} K, single-phase Q=null, phase code={1}",ice["SolidMarginK"],liquid["PhaseCode"]);
            Cli("point --fluid R134A --pair TP --a 298.15 --b 500 --out result.json");
            Check(ProjectCli.Read<Dictionary<string,object>>(FileAt("result.json")).ContainsKey("H"),"point JSON");
            Cli("point --fluid R134A --pair TP --a 298.15,305 --b 500 --out list.json");
            Check(ProjectCli.Read<object[]>(FileAt("list.json")).Length==2,"list");
            File.WriteAllLines(FileAt("input.csv"),new[]{"T,P"}.Concat(
                Enumerable.Range(0,1200).Select(i=>Number.Show(300+.01*i)+",101.325")));
            Cli("batch --fluid WATER --pair TP --in input.csv --out output.xlsx");
            var rows=Files.Import(FileAt("output.xlsx"),null);
            Check(rows.Count==1201&&Number.Parse(rows[1200][4],"batch T")==311.99,"CLI batch");
            Cli("cycle --spec sample.tlab --out project.xlsx");
            Check(Files.Sheets(FileAt("project.xlsx")).Length==4,"CLI project");
            ProjectCli.Json(FileAt("cycle_in.json"),new CycleSpec());
            Cli("cycle --spec cycle_in.json --out report.xlsx --pdf report.pdf");
            Check(Files.Sheets(FileAt("report.xlsx")).Length==4,"CLI workbook");Pdf(FileAt("report.pdf"));
            Cli("point --fluid INVALID --pair TP --a 300 --b 500 --out bad.json",false);
        }
    }
}





