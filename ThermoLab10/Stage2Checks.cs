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
    internal static class Stage2Checks
    {
        static void Check(bool ok,string message){if(!ok)throw new Exception("Stage2 "+message);}
        static void Near(double actual,double expected,double tol,string name){
            Check(Math.Abs(actual-expected)<=tol,name+" expected "+Number.Show(expected)+" got "+Number.Show(actual));
        }
        static void Properties()
        {
            const string id="R134A.FLD";
            var orig=RefpropNative.Query(id,"TQ",273.15,0);
            try{
                foreach(string code in RefpropNative.References){
                    RefpropNative.ReferenceState=code;
                    var v=code=="NBP"?RefpropNative.Query(id,"PQ",101.325,0):RefpropNative.Query(id,"TQ",code=="ASH"?233.15:273.15,0);
                    Console.WriteLine(code+" h="+Number.Show(v.H)+" s="+Number.Show(v.S));
                    bool zero=code=="NBP"||code=="ASH";
                    Near(v.H,zero?0:200,.003,code+" h");Near(v.S,zero?0:1,.00003,code+" s");
                }
            }finally{RefpropNative.ReferenceState="DEF";}
            // Force setup through the .MIX and custom recipe paths as well.
            foreach(string mix in new[]{"R410A.MIX",RefpropNative.Key(new[]{"R32","R125"},new[]{.6,.4},false)}){
                var def=RefpropNative.Query(mix,"TQ",273.15,0);
                try{
                    RefpropNative.ReferenceState="IIR";
                    var q=RefpropNative.Query(mix,"TQ",273.15,0);
                    Near(q.H,200,.004,"mixture IIR");Near(q.S,1,.00004,"mixture IIR entropy");
                }finally{RefpropNative.ReferenceState="DEF";}
                Near(RefpropNative.Query(mix,"TQ",273.15,0).H,def.H,1e-5,"mixture reset");
            }
            var reset=RefpropNative.Query(id,"TQ",273.15,0);
            Near(reset.H,orig.H,1e-7,"restore enthalpy");Near(reset.S,orig.S,1e-8,"restore entropy");
            foreach(double p in new[]{300.0,1600.0}){
                var v=RefpropNative.Query(id,"TP",310,p);
                const double dp=.25,dt=.002;
                double jt=(RefpropNative.Query(id,"PH",p-dp,v.H).T-RefpropNative.Query(id,"PH",p+dp,v.H).T)/(-2*dp);
                double k=v.D/p*(2*dp)/(RefpropNative.Query(id,"PS",p+dp,v.S).D-RefpropNative.Query(id,"PS",p-dp,v.S).D);
                double kt=(RefpropNative.Query(id,"TP",310,p+dp).D-RefpropNative.Query(id,"TP",310,p-dp).D)/(2*dp*v.D);
                double beta=(RefpropNative.Query(id,"TP",310-dt,p).D-RefpropNative.Query(id,"TP",310+dt,p).D)/(2*dt*v.D);
                Near(v.JT,jt,Math.Abs(jt)*.001,"JT");Near(v.IsentropicK,k,k*.001,"isentropic");
                Near(v.IsentropicK,v.W*v.W*v.D/(p*1000),k*1e-6,"acoustic");
                Near(v.KappaT,kt,kt*.001,"kappaT");Near(v.Beta,beta,beta*.001,"beta");
            }
            foreach(bool fast in new[]{false,true}){
                var blend=RefpropNative.Query("R407C.MIX","PQ",1000,.4,fast,fast);
                Check(blend.Split.L.Viscosity>blend.Split.V.Viscosity&&blend.Surface>0,"split transport");
                foreach(var phase in new[]{blend.Split.L,blend.Split.V})
                    Check(phase.Cp>0&&phase.W>0&&phase.Viscosity>0&&phase.Conductivity>0&&phase.Surface>0,"phase data");
            }
        }
        static AdvCycleResult Solve(string id,AdvCycleSpec s){
            var v=new AdvCycleSolver(id,CancellationToken.None).Run(s);
            Console.WriteLine(string.Format(Number.Inv,"{0} {1} COP={2:F6} discharge={3:F3} P={4:F3}/{5:F3}/{6:F3} pinch={7:F4} at {8:F4} Cp={9:F3} at {10:F4} balance={11:G4} ex={12:G4}",
                id,s.Kind,v.COP,v.Discharge.T-273.15,v.Low,v.Mid,v.High,v.Cond.Pinch,v.PinchFraction,v.PeakCp,v.PeakFraction,v.Residual,v.Exergy.Residual));
            Near(v.Main+v.Injected,v.Flow,1e-10,"mass");Near(v.Residual,0,1e-6,"energy");
            Near(v.Exergy.Residual,0,1e-5,"exergy");
            Near(v.Exergy.Parts.Sum(x=>x.Share),1,1e-8,"loss shares");
            Near(v.Exergy.Parts.Sum(x=>x.Loss)+v.Exergy.RejectionLoss+v.Exergy.ColdGain,v.Total,1e-5,"cooling-only balance");
            return v;
        }
        static void Wait(QueryForm f){
            var watch=Stopwatch.StartNew();
            while(f.busy&&watch.Elapsed.TotalSeconds<150){Application.DoEvents();Thread.Sleep(8);}
            Application.DoEvents();
            Check(!f.busy,"timeout");
            Console.WriteLine(f.Controls.OfType<Label>().Last().Text);
        }
        static void ExportPlot(QueryForm f,string dir,string name){
            Check(f.advPlot.Lines.Count>0,"empty "+name);
            var path=Path.Combine(dir,name);
            foreach(var ext in new[]{".png",".svg",".pdf"})f.advPlot.Save(path+ext);
            using(var img=Image.FromFile(path+".png"))Check(img.Width==f.advPlot.Width*3,"PNG width");
            var svg=XDocument.Load(path+".svg");
            Check(svg.Descendants().Any(e=>e.Name.LocalName=="line"),"SVG geometry");
            byte[] bytes=File.ReadAllBytes(path+".pdf");
            string pdf=System.Text.Encoding.ASCII.GetString(bytes);
            Check(pdf.StartsWith("%PDF-")&&pdf.TrimEnd().EndsWith("%%EOF")&&bytes.Length>10000,"PDF");
            int xref=int.Parse(pdf.Split(new[]{"startxref"},StringSplitOptions.None).Last().Split('%')[0].Trim(),Number.Inv);
            Check(pdf.Substring(xref,4)=="xref","PDF index");
        }
        static void Interface(string dir){
            Preferences.PathName=Path.Combine(dir,"stage2-"+Guid.NewGuid().ToString("N")+".xml");
            using(var f=new QueryForm{ShowInTaskbar=false,Opacity=0}){
                f.Show();Application.DoEvents();
                f.fluid=f.FindFluid("R134A");f.SetConditions("TQ",233.15,0);
                foreach(var code in new[]{"ASH","DEF"}){
                    Checks.Modal=delegate(Form dlg){
                        var box=dlg.Controls.OfType<ComboBox>().Single(c=>c.Items.Count>0&&c.Items[0].ToString().StartsWith("DEF"));
                        box.SelectedIndex=Array.IndexOf(RefpropNative.References,code);
                        Checks.Snap(dlg,"stage2-settings");
                        dlg.Controls.OfType<Button>().Single(b=>b.Text=="应用设置").PerformClick();
                    };
                    f.UnitDialog();
                    Check(Preferences.Read().ReferenceState==code,"reference persisted");
                    if(code=="ASH")Near(f.points.Single().State.H,0,.001,"live reference");
                }
                f.fluid=f.FindFluid("R407C");f.SetConditions("PQ",1000,.4);f.Go(0);
                Check(f.pointGrid.Data.Rows.Any(row=>row[0].ToString().Contains("气相  普朗特数")),"point split");
                f.Go(8);f.flashPair.SelectedIndex=4;f.flashA.Text="1000";f.flashB.Text="0.4";f.BuildEquilibrium();
                Application.DoEvents();
                Check(f.phaseTable.Rows.Any(row=>row[0].ToString()=="动力黏度"&&(double)row[2]>(double)row[3]),"flash table");
                f.Go(10);Check(f.page==10&&f.advancedPanel.Visible,"sidebar");
                f.advKind.SelectedIndex=1;f.AdvancedExample();f.RunAdvanced();Wait(f);
                Check(f.advanced!=null&&f.advanced.Gas,"CO2 panel");
                foreach(int view in new[]{0,1,2,3,4,5,6,7}){
                    f.advView.SelectedIndex=view;
                    Checks.Snap(f,"stage2-co2-"+view);
                    Check(f.advGrid.Data.Rows.Count>0,"empty table");
                    if(view>=3)ExportPlot(f,dir,"stage2-chart-"+view);
                }
                foreach(int topology in new[]{2,3}){
                    f.advKind.SelectedIndex=topology;f.AdvancedExample();f.advView.SelectedIndex=4;
                    f.RunAdvanced();Wait(f);
                    Check(f.advanced!=null&&f.advPlot.Lines.Count>=10,"branch paths");
                    Checks.Snap(f,"stage2-evi-"+topology);
                }
                f.advKind.SelectedIndex=0;f.AdvancedExample();
                f.advFluid=f.FindFluid("R410A");f.Go(10);f.advView.SelectedIndex=8;
                var recipe=new Recipe{Name="TestBlend",Codes=new[]{"R32","R125"},Mole=new[]{.6,.4}};
                f.candidates.Add(recipe.Item());
                f.RunAdvanced();Wait(f);
                Check(f.comparisons!=null&&f.comparisons.Count==6,"drop-in rows");
                var anchor=f.comparisons[0].Result;
                foreach(var row in f.comparisons){
                    Check(row.Result!=null,row.Fluid.Code+" "+row.Error);
                    Near(row.Result.Displacement,anchor.Displacement,1e-6,"displacement");
                    Near(row.Result.Spec.Rpm,anchor.Spec.Rpm,1e-6,"speed");
                    Console.WriteLine("Drop-in "+row.Fluid.Code+" "+Number.Show(row.Result.Cold)+" kW");
                }
                Checks.Snap(f,"stage2-dropin");
                foreach(string ext in new[]{".xlsx",".csv"}){
                    string path=Path.Combine(dir,"stage2-dropin"+ext);
                    Files.Export(path,f.advGrid.Data);
                    var data=Files.Import(path,null);
                    Check(data.Count==7&&data[1][0]=="R410A"&&data[6][0]=="TestBlend","round trip names");
                    Near(Number.Parse(data[2][2],"capacity"),f.comparisons[1].Result.Cold,1e-7,"round trip value");
                }
                f.advRelative.Checked=true;
                Near((double)f.advGrid.Data.Rows[0][2],0,1e-8,"relative");
                f.ClientSize=new Size(1040,638);Checks.Snap(f,"stage2-small");
                f.Close();
            }
        }

        static void UA(){
            var list=Fluid.Read();
            var basis=list.Single(v=>v.Code=="R410A");
            var candidate=list.Single(v=>v.Code=="R32");
            foreach(bool cap in new[]{true,false}){
                var rows=DropInComparator.Run(basis,new[]{candidate},new AdvCycleSpec(),cap,true,CancellationToken.None,null);
                var a=rows[0].Result;var b=rows[1].Result;
                Check(b!=null,"UA "+rows[1].Error);
                Near(b.Cond.UA/a.Cond.UA,1,1e-4,"hot UA");Near(b.Evap.UA/a.Evap.UA,1,1e-4,"cold UA");
                if(cap)Near(a.Cold,b.Cold,1e-6,"fixed capacity");
                else Near(a.Displacement,b.Displacement,1e-6,"fixed displacement");
            }
        }
        internal static void Run(string dir)
        {
            Properties();
            var h=Solve("R134A.FLD",new AdvCycleSpec());
            Near(h.Suction.H-h.One.H,h.Three.H-h.Liquid.H,1e-6,"IHX balance");
            Check(h.InternalPinch>0&&h.Suction.T<h.Three.T&&h.Liquid.T>h.One.T,"IHX approach");
            Near(h.Suction.H-h.One.H,h.Spec.Effect*h.IHXLimit,1e-6,"IHX effectiveness");
            var gas=new AdvCycleSpec{Kind=Topology.GasCooler,Sink=30,CC=.8};
            var co=Solve("CO2.FLD",gas);
            Check(co.High>=8500&&co.High<=10500&&co.Search.Count>48,"CO2 pressure");
            Check(co.PeakFraction>0&&co.PeakFraction<1&&co.PeakCp>10&&co.Cooler.Count>96,"Cp peak");
            Check(co.PinchFraction>0&&co.PinchFraction<1&&co.Cond.Pinch>0&&co.Cond.Pinch<gas.Outlet-gas.Sink&&
                co.Cond.Pinch<co.Discharge.T-273.15-co.Cond.Out,"internal pinch");
            gas.Optimize=false;
            foreach(double shift in new[]{-10.0,10.0}){
                gas.High=co.High+shift;
                var neighbor=Solve("CO2.FLD",gas);
                Check(co.COP>=neighbor.COP,"neighbor COP");
            }
            var s=new AdvCycleSpec{Effect=0,Evap=-25,Cond=45,Source=-12};
            var basis=Solve("R32.FLD",s);
            foreach(var kind in new[]{Topology.Flash,Topology.Economizer}){
                s.Kind=kind;
                var ev=Solve("R32.FLD",s);
                Check(ev.Injected>0&&ev.COP>basis.COP&&ev.Discharge.T<basis.Discharge.T-5,"EVI benefit");
                Check(ev.Search.Count>=25&&ev.Search.Values.Max()<=ev.COP+1e-9,"mid pressure optimum");
                Check(ev.Feasible&&ev.Exergy.Parts.All(k=>k.Loss>=-1e-6),"entropy production");
                Near(ev.Main*ev.First.H+ev.Injected*ev.Injection.H,ev.Flow*ev.Mix.H,1e-6,"mixing");
            }
            s.Kind=Topology.Flash;s.Optimize=false;
            var mix=Solve("R410A.MIX",s);
            Near(mix.Mid/Math.Sqrt(mix.Low*mix.High),1,1e-5,"manual pressure ratio");
            Check(mix.SpeciesError<1e-6,"split composition");
            s.Optimize=true;
            var zeotrope=Solve("R407C.MIX",s);
            Check(zeotrope.SpeciesError<1e-6&&zeotrope.Injected>0,"zeotropic EVI");
            var changed=new AdvCycleSpec{T0=20,P0=110};
            var other=Solve("R134A.FLD",changed);
            Near(other.Exergy.Dead.P,110,.001,"custom P0");Near(other.Exergy.Dead.T,293.15,1e-6,"custom T0");
            Check(Math.Abs(other.Exergy.Efficiency-h.Exergy.Efficiency)>1e-5,"custom exergy");
            UA();Interface(dir);
            Console.WriteLine("Stage2 thermodynamics, cycles, exergy, Drop-in, UI and exports OK");
        }
    }
}
