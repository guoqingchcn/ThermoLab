using System;
using System.Linq;
using System.IO;
using System.Windows.Forms;
using System.Threading;
using System.Diagnostics;
using System.Xml.Linq;

namespace RefpropQuery
{
    internal static class ProfessionalChecks
    {
        static void Assert(bool ok,string label){if(!ok)throw new Exception(label);}
        static void Near(double a,double b,double tol,string label){Assert(Math.Abs(a-b)<tol,label+" "+a+" versus "+b);}
        static void Wait(QueryForm f)
        {
            var w=Stopwatch.StartNew();
            while(f.busy&&w.Elapsed.TotalSeconds<75){Application.DoEvents();Thread.Sleep(10);}
            Application.DoEvents();Assert(!f.busy,"Timeout");
            Console.WriteLine(f.Controls.OfType<Label>().Last().Text);
        }
        static void Report(QueryForm f,string name,Plot g,Sheet d,string dir)
        {
            Checks.Snap(f,name);
            if(g!=null){
                Assert(g.Lines.Count>0,name+" no lines");
                g.Save(Path.Combine(dir,name+"-chart.png"));
                g.Save(Path.Combine(dir,name+".svg"));
                var svg=XDocument.Load(Path.Combine(dir,name+".svg"));
                Assert(g.Caption.Length>0&&svg.Root.Value.Contains(g.Caption),"Export title "+name);
                g.Save(Path.Combine(dir,name+".pdf"));
            }
            Assert(d!=null&&d.Rows.Count>0,name+" no results");
            var fn=Path.Combine(dir,name+".xlsx");Files.Export(fn,d);
            Assert(Files.Import(fn,null).Count==d.Rows.Count+1,"Roundtrip "+name);
        }
        static void Equilibrium(QueryForm f,int index,double a,double b)
        {
            f.mode.SelectedIndex=index;f.flashA.Text=Number.Show(a);f.flashB.Text=Number.Show(b);
            f.BuildEquilibrium();Wait(f);
        }
        internal static void Run(string dir)
        {
            Preferences.PathName=Path.Combine(dir,"v4-"+Guid.NewGuid().ToString("N")+".xml");
            var f=new QueryForm{ShowInTaskbar=false,Opacity=0};
            f.Show();Application.DoEvents();
            f.Go(6);
            f.Populate(new[]{"R32","R125"},new[]{.5,.5},true);
            f.mixName.Text="样品-01";
            Near(f.ConvertEditor(true).Mole[0],.697614699375863,1e-10,"mass to mole");
            f.mixBasis.SelectedIndex=1;
            Near(double.Parse((string)f.amounts[2,0].Value,Number.Inv),69.76146994,1e-6,"toggle");
            f.mixBasis.SelectedIndex=0;
            Checks.Snap(f,"07-recipe");
            f.CommitMix();
            Assert(f.fluid.Custom&&f.fluid.Mix,"Not active");
            var custom=f.fluid;
            f.Go(6);
            f.Populate(f.prefs.Recipes[0].Codes,f.prefs.Recipes[0].Mole,false);
            f.CommitMix();
            Assert(f.fluid==custom&&f.prefs.Recipes.Count==1,"Reusing a normalized recipe");
            foreach(var q in new[]{0.0,.4,1.0}){
                var m=RefpropNative.Query(custom.FileName,"PQ",1000,q,true);
                var o=RefpropNative.Query("R410A.MIX","PQ",1000,q,true);
                Near(m.T,o.T,1e-5,"preset temperature");Near(m.H,o.H,1e-4,"preset enthalpy");Near(m.D,o.D,.001,"preset density");
                Near(m.Split.Residual,0,1e-6,"mole balance");
                Near((1-q)*m.Split.Liquid.Mass[0]+q*m.Split.Vapor.Mass[0],.5,1e-6,"mass balance");
                Console.WriteLine("R32/R125 Q="+q+" T="+m.T+" H="+m.H+" balance="+m.Split.Residual);
            }
            f.Go(8);Equilibrium(f,0,1000,.4);
            Assert(f.equilibrium!=null,"flash");Near(f.equilibrium.Q,.4,1e-6,"flash q");
            Report(f,"08-flash",null,f.phaseTable,dir);
            f.frac.SelectedIndex=1;Near((double)f.phaseTable.Rows[0][1],.5,1e-9,"mass view");
            f.frac.SelectedIndex=0;
            Equilibrium(f,2,1000,0);
            Assert(f.sweep.Count==61&&f.sweep.All(s=>s.State!=null),"Txy data");
            foreach(var s in f.sweep)Near(s.Fraction,s.X,1e-7,"Txy X");
            var mid=f.sweep[30];Console.WriteLine("Txy check "+mid.State.T+" X="+mid.X+" Y="+mid.Y);
            var dew=RefpropNative.Query(RefpropNative.Key(new[]{"R32","R125"},new[]{mid.Y,1-mid.Y},false),"PQ",1000,1,true);
            Near(mid.State.T,dew.T,.001,"VLE dew temperature");
            Near(dew.Split.Liquid.Mole[0],mid.X,.0001,"inverse liquid fraction");
            Report(f,"09-Txy",f.vleChart,f.phaseTable,dir);
            Assert(f.phaseTable.Header[1].Contains("液相输入"),"Txy input");
            f.xy.Checked=true;Assert(f.vleChart.Lines.Count==2,"xy curve");
            Report(f,"09-xy",f.vleChart,f.phaseTable,dir);f.xy.Checked=false;
            f.frac.SelectedIndex=1;Equilibrium(f,3,25,0);
            Assert(f.sweep.All(s=>s.State!=null),"Pxy data");
            Near(f.sweep[30].X,.5,1e-6,"mass endpoint");
            Near(f.sweep[30].State.P,RefpropNative.Query("R410A.MIX","TQ",298.15,0).P,.001,"Pxy pressure");
            Report(f,"10-Pxy",f.vleChart,f.phaseTable,dir);
            f.ChangeUnits(delegate{f.props.Set("P=MPa(g);T=K",101.325);});
            Near(f.vleChart.Lines[0].Points[30].Y,f.sweep[30].State.P/1000,1e-8,"Pxy absolute");
            Near((double)f.phaseTable.Rows[30][7],(f.sweep[30].State.P-101.325)/1000,1e-8,"Pxy gauge table");
            f.ChangeUnits(delegate{f.props.Set("",101.325);});
            Equilibrium(f,4,25,101.325);
            Assert(f.phaseTable.Header[1].Contains("投料"),"scan input");
            Assert(f.sweep.All(s=>s.State!=null),"composition");
            Near(f.sweep[30].State.D,RefpropNative.Query("R410A.MIX","TP",298.15,101.325).D,.00001,"TP scan");
            Report(f,"11-scan",f.vleChart,f.phaseTable,dir);
            Assert(f.sweep[30].State.Split.Liquid==null,"single vapor");
            var trial=f.sweep[30];trial.State.Warnings.Add("TEST-WARNING");f.scanProp.SelectedIndex=1;
            Assert(f.phaseTable.Rows[30].Last().ToString().Contains("TEST-WARNING"),"sweep warnings");
            f.BuildEquilibrium();f.BuildEquilibrium();Wait(f);
            Assert(f.phaseTable==null&&f.phasePanel.Controls.OfType<Label>().Any(l=>l.Text.Contains("已取消")),"cancel sweep");
            f.fluid=f.FindFluid("R407C");f.InfoForTest();Equilibrium(f,1,0,0);
            Assert(f.envelope!=null&&!f.envelope.Limit.Estimate&&f.envelope.Dropped==0,"Envelope");
            Assert(f.envelope.Limit.MaxPointP>=f.envelope.Limit.Critical.P,"cricondenbar");
            Report(f,"12-envelope",f.vleChart,f.phaseTable,dir);
            Equilibrium(f,0,1000,.5);Assert(f.equilibrium.Split.Liquid.Mole.Length==3,"3 phase TC");
            var triple=RefpropNative.Key(new[]{"R32","R125","R134A"},new[]{23.0,25.0,52.0},true);
            var split=RefpropNative.Query(triple,"PQ",1000,.5,true);
            Near(split.T,f.equilibrium.T,.001,"R407C custom T");
            Near(split.H,f.equilibrium.H,.001,"R407C custom H");
            Near(split.Split.Residual,0,1e-6,"R407C balance");
            Console.WriteLine("R407C custom 23/25/52 T="+split.T+" H="+split.H+" balance="+split.Split.Residual);
            f.fluid=f.FindFluid("R134A");f.InfoForTest();
            var one=RefpropNative.Query("R134A.FLD","PQ",300,1);
            var two=RefpropNative.Query("R134A.FLD","PS",1100,one.S);
            var three=RefpropNative.Query("R134A.FLD","PQ",1100,0);
            f.prefs.Pins.Add(f.MakePin("1","PQ",300,1));
            f.prefs.Pins.Add(f.MakePin("2","PS",1100,one.S));
            f.prefs.Pins.Add(f.MakePin("3","PQ",1100,0));
            f.prefs.Pins.Add(f.MakePin("4","PH",300,three.H));
            f.MakePin("TS","TS",two.T,two.S);
            f.Go(7);Wait(f);f.loop.Checked=true;
            Assert(f.diagram!=null&&f.diagram.Dropped==0,"R134a chart");
            Near(f.diagram.Limit.Critical.T,374.21,.001,"TC");
            Assert(f.chart.LogY&&f.chart.Lines.Last().Points.Count==5,"p-h pins");
            Report(f,"13-Ph",f.chart,f.diagramTable,dir);
            f.view.SelectedIndex=1;Assert(!f.chart.LogY,"linear");
            f.view.SelectedIndex=2;
            Report(f,"14-Ts",f.chart,f.diagramTable,dir);
            Checks.Modal=d=>{
                var buttons=d.Controls.OfType<Button>().ToArray();
                buttons.Single(b=>b.Text=="下移").PerformClick();
                buttons.Single(b=>b.Text=="上移").PerformClick();
                Checks.Snap(d,"15-pins");
                buttons.Single(b=>b.Text=="应用路径").PerformClick();
            };
            f.diagramPanel.Controls.OfType<Button>().Single(b=>b.Text=="状态点与连线").PerformClick();
            Assert(string.Join("",f.CurrentPins().Select(p=>p.Label))=="1234","pin reorder");
            f.diagramSettings.MinT=400;f.BuildDiagram();Wait(f);
            Assert(f.diagram==null&&f.diagramPanel.Controls.OfType<Label>().Any(l=>l.Text.Contains("计算失败")),"invalid temperature");
            f.diagramSettings.MinT=0;f.BuildDiagram();Wait(f);Assert(f.diagram!=null,"retry");
            Console.WriteLine("Gauge and absolute display, warning propagation, cancellation, pin editor and retry OK");
            f.isoExtra.Checked=true;Wait(f);Assert(f.chart.Lines.Any(l=>l.Title.Contains("等焓")),"iso h");
            f.view.SelectedIndex=0;Assert(f.chart.Lines.Any(l=>l.Title.Contains("等熵")),"iso s");
            f.ChangeUnits(delegate{f.props.Set("P=MPa(g);H=J/kg;T=K",101.325);});
            Near(Math.Pow(10,f.chart.Lines.Last().Points[0].Y),.3,1e-6,"log absolute");
            f.ClientSize=new System.Drawing.Size(1040,618);f.Go(6);Checks.Snap(f,"small-mix");
            f.fluid=custom;f.InfoForTest();f.Go(7);Wait(f);
            Assert(f.diagram!=null,"custom diagram");
            f.Close();
            var again=new QueryForm{ShowInTaskbar=false,Opacity=0};
            again.Show();Application.DoEvents();
            Assert(again.fluid.Custom&&again.prefs.Pins.Count==4&&again.prefs.Recipes.Count==1,"reload");
            again.Close();Console.WriteLine("V4 mixture, flash, envelope, sweep, diagrams, pins, units and persistence OK");
        }
    }
    internal sealed partial class QueryForm
    {
        internal void InfoForTest(){Info();ProFluidChanged();}
    }
}
