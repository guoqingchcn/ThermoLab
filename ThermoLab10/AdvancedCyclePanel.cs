using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace RefpropQuery
{
    internal sealed partial class QueryForm
    {
        internal Panel advancedPanel;
        readonly Label[] automaticValue=new Label[2];
        internal Fluid advFluid;
        internal ComboBox advKind,advView;
        internal CheckBox advAuto,advRelative,advUA;
        internal ComboBox advAnchor;
        internal TextBox[] advBoxes=new TextBox[6];
        readonly Label[] advancedLabels=new Label[6],advancedCards=new Label[4];
        internal Grid advGrid;
        internal Plot advPlot;
        internal AdvCycleResult advanced;
        internal List<DropInRow> comparisons;
        internal List<Fluid> candidates;
        internal AdvCycleSpec design=new AdvCycleSpec();
        Button advRun,advImage,advChoose;
        internal Button advReport;
        internal GuidePanel advancedGuide;
        Label advHint;
        Button switchComparison;
        bool settingAdvanced;
        Sheet extendedFlash;
        static readonly string[] splitKeys={"Mu","K","Cp","W","Pr"};
        void AppendPhaseData(Sheet table,StatePoint state)
        {
            if(!state.TwoPhase||state.Split==null)return;
            foreach(var v in new[]{state.Split.L,state.Split.V})
                foreach(var key in splitKeys){
                    var prop=props[key];
                    table.Add((v.Q==0?"液相  ":"气相  ")+prop.Name,prop.Symbol,prop.Value(v),prop.Unit);
                }
        }

        void ExtendFlash()
        {
            var data=phaseTable;
            if(!fluid.Mix||data==null||data==extendedFlash||data!=phaseGrid.Data||mode.SelectedIndex!=0||
               equilibrium==null||!equilibrium.TwoPhase)return;
            extendedFlash=data;
            var phases=equilibrium.Split;
            foreach(string key in splitKeys.Concat(new[]{"St"})){
                var prop=props[key];
                data.Add(prop.Name,prop.Value(equilibrium),prop.Value(phases.L),prop.Value(phases.V),"",prop.Unit);
            }
            phaseGrid.RowCount=data.Rows.Count;
        }
        internal void ResetReference(string code)
        {
            if(code==prefs.ReferenceState)return;
            prefs.ReferenceState=RefpropNative.ReferenceState=code;
            if(netDraft!=null)ResetNetworkResult();
            ClearPoints();ClearSat();ClearEquilibrium();InvalidateBatch();InvalidateCycle();visitedCycle=false;ClearAdvanced();ClearDependentResults();
            lastFluid=null;diagram=null;diagramTable=null;chart.Lines.Clear();chart.Reset();chartGrid.Bind(null);
        }

        void InitAdvanced()
        {
            // RenderFlash finishes by updating the summary, after its grid is bound.
            vleSummary.TextChanged+=delegate{ExtendFlash();};
            phaseGrid.RowsAdded+=delegate{
                if(IsHandleCreated&&phaseTable!=null&&phaseTable!=extendedFlash&&mode.SelectedIndex==0)
                    BeginInvoke(new Action(ExtendFlash));
            };
            var p=advancedPanel=PagePanel();
            advFluid=FindFluid("R134A");
            candidates=GroupFrom("R32,PROPANE,R1234YF,R407C");
            advKind=Ui.C(p,0,2,210,"A   单级内回热  IHX","B   跨临界气冷","C   闪蒸补气  EVI","D   经济器补气  EVI");
            Ui.B(p,"示例",218,0,66,AdvancedExample);
            Ui.B(p,"外侧与机组设置",292,0,146,MachineSettings);
            advAuto=Ui.Put(p,new CheckBox{Checked=true,ForeColor=Ui.Teal,Font=Ui.Face(9,true)},449,0,222,34);
            Ui.B(p,"标准单级",676,0,110,()=>Go(9)).Anchor=Ui.Right;
            advAuto.Width=176;
            advRun=Ui.B(p,"求解循环",800,0,147,RunAdvanced,true,35);advRun.Anchor=Ui.Right;
            for(int i=0;i<6;i++){
                advancedLabels[i]=Ui.L(p,"",137*i,40,136,24,9,false);
                advBoxes[i]=Ui.T(p,"",0,0,108);
                Ui.Put(p,new FramedInput(advBoxes[i]),137*i,64,126,33);
                advBoxes[i].TextChanged+=delegate{if(!settingAdvanced)ClearAdvanced();};
            }
            for(int i=0;i<2;i++){
                automaticValue[i]=Ui.L(p,"自动寻优",137*(3+i),66,126,26,9,true,Ui.Teal);
                automaticValue[i].BackColor=Ui.Mint;
                automaticValue[i].TextAlign=ContentAlignment.MiddleCenter;
            }
            var strip=Ui.Put(p,new TableLayoutPanel{ColumnCount=4,RowCount=1,BackColor=Ui.Pale},0,106,947,56,Ui.Wide);
            for(int i=0;i<4;i++){
                strip.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,25));
                var card=advancedCards[i]=new Label{Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleCenter,
                    Font=Ui.Face(10.5f,true),ForeColor=i==0?Ui.Teal:Ui.Ink,AutoEllipsis=true};
                strip.Controls.Add(card,i,0);
            }
            advView=Ui.C(p,0,176,181,"状态点与比㶲","性能与衡算","部件㶲损表","㶲损占比图","lg P–h 图","T–s 图",
                "压力寻优曲线","气冷 / 冷凝剖面","Drop-in 替代对标");
            switchComparison=Ui.B(p,"替代对标",0,173,181,()=>advView.SelectedIndex=advView.SelectedIndex==8?0:8);
            advChoose=Ui.B(p,"候选工质",190,173,112,delegate{
                var list=Pick(candidates.Where(all.Contains),true);
                if(list!=null){candidates=list;comparisons=null;DrawAdvanced();}
            });
            advAnchor=Ui.C(p,310,176,123,"固定排量","固定制冷量");
            advUA=Ui.Put(p,new CheckBox{Text="固定 UA",Font=Ui.Face(9)},446,174,95,31);
            advRelative=Ui.Put(p,new CheckBox{Text="相对差 %",Font=Ui.Face(9)},548,174,100,31);
            advImage=Ui.B(p,"导出图像",723,173,105,SaveAdvanced);advImage.Anchor=Ui.Right;
            advReport=Ui.B(p,"导出数据",839,173,108,()=>Export(CurrentSheet()));advReport.Anchor=Ui.Right;
            advHint=Ui.L(p,"",195,171,520,37,9,false,Ui.Muted);advHint.Anchor=Ui.Wide;
            advGrid=Ui.Put(p,new Grid(),0,217,947,378,Ui.All);
            advPlot=Ui.Put(p,new Plot{Dots=false},0,217,947,378,Ui.All);
            advancedGuide=Ui.Put(p,new GuidePanel(),0,217,947,378,Ui.All);
            advKind.SelectedIndexChanged+=delegate{ConfigureAdvanced();ClearAdvanced();};
            advAuto.CheckedChanged+=delegate{ConfigureAdvanced();ClearAdvanced();};
            advView.SelectedIndexChanged+=delegate{DrawAdvanced();};
            advAnchor.SelectedIndexChanged+=delegate{comparisons=null;DrawAdvanced();};
            advUA.CheckedChanged+=delegate{comparisons=null;DrawAdvanced();};
            advRelative.CheckedChanged+=delegate{DrawAdvanced();};
            AdvancedExample();
        }

        void AdvancedHeader(){
            selector.Text=advFluid+"      ▾";
            star.Text=prefs.Stars.Contains(advFluid.Code)?"★ 已收藏":"☆ 收藏";
        }
        void PickAdvanced(){
            var list=Pick(new[]{advFluid},false);
            if(list!=null){advFluid=list[0];AdvancedHeader();ClearAdvanced();}
        }
        void AdvancedPage(){
            if(!all.Contains(advFluid)){advFluid=FindFluid("R134A");ClearAdvanced();}
            if(candidates.RemoveAll(v=>!all.Contains(v))>0)comparisons=null;
            AdvancedHeader();AcceptButton=advRun;DrawAdvanced();
        }
        internal void AdvancedExample(){
            int k=advKind.SelectedIndex;
            advFluid=FindFluid(k==0?"R134A":k==1?"CO2":"R32");
            design=new AdvCycleSpec{Kind=(Topology)k};
            if(k>=2){design.Evap=-25;design.Cond=45;design.Source=-12;}
            if(k==1){design.Sink=30;design.CC=.8;design.High=9000;}
            settingAdvanced=true;
            advAuto.Checked=true;
            ConfigureAdvanced();
            double[] numbers={design.Evap,k==1?design.Outlet:design.Cond,design.SH,k==1?design.High:design.SC,
                k==0?design.Effect:k==1?design.CC:design.MidFactor,design.Capacity};
            for(int i=0;i<6;i++)advBoxes[i].Text=Number.Show(numbers[i]);
            settingAdvanced=false;
            if(page==10)AdvancedHeader();
            ClearAdvanced();
        }
        void ConfigureAdvanced(){
            int k=advKind.SelectedIndex;
            bool gas=k==1;
            string[] labels={"蒸发露点 °C",gas?"气冷出口 °C":"冷凝泡点 °C",k==0?"回热前过热 K":"吸气过热 K",
                gas?"排气绝压 kPa":"液体过冷 K",k==0?"回热效能 ε":gas?"高侧热容流率 kW/K":"中压系数","制冷量 kW"};
            for(int i=0;i<6;i++)advancedLabels[i].Text=labels[i];
            advAuto.Visible=k!=0;
            advAuto.Text=gas?"排气压力寻优":"中间压力寻优";
            advBoxes[3].Enabled=!gas||!advAuto.Checked;
            advBoxes[4].Enabled=k<2||!advAuto.Checked;
            for(int i=0;i<2;i++){
                advBoxes[i+3].Parent.Visible=advBoxes[i+3].Enabled;
                automaticValue[i].Visible=!advBoxes[i+3].Enabled;
            }
            if(!settingAdvanced&&k!=(int)design.Kind){
                settingAdvanced=true;
                advBoxes[1].Text=Number.Show(gas?design.Outlet:design.Cond);
                advBoxes[3].Text=Number.Show(gas?(design.High>0?design.High:9000):design.SC);
                advBoxes[4].Text=Number.Show(k==0?design.Effect:gas?design.CC:design.MidFactor);
                design.Kind=(Topology)k;
                settingAdvanced=false;
            }
        }
        internal AdvCycleSpec ReadAdvanced(){
            var s=design.Copy();s.Kind=(Topology)advKind.SelectedIndex;s.Optimize=advAuto.Checked;
            Func<int,double> read=i=>Number.Parse(advBoxes[i].Text,advancedLabels[i].Text);
            s.Evap=read(0);s.SH=read(2);s.Capacity=read(5);
            if(s.Kind==Topology.GasCooler){
                s.Outlet=read(1);s.High=s.Optimize?0:read(3);s.CC=read(4);
            }else{
                s.High=0;s.Cond=read(1);s.SC=read(3);
                if(s.Kind==Topology.IHX)s.Effect=read(4);
                else if(!s.Optimize)s.MidFactor=read(4);
            }
            s.Validate();return s;
        }
        internal void MachineSettings(){
            var s=ReadAdvanced();
            using(var dialog=Ui.Dialog("机组、环境与逆流二次侧",684,556)){
                string[] names={"等熵效率 %","驱动效率 %","容积效率 %","转速 rpm","排气警戒 °C","经济器冷端差 K","补气过热度 K",
                    "蒸发侧入口 °C","高压侧入口 °C","蒸发侧热容流率 kW/K","高侧热容流率 kW/K","死态温度 °C","死态绝压 kPa","气冷出口 °C","蒸发压降 kPa","高侧压降 kPa","辅机电功率 kW"};
                double[] v={s.Efficiency*100,s.Drive*100,s.Vol*100,s.Rpm,s.Alarm,s.Approach,s.InjectionSH,
                    s.Source,s.Sink,s.CE,s.CC,s.T0,s.P0,s.Outlet,s.DropE,s.DropC,s.Aux};
                var boxes=new List<TextBox>();
                for(int i=0;i<v.Length;i++){
                    int x=20+330*(i/9),y=19+45*(i%9);
                    Ui.L(dialog,names[i],x,y,172);
                    boxes.Add(Ui.T(dialog,Number.Show(v[i]),x+175,y,129));
                }
                Ui.L(dialog,"中压系数乘以两端绝压的几何平均值。两级采用相同等熵效率。\r\n固定 UA 以基准工质的两器计算值为目标。换热器按逆流、外侧定热容流率建模。",20,418,639,66);
                dialog.AcceptButton=Ui.B(dialog,"应用设置",501,503,150,delegate{
                    for(int i=0;i<v.Length;i++)v[i]=Number.Parse(boxes[i].Text,names[i]);
                    s.Efficiency=v[0]/100;s.Drive=v[1]/100;s.Vol=v[2]/100;s.Rpm=v[3];s.Alarm=v[4];
                    s.Approach=v[5];s.InjectionSH=v[6];s.Source=v[7];s.Sink=v[8];s.CE=v[9];s.CC=v[10];
                    s.T0=v[11];s.P0=v[12];s.Outlet=v[13];s.DropE=v[14];s.DropC=v[15];s.Aux=v[16];s.Validate();design=s;
                    if(s.Kind==Topology.GasCooler){advBoxes[4].Text=Number.Show(s.CC);advBoxes[1].Text=Number.Show(s.Outlet);}
                    ClearAdvanced();dialog.Close();
                },true);
                dialog.ShowDialog(this);
            }
        }
        void ClearAdvanced(){advanced=null;comparisons=null;if(page==10)DrawAdvanced();}
        internal void RunAdvanced(){
            if(busy){CancelBatch();return;}
            var spec=ReadAdvanced();design=spec;
            var basis=advFluid;
            if(advView.SelectedIndex==8){
                bool cap=advAnchor.SelectedIndex==1,ua=advUA.Checked;
                var list=candidates.ToArray();
                comparisons=null;DrawAdvanced();
                Work(advancedPanel,advRun,(ct,notify)=>DropInComparator.Run(basis,list,spec,cap,ua,ct,notify),
                    rows=>{comparisons=rows;DrawAdvanced();});
            }else{
                advanced=null;DrawAdvanced();
                Work(advancedPanel,advRun,(ct,notify)=>new AdvCycleSolver(basis.FileName,ct).Run(spec),
                    value=>{advanced=value;DrawAdvanced();});
            }
        }
        void SaveAdvanced(){
            if(advPlot.Lines.Count==0)throw new InvalidOperationException("请先生成曲线。");
            using(var dlg=new SaveFileDialog{Filter=Locale.T("PNG 图像|*.png|SVG 矢量图|*.svg|PDF 文件|*.pdf"),FileName=advFluid.Code+"_"+Locale.FileTitle(advView.Text)}){
                if(dlg.ShowDialog(this)==DialogResult.OK)advPlot.Save(dlg.FileName);
            }
        }
        void DrawAdvanced()
        {
            try{RenderAdvancedView();}finally{UpdateAvailability();}
        }
        void RenderAdvancedView()
        {
            int v=advView.SelectedIndex;
            bool drop=v==8,graph=v>=3&&v<=7;
            advRun.Text=drop?"运行替代对标":"求解循环";
            advImage.Visible=advPlot.Visible=graph;advGrid.Visible=!graph;
            advRelative.Visible=advUA.Visible=advAnchor.Visible=advChoose.Visible=drop;
            advChoose.Text="候选工质 "+candidates.Count;
            advHint.Visible=!drop;
            advGrid.Bind(null);advGrid.Digits=prefs.Precision;
            advPlot.Lines.Clear();advPlot.LogY=false;advPlot.RName="";advPlot.Empty="点击右上角求解循环";advPlot.Reset();
            var r=drop?(comparisons==null?null:comparisons[0].Result):advanced;
            automaticValue[0].Text=r!=null&&r.Gas?Number.Show(r.High,7):"自动寻优";
            automaticValue[1].Text=r!=null&&r.Evi?Number.Show(r.Mid/Math.Sqrt(r.Low*r.High),6):"自动寻优";
            string[] names={"制冷 COP","制热 kW","总电功 kW","排气 °C"};
            var values=r==null?null:new[]{r.COP,r.Heat,r.Total,r.Discharge.T-273.15};
            for(int i=0;i<4;i++){
                advancedCards[i].Text=names[i]+"   "+(r==null?"—":Number.Show(values[i],5));
                advancedCards[i].ForeColor=r==null?Palette.Muted:i==3&&r!=null&&values[i]>r.Spec.Alarm?Color.Firebrick:i==0?Ui.Teal:Ui.Ink;
            }
            advancedCards[0].Parent.Visible=r!=null;
            advView.Visible=advReport.Visible=r!=null;
            switchComparison.Visible=r==null;
            switchComparison.Text=drop?"返回循环求解":"替代对标";
            int top=r==null?112:173;
            switchComparison.Top=advChoose.Top=top;
            advHint.Top=top-2;advAnchor.Top=top+3;advRelative.Top=advUA.Top=top+1;
            advancedGuide.SetBounds(0,top+44,advancedPanel.Width,advancedPanel.Height-top-44);
            advancedGuide.Visible=r==null;
            if(r==null){
                advImage.Visible=advPlot.Visible=advGrid.Visible=false;
                string[] paths={"蒸发器 → 回热器低压侧 → 压缩机 → 冷凝器 → 回热器高压侧 → 膨胀阀",
                    "压缩机 → 气体冷却器 → 膨胀阀 → 蒸发器","低压级压缩 → 闪蒸补气混合 → 高压级压缩 → 冷凝 → 两级节流 → 蒸发",
                    "低压级压缩 → 经济器补气混合 → 高压级压缩 → 冷凝 → 经济器过冷 → 节流与蒸发"};
                advHint.Text=advKind.SelectedIndex==0?"蒸发器出口过热量在回热前取值，压缩机吸气温度由回热过程确定。":"可用「示例」载入对应工质与参数。";
                advancedGuide.ShowGuide(advFluid.Code+"    /    "+(drop?"替代对标":Locale.Option(advKind))+"    ·    待求解",
                    drop?"基准工质与候选工质按相同约束计算。\r\n选择固定排量或固定制冷量，再核对候选工质。":
                    "主流程    /    "+new[]{"回热器连接吸气侧和液管侧，回热效能决定两侧的焓变。","通过高压侧放热与膨胀过程评估跨临界性能。","闪蒸罐分离出的蒸气进入中间补气口。","经济器支路蒸发补气，主路液体进一步过冷。"}[advKind.SelectedIndex]+"\r\n求解后可查看状态点、性能衡算、部件㶲损和热力学图。",
                    drop?"选择候选工质后点击「运行替代对标」。":"确认上方输入，点击「求解循环」。",drop?null:paths[advKind.SelectedIndex].Split('→').Select(s=>s.Trim()).ToArray());
                if(page==10)Status(drop?"基准 "+advFluid.Code+"    候选 "+string.Join(" / ",candidates.Select(f=>f.Code)):
                    "参数单位见各字段，压力为绝压。可在「外侧与机组设置」中调整效率与死态。");
                return;
            }
            if(drop){
                advGrid.Bind(DropInComparator.Matrix(comparisons,advRelative.Checked),126,155);
                advGrid.Columns[0].Frozen=true;
                for(int j=2;j<advGrid.ColumnCount-1;j++)advGrid.Numeric(j);
                for(int i=0;i<comparisons.Count;i++){
                    var row=comparisons[i];
                    if(row.Result==null)advGrid.Rows[i].DefaultCellStyle.BackColor=Color.MistyRose;
                    else if(row.Hot)advGrid[advRelative.Checked?6:8,i].Style.BackColor=Color.FromArgb(255,211,175);
                }
                Status("基准 "+advFluid.Code+"    排气警戒 "+Number.Show(r.Spec.Alarm)+" °C    失败 "+comparisons.Count(x=>x.Result==null)+
                    " 项。相对差以基准值的绝对值为分母，零基准留空。",comparisons.Any(x=>x.Error!=null),
                    string.Join("\r\n",comparisons.Where(x=>x.Error!=null).Select(x=>x.Fluid.Code+"  "+x.Error)));
                return;
            }
            advHint.Text=r.Evi?"中间压力 "+Number.Show(r.Mid,7)+" kPa    补气占比 "+Number.Show(100*r.Injected/r.Flow,5)+" %":
                (r.Gas?"气冷":"冷凝")+"绝压 "+Number.Show(r.High,7)+" kPa    最小温差 "+Number.Show(r.Cond.Pinch,5)+" K";
            advPlot.Caption=advFluid.Code+"     "+Locale.Option(advView)+"     COP "+Number.Show(r.COP,6);
            if(v==0){
                var data=new Sheet("状态点","温度 °C","绝压 kPa","h  kJ/kg","s  kJ/(kg·K)","比㶲 kJ/kg","密度 kg/m³","质量干度");
                foreach(var item in r.Points){
                    var q=item.Value;
                    data.Add(item.Key,q.T-273.15,q.P,q.H,q.S,r.Exergy.Physical[item.Key],q.D,q.Q>=0&&q.Q<=1?q.Q:double.NaN);
                }
                advGrid.Bind(data,145,103,119,114,128,117,110,110);
                advGrid.Columns[0].Frozen=true;
            }
            if(v==1)advGrid.Bind(PerformanceAdvanced(r),-34,-29,-20);
            if(v==2||v==3)LossChart(r);
            if(v==4||v==5)PathChart(r,v==4);
            if(v==6)SearchChart(r);
            if(v==7)ProfileChart(r);
            if(graph)advPlot.Reset();
            if(v==3){
                advPlot.Y.Min=0;advPlot.Y.Max=r.Exergy.Parts.Count+1;
                advPlot.X.Min=0;
            }
            if(!graph)for(int i=1;i<advGrid.ColumnCount;i++)if(v!=1||i==1)advGrid.Numeric(i);
            string note=v==2||v==3?"二次侧冷热㶲增量均计入收益。部件效率按 1 − 㶲损 / 供给㶲，电机散热至环境。":
                v==6?"横轴为绝压，寻优目标为制冷量 / 总电功率。滚轮缩放，双击复位。":
                v==7?"横轴按制冷剂累计放热量归一化，外侧逆向流动。":"状态采用 "+prefs.ReferenceState+" 焓熵参考态。图内滚轮缩放，双击复位。";
            Status(r.Notes.Count>0?r.Notes.First():note,r.Notes.Count>0,string.Join("\r\n",r.Notes));
        }

        static Sheet PerformanceAdvanced(AdvCycleResult r)
        {
            var d=new Sheet("指标","计算值","单位");
            d.Add("制冷量",r.Cold,"kW");d.Add("制热量",r.Heat,"kW");d.Add("轴功率",r.Work,"kW");
            d.Add("总电功率",r.Total,"kW");d.Add("制冷 COP",r.COP,"1");d.Add("制热 COP",r.Heat/r.Total,"1");
            d.Add("蒸发压降",r.Spec.DropE,"kPa");d.Add("高侧压降",r.Spec.DropC,"kPa");d.Add("辅机功率",r.Spec.Aux,"kW");
            d.Add("能量残差",r.Residual,"kW");d.Add("质量残差",r.Flow-r.Main-r.Injected,"kg/s");
            d.Add("闪蒸组分最大残差",r.SpeciesError,"mol/mol");
            d.Add("蒸发流量",r.Main,"kg/s");d.Add("补气流量",r.Injected,"kg/s");d.Add("高压流量",r.Flow,"kg/s");
            d.Add("压缩机每转排量",r.Displacement,"cm³/rev");d.Add("容积制冷量",r.Volumetric,"kJ/m³");
            d.Add("蒸发绝压",r.Low,"kPa");if(r.Evi)d.Add("中间绝压",r.Mid,"kPa");
            d.Add("高侧绝压",r.High,"kPa");d.Add("总压比",r.High/r.Low,"1");
            d.Add("蒸发夹点",r.Evap.Pinch,"K");d.Add("高侧夹点",r.Cond.Pinch,"K");
            d.Add("高侧夹点位置",100*r.PinchFraction,"%");
            if(r.Gas){d.Add("赝临界温度",r.PeakT,"°C");d.Add("峰值 Cp",r.PeakCp,"kJ/(kg·K)");}
            if(Number.Valid(r.InternalPinch))d.Add("内部换热夹点",r.InternalPinch,"K");
            if(r.IHXLimit>0){d.Add("回热极限焓差",r.IHXLimit,"kJ/kg");d.Add("回热功率",r.Main*(r.Suction.H-r.One.H),"kW");}
            d.Add("蒸发 UA",r.Evap.UA,"kW/K");d.Add("高侧 UA",r.Cond.UA,"kW/K");
            d.Add("冷侧二次流体出口",r.Evap.Out,"°C");d.Add("热侧二次流体出口",r.Cond.Out,"°C");
            var x=r.Exergy;
            d.Add("死态比焓",x.Dead.H,"kJ/kg");d.Add("死态比熵",x.Dead.S,"kJ/(kg·K)");
            d.Add("冷侧㶲增量",x.ColdGain,"kW");d.Add("热侧㶲增量",x.HotGain,"kW");
            if(Number.Valid(x.RejectionLoss)){
                d.Add("仅制冷 · 余热排向环境的㶲损",x.RejectionLoss,"kW");
                d.Add("仅制冷 · 含排热总㶲损",x.Destroyed+x.RejectionLoss,"kW");
                d.Add("仅制冷 · 㶲平衡残差",x.ColdResidual,"kW");
            }
            d.Add("总㶲损",x.Destroyed,"kW");d.Add("㶲平衡残差",x.Residual,"kW");
            d.Add("第二定律效率（冷热）",100*x.Efficiency,"%");
            d.Add("仅制冷㶲效率",r.Feasible?100*x.ColdGain/r.Total:double.NaN,"%");
            return d;
        }
        Curve AdvancedLine(string name,int color){
            var line=new Curve{Title=name,Color=advPlot.Colors[color%advPlot.Colors.Length]};
            advPlot.Lines.Add(line);return line;
        }
        void LossChart(AdvCycleResult r){
            var d=new Sheet("部件","㶲损 kW","㶲损占比 %","部件㶲效率 %","熵产 kW/K");
            advPlot.XName="占总㶲损 (%)";advPlot.YName="部件序号";
            int i=0,n=r.Exergy.Parts.Count;
            foreach(var part in r.Exergy.Parts.OrderByDescending(x=>x.Loss)){
                double pct=part.Share*100;
                d.Add(part.Name,part.Loss,pct,part.Efficiency*100,part.Loss/(r.Spec.T0+273.15));
                if(!Number.Valid(pct))continue;
                var bar=AdvancedLine(part.Name,i);
                bar.Width=9;
                bar.Points.Add(new XY{X=0,Y=n-i});
                bar.Points.Add(new XY{X=pct,Y=n-i,Label=part.Name+"  "+Number.Show(pct,4)+" %",LabelSide=4});
                i++;
            }
            d.Add("合计",r.Exergy.Destroyed,100,r.Exergy.Efficiency*100,r.Exergy.Destroyed/(r.Spec.T0+273.15));
            advGrid.Bind(d,-23,-19,-19,-21,-18);
        }
        void PathChart(AdvCycleResult r,bool pressure){
            advPlot.LogY=pressure;
            advPlot.XName=pressure?"比焓 (kJ/kg)":"比熵 (kJ/(kg·K))";
            advPlot.YName=pressure?"绝压 (kPa) · 对数":"温度 (°C)";
            var data=new Sheet("路径","焓 kJ/kg","熵 kJ/(kg·K)","绝压 kPa","温度 °C");
            var keys=r.Paths.Select(a=>a.Name).Distinct().ToList();
            var labeled=new HashSet<StatePoint>();
            foreach(var path in r.Paths){
                var line=AdvancedLine(path.Name,keys.IndexOf(path.Name));line.Arrows=line.SingleArrow=true;
                foreach(var a in path.States){
                    var id=r.Points.FirstOrDefault(pair=>pair.Value==a).Key;
                    line.Points.Add(new XY{X=pressure?a.H:a.S,Y=pressure?Math.Log10(a.P):a.T-273.15,
                        Note=id,Label=id==null||!labeled.Add(a)?null:id.Split(' ')[0]});
                    data.Add(path.Name,a.H,a.S,a.P,a.T-273.15);
                }
            }
            advGrid.Bind(data);
        }
        void SearchChart(AdvCycleResult r){
            advPlot.XName=(r.Gas?"排气":"中间")+"绝压 (kPa)";advPlot.YName="制冷 COP";
            advPlot.Empty="请选择气冷或补气构型，勾选自动寻优后求解";
            var data=new Sheet(advPlot.XName,"制冷 COP");
            if(r.Search.Count>0){
                var line=AdvancedLine("压力扫描与 Brent 迭代",0);
                bool gap=false;
                foreach(var item in r.Search){
                    if(!Number.Valid(item.Value)){gap=true;continue;}
                    line.Points.Add(new XY{X=item.Key,Y=item.Value,Break=gap});gap=false;
                    data.Add(item.Key,item.Value);
                }
                AdvancedLine("最大 COP",1).Points.Add(new XY{X=r.Gas?r.High:r.Mid,Y=r.COP,Label=Number.Show(r.COP,6),LabelSide=1});
            }
            advGrid.Bind(data);
        }
        void ProfileChart(AdvCycleResult r){
            advPlot.XName="累计放热量 (%)";advPlot.YName="温度 (°C)";advPlot.RName="Cp (kJ/(kg·K))";
            var hot=AdvancedLine("制冷剂",1);var cold=AdvancedLine("二次侧",2);var cp=AdvancedLine("单相 Cp",0);
            cp.Right=true;
            var d=new Sheet("放热比例 %","制冷剂 °C","二次侧 °C","温差 K","Cp kJ/(kg·K)");
            bool gap=false;
            for(int i=0;i<r.Cooler.Count;i++){
                var a=r.Cooler[i];double f=r.Cond.Fraction[i],x=f*100,t=a.T-273.15,other=r.Cond.Other[i];
                hot.Points.Add(new XY{X=x,Y=t,Label=f==r.PinchFraction?"夹点 "+Number.Show(r.Cond.Pinch,4)+" K":null});
                cold.Points.Add(new XY{X=x,Y=other});
                d.Add(x,t,other,t-other,a.Cp);
                if(Number.Valid(a.Cp)){
                    cp.Points.Add(new XY{X=x,Y=a.Cp,Break=gap,Label=f==r.PeakFraction?"赝临界峰":null,LabelSide=1});gap=false;
                }else gap=true;
            }
            advGrid.Bind(d);
        }

        void AdvancedUnits()
        {
            using(var f=Ui.Dialog("显示单位与精度",680,635))
            {
                Ui.L(f,"单位模板",22,16,80);
                var preset=Ui.C(f,106,16,170,"当前设置","工程常用","国际单位制","制冷常用");
                Ui.L(f,"有效数字",310,16,74);
                var digits=Ui.Put(f,new NumericUpDown{Minimum=3,Maximum=15,Value=prefs.Precision},388,16,71,26);
                var pin=Ui.Put(f,new CheckBox{Text="主窗口置顶",Checked=prefs.Pinned},505,16,150,26);
                var boxes=new List<ComboBox>();
                var list=Ui.Put(f,new Panel{AutoScroll=true},20,58,636,403);
                for(int i=0;i<props.Count;i++)
                {
                    var b=Ui.C(list,0,0,182,props[i].Options);
                    Ui.Put(list,new LabeledField(props[i].Name,b,225),2,i*41,607,34);
                    b.SelectedIndex=props[i].Index; b.Enabled=b.Items.Count>1;
                    boxes.Add(b);
                }
                preset.SelectedIndexChanged+=delegate {
                    var tmp=new Properties();
                    tmp.Set(new[]{props.Encode(),"","T=K;P=Pa;H=J/kg;S=J/(kg·K);U=J/kg;Cp=J/(kg·K);Cv=J/(kg·K);Mu=Pa·s;Nu=m²/s;M=kg/mol;St=N/m","P=MPa;Mu=mPa·s;Q=%"}[preset.SelectedIndex],prefs.Atmosphere);
                    for(int i=0;i<tmp.Count;i++) boxes[i].SelectedIndex=tmp[i].Index;
                };
                Ui.L(f,"当地大气压 (kPa)",20,473,157);
                var atm=Ui.T(f,Number.Show(prefs.Atmosphere),181,473,114);
                Ui.L(f,"压力单位带 (g) 表示表压，其余均为绝对压力。",303,473,364);
                Ui.L(f,"切换参考态会清空计算结果。历史记录和焓熵输入保留原数值。",20,542,636);
                Ui.L(f,"焓熵参考态",20,510,150);
                var reference=Ui.C(f,181,509,475,"DEF    工质文件默认值","IIR     0 °C 饱和液  ·  200 kJ/kg，1 kJ/(kg·K)","ASH   −40 °C 饱和液  ·  零焓熵","NBP   正常沸点饱和液  ·  零焓熵");
                reference.SelectedIndex=Array.IndexOf(RefpropNative.References,prefs.ReferenceState);
                Ui.B(f,"应用设置",506,587,150,delegate{
                    double a=Number.Parse(atm.Text,"大气压"); if(a<=0)throw new Exception("大气压必须大于零。");
                    prefs.Precision=(int)digits.Value;
                    prefs.Pinned=TopMost=pin.Checked;
                    string code=RefpropNative.References[reference.SelectedIndex];
                    bool reset=code!=prefs.ReferenceState;
                    ResetReference(code);
                    ChangeUnits(delegate{
                        prefs.Atmosphere=a;
                        for(int i=0;i<props.Count;i++){props[i].Ambient=a;props[i].Index=boxes[i].SelectedIndex;}
                    });
                    if(reset){
                        if(page==0||page==4)Calculate(false);
                        if(page==1)CalculateSat(false);
                        if(page==7||page==8)ProPage();
                        Status("焓熵参考态已切换为 "+code+"。已有焓熵输入、历史和标记数值未换算，请核对。");
                    }
                    f.DialogResult=DialogResult.OK;
                },true);
                f.ShowDialog(this);
            }
        }
    }
}
