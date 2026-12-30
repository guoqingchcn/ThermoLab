using System;
using System.Linq;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using System.Diagnostics;
using System.Xml.Linq;
using System.Drawing;

namespace RefpropQuery
{
    internal static class CycleChecks
    {
        static void Check(bool ok,string name){if(!ok)throw new Exception("V5 "+name);}
        static void Near(double a,double b,string name,double tol=1e-5){Check(Math.Abs(a-b)<tol,name+"  "+a+" / "+b);}
        static void Wait(QueryForm f){
            var w=Stopwatch.StartNew();
            while(f.busy&&w.Elapsed.TotalSeconds<150){Application.DoEvents();Thread.Sleep(8);}
            Application.DoEvents();
            Check(!f.busy,"timeout");
            Console.WriteLine(f.Controls.OfType<Label>().Last().Text);
        }
        static void Verify(CycleResult c){
            var s=c.Spec;
            Near(c.A.P+s.DropE,c.D.P,"evaporator dP");
            Near(c.B.P-s.DropC,c.C.P,"condenser dP");
            Near(c.A.T-c.Dew.T,s.SH,"superheat");
            Near(c.Bubble.T-c.C.T,s.SC,"subcooling");
            Near(c.A.S,c.Ideal.S,"isentropic");
            Near((c.Ideal.H-c.A.H)/(c.B.H-c.A.H),s.Isen/100,"eta");
            Near(c.D.H,c.C.H,"throttle",.0001);
            Near(c.Electric*s.Drive/100,c.Work,"drive");
            Near(c.Residual,0,"balance");
            Near(c.Cold+c.Work,c.Heat,"power");
            Near(c.Heat,(c.Cond.Out-s.Sink)*s.CC,"hot stream");
            Near(c.Cold,(s.Source-c.Evap.Out)*s.CE,"cold stream");
            Near(c.COP,c.Cold/(s.Aux+c.Electric),"cop");
            foreach(var x in new[]{c.Evap,c.Cond}){
                Near(x.Gas+x.Liquid+x.Latent,x.Duty,"three zones");
                Check(x.Latent>0&&x.Gas>=0&&x.Liquid>=0,"zone signs");
                if(x.Pinch>0)Check(x.UA>0,"conductance");
            }
        }
        static void Print(CycleResult c){
            Console.WriteLine("V5 "+c.Spec.Code+"   "+string.Join("  ",c.Values().Select(v=>Number.Show(v,8))));
            Console.WriteLine("ΔHvalve="+(c.D.H-c.C.H)+" kJ/kg  ΔQ="+c.Residual+" kW   UAe="+c.Evap.UA+" UAc="+c.Cond.UA+" match="+c.MatchError);
            foreach(var a in new[]{c.A,c.B,c.C,c.D})Console.WriteLine("T="+a.T+" K  P="+a.P+" kPa  h="+a.H+" kJ/kg  s="+a.S);
        }
        internal static void Run(string dir){
            var solver=new CycleSolver("R134A.FLD",CancellationToken.None);
            var s=new CycleSpec();var r=solver.Run(s,true);
            Print(r);Verify(r);Check(r.Feasible&&r.Dome!=null,"baseline");
            Check(r.COP>2&&r.COP<6&&r.A.P>290&&r.A.P<300&&r.C.P>1010&&r.C.P<1025,"R134a reference limits");
            foreach(var pt in r.Paths[2])Near(pt.H,r.C.H,"valve path",.0001);
            foreach(var pt in r.Paths[0])Check(pt.Q>=1,"dry");
            var reverse=new[]{r.Cold,r.Heat,r.Flow,r.Displacement,r.Electric};
            for(int i=0;i<5;i++){
                var p=s.Copy();p.Mode=i;p.Target=reverse[i];
                var result=solver.Run(p,false);Verify(result);Near(result.Cold,10,"mode "+i);
            }
            var pset=new CycleSpec{Boundary=1,Low=r.A.P,High=r.C.P};
            Near(solver.Run(pset,false).COP,r.COP,"absolute pressure");
            var perfect=solver.Run(new CycleSpec{Isen=100,Drive=100,Aux=0,SC=0,SH=0},false);
            Verify(perfect);Near(perfect.HP-perfect.COP,1,"ideal");
            Near(perfect.Cond.Gas,(perfect.B.H-RefpropNative.Query("R134A.FLD","PQ",perfect.B.P,1).H)*perfect.Flow,"desuperheat");
            var drops=solver.Run(new CycleSpec{DropC=35,DropE=12},true);Verify(drops);Check(drops.COP<r.COP,"dP");
            var match=solver.Run(new CycleSpec{Boundary=2,Low=-2,High=42,UE=r.Evap.UA,UC=r.Cond.UA},true);
            Verify(match);Print(match);Near(match.COP,r.COP,"reverse UA",.001);Check(match.MatchError<.0001,"convergence");
            var coupled=solver.Run(new CycleSpec{Boundary=2,Mode=3,Target=100},true);
            Verify(coupled);Print(coupled);Check(coupled.MatchError<.0001,"coupled");
            var speed=solver.Sweep(coupled.Spec,5,1800,3400,5,msg=>{});
            Check(speed.All(t=>t.Result!=null&&t.Result.MatchError<.0001)&&speed[0].Result.Cold<speed[4].Result.Cold,"UA speed sweep");
            Files.Export(Path.Combine(dir,"V5-speed.xlsx"),CycleReport.Sweep(5,speed));
            bool rejected=false;
            try{CycleSolver.ValveCurve("20,100\n10,120");}catch(ArgumentException){rejected=true;}catch(Exception){rejected=true;}
            Check(rejected,"bad valve curve");
            var bad=solver.Run(new CycleSpec{Source=0},false);Check(!bad.Feasible&&double.IsNaN(bad.Evap.UA),"cross");
            foreach(var inv in new[]{new CycleSpec{High=-3},new CycleSpec{Isen=0},new CycleSpec{DropE=1000},new CycleSpec{High=140},new CycleSpec{SC=-1}}){
                bool failed=false;
                try{solver.Run(inv,false);}catch(Exception){failed=true;}
                Check(failed,"invalid test");
            }
            string mix=RefpropNative.Key(new[]{"R32","R125","R134A"},new[]{23d,25,52},true);
            foreach(string file in new[]{"R32.FLD","R410A.MIX","R407C.MIX",mix}){
                var c=new CycleSolver(file,CancellationToken.None).Run(new CycleSpec{Code=file,DropE=5,DropC=15},true);
                Verify(c);Print(c);
                if(file=="R407C.MIX")Files.Export(Path.Combine(dir,"R407C.xlsx"),CycleReport.Performance(c));
            }
            Console.WriteLine("V5 5 capacities, pressure and UA inversion, compressor speed, drops, mixed refrigerants, invalid inputs OK");
            Preferences.PathName=Path.Combine(dir,"v5-"+Guid.NewGuid().ToString("N")+".xml");
            var f=new QueryForm{ShowInTaskbar=false,Opacity=0};
            f.Show();Application.DoEvents();f.Go(9);Wait(f);
            Check(f.cycle!=null&&f.cycleFluid.Code=="R134A"&&f.fluid.Code=="WATER","cycle header");
            string[] names={"16-loop","17-performance","18-states","19-Ph","20-Ts","21-evap","22-cond","23-samples"};
            for(int i=0;i<names.Length;i++){
                f.cycleView.SelectedIndex=i;Checks.Snap(f,names[i]);
                if(i>=3&&i<=6){
                    string path=Path.Combine(dir,names[i]);
                    f.cyclePlot.Save(path+".pdf");f.cyclePlot.Save(path+".svg");XDocument.Load(path+".svg");
                }
            }
            f.cycleView.SelectedIndex=0;
            Checks.Modal=d=>{Checks.Snap(d,"24-input");d.Close();};
            f.cycleRight.Controls.OfType<Button>().First(b=>b.Text.StartsWith("部件参数")).PerformClick();
            Checks.Modal=d=>{
                d.Controls.OfType<TextBox>().Single().Text="10,100\r\n50,200\r\n90,300";
                d.Controls.OfType<Button>().Single(b=>b.Text=="应用标定").PerformClick();
            };
            f.cycleCenter.Controls.OfType<Button>().First(b=>b.Text=="阀门标定").PerformClick();
            Wait(f);Near(f.cycle.Opening,50+(f.cycle.Flow*3600-200)*.4,"valve interpolation");
            var valveCase=f.cycle.Spec.Copy();
            valveCase.Target=20;var outside=solver.Run(valveCase,true);
            Check(double.IsNaN(outside.Opening)&&outside.ValveNote.Contains("超出"),"no valve extrapolation");
            valveCase.Low=-1;outside=solver.Run(valveCase,true);
            Check(double.IsNaN(outside.Opening)&&outside.ValveNote.Contains("不符"),"valve boundary mismatch");
            f.capacityBox.SelectedIndex=5;f.BuildCycle();Wait(f);Near(f.cycle.Cold,10,"reverse valve");
            f.StartScan(16,10,90,5);Wait(f);
            Near(f.cycles[2].Result.Flow,200.0/3600,"opening scan");
            Check(f.cycles[4].Result.Cold>f.cycles[0].Result.Cold,"valve trend");
            Console.WriteLine("Valve calibration interpolation, range and condition restrictions OK");
            f.LoadCycle(new CycleSpec());f.BuildCycle();Wait(f);
            f.StartScan(0,-10,10,11);Wait(f);Check(f.cycles.Count==11,"scan");
            Check(f.cycles.First().Result.COP<f.cycles[5].Result.COP,"trend");Check(!f.cycles.Last().Result.Feasible,"cross");
            Checks.Snap(f,"25-sweep");
            f.cyclePlot.Save(Path.Combine(dir,"25-sweep.pdf"));
            f.cycleView.SelectedIndex=9;Checks.Snap(f,"26-sweep-data");
            var report=CycleReport.Full(f.cycle,f.cycleFluid,f.scanTable);
            foreach(string ext in new[]{".xlsx",".csv"}){
                string path=Path.Combine(dir,"V5-R134a"+ext);
                Files.Export(path,report);Check(Files.Import(path,null).Count==report.Rows.Count+1,"report "+ext);
            }
            f.cycleGrid.CurrentCell=f.cycleGrid[0,2];f.ApplyRow();Wait(f);Near(f.cycle.Spec.Low,-6,"selected row");
            f.ClientSize=new Size(1040,638);Checks.Snap(f,"27-small");
            f.boundaryBox.SelectedIndex=1;Check(f.cycle==null,"invalidation");
            f.BuildCycle();Wait(f);Near(f.cycle.Dew.T-273.15,-6,"convert");
            f.StartScan(14,150,300,80);f.BuildCycle();Wait(f);Check(f.cycles==null,"cancel");
            f.Go(0);Check(f.fluid.Code=="WATER","preserve active fluid");f.Go(9);
            f.Close();
            var g=new QueryForm{ShowInTaskbar=false,Opacity=0};g.Show();Application.DoEvents();g.Go(9);Wait(g);
            Near(g.cycle.Dew.T-273.15,-6,"restart");
            g.Close();Console.WriteLine("V5 cycle form, plots, sweep, selected case, cancellation, report and persistence OK");
        }
    }
}
