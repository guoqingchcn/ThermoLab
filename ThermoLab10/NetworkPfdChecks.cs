using System;
using System.Linq;
using System.IO;
using System.IO.Compression;
using System.Diagnostics;
using System.Threading;
using System.Drawing;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using System.Xml.Linq;

namespace RefpropQuery
{
    internal static class NetworkPfdChecks
    {
        static void Check(bool ok,string label){if(!ok)throw new Exception("Network PFD "+label);}
        static void Near(double a,double b,double tol,string name){Check(Math.Abs(a-b)<tol,name+" "+a+" vs "+b);}
        static FlowsheetNetwork Solve(FlowsheetNetwork g){
            var v=new NetworkSolver(g,CancellationToken.None).Solve();
            Check(v.Norm<1e-6&&v.Unknowns==v.Equations,"residual / DOF");
            Near(v.EnergyResidual,0,1e-6,"energy");Near(v.ExergyResidual,0,1e-5,"exergy");
            Console.WriteLine("{0} {1} N={2}, steps={3}, norm={4:G3}, COP={5:G7}, energy={6:G3}, exergy={7:G3}",
                g.Name,g.Streams[0].File,g.Unknowns,g.Iterations,g.Norm,g.COP,g.EnergyResidual,g.ExergyResidual);
            return v;
        }
        const string FileId="R134A.FLD";
        static void Physics(string dir){
            var g=Solve(FlowsheetNetwork.Create(0,FileId));
            var v=new CycleSolver(FileId,CancellationToken.None).Run(new CycleSpec(),false);
            Check(g.Iterations>0,"Newton step");
            for(int i=0;i<4;i++){
                var a=g.Streams[i];var b=new[]{v.A,v.B,v.C,v.D}[i];
                var actual=new[]{a.Flow,a.P,a.H,a.State.T,a.State.S,g.COP};
                var expected=new[]{v.Flow,b.P,b.H,b.T,b.S,v.COP};
                for(int k=0;k<actual.Length;k++)Near(actual[k],expected[k],1e-6*Math.Abs(expected[k]),"cycle "+i+"/"+k);
            }
            foreach(int diff in new[]{-1,1}){
                var bad=g.Copy();
                if(diff<0)bad.Anchors.RemoveAt(0);else bad.Anchor("Flow",0,.1);
                bool rejected=false;
                try{Solve(bad);}catch(Exception e){rejected=e.Message.Contains(diff<0?"欠定":"超定");}
                Check(rejected,"DOF diagnostic");
            }
            var ua=g.Copy();ua.Units[3].Mode="UA";ua.Units[3].UA=g.Components[3].Detail.UA*1.02;
            
            Solve(ua);Near(ua.Components[3].Detail.UA,ua.Units[3].UA,1e-6,"counterflow UA");
            var rpm=g.Copy();rpm.Units[0].Displacement=v.Displacement;
            rpm.Anchors.RemoveAll(x=>x.Kind=="Heat");Solve(rpm);Near(rpm.Cold,10,1e-6,"speed");
            foreach(var file in new[]{FileId,"R407C.MIX"}){
                var net=Solve(FlowsheetNetwork.Create(1,file));
                var s=net.Streams;
                foreach(var c in net.Components){
                    Near(c.In.Sum(i=>s[i].Flow),c.Out.Sum(i=>s[i].Flow),1e-9,"mass "+c.U.Name);
                    if(c is PressureRegulatorUnit||c is MixerUnit)Check(c.SgenWK>=-1e-9,"entropy "+c.U.Name);
                }
                Near(net.Components[4].HeatKW,4,1e-7,"warm");Near(net.Components[7].HeatKW,3,1e-7,"cold");
                Near(-net.Components[1].HeatKW-7,net.Work,1e-6,"dual first law");
                foreach(var unit in net.Components){
                    double input=unit.In.Sum(k=>s[k].Flow*s[k].SpecificExergy)+unit.WorkKW;
                    double output=unit.Out.Sum(k=>s[k].Flow*s[k].SpecificExergy)+unit.ExternalExergy;
                    Near(input-output,unit.ExergyLossKW,1e-6,"component exergy "+unit.U.Name);
                }
                Check(s[6].P>s[7].P&&Math.Abs(s[7].P-s[9].P)<1e-6,"header");
                string path=Path.Combine(dir,file+".network.json");
                ProjectCli.Json(path,net);var copy=Solve(ProjectCli.Read<FlowsheetNetwork>(path));
                Near(copy.COP,net.COP,1e-7,"JSON");
            }
            var water=Solve(FlowsheetNetwork.Create(2,FileId));
            var more=water.Copy();more.Units[1].Duty=-2;Solve(more);
            foreach(var z in new[]{water,more}){
                var d=z.Components[1].Detail;
                Check(d.Out>=55&&d.Out<=60.00001,"hot water");
                Near((d.Out-d.In)*z.Units[1].Capacity-z.Components[2].HeatKW,z.Cold+z.Work,1e-6,"hot water energy");
            }
            Check(more.Components[2].HeatKW>water.Components[2].HeatKW,"recovery trend");
            var split=Solve(FlowsheetNetwork.Create(3,FileId));
            Near(split.Streams[3].Flow/split.Streams[2].Flow,.6,1e-8,"split ratio");
        }
        static void Wait(QueryForm f){
            var t=Stopwatch.StartNew();
            do{Application.DoEvents();Thread.Sleep(10);}while(f.busy&&t.Elapsed.TotalSeconds<60);
            Check(!f.busy,"UI timeout");
            f.Refresh();Application.DoEvents();
        }
        static void Snap(InteractivePfd p,string path){
            using(var img=new Bitmap(p.Width,p.Height)){
                p.DrawToBitmap(img,p.ClientRectangle);img.Save(path,System.Drawing.Imaging.ImageFormat.Png);
            }
        }
        static Point At(InteractivePfd p,PfdKind k,int i){
            var hit=p.Hits.First(x=>x.Kind==k&&x.Index==i);
            Check(p.Hit(hit.Center)==hit,"hit test "+k+" "+i);
            return hit.Center;
        }
        static void CustomNetwork(QueryForm f,string dir){
            // Split one throttling process into 12 independently anchored stages.
            var model=FlowsheetNetwork.Create(0,FileId);
            var list=model.Streams.ToList();
            int prev=2;
            for(int j=1;j<12;j++){
                double pressure=list[2].P+(list[3].P-list[2].P)*j/12;
                int k=list.Count;
                list.Add(new NetStream{Id=100+j,Name="级间 "+j,File=FileId,P=pressure*1.01,H=list[2].H,Flow=.06});
                model.Units.Add(new UnitSpec{Type="Valve",Name="级间阀 "+j,In=new[]{prev},Out=new[]{k}});
                model.Anchor("P",k,pressure);
                prev=k;
            }
            model.Name="多级串联节流";model.Streams=list.ToArray();model.Units[2].In[0]=prev;
            model.Units.Reverse();
            string path=Path.Combine(dir,"network-custom.json");
            ProjectCli.Json(path,model);f.ImportNetwork(path);Wait(f);
            var p=f.networkCanvas;
            Check(f.network!=null&&p.Width>p.Parent.Width,"scrollable imported network");
            for(int i=0;i<list.Count;i++)At(p,PfdKind.Node,i);
            var host=(Panel)p.Parent;
            host.AutoScrollPosition=new Point(p.Width,0);Wait(f);
            Point point=At(p,PfdKind.Device,Array.FindIndex(f.network.Components,u=>u.U.Name=="蒸发器"));
            p.Simulate(point,0);p.Refresh();
            Check(new Rectangle(-p.Left,-p.Top,host.ClientSize.Width,host.ClientSize.Height).Contains(p.CardBounds),"scrolled hover");
            Near(f.network.COP,new CycleSolver(FileId,CancellationToken.None).Run(new CycleSpec(),false).COP,1e-6,"multi-throttle");
            p.Save(Path.Combine(dir,"network-custom.svg"));
            Checks.Snap(f,"network-custom");
        }
        static void Pfd(string dir){
            string previous=Preferences.PathName;
            var modal=Checks.Modal;
            Preferences.PathName=Path.Combine(dir,"network-"+Guid.NewGuid().ToString("N")+".xml");
            try{
                using(var f=new QueryForm{ShowInTaskbar=false,Opacity=0}){
                    f.Show();Wait(f);f.Go(9);Wait(f);
                    var p=f.circuit;
                    Check(p.Result!=null&&p.Dead!=null&&p.Hits.Count==16,"cycle regions");
                    foreach(var k in new[]{PfdKind.Node,PfdKind.Device}){
                        var pos=At(p,k,k==PfdKind.Node?1:0);
                        p.Simulate(pos,0);p.Simulate(pos,1);
                        Snap(p,Path.Combine(dir,k==PfdKind.Node?"pfd-hover-node.png":"pfd-hover-device.png"));
                        Check(p.Hover!=null&&p.FocusedPart.Kind==k&&p.CardBounds.Width>300&&p.ClientRectangle.Contains(p.CardBounds),"cycle hover");
                    }
                    var pipe=p.Hits.First(x=>x.Kind==PfdKind.Pipe);p.Simulate(pipe.Center,0);
                    Check(p.Hover==pipe,"pipe");
                    int calls=0;
                    Checks.Modal=d=>{
                        calls++;
                        Check(d.Text.Contains("部件参数"),"cycle dialog");
                        d.Controls.OfType<TextBox>().ElementAt(1).Text="3130";
                        d.Controls.OfType<Button>().Single(b=>b.Text=="应用参数").PerformClick();
                    };
                    foreach(int i in new[]{0,1,3}){
                        var old=f.cycle;p.Simulate(At(p,PfdKind.Device,i),2);Wait(f);
                        Check(f.cycle!=null&&f.cycle!=old&&f.cycle.Spec.Rpm==3130,"cycle edit "+i);
                    }
                    Checks.Modal=d=>{
                        calls++;
                        Check(d.Text.Contains("膨胀阀"),"valve dialog");
                        d.Controls.OfType<TextBox>().Single().Text="10,10\r\n90,500";
                        d.Controls.OfType<Button>().Single(b=>b.Text=="应用标定").PerformClick();
                    };
                    p.Simulate(At(p,PfdKind.Device,2),2);Wait(f);
                    Check(calls==4&&Number.Valid(f.cycle.Opening),"valve callback");
                    f.ClientSize=new Size(1040,618);f.Go(13);Wait(f);
                    Check(f.nav.Length==14&&f.header.Height==56&&f.navigation.NavCount==10,"header");
                    V10ModernUiChecks.Geometry(f);
                    var controls=f.header.Controls.Cast<Control>().Where(c=>c.Visible).ToArray();
                    for(int i=0;i<controls.Length;i++)for(int j=0;j<i;j++)
                        Check(!controls[i].Bounds.IntersectsWith(controls[j].Bounds),"header collision");
                    var canvas=f.networkCanvas;
                    Check(f.network!=null&&canvas.Hits.Count>20,"network regions");
                    Checks.Snap(f,"network-small");
                    for(int i=0;i<10;i++){
                        Point label=At(canvas,PfdKind.Node,i);
                        canvas.Simulate(label,0);canvas.Simulate(label,1);canvas.Refresh();
                        Check(canvas.CardBounds.Width>300&&canvas.ClientRectangle.Contains(canvas.CardBounds)&&f.networkGrid.CurrentRow.Index==i,"stream selection "+i);
                    }
                    for(int i=0;i<9;i++){
                        var pos=At(canvas,PfdKind.Device,i);
                        canvas.Simulate(pos,0);canvas.Simulate(pos,1);canvas.Refresh();
                        Check(canvas.CardBounds.Width>300&&f.networkGrid.CurrentRow.Index==i,"unit selection "+i);
                    }
                    f.ClientSize=new Size(1160,738);Wait(f);
                    canvas.Simulate(At(canvas,PfdKind.Device,4),0);Snap(canvas,Path.Combine(dir,"network-hover.png"));
                    Checks.Modal=d=>{
                        calls++;
                        Check(d.Text.Contains("压缩机"),"network editor");
                        d.Controls.OfType<TextBox>().First().Text="78";
                        d.Controls.OfType<Button>().Single(b=>b.Text=="应用并重算").PerformClick();
                    };
                    double before=f.network.COP;
                    canvas.Simulate(At(canvas,PfdKind.Device,0),2);Wait(f);
                    Check(calls==5&&f.network.Units[0].Efficiency==.78&&f.network.COP>before,"network callback");
                    for(int i=1;i<5;i++){
                        f.networkView.SelectedIndex=i;Wait(f);
                        if(i<=2)Check(f.networkGrid.RowCount==(i==1?10:9),"balance view");
                        else Check(f.networkPlot.Lines.Count>=9&&f.networkPlot.LogY==(i==3),"plots");
                    }
                    f.networkView.SelectedIndex=0;Wait(f);
                    string root=Path.Combine(dir,"network-dual-evap");
                    Snap(canvas,root+".png");canvas.Save(root+".svg");canvas.Save(root+".pdf");canvas.Save(root+"-hd.png");
                    Check(XDocument.Load(root+".svg").Descendants().Count(e=>e.Name.LocalName=="circle")==10,"vector output");
                    using(var img=Image.FromFile(root+"-hd.png"))Check(img.Width>=3000,"PNG resolution");
                    Check(Encoding.ASCII.GetString(File.ReadAllBytes(root+".pdf")).Contains("%%EOF"),"PFD PDF");
                    f.ExportNetwork(root+".xlsx");f.ExportNetwork(root+"-report.pdf");
                    string[] names=Files.Sheets(root+".xlsx");
                    Check(names.Length==4&&names.Last()=="图表","workbook sheets");
                    foreach(var name in names)Check(Files.Import(root+".xlsx",name).Count>1,name);
                    using(var zip=ZipFile.OpenRead(root+".xlsx")){
                        Check(zip.Entries.Count(e=>e.FullName.EndsWith(".png"))==3,"embedded images");
                        foreach(var item in zip.Entries.Where(e=>e.FullName.EndsWith(".xml")||e.FullName.EndsWith(".rels")))
                            using(var stream=item.Open())XDocument.Load(stream);
                    }
                    var pdf=Encoding.ASCII.GetString(File.ReadAllBytes(root+"-report.pdf"));
                    Check(pdf.StartsWith("%PDF-")&&pdf.Contains("%%EOF")&&int.Parse(Regex.Match(pdf,@"/Count (\d+)").Groups[1].Value)>=6,"report PDF");
                    foreach(int kind in new[]{0,2,3}){
                        f.networkKind.SelectedIndex=kind;Wait(f);Check(f.network!=null,"template "+kind);
                        for(int k=0;k<f.network.Streams.Length;k++)At(canvas,PfdKind.Node,k);
                        Snap(canvas,Path.Combine(dir,"network-"+kind+".png"));
                    }
                    f.ImportNetwork(Path.Combine(dir,FileId+".network.json"));Wait(f);
                    Check(f.network.Streams.Length==10,"import");CustomNetwork(f,dir);
                    f.Close();
                }
            }finally{Checks.Modal=modal;Preferences.PathName=previous;}
            Console.WriteLine("Interactive cycle / network regions, modal edits, selection, JSON, SVG, PNG, XLSX and PDF OK");
        }
        internal static void Run(string dir){
            Physics(dir);Pfd(dir);
        }
    }
}
