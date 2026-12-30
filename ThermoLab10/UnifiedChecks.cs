using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.IO.Compression;
using System.Threading;
using System.Windows.Forms;
using System.Drawing;
using System.Diagnostics;
using System.Xml.Linq;

namespace RefpropQuery
{
    internal static class UnifiedChecks
    {
        static readonly CancellationToken Token=CancellationToken.None;
        static void Log(string format,params object[] args){Console.WriteLine(string.Format(Number.Inv,format,args));}
        static void Check(bool ok,string what){if(!ok)throw new Exception("Unified "+what);}
        static double Relative(double a,double b,double tol,string name){
            double err=Math.Abs(a/b-1);
            Check(err<tol,name+" relative "+Number.Show(err)+" ("+Number.Show(a)+", "+Number.Show(b)+")");
            return err;
        }
        static StatePoint Native(string file,string pair,double a,double b){
            return RefpropNative.Query(file,pair,a,b,false,true);
        }
        static void Compare(FastFluidTable table,string pair,double a,double b,double[] worst){
            int before=table.FallbackCount;
            var actual=pair=="PQ"?table.EvalPQ(a,b):pair=="PH"?table.EvalPH(a,b):
                pair=="PS"?table.EvalPS(a,b):table.EvalTP(a,b);
            var expected=Native(table.File,pair,a,b);
            string label=table.File+" "+pair+" "+Number.Show(a)+" "+Number.Show(b);
            Check(table.FallbackCount==before+1,label+" fallback");
            double[] errors={Math.Abs(actual.T-expected.T),Math.Abs(actual.D/expected.D-1),Math.Abs(actual.S-expected.S)};
            for(int i=0;i<3;i++){
                worst[i]=Math.Max(errors[i],worst[i]);
                Check(errors[i]<(i==2?1e-7:1e-6),label+" EOS deviation "+Number.Show(errors[i]));
            }
        }
        static void VerifyCriticalFallback(){
            try{
                RefpropNative.ReferenceState="DEF";
                foreach(string file in new[]{"R134A.FLD","CO2.FLD","R407C.MIX"}){
                    var c=RefpropNative.Limits(file).Critical;
                    var table=FastFluidTable.Build(file,.2*c.P,1.3*c.P);
                    var errors=new double[3];
                    foreach(double ratio in new[]{.97,.992,.998}){
                        double p=ratio*c.P;
                        foreach(double q in new[]{0d,.45,1}){
                            Compare(table,"PQ",p,q,errors);
                            if(q>0&&q<1){
                                var wet=Native(file,"PQ",p,q);
                                Compare(table,"PH",p,wet.H,errors);
                                Compare(table,"PS",p,wet.S,errors);
                            }
                        }
                        foreach(double t in new[]{c.T-12,c.T+10}){
                            var v=Native(file,"TP",t,p);
                            Compare(table,"TP",t,p,errors);
                            Compare(table,"PH",p,v.H,errors);
                            Compare(table,"PS",p,v.S,errors);
                        }
                    }
                    var peak=Native(file,"TP",c.T+.5,c.P*1.02);
                    Compare(table,"TP",c.T+.5,c.P*1.02,errors);
                    Compare(table,"PH",c.P*1.02,peak.H,errors);
                    Compare(table,"PS",c.P*1.02,peak.S,errors);
                    int hits=table.FallbackCount;
                    double far=.4*c.P;
                    var gas=table.EvalTP(c.T+5,far);
                    table.EvalPH(far,gas.H);table.EvalPS(far,gas.S);table.EvalPQ(far,.4);
                    Check(hits>0&&table.FallbackCount==hits,"far spline");
                    foreach(double invalid in new[]{.1*c.P,c.P,1.01*c.P}){
                        bool rejected=false;
                        try{table.EvalPQ(invalid,.5);}catch(ArgumentOutOfRangeException){rejected=true;}
                        Check(rejected,"invalid PQ");
                    }
                    Log("{0} Pc={1:F4} kPa fallback={2}, max dT={3:G4}, relD={4:G4}, dS={5:G4}, far=0",file,c.P,hits,errors[0],errors[1],errors[2]);
                }
                const string id="R407C.MIX";
                double defaultH=Native(id,"TP",325,610).H;
                var first=FastFluidTable.ForCycle(id,200,2000,Token);
                Check(first==FastFluidTable.ForCycle(id,250,1950,Token),"reuse DEF");
                RefpropNative.ReferenceState="IIR";
                var next=FastFluidTable.ForCycle(id,200,2000,Token);
                Check(next!=first&&next.ReferenceState=="IIR"&&first.ReferenceState=="DEF","reference cache");
                var raw=Native(id,"TP",325,610);var approx=next.EvalTP(325,610);
                Log("Physical reference shift dH={0:G8}",raw.H-defaultH);
                Check(Math.Abs(raw.H-defaultH)>.01,"nontrivial reference change");
                Check(Math.Abs(raw.H-approx.H)<.01&&Math.Abs(raw.S-approx.S)<.01,"IIR values");
                Log("DEF -> IIR rebuilt dH={0:G5} dS={1:G5}",approx.H-raw.H,approx.S-raw.S);
                var rows=Enumerable.Range(0,1200).Select(i=>new Sample{Fluid=new Fluid{FileName="R407C.MIX"},A=320+i%15,B=450+i%30}).ToList();
                var ids=new List<int>();
                ParallelWorkerPool.Run(rows,"TP",Token,null,ids.Add);
                var fields=typeof(StatePoint).GetFields().Where(x=>x.FieldType==typeof(double)).ToArray();
                Check(ids.Count>0&&fields.Length==18,"IIR worker coverage");
                foreach(var row in rows){
                    var serial=RefpropNative.Query(row.Fluid.FileName,"TP",row.A,row.B);
                    Check(row.Error==null,"IIR worker "+row.Error);
                    foreach(var field in fields){
                        double w=(double)field.GetValue(row.State),v=(double)field.GetValue(serial);
                        Check(BitConverter.DoubleToInt64Bits(w)==BitConverter.DoubleToInt64Bits(v),
                            "IIR worker "+field.Name+" "+w.ToString("R",Number.Inv)+" / "+v.ToString("R",Number.Inv));
                    }
                }
                Log("IIR workers 1200 x 18 bitwise equal");
            }finally{RefpropNative.ReferenceState="DEF";}
        }
        static void Identity(string file,double t,double p){
            var v=RefpropNative.Query(file,"TP",t,p);
            Check(!v.TwoPhase&&v.Cv>0&&v.KappaT>0,"single phase "+file);
            double heat=Relative(v.Cp-v.Cv,v.T*v.Beta*v.Beta/(v.D*v.KappaT),1e-4,"Cp-Cv");
            double k=Relative(v.IsentropicK,v.Cp/v.Cv/(v.P*v.KappaT),1e-4,"kappa");
            double acoustic=Relative(v.IsentropicK,v.W*v.W*v.D/(1000*v.P),1e-4,"sound");
            double analytic=(v.T*v.Beta-1)/(v.D*v.Cp);
            Func<double,double> slope=dp=>(Native(file,"PH",v.P+dp,v.H).T-Native(file,"PH",v.P-dp,v.H).T)/(2*dp);
            double step=.001*v.P;
            double numeric=(4*slope(step)-slope(2*step))/3;
            double e1=Math.Abs(analytic-v.JT),e2=Math.Abs(numeric-v.JT);
            Log("{0} {1} K {2} kPa rel(Cp-Cv,K,w)={3:E2},{4:E2},{5:E2} abs JT analytic/Richardson={6:E2},{7:E2}",file,t,p,heat,k,acoustic,e1,e2);
            Check(e1<1e-5&&e2<1e-5,"JT "+file);
        }
        static void VerifyThermodynamicIdentities(){
            Identity("R134A.FLD",300,300);Identity("R134A.FLD",290,1100);
            Identity("CO2.FLD",320,9000);Identity("CO2.FLD",355,12000);
            Identity("WATER.FLD",310,200);Identity("WATER.FLD",500,200);
            Identity("R407C.MIX",330,800);Identity("R407C.MIX",370,1200);
        }
        static void VerifyCrossSolverConsistency(){
            foreach(string file in new[]{"R134A.FLD","R407C.MIX"}){
                var s=new CycleSpec{Code=Path.GetFileNameWithoutExtension(file),DropE=12,DropC=24,Aux=.17};
                var baseline=new CycleSolver(file,Token).Run(s,false);
                var adv=new AdvCycleSolver(file,Token).Run(new AdvCycleSpec{Kind=Topology.IHX,Effect=0,
                    Evap=s.Low,Cond=s.High,SH=s.SH,SC=s.SC,Efficiency=s.Isen/100,Drive=s.Drive/100,
                    DropE=s.DropE,DropC=s.DropC,Aux=s.Aux,Capacity=s.Target,Source=s.Source,Sink=s.Sink,CE=s.CE,CC=s.CC},false);
                Check(baseline.Feasible&&adv.Feasible,"IHX pinch");
                double[] left={baseline.Flow,baseline.Cold,baseline.Heat,baseline.Work,baseline.COP,baseline.Evap.UA,baseline.Cond.UA};
                double[] right={adv.Main,adv.Cold,adv.Heat,adv.Work,adv.COP,adv.Evap.UA,adv.Cond.UA};
                double err=left.Zip(right,(x,y)=>Relative(x,y,1e-5,file+" IHX")).Max();
                Log("{0} zero IHX, COP {1:F7}, 7 metrics max rel={2:E3}",file,adv.COP,err);
            }
            foreach(string file in new[]{"R134A.FLD","R32.FLD"}){
                var spec=new AdvCycleSpec{Kind=Topology.Flash,Evap=-25,Cond=45,Optimize=false,MidFactor=1,Effect=0,Drive=1,Source=-12};
                double mid=Math.Sqrt(Native(file,"TQ",248.15,1).P*Native(file,"TQ",318.15,0).P);
                var evi=new AdvCycleSolver(file,Token).Run(spec,false);
                var twin=new StageSolver(Token).Run(new StageSpec{Cascade=false,Complete=false,Auto=false,Mid=mid,
                    LowFile=file,Evap=-25,Cond=45,SH=spec.SH,SC=spec.SC,Cold=spec.Capacity,Drive=100,Efficiency=spec.Efficiency*100});
                Relative(evi.Mid,mid,1e-8,"Pmid");
                double[] errors={Relative(evi.Flow/evi.Main,twin.FlowRatio,1e-5,"flows"),Relative(evi.Mix.H,twin.High.Inlet.H,1e-5,"mix"),
                    Relative(evi.Work,twin.Low.Shaft+twin.High.Shaft,1e-5,"work"),Relative(evi.COP,twin.COP,1e-5,"COP")};
                Log("{0} EVI/incomplete mid={1:F5} kPa ratio={2:F7} COP={3:F7}, 4 metrics max rel={4:E3}",file,mid,twin.FlowRatio,twin.COP,errors.Max());
            }
        }
        static void VerifyComponentCrossChecks(){
            var s=new TubeInput{Length=2,Cells=64,Pressure=400,ExternalT=293.15};
            s.Enthalpy=Native(s.File,"PQ",s.Pressure,.25).H;
            var tube=new TubeExchangerSolver(s).Run(Token);
            double volume=Math.PI*s.Diameter*s.Diameter/4*s.Tubes*s.Length/s.Cells;
            double min=0,max=0,zivi=0,hom=0,wall=0;
            Check(tube.Nodes.Count==65&&tube.Outlet.TwoPhase,"64 cells");
            foreach(var node in tube.Nodes.Take(s.Cells)){
                var v=node.State;
                Check(v.TwoPhase&&v.Split!=null&&node.MassFlux>0,"two-phase section");
                double l=v.Split.L.D,g=v.Split.V.D;
                double alpha=ChargeEstimator.Alpha(VoidModel.Zivi,v.Q,l,g,s.Diameter,node.MassFlux,v.Surface);
                min+=volume*g;max+=volume*l;zivi+=volume*((1-alpha)*l+alpha*g);
                hom+=volume/(v.Q/g+(1-v.Q)/l);
                wall+=node.HeatKW;
            }
            Check(min<hom&&hom<zivi&&zivi<max,"charge bounds");
            double err=Relative(wall,s.Flow*(tube.Outlet.H-tube.Nodes[0].State.H),1e-5,"wall balance");
            Log("64 cells, vapor/hom/Zivi/liquid kg={0:F8}/{1:F8}/{2:F8}/{3:F8}, wall={4:F8} kW rel={5:E3}",min,hom,zivi,max,wall,err);
        }
        static void Wait(QueryForm f){
            var watch=Stopwatch.StartNew();
            do{Application.DoEvents();Thread.Sleep(5);}while(f.busy&&watch.Elapsed.TotalSeconds<90);
            Check(!f.busy,"UI timeout");
        }
        static void Disjoint(IEnumerable<Control> items,Control parent){
            var list=items.Where(c=>c.Visible).ToArray();
            for(int i=0;i<list.Length;i++){
                Check(parent.ClientRectangle.Contains(list[i].Bounds),"out of bounds "+list[i].Text+" "+list[i].Bounds);
                for(int j=0;j<i;j++)Check(!list[i].Bounds.IntersectsWith(list[j].Bounds),
                    "overlap "+list[i].Text+" "+list[i].Bounds+" / "+list[j].Text+" "+list[j].Bounds);
            }
        }
        static void CheckReports(QueryForm f,string dir,string name,int minImages){
            string root=Path.Combine(dir,"unified-"+name);
            f.ExportReport(root+".xlsx");
            string[] names=Files.Sheets(root+".xlsx");
            Check(names.Length>=3&&names.Last()=="图表","multiple sheets");
            foreach(string sheet in names){
                var rows=Files.Import(root+".xlsx",sheet);
                Check(rows.Count>1&&rows[0].Length>0,name+" empty "+sheet);
                if(sheet=="搜索历史")Check(rows.Count>10&&rows[0].Length==5,"ternary data");
                if(sheet=="混合配方逆向寻优")Relative(Number.Parse(rows[1][2],"GWP"),f.ranking[0].Gwp,1e-12,"report GWP");
            }
            using(var zip=ZipFile.OpenRead(root+".xlsx")){
                foreach(var e in zip.Entries.Where(o=>o.FullName.EndsWith(".xml")||o.FullName.EndsWith(".rels")))
                    using(var stream=e.Open())XDocument.Load(stream);
                var images=zip.Entries.Where(o=>o.FullName.EndsWith(".png")).ToList();
                Check(images.Count>=minImages,"embedded charts");
                foreach(var e in images)using(var stream=e.Open())using(var img=Image.FromStream(stream))Check(img.Width>1000,"chart resolution");
            }
            f.ExportReport(root+".pdf");
            var text=System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(root+".pdf"));
            var match=System.Text.RegularExpressions.Regex.Match(text,@"/Count (\d+)");
            Check(text.StartsWith("%PDF-1.4")&&text.TrimEnd().EndsWith("%%EOF")&&match.Success&&
                int.Parse(match.Groups[1].Value,Number.Inv)>=2,"paged PDF");
            Log("{0} XLSX {1} sheets, {2} charts, PDF {3} pages",name,names.Length,Files.Import(root+".xlsx","图表").Count-1,match.Groups[1].Value);
        }
        static void ProjectRoundtrip(QueryForm f,string dir){
            f.Go(10);f.ResetReference("IIR");
            f.advKind.SelectedIndex=(int)Topology.Flash;f.AdvancedExample();
            f.advAuto.Checked=false;f.advBoxes[4].Text="1.081";
            f.design.DropE=5.25;f.design.DropC=8;f.design.Aux=.12;
            var p=f.CaptureProject();
            string path=Path.Combine(dir,"unified.tlab");
            p.Save(path);
            f.ResetReference("DEF");f.advKind.SelectedIndex=0;f.AdvancedExample();
            f.RestoreProject(LabProject.Open(path));Wait(f);
            Check(f.prefs.ReferenceState=="IIR"&&RefpropNative.ReferenceState=="IIR"&&f.advFluid.Code=="R32","project reference/fluid");
            var actual=f.ReadAdvanced();
            Check(actual.Kind==Topology.Flash&&!actual.Optimize&&actual.MidFactor==1.081,"advanced controls");
            foreach(var field in typeof(AdvCycleSpec).GetFields())
                Check(object.Equals(field.GetValue(actual),field.GetValue(p.AdvCycle)),"advanced parameter "+field.Name);
            var legacy=ProjectCli.Read<Dictionary<string,object>>(path);
            legacy.Remove("ReferenceState");legacy.Remove("AdvCycle");legacy.Remove("AdvCode");
            path=Path.Combine(dir,"unified-v1.tlab");ProjectCli.Json(path,legacy);
            f.RestoreProject(LabProject.Open(path));Wait(f);
            Check(f.prefs.ReferenceState=="DEF"&&RefpropNative.ReferenceState=="DEF"&&
                f.ReadAdvanced().Kind==Topology.IHX&&f.advFluid.Code=="R134A","legacy defaults");
            Log("IIR + Flash spec / DEF legacy v1 restored");
        }
        static void VerifyUnifiedIntegration(string dir){
            string original=Preferences.PathName;
            Preferences.PathName=Path.Combine(dir,"unified-"+Guid.NewGuid().ToString("N")+".xml");
            try{
                using(var f=new QueryForm{Opacity=0,ShowInTaskbar=false}){
                    f.Show();Wait(f);
                    Check(f.nav.Length==14&&f.props.Count==24,"navigation/property count");
                    foreach(Size size in new[]{new Size(1160,738),new Size(1040,618)}){
                        f.ClientSize=size;Wait(f);Check(f.ClientSize==size,"actual size "+f.ClientSize);
                        for(int i=0;i<14;i++){
                            f.Go(i);Wait(f);
                            Check(f.page==i&&f.navigation.NavCount==10&&f.navigation.Visible,"nav "+i);
                            Check(f.advancedPanel.Visible==(i==10)&&f.designPanel.Visible==(i==11)&&f.dynamicsPanel.Visible==(i==12),"panel "+i);
                            Disjoint(f.header.Controls.Cast<Control>().Where(c=>c.Visible),f.header);
                            V10ModernUiChecks.Geometry(f);
                            if(i==0||i>=9)Checks.Snap(f,"unified-"+size.Width.ToString(Number.Inv)+"-"+i.ToString(Number.Inv));
                        }
                        Log("Navigation {0}x{1} 14/14 disjoint",size.Width,size.Height);
                    }
                    f.Go(9);Wait(f);f.boundaryBox.SelectedIndex=2;
                    Disjoint(f.cyclePanel.Controls.Cast<Control>().Where(c=>c.Left<225),f.cyclePanel);
                    Checks.Snap(f,"unified-ua-small");f.boundaryBox.SelectedIndex=0;
                    f.Go(2);Wait(f);
                    Checks.Modal=d=>{
                        var list=d.Controls.OfType<Panel>().Single();
                        var columns=list.Controls.OfType<CheckBox>().ToArray();
                        Check(columns.Length==24&&columns.Select(c=>c.Left).Distinct().Count()==1&&
                            columns.Select(c=>c.Top).Distinct().Count()==24&&list.VerticalScroll.Visible,"24 outputs in one column");
                        Disjoint(d.Controls.Cast<Control>(),d);Checks.Snap(d,"unified-columns");d.Close();
                    };
                    f.batchPanel.Controls.OfType<Panel>().SelectMany(p=>p.Controls.OfType<Button>()).Single(b=>b.Text=="输出列").PerformClick();
                    Checks.Modal=d=>{
                        var list=d.Controls.OfType<Panel>().Single();
                        var cols=list.Controls.OfType<LabeledField>().ToArray();
                        Check(cols.Length==24&&cols.Select(c=>c.Left).Distinct().Count()==1&&
                            cols.Select(c=>c.Top).Distinct().Count()==24&&cols.All(c=>c.Controls.OfType<FramedInput>()
                                .Single().Controls.OfType<ComboBox>().Count()==1)&&list.VerticalScroll.Visible,"24 units in one column");
                        Disjoint(d.Controls.Cast<Control>(),d);Checks.Snap(d,"unified-units");d.Close();
                    };
                    f.UnitDialog();
                    f.Go(10);f.advView.SelectedIndex=8;f.RunAdvanced();Wait(f);
                    var sheet=f.advGrid.Data;
                    Check(sheet!=null&&sheet.Header.Skip(sheet.Header.Length-2).SequenceEqual(new[]{"GWP100","安全等级"}),"Drop-in columns");
                    Check(sheet.Rows.Count==f.comparisons.Count&&sheet.Rows.Count>=2,"Drop-in results");
                    for(int i=0;i<sheet.Rows.Count;i++){
                        var row=sheet.Rows[i];var expected=FluidSafety.For(f.comparisons[i].Fluid);
                        Check(row.Length==sheet.Header.Length&&(double)row[row.Length-2]==expected.Gwp&&(string)row.Last()==expected.Group,"safety "+row[0]);
                    }
                    Checks.Snap(f,"unified-dropin");CheckReports(f,dir,"advanced",2);
                    f.Go(11);f.SelectDesign(0);f.RunDesign();Wait(f);
                    Check(f.ranking!=null&&f.ranking.Count>0&&f.designView.Items.Count==3,"ternary option");
                    f.designView.SelectedIndex=2;Wait(f);
                    var plot=f.designPlot;
                    Check(plot.Ternary!=null&&plot.Ternary.Length==3&&plot.Lines.Count==2&&
                        plot.Lines[0].Points.Count>10&&plot.Lines[1].Points.Count==f.ranking.Count,"ternary points");
                    foreach(var pt in plot.Lines.SelectMany(l=>l.Points))TernaryProjector.Inverse(new PointF((float)pt.X,(float)pt.Y));
                    string svg=Path.Combine(dir,"unified-ternary.svg");plot.Save(svg);
                    var xml=XDocument.Load(svg);
                    Check(xml.Descendants().Count(n=>n.Name.LocalName=="line")>=30&&xml.Descendants().Count(n=>n.Name.LocalName=="circle")>=plot.Lines[0].Points.Count,"triangle render");
                    Checks.Snap(f,"unified-ternary");CheckReports(f,dir,"blend",3);
                    Check(f.designView.SelectedIndex==2,"active view preserved");
                    f.Go(12);f.SelectDynamics(0);f.DynamicsMode.SelectedIndex=1;f.RunDynamics();Wait(f);
                    CheckReports(f,dir,"charge",1);Checks.Snap(f,"unified-charge");
                    ProjectRoundtrip(f,dir);
                    f.Close();
                }
            }finally{RefpropNative.ReferenceState="DEF";Preferences.PathName=original;}
        }
        internal static void Run(string dir){
            Log("1 VerifyCriticalFallback");VerifyCriticalFallback();
            Log("2 VerifyThermodynamicIdentities");VerifyThermodynamicIdentities();
            Log("3 VerifyCrossSolverConsistency");VerifyCrossSolverConsistency();
            Log("4 VerifyComponentCrossChecks");VerifyComponentCrossChecks();
            Log("5 VerifyUnifiedIntegration");VerifyUnifiedIntegration(dir);
            Log("UnifiedChecks 5/5 OK");
        }
    }
}
