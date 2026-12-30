using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using System.Xml.Linq;

namespace RefpropQuery
{
    internal static class Checks
    {
        internal static bool LegacyView=true;
        static string dir;
        static void Assert(bool condition,string msg){ if(!condition)throw new Exception(msg); }
        static void Near(double a,double b,double tol=1e-6){Assert(Math.Abs(a-b)<=tol,"Expected "+b+" got "+a);}
        internal static void Snap(Form f,string name)
        {
            Application.DoEvents();
            using(var img=new Bitmap(f.Width,f.Height)){
                f.DrawToBitmap(img,new Rectangle(Point.Empty,img.Size));
                img.Save(Path.Combine(dir,name+".png"));
            }
        }
        internal static Action<Form> Modal;
        internal static Action<string> CopySink;
        static void Batch(QueryForm f)
        {
            f.StartBatch();
            var sw=Stopwatch.StartNew();
            while(f.busy && sw.Elapsed.TotalSeconds<60){ Application.DoEvents();Thread.Sleep(10); }
            Assert(!f.busy,"Batch timed out");
            Console.WriteLine(f.Controls.OfType<Label>().Last().Text);
        }
        static void Validate()
        {
            var f=new QueryForm{ShowInTaskbar=false,Opacity=0};
            {
                f.Show();Application.DoEvents();
                Assert(f.all.Count==267,"catalog");
                foreach(var item in f.all)Assert(item.Chinese!=item.Code,"Translation "+item.Code);
                foreach(var name in new[]{"水","H₂O","WATER","R-718"})Assert(Fluid.Search(f.all,name).First().Code=="WATER",name);
                Assert(Fluid.Search(f.all,"R744").First().Code=="CO2","R744");
                var w=f.points.Single().State;
                Near(w.D,997.0476368,1e-4);Near(w.Cp,4.181315,1e-4);
                Near(RefpropNative.Query("WATER.FLD","TD",w.T,w.D).P,w.P,.0001);
                Near(RefpropNative.Query("WATER.FLD","PH",w.P,w.H).T,w.T,.0001);
                Near(RefpropNative.Query("WATER.FLD","PS",w.P,w.S).T,w.T,.0001);
                Snap(f,"01-point");
                Console.WriteLine("Catalog and single point OK");
                f.Calculate(true);
                f.ChangeUnits(delegate{
                    f.props.Set("T=°F;P=MPa(g);Cp=J/(kg·K);Mu=Pa·s;Q=%",101.325);});
                Near(double.Parse(f.values[0].Text,Number.Inv),77);Near(double.Parse(f.values[1].Text,Number.Inv),0);
                Near(f.props["Mu"].Value(w),.00089002249,1e-9);
                f.Calculate(false);Near(f.points[0].State.D,w.D);
                foreach(var prop in f.props)
                {
                    int init=prop.Index;
                    for(int i=0;i<prop.Options.Length;i++){prop.Index=i;Near(prop.ToBase(prop.ToDisplay(321.123)),321.123);}
                    prop.Index=init;
                }
                f.ChangeUnits(delegate{f.props.Set("",101.325);});
                f.Go(1);f.CalculateSat(true);
                Near(f.sats[0].State.T,373.1243,.001);Near(f.sats[1].State.H-f.sats[0].State.H,2256.5,.2);
                Near(f.sats[0].State.Surface,.0589,.002);
                Snap(f,"02-saturation");
                f.fluid=f.FindFluid("R407C");f.values[2].Text="1000";f.CalculateSat(true);
                Assert(f.sats[1].State.T>f.sats[0].State.T,"glide");
                var blend=RefpropNative.Query("R407C.MIX","PQ",1000,.4);
                Near(RefpropNative.Query("R407C.MIX","PH",1000,blend.H).Q,.4,1e-5);
                Assert(double.IsNaN(blend.Cp)&&double.IsNaN(blend.Viscosity),"two phase");
                f.satPair.SelectedIndex=1;f.fluid=f.FindFluid("WATER");f.values[2].Text="100";f.CalculateSat(true);
                Near(f.sats[1].State.P,101.418,.001);
                f.Go(4);f.Calculate(true);
                Assert(f.points.All(r=>r.State!=null),"Compare failed");
                Snap(f,"05-compare");f.relative=true;f.RenderPoints();Near((double)f.pointGrid.Data.Rows[3][2],0);
                Console.WriteLine("Units, saturation and comparisons OK");
                Modal=d=>{
                    d.Controls.OfType<TextBox>().First().Text="H₂O";
                    Snap(d,"search");((Button)d.AcceptButton).PerformClick();
                };
                Assert(f.Pick(new[]{f.fluid},false)[0].Code=="WATER","pick dialog");
                Modal=d=>{Snap(d,"units");d.Close();};
                f.UnitDialog();
                f.Go(2);
                Modal=d=>{Snap(d,"range");((Button)d.AcceptButton).PerformClick();};
                f.batchPanel.Controls.OfType<Panel>().SelectMany(p=>p.Controls.OfType<Button>()).First(b=>b.Text=="范围生成").PerformClick();
                Batch(f);
                Assert(f.prefs.History.First().Kind=="范围","Range history");
                f.Go(5);f.historyGrid.CurrentCell=f.historyGrid[0,0];f.RestoreRecord();
                Assert(f.page==2 && f.batch.Input.Rows.Count==15,"Range restoration");
                string saved=Path.Combine(dir,"excel-roundtrip.xlsx");
                if(File.Exists(saved))
                {
                    Assert(Files.Sheets(saved).Length==2,"Excel sheets");
                    Modal=d=>{
                        var boxes=d.Controls.OfType<ComboBox>().ToArray();
                        boxes[0].SelectedItem="Excel导入测试";
                        boxes[1].SelectedIndex=0;
                        boxes[2].SelectedIndex=1;boxes[4].SelectedIndex=2;
                        Snap(d,"import");
                        d.Controls.OfType<Button>().First(b=>b.Text=="确认导入").PerformClick();
                    };
                    f.MapDialog(saved,null);Batch(f);
                    Assert(f.samples.Count==1,"Excel sample");
                    Near(f.samples[0].State.D,w.D);
                    Console.WriteLine("Excel multi-sheet and formula cache OK");
                }
                f.Use(BatchInput.Scan(f.props,"TP",new double[]{20,150,5,500,500,0}));
                Batch(f);Console.WriteLine("n="+f.samples.Count+" errors="+string.Join(" | ",f.samples.Where(t=>t.Error!=null).Select(t=>t.Error).Take(4)));
                Assert(f.samples.Count==27 && f.samples.All(s=>s.State!=null),"27 points");
                Snap(f,"03-batch");
                var excel=Path.Combine(dir,"table.xlsx");
                Files.Export(excel,f.BatchTable());
                Assert(Files.Sheets(excel)[0]=="物性数据","Sheet");
                var data=Files.Import(excel,null);
                Assert(data.Count==28&&data[0][0]=="工质"&&data[1][0]=="WATER","xlsx read");
                Near(double.Parse(data[1][7],Number.Inv),f.samples[0].State.D);
                var input=Files.Delimited("ID,压力,温度\r\n\"A,1\",101.325,25\r\nB,xyz,50\r\nC,120,75");
                f.Use(QueryForm.Map(f.props,input,true,2,1,"TP","测试数据"));Batch(f);
                Assert(f.samples.Count==3&&f.samples[1].Error!=null&&f.samples[2].State!=null,"bad row recovery");
                Near(f.samples[0].State.D,w.D);
                var csv=Path.Combine(dir,"table.csv");
                Files.Export(csv,f.BatchTable());Assert(Files.Import(csv,null)[1][3]=="A,1","CSV quoting");
                var roundTrip=QueryForm.Map(f.props,data,true,3,4,"TP","导入验证");
                f.Use(roundTrip);Batch(f);Near(f.samples[26].State.T,423.15);
                f.ChangeUnits(delegate{f.props.Set("T=K;P=MPa",101.325);});
                Batch(f);Near(f.samples[0].State.P,500);Near(f.samples[0].State.T,293.15);
                f.ChangeUnits(delegate{f.props.Set("",101.325);});
                f.Use(BatchInput.Scan(f.props,"TP",new double[]{0,20,5,100,300,100}));Batch(f);
                foreach(var row in f.samples.Where(r=>r.Error!=null))Console.WriteLine(row.A+" "+row.B+" "+row.Error);
                f.Go(3);Assert(f.samples.Count==15&&f.plot.Lines.Count==3,"matrix");
                Assert(f.samples[0].Error!=null&&f.samples.Skip(1).All(r=>r.State!=null),"solid boundary");f.Go(2);
                Console.WriteLine("Batch, XLSX and CSV round trips OK");
                f.Use(BatchInput.Scan(f.props,"TP",new double[]{20,90,2,101.325,101.325,0}));
                f.group=new List<Fluid>{f.FindFluid("AIR"),f.FindFluid("CO2")};
                f.batchMulti.Checked=true;Batch(f);
                f.Go(3);f.axisR.SelectedItem=f.props["Mu"];f.DrawPlot();
                Assert(f.plot.Lines.Count==4&&f.PlotData().Rows.Count==72,"plot series");
                Snap(f,"04-plot");
                foreach(var ext in new[]{"png","svg","pdf"})f.plot.Save(Path.Combine(dir,"curve."+ext));
                XDocument.Load(Path.Combine(dir,"curve.svg"));
                Assert(File.ReadAllBytes(Path.Combine(dir,"curve.pdf")).Length>10000,"PDF");
                f.Go(5);Snap(f,"06-history");
                Assert(f.prefs.History.Count>=4,"History");
                f.historyGrid.CurrentCell=f.historyGrid[0,f.historyGrid.RowCount-1];f.RestoreRecord();
                Assert(f.page==0&&f.fluid.Code=="WATER","Restore");Near(f.points[0].State.T,298.15);
                f.prefs.Stars.Add("WATER");
                f.ChangeUnits(delegate{f.props.Set("P=bar;D=g/cm³",100);});
                f.ClientSize=new Size(1040,618);f.Go(4);Snap(f,"small");
                f.Close();
            }
            f=new QueryForm{ShowInTaskbar=false,Opacity=0};{
                f.Show();Application.DoEvents();
                Assert(f.prefs.History.Count>=4&&f.prefs.Stars.Contains("WATER")&&f.props["P"].Unit=="bar","Preferences");
                f.Close();
            }
            Console.WriteLine("Plots, history and preference reload OK");
            if(Environment.GetCommandLineArgs().Contains("/survey"))
            {
                int ok=0,retry=0;
                foreach(var name in RefpropNative.Catalog())
                {
                    try{RefpropNative.Query(name,"TP",300,101.325);ok++;}
                    catch(Exception e){
                        Console.WriteLine(name+" "+e.Message);
                        var result=RefpropNative.Query(name,"TP",340,101.325);
                        Assert(result.D>0,"No density "+name);
                        Console.WriteLine("Retry "+name+" at 340 K density (kg/m3) = "+result.D);
                        retry++;
                    }
                }
                Console.WriteLine("Survey at 300 K, 101.325 kPa = "+ok);
                Console.WriteLine("At least one valid state tested for "+(ok+retry)+" fluids.");
            }
        }
        [STAThread]
        static int Main(string[] args){
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            Thread.CurrentThread.CurrentCulture=Number.Inv;
            dir=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"verification");Directory.CreateDirectory(dir);
            Preferences.PathName=Path.Combine(dir,"prefs-"+Guid.NewGuid().ToString("N")+".xml");
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            try{
                if(args.Contains("--audit")){AuditRegressionChecks.Run();Console.WriteLine("PASS");return 0;}
                if(args.Contains("/bench")){BenchmarkChecks.Run(dir);Console.WriteLine("PASS");return 0;}
                if(args.Contains("--v7")){V7IntegrationChecks.Run(dir);Console.WriteLine("PASS");return 0;}
                if(args.Contains("--network")){NetworkPfdChecks.Run(dir);Console.WriteLine("PASS");return 0;}
                if(args.Contains("--english-equivalent")){V10ModernUiChecks.CheckEnglish(dir,true);Console.WriteLine("PASS");return 0;}
                if(args.Contains("--english")){V10ModernUiChecks.CheckEnglish(dir);Console.WriteLine("PASS");return 0;}
                if(args.Contains("--dpi125")){V10ModernUiChecks.CheckDisplay(dir);Console.WriteLine("PASS");return 0;}
                if(args.Contains("--undo")){V8Checks.StressUndo(dir);Console.WriteLine("PASS");return 0;}
                if(args.Contains("--layout")){V10ModernUiChecks.RunLayout(dir);Console.WriteLine("PASS");return 0;}
                if(args.Contains("--v10")){V10ModernUiChecks.Run(dir);
                Console.WriteLine("[16/16] AuditRegressionChecks");AuditRegressionChecks.Run();Console.WriteLine("PASS");return 0;}
                if(args.Contains("--v9")){V9Checks.Run(dir);Console.WriteLine("PASS");return 0;}
                if(args.Contains("--v8")){V8Checks.Run(dir);Console.WriteLine("PASS");return 0;}
                Console.WriteLine("[1/16] Validate");Validate();
                Console.WriteLine("[2/16] ProfessionalChecks");ProfessionalChecks.Run(dir);
                Console.WriteLine("[3/16] CycleChecks");CycleChecks.Run(dir);
                Console.WriteLine("[4/16] Stage2Checks");Stage2Checks.Run(dir);
                Console.WriteLine("[5/16] Stage3Checks");Stage3Checks.Run(dir);
                Console.WriteLine("[6/16] Stage4Checks");Stage4Checks.Run(dir);
                Console.WriteLine("[7/16] Stage5Checks");Stage5Checks.Run(dir);
                Console.WriteLine("[8/16] UnifiedChecks");UnifiedChecks.Run(dir);
                Console.WriteLine("[9/16] BenchmarkChecks");BenchmarkChecks.Run(dir);
                Console.WriteLine("[10/16] AchpChecks");AchpChecks.Run(dir);
                Console.WriteLine("[11/16] NetworkPfdChecks");NetworkPfdChecks.Run(dir);
                Console.WriteLine("[12/16] V7IntegrationChecks");V7IntegrationChecks.Run(dir);
                Console.WriteLine("[13/16] V8Checks");V8Checks.Run(dir);
                Console.WriteLine("[14/16] V9Checks");V9Checks.Run(dir);
                Console.WriteLine("[15/16] V10ModernUiChecks");V10ModernUiChecks.Run(dir);
                Console.WriteLine("[16/16] AuditRegressionChecks");AuditRegressionChecks.Run();
                Console.WriteLine("PASS");return 0;
            }
            catch(Exception e){Console.Error.WriteLine(e);return 1;}
        }
    }
}
