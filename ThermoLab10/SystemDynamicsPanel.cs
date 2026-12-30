using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace RefpropQuery
{
    internal sealed partial class QueryForm
    {
        sealed class DynamicsView
        {
            internal string Title;
            internal Sheet Data;
            internal Action<Plot> Draw;
        }
        sealed class DynamicsOutput
        {
            internal string Summary,Note;
            internal StageResult Cascade,Flash;
            internal string FlashFile;
            internal List<DynamicsView> Views=new List<DynamicsView>();
            internal void Add(string title,Sheet data,Action<Plot> draw=null)
            {
                Views.Add(new DynamicsView{Title=title,Data=data,Draw=draw});
            }
            internal void History(string title,Sheet data,int left,int right,double marker=double.NaN)
            {
                Add(title,data,delegate(Plot p){
                    p.XName=data.Header[0];p.YName=data.Header[left];p.RName=data.Header[right];
                    foreach(int col in new[]{left,right}){
                        var curve=new Curve{Title=data.Header[col],Right=col==right,Color=p.Colors[p.Lines.Count],Width=2.4f};
                        double prior=0;
                        foreach(var row in data.Rows){
                            double x=(double)row[0],y=(double)row[col];
                            if(!Number.Valid(y))continue;
                            if(data.Header[col]=="开机 0/1" && curve.Points.Count>0 && prior!=y)
                                curve.Points.Add(new XY{X=x,Y=prior});
                            curve.Points.Add(new XY{X=x,Y=y});prior=y;
                            if(x==marker && col==left){
                                var point=new Curve{Title="最佳触发",Marked=true,Color=p.Colors[2]};
                                point.Points.Add(new XY{X=x,Y=y,Label=Number.Show(x,5)+" min"});p.Lines.Add(point);
                            }
                        }
                        p.Lines.Add(curve);
                    }
                });
            }
        }
        sealed class DynamicsInputs
        {
            internal Panel Host;
            internal List<TextBox> Boxes=new List<TextBox>();
            internal List<Label> Labels=new List<Label>();
            internal Button Tab;
            internal ComboBox Mode,Option;
            internal Fluid[] Fluids=new Fluid[2];
            internal Button[] Pickers=new Button[2];
            internal DynamicsOutput Result;
            internal int Top;
            internal ComboBox Choice(params string[] choices)
            {
                var c=Ui.C(Host,0,Top,249,choices);Top+=36;return c;
            }
            internal void Fields(string names,params double[] values)
            {
                string[] list=names.Split('|');
                for(int j=0;j<values.Length;j++){
                    Labels.Add(Ui.L(Host,list[j],1,Top,149,27,9,false,Ui.Ink));
                    Boxes.Add(Ui.T(Host,Number.Show(values[j]),154,Top,95));Top+=32;
                }
            }
            internal double Get(int i){return Number.Parse(Boxes[i].Text,Labels[i].Text);}
            internal void Set(int i,double v){Boxes[i].Text=Number.Show(v);}
            internal void Enable(int i,bool enabled){Labels[i].Enabled=Boxes[i].Enabled=enabled;}
        }
        readonly DynamicsInputs[] dynamics=new DynamicsInputs[5];
        internal Panel dynamicsPanel;
        int dynamicsIndex;
        internal ComboBox dynamicsView;
        Label dynamicsHeading;
        internal Plot dynamicsPlot;
        internal Grid dynamicsGrid;
        Button dynamicsRun,dynamicsImage,dynamicsExport;
        Label dynamicsSummary,dynamicsNote;
        StageResult lastCascade,lastFlash;
        string lastFlashFile;
        internal ComboBox DynamicsMode {get{return dynamics[dynamicsIndex].Mode;}}
        CycleResult chargeSource;
        static string D5(double x){return Number.Show(x,6);}

        internal Button[] chargeSections=new Button[4];
        internal Button ChargePicker {get{return dynamics[0].Pickers[0];}}
        Fluid DynamicsFluid(){
            var d=dynamics[dynamicsIndex];
            if(dynamicsIndex!=0||d.Mode.SelectedIndex==1)return d.Fluids[0];
            int source=d.Mode.SelectedIndex;
            if(source==0)return cycle==null?null:cycleFluid;
            string file=source==4?lastFlashFile:lastCascade==null?null:
                (source==2?lastCascade.Lower:lastCascade.Upper).Spec.Code;
            return all.FirstOrDefault(f=>f.FileName==file||f.Code==file);
        }
        string DynamicsCaption(){
            var f=DynamicsFluid();var d=dynamics[dynamicsIndex];
            string code=f==null?"待求解":f.Code;
            if(dynamicsIndex==0)return new[]{"关联循环","独立算例","关联低温级","关联高温级","关联双级"}[d.Mode.SelectedIndex]+" · "+code+" ▾";
            if(dynamicsIndex==1&&d.Mode.SelectedIndex==0)return "低温级 · "+code+" ▾";
            return "循环工质 · "+code+" ▾";
        }
        void GroupCharge(DynamicsInputs d){
            string[] groups={"换热器与管路容积","容器与液位","管径与并联","油与安装环境"};
            int[][] keys={new[]{0,1,2,3,4,15,16,17},new[]{5,6,7,8},new[]{9,10},new[]{11,12,13,14}};
            var open=new[]{true,false,false,false};
            Action layout=delegate{
                var host=d.Host;
                int offset=-host.AutoScrollPosition.Y;
                host.SuspendLayout();host.AutoScrollPosition=Point.Empty;
                int y=108;
                for(int j=0;j<4;j++){
                    var button=chargeSections[j];
                    button.Text=(open[j]?"−   ":"+   ")+groups[j];button.Top=y;y+=36;
                    foreach(int k in keys[j]){
                        d.Labels[k].Visible=d.Boxes[k].Visible=open[j];
                        if(!open[j])continue;
                        d.Labels[k].Top=d.Boxes[k].Top=y;y+=32;
                    }
                }
                host.AutoScrollMinSize=new Size(0,y);
                host.ResumeLayout(true);host.AutoScrollPosition=new Point(0,offset);
            };
            for(int i=0;i<4;i++){
                int j=i;
                chargeSections[i]=Ui.B(d.Host,"",0,0,249,()=>{open[j]=!open[j];layout();},false,31);
            }
            layout();
        }
        void AddPicker(DynamicsInputs d,int i,string id,string prefix)
        {
            d.Fluids[i]=FindFluid(id);
            var b=d.Pickers[i]=Ui.B(d.Host,"",0,d.Top,249,delegate{
                bool linked=d==dynamics[0]&&d.Mode.SelectedIndex!=1;
                var picked=Pick(new[]{linked?(DynamicsFluid()??d.Fluids[i]):d.Fluids[i]},false);
                if(picked==null)return;
                d.Fluids[i]=picked[0];
                if(linked)d.Mode.SelectedIndex=1;
                string caption=d==dynamics[1]&&i==0&&d.Mode.SelectedIndex!=0?"两级共用   ":prefix;
                d.Pickers[i].Text=caption+picked[0].Code+"    ▾";
                InvalidateDynamics(d);FormatFluid();
                if(linked)Status("已切到独立算例，原循环结果保留。可用左侧第一项重新关联。");
            },false,30);
            b.AutoEllipsis=true;b.Text=prefix+id+"    ▾";d.Top+=36;
        }
        void ReplaceRecipeReferences(Fluid removed){
            var replacement=FindFluid("R134A");
            if(networkFluid==removed||netDraft!=null&&netDraft.Streams.Any(a=>a.File==removed.FileName))
                RestoreNetwork(null,1);
            if(advFluid==removed){advFluid=replacement;ClearAdvanced();}
            if(candidates.Contains(removed)){
                candidates=candidates.Select(x=>x==removed?replacement:x).Distinct().ToList();comparisons=null;
            }
            if(designFluid==removed)SetDesignFluid(replacement);
            if(benchmark.SelectedItem==removed)benchmark.SelectedItem=replacement;
            foreach(var d in dynamics)for(int i=0;i<d.Fluids.Length;i++)if(d.Fluids[i]==removed){
                d.Fluids[i]=replacement;
                d.Pickers[i].Text=d.Pickers[i].Text.Replace(removed.Code,replacement.Code);
                InvalidateDynamics(d);
            }
            lastCascade=lastFlash=null;chargeSource=null;InvalidateDynamics(dynamics[0]);
        }
        void InitDynamics()
        {
            var p=dynamicsPanel=PagePanel();
            var tabs=Ui.Put(p,new TableLayoutPanel{ColumnCount=dynamics.Length,RowCount=1,Margin=Padding.Empty},0,0,947,42,Ui.Wide);
            string[] names={"充注量分布","双级与复叠","结霜与除霜","拉温与启停","定充注量变工况漂移"};
            for(int i=0;i<dynamics.Length;i++){
                int index=i;
                var d=dynamics[i]=new DynamicsInputs();
                tabs.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100f/dynamics.Length));
                d.Tab=Ui.B(tabs,names[i],0,0,150,delegate{SelectDynamics(index);});
                d.Tab.Dock=DockStyle.Fill;d.Tab.Margin=new Padding(0,0,4,3);
                d.Host=Ui.Put(p,new Panel{AutoScroll=true,Visible=false},0,55,273,488,Ui.All & ~AnchorStyles.Right);
            }
            InitDrift(dynamics[4]);
            var charge=dynamics[0];
            charge.Mode=charge.Choice("沿用「制冷循环」求解结果","独立算例 · 下方工质","复叠结果 · 低温级","复叠结果 · 高温级","双级结果 · 闪蒸中冷");
            AddPicker(charge,0,"R32","算例工质   ");
            charge.Option=charge.Choice(ChargeEstimator.Models);charge.Option.SelectedIndex=1;
            charge.Fields("冷凝器 L|蒸发器 L|吸气管 L|排气管 L|液体管 L|储液器 L|气液分离器 L|储液器液位 %|分离器液位 %|管内径 mm|并联管数|油量 kg|溶解量 kg/kg 油|房间面积 m²|安装高度 m|吸气管远端 ΔT K|排气管远端 ΔT K|液体管远端 ΔT K",
                1.8,2.4,.6,.25,.3,.5,.35,50,5,8,4,0,.08,20,1.8,0,0,0);
            GroupCharge(charge);
            Locale.Tip(tips,charge.Pickers[0],"选择工质后使用独立算例，原制冷循环保持不变。取消选择可保留关联。");
            charge.Mode.SelectedIndexChanged+=delegate{
                charge.Labels[6].Text=charge.Mode.SelectedIndex==4?"闪蒸中冷器 L":"气液分离器 L";
                charge.Labels[8].Text=charge.Mode.SelectedIndex==4?"中冷器液位 %":"分离器液位 %";};

            var stage=dynamics[1];
            stage.Mode=stage.Choice("双工质复叠","双级 · 完全中冷","双级 · 不完全中冷");
            AddPicker(stage,0,"R23","低温级   ");AddPicker(stage,1,"R134A","高温级   ");
            stage.Option=stage.Choice("自动寻优 · 最大 COP","手动指定中间工况");
            stage.Fields("蒸发温度 °C|冷凝温度 °C|复叠夹点 K|低温级冷凝 °C|中间绝压 kPa|目标制冷量 kW|外端过热 K|外端过冷 K|等熵效率 %|驱动效率 %",
                -50,35,5,-16,340,10,5,3,75,92);
            Action mode=delegate{
                bool cas=stage.Mode.SelectedIndex==0,manual=stage.Option.SelectedIndex==1;
                stage.Pickers[1].Enabled=cas;stage.Enable(2,cas);stage.Enable(3,manual && cas);stage.Enable(4,manual && !cas);
            };
            stage.Mode.SelectedIndexChanged+=delegate{
                bool cas=stage.Mode.SelectedIndex==0;
                stage.Fluids[0]=FindFluid(cas?"R23":"R134A");
                stage.Pickers[0].Text=(cas?"低温级   ":"两级共用   ")+stage.Fluids[0].Code+"    ▾";
                stage.Set(0,cas?-50:-25);mode();
            };
            stage.Option.SelectedIndexChanged+=delegate{mode();};mode();
            var frost=dynamics[2];
            AddPicker(frost,0,"R134A","循环工质   ");
            frost.Fields("干球温度 °C|相对湿度 %|迎面风量 m³/h|翅片面积 m²|净片距 mm|运行时长 min|步长 min|除霜时长 min|除霜电功率 kW|反向取热 kW|冷凝温度 °C|每转排量 cm³",
                2,85,2400,24,3,120,1,5,2,0,40,70);
            var load=dynamics[3];
            load.Mode=load.Choice("冷库降温","水箱加热");AddPicker(load,0,"R134A","循环工质   ");
            load.Fields("热容 kJ/K|围护 UA kW/K|环境温度 °C|初始负载 °C|目标温度 °C|回差半宽 K|最短开 / 停 s|启动时间常数 s|时长 min|步长 s|每转排量 cm³|两端逼近温差 K",
                1000,.06,25,16,3,1,180,45,180,30,60,7);
            load.Mode.SelectedIndexChanged+=delegate{
                double[] v=load.Mode.SelectedIndex==0?new[]{1000,.06,25,16,3}:new[]{850,.045,12,20,48};
                for(int i=0;i<v.Length;i++)load.Set(i,v[i]);
            };
            Ui.Put(p,new Panel{BackColor=Ui.Line},280,53,1,540,Ui.All & ~AnchorStyles.Right);
            dynamicsRun=Ui.B(p,"开始计算",0,552,250,RunDynamics,true,39);dynamicsRun.Anchor=LowerLeft;
            dynamicsView=Ui.C(p,297,55,237);
            dynamicsHeading=Ui.L(p,"",297,53,237,33,11,true,Palette.Ink);
            dynamicsImage=Ui.B(p,"保存图像",714,53,108,SaveDynamics);dynamicsImage.Anchor=Ui.Right;
            dynamicsExport=Ui.B(p,"导出数据",831,53,114,()=>Export(CurrentSheet()));dynamicsExport.Anchor=Ui.Right;
            dynamicsSummary=Ui.L(p,"",297,97,648,62,10,true,Ui.Teal);
            dynamicsSummary.Anchor=Ui.Wide;dynamicsSummary.BackColor=Ui.Pale;dynamicsSummary.Padding=new Padding(10,0,5,0);
            dynamicsPlot=Ui.Put(p,new Plot{Dots=false},297,166,648,357,Ui.All);
            dynamicsGrid=Ui.Put(p,new Grid(),297,166,648,357,Ui.All);
            dynamicsNote=Ui.L(p,"",297,527,648,65,9);dynamicsNote.Anchor=LowerLeft|AnchorStyles.Right;
            dynamicsNote.Click+=delegate{if(dynamicsNote.Text!="")Locale.Message(this,dynamicsNote.Text,"模型说明");};
            dynamicsView.SelectedIndexChanged+=delegate{DrawDynamics();};
            foreach(var d in dynamics){
                foreach(var box in d.Boxes)box.TextChanged+=delegate{InvalidateDynamics(d);};
                foreach(var box in new[]{d.Mode,d.Option})if(box!=null)box.SelectedIndexChanged+=delegate{InvalidateDynamics(d);};
            }
        }
        void InvalidateDynamics(DynamicsInputs d)
        {
            d.Result=null;
            if(page==12 && dynamics[dynamicsIndex]==d)ShowDynamics();
        }
        void DynamicsPage()
        {
            if(chargeSource!=cycle && dynamics[0].Mode.SelectedIndex==0)dynamics[0].Result=null;
            SelectDynamics(dynamicsIndex);AcceptButton=dynamicsRun;
        }
        internal void SelectDynamics(int index)
        {
            dynamicsIndex=index;
            for(int i=0;i<dynamics.Length;i++){
                var d=dynamics[i];d.Host.Visible=i==index;
                ((ModernButton)d.Tab).Pill=true;
                d.Tab.BackColor=i==index?Ui.Teal:Palette.Surface;d.Tab.ForeColor=i==index?Color.White:Palette.Body;
            }
            ShowDynamics();
            Status("参数使用标注的工程单位。下方说明可点击展开，图表支持缩放、悬停与双击复位。");
        }
        DynamicsView CurrentDynamics()
        {
            var result=dynamics[dynamicsIndex].Result;
            return result==null || dynamicsView.SelectedIndex<0?null:result.Views[dynamicsView.SelectedIndex];
        }
        void ShowDynamics()
        {
            var d=dynamics[dynamicsIndex];var r=d.Result;
            if(dynamicsIndex==0){
                d.Pickers[0].Text=d.Mode.SelectedIndex==1?"独立工质   "+d.Fluids[0].Code+"    ▾":"换工质并使用独立算例  ▾";
            }
            if(page==12)FormatFluid();
            dynamicsView.Items.Clear();
            dynamicsView.Visible=r!=null;
            dynamicsHeading.Visible=r==null;
            dynamicsHeading.Text=Locale.Raw(d.Tab);
            dynamicsView.Enabled=dynamicsExport.Enabled=r!=null;
            if(r==null){
                string[] hints={"选择已求解的单级、双级或复叠循环，也可运行独立算例。","复叠模式独立选择两种工质。双级中冷共用一种纯工质。","逐步求解湿空气与蒸发器的热平衡，比较各触发时刻。","按温控回差和最短开停时间，积分负载温度与耗电量。","先标定额定充注量，再改变工况或选择扫描。"};
                dynamicsSummary.Text=hints[dynamicsIndex];
                if(dynamicsIndex==0 && d.Mode.SelectedIndex==0)
                    dynamicsSummary.Text=cycle==null?"请先计算「制冷循环」，或选择独立算例。":"已载入 "+cycle.Spec.Code+"    "+D5(cycle.Cold)+" kW    ·    "+D5(cycle.Flow)+" kg/s";
                dynamicsNote.Text=new[]{"独立算例采用蒸发 0 °C、冷凝 40 °C、制冷量 10 kW。油量填 0 可忽略溶解量。","复叠器两端采用饱和液体和饱和蒸气。中间绝压仅用于双级模式。","除霜期间停止供热。反向取热填 0 表示仅计停机和耗电。","开机时制冷或制热能力按指数建立，停机时两侧压力按 90 s 时间常数均压。","标定按当前外侧条件、转速、两器 UA 及基准过冷度计算。改变硬件或工质后请重新标定。"}[dynamicsIndex];
                DrawDynamics();return;
            }
            dynamicsSummary.Text=r.Summary;dynamicsNote.Text=r.Note;
            foreach(var v in r.Views)dynamicsView.Items.Add(v.Title);
            dynamicsView.SelectedIndex=0;
        }
        void DrawDynamics()
        {
            var v=CurrentDynamics();var p=dynamicsPlot;
            dynamicsImage.Visible=v!=null && v.Draw!=null;
            dynamicsGrid.Visible=v!=null && v.Draw==null;p.Visible=!dynamicsGrid.Visible;
            dynamicsGrid.BindEngineering(dynamicsGrid.Visible?v.Data:null,1);
            p.Categories=false;p.Empty="设置左侧参数后，点击「开始计算」";p.Lines.Clear();p.LogY=false;p.RName="";
            if(v!=null && v.Draw!=null){p.Caption=v.Title+"    "+Locale.Raw(dynamicsSummary).Split('\n')[0].Trim();v.Draw(p);}
            p.Reset();
        }
        void SaveDynamics()
        {
            using(var dlg=new SaveFileDialog{Filter=Locale.T("高清 PNG|*.png|矢量 SVG|*.svg|PDF 文档|*.pdf"),FileName="ThermoLab_"+Locale.FileTitle(dynamics[dynamicsIndex].Tab.Text)})
                if(dlg.ShowDialog(this)==DialogResult.OK)dynamicsPlot.Save(dlg.FileName);
        }

        internal void RunDynamics()
        {
            if(busy){CancelBatch();return;}
            if(dynamicsIndex==4){RunDrift(false);return;}
            var d=dynamics[dynamicsIndex];Func<int,double> n=d.Get;
            Func<CancellationToken,Action<string>,DynamicsOutput> compute;
            string id=d.Fluids[0].FileName;
            if(dynamicsIndex==0){
                int source=d.Mode.SelectedIndex;
                var flash=source==4?lastFlash:null;
                var c=source==0?cycle:source==1 || source==4 || lastCascade==null?null:source==2?lastCascade.Lower:lastCascade.Upper;
                if(c==null && source!=1 && flash==null)throw new ArgumentException("选定的循环尚未求解。");
                if(source==0){id=cycleFluid.FileName;chargeSource=c;}
                if(source>=2)id=source==4?lastFlashFile:c.Spec.Code;
                if(n(10)!=Math.Truncate(n(10)) || n(10)<1 || n(10)>int.MaxValue)throw new ArgumentException("并联管数须为正整数。");
                var s=new ChargeSpec{Volumes=Enumerable.Range(0,7).Select(n).ToArray(),Receiver=n(7)/100,Separator=n(8)/100,
                    Diameter=n(9),Circuits=(int)n(10),OilKg=n(11),Solubility=n(12),Area=n(13),Height=n(14),LineDeltaT=new[]{n(15),n(16),n(17)},Model=(VoidModel)d.Option.SelectedIndex};
                compute=(t,msg)=>ChargeOutput(id,source==1?new CycleSolver(id,t).Run(new CycleSpec{Code=id},false):c,s,t,flash);
            }else if(dynamicsIndex==1){
                bool cas=d.Mode.SelectedIndex==0,auto=d.Option.SelectedIndex==0;
                var s=new StageSpec{Cascade=cas,Complete=d.Mode.SelectedIndex==1,LowFile=id,HighFile=d.Fluids[1].FileName,
                    Auto=auto,Evap=n(0),Cond=n(1),Gap=cas?n(2):5,Mid=auto?0:n(cas?3:4),Cold=n(5),SH=n(6),SC=n(7),Efficiency=n(8),Drive=n(9)};
                compute=(t,msg)=>StageOutput(s,new StageSolver(t).Run(s,cas));
            }else if(dynamicsIndex==2){
                var s=new FrostSpec{File=id,Air=n(0),RH=n(1),Volume=n(2),Area=n(3),Pitch=n(4),Minutes=n(5),Step=n(6),
                    Defrost=n(7),WattsKW=n(8),ReverseKW=n(9),Cond=n(10),Displacement=n(11)};
                compute=(t,msg)=>FrostOutput(new DynamicsSolver(t,msg).Frost(s));
            }else{
                var s=new LoadSpec{File=id,Heating=d.Mode.SelectedIndex==1,Capacity=n(0),Leak=n(1),Ambient=n(2),Initial=n(3),Set=n(4),
                    Band=n(5),Interval=n(6),Startup=n(7),Minutes=n(8),Step=n(9),Displacement=n(10),Approach=n(11)};
                compute=(t,msg)=>LoadOutput(new DynamicsSolver(t,msg).Load(s));
            }
            InvalidateDynamics(d);
            Work(dynamicsPanel,dynamicsRun,compute,r=>{
                d.Result=r;
                int source=dynamics[0].Mode.SelectedIndex;
                if(r.Cascade!=null){lastCascade=r.Cascade;if(source==2 || source==3)dynamics[0].Result=null;}
                if(r.Flash!=null){lastFlash=r.Flash;lastFlashFile=r.FlashFile;if(source==4)dynamics[0].Result=null;}
                ShowDynamics();Status("计算完成。页内可导出当前数据，在「本页体检」中导出完整 Excel 或 PDF 报告。");
            });
        }

        internal Button driftCalibrate;
        internal CheckBox driftFast;
        internal TextBox DriftMass {get{return dynamics[4].Boxes[0];}}
        void InitDrift(DynamicsInputs d)
        {
            d.Mode=d.Choice("单工况 · 3×3 对比","环境温度扫描 · °C","压缩机转速扫描 · rpm");
            AddPicker(d,0,"R134A","循环工质   ");
            d.Option=d.Choice(ChargeEstimator.Models);d.Option.SelectedIndex=1;
            driftFast=Ui.Put(d.Host,new CheckBox{Text="Hermite 初值 · 原生 EOS 精算"},0,d.Top,249,30);
            d.Top+=34;
            driftCalibrate=Ui.B(d.Host,"按当前工况标定额定充注量",0,d.Top,249,()=>RunDrift(true),false,32);
            d.Top+=38;
            d.Fields("总充注量 kg|固定过冷基准 K|环境温度 °C|转速 rpm|扫描起点|扫描终点|扫描点数|排量 cm³/rev|吸气过热 K|蒸发 UA kW/K|冷凝 UA kW/K|蒸发外侧入口 °C|蒸发热容流率 kW/K|冷凝热容流率 kW/K|蒸发初值 °C|冷凝初值 °C|等熵效率 %|容积效率 %|驱动效率 %|辅机 kW",
                1.38396268,5,25,2900,15,45,7,80,5,.8,.7,12,2.1,2.8,0,40,75,82,92,.15);
            d.Fields("冷凝器 L|蒸发器 L|吸气管 L|排气管 L|液体管 L|储液器 L|气液分离器 L|储液器液位 %|分离器液位 %|管内径 mm|并联管数|油量 kg|溶解量 kg/kg 油",
                3.5,1.8,.4,.25,.12,.2,.25,50,5,8,4,0,.08);
            Action range=delegate{
                for(int i=4;i<=6;i++)d.Enable(i,d.Mode.SelectedIndex!=0);
                driftFast.Enabled=d.Mode.SelectedIndex!=0 && d.Option.SelectedIndex!=(int)VoidModel.RouhaniAxelsson;
                bool rpm=d.Mode.SelectedIndex==2;
                d.Set(4,rpm?1800:15);d.Set(5,rpm?4200:45);
            };
            d.Option.SelectedIndexChanged+=delegate{driftFast.Enabled=d.Mode.SelectedIndex!=0 && d.Option.SelectedIndex!=(int)VoidModel.RouhaniAxelsson;};
            d.Mode.SelectedIndexChanged+=delegate{range();};range();
        }
        void RunDrift(bool calibrate)
        {
            if(busy){CancelBatch();return;}
            var d=dynamics[4];Func<int,double> v=d.Get;
            string id=d.Fluids[0].FileName;
            var s=new CycleSpec{Code=id,Mode=3,SC=v(1),Sink=v(2),Rpm=v(3),Target=v(7),SH=v(8),UE=v(9),UC=v(10),
                Source=v(11),CE=v(12),CC=v(13),Low=v(14),High=v(15),Isen=v(16),Vol=v(17),Drive=v(18),Aux=v(19)};
            var g=new ChargeSpec{Volumes=Enumerable.Range(20,7).Select(v).ToArray(),Receiver=v(27)/100,Separator=v(28)/100,
                Diameter=v(29),Circuits=Whole(v(30)),OilKg=v(31),Solubility=v(32),Model=(VoidModel)d.Option.SelectedIndex};
            bool speed=d.Mode.SelectedIndex==2,scan=!calibrate && d.Mode.SelectedIndex!=0;
            double from=scan?v(4):0,to=scan?v(5):0,mass=calibrate?0:v(0);
            int count=scan?Whole(v(6)):1;
            bool fast=MapsEnabled&&scan&&driftFast.Enabled&&driftFast.Checked;
            if(scan && count<2)throw new ArgumentException("扫描至少需要两个点。");
            InvalidateDynamics(d);
            Work<List<DriftRow>>(dynamicsPanel,dynamicsRun,(token,msg)=>{
                var solver=new ChargeDrivenSolver(id,g,token);
                if(calibrate){
                    var rated=solver.Calibrate(s);
                    return new List<DriftRow>{new DriftRow{X=speed?s.Rpm:s.Sink,Ideal=rated,Actual=rated}};
                }
                return solver.Scan(s,mass,speed,from,to,count,msg,fast);
            },rows=>{
                if(calibrate){
                    mass=rows[0].Actual.Inventory.Total;
                    DriftMass.Text=Number.Show(mass,12);
                }
                d.Result=DriftOutput(rows,speed,calibrate,mass,id,g.Model);
                ShowDynamics();Status(calibrate?"已写入额定充注量。改变环境或转速后运行对比。":"漂移计算完成，可切换视图或导出报告。");
            });
        }
        static DynamicsOutput DriftOutput(List<DriftRow> rows,bool speed,bool calibrated,double mass,string id,VoidModel model)
        {
            var data=new Sheet(speed?"转速 rpm":"环境 °C","定充注 SC K","定过冷 SC K","定充注 COP","定过冷 COP",
                "定充注高压 kPa","定过冷高压 kPa","定充注低压 kPa","定过冷低压 kPa","蒸发 °C","冷凝 °C","充注 kg",
                "定过冷所需 kg","液位 %","阀前干度","蒸发夹点 K","冷凝夹点 K","蒸发 UA 偏差","冷凝 UA 偏差","充注偏差","迭代数","诊断");
            foreach(var row in rows){
                var a=row.Actual;var c=a.Cycle;var b=row.Ideal;
                data.Add(row.X,a.SC,b.SC,c.COP,b.Cycle.COP,c.C.P,b.Cycle.C.P,c.A.P,b.Cycle.A.P,a.Te,a.Tc,
                    a.Inventory.Total,b.Inventory.Total,a.Fill*100,a.Quality,c.Evap.Pinch,c.Cond.Pinch,
                    a.Residual[0],a.Residual[1],a.Residual[2],a.Iterations,a.Diagnostic);
            }
            var first=rows[0].Actual;var last=rows.Last().Actual;
            var warnings=string.Join("  ",rows.Select(x=>x.Actual.Diagnostic).Where(t=>t!="").Distinct());
            var o=new DynamicsOutput{Summary=(calibrated?"已标定  ":"定充注  ")+FluidLabel(id)+"   "+D5(mass)+" kg   "+
                ChargeEstimator.Models[(int)model]+"\r\n"+(rows.Count==1?"过冷 "+D5(first.SC)+" K    COP "+D5(first.Cycle.COP)+
                "    蒸发 / 冷凝 "+D5(first.Te)+" / "+D5(first.Tc)+" °C":
                rows.Count+" 点    过冷 "+D5(first.SC)+" → "+D5(last.SC)+" K    COP "+D5(first.Cycle.COP)+" → "+D5(last.Cycle.COP)),
                Note=(warnings.Length>0?warnings+"。详见诊断列。\r\n":"")+"基准曲线保持指定过冷度，两条曲线均匹配两器 UA。"+
                    " 储液器按给定液位计算，过冷消失后先排空再求阀前干度。"};
            o.Add(calibrated?"额定标定":rows.Count>1?"漂移数据":"单点对比",data);
            if(rows.Count>1){
                o.Add("过冷度漂移",data,p=>ComponentPlot(p,data,"过冷度 / K",1,2));
                o.Add("制冷 COP 对比",data,p=>ComponentPlot(p,data,"制冷 COP",3,4));
                o.Add("高低压漂移",data,p=>ComponentPlot(p,data,"绝压 / kPa",5,6,7,8));
            }else{
                var single=new Sheet("指标","固定充注量","固定过冷度");
                for(int i=1;i<=7;i+=2)single.Add(data.Header[i].Replace("定充注",""),data.Rows[0][i],data.Rows[0][i+1]);
                single.Add("充注量 kg",first.Inventory.Total,rows[0].Ideal.Inventory.Total);
                o.Add("性能对照",single);
                var inventory=new Sheet("部件","定充注 kg","定过冷 kg");
                for(int i=0;i<8;i++)inventory.Add(ChargeEstimator.Names[i],first.Inventory.Kg[i],rows[0].Ideal.Inventory.Kg[i]);
                o.Add("部件滞留量",inventory,p=>{
                    p.XName="部件序号";p.YName="质量 / kg";
                    for(int j=1;j<=2;j++){
                        var line=new Curve{Title=inventory.Header[j],Color=p.Colors[j-1],Width=2.3f,Marked=true};
                        for(int i=0;i<8;i++)line.Points.Add(new XY{X=i+1,Y=(double)inventory.Rows[i][j],Note=ChargeEstimator.Names[i]});
                        p.Lines.Add(line);
                    }
                });
                o.Add("部件充注明细",inventory);
            }
            return o;
        }
        static string FluidLabel(string id)
        {
            return id.StartsWith("@")?"自定义混合物":System.IO.Path.GetFileNameWithoutExtension(id);
        }
        static DynamicsOutput ChargeOutput(string id,CycleResult c,ChargeSpec s,CancellationToken token,StageResult flash)
        {
            var r=ChargeEstimator.Run(id,c,s,token,flash);
            var d=new DynamicsOutput{Summary=FluidLabel(id)+"    "+D5(r.Total*1000)+" g   /   "+D5(r.Total)+" kg    ·    "+ChargeEstimator.Models[(int)s.Model]+
                "\r\n"+(flash==null?"质量通量 ":"蒸发 / 冷凝通量 ")+D5(r.Flux)+(flash==null?"":" / "+D5(r.CondFlux))+" kg/(m²·s)     两相区液体 "+D5(r.LiquidKg*1000)+" g",
                Note=r.Notice+"\r\n换热器按单位容积等热流积分，连接管等压，远端 ΔT 相对循环状态点，静态容器按液位计算。"};
            var table=new Sheet("部件","充注量 g","占比 %","容积 L","充注量 kg","模型");
            var names=(string[])ChargeEstimator.Names.Clone();
            if(flash!=null)names[6]="闪蒸中冷器";
            for(int i=0;i<8;i++)table.Add(names[i],1000*r.Kg[i],100*r.Kg[i]/r.Total,
                i==7?double.NaN:s.Volumes[i],r.Kg[i],ChargeEstimator.Models[(int)s.Model]);
            table.Add("合计",1000*r.Total,100.0,s.Volumes.Sum(),r.Total,FluidLabel(id));
            d.Add("充注量分布",table,delegate(Plot p){
                p.XName="制冷剂质量 / g";p.YName="";p.Categories=true;
                int rank=8;
                foreach(int i in Enumerable.Range(0,8).OrderByDescending(index=>r.Kg[index])){
                    var line=new Curve{Title=names[i],Legend=FluidLabel(id)+"    各部件滞留质量",Color=Ui.Teal,Width=11};
                    double g=r.Kg[i]*1000;
                    line.Points.Add(new XY{X=0,Y=rank});
                    line.Points.Add(new XY{X=g,Y=rank--,Label=names[i]+" "+Number.Show(g,4)+" g",LabelSide=4});
                    p.Lines.Add(line);
                }
            });
            d.Add("部件分布表",table);
            var compare=new Sheet("空泡模型","总量 g","冷凝器 g","蒸发器 g","两相区液体 g","计算信息");
            double fixedKg=r.Kg.Skip(2).Sum();
            for(int k=0;k<4;k++)compare.Add(ChargeEstimator.Models[k],1000*(fixedKg+r.Condenser[k]+r.Evaporator[k]),
                r.Condenser[k]*1000,r.Evaporator[k]*1000,r.Liquid[k]*1000,k==3?r.SurfaceError??"":"");
            d.Add("四模型对比",compare);
            var summary=new Sheet("工质","总充注量 g","面积 m²","安装高度 m","面积估算值 g","安全提示");
            summary.Add(FluidLabel(id),1000*r.Total,s.Area,s.Height,1000*r.AreaLimit,r.Notice);
            d.Add("安全初筛",summary);
            return d;
        }

        static DynamicsOutput StageOutput(StageSpec s,StageResult r)
        {
            string low=FluidLabel(s.LowFile),high=s.Cascade?FluidLabel(s.HighFile):low;
            string mid=s.Cascade?"低温级冷凝 "+D5(r.Mid)+" °C":"中间绝压 "+D5(r.Mid)+" kPa";
            var d=new DynamicsOutput{Summary=(s.Auto?"寻优    ":"指定    ")+mid+"    ·    制冷 COP "+D5(r.COP)+
                "\r\n总电功率 "+D5(r.Electric)+" kW    制热 "+D5(r.Heat)+" kW    制热 COP "+D5(r.Heat/r.Electric),
                Note=(s.Cascade?"实际夹点 "+D5(r.Pinch)+" K    复叠负荷 "+D5(r.HX)+" kW":
                    "几何均压 "+D5(r.Geometric)+" kPa    对应 COP "+D5(r.GeoCOP)+"    流量比 "+D5(r.FlowRatio))+
                    "\r\n换热残差 "+D5(r.HXError)+" kW    整机残差 "+D5(r.Residual)+" kW    驱动损失排向环境。"};
            var machines=new Sheet("级别","工质","流量 kg/s","压比","排气 °C","电功率 kW","轴功 kW","吸气 °C","吸气 kPa","排气 kPa");
            int index=0;
            foreach(var m in new[]{r.Low,r.High}){
                machines.Add(index==0?"低压 / 低温":"高压 / 高温",index==0?low:high,m.Flow,m.Ratio,m.Outlet.T-273.15,m.Electric,m.Shaft,m.Inlet.T-273.15,m.Inlet.P,m.Outlet.P);
                index++;
            }
            d.Add("分级性能",machines);
            var metrics=new Sheet("指标","结果","单位");
            metrics.Add(s.Cascade?"低温级冷凝温度":"中间绝压",r.Mid,s.Cascade?"°C":"kPa");
            metrics.Add("制冷量",r.Cold,"kW");metrics.Add("制热量",r.Heat,"kW");metrics.Add("电功率",r.Electric,"kW");
            metrics.Add("制冷 COP",r.COP,"");metrics.Add("制热 COP",r.Heat/r.Electric,"");
            if(s.Cascade){metrics.Add("高温级蒸发温度",r.Upper.Dew.T-273.15,"°C");metrics.Add("最小温差",r.Pinch,"K");}
            else{
                metrics.Add("几何均压",r.Geometric,"kPa");metrics.Add("均压 COP",r.GeoCOP,"");
                metrics.Add("中冷流量比",r.FlowRatio,"");metrics.Add("质量残差",r.MassError,"kg/s");
            }
            metrics.Add(s.Cascade?"复叠器热负荷":"中冷负荷",r.HX,"kW");
            metrics.Add("换热残差",r.HXError,"kW");metrics.Add("整机能量残差",r.Residual,"kW");d.Add("整机与守恒",metrics);
            var states=new Sheet("工质","位置","温度 °C","绝压 kPa","焓 kJ/kg","熵 kJ/(kg·K)","相态");
            Action<string,string,StatePoint> add=(file,label,q)=>states.Add(file,label,q.T-273.15,q.P,q.H,q.S,q.Phase);
            if(s.Cascade){
                d.Cascade=r;
                foreach(var c in new[]{r.Lower,r.Upper})for(int j=0;j<4;j++)
                    foreach(var q in c.Paths[j])add(FluidLabel(c.Spec.Code),(c==r.Lower?"低温级 ":"高温级 ")+CycleResult.Components[j],q);
                foreach(bool ph in new[]{true,false}){
                    d.Add(ph?"双回路 lg P–h":"双回路 T–s",states,delegate(Plot p){
                        p.LogY=ph;p.XName=ph?"h / (kJ/kg)":"s / (kJ/(kg·K))";p.YName=ph?"P / kPa  对数":"T / °C";
                        foreach(var c in new[]{r.Lower,r.Upper}){
                            string name=c==r.Lower?"低温级 "+low:"高温级 "+high;
                            for(int j=0;j<4;j++){
                                var line=new Curve{Title=name+" "+CycleResult.Components[j],Legend=name,Width=2.3f,
                                    Color=p.Colors[c==r.Lower?0:1],Arrows=true,SingleArrow=true};
                                foreach(var q in c.Paths[j])line.Points.Add(new XY{X=ph?q.H:q.S,Y=ph?Math.Log10(q.P):q.T-273.15,
                                    Label=line.Points.Count==0?(c==r.Lower?"L":"H")+(j+1).ToString(Number.Inv):null});
                                p.Lines.Add(line);
                            }
                        }
                    });
                }
            }else{
                d.Flash=r;d.FlashFile=s.LowFile;
                add(low,"低压级吸气",r.Low.Inlet);add(low,"低压级排气",r.Low.Outlet);
                add(low,"高压级吸气",r.High.Inlet);add(low,"高压级排气",r.High.Outlet);
                add(low,"冷凝出口",r.Liquid);add(low,"一级节流",r.FlashFeed);add(low,"闪蒸气",r.FlashGas);
                add(low,"闪蒸液",r.FlashLiquid);add(low,"二级节流",r.EvapIn);
            }
            d.Add("循环状态与过程数据",states);
            return d;
        }
        static DynamicsOutput FrostOutput(FrostRun r)
        {
            var a=r.Rows.First();var b=r.Rows.Last();var opt=r.Best;
            var d=new DynamicsOutput{Summary=(opt==null?(b.Mass>0?"未启用除霜":"无霜，无需除霜"):"建议 "+D5(opt.Time)+" min 除霜    周期平均 "+D5(opt.Average)+" kW")+
                "\r\n周期 COP "+D5((opt??b).Cyclic)+"    制热量 "+D5(a.Heat)+" → "+D5(b.Heat)+" kW",
                Note="露点 "+D5(r.Air.Dew)+" °C    含湿量 "+D5(r.Air.Omega*1000)+" g/kg    比焓 "+D5(r.Air.Enthalpy)+" kJ/kg"+
                    "\r\n除霜时长为下限，按热量需求延长。风机曲线采用 8% 最小开度。"};
            var data=new Sheet("时间 min","霜厚 mm","UA kW/K","制热量 kW","瞬时 COP","平均制热 kW","周期 COP","蒸发 °C","壁温 °C","风量 m³/h","析霜 g/min","霜量 kg","密度 kg/m³","导热 W/(m·K)","功率 kW","热差 kW","推荐触发",
                "风阻 Pa","实际除霜 s","供热量 kJ","金属显热 kJ","霜层显热 kJ","融霜潜热 kJ","蒸发潜热 kJ",
                "漏热 kJ","余热 kJ","残水 kg","排水 kg","蒸发 kg","能量残差 kJ");
            foreach(var z in r.Rows)data.Add(z.Time,1000*z.Thickness,z.UA,z.Heat,z.COP,z.Average,z.Cyclic,z.Evap,z.Wall,z.Airflow,z.Rate*60000,z.Mass,z.Density,z.K,z.Power,z.Error,z==opt?"是":"",
                z.PressurePa,z.Seconds,z.Input,z.Metal,z.Ice,z.Fusion,z.Vapor,z.Loss,z.Surplus,z.RetainedKg,z.DrainKg,z.EvapKg,z.Balance);
            d.History("霜层与换热衰减",data,1,2);d.History("除霜时刻寻优",data,5,6,opt==null?double.NaN:opt.Time);
            d.History("制热量与瞬时 COP",data,3,4);d.History("蒸发温度与壁温",data,7,8);
            d.History("有效风量与析霜率",data,9,10);d.History("霜层物性",data,12,13);
            d.Add("逐步计算数据",data);
            var cycleData=new Sheet("周期时间 min","净供热 kW","电功率 kW","霜量 kg","运行模式");
            foreach(var z in r.Cycle)cycleData.Add(z.Time,z.Heat,z.Power,z.Mass,z.Defrost?"逆循环除霜":"制热");
            d.History("完整周期 · 供热与耗电",cycleData,1,2);
            d.History("完整周期 · 霜量与供热",cycleData,3,1);
            d.Add("完整周期数据",cycleData);
            return d;
        }
        static DynamicsOutput LoadOutput(LoadRun r)
        {
            var b=r.Rows.Last();
            var d=new DynamicsOutput{Summary="末温 "+D5(b.Temperature)+" °C    开机率 "+D5(b.Duty)+" %    启动 "+r.Starts.ToString(Number.Inv)+" 次"+
                "\r\n耗电 "+D5(b.Energy)+" kWh    综合 COP "+D5(b.COP),
                Note="积分残差 "+D5(r.Error)+" kJ    环境热流以进入负载为正。\r\n启动时电功率立即建立，停机均压为估算。温控器在步内定位启停事件。"};
            var data=new Sheet("时间 min","负载 °C","开机 0/1","蒸发 kPa","冷凝 kPa","耗电 kWh","开机率 %","供冷/热 kW","电功率 kW","环境热流 kW","累计供能 kWh","环境净热 kWh","综合 COP");
            foreach(var z in r.Rows)data.Add(z.Seconds/60,z.Temperature,z.On?1.0:0.0,z.LowP,z.HighP,z.Energy,z.Duty,z.Useful,z.Power,z.Ambient,z.Delivered,z.Ingress,z.COP);
            d.History("负载温度与启停",data,1,2);d.History("两侧绝对压力",data,3,4);
            d.History("累计耗电与开机率",data,5,6);d.History("供能与电功率",data,7,8);
            d.History("累计供能与能效",data,10,12);d.Add("逐步计算数据",data);return d;
        }
    }
}
