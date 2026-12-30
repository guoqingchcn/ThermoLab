using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using System.IO;

namespace RefpropQuery
{
    internal static class Stage3Checks
    {
        static void Check(bool ok,string name){if(!ok)throw new Exception("Stage 3: "+name);}
        static void Near(double value,double target,double eps,string name)
        {
            Check(Math.Abs(value-target)<eps,name+" "+Number.Show(value)+" vs "+Number.Show(target));
        }
        static void Safety()
        {
            Near(FluidSafety.Lookup("R32.FLD").Gwp,675,1e-10,"R32");
            Near(FluidSafety.Lookup("R1234YF").Gwp,.501,1e-12,"AR6");
            Near(FluidSafety.Lookup("R410A.MIX").Gwp,2087.5,1e-10,"410A");
            Near(FluidSafety.Lookup("R407C").Gwp,1773.85,1e-10,"407C");
            var a=RefpropNative.Describe(RefpropNative.Key(new[]{"R32","R125"},new[]{.5,.5},true));
            Near(FluidSafety.Weighted(a.Names,a.Mass).Gwp,2087.5,1e-9,"mass 410A");
            var b=RefpropNative.Describe(RefpropNative.Key(new[]{"R32","R125","R134A"},new[]{23d,25,52},true));
            Near(FluidSafety.Weighted(b.Names,b.Mass).Gwp,1773.85,1e-9,"mass 407C");
            var risk=FluidSafety.Weighted(new[]{"R22","PROPANE","AMMONIA"},new[]{.2,.4,.4});
            Near(risk.Odp,.011,1e-12,"ODP");Check(risk.Group.Contains("B3"),"component risk");
            Check(double.IsNaN(FluidSafety.Lookup("UNLISTED").Gwp),"unknown GWP");
            var catalog=Fluid.Read();
            var low=Fluid.Search(catalog,"GWP<150").ToArray();
            Check(low.Any(f=>f.Code=="R1234YF")&&low.All(f=>FluidSafety.For(f).Gwp<150),"GWP filter");
            Check(Fluid.Search(catalog,"R32 GWP<750").Any(f=>f.Code=="R32"),"combined search");
            Console.WriteLine("Stage3 metadata and mass conversions OK");
        }
        static void Optimize()
        {
            var time=Stopwatch.StartNew();int count=0;
            var p=new BlendProblem{Tolerance=.05};
            var optimizer=new BlendOptimizer(p,CancellationToken.None,(i,best)=>count=i);
            var front=optimizer.Run();time.Stop();
            Check(time.Elapsed.TotalSeconds<6&&count==optimizer.History.Count&&front.Count>=2,"optimizer budget");
            foreach(var x in front){
                Near(x.Blend.Mole.Sum(),1,1e-12,"mole sum");
                Near(x.Blend.Mass.Sum(),1,1e-12,"mass sum");
                Check(x.Blend.Mole.All(z=>z>=p.Minimum-1e-12)&&x.Gwp<=750&&x.Discharge<=115&&x.Glide<=6&&
                    x.Mismatch<=p.Tolerance&&x.Cop>0&&x.Ratio>1&&!front.Any(y=>y.Dominates(x)),"feasible Pareto");
            }
            var r=front[0];
            Check(r.Cop>optimizer.Reference.Cop*.95&&r.Mismatch<.005,"reference match");
            foreach(var codes in new[]{new[]{"R32","R1234YF"},new[]{"R32","R125","R1234YF","R134A","R1234ZEE"}}){
                var more=new BlendOptimizer(new BlendProblem{Codes=codes,MaxGwp=750},CancellationToken.None).Run();
                Check(more.First().Blend.Mole.Length==codes.Length&&more.All(v=>v.Gwp<=750),"candidate dimensions");
            }
            var file=RefpropNative.Key(p.Codes,r.Blend.Mole,false);
            var cycle=new CycleSolver(file,CancellationToken.None).Run(new CycleSpec{Drive=100,Aux=0},false);
            Near(cycle.COP,r.Cop,1e-4,"full cycle COP");
            Check(cycle.Feasible&&cycle.D.Q>=0&&cycle.D.Q<1,"cycle feasibility");
            using(var source=new CancellationTokenSource()){
                bool cancelled=false;
                try{new BlendOptimizer(p,source.Token,(i,b)=>source.Cancel()).Run();}
                catch(OperationCanceledException){cancelled=true;}
                Check(cancelled,"cancel optimizer");
            }
            Console.WriteLine("Stage3 optimizer seconds="+Number.Show(time.Elapsed.TotalSeconds,5)+" GWP="+Number.Show(r.Gwp)+
                " COP="+Number.Show(r.Cop)+" qv="+Number.Show(r.Qv)+" glide="+Number.Show(r.Glide)+" Td="+Number.Show(r.Discharge)+
                " mole="+string.Join("/",r.Blend.Mole.Select(z=>Number.Show(z,9)))+" mass="+string.Join("/",r.Blend.Mass.Select(z=>Number.Show(z,9))));
        }
        static void Phase()
        {
            string[] pair={"PROPANE","R134A"};
            var rows=Analysis.Sweep(pair,"TQ",273.15,0,false,41,CancellationToken.None);
            var root=rows[0].Roots.Single();
            Near(root.X,root.Y,1e-6,"azeotrope");Check(root.X>.6&&root.X<.7&&root.Kind.StartsWith("正"),"classification");
            double dx=.001;
            foreach(double u in new[]{root.X-dx,root.X+dx}){
                var adjacent=RefpropNative.Query(RefpropNative.Key(pair,new[]{u,1-u},false),"TQ",273.15,0);
                Check(adjacent.P<root.State.P,"positive azeotrope pressure maximum");
            }
            var atP=Analysis.Sweep(pair,"PQ",root.State.P,0,true,41,CancellationToken.None)[0].Roots.Single();
            Near(atP.X,atP.Y,1e-6,"isobaric mass root");Near(atP.State.T,273.15,1e-3,"pressure inversion");
            Check(!Analysis.Sweep(new[]{"R32","R134A"},"TQ",273.15,0,false,41,CancellationToken.None)[0].Roots.Any(),"false positive");
            Check(RefpropNative.FreezeCheck("CO2.FLD",215,500).Contains("干冰"),"dry ice");
            Check(RefpropNative.FreezeCheck("CO2.FLD",250,500)=="","warm vapor");
            Check(RefpropNative.FreezeCheck("WATER.FLD",274,101.325).Contains("冻结"),"ice");
            Near(RefpropNative.MeltPressure("CO2.FLD",RefpropNative.SolidT("CO2.FLD",1000,false)),1000,.1,"melt inverse");
            var data=Analysis.Build(new DiagramInput{File="R407C.MIX",Envelope=true,Count=36},CancellationToken.None,msg=>{});
            Check(!data.Limit.Estimate&&data.Dropped==0,"envelope "+data.Notes);
            var c=data.Limit.Critical;
            var loop=data.Tracks[0].States.Concat(data.Tracks[1].States.AsEnumerable().Reverse().Skip(1)).ToArray();
            Check(loop.All(x=>x!=null)&&loop.Length>80&&loop.Contains(c),"saturation continuity");
            for(int i=1;i<loop.Length;i++){
                var a=loop[i-1];var b=loop[i];
                Check(a.D>b.D,"monotonic density");
                if(Math.Abs(b.D/c.D-1)<.3)
                    Check((a.D-b.D)/c.D<.015&&Math.Abs(a.P-b.P)/c.P<.015&&Math.Abs(a.T-b.T)<1,"critical arc");
            }
            Near(loop.Max(x=>x.T),data.Limit.MaxPointT,.03,"MaxT");
            Near(loop.Max(x=>x.P),data.Limit.MaxPointP,1,"MaxP");
            Console.WriteLine("Stage3 azeotrope x="+Number.Show(root.X)+" y="+Number.Show(root.Y)+" P="+Number.Show(root.State.P)+" kPa, solid and envelope OK");
        }
        static void Components(string dir)
        {
            foreach(var spec in new[]{new TubeInput(),new TubeInput{Pressure=350,Enthalpy=240,ExternalT=299.15},
                new TubeInput{File="R407C.MIX",Enthalpy=460}}){
                var r=new TubeExchangerSolver(spec).Run(CancellationToken.None);
                var wet=r.Nodes.Where(n=>n.State.TwoPhase).ToList();
                var gas=r.Nodes.Where(n=>n.State.Q>1).ToList();
                Check(wet.Count>4&&gas.Count>3&&wet.Average(n=>n.Htc)>1.5*gas.Average(n=>n.Htc),"heat transfer");
                Check(wet.All(n=>n.State.Surface>0&&n.State.Split.L.Viscosity>0&&n.State.Split.V.Conductivity>0),"phase transport");
                Check(r.Nodes.Count==spec.Cells+1&&r.Nodes.Zip(r.Nodes.Skip(1),(a,b)=>a.State.P>b.State.P).All(v=>v),"pressure");
                Check(r.Residual<1e-5&&r.UA>0&&r.MeanH>0&&r.Duty*(spec.ExternalT-r.Nodes[0].State.T)>0,"energy");
                Near(r.Nodes.Sum(n=>n.Accel+n.Friction),r.Drop,.001,"momentum");
                if(spec.File=="R407C.MIX")Check(wet.Any(n=>n.MassResistance>0),"Silver-Bell-Ghaly");
                Console.WriteLine("Stage3 "+spec.File+" Q="+Number.Show(r.Duty,7)+" dP="+Number.Show(r.Drop,7)+
                    " balance="+Number.Show(r.Residual,5)+" h2/hg="+Number.Show(wet.Average(n=>n.Htc)/gas.Average(n=>n.Htc),5));
            }
            var channel=new TubeInput{Tubes=80,Diameter=.002,Height=.001,Length=.5,Wall=.0002};
            var micro=new TubeExchangerSolver(channel).Run(CancellationToken.None);
            Check(micro.Drop>0&&micro.Residual<1e-5&&micro.Notes.Any(x=>x.Contains("水力直径")),"rectangular microchannels");
            var example=AhriCompressorMap.Example();
            var data=AhriCompressorMap.Parse(Files.Delimited(example.Text()));
            var model=new AhriCompressorMap(data);
            Check(model.R2.All(x=>x>.999)&&model.MaxPercent.All(x=>x<.5),"QR fit");
            Near(model.Coeff[0][0],.024,1e-10,"flow c0");Near(model.Coeff[1][7],-.002,1e-9,"power c7");
            var pred=model.Simulate("R134A.FLD",0,40,10,5,36,2900);
            Check(pred.DensityRatio>1&&pred.Isentropic>0&&pred.Isentropic<1&&pred.Volumetric>0&&pred.Volumetric<1,"efficiency");
            bool rejected=false;
            try{new AhriCompressorMap(Enumerable.Repeat(data.First(),10).ToList());}catch(ArgumentException){rejected=true;}
            Check(rejected,"rank deficient");
            foreach(string ext in new[]{".xlsx",".csv"}){
                string input=Path.Combine(dir,"stage3-map"+ext),output=Path.Combine(dir,"stage3-coeff"+ext);
                Files.Export(input,example);
                var reload=new AhriCompressorMap(AhriCompressorMap.Parse(Files.Import(input,null)));
                Files.Export(output,reload.Coefficients());Check(Files.Import(output,null).Count==11,"coefficient export");
            }
            Console.WriteLine("Stage3 AHRI QR R2="+Number.Show(model.R2.Min())+" max %="+Number.Show(model.MaxPercent.Max()));
        }
        static void Wait(QueryForm f)
        {
            var t=Stopwatch.StartNew();
            while(f.busy&&t.Elapsed.TotalSeconds<30){Application.DoEvents();Thread.Sleep(8);}
            Application.DoEvents();Check(!f.busy,"UI timeout");
        }
        static void Interface(string dir)
        {
            Preferences.PathName=Path.Combine(dir,"stage3-"+Guid.NewGuid().ToString("N")+".xml");
            using(var f=new QueryForm{ShowInTaskbar=false,Opacity=0}){
                f.Show();Application.DoEvents();f.Go(11);
                for(int i=0;i<3;i++){
                    f.SelectDesign(i);f.designRun.PerformClick();Wait(f);
                    Check(f.designGrid.RowCount>0&&f.designPlot.Lines.Count>0,"design "+i.ToString(Number.Inv));
                    Checks.Snap(f,"stage3-"+i.ToString(Number.Inv));
                    Files.Export(Path.Combine(dir,"stage3-results-"+i.ToString(Number.Inv)+".xlsx"),f.designGrid.Data);
                    if(i==0){
                        f.designSave.PerformClick();
                        var saved=Preferences.Read().Recipes.Single();
                        var item=f.FindFluid(saved.Name);
                        Check(item.Custom&&FluidSafety.For(item).Gwp<=750,"recipe persisted");
                        Near(FluidSafety.For(item).Gwp,f.ranking[0].Gwp,1e-7,"recipe GWP");
                    }
                    for(int j=1;j<f.designView.Items.Count;j++){
                        f.designView.SelectedIndex=j;Check(f.designPlot.Lines.Count>0,"view");Application.DoEvents();
                    }
                }
                f.fluid=f.FindFluid("R410A");f.Go(8);f.mode.SelectedIndex=3;f.flashA.Text="0";f.BuildEquilibrium();Wait(f);
                Check(f.sweep[0].Roots.Count>0&&f.vleChart.Lines.Any(l=>l.Marked),"Pxy marker");
                f.xy.Checked=true;
                Check(f.vleChart.Lines.Any(l=>l.Points.Any(p=>p.Label!=null&&p.Label.Contains("共沸"))),"xy marker");
                Checks.Snap(f,"stage3-xy");
                f.fluid=f.FindFluid("CO2");f.Go(8);f.mode.SelectedIndex=1;
                f.BuildEquilibrium();Wait(f);
                var melt=f.phasePanel.Controls.OfType<CheckBox>().Single(x=>x.Text=="叠加熔化线");
                melt.Checked=true;
                Check(f.vleChart.Lines.Any(l=>l.Title=="固液熔化线"),"interactive melt on");
                melt.Checked=false;Check(!f.vleChart.Lines.Any(l=>l.Title=="固液熔化线"),"interactive melt off");
                melt.Checked=true;
                Check(f.vleChart.Lines.Any(l=>l.Title=="固液熔化线"&&l.Points.Count>4),"melt overlay");
                f.mode.SelectedIndex=0;f.flashPair.SelectedIndex=0;f.flashA.Text="-58";f.flashB.Text="500";f.BuildEquilibrium();
                Check(f.phasePanel.Controls.OfType<Label>().Any(l=>l.Text.Contains("干冰")),"freeze notice");
                f.Go(9);Wait(f);
                f.cycleFluid=f.FindFluid("CO2");
                f.LoadCycle(new CycleSpec{Code="CO2",Low=-55.5,High=12,SH=5,SC=3});
                f.BuildCycle();Wait(f);
                Check(f.cycle!=null&&f.cycle.Notes.Any(s=>s.Contains("干冰")),"CO2 valve freeze notice");
                f.Close();
            }
            Console.WriteLine("Stage3 design panels, recipe persistence, charts and warnings OK");
        }
        internal static void Run(string dir)
        {
            Safety();Optimize();Phase();Components(dir);
            bool old=Control.CheckForIllegalCrossThreadCalls;
            try{Control.CheckForIllegalCrossThreadCalls=true;Interface(dir);}
            finally{Control.CheckForIllegalCrossThreadCalls=old;}
        }
    }
}
