using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RefpropQuery
{
    internal sealed partial class QueryForm
    {
        internal Panel diagramPanel,phasePanel;
        internal Plot chart,vleChart;
        internal ComboBox view,mode,flashPair,frac,scanProp;
        internal Grid chartGrid,phaseGrid;
        internal GuidePanel phaseGuide;
        Panel phaseShare;
        void RefreshPhaseOptions(){
            if(phaseOptions==null||fluid==null)return;
            bool binary=false;
            if(Extended&&fluid.Mix){
                try{binary=RefpropNative.Describe(fluid.FileName).Names.Length==2;}
                catch(Exception ex){Status(ex.Message,true);}
            }
            LimitChoices(mode,phaseOptions,binary?5:2);
            string label=fluid.Mix?(string)phaseOptions[0]:"单点闪蒸   /   相态物性";
            if((string)mode.Items[0]!=label)mode.Items[0]=label;
            if(melt!=null)melt.Visible=mode.SelectedIndex==1&&!fluid.Mix;
        }
        void DrawPhaseShare(object sender,PaintEventArgs e){
            if(equilibrium==null||!equilibrium.TwoPhase)return;
            double q=equilibrium.Q;
            if(!(q>=0&&q<=1))return;
            int width=phaseShare.Width,liquid=(int)Math.Round(width*(1-q));
            using(var a=new SolidBrush(Ui.Teal))
            using(var b=new SolidBrush(Color.FromArgb(226,142,54))){
                e.Graphics.FillRectangle(a,0,29,liquid,9);e.Graphics.FillRectangle(b,liquid,29,width-liquid,9);
                e.Graphics.DrawString(Locale.T("液相质量占比  ")+Number.Show(100*(1-q),5)+" %",phaseShare.Font,a,0,3);
                string gas=Locale.T("气相质量占比  ")+Number.Show(100*q,5)+" %";
                e.Graphics.DrawString(gas,phaseShare.Font,b,width-e.Graphics.MeasureString(gas,phaseShare.Font).Width,3);
            }
        }
        internal DiagramData diagram,envelope;
        internal DiagramInput diagramSettings=new DiagramInput();
        internal List<SweepRow> sweep;
        internal StatePoint equilibrium;
        internal TextBox flashA,flashB;
        internal CheckBox isoQ,isoMain,isoExtra,loop,xy;
        Button chartImage,chartExport,phaseCopy,phaseExport;
        string diagramCaption="";
        Button runChart,runVle,showChart,showVle,saveVle;
        Label diagSummary,vleSummary,flashALabel,flashBLabel,abHint;
        NumericUpDown resolution;

        internal Sheet diagramTable,phaseTable;
        bool ignoreChanges;
        Fluid lastFluid;
        string scanA="";
        string PressureUnit {get{return props["P"].Unit.Replace("(g)","");}}
        string Val(string key,double v){return Number.Show(ConvertAxis(key,v),6)+" "+AxisUnit(key)+(key=="P"&&props[key].Unit.EndsWith("(g)")?" 绝压":"");}
        double ConvertAxis(string key,double v){return key=="P"?v*props["P"].Factor:props[key].ToDisplay(v);}
        string AxisUnit(string key){return key=="P"?PressureUnit:props[key].Unit;}
        string Axis(string key){return (key=="P"?"绝对压力":props[key].Name)+" ("+AxisUnit(key)+")";}
        string PhaseInfo(StatePoint s){return "T  "+Val("T",s.T)+"     P  "+Val("P",s.P)+"\r\nh  "+Val("H",s.H)+"     s  "+Val("S",s.S);}
        static CheckBox Toggle(Control p,string name,int x,int y,int w,bool init)
        {
            return Ui.Put(p,new CheckBox{Text=name,Checked=init,Font=Ui.Face(9.3f)},x,y,w,30);
        }
        void InitProfessional()
        {
            var d=diagramPanel=PagePanel();
            Ui.Put(d,new Panel{BackColor=Palette.Border},234,0,1,595,AnchorStyles.Top|AnchorStyles.Bottom|AnchorStyles.Left);
            Ui.L(d,"坐标与等值线",2,0,216,31,11,true,Palette.Ink);
            view=Ui.C(d,0,37,218,"lg P–h   对数压焓图","P–h   线性压焓图","T–s   温熵图","h–s   莫里尔焓熵图");
            isoQ=Toggle(d,"等干度",0,78,218,true);
            isoMain=Toggle(d,"等温线",0,112,218,true);
            isoExtra=Toggle(d,"等熵线",0,146,218,false);
            Ui.B(d,"参数设置",0,190,218,DiagramOptions);
            runChart=Ui.B(d,"重新计算",0,232,218,BuildDiagram,true,37);
            Ui.L(d,"更改等值线后自动更新。\r\n右键取点，滚轮缩放，双击复位。",0,280,218,80,9.3f);
            var cross=Toggle(d,"十字准星",250,1,100,false);
            loop=Toggle(d,"闭合路径",358,1,100,false);
            Ui.B(d,"状态点与连线",465,0,142,EditPins);
            Ui.B(d,"复位",615,0,86,()=>chart.Reset());
            diagSummary=Ui.L(d,"",250,36,697,48,9.4f,true,Ui.Ink);diagSummary.Anchor=Ui.Wide;
            chart=Ui.Put(d,new Plot{Dots=false,Empty="点击「重新计算」更新饱和边界与等值线"},250,86,697,452,Ui.All);
            chart.PickPoint=ClickedState;
            chart.Readout=t=>{if(!busy&&diagram!=null)diagSummary.Text=t==""?diagramCaption:t;};
            cross.CheckedChanged+=delegate{chart.Crosshair=cross.Checked;chart.Invalidate();};
            chartGrid=Ui.Put(d,new Grid{Visible=false},250,86,697,452,Ui.All);
            loop.CheckedChanged+=delegate{if(!updating)RenderDiagram();};
            showChart=Ui.B(d,"查看数据",250,553,122,delegate{SwitchView(false);});
            showChart.Anchor=AnchorStyles.Left|AnchorStyles.Bottom;
            chartExport=Ui.B(d,"导出数据",675,553,126,()=>Export(diagramTable));chartExport.Anchor=AnchorStyles.Right|AnchorStyles.Bottom;
            chartImage=Ui.B(d,"保存图像",812,553,134,()=>SaveImage(chart,"热力学图"));chartImage.Anchor=AnchorStyles.Right|AnchorStyles.Bottom;
            view.SelectedIndexChanged+=delegate{
                isoMain.Text=view.SelectedIndex>=2?"等压线":"等温线";
                isoExtra.Text=view.SelectedIndex==3?"等温线":view.SelectedIndex==2?"等焓线":"等熵线";
                if(!busy&&diagram!=null&&isoExtra.Checked&&!(view.SelectedIndex==3?diagramSettings.Primary:diagramSettings.Secondary))BuildDiagram();
                else RenderDiagram();
            };
            foreach(var box in new[]{isoQ,isoMain,isoExtra})box.CheckedChanged+=delegate{
                if(updating||ignoreChanges||busy)return;
                if(diagram==null){if(page==7)BuildDiagram();return;}
                if(box.Checked&&((box==isoQ&&!diagramSettings.Quality)||(box==isoMain&&!diagramSettings.Primary)||(box==isoExtra&&!(view.SelectedIndex==3?diagramSettings.Primary:diagramSettings.Secondary))))
                    BuildDiagram();else RenderDiagram();
            };
            InitEquilibrium();
        }
        void SaveImage(Plot target,string name)
        {
            if(target.Lines.Count==0)throw new Exception("暂无曲线可保存。");
            using(var f=new SaveFileDialog{Filter=Locale.T("高清 PNG|*.png|矢量 SVG|*.svg|PDF 文档|*.pdf"),FileName="ThermoLab_"+fluid.Code+"_"+Locale.FileTitle(name)}){
                if(f.ShowDialog(this)==DialogResult.OK){target.Save(f.FileName);Status("已保存图表  "+f.FileName);}
            }
        }
        void SwitchView(bool phase)
        {
            if((phase?phaseTable:diagramTable)==null)return;
            bool table=!(phase?phaseGrid:chartGrid).Visible;
            if(phase&&mode.SelectedIndex==0)table=true;
            SetView(phase,table);
        }
        void SetView(bool phase,bool table)
        {
            var g=phase?phaseGrid:chartGrid;
            var graph=phase?vleChart:chart;
            var button=phase?showVle:showChart;
            if(phase){
                bool empty=phaseTable==null;
                bool share=!empty&&mode.SelectedIndex==0&&equilibrium!=null&&equilibrium.TwoPhase;
                phaseGuide.Visible=empty;
                phaseShare.Visible=share;phaseShare.Invalidate();
                int offset=share?47:0;
                g.SetBounds(graph.Left,graph.Top+offset,graph.Width,graph.Height-offset);
                if(empty){
                    g.Visible=graph.Visible=false;
                    phaseGuide.ShowGuide("等待计算  ·  "+fluid.Code,mode.SelectedIndex==0?
                        (fluid.Mix?"闪蒸后查看相态物性、各组分分配及衡算结果。":"闪蒸后查看相态、热力学物性与两相质量占比。"):
                        "计算完成后可在相图与数据表之间切换。","在左侧设置条件，点击「计算」。");
                    UpdateAvailability();return;
                }
            }
            g.Visible=table;graph.Visible=!table;button.Text=table?"查看曲线":"查看数据";
            if(table)g.BringToFront();else graph.BringToFront();UpdateAvailability();
        }
        void ProFluidChanged()
        {
            if(lastFluid==fluid)return;
            lastFluid=fluid;RefreshPhaseOptions();
            diagram=null;diagramTable=null;chart.Lines.Clear();chart.Reset();chartGrid.Bind(null);
            diagramSettings=new DiagramInput();
            diagSummary.Text=diagramCaption="";
            ClearEquilibrium();
            if(page==7&&!busy)BuildDiagram();
            if(page==8)LayoutEquilibrium(true);
        }
        void ProPage()
        {
            if(page==6){Status("保存后的配方出现在工质目录的「自定义混合物」中。组分比例会自动归一。");return;}
            ProFluidChanged();
            if(page==7){
                if(diagram==null&&!busy)BuildDiagram();
                else if(diagram!=null)RenderDiagram();
            }
            if(page==8){
                if(phaseTable==null)LayoutEquilibrium(true);
                else if(mode.SelectedIndex==0)RenderFlash();
                else if(mode.SelectedIndex==1)RenderEnvelope();
                else RenderSweep();
                AcceptButton=runVle;
            }
        }
        void ProUnits(Properties old)
        {
            if(phasePanel==null)return;
            string ab=PhasePair;
            ignoreChanges=true;
            try{
                for(int i=0;i<2;i++){
                    double v;var box=i==0?flashA:flashB;
                    if(i<ab.Length&&Number.Try(box.Text,out v))box.Text=Number.Show(props[ab[i]].ToDisplay(old[ab[i]].ToBase(v)));
                }
                LayoutEquilibrium(false);
            }finally{ignoreChanges=false;}
            if(page==7)RenderDiagram();
            if(page==8&&phaseTable!=null)ProPage();
        }
        void Work<T>(Panel panel,Button button,Func<CancellationToken,Action<string>,T> run,Action<T> receive)
        {
            if(busy){CancelBatch();return;}
            busy=true;cancel=new CancellationTokenSource();
            var token=cancel.Token;
            string original=Locale.Raw(button);button.Text="取消计算";
            Label summary=panel==diagramPanel?diagSummary:panel==phasePanel?vleSummary:cycleMessage;
            if(panel==phasePanel)summary.Text=fluid.Code+"    /    正在计算相平衡…";
            header.Enabled=pills.Enabled=navigation.Enabled=selector.Enabled=star.Enabled=false;
            var disabled=BusyPeers(panel,button).ToArray();
            foreach(var c in disabled)c.Enabled=false;
            Status("计算中…");
            Action<string> report=msg=>BeginInvoke(new Action(()=>{if(busy&&!token.IsCancellationRequested)Status(msg);}));
            Task.Factory.StartNew(()=>run(token,report),CancellationToken.None,TaskCreationOptions.None,TaskScheduler.Default)
              .ContinueWith(t=>BeginInvoke(new Action(delegate{
                try{
                    if(token.IsCancellationRequested){summary.Text="已取消，可调整参数后重新计算。";Status("已取消。");return;}
                    if(t.IsFaulted)throw t.Exception.GetBaseException();
                    receive(t.Result);
                }catch(Exception ex){
                    summary.Text="计算失败，请检查工质和输入范围。点击底部提示查看详情。";
                    if(panel==cyclePanel)CycleError(ex.Message);
                    Status("计算失败    "+ex.Message,true,ex.ToString());
                }
                finally{
                    foreach(var c in disabled)c.Enabled=true;
                    header.Enabled=pills.Enabled=navigation.Enabled=selector.Enabled=star.Enabled=true;
                    button.Text=original;busy=false;cancel.Dispose();cancel=null;FormatFluid();UpdateAvailability();
                    if(closeAfterWork)Close();
                }
              })));
        }
        internal void BuildDiagram()
        {
            if(busy){CancelBatch();return;}
            var request=diagramSettings;
            request.File=fluid.FileName;request.Quality=isoQ.Checked;request.Primary=isoMain.Checked||view.SelectedIndex==3&&isoExtra.Checked;request.Secondary=isoExtra.Checked&&view.SelectedIndex!=3;
            diagram=null;diagramTable=null;chart.Lines.Clear();chart.Invalidate();chartGrid.Bind(null);
            diagSummary.Text=fluid.Code+"    /    正在求解饱和边界…";SetView(false,false);
            Work(diagramPanel,runChart,(token,progress)=>Analysis.Build(request,token,progress),r=>{diagram=r;RenderDiagram();});
        }
        void DiagramOptions()
        {
            using(var f=Ui.Dialog("热力学图参数",655,527))
            {
                var req=diagramSettings;
                Ui.L(f,"最低温度 ("+AxisUnit("T")+")",20,18,153);
                var low=Ui.T(f,req.MinT==0?"":Number.Show(ConvertAxis("T",req.MinT)),178,18,142);
                Ui.L(f,"每条边界采样数",350,18,142);
                var count=Ui.Put(f,new NumericUpDown{Minimum=24,Maximum=300,Value=req.Count},500,18,120,28);
                Ui.L(f,"留空使用自动范围。每组可输入 1 至 12 个数值，用空格或逗号分隔。",20,59,610);
                string[] key={"Q","T","P","S","H"};
                var boxes=new TextBox[5];
                double[][] sets={req.Qualities,req.Isotherms,req.Isobars,req.Isentropes,req.Isenthalps};
                for(int i=0;i<5;i++){
                    string k=key[i];
                    Ui.L(f,"等"+Axis(k),20,108+50*i,178);
                    boxes[i]=Ui.T(f,sets[i]==null?"":string.Join(", ",sets[i].Select(v=>Number.Show(ConvertAxis(k,v)))),200,108+50*i,421);
                }
                Ui.L(f,"图中压力统一使用绝压。等干度线的数值严格位于饱和液体与饱和蒸气之间。\r\n等温与等熵用于压焓图，等压与等焓用于温熵图。",20,362,616,59);
                Ui.B(f,"恢复自动",20,454,125,delegate{low.Clear();foreach(var input in boxes)input.Clear();count.Value=64;});
                Ui.B(f,"应用并绘图",466,454,154,delegate{
                    double min=string.IsNullOrWhiteSpace(low.Text)?0:props["T"].ToBase(Number.Parse(low.Text,"最低温度"));
                    if(min<0||min==0&&low.Text.Trim()!="")throw new Exception("最低温度须高于绝对零度。");
                    for(int i=0;i<5;i++){
                        string k=key[i];
                        var values=boxes[i].Text.Split(new[]{',','，',' ',';','；'},StringSplitOptions.RemoveEmptyEntries)
                          .Select(t=>Number.Parse(t,"等值线")).Select(v=>k=="P"?v/props[k].Factor:props[k].ToBase(v)).Distinct().OrderBy(n=>n).ToArray();
                        if(values.Length>12||values.Any(v=>k=="Q"&&(v<=0||v>=1)||(k=="P"||k=="T")&&v<=0))
                            throw new Exception("请检查 "+Axis(k)+" 的数值范围或数量。");
                        sets[i]=values.Length==0?null:values;
                    }
                    diagramSettings=new DiagramInput{MinT=min,Count=(int)count.Value,Qualities=sets[0],Isotherms=sets[1],Isobars=sets[2],Isentropes=sets[3],Isenthalps=sets[4]};
                    f.DialogResult=DialogResult.OK;
                },true);
                if(f.ShowDialog(this)==DialogResult.OK)BuildDiagram();
            }
        }
        string TrackName(Track t)
        {
            switch(t.Kind){
                case "L":return fluid.Mix?"泡点线":"饱和液线";
                case "V":return fluid.Mix?"露点线":"饱和汽线";
                case "Q":return "等干度";
                case "T":return "等温线";
                case "S":return "等熵线";
                case "P":return "等压线";
                default:return "等焓线";
            }
        }
        string CriticalText(Boundary b)
        {
            return fluid.Code+"    /    "+(b.Estimate?"估算临界点":"临界点")+"    "+Val("T",b.Critical.T)+"     "+Val("P",b.Critical.P)+"     "+Val("D",b.Critical.D);
        }
        void ReportDiagram(DiagramData data,string normal)
        {
            if(data.Dropped==0&&data.Warnings.Count==0)Status(normal);
            else Status("跳过 "+data.Dropped+" 个无效点，收到 "+data.Warnings.Count+" 条警告。点击查看计算信息。",true,data.Notes);
        }
        internal void RenderDiagram()
        {
            if(diagram==null)return;
            bool ts=view.SelectedIndex==2,hs=view.SelectedIndex==3;
            chart.Lines.Clear();chart.LogY=view.SelectedIndex==0;
            chart.Caption=fluid.Code+"     /     "+Locale.Option(view);
            string x=ts||hs?"S":"H",y=hs?"H":ts?"T":"P";
            chart.XName=Axis(x);chart.YName=Axis(y)+(chart.LogY?"   ·   对数刻度":"");
            var b=diagram.Limit;
            diagSummary.Text=diagramCaption=CriticalText(b)+"     ·     起点 "+Val("T",diagram.Floor);
            var sheet=new Sheet("工质","线族 / 标记","参数",Axis("T"),Axis("P"),Axis("H"),Axis("S"),Axis("D"),Axis("Q"),"计算信息");
            Action<string,string,StatePoint> record=(family,param,r)=>{
                if(r==null)sheet.Add(fluid.Code,family,param,"","","","","","","未收敛或超出绘图范围，曲线断开");
                else sheet.Add(fluid.Code,family,param,props["T"].Value(r),ConvertAxis("P",r.P),props["H"].Value(r),props["S"].Value(r),
                     props["D"].Value(r),props["Q"].Value(r),string.Join(" ",r.Warnings));
            };
            Func<StatePoint,XY> axis=r=>new XY{X=props[x].Value(r),Y=hs?props["H"].Value(r):ts?props["T"].Value(r):chart.LogY?Math.Log10(ConvertAxis("P",r.P)):ConvertAxis("P",r.P),Note=PhaseInfo(r)};
            foreach(var t in diagram.Tracks.OrderBy(a=>a.Kind=="L"||a.Kind=="V"?1:0)){
                bool edge=t.Kind=="L"||t.Kind=="V",q=t.Kind=="Q",primary=t.Kind==(ts||hs?"P":"T"),extra=t.Kind==(hs?"T":ts?"H":"S");
                if(!edge&&!(q&&isoQ.Checked)&&!(primary&&isoMain.Checked)&&!(extra&&isoExtra.Checked))continue;
                string family=TrackName(t),param=edge?"":Val(t.Kind,t.Parameter);
                var curve=new Curve{Title=family+"   "+param,Legend=family,Pattern=edge||primary?0:q?1:2,
                    Width=edge?2.8f:1.35f,Color=edge?(t.Kind=="L"?Ui.Teal:Color.FromArgb(191,75,29)):
                        q?Color.FromArgb(92,140,154):primary?Color.FromArgb(76,122,194):Color.FromArgb(163,105,175)};
                bool gap=false;
                foreach(var r in t.States){
                    record(family,param,r);
                    if(r==null){gap=true;continue;}
                    var point=axis(r);point.Break=gap;gap=false;curve.Points.Add(point);
                }
                if(!edge&&curve.Points.Count>2){
                    int index=(int)((curve.Points.Count-1)*(q ? 0.26:primary?(ts ? 0.78:.9):.56));
                    var mark=curve.Points[index];mark.Label=(q?"Q ":"")+Number.Show(ConvertAxis(t.Kind,t.Parameter),4)+(q&&props["Q"].Unit=="%"?"%":"");
                    curve.Points[index]=mark;
                    if(!q)curve.Legend+=" ("+AxisUnit(t.Kind)+")";
                }
                if(curve.Points.Count>0)chart.Lines.Add(curve);
            }
            var critical=axis(b.Critical);critical.Label=b.Estimate?"估算 C":"C";
            var dot=new Curve{Title=b.Estimate?"估算临界点":"临界点",Color=Ui.Ink,Marked=true};dot.Points.Add(critical);chart.Lines.Add(dot);
            record(dot.Title,"",b.Critical);
            var path=new Curve{Title="状态路径",Color=Color.FromArgb(184,37,88),Width=2.8f,Marked=true,Arrows=true};
            bool broken=false;
            foreach(var p in CurrentPins()){
                try{
                    var r=RefpropNative.Query(fluid.FileName,p.Pair,p.A,p.B,false,true);
                    var point=axis(r);point.Label=p.Label;point.Break=broken;broken=false;point.Note=p.Label+"\r\n"+point.Note;
                    path.Points.Add(point);record("状态点",p.Label,r);diagram.Notice(r);
                }catch(Exception e){broken=true;diagram.Warnings.Add(p.Label+"  "+e.Message);record("状态点",p.Label,null);}
            }
            if(path.Points.Count>0){
                if(loop.Checked&&path.Points.Count>2&&!broken&&!path.Points[0].Break){
                    var start=path.Points[0];start.Label=null;path.Points.Add(start);
                }
                chart.Lines.Add(path);
            }
            diagramTable=sheet;chartGrid.Digits=prefs.Precision;chartGrid.Bind(sheet);
            chart.Reset();UpdateAvailability();ReportDiagram(diagram,"右键图内可按坐标取点。Shift / Ctrl + 滚轮分别缩放横轴 / 纵轴，双击复位。");
        }

        internal List<Pin> CurrentPins(){return prefs.Pins.Where(p=>p.Fluid==fluid.Code).ToList();}
        internal Pin MakePin(string label,string code,double a,double b)
        {
            if(label.Trim()=="")throw new Exception("请填写状态点名称。");
            var r=RefpropNative.Query(fluid.FileName,code,a,b,false,true);
            if(code=="HS"&&(Math.Abs(r.H-a)>.001||Math.Abs(r.S-b)>.00005))throw new Exception("焓熵取点反算未收敛。");
            if(code=="TS"&&(Math.Abs(r.T-a)>.001||Math.Abs(r.S-b)>.00005))
                throw new Exception("该位置反算不可靠，请在状态点窗口用其他输入组合添加。");
            return new Pin{Fluid=fluid.Code,Label=label.Trim(),Pair=code,A=a,B=b};
        }
        void ClickedState(double x,double y)
        {
            if(diagram==null||busy)return;
            try{
                bool ts=view.SelectedIndex==2,hs=view.SelectedIndex==3;
                var p=MakePin("A"+(CurrentPins().Count+1),hs?"HS":ts?"TS":"PH",
                    hs?props["H"].ToBase(y):ts?props["T"].ToBase(y):y/props["P"].Factor,props[ts||hs?"S":"H"].ToBase(x));
                var r=RefpropNative.Query(fluid.FileName,p.Pair,p.A,p.B,false,true);
                string msg=PhaseInfo(r)+"\r\n"+r.Phase+"     "+Val("D",r.D)+"\r\n"+string.Join("\r\n",r.Warnings);
                if(Locale.Message(this,msg+"\r\n添加到当前路径？","取点   "+p.Label,MessageBoxButtons.YesNo)==DialogResult.Yes){
                    prefs.Pins.Add(p);Save();RenderDiagram();
                }
            }catch(Exception e){Status("取点失败    "+e.Message,true);}
        }
        void EditPins()
        {
            using(var f=Ui.Dialog(fluid.Code+"    ·    状态点与路径",836,519))
            {
                var pins=CurrentPins();
                var name=Ui.T(f,"A"+(pins.Count+1),20,48,94);name.MaxLength=16;
                Ui.L(f,"名称",20,16,93);Ui.L(f,"已知参数",124,16,170);
                var pairBox=Ui.C(f,124,48,169,Ui.PairLabels.Concat(new[]{"TS   温度 + 比熵","HS   比焓 + 比熵"}).ToArray());
                var la=Ui.L(f,"",310,16,159);var lb=Ui.L(f,"",478,16,160);
                var a=Ui.T(f,"",310,48,153);var b=Ui.T(f,"",478,48,152);
                var grid=Ui.Put(f,new Grid{SelectionMode=DataGridViewSelectionMode.FullRowSelect,MultiSelect=false,Digits=prefs.Precision},20,99,795,279);
                string[] codes=Ui.Pairs.Concat(new[]{"TS","HS"}).ToArray();
                Action fill=delegate{
                    string ab=codes[pairBox.SelectedIndex];
                    la.Text=props[ab[0]].Title;lb.Text=props[ab[1]].Title;a.Clear();b.Clear();
                    if(ab==Pair){a.Text=values[0].Text;b.Text=values[1].Text;}
                };
                pairBox.SelectedIndexChanged+=delegate{fill();};pairBox.SelectedIndex=pair.SelectedIndex;fill();
                Action<int> refresh=i=>{
                    var sheet=new Sheet("名称","输入","相态",Axis("T"),Axis("P"),Axis("H"),Axis("S"),"信息");
                    foreach(var p in pins){
                        try{
                            var r=RefpropNative.Query(fluid.FileName,p.Pair,p.A,p.B,false,true);
                            sheet.Add(p.Label,p.Pair,r.Phase,props["T"].Value(r),ConvertAxis("P",r.P),props["H"].Value(r),props["S"].Value(r),string.Join(" ",r.Warnings));
                        }catch(Exception ex){sheet.Add(p.Label,p.Pair,"无效","","","","",ex.Message);}
                    }
                    grid.Bind(sheet,81,62,101,108,122,121,133,160);
                    if(i>=0&&i<pins.Count){grid.CurrentCell=grid[0,i];grid.Rows[i].Selected=true;}
                };
                refresh(0);
                Func<Pin> read=delegate{
                    string ab=codes[pairBox.SelectedIndex];
                    return MakePin(name.Text,ab,props[ab[0]].ToBase(Number.Parse(a.Text,"条件一")),props[ab[1]].ToBase(Number.Parse(b.Text,"条件二")));
                };
                Ui.B(f,"添加状态点",654,44,160,delegate{pins.Add(read());refresh(pins.Count-1);name.Text="A"+(pins.Count+1);},true);
                grid.CellDoubleClick+=(s,e)=>{
                    if(e.RowIndex<0)return;
                    var p=pins[e.RowIndex];name.Text=p.Label;pairBox.SelectedIndex=Array.IndexOf(codes,p.Pair);
                    a.Text=Number.Show(props[p.Pair[0]].ToDisplay(p.A));b.Text=Number.Show(props[p.Pair[1]].ToDisplay(p.B));
                };
                Ui.L(f,"双击行回填输入框。箭头按列表次序连接，未模拟中间热力过程。",19,387,759);
                Ui.B(f,"更新选中",20,436,105,delegate{if(grid.CurrentRow!=null){int i=grid.CurrentRow.Index;pins[i]=read();refresh(i);}});
                Ui.B(f,"移除",133,436,81,delegate{if(grid.CurrentRow!=null){int i=grid.CurrentRow.Index;pins.RemoveAt(i);refresh(Math.Min(i,pins.Count-1));}});
                foreach(int dir in new[]{-1,1})Ui.B(f,dir<0?"上移":"下移",dir<0?222:313,436,82,delegate{
                    if(grid.CurrentRow==null)return;
                    int i=grid.CurrentRow.Index,j=i+dir;if(j<0||j>=pins.Count)return;
                    var p=pins[i];pins.RemoveAt(i);pins.Insert(j,p);refresh(j);
                });
                Ui.B(f,"应用路径",651,436,163,delegate{
                    prefs.Pins.RemoveAll(p=>p.Fluid==fluid.Code);prefs.Pins.AddRange(pins);Save();RenderDiagram();f.Close();
                },true);
                f.ShowDialog(this);
            }
        }
        void InitEquilibrium()
        {
            var p=phasePanel=PagePanel();
            Ui.Put(p,new Panel{BackColor=Palette.Border},234,0,1,595,AnchorStyles.Top|AnchorStyles.Bottom|AnchorStyles.Left);
            Ui.L(p,"分析条件",2,0,216,31,11,true,Palette.Ink);
            mode=Ui.C(p,0,37,218,"单点闪蒸   /   两相组成","P–T   气液相包络线","T–x–y   恒压二元平衡","P–x–y   恒温二元平衡","配比扫描   /   定温定压");
            flashPair=Ui.C(p,0,80,218,Ui.PairLabels);flashPair.SelectedIndex=4;
            frac=Ui.C(p,0,123,218,"摩尔分数","质量分数");
            resolution=Ui.Put(p,new NumericUpDown{Minimum=11,Maximum=300,Value=61},110,81,108,28);
            abHint=Ui.L(p,"采样数",0,81,103);
            flashALabel=Ui.L(p,"",0,160,218,24,9.2f,true,Ui.Ink);flashA=Ui.T(p,"",0,187,218);
            flashBLabel=Ui.L(p,"",0,226,218,24,9.2f,true,Ui.Ink);flashB=Ui.T(p,"",0,253,218);
            xy=Toggle(p,"切换到 x–y 图",0,236,218,false);
            scanProp=Ui.C(p,0,298,218,props.Where(v=>v.Key!="St"&&v.Key!="T"&&v.Key!="P").Cast<object>().ToArray());
            runVle=Ui.B(p,"计算",0,553,218,BuildEquilibrium,true,37);runVle.Anchor=LowerLeft;
            vleSummary=Ui.L(p,"",250,0,697,66,9.3f,true,Ui.Ink);vleSummary.Anchor=Ui.Wide;
            phaseGrid=Ui.Put(p,new Grid(),250,72,697,466,Ui.All);
            vleChart=Ui.Put(p,new Plot{Dots=false,Empty="选择分析方式和条件后，点击「计算」"},250,72,697,466,Ui.All);
            phaseGuide=Ui.Put(p,new GuidePanel(),250,72,697,466,Ui.All);
            phaseShare=Ui.Put(p,new Panel{Visible=false},250,72,697,42,Ui.Wide);
            phaseShare.Paint+=DrawPhaseShare;
            showVle=Ui.B(p,"查看数据",250,553,129,()=>SwitchView(true));showVle.Anchor=AnchorStyles.Left|AnchorStyles.Bottom;
            phaseCopy=Ui.B(p,"复制表格",390,553,130,delegate{
                if(phaseTable==null)throw new Exception("请先计算。");phaseTable.Copy();Status("相平衡数据已复制。");
            });phaseCopy.Anchor=AnchorStyles.Left|AnchorStyles.Bottom;
            phaseExport=Ui.B(p,"导出数据",675,553,126,()=>Export(phaseTable));phaseExport.Anchor=AnchorStyles.Right|AnchorStyles.Bottom;
            saveVle=Ui.B(p,"保存图像",812,553,134,()=>SaveImage(vleChart,"相平衡"));
            saveVle.Anchor=AnchorStyles.Right|AnchorStyles.Bottom;
            mode.SelectedIndexChanged+=delegate{ClearEquilibrium();LayoutEquilibrium(true);};
            flashPair.SelectedIndexChanged+=delegate{ClearEquilibrium();LayoutEquilibrium(true);};
            frac.SelectedIndexChanged+=delegate{
                if(mode.SelectedIndex==0)RenderFlash();else ClearEquilibrium();
            };
            resolution.ValueChanged+=delegate{ClearEquilibrium();};
            xy.CheckedChanged+=delegate{RenderSweep();};scanProp.SelectedIndexChanged+=delegate{RenderSweep();};
            flashA.TextChanged+=delegate{if(!ignoreChanges)ClearEquilibrium();};
            flashB.TextChanged+=delegate{if(!ignoreChanges)ClearEquilibrium();};
        }
        string PhasePair {get{return mode.SelectedIndex==0?Ui.Pairs[flashPair.SelectedIndex]:
            mode.SelectedIndex==2?"P":mode.SelectedIndex==3?"T":mode.SelectedIndex==4?"TP":"";}}
        void ClearEquilibrium()
        {
            equilibrium=null;phaseTable=null;sweep=null;envelope=null;
            phaseGrid.Bind(null);vleChart.Lines.Clear();vleChart.Reset();UpdateAvailability();vleSummary.Text="";
            if(page==8)SetView(true,mode.SelectedIndex==0);
        }
        void LayoutEquilibrium(bool reset)
        {
            int m=mode.SelectedIndex;
            string ab=PhasePair;
            flashPair.Visible=m==0;frac.Visible=fluid.Mix&&m!=1;
            int shift=fluid.Mix?0:43;
            flashALabel.Top=160-shift;flashA.Top=187-shift;
            flashBLabel.Top=226-shift;flashB.Top=253-shift;resolution.Visible=abHint.Visible=m!=0;
            xy.Visible=m==2||m==3;scanProp.Visible=m==4;showVle.Visible=saveVle.Visible=m!=0;
            flashALabel.Visible=flashA.Visible=ab.Length>0;
            flashBLabel.Visible=flashB.Visible=ab.Length>1;
            if(ab.Length>0)flashALabel.Text=props[ab[0]].Title;
            if(ab.Length>1)flashBLabel.Text=props[ab[1]].Title;
            if(!reset)return;
            ignoreChanges=true;
            try{
                for(int i=0;i<ab.Length;i++){
                    var p=props[ab[i]];
                    double v=p.Key=="T"?298.15:p.Key=="P"?101.325:p.Key=="Q" ? 0.5:p.Key=="H"?300:1;
                    if(m==0&&ab==Pair&&GetInput(i,out v)){}
                    else if(m==0&&ab==Pair)v=p.Key=="P"?101.325:1;
                    (i==0?flashA:flashB).Text=Number.Show(p.ToDisplay(v));
                }
            }finally{ignoreChanges=false;}
            SetView(true,m==0);
            Status(m==0&&!fluid.Mix?"纯工质闪蒸，干度按质量计。":m==0?"干度按质量计。组成基准可切换，K 值始终按摩尔分数计算。":m==1?
                "采用固定总体配比计算气液边界。横轴为温度，纵轴为绝对压力。":"请选择二元混合物。横坐标使用配方中的第一组分，端点取纯工质。");
            vleSummary.Text=m>=2?"第一组分及第二组分    "+fluid.Formula:m==0?(fluid.Mix?"输入工况，查看各组分在气液两相中的分配与衡算结果。":"纯工质闪蒸    /    "+fluid.Code):"点击计算生成气液相包络线。";
        }
        internal void BuildEquilibrium()
        {
            if(busy){CancelBatch();return;}
            int m=mode.SelectedIndex;string code=PhasePair,id=fluid.FileName;
            int count=(int)resolution.Value;bool mass=frac.SelectedIndex==1;
            ClearEquilibrium();
            double a=code.Length>0?props[code[0]].ToBase(Number.Parse(flashA.Text,"输入一")):0;
            double b=code.Length>1?props[code[1]].ToBase(Number.Parse(flashB.Text,"输入二")):0;
            if(m==0){
                try{equilibrium=RefpropNative.Query(id,code,a,b,true,true);RenderFlash();}
                catch(Exception e){vleSummary.Text="该状态点无法求解";Status(e.Message,true);}return;
            }
            if(m==1){
                var opt=new DiagramInput{File=id,Envelope=true,Count=count};
                Work(phasePanel,runVle,(token,msg)=>Analysis.Build(opt,token,msg),r=>{envelope=r;RenderEnvelope();});return;
            }
            string[] codes=RefpropNative.Describe(id).Names;
            if(codes.Length!=2){Status("二元分析需要恰好两个组分，请选 R410A 或创建二元配方。",true);vleSummary.Text="当前工质含 "+codes.Length+" 个组分。";return;}
            if(a<=0||m==4&&b<=0)throw new Exception("绝对温度和绝对压力须大于零。");
            scanA=codes[0];
            Work(phasePanel,runVle,(token,msg)=>Analysis.Sweep(codes,m==2?"PQ":m==3?"TQ":"TP",a,b,mass,count,token),
                list=>{sweep=list;RenderSweep();});
        }

        void RenderFlash()
        {
            var r=equilibrium;if(r==null)return;
            var s=r.Split;bool mass=frac.SelectedIndex==1;
            if(!fluid.Mix){
                var pure=new Sheet(fluid.Code+"  /  物性","总体","液相","气相","单位");
                foreach(string key in new[]{"T","P","D","H","S","M","Q"}.Concat(splitKeys).Concat(new[]{"St"})){
                    var prop=props[key];
                    pure.Add(prop.Name,prop.Value(r),prop.Value(s.L),prop.Value(s.V),prop.Unit);
                }
                if(r.Warnings.Count>0)pure.Add("模型信息",string.Join(" ",r.Warnings),"","","");
                phaseTable=pure;phaseGrid.Digits=prefs.Precision;phaseGrid.Bind(pure,-26,-18,-18,-18,-20);
                for(int j=1;j<4;j++)phaseGrid.Numeric(j);
                SetView(true,true);
                vleSummary.Text=fluid.Code+"    /    "+r.Phase+"     "+Val("T",r.T)+"      "+Val("P",r.P);
                Status(r.Warnings.Count>0?"有计算警告，点击查看详情。":"纯工质物性，干度按质量计。",r.Warnings.Count>0,string.Join("\r\n",r.Warnings));
                return;
            }
            Func<Composition,int,double> part=(c,i)=>c==null?double.NaN:mass?c.Mass[i]:c.Mole[i];
            string unit=mass?"质量分数":"摩尔分数";
            var table=new Sheet(fluid.Code+"  /  组分","总体 z","液相 x","气相 y","K = y/x (mol)","单位 / 基准");
            for(int i=0;i<s.Feed.Names.Length;i++){
                double k=s.Liquid==null||s.Vapor==null||s.Liquid.Mole[i]<=0?double.NaN:s.Vapor.Mole[i]/s.Liquid.Mole[i];
                table.Add(s.Feed.Names[i],part(s.Feed,i),part(s.Liquid,i),part(s.Vapor,i),k,unit);
            }
            foreach(string key in new[]{"T","P","D","H","S","M"}){
                var prop=props[key];table.Add(prop.Name,prop.Value(r),prop.Value(s.L),prop.Value(s.V),"",prop.Unit);
            }
            table.Add("质量干度",props["Q"].Value(r),"","","",props["Q"].Unit);
            table.Add("摩尔气相分率",s.Qmol,"","","","mol/mol");
            table.Add("最大摩尔衡算偏差",s.Residual,"","","","mol/mol");
            if(r.Warnings.Count>0)table.Add("模型信息",string.Join(" ",r.Warnings),"","","","");
            phaseTable=table;
            phaseGrid.Digits=prefs.Precision;phaseGrid.Bind(table,-22,-17,-17,-17,-15,-15);
            for(int j=1;j<5;j++)phaseGrid.Columns[j].MinimumWidth=j==4?116:112;
            for(int j=1;j<5;j++)phaseGrid.Numeric(j);
            SetView(true,true);
            vleSummary.Text=fluid.Code+"    /    "+r.Phase+"     "+Val("T",r.T)+"      "+Val("P",r.P)+"\r\n"+
                (Number.Valid(s.Residual)?"质量干度 "+Val("Q",r.Q)+"     摩尔气相分率 "+Format(s.Qmol)+"     最大摩尔衡算偏差 "+Format(s.Residual):
                "当前为单相状态，未列出不存在的另一相。");
            Status(r.Warnings.Count>0?"有计算警告，点击查看详情。":"液相和气相处于同一温度、压力。K = yᵢ / xᵢ 始终采用摩尔分数。",r.Warnings.Count>0,string.Join("\r\n",r.Warnings));
        }
        void RenderEnvelope()
        {
            if(envelope==null)return;
            vleChart.Lines.Clear();vleChart.XName=Axis("T");vleChart.YName=Axis("P");
            vleChart.Caption=fluid.Code+"     /     P–T   气液相包络线";
            var d=new Sheet("工质","边界",Axis("T"),Axis("P"),Axis("D"),Axis("H"),Axis("S"),"信息");
            foreach(var edge in envelope.Tracks){
                var line=new Curve{Title=fluid.Mix?TrackName(edge):"气液饱和线",Color=edge.Kind=="L"?Ui.Teal:Color.FromArgb(211,97,37),Width=2.8f};
                bool gap=false;
                foreach(var r in edge.States){
                    if(r==null){gap=true;d.Add(fluid.Code,TrackName(edge),"","","","","","未收敛");continue;}
                    line.Points.Add(new XY{X=props["T"].Value(r),Y=ConvertAxis("P",r.P),Break=gap,Note=PhaseInfo(r)});
                    d.Add(fluid.Code,TrackName(edge),props["T"].Value(r),ConvertAxis("P",r.P),props["D"].Value(r),props["H"].Value(r),props["S"].Value(r),string.Join(" ",r.Warnings));
                    gap=false;
                }
                if(fluid.Mix||edge.Kind=="L")vleChart.Lines.Add(line);
            }
            var b=envelope.Limit;
            Action<string,string,double,double,Color> mark=(name,label,t,p,color)=>{
                if(!(t>0&&p>0))return;
                var v=new XY{X=ConvertAxis("T",t),Y=ConvertAxis("P",p),Label=label};
                var dot=new Curve{Title=name,Marked=true,Color=color};dot.Points.Add(v);vleChart.Lines.Add(dot);
                d.Add(fluid.Code,name,v.X,v.Y,"","","","");
            };
            mark(b.Estimate?"估算临界点":"临界点","C",b.Critical.T,b.Critical.P,Ui.Ink);
            mark("最高凝结温度",null,b.MaxPointT,b.MaxTP,Color.MediumVioletRed);
            mark("最高凝结压力",null,b.MaxPT,b.MaxPointP,Color.RoyalBlue);
            vleSummary.Text=CriticalText(b)+"\r\n"+(fluid.Mix?"最高凝结温度   "+(b.MaxPointT>0?Val("T",b.MaxPointT):"—")+"      最高凝结压力   "+(b.MaxPointP>0?Val("P",b.MaxPointP):"—"):
                "纯流体的泡点和露点在 P–T 图上重合。");
            phaseTable=d;phaseGrid.Digits=prefs.Precision;phaseGrid.Bind(d);vleChart.Reset();SetView(true,false);
            ReportDiagram(envelope,"气液边界按固定总体配比求解。可滚轮放大临界区，双击复位。");
        }
        void RenderSweep()
        {
            if(sweep==null)return;
            bool mass=frac.SelectedIndex==1,properties=mode.SelectedIndex==4;
            string basis=mass?"质量分数":"摩尔分数",substance=scanA+" "+basis;
            string input=mode.SelectedIndex==2?"P":"T";
            var prop=properties?(Property)scanProp.SelectedItem:props[input=="P"?"T":"P"];
            var table=new Sheet(new[]{"工质",substance+(properties?" (投料 z)":" (液相输入 x)"),"液相 x","气相 y","K₁ (mol)","相态"}.Concat(
                (properties?props.Where(v=>v.Key!="St"):props.Where(v=>"T,P".Split(',').Contains(v.Key))).Select(v=>v.Title)).Concat(new[]{"信息"}).ToArray());
            var line1=new Curve{Title=properties?prop.Name:xy.Checked?"平衡组成":"泡点  x",Color=Ui.Teal,Width=2.4f};
            var line2=new Curve{Title="露点  y",Color=Color.FromArgb(204,90,36),Width=2.4f};
            vleChart.Lines.Clear();
            vleChart.XName=substance+(properties?"  z":xy.Checked?"  x":"  x / y");
            vleChart.YName=!properties&&xy.Checked?substance+"  y":prop.Key=="P"?Axis("P"):prop.Title;
            bool gap=false;
            var warnings=new HashSet<string>();
            foreach(var row in sweep){
                var r=row.State;double k=double.NaN;
                string note=row.Error??string.Join(" ",r.Warnings);
                if(note!="")warnings.Add(note);
                if(r!=null&&r.Split.Liquid!=null&&r.Split.Vapor!=null&&row.Fraction>0&&r.Split.Liquid.Mole[0]>0)
                    k=r.Split.Vapor.Mole[0]/r.Split.Liquid.Mole[0];
                var body=new List<object>{fluid.Code,row.Fraction,row.X,row.Y,k,r==null?"失败":r.Phase};
                foreach(var p in props.Where(col=>properties?col.Key!="St":col.Key=="T"||col.Key=="P"))body.Add(p.Value(r));
                body.Add(note);table.Add(body.ToArray());
                double v=r!=null&&prop.Key=="P"?ConvertAxis("P",r.P):prop.Value(r);
                if(!Number.Valid(v)||!properties&&(!Number.Valid(row.X)||!Number.Valid(row.Y))){gap=true;continue;}
                string tip="x = "+Format(row.X)+"     y = "+Format(row.Y)+"\r\n"+PhaseInfo(r);
                line1.Points.Add(new XY{X=properties?row.Fraction:row.X,Y=!properties&&xy.Checked?row.Y:v,Break=gap,Note=tip});
                if(!properties&&!xy.Checked)line2.Points.Add(new XY{X=row.Y,Y=v,Break=gap,Note=tip});
                gap=false;
            }
            if(!properties&&xy.Checked){
                var refLine=new Curve{Title="y = x",Color=Ui.Muted,Pattern=1,Width=1};
                refLine.Points.Add(new XY());refLine.Points.Add(new XY{X=1,Y=1});vleChart.Lines.Add(refLine);
            }
            if(line1.Points.Count>0)vleChart.Lines.Add(line1);if(line2.Points.Count>0)vleChart.Lines.Add(line2);
            phaseTable=table;phaseGrid.Digits=prefs.Precision;phaseGrid.Bind(table);vleChart.Reset();SetView(true,false);
            int failed=sweep.Count(r=>r.State==null);
            var first=sweep.First(r=>r.State!=null).State;
            string condition=fluid.Formula+"    /    "+(input=="P"?Val("P",first.P):Val("T",first.T))+(properties?"     "+Val("P",first.P):"");
            vleChart.Caption=condition+"     /     "+(!properties&&xy.Checked?"x–y":Locale.Option(mode));
            vleSummary.Text=condition+
                "     ·     有效 "+(sweep.Count-failed)+" / "+sweep.Count+"\r\n"+(properties?"横坐标为投料中第一组分占比。缺失或不适用的值按断点处理。":"每次给定液相组成 x，求同一平衡状态的气相组成 y。端点使用纯流体。");
            Status(warnings.Count>0?"存在警告或失败点，点击查看详情。":line1.Points.Count==0?"此条件下所选物性没有可用值，请换一个参数。":"分数范围为 0 至 1。切换数据表可查看配对的平衡点。",warnings.Count>0,string.Join("\r\n",warnings.Take(20)));
        }
    }
}



