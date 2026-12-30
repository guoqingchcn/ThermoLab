using System;
using System.IO;
using System.Reflection;
using System.Collections;
using System.Linq;
using System.Drawing;
using System.Diagnostics;
using System.IO.Compression;
using System.Windows.Forms;
using System.Threading;
using System.Security.Cryptography;
using System.Web.Script.Serialization;
using System.Collections.Generic;
using Row=System.Collections.Generic.Dictionary<string,object>;

namespace RefpropQuery
{
    internal static class V9Checks
    {
        static readonly string Lab=Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,".."));
        static readonly string Fem=Path.GetFullPath(Path.Combine(Lab,@"..\ComsolVerification"));
        static void Require(bool ok,string what){
            if(!ok)throw new InvalidOperationException("V9 "+what);
        }
        // Verify the additional archived user settings separately from the
        // immutable build manifest. Never load them as current preferences.
        internal static HashSet<string> Inventory(string root){
            var paths=new HashSet<string>(Directory.GetFiles(root,"*",SearchOption.AllDirectories),StringComparer.OrdinalIgnoreCase);
            var manifest=File.ReadAllLines(Path.Combine(Lab,"legacy_runtime.sha256"));
            Require(manifest.Length==1,"archived runtime inventory");
            foreach(string line in manifest){
                string name=line.Substring(65);
                Require(name==@"ThermoLab7\bin\ThermoLab.settings.xml","archive runtime name");
                if(Path.GetFileName(root)!=name.Split('\\')[0])continue;
                string path=Path.Combine(Path.GetDirectoryName(root),name);
                Require(paths.Remove(path),name);
                using(var hash=SHA256.Create())
                using(var file=File.OpenRead(path))
                    Require(BitConverter.ToString(hash.ComputeHash(file)).Replace("-","")==line.Substring(0,64),name);
                Console.WriteLine("Verified runtime SHA-256 "+name);
            }
            return paths;
        }
        internal static void Baseline(string name,string manifest,int count){
            string root=Path.GetFullPath(Path.Combine(Lab,"..","..","旧版",name));
            var lines=File.ReadAllLines(Path.Combine(Lab,manifest));
            var paths=Inventory(root);
            Require(paths.Count==count&&lines.Length==count,name+" file count");
            using(var hash=SHA256.Create()){
                foreach(var line in lines){
                    string path=Path.Combine(root,line.Substring(64).TrimStart());
                    Require(paths.Remove(path),path);
                    using(var file=File.OpenRead(path))Require(BitConverter.ToString(hash.ComputeHash(file)).Replace("-","")==line.Substring(0,64),path);
                }
            }
            Console.WriteLine("{0} SHA-256 {1}/{1}",name,count);
        }
        static string Entry(ZipArchive zip,string name){
            using(var reader=new StreamReader(zip.GetEntry(name).Open()))return reader.ReadToEnd();
        }
        static double Read(object o){return Convert.ToDouble(o,Number.Inv);}
        static double Error(double actual,double expected){return Math.Abs(actual/expected-1);}
        // Load only the immutable assembly bytes. No historical app startup, settings or build.
        static void Legacy(TubeInput input,TubeResult result){
            const BindingFlags flags=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
            foreach(string legacy in new[]{"ThermoLab7","ThermoLab8"}){
                var asm=Assembly.Load(File.ReadAllBytes(Path.Combine(Lab,"..","..","旧版",legacy,"bin",legacy+".exe")));
                var type=asm.GetType("RefpropQuery.TubeInput",true);
                object original=Activator.CreateInstance(type,true);
                foreach(var field in type.GetFields(flags)){
                    var source=typeof(TubeInput).GetField(field.Name,flags);
                    Require(source!=null,"unknown legacy field "+field.Name);
                    field.SetValue(original,source.GetValue(input));
                }
                var solver=asm.GetType("RefpropQuery.TubeExchangerSolver",true);
                object instance=Activator.CreateInstance(solver,flags,null,new[]{original},Number.Inv);
                object value=solver.GetMethod("Run",flags).Invoke(instance,new object[]{CancellationToken.None});
                Func<object,string,object> get=(o,key)=>o.GetType().GetField(key,flags).GetValue(o);
                Action<object,object,string> same=(a,b,k)=>Require(
                    BitConverter.DoubleToInt64Bits((double)get(a,k))==BitConverter.DoubleToInt64Bits((double)get(b,k)),legacy+" bitwise "+k);
                foreach(string k in new[]{"Duty","Drop","UA","MeanH","Residual"})
                    same(value,k=="Residual"?new TubeResult{Residual=result.RawResidual}:result,k);
                Require(result.Residual<1e-6,"temperature increment balance");
                var nodes=(IList)get(value,"Nodes");
                Require(nodes.Count==result.Nodes.Count,legacy+" node count");
                for(int j=0;j<nodes.Count;j++){
                    foreach(string k in new[]{"HeatKW","MassFlux","Z","Outer","Wall","Htc","Gradient","Accel","Friction","MassResistance"})
                        same(nodes[j],result.Nodes[j],k);
                    foreach(var field in typeof(StatePoint).GetFields(flags).Where(f=>f.FieldType==typeof(double)))
                        same(get(nodes[j],"State"),result.Nodes[j].State,field.Name);
                }
                Console.WriteLine("{0} round tube bitwise equal across {1} stations",legacy,nodes.Count);
            }
        }
        static void MixedBranches(){
            var spec=new TubeInput{Orientation=1};
            var solver=new TubeExchangerSolver(spec);
            var method=typeof(TubeExchangerSolver).GetMethod("Mixed",BindingFlags.Instance|BindingFlags.NonPublic);
            var node=new TubeNode{Richardson=.3,RhoWallRatio=1.5,BuoyancyBo=Math.Sqrt(1.5e-5*2e-4)};
            Func<bool,double[]> calculate=lam=>{
                var args=new object[]{node,lam,1e7,1.0};
                double nu=(double)method.Invoke(solver,args);
                return new[]{nu,(double)args[3]};
            };
            var ratios=calculate(false);
            Require(node.Aiding&&node.Deterioration&&ratios[0]<1&&ratios[1]>1,"aiding turbulent dip");
            spec.Orientation=2;
            ratios=calculate(false);
            Require(!node.Aiding&&ratios[0]>1&&ratios[1]<1,"opposing turbulent mixing");
            node.RhoWallRatio=.7;
            ratios=calculate(true);
            Require(node.Aiding&&ratios[0]>1&&ratios[1]>1,"upward heating");
            spec.Orientation=0;
            ratios=calculate(false);
            Require(ratios[0]>1&&ratios[1]==1,"horizontal circulation");
            spec.ZeroGravity=true;
            ratios=calculate(false);
            Require(ratios[0]==1&&ratios[1]==1,"no gravity");
            Console.WriteLine("Mixed convection branch tests OK (unit inputs)");
        }
        static void Physics(){
            MixedBranches();
            var js=new JavaScriptSerializer{MaxJsonLength=int.MaxValue};
            string folder=Path.Combine(Fem,"results");
            var tabs=((object[])js.DeserializeObject(File.ReadAllText(Path.Combine(folder,"report.json")))).Cast<Row>().ToArray();
            Func<string,object[][]> rows=name=>((object[])tabs.Single(t=>(string)t["name"]==name)["rows"]).Cast<object[]>().ToArray();
            var evidence=(Row)js.DeserializeObject(File.ReadAllText(Path.Combine(folder,"evidence.json")));
            var ids=((object[])evidence["cases"]).Cast<Row>().ToDictionary(a=>(string)a["case"],a=>(string)a["run_id"]);
            var cases=rows("工况");
            Require(cases.Length==8&&ids.Values.Distinct().Count()==8&&Directory.GetFiles(Path.Combine(Fem,"mph"),"*.mph").Length==8,"7 groups + zero gravity");
            Require((string)rows("判定").Single()[0]=="PASS","FEM validation");
            foreach(string ext in new[]{".svg",".png"})
                Require(new FileInfo(Path.Combine(folder,"fields","Case7_profiles"+ext)).Length>1024,"Case7 profiles");
            var verified=(Row)evidence["sha256"];
            using(var hash=SHA256.Create()){
                foreach(var pair in verified){
                    using(var stream=File.OpenRead(Path.Combine(Fem,pair.Key))){
                        var actual=BitConverter.ToString(hash.ComputeHash(stream)).Replace("-","");
                        Require(actual.Equals((string)pair.Value,StringComparison.OrdinalIgnoreCase),"evidence "+pair.Key);
                    }
                }
            }
            Console.WriteLine("Verified {0} FEM evidence hashes",verified.Count);
            var changes=((object[])evidence["case3_delta_pct"]).Select(Read).ToArray();
            Require(changes.Length==3&&changes.All(v=>v>=0&&v<.05),"Case3 kernel regression");
            double dq=0,dp=0,fq=0,fp=0;
            foreach(var spec in cases){
                string key=(string)spec[0];
                bool turb=key=="Case1_Turbulent"||key.StartsWith("Case6");
                int i=key=="Case1_Uniform"?5:key=="Case1_Turbulent"?4:key=="Case7_ZeroGravity"?8:key[4]-'0';
                using(var zip=ZipFile.OpenRead(Path.Combine(Fem,"mph",key+".mph"))){
                    var modules=Entry(zip,"usedlicenses.txt").Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
                    Require(turb?modules.Contains("COMSOL")&&modules.All(x=>x=="COMSOL"||x=="CFD"):modules.SequenceEqual(new[]{"COMSOL"}),key+" license");
                    string xml=Entry(zip,"dmodel.xml");
                    Require(xml.Contains(ids[key])&&zip.GetEntry("solutionstatic1.mphbin").Length>1024,key+" run_id");
                    Require(xml.Contains("VolumeForce")== (i==7),key+" force");
                }
                foreach(var ext in new[]{".svg",".png",".csv"})
                    Require(new FileInfo(Path.Combine(folder,"fields",key+ext)).Length>1024,key+ext);
                if(i>=7)Require(File.ReadAllLines(Path.Combine(folder,"fields",key+"_radial.csv")).Length==196,key+" radial profiles");
                var mesh=rows("守恒与网格").Where(a=>(string)a[0]==key).ToArray();
                var fine=mesh[1];
                Require(mesh.Length==2&&mesh.All(a=>Read(a[6])<.2&&Read(a[9])<.5)&&Read(fine[2])>2*Read(mesh[0][2])&&Read(fine[11])<1.5&&Read(fine[12])<1.5,key+" FEM gates");
                var csv=File.ReadAllLines(Path.Combine(folder,"case"+i+"_comsol.csv")).Skip(1).Select(line=>line.Split(',')).ToArray();
                double q=Read(fine[8]),p=Read(fine[10]);
                Require(csv.Length==202&&csv.Skip(101).All(a=>a[0]=="1"&&Error(Read(a[10]),q)<1e-10)&&Error(Read(csv[101][8])-Read(csv[201][8]),p)<1e-9,key+" CSV");
                var s=new TubeInput{File=(string)spec[1],Pressure=Read(spec[2])/1000,Diameter=Read(spec[4]),Height=Read(spec[5]),Wall=Read(spec[6]),
                    Length=Read(spec[7]),Metal=Read(spec[8]),ExternalH=Read(spec[9]),ExternalT=Read(spec[10]),Flow=Read(spec[11]),Roughness=0,Tubes=1,Cells=64,ExternalFlow=100000};
                s.Enthalpy=RefpropNative.Query(s.File,"TP",i==3?298.15:s.File=="CO2.FLD"?328.15:318.15,s.Pressure).H;
                var before=new TubeExchangerSolver(s).Run(CancellationToken.None);
                if(i==2||i==4)lock(RefpropNative.Gate){Legacy(s,before);}
                s.SupercriticalStratification=s.File=="CO2.FLD";s.Orientation=i>=7?1:0;s.ZeroGravity=i==8;
                var after=new TubeExchangerSolver(s).Run(CancellationToken.None);
                double heat=-1000*after.Duty,drop=1000*after.ReducedDrop,eq=Error(heat,q),ep=Error(drop,p);
                Console.WriteLine("{0} FEM {1:G9} W {2:G9} Pa 1D {3:G9} W {4:G9} Pa errors {5:P4} {6:P4}",key,q,p,heat,drop,eq,ep);
                if(i==3){
                    Console.WriteLine("Case3 raw={0:G12} compensated={1:G12} outer={2:G12}",after.RawResidual,after.Residual,after.OuterResidual);
                    Require(after.Residual<1e-6&&after.OuterResidual<1e-10,"case3 energy");
                    double ti=after.Nodes[0].State.T,to=after.Outlet.T;
                    double rt=(ti-to)/(heat*Math.Log((ti-s.ExternalT)/(to-s.ExternalT)));
                    Require(eq<.01&&Error(rt,Read(rows("对标结果").Single(a=>(string)a[0]==key&&(string)a[1]=="COMSOL")[8]))<.011,"Case3 Q/R");
                }
                if(s.SupercriticalStratification){
                    foreach(var n in after.Nodes){
                        var b=n.State;
                        var w=RefpropNative.Query(s.File,"TP",n.PropertyTemperature,b.P);
                        double dT=w.T-b.T;
                        double ratio=Math.Abs(dT)>1e-4?(w.H-b.H)/dT/b.Cp:1;
                        double re=n.MassFlux*s.Diameter*1e6/b.Viscosity;
                        double pr=b.Cp*b.Viscosity*.001/b.Conductivity;
                        double ri=9.80665*Math.Abs(w.D-b.D)*b.D*s.Diameter/(n.MassFlux*n.MassFlux);
                        Require(Math.Abs(n.PropertyTemperature-n.Wall)<1.1e-7&&Error(n.CpBarRatio,ratio)<1e-8&&
                            Error(n.RhoWallRatio,w.D/b.D)<1e-9&&Error(n.WallDensity,w.D)<1e-9&&
                            Math.Abs(n.Richardson-ri)<1e-9&&Math.Abs(n.BuoyancyBo-ri/Math.Pow(re,.7)/Math.Sqrt(pr))<1e-11,
                            key+" wall and buoyancy diagnostics");
                    }
                }
                if(i==2)Require(eq<.03&&ep<.05&&Math.Abs(after.Nodes[0].Tpc-313.16)<.05,"Case2 Q/P/peak");
                if(i==6){
                    double outlet=Read(csv[201][7]);
                    Require(Math.Abs(s.Length-.4)<1e-10&&Math.Abs(Read(spec[12])-18000)<1&&outlet<after.Nodes[0].Tpc&&after.Nodes[0].Tpc<Read(spec[3]),"Case6 crossing");
                    Console.WriteLine("Case6 0.40 m FEM outlet {0:F4} K, target 303-308 K: {1}",outlet,outlet>=303&&outlet<=308?"met":"unmet");
                }
                if(i==6)Require(eq<.08&&ep<.08&&eq<.9*Error(-1000*before.Duty,q)&&ep<.9*Error(1000*before.Drop,p),"Case6 improvement");
                if(i==7){
                    dq=heat;dp=drop;fq=q;fp=p;
                    var first=after.Nodes[0];
                    Console.WriteLine("Bo wall={0:G12} integral={1:G12} effective={2:G12}",first.BuoyancyBo,first.IntegralBo,first.EffectiveBo);
                    Require(first.IntegralBo>0&&first.IntegralBo<first.BuoyancyBo&&first.EffectiveBo==first.IntegralBo,"Bo integral");
                    double ri=after.Nodes.Max(a=>a.Richardson);
                    double femRi=csv.Skip(101).Max(row=>{
                        var bulk=RefpropNative.Query(s.File,"TP",Read(row[7]),s.Pressure);
                        var wall=RefpropNative.Query(s.File,"TP",Read(row[9]),s.Pressure);
                        double flux=Read(row[4])/(Math.PI*s.Diameter*s.Diameter/4);
                        return 9.80665*Math.Abs(wall.D-bulk.D)*bulk.D*s.Diameter/(flux*flux);
                    });
                    Console.WriteLine("Case7 max Ri FEM={0:G7} 1D={1:G7}",femRi,ri);
                    Require(femRi>=.15&&femRi<=1.2,"Case7 FEM Ri");
                    Require(ri>=.15&&ri<=1.2&&after.Notes.Any(a=>a.Contains("Ri_max")&&a.Contains("顺浮升力")),key+" risk");
                    s.Orientation=2;
                    var up=new TubeExchangerSolver(s).Run(CancellationToken.None);
                    Require(up.Notes.Any(a=>a.Contains("逆浮升力"))&&up.Drop>after.Drop,"upward sign");
                }
                if(i>=7)Require(ep<.05&&eq<.02&&Math.Abs(drop-p)<1,"gravity magnitude");
                if(i==8)Require(after.Nodes.All(node=>node.EffectiveBo==0),"zero Bo");
                if(i==8)Require(Math.Abs((dq-heat)-(fq-q))<.04&&Math.Abs((dp-drop)-(fp-p))<1,"gravity increments");
                if(i==8)Require((dq-heat)*(fq-q)>0&&(dp-drop)*(fp-p)>0,"gravity pair direction");
            }
        }
        static void Wait(QueryForm f){
            var sw=Stopwatch.StartNew();
            do{Application.DoEvents();Thread.Sleep(10);}while(f.busy&&sw.Elapsed.TotalSeconds<120);
            Require(!f.busy,"UI timeout");
        }
        static void Layout(Control parent,string path,List<string> issues){
            if(!(parent is Form||parent is Panel||parent is GroupBox||parent is UserControl))return;
            var children=parent.Controls.Cast<Control>().Where(c=>c.Visible).ToArray();
            var box=parent.ClientRectangle;
            if(parent is ScrollableControl&&((ScrollableControl)parent).AutoScroll)box=parent.DisplayRectangle;
            foreach(var a in children){
                string label=a.GetType().Name+" "+a.Text.Split('\n')[0]+" "+a.Bounds;
                if(!box.Contains(a.Bounds))issues.Add(path+" bounds "+box+" "+label);
                foreach(var b in children.TakeWhile(c=>c!=a))
                    if(a.Bounds.IntersectsWith(b.Bounds))issues.Add(path+" overlap "+label+" / "+b.Text+" "+b.Bounds);
                Layout(a,path+"/"+a.GetType().Name,issues);
            }
        }
        static void UI(string dir){
            var issues=new List<string>();
            using(var f=new QueryForm{Opacity=0,ShowInTaskbar=false}){
                f.Show();Wait(f);
                foreach(var size in new[]{new Size(1160,738),new Size(1040,618)}){
                    f.ClientSize=size;
                    for(int index=0;index<14;index++){
                        f.Go(index);Wait(f);
                        if(index==11){f.SelectDesign(1);Wait(f);f.tubeLayers.Select();Wait(f);}
                        Layout(f,size.Width+"/"+index,issues);
                    }
                }
                foreach(string issue in issues.Distinct())Console.WriteLine(issue);
                f.ClientSize=new Size(1160,738);f.Go(11);f.SelectDesign(1);f.VerticalExample();
                f.designRun.PerformClick();Wait(f);
                Require(f.tubeResult!=null&&f.tubeResult.Notes.Any(n=>n.Contains("Ri_max")),"UI tube");
                f.designView.SelectedIndex=4;Wait(f);
                f.tubeLayers.Parent.Select();((Panel)f.tubeLayers.Parent).ScrollControlIntoView(f.tubeLayers);
                f.designGrid.FirstDisplayedScrollingColumnIndex=14;
                Require(f.designPlot.Lines.Count==3&&f.designPlot.Lines.Last().Right,"dual axis");
                Checks.Snap(f,"v9-supercritical-buoyancy");
                string file=Path.Combine(dir,"v9-supercritical-buoyancy");
                f.ExportReport(file+".xlsx");f.ExportReport(file+".pdf");
                var data=Files.Import(file+".xlsx","分布参数换热器校核");
                Require(data.Count==66&&new[]{"ρ_w/ρ_b","cp_bar/cp_b","Ri (Gr/Re²)","Bo*"}.All(n=>data[0].Contains(n)),"XLSX columns");
                using(var zip=ZipFile.OpenRead(file+".xlsx"))Require(zip.Entries.Count(e=>e.FullName.EndsWith(".png"))>=5,"XLSX charts");
                string pdf=System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(file+".pdf"));
                Require(pdf.EndsWith("%%EOF\n")||pdf.TrimEnd().EndsWith("%%EOF"),"PDF EOF");
                Require(System.Text.RegularExpressions.Regex.Matches(pdf,@"/Subtype\s*/Image").Count>=9,"PDF tables/charts");
                foreach(string term in new[]{"ρ_w/ρ_b","cp_bar/cp_b","Ri (Gr/Re²)","Bo*","超临界分层与浮升力剖面"})
                    Require(pdf.Contains(BitConverter.ToString(System.Text.Encoding.BigEndianUnicode.GetBytes(term)).Replace("-","")),"PDF "+term);
                Require(issues.Count==0,"layout");
                Console.WriteLine("14 pages x 2 sizes, XLSX/PDF, dual axis OK");
            }
        }
        internal static void Run(string dir){
            var prefs=Preferences.PathName;var state=RefpropNative.ReferenceState;
            try{
                Preferences.PathName=Path.Combine(dir,"v9-preferences.xml");RefpropNative.ReferenceState="DEF";
                UI(dir);
                V8Checks.Baseline();
                Baseline("ThermoLab7","baseline.sha256",425);
                Baseline("ThermoLab8","baseline_v8.sha256",420);
                Physics();
                int me=Process.GetCurrentProcess().Id;
                foreach(var p in Process.GetProcesses())using(p){
                    if(p.Id!=me)Require(!System.Text.RegularExpressions.Regex.IsMatch(p.ProcessName,@"^(ThermoLab|Checks|comsol)",System.Text.RegularExpressions.RegexOptions.IgnoreCase),"process "+p.ProcessName);
                }
            }finally{Preferences.PathName=prefs;RefpropNative.ReferenceState=state;}
        }
    }
}
