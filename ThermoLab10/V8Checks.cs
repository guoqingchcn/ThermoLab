using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Row=System.Collections.Generic.Dictionary<string,object>;

namespace RefpropQuery
{
    internal static class V8Checks
    {
        static readonly string Root=Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,@"..\.."));
        static void Check(bool ok,string message){
            if(!ok)throw new InvalidOperationException("V8: "+message);
        }
        internal static void Baseline(){
            foreach(var branch in new[]{"ThermoLab6_Stage2","ThermoLab6_Stage3","ThermoLab6_Stage4","ThermoLab6_Stage5",
                "ThermoLab7_AchpPhysics","ThermoLab7_BenchAndSpline","ThermoLab7_NetworkAndPfd"}){
                Check(!Directory.Exists(Path.Combine(Root,"..","旧版",branch))&&File.Exists(Path.Combine(Root,"..","旧版","_archive",branch,"build.bat")),branch);
            }
            string folder=Path.Combine(Root,"..","旧版","ThermoLab7");
            var lines=File.ReadAllLines(Path.Combine(Root,"..","旧版","ThermoLab8","baseline.sha256"));
            Check(lines.Length>0&&V9Checks.Inventory(Path.GetFullPath(folder)).Count==lines.Length,"baseline file count");
            using(var hash=SHA256.Create()){
                foreach(string line in lines){
                    string name=line.Substring(65);
                    using(var input=File.OpenRead(Path.Combine(folder,name)))
                        Check(BitConverter.ToString(hash.ComputeHash(input)).Replace("-","")==line.Substring(0,64),name);
                }
            }
            Console.WriteLine("Archive: 7 branches; ThermoLab7 SHA256 unchanged: {0} files",lines.Length);
        }
        static TubeInput Case(bool co2){
            var spec=new TubeInput{File=co2?"CO2.FLD":"R134A.FLD",Tubes=1,Cells=64,Pressure=co2?9000:400,
                Diameter=co2 ? .0006 : .0016,Height=co2?0:.0008,Wall=co2 ? .0003 : .0002,Metal=co2?16.2:385,
                Length=co2 ? .18 : .15,ExternalFlow=100000,ExternalH=co2?800:12,ExternalT=co2?298.15:318.15,Roughness=0};
            var inlet=RefpropNative.Query(spec.File,"TP",co2?328.15:298.15,spec.Pressure);
            double area=co2?Math.PI*spec.Diameter*spec.Diameter/4:spec.Diameter*spec.Height;
            double diameter=co2?spec.Diameter:2*area/(spec.Diameter+spec.Height);
            spec.Flow=(co2?1300:900)*area*inlet.Viscosity*1e-6/diameter;
            spec.Enthalpy=inlet.H;
            return spec;
        }
        static double Reference(Row[] tables,string table,string name,string model,string field){
            var sheet=tables.Single(item=>(string)item["name"]==table);
            var row=((object[])sheet["rows"]).Cast<object[]>().Single(values=>(string)values[0]==name&&(string)values[1]==model);
            return Convert.ToDouble(row[Array.IndexOf((object[])sheet["header"],field)],Number.Inv);
        }
        static void Physics(){
            BenchmarkChecks.CheckRoundTubes();
            var rect=Case(false);
            var result=new TubeExchangerSolver(rect).Run(CancellationToken.None);
            var first=result.Nodes[0];
            double dh=2*rect.Diameter*rect.Height/(rect.Diameter+rect.Height);
            double reynolds=first.MassFlux*dh*1e6/first.State.Viscosity;
            double po=first.Friction*1000*rect.Cells/rect.Length*2*dh*first.State.D*reynolds/(first.MassFlux*first.MassFlux);
            double nu=first.Htc*dh/first.State.Conductivity;
            Check(Math.Abs(po-62.2293)<1e-6&&Math.Abs(nu-3.388736875)<1e-8,"rectangular Po / Nu");
            var co2=Case(true);
            Check(!co2.EntranceAndViscosity,"correction must be opt-in");
            var before=new TubeExchangerSolver(co2).Run(CancellationToken.None);
            co2.EntranceAndViscosity=true;
            var after=new TubeExchangerSolver(co2).Run(CancellationToken.None);
            string path=Path.Combine(Root,"ComsolVerification","results","report.json");
            double heat=1.98492577648055,drop=65.6645014311042;
            if(File.Exists(path)){
                var tables=(new JavaScriptSerializer().DeserializeObject(File.ReadAllText(path)) as object[]).Cast<Row>().ToArray();
                const string micro="Case3_3DMicrochannel",super="Case2_SupercriticalCO2";
                heat=Reference(tables,"守恒与网格",super,"加密","外壁 W");
                drop=Reference(tables,"守恒与网格",super,"加密","压降 Pa");
                double duty=-result.Duty*1000,initial=first.State.T,final=result.Outlet.T;
                double resistance=(initial-final)/(Math.Log((initial-rect.ExternalT)/(final-rect.ExternalT))*duty);
                double errR=Math.Abs(resistance/Reference(tables,"对标结果",micro,"COMSOL","热阻 K/W")-1);
                double errQ=Math.Abs(duty/Reference(tables,"守恒与网格",micro,"加密","外壁 W")-1);
                Console.WriteLine("Case3 Po={0:F6}, Nu={1:F8}, R={2:F6} K/W ({3:P5}), Q={4:F9} W ({5:P5})",po,nu,resistance,errR,duty,errQ);
                Check(errR<.011&&errQ<.01,"Case3 COMSOL tolerance");
            }else Console.WriteLine("No report.json: Case3 FEM comparison skipped; Case2 frozen FEM values");
            double oldQ=Math.Abs(-before.Duty*1000/heat-1),newQ=Math.Abs(-after.Duty*1000/heat-1);
            double oldP=Math.Abs(before.Drop*1000/drop-1),newP=Math.Abs(after.Drop*1000/drop-1);
            Console.WriteLine("Case2 Q={0:F7} W, dP={1:F6} Pa, Q error {2:P5} -> {3:P5}, dP error {4:P5} -> {5:P5}",
                -after.Duty*1000,after.Drop*1000,oldQ,newQ,oldP,newP);
            Check(newQ<.9*oldQ&&newP<.9*oldP,"Case2 improvement");
        }
        static void Wait(QueryForm form){
            var watch=Stopwatch.StartNew();
            do{Application.DoEvents();Thread.Sleep(10);}while(form.busy&&watch.Elapsed.TotalSeconds<60);
            Check(!form.busy,"timeout");
            form.Refresh();Application.DoEvents();
        }
        static void Disjoint(Control parent){
            var items=parent.Controls.Cast<Control>().Where(control=>control.Visible).ToList();
            foreach(var item in items){
                Check(parent.ClientRectangle.Contains(item.Bounds),"bounds "+item.Text+item.Bounds);
                Check(!items.Any(other=>other!=item&&other.Bounds.IntersectsWith(item.Bounds)),"collision "+item.Text+item.Bounds);
            }
        }
        // Reflection order may change after a GC. Only object keys are unordered.
        // Preserve array order and all primitive values, including exact round-trip doubles.
        static object Ordered(object value){
            if(value==null||value is string||value.GetType().IsPrimitive)return value;
            var sequence=value as System.Collections.IEnumerable;
            if(sequence!=null)return sequence.Cast<object>().Select(Ordered).ToArray();
            var map=new System.Collections.Generic.SortedDictionary<string,object>(StringComparer.Ordinal);
            const System.Reflection.BindingFlags flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.Public;
            foreach(var field in value.GetType().GetFields(flags))map.Add(field.Name,Ordered(field.GetValue(value)));
            foreach(var property in value.GetType().GetProperties(flags))
                if(property.CanRead&&property.GetIndexParameters().Length==0)map.Add(property.Name,Ordered(property.GetValue(value,null)));
            return map;
        }
        static string Json(FlowsheetNetwork model){return new JavaScriptSerializer().Serialize(Ordered(model));}
        internal static void StressUndo(string dir){
            RefpropNative.ReferenceState="DEF";
            using(var form=new QueryForm{ShowInTaskbar=false,Opacity=0})Designer(form,dir,100);
        }
        static void Match(string dir,string stage,string expected,FlowsheetNetwork actual,QueryForm form){
            string current=Json(actual);
            if(current==expected)return;
            int i=0;while(i<Math.Min(current.Length,expected.Length)&&current[i]==expected[i])i++;
            Console.WriteLine("{0} mismatch at {1}, {2}, busy={3}",stage,i,form.netSummary.Text,form.busy);
            File.WriteAllText(Path.Combine(dir,"undo-before.json"),expected);
            File.WriteAllText(Path.Combine(dir,"undo-after.json"),current);
            File.WriteAllText(Path.Combine(dir,"undo-draft.json"),Json(form.netDraft));
            Check(false,stage);
        }
        static void Designer(QueryForm form,string dir,int repeats=0){
            form.ClientSize=new Size(1160,738);form.Show();Wait(form);form.Go(13);Wait(form);
            var canvas=form.networkCanvas;
            Action<string> click=title=>form.toolShelf.Controls.OfType<Button>().Single(button=>button.Text==title).PerformClick();
            click("清空画布");Wait(form);
            Check(form.netDraft.Streams.Length==0&&form.netDraft.Units.Count==0,"empty sheet");
            var kinds=new[]{0,1,6,3,2,4,3,2,7};
            var centers=new[]{new Point(70,133),new Point(200,133),new Point(330,133),new Point(460,74),
                new Point(590,74),new Point(720,74),new Point(460,200),new Point(590,200),new Point(850,133)};
            for(int index=0;index<kinds.Length;index++){
                click("+ "+FlowsheetDesigner.Titles[kinds[index]]);
                canvas.DragBetween(centers[index],centers[index]);
                Check(form.netDraft.Units.Count==index+1,"place "+index);
            }
            Check(form.netSummary.Text.Contains("20 个端口"),form.netSummary.Text);
            canvas.DragBetween(canvas.PortAt(0,true,0),canvas.PortAt(0,false,0));
            canvas.DragBetween(canvas.PortAt(0,true,0),canvas.PortAt(1,true,0));
            Check(form.netDraft.Streams.Length==0,"invalid connections");
            int[,] links={{0,0,1,0},{1,0,2,0},{2,0,3,0},{3,0,4,0},{4,0,5,0},{5,0,8,0},
                {2,1,6,0},{6,0,7,0},{7,0,8,1},{8,0,0,0}};
            for(int index=0;index<10;index++){
                Action snap=null;
                if(index==8)snap=()=>Checks.Snap(form,"v8-designer-wiring");
                canvas.DragBetween(canvas.PortAt(links[index,0],true,links[index,1]),canvas.PortAt(links[index,2],false,links[index,3]),snap);
                Check(form.netDraft.Streams.Length==index+1,"wire "+index);
                if(index<9)Check(form.netSummary.Text.Contains((18-2*index)+" 个端口"),form.netSummary.Text);
            }
            Check(form.netSummary.Text.Contains("拓扑已闭合 · 欠定")&&form.netDraft.Equations==25,form.netSummary.Text);
            Check(form.netDraft.Streams.All(stream=>stream.P==0&&stream.Flow==0&&stream.H==0),"unexpected initial conditions");
            Action<string,int,double> anchor=(kind,index,value)=>{
                var next=form.netDraft.Copy();next.Anchor(kind,index,value);form.ApplyEdit(next);
                Check(form.netDraft.Equations==25+next.Anchors.Count,"DOF after "+kind);
            };
            anchor("BubbleC",1,40);anchor("DewC",4,2);anchor("DewC",8,-20);anchor("Heat",4,4);anchor("Heat",8,3);
            Check(form.netSummary.Text.Contains("自由度完备")&&form.netDraft.Equations==form.netDraft.Unknowns,form.netSummary.Text);
            var extra=form.netDraft.Copy();extra.Anchor("Flow",0,.06);
            Check(FlowsheetDesigner.Diagnose(extra).Contains("超定"),"overdetermined");
            form.netRun.PerformClick();Wait(form);
            var solved=form.network;
            Check(solved!=null&&solved.Norm<1e-10&&Math.Abs(solved.EnergyResidual)<1e-6&&Math.Abs(solved.ExergyResidual)<1e-5,form.netSummary.Text);
            Console.WriteLine("Free topology: 30x30, norm={0:G6}, energy={1:G6}, exergy={2:G6} kW, COP={3:G10}",
                solved.Norm,solved.EnergyResidual,solved.ExergyResidual,solved.COP);
            var moved=new Point(615,177);
            canvas.DragBetween(centers[7],moved);
            Check(form.netDraft.Units[7].PosX==moved.X&&form.netDraft.Units[7].PosY==moved.Y,"move");
            var saved=Json(solved);
            var changed=solved.Copy();
            Check(Json(changed)==saved,"snapshot copy");
            changed.Streams[0].H=BitConverter.Int64BitsToDouble(BitConverter.DoubleToInt64Bits(changed.Streams[0].H)+1);
            Check(Json(changed)!=saved,"one-bit enthalpy change detected");
            changed=solved.Copy();Array.Reverse(changed.Units[2].Out);
            Check(Json(changed)!=saved,"port order change detected");
            changed=solved.Copy();changed.Units[7].PosX+=1;
            Check(Json(changed)!=saved,"position change detected");
            string path=Path.Combine(dir,"v8-designer.tlab");
            form.CaptureProject().Save(path);click("清空画布");
            form.RestoreProject(LabProject.Open(path));Wait(form);
            Match(dir,"roundtrip",saved,form.network,form);
            Check(form.network!=null&&Json(form.network)==saved&&form.network.COP==solved.COP&&form.network.Norm==solved.Norm,"project round trip");
            Checks.Snap(form,"v8-designer-solved");
            foreach(var size in new[]{new Size(1160,738),new Size(1040,618)}){
                form.ClientSize=size;Wait(form);Disjoint(form.networkPanel);Disjoint(form.toolShelf);
            }
            canvas.Simulate(canvas.Hits.Single(hit=>hit.Kind==PfdKind.Node&&hit.Index==1).Center,1);
            form.DesignerKey(Keys.Delete);Wait(form);
            var draft=form.netDraft;
            Check(draft.Streams.Length==9&&draft.Units[1].Out[0]==-1&&draft.Units[2].In[0]==-1&&
                draft.Anchors.Select(item=>item.Stream).SequenceEqual(new[]{3,7,3,7}),"compact stream deletion");
            QueryForm.ValidateNetwork(draft,Fluid.Read(),draft.Reference);
            form.DesignerKey(Keys.Control|Keys.Z);Wait(form);
            Match(dir,"undo",saved,form.network,form);
            Check(form.network!=null&&Json(form.network)==saved,"undo");
            if(repeats>0){
                // Back-to-back shortcuts, with no message pump or solver wait between commands.
                for(int k=0;k<30;k++){
                    Check(form.DesignerKey(Keys.Control|Keys.Y),"rapid redo shortcut");
                    Match(dir,"rapid redo "+k,Json(draft),form.netDraft,form);
                    Check(form.DesignerKey(Keys.Control|Keys.Z),"rapid undo shortcut");
                    Match(dir,"rapid undo "+k,saved,form.network,form);
                    Check(!form.busy&&form.networkGrid.RowCount==10,"synchronous undo");
                }
                Console.WriteLine("30 immediate redo/undo sequences OK");
            }
            for(int round=0;round<repeats;round++){
                if(round%10==0){GC.Collect();GC.WaitForPendingFinalizers();}
                form.ClientSize=round%2==0?new Size(1280,800):new Size(1040,618);Wait(form);
                if(round%2==0)click("重做");else Check(form.DesignerKey(Keys.Control|Keys.Y),"redo shortcut");
                Wait(form);Match(dir,"redo "+round,Json(draft),form.netDraft,form);
                if(round%2==0)Check(form.DesignerKey(Keys.Control|Keys.Z),"undo shortcut");else click("撤销");
                Wait(form);Match(dir,"undo "+round,saved,form.network,form);
                Check(form.network.COP==solved.COP&&form.network.Norm==solved.Norm,"undo solution");
                if(round%10==9)Console.WriteLine("Verified {0} undo/redo pairs",round+1);
            }
            form.DesignerKey(Keys.Control|Keys.Y);Wait(form);
            Check(Json(form.netDraft)==Json(draft),"redo");
            click("撤销");Wait(form);click("自动排版");Wait(form);
            Check(form.network!=null&&form.network.Units.All(unit=>!unit.CustomPos)&&form.netDraft.Units.All(unit=>!unit.CustomPos),"auto arrange");
            if(repeats>0){
                string automatic=Json(form.network);
                click("撤销");Wait(form);Match(dir,"manual layout",saved,form.network,form);
                click("重做");Wait(form);Match(dir,"automatic layout",automatic,form.network,form);
                click("清空画布");Wait(form);click("撤销");Wait(form);
                Match(dir,"clear canvas",automatic,form.network,form);
                Console.WriteLine("Manual layout, auto arrange and clear canvas restored");
            }
            canvas.Simulate(canvas.Hits.Single(hit=>hit.Kind==PfdKind.Device&&hit.Index==2).Center,1);
            form.DesignerKey(Keys.Delete);Wait(form);
            Check(form.netDraft.Units.Count==8&&form.netDraft.Streams.Length==7,"delete splitter");
            QueryForm.ValidateNetwork(form.netDraft,Fluid.Read(),form.netDraft.Reference);
            Console.WriteLine("Designer: drag, ports, DOF, project, delete/reindex, undo/redo, auto layout, 2 sizes OK");
        }
        internal static void Run(string dir){
            Baseline();
            var old=RefpropNative.ReferenceState;
            var prefs=Preferences.PathName;
            try{
                RefpropNative.ReferenceState="DEF";
                Physics();
                Preferences.PathName=Path.Combine(dir,"v8-"+Guid.NewGuid().ToString("N")+".xml");
                using(var form=new QueryForm{ShowInTaskbar=false,Opacity=0})Designer(form,dir);
            }finally{RefpropNative.ReferenceState=old;Preferences.PathName=prefs;}
        }
    }
}
