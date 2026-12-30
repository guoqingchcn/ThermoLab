using System;
using System.Drawing;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RefpropQuery
{
    internal sealed partial class QueryForm
    {
        ComboBox safetyCap;
        void InitSafetyFilter(Panel p)
        {
            Ui.L(p,"纯流体",0,64,85,28,10,true,Ui.Ink);
            safetyCap=Ui.C(p,91,64,145,"全部 GWP","GWP<150","GWP<750");
            safetyCap.SelectedIndexChanged+=delegate{FilterIngredients();};
        }
        string SafetyFilter(){return safetyCap.SelectedIndex>0?" "+safetyCap.Text:"";}
        static void CheckSolid(Sample s,string pair)
        {
            if(s.Fluid.Mix)return;
            string warning=s.State!=null?RefpropNative.FreezeCheck(s.Fluid.FileName,s.State.T,s.State.P):
                pair=="TP"?RefpropNative.FreezeCheck(s.Fluid.FileName,s.A,s.B):"";
            if(warning=="")return;
            if(s.State!=null)s.State.Warnings.Insert(0,warning);
            else s.Error=warning+"  "+s.Error;
        }
        bool annotating;
        CheckBox melt;
        void AttachPhaseTools()
        {
            melt=Toggle(phasePanel,"叠加熔化线",0,126,218,false);
            melt.Visible=false;
            mode.SelectedIndexChanged+=delegate{melt.Visible=mode.SelectedIndex==1&&!fluid.Mix;};
            melt.CheckedChanged+=delegate{
                if(mode.SelectedIndex!=1||envelope==null)return;
                annotating=true;
                try{vleSummary.Text="";}finally{annotating=false;}
                RenderEnvelope();
            };
            vleSummary.TextChanged+=delegate{
                if(annotating)return;
                annotating=true;
                try{AnnotatePhase();}
                catch(Exception ex){vleSummary.Text=Locale.Raw(vleSummary)+"  边界检查失败 "+ex.Message;}
                finally{annotating=false;}
            };
            cycleMessage.TextChanged+=delegate{
                if(cycle==null||cycle.D==null||cycleFluid.Mix||Locale.Raw(cycleMessage).Contains("阀后预警"))return;
                var warning=RefpropNative.FreezeCheck(cycleFluid.FileName,cycle.D.T,cycle.D.P);
                if(warning!=""){
                    cycle.Notes.Add(warning);cycleMessage.ForeColor=Color.Firebrick;
                    cycleMessage.Text="阀后预警  "+warning+"\r\n"+Locale.Raw(cycleMessage);
                }
            };
        }
        void AnnotatePhase()
        {
            vleSummary.ForeColor=Ui.Ink;
            if(mode.SelectedIndex==0&&!fluid.Mix){
                string warning="";
                if(equilibrium!=null){
                    warning=RefpropNative.FreezeCheck(fluid.FileName,equilibrium.T,equilibrium.P);
                    if(warning!=""&&!equilibrium.Warnings.Contains(warning))equilibrium.Warnings.Add(warning);
                }else if(PhasePair=="TP"&&Locale.Raw(vleSummary).Contains("无法求解")){
                    double t,p;
                    if(Number.Try(flashA.Text,out t)&&Number.Try(flashB.Text,out p))
                        warning=RefpropNative.FreezeCheck(fluid.FileName,props["T"].ToBase(t),props["P"].ToBase(p));
                }
                if(warning!=""){
                    vleSummary.ForeColor=Color.Firebrick;
                    vleSummary.Text=Locale.Raw(vleSummary).Split('\r')[0]+"\r\n"+warning;
                }
            }
            if(mode.SelectedIndex==1&&envelope!=null){
                if(melt.Checked){
                    var line=new Curve{Title="固液熔化线",Color=Color.RoyalBlue,Width=2.5f};
                    if(!fluid.Mix)for(int i=0;i<48;i++){
                        double p=envelope.Limit.Critical.P*1.06*Math.Pow((i+1)/48.0,2);
                        double t=RefpropNative.SolidT(fluid.FileName,p,false);
                        if(Number.Valid(t))line.Points.Add(new XY{X=ConvertAxis("T",t),Y=ConvertAxis("P",p)});
                    }
                    if(line.Points.Count>1)vleChart.Lines.Add(line);
                    else vleSummary.Text=Locale.Raw(vleSummary)+"    当前工质无可用纯物质熔化线。";
                }
                return;
            }
            if((mode.SelectedIndex!=2&&mode.SelectedIndex!=3)||sweep==null||sweep.Count==0||vleChart.Lines.Count==0)return;
            var roots=sweep[0].Roots;
            if(roots==null||roots.Count==0)return;
            var descriptions=new List<string>();
            foreach(var q in roots){
                string label=q.Kind.Substring(0,3)+"  "+Number.Show(q.X,7);
                string note=q.Kind+"   x = y = "+Number.Show(q.X,8)+"   "+Val("T",q.State.T)+"   "+Val("P",q.State.P);
                descriptions.Add(note);
                var point=new XY{X=q.X,Y=xy.Checked?q.Y:mode.SelectedIndex==2?
                    props["T"].Value(q.State):ConvertAxis("P",q.State.P),Label=label,Note=note};
                if(xy.Checked){
                    var diagonal=vleChart.Lines[0];
                    diagonal.Marked=true;diagonal.Color=Color.MediumVioletRed;
                    diagonal.Points.Insert(diagonal.Points.Count-1,point);
                }else{
                    var mark=new Curve{Title=q.Kind.Substring(0,3),Marked=true,Color=Color.MediumVioletRed};
                    mark.Points.Add(point);vleChart.Lines.Add(mark);
                }
            }
            vleSummary.Text=Locale.Raw(vleSummary).Split('\r')[0]+"\r\n"+string.Join("    ",descriptions);
            vleChart.Reset();
        }

        internal Panel designPanel;
        readonly Button[] designModes=new Button[4];
        readonly Panel[] designInputs=new Panel[4];
        readonly string[] designTitles={"混合配方逆向寻优","分布参数换热器校核","AHRI 540 压缩机拟合与校核","板换与湿盘管校核"};
        internal int designMode;
        internal Button designRun,designSave;
        internal ComboBox designView;
        internal Plot designPlot;
        internal Grid designGrid;
        Label designSummary;
        CheckedListBox blendCandidates;
        TextBox[] blendFields,tubeFields,mapFields;
        TextBox channelHeight;
        internal Grid sampleGrid;
        internal GuidePanel designGuide;
        internal Button designReport;
        internal readonly Button[] tubeSections=new Button[4];
        internal SegmentedPillBar viewStrip;
        internal Grid residualGrid;
        bool showingResiduals;
        Label sampleCount;
        bool loadingMap,validSamples,editingMap;
        readonly List<double[]> mapData=new List<double[]>();
        CheckBox tubeCorrections;
        internal CheckBox tubeLayers;
        internal ComboBox tubeOrientation;
        ComboBox benchmark;
        Fluid designFluid;
        internal List<BlendPoint> ranking;
        BlendOptimizer optimizer;
        internal TubeResult tubeResult;
        internal AhriCompressorMap compressor;
        Sheet[] tables=new Sheet[4];
        string[] reports=new string[4];
        static TextBox[] Fields(Panel p,int y,string names,string defaults)
        {
            var labels=names.Split('|');var values=defaults.Split('|');
            var boxes=new TextBox[labels.Length];
            for(int i=0;i<boxes.Length;i++){
                Ui.L(p,labels[i],3,y+i*33,151,27,9);
                boxes[i]=Ui.T(p,values[i],156,y+i*33,80);
            }
            return boxes;
        }
        static double FieldValue(TextBox box){return Number.Parse(box.Text,"工况输入");}
        static int Whole(double v)
        {
            if(v!=Math.Truncate(v)||v>int.MaxValue||v<1)throw new ArgumentException("管数和分段数须为正整数。");
            return (int)v;
        }
        void InitDesign()
        {
            AttachPhaseTools();
            var p=designPanel=PagePanel();
            var tabs=Ui.Put(p,new TableLayoutPanel{ColumnCount=designModes.Length,RowCount=1,Margin=Padding.Empty},0,0,947,42,Ui.Wide);
            int[] widths={21,24,31,24};
            for(int i=0;i<designModes.Length;i++){
                int k=i;
                tabs.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,widths[i]));
                designModes[i]=Ui.B(tabs,designTitles[i],0,0,155,()=>SelectDesign(k),false,38);
                designModes[i].Dock=DockStyle.Fill;designModes[i].Margin=new Padding(0,0,4,3);
                designInputs[i]=Ui.Put(p,new Panel{AutoScroll=true},0,53,260,492,AnchorStyles.Left|AnchorStyles.Top|AnchorStyles.Bottom);
            }
            InitComponents();
            var panel=designInputs[0];
            Ui.L(panel,"候选组分   ·   勾选 2–5 种",2,0,233,25,9,true,Ui.Teal);
            blendCandidates=Ui.Put(panel,new Candidates{CheckOnClick=true,IntegralHeight=true,BorderStyle=BorderStyle.FixedSingle},2,28,235,222);
            string[] defaults={"R32","R125","R1234YF"};
            foreach(var f in all.Where(a=>!a.Mix&&Number.Valid(FluidSafety.Lookup(a.Code).Gwp))
                .OrderBy(a=>defaults.Contains(a.Code)?Array.IndexOf(defaults,a.Code):4))
                blendCandidates.Items.Add(f,defaults.Contains(f.Code));
            Ui.L(panel,"对标工质",2,258,82);
            benchmark=Ui.C(panel,85,258,152);
            benchmark.DropDownWidth=300;
            benchmark.FormattingEnabled=true;
            benchmark.Format+=(s,e)=>{
                var entry=e.ListItem as Fluid;
                if(entry!=null)e.Value=entry.Code;
            };
            blendFields=Fields(panel,297,"蒸发露点 °C|冷凝泡点 °C|吸气过热 K|液体过冷 K|等熵效率 %|最小摩尔占比 %|GWP100 上限（无量纲）|排气上限 °C|滑移上限 K|容积偏差 %（选填）",
                "0|40|5|5|75|1|750|115|6|");
            Ui.L(panel,"COP 按轴功计算。综合分越低越好。GWP100 按质量加权，采用 AR4，HFO 等缺项按 AR6 补充。",2,631,232,104,10);
            panel=designInputs[1];
            InitTubeSections(panel);
            panel=designInputs[2];
            Ui.B(panel,"示例",2,0,73,()=>LoadSamples(AhriCompressorMap.Parse(Files.Delimited(AhriCompressorMap.Example().Text()))));
            Ui.B(panel,"粘贴",82,0,73,()=>LoadSamples(AhriCompressorMap.Parse(Files.Delimited(Clipboard.GetText()))));
            Ui.B(panel,"导入",162,0,73,ImportMap);
            sampleCount=Ui.L(panel,"",2,38,234,53,9.5f,true,Ui.Teal);
            mapFields=Fields(panel,100,"蒸发露点 °C|冷凝露点 °C|额定过热 K|实际过热 K|每转排量 cm³|转速 rpm","0|40|10|5|36|2900");
            Ui.L(panel,"示例为 R134A 合成数据。流量按吸气密度修正，功率沿用拟合值。",2,302,232,68,9.5f);
            designRun=Ui.B(p,"",1,552,236,RunDesign,true,38);
            designRun.Anchor=AnchorStyles.Left|AnchorStyles.Bottom;
            designView=Ui.C(p,273,54,207);
            viewStrip=Ui.Put(p,new SegmentedPillBar(),273,51,502,34);
            for(int i=0;i<6;i++){
                int slot=i;
                Ui.B(viewStrip,"",0,0,78,()=>SelectDesignTab(slot),false,33);
            }
            designView.SelectedIndexChanged+=delegate{
                if(designMode!=2)viewStrip.SelectItem(designView.SelectedIndex);
                DrawDesign();UpdateAvailability();
            };
            designSave=Ui.B(p,"保存选中配方到工质库",488,51,199,SaveBlend);
            designReport=Ui.B(p,"导出数据",782,51,108,()=>Export(CurrentSheet()));
            designSummary=Ui.L(p,"",273,89,673,61,9,true,Ui.Ink);designSummary.Anchor=Ui.Wide;
            designGrid=Ui.Put(p,new Grid{SelectionMode=DataGridViewSelectionMode.FullRowSelect,MultiSelect=false},273,154,672,162,Ui.Wide);
            designPlot=Ui.Put(p,new Plot{Dots=false,Empty="设置左侧参数后运行计算"},273,325,672,268,Ui.All);
            designGuide=Ui.Put(p,new GuidePanel(),273,154,672,439,Ui.All);
            designGrid.SelectionChanged+=delegate{UpdateAvailability();};
            InitSamples(p);
            p.SizeChanged+=delegate{
                designGrid.Height=Math.Max(108,(p.Height-154)*37/100);
                designPlot.Top=designGrid.Bottom+8;designPlot.Height=Math.Max(160,p.Height-designPlot.Top-1);
            };
            for(int i=0;i<designModes.Length;i++){
                int index=i;
                foreach(var field in designInputs[i].Controls.OfType<TextBox>())
                    field.TextChanged+=delegate{InvalidateDesign(index);};
            }
            blendCandidates.ItemCheck+=(sender,e)=>{
                InvalidateDesign(0);
                int count=blendCandidates.CheckedItems.Count+(e.NewValue==CheckState.Checked?1:-1);
                if(designMode==0)TernaryOption(count);
            };
            benchmark.SelectedIndexChanged+=delegate{if(!refreshingBenchmark){InvalidateDesign(0);if(page==11)FormatFluid();}};
            SelectDesign(0);
        }
        void InitTubeSections(Panel host)
        {
            Ui.B(host,"冷凝",2,0,65,()=>TubeExample(false));
            Ui.B(host,"蒸发",73,0,65,()=>TubeExample(true));
            Ui.B(host,"CO₂ 竖管",144,0,92,VerticalExample);
            string[] titles={"几何与壁材","制冷剂入口","外侧条件","离散与修正"};
            string[] labels={"并联管 / 通道数","内径或宽度 mm","壁厚 mm","管长 m","粗糙度 μm","壁导热 W/(m·K)",
                "外侧 h W/(m²·K)","制冷剂流量 kg/s","入口绝压 kPa","入口焓 kJ/kg","外侧入口 °C","外侧流量 kg/s","外侧 Cp J/(kg·K)","微元数","矩形通道高度 mm"};
            string[] initial="4|8|0.6|10|1.5|385|1800|0.04|1000|450|18|0.4|4180|64|0".Split('|');
            var indices=new[]{new[]{0,1,14,2,3,4,5},new[]{7,8,9},new[]{6,10,11,12},new[]{13}};
            var blocks=new Panel[4];var open=new[]{true,false,false,false};
            tubeFields=new TextBox[14];
            Action arrange=delegate{
                int offset=-host.AutoScrollPosition.Y;
                host.SuspendLayout();host.AutoScrollPosition=Point.Empty;
                int y=41;
                for(int j=0;j<4;j++){
                    var button=tubeSections[j];
                    button.Text=(open[j]?"−   ":"+   ")+titles[j];
                    button.Top=y;y+=37;
                    blocks[j].Visible=open[j];blocks[j].Top=y;
                    if(open[j])y+=blocks[j].Height+5;
                }
                host.AutoScrollMinSize=new Size(0,y);
                host.ResumeLayout(true);host.AutoScrollPosition=new Point(0,offset);
            };
            for(int j=0;j<4;j++){
                int section=j;
                tubeSections[j]=Ui.B(host,"",2,0,234,delegate{open[section]=!open[section];arrange();},false,32);
                var body=blocks[j]=Ui.Put(host,new Panel(),0,0,238,indices[j].Length*33+(j==3?164:j==0?44:0));
                int y=0;
                foreach(int index in indices[j]){
                    Ui.L(body,labels[index],3,y,151,27,9);
                    var input=Ui.T(body,initial[index],156,y,80);
                    if(index==14)channelHeight=input;else tubeFields[index]=input;
                    input.TextChanged+=delegate{InvalidateDesign(1);};
                    y+=33;
                }
                if(j==0)Ui.L(body,"圆管高度填 0。矩形通道填宽度和高度，按截面长宽比修正。",3,y,232,43,9);
            }
            var p=blocks[3];
            Ui.L(p,"管内流向",2,34,85,28,9);
            tubeOrientation=Ui.C(p,90,34,146,"水平流道","竖直向下流","竖直向上流","无重力");
            tubeCorrections=Ui.Put(p,new CheckBox{Text="入口发展段与壁温黏度修正\r\n(Hausen + Sieder-Tate)"},2,68,234,55);
            tubeLayers=Ui.Put(p,new CheckBox{Text="超临界径向分层与浮升力修正\r\n(Jackson + Gr_ρ)"},2,125,234,66);
            tubeLayers.CheckedChanged+=delegate{InvalidateDesign(1);};
            tubeCorrections.CheckedChanged+=delegate{InvalidateDesign(1);};
            tubeOrientation.SelectedIndexChanged+=delegate{InvalidateDesign(1);};
            arrange();
        }
        void SelectDesignTab(int slot){
            if(designMode!=2){designView.SelectedIndex=slot;return;}
            editingMap=slot==0;showingResiduals=slot==4;
            if(!editingMap&&!showingResiduals)designView.SelectedIndex=slot-1;
            ShowDesignContent();
        }
        Sheet MapResiduals(){
            var data=new Sheet("蒸发 °C","冷凝 °C","实测 kg/s","拟合 kg/s","残差 kg/s","实测 W","拟合 W","残差 W");
            foreach(var row in compressor.Data){
                double flow=compressor.Predict(row[0],row[1],0),power=compressor.Predict(row[0],row[1],1);
                data.Add(row[0],row[1],row[2],flow,row[2]-flow,row[3],power,row[3]-power);
            }
            return data;
        }
        void InitSamples(Panel host){
            residualGrid=Ui.Put(host,new Grid{Visible=false},273,154,672,439,Ui.All);
            residualGrid.SizeChanged+=delegate{
                foreach(DataGridViewColumn c in residualGrid.Columns)c.MinimumWidth=50;
                residualGrid.Digits=Math.Min(residualGrid.Width<720?4:5,prefs.Precision);
                residualGrid.Invalidate();
            };
            // Assign the style as a whole. The inherited default can return a merged copy.
            residualGrid.DefaultCellStyle=new DataGridViewCellStyle(residualGrid.DefaultCellStyle){
                Font=Ui.Face(8.75f),Padding=new Padding(1,0,1,0),Alignment=DataGridViewContentAlignment.MiddleRight
            };
            residualGrid.ColumnHeadersDefaultCellStyle=new DataGridViewCellStyle(residualGrid.ColumnHeadersDefaultCellStyle){
                Font=Ui.Face(8.5f,true),Padding=new Padding(1,0,1,0),Alignment=DataGridViewContentAlignment.MiddleCenter
            };
            residualGrid.CellToolTipTextNeeded+=(s,e)=>{
                if(e.RowIndex<0||e.ColumnIndex<0||residualGrid.Data==null)return;
                e.ToolTipText=Number.Show((double)residualGrid.Data.Rows[e.RowIndex][e.ColumnIndex],15);
            };
            sampleGrid=Ui.Put(host,new Grid{VirtualMode=false,ReadOnly=false,RowHeadersVisible=true,
                AllowUserToDeleteRows=true,RowHeadersWidth=40,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill},273,154,672,439,Ui.All);
            foreach(string title in new[]{"蒸发露点 (°C)","冷凝露点 (°C)","质量流量 (kg/s)","输入电功率 (W)"})
                sampleGrid.Columns.Add(new DataGridViewTextBoxColumn{HeaderText=title,SortMode=DataGridViewColumnSortMode.NotSortable});
            sampleGrid.AllowUserToAddRows=true;
            sampleGrid.CellValueChanged+=(s,e)=>{if(!loadingMap&&e.RowIndex>=0)SamplesChanged();};
            sampleGrid.RowsRemoved+=delegate{if(!loadingMap&&!Disposing&&!IsDisposed)SamplesChanged();};
            sampleGrid.KeyDown+=(s,e)=>{
                if(e.Control&&e.KeyCode==Keys.V){
                    e.SuppressKeyPress=true;
                    try{LoadSamples(AhriCompressorMap.Parse(Files.Delimited(Clipboard.GetText())));}
                    catch(Exception error){Status(error.Message,true);}
                }
            };
            LoadSamples(AhriCompressorMap.Parse(Files.Delimited(AhriCompressorMap.Example().Text())));
        }
        void LoadSamples(List<double[]> rows){
            loadingMap=true;sampleGrid.SuspendLayout();
            try{
                sampleGrid.Rows.Clear();
                foreach(var row in rows)sampleGrid.Rows.Add(row.Select(x=>(object)x.ToString("R",Number.Inv)).ToArray());
            }finally{loadingMap=false;sampleGrid.ResumeLayout();}
            SamplesChanged();
        }
        void SamplesChanged(){
            InvalidateDesign(2);
            ReadSamples();
            if(designMode==2){
                designSummary.Text="样本数据    /    双击单元格编辑，末行可追加工况，选中整行后按 Delete 删除。";
                ShowDesignContent();
            }
        }
        void ReadSamples(){
            mapData.Clear();int errors=0;
            foreach(DataGridViewRow row in sampleGrid.Rows){
                if(row.IsNewRow)continue;
                double[] v=new double[4];bool ok=true;
                for(int i=0;i<4;i++)ok&=Number.Try(Convert.ToString(row.Cells[i].Value,Number.Inv),out v[i])&&Number.Valid(v[i]);
                ok=ok&&v[0]<v[1]&&v[2]>0&&v[3]>0;
                row.DefaultCellStyle.BackColor=ok?Color.White:Palette.DangerSoft;
                if(ok)mapData.Add(v);else errors++;
            }
            int count=mapData.Select(v=>Tuple.Create(v[0],v[1])).Distinct().Count();
            validSamples=count>=10&&errors==0;
            sampleCount.ForeColor=validSamples?Palette.OkInk:Palette.WarnInk;
            sampleCount.Text="已载入 "+(mapData.Count+errors)+" 行    ·    独立工况 "+count+" 组\r\n"+
                (errors>0?errors+" 行无效，请检查温度、流量与功率":validSamples?"满足 10 组门槛，拟合时校验秩":"还需 "+(10-count)+" 组不同的温度组合");
        }
        void ShowDesignContent(){
            int k=designMode;
            bool ready=tables[k]!=null,edit=k==2&&(!ready||editingMap);
            sampleGrid.Visible=edit;
            bool residual=k==2&&ready&&!edit&&showingResiduals;
            residualGrid.Visible=residual;
            if(k==2){
                for(int i=1;i<5;i++)viewStrip.Controls[i].Enabled=ready;
                viewStrip.SelectItem(edit?0:residual?4:designView.SelectedIndex+1);
                if(residual){
                    residualGrid.Digits=Math.Min(residualGrid.Width<720?4:5,prefs.Precision);
                    residualGrid.Bind(MapResiduals(),-55,-55,-85,-85,-104,-68,-68,-104);
                    foreach(DataGridViewColumn column in residualGrid.Columns)column.MinimumWidth=50;
                }
            }
            designGrid.Visible=designPlot.Visible=ready&&!edit&&!residual;
            designGuide.Visible=!ready&&!edit;
            if(!busy)designRun.Enabled=k!=2||validSamples;
            if(ready&&k==2)designSummary.Text=edit?"正在查看拟合样本。修改数据后需要重新拟合。":residual?"逐工况残差    /    实测值减去拟合值，悬停查看完整数值。":reports[k];
            if(!ready&&!edit){
                var heading=new[]{"待寻优的混合配方","沿程分布预览","","部件分布预览"};
                var body=new[]{"选择 2–5 种组分和对标工质，设置 GWP100、排气温度和温度滑移上限。\r\n计算后可按综合分比较可行配方，并查看收敛曲线和性能前沿。",
                    "核对几何尺寸、入口工况与外侧条件，或从左侧载入示例。\r\n求解后可对照温度、传热系数、压降与干度，检查沿程变化。","",
                    "选择板式换热器或湿盘管，核对入口和几何参数。\r\n计算后可切换图表，并逐段查看温度和换热数据。"};
                designGuide.ShowGuide(heading[k],body[k],k==0?"点击「开始寻优」。选中结果行后可保存到工质库。":k==1?"点击「计算沿程分布」查看结果。":"点击「计算部件分布」查看结果。");
            }
            UpdateAvailability();
        }
        internal void VerticalExample(){
            SetDesignFluid(FindFluid("CO2"));
            var inlet=RefpropNative.Query("CO2.FLD","TP",328.15,9000);
            double flow=2100*Math.PI*.0012*inlet.Viscosity*1e-6/4;
            var values=new double[]{1,1.2,.3,.18,0,16.2,65,flow,9000,inlet.H,25,100000,4180,64};
            for(int i=0;i<values.Length;i++)tubeFields[i].Text=values[i].ToString(i==7?"0.0000E+0":"G8",Number.Inv);
            channelHeight.Text="0";tubeCorrections.Checked=false;
            tubeOrientation.SelectedIndex=1;tubeLayers.Checked=true;
        }
        void TubeExample(bool evaporation)
        {
            tubeLayers.Checked=false;tubeOrientation.SelectedIndex=0;
            SetDesignFluid(FindFluid("R134A"));channelHeight.Text="0";
            string[] v=("4|8|0.6|10|1.5|385|1800|0.04|"+(evaporation?"350|240|26":"1000|450|18")+"|0.4|4180|64").Split('|');
            for(int i=0;i<v.Length;i++)tubeFields[i].Text=v[i];
        }
        void ImportMap()
        {
            using(var dlg=new OpenFileDialog{Filter="CSV / XLSX|*.csv;*.xlsx"}){
                if(dlg.ShowDialog(this)!=DialogResult.OK)return;
                LoadSamples(AhriCompressorMap.Parse(Files.Import(dlg.FileName,null)));
            }
        }
        bool refreshingBenchmark;
        void InvalidateDesign(int k)
        {
            if(tables[k]==null)return;
            if(k==0)ranking=null;
            if(k==1)tubeResult=null;
            if(k==2)compressor=null;
            tables[k]=null;reports[k]=null;
            if(designMode!=k)return;
            designGrid.Bind(null);designPlot.Lines.Clear();designPlot.Reset();
            designSummary.Text="输入已更改，请重新计算。";ShowDesignContent();
        }
        void DesignHeader()
        {
            if(designFluid==null)return;
            selector.Text=designFluid+"      ▾";
            star.Text=prefs.Stars.Contains(designFluid.Code)?"★ 已收藏":"☆ 收藏";
        }
        void ChooseDesignFluid()
        {
            var list=Pick(new[]{designFluid},false);
            if(list!=null)SetDesignFluid(list[0]);
        }
        void SetDesignFluid(Fluid item)
        {
            if(designFluid!=item){
                designFluid=item;tubeResult=null;compressor=null;
                reports[1]=reports[2]=reports[3]=null;tables[1]=tables[2]=tables[3]=null;
            }
            DesignHeader();SelectDesign(designMode);
        }
        void DesignPage()
        {
            if(designFluid==null||!all.Contains(designFluid))SetDesignFluid(FindFluid("R134A"));
            Info();
            var previous=benchmark.SelectedItem as Fluid;
            refreshingBenchmark=true;
            benchmark.Items.Clear();benchmark.Items.AddRange(all.Cast<object>().ToArray());
            benchmark.SelectedItem=previous!=null&&all.Contains(previous)?previous:FindFluid("R410A");
            refreshingBenchmark=false;
            if(previous!=benchmark.SelectedItem)InvalidateDesign(0);
            SelectDesign(designMode);
        }
        internal void SelectDesign(int k)
        {
            int prior=designMode==k?designView.SelectedIndex:0;
            designMode=k;
            for(int i=0;i<designModes.Length;i++){
                designInputs[i].Visible=i==k;
                ((ModernButton)designModes[i]).Pill=true;
                designModes[i].BackColor=i==k?Ui.Teal:Palette.Surface;
                designModes[i].ForeColor=i==k?Color.White:Palette.Body;
            }
            if(page==11){
                FormatFluid();
                LayoutWorkbench();
                AcceptButton=designRun;
                Status(k==0?"质量加权 GWP100 使用 AR4，HFO 等按 AR6 补充。自定义安全提示只反映组分风险。":
                    k==3?"顶部选择制冷剂。板换 Q 以吸热为正，湿盘管冷量以空气放热为正。":
                    k==1?"顶部选择管内工质。Q 为制冷剂吸热量，压力为绝压。":"顶部选择校核工质。粘贴四列样本或导入 CSV / XLSX 首张表。");
            }
            designRun.Text=new[]{"开始寻优","计算沿程分布","拟合并校核","计算部件分布"}[k];
            designReport.Left=k==0?695:k==3?642:782;
            designSave.Visible=k==0;componentImage.Visible=k==3;
            bool direct=k==1||k==2;
            designView.Visible=!direct;viewStrip.Visible=direct;
            if(direct){
                string[] captions=k==1?new[]{"温度","传热系数","压降","压降梯度","分层","干度"}:
                    new[]{"样本数据","流量拟合","功率拟合","变蒸发温度","残差表"};
                int x=0;
                for(int j=0;j<6;j++){
                    var b=viewStrip.Controls[j];b.Enabled=true;b.Visible=j<captions.Length;
                    if(j>=captions.Length)continue;
                    b.Text=captions[j];b.SetBounds(x,0,k==2?(j==3?111:91):j==0?101:j==1?71:j==3?87:71,33);x=b.Right+6;
                }
            }
            designView.Items.Clear();
            designView.Items.AddRange(k==0?new[]{"最优目标收敛","GWP 与 COP 前沿"}:
                k==1?new[]{"温度分布","局部传热系数","累积压降","局部压降梯度","超临界分层与浮升力剖面","沿程干度"}:
                k==3?ComponentViews():new[]{"流量预测与实测","功率预测与实测","变蒸发温度性能"});
            if(k==0)TernaryOption(blendCandidates.CheckedItems.Count);
            designView.SelectedIndex=prior>=0&&prior<designView.Items.Count?prior:0;
            designSummary.Text=reports[k]??new[]{"候选按综合分排序，仅列出满足全部约束的非支配解。","同向流换热器    /    沿管长积分，制冷剂吸热为正。","样本数据    /    双击单元格编辑，末行可追加工况，选中整行后按 Delete 删除。" ,"选择板换或湿盘管，设置工况后查看沿程分布。"}[k];
            designGrid.Digits=k==0?6:9;
            designGrid.Bind(tables[k]);
            if(tables[k]!=null&&designGrid.RowCount>0){
                designGrid.CurrentCell=designGrid[0,0];designGrid.Rows[0].Selected=true;
                if(k==0)for(int j=0;j<designGrid.ColumnCount;j++)designGrid.Columns[j].Width=j>=8?300:j==5?127:103;
            }
            ShowDesignContent();
        }

        internal void SaveBlend()
        {
            if(ranking==null||designGrid.CurrentRow==null)throw new ArgumentException("请先选中候选配方。");
            var blend=ranking[designGrid.CurrentRow.Index].Blend;
            int serial=1;string name;
            do{name="寻优-"+(serial++).ToString("000",Number.Inv);}while(all.Any(f=>string.Equals(f.Code,name,StringComparison.OrdinalIgnoreCase)));
            var recipe=new Recipe{Name=name,Codes=blend.Names,Mole=blend.Mole};
            var item=recipe.Item();
            prefs.Recipes.Add(recipe);
            try{prefs.Save();}catch{prefs.Recipes.Remove(recipe);throw;}
            all.Add(item);benchmark.Items.Add(item);RefreshRecipes();recipes.SelectedItem=name;
            Status("已保存 "+name+"。在「物性查询」顶栏工质选择器 → 自定义混合物中选用，或到「记录与配方」管理。",false,FluidSafety.Weighted(blend.Names,blend.Mass).Summary);
        }
        internal async void RunDesign()
        {
            if(busy){CancelBatch();return;}
            if(!(SynchronizationContext.Current is WindowsFormsSynchronizationContext))
                SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
            int k=designMode;
            if(k==2){sampleGrid.EndEdit();ReadSamples();if(!validSamples){ShowDesignContent();return;}editingMap=showingResiduals=false;}
            cancel=new CancellationTokenSource();var token=cancel.Token;
            busy=true;header.Enabled=pills.Enabled=selector.Enabled=star.Enabled=navigation.Enabled=false;
            foreach(var b in designModes)b.Enabled=false;
            designInputs[k].Enabled=designView.Enabled=designSave.Enabled=false;
            designReport.Enabled=componentImage.Enabled=sampleGrid.Enabled=viewStrip.Enabled=false;
            designRun.Text="取消计算";designSummary.Text="正在计算…";
            designGrid.Bind(null);tables[k]=null;reports[k]=null;
            ShowDesignContent();
            if(k!=2)designGuide.ShowGuide("正在计算",designTitles[k],"如需调整输入，可先取消计算。");
            designPlot.Lines.Clear();designPlot.Reset();
            try{
                if(k==0){
                    ranking=null;
                    var a=blendFields.Take(9).Select(FieldValue).ToArray();
                    var problem=new BlendProblem{Codes=blendCandidates.CheckedItems.Cast<Fluid>().Select(f=>f.Code).ToArray(),
                        Reference=((Fluid)benchmark.SelectedItem).FileName,Evap=a[0],Cond=a[1],SH=a[2],SC=a[3],
                        Efficiency=a[4]/100,Minimum=a[5]/100,MaxGwp=a[6],MaxDischarge=a[7],MaxGlide=a[8],
                        Tolerance=string.IsNullOrWhiteSpace(blendFields[9].Text)?double.PositiveInfinity:FieldValue(blendFields[9])/100};
                    optimizer=new BlendOptimizer(problem,token,(i,best)=>{
                        if(i%4==0)BeginInvoke(new Action(delegate{
                            if(busy&&cancel!=null&&cancel.Token==token)designSummary.Text="已评估 "+i.ToString(Number.Inv)+" 组    最优目标 "+Number.Show(best,7);
                        }));
                    });
                    var result=await Task.Run(()=>optimizer.Run(),token);
                    token.ThrowIfCancellationRequested();
                    ranking=result;
                    string order=string.Join("/",problem.Codes);
                    var sheet=new Sheet("综合分","COP","GWP100","滑移 K","qᵥ kJ/m³","偏差 %","排气 °C","压比","摩尔 % "+order,"质量 % "+order,"组分风险");
                    Func<double[],string> parts=v=>string.Join(" / ",v.Select(x=>Number.Show(x*100,8)));
                    foreach(var v in ranking)sheet.Add(v.Score,v.Cop,v.Gwp,v.Glide,v.Qv,v.Mismatch*100,v.Discharge,v.Ratio,
                        parts(v.Blend.Mole),parts(v.Blend.Mass),FluidSafety.Weighted(v.Blend.Names,v.Blend.Mass).Group);
                    var top=ranking[0];
                    reports[k]=order+"   最佳质量 %   "+parts(top.Blend.Mass)+"\r\n"+ranking.Count.ToString(Number.Inv)+
                        " 个非支配解    基准 COP "+Number.Show(optimizer.Reference.Cop,5)+"    基准 qᵥ "+Number.Show(optimizer.Reference.Qv,6)+" kJ/m³";
                    tables[k]=sheet;
                }else if(k==1){
                    tubeResult=null;
                    var a=tubeFields.Select(FieldValue).ToArray();
                    var spec=new TubeInput{File=designFluid.FileName,SupercriticalStratification=tubeLayers.Checked,Orientation=tubeOrientation.SelectedIndex%3,ZeroGravity=tubeOrientation.SelectedIndex==3,
                        EntranceAndViscosity=tubeCorrections.Checked,Height=FieldValue(channelHeight)*.001,Tubes=Whole(a[0]),Diameter=a[1]*.001,Wall=a[2]*.001,
                        Length=a[3],Roughness=a[4]*1e-6,Metal=a[5],ExternalH=a[6],Flow=a[7],Pressure=a[8],Enthalpy=a[9],
                        ExternalT=a[10]+273.15,ExternalFlow=a[11],ExternalCp=a[12],Cells=Whole(a[13])};
                    var result=await Task.Run(()=>new TubeExchangerSolver(spec).Run(token),token);
                    token.ThrowIfCancellationRequested();
                    tubeResult=result;
                    var sheet=new Sheet("管长 m","相态","制冷剂 °C","内壁 °C","外侧 °C","h W/(m²·K)","压力 kPa","累计 ΔP kPa","梯度 kPa/m","焓 kJ/kg","干度","σ N/m","摩擦 kPa","加速 kPa",
                        "ρ_w/ρ_b","cp_bar/cp_b","Ri (Gr/Re²)","Bo*","壁面密度 kg/m³","拟临界温度 K","重力 kPa","物性取值温度 K","Bo* ∫ρ","Bo* effective");
                    foreach(var n in result.Nodes){
                        var r=n.State;
                        sheet.Add(n.Z,r.Phase,r.T-273.15,n.Wall-273.15,n.Outer-273.15,n.Htc,r.P,spec.Pressure-r.P,n.Gradient,r.H,
                            r.TwoPhase?r.Q:double.NaN,r.Surface,n.Friction,n.Accel,
                            n.RhoWallRatio,n.CpBarRatio,n.Richardson,n.BuoyancyBo,n.WallDensity,n.Tpc,n.Gravity,n.PropertyTemperature,n.IntegralBo,n.EffectiveBo);
                    }
                    reports[k]=designFluid.Code+"    Q "+Number.Show(result.Duty,6)+" kW    ΔP "+Number.Show(result.Drop,6)+
                        " kPa    UA "+Number.Show(result.UA,6)+" W/K    平均 h "+Number.Show(result.MeanH,5)+" W/(m²·K)\r\n出口 "+
                        Number.Show(result.Outlet.T-273.15,6)+" °C    "+Number.Show(result.Outlet.P,6)+" kPa    能量相对误差 "+Number.Show(result.Residual,3);
                    tables[k]=sheet;
                }else if(k==3){
                    await RunComponents(token);
                }else{
                    compressor=null;
                    var a=mapFields.Select(FieldValue).ToArray();
                    var file=designFluid.FileName;var data=mapData.ToList();
                    var model=await Task.Run(()=>new AhriCompressorMap(data),token);
                    token.ThrowIfCancellationRequested();
                    compressor=model;tables[k]=model.Coefficients();
                    mapCond=a[1];
                    reports[k]="流量 / 功率    R² "+Number.Show(model.R2[0],6)+" / "+Number.Show(model.R2[1],6)+
                        "    最大偏差 % "+Number.Show(model.MaxPercent[0],4)+" / "+Number.Show(model.MaxPercent[1],4);
                    try{
                        var v=model.Simulate(file,a[0],a[1],a[2],a[3],a[4],a[5]);
                        bool outside=a[0]<model.Data.Min(x=>x[0])||a[0]>model.Data.Max(x=>x[0])||
                            a[1]<model.Data.Min(x=>x[1])||a[1]>model.Data.Max(x=>x[1]);
                        reports[k]+="\r\n"+(outside?"外推  ":"")+Number.Show(v.Flow,6)+" kg/s    "+Number.Show(v.Power,6)+" W    等熵 "+
                            Number.Show(v.Isentropic*100,5)+" %    容积 "+Number.Show(v.Volumetric*100,5)+" %"+
                            (v.Isentropic>1||v.Volumetric>1?"  请核对工质与排量":"");
                    }catch(Exception ex){reports[k]+="\r\n工况校核失败  "+ex.Message;}
                }
                SelectDesign(k);
                if(k==1&&tubeResult.Notes.Count!=0)Status("存在模型提示，点击查看。",true,string.Join("\r\n",tubeResult.Notes));
                if(k==0&&optimizer.Failures>0)Status("已排除 "+optimizer.Failures.ToString(Number.Inv)+" 个无效循环。");
            }catch(OperationCanceledException){designSummary.Text="已取消计算。";Status("已取消。");}
            catch(Exception ex){designSummary.Text=ex.Message;Status(ex.Message,true,ex.ToString());}
            finally{
                cancel.Dispose();cancel=null;
                designRun.Text=new[]{"开始寻优","计算沿程分布","拟合并校核","计算部件分布"}[k];
                designInputs[k].Enabled=designView.Enabled=designSave.Enabled=true;
                header.Enabled=pills.Enabled=selector.Enabled=star.Enabled=navigation.Enabled=true;
                foreach(var b in designModes)b.Enabled=true;
                busy=false;sampleGrid.Enabled=viewStrip.Enabled=true;FormatFluid();ShowDesignContent();if(closeAfterWork)Close();
            }
        }
        internal ComboBox achpKind;
        ComboBox plateDirection;
        TextBox[] plateFields,coilFields;
        Button componentImage;
        void InitComponents()
        {
            var host=designInputs[3];
            host.AutoScroll=false;
            achpKind=Ui.C(host,1,0,248,"人字波纹板式换热器 BPHE","空调湿空气除湿盘管 Wet-Coil");
            var bp=Ui.Put(host,new Panel{AutoScroll=true},0,38,260,host.Height-38,Ui.All);
            var wc=Ui.Put(host,new Panel{AutoScroll=true,Visible=false},0,38,260,host.Height-38,Ui.All);
            plateDirection=Ui.C(bp,2,0,233,"逆流","顺流","逆流 · 向下","顺流 · 向下","逆流 · 向上","顺流 · 向上");
            plateFields=Fields(bp,115,"板片数|板宽 mm|端口中心距 mm|板间距 mm|波纹角 β °|面积放大系数|板厚 mm|板导热 W/(m·K)|入口绝压 kPa|入口焓 kJ/kg|制冷剂 kg/s|外侧入口 °C|外侧 kg/s|外侧 Cp J/(kg·K)|外侧黏度 mPa·s|外侧导热 W/(m·K)|外侧密度 kg/m³|微元数",
                "15|80|120|2|60|1.17|0.4|16.2|350|250|0.055|22|0.35|4180|1|0.6|998|48");
            Ui.B(bp,"蒸发示例",2,35,233,()=>PlateExample(false));
            Ui.B(bp,"冷凝示例",2,76,233,()=>PlateExample(true));
            coilFields=Fields(wc,0,"蒸发露点 °C|出口过热 K|制冷剂 kg/s|干球温度 °C|相对湿度 %|风量 m³/h|大气压 kPa|迎风面积 m²|管排数|管外总面积 m²|翅片面积占比 %|管内面积 m²|干侧 h W/(m²·K)|管内 h W/(m²·K)|干翅片参数 mL|每排微元数",
                "7|5|0.055|27|60|1100|101.325|0.24|3|18|90|1.7|52|650|0.75|20");
            Ui.L(wc,"沿风向逆推制冷剂入口焓。管内 h 为有效平均值，翅片效率按 tanh(mL) / mL 换算。",2,531,232,74,9);
            foreach(var box in plateFields.Concat(coilFields))box.TextChanged+=delegate{InvalidateDesign(3);};
            plateDirection.SelectedIndexChanged+=delegate{InvalidateDesign(3);};
            achpKind.SelectedIndexChanged+=delegate{
                bp.Visible=achpKind.SelectedIndex==0;wc.Visible=achpKind.SelectedIndex==1;
                InvalidateDesign(3);if(designMode==3)SelectDesign(3);
            };
            componentImage=Ui.B(designPanel,"保存图像",488,51,145,delegate{
                if(tables[3]==null)throw new ArgumentException("请先完成部件校核。");
                using(var d=new SaveFileDialog{Filter=Locale.T("矢量 SVG|*.svg|PDF 文档|*.pdf|高清 PNG|*.png"),FileName="ThermoLab_"+Locale.FileTitle(designView.Text)})
                    if(d.ShowDialog(this)==DialogResult.OK)designPlot.Save(d.FileName);
            });
        }
        internal void PlateExample(bool cond)
        {
            SetDesignFluid(FindFluid("R134A"));
            plateFields[8].Text=cond?"1000":"350";plateFields[9].Text=cond?"400":"250";
            plateFields[11].Text=cond?"25":"22";
        }
        string[] ComponentViews()
        {
            return achpKind.SelectedIndex==0?new[]{"冷热侧温度","热流密度","膜系数与总传热系数","累计压降","摩擦与加速压降"}:
                new[]{"干球、露点、壁温与制冷剂","含湿量","微元冷量","微元凝结水"};
        }
        async Task RunComponents(CancellationToken token)
        {
            if(achpKind.SelectedIndex==0){
                var a=plateFields.Select(FieldValue).ToArray();
                var s=new PlateSpec{File=designFluid.FileName,Counter=plateDirection.SelectedIndex%2==0,
                    Inclination=new[]{0,-90,90}[plateDirection.SelectedIndex/2],Plates=Whole(a[0]),
                    Width=a[1]*.001,Length=a[2]*.001,Gap=a[3]*.001,Beta=a[4],Phi=a[5],Wall=a[6]*.001,Metal=a[7],
                    Pressure=a[8],Enthalpy=a[9],Flow=a[10],ExternalT=a[11],ExternalFlow=a[12],ExternalCp=a[13],
                    ExternalMu=a[14]*.001,ExternalK=a[15],ExternalDensity=a[16],Cells=Whole(a[17])};
                var b=await Task.Run(()=>PlateExchangerSolver.Run(s,token),token);
                token.ThrowIfCancellationRequested();
                var data=new Sheet("板长 m","制冷剂 °C","外侧 °C","热流 W/m²","制冷剂 h W/(m²·K)","总 U W/(m²·K)",
                    "累计 ΔP kPa","摩擦 kPa","加速 kPa","绝压 kPa","焓 kJ/kg","干度","相态","重力 kPa");
                foreach(var v in b.Cells)data.Add(v.Z,v.State.T-273.15,v.External,v.Flux,v.Htc,v.U,v.Drop,
                    v.Friction,v.Accel,v.State.P,v.State.H,v.State.TwoPhase?v.State.Q:double.NaN,v.State.Phase,v.Gravity);
                tables[3]=data;
                reports[3]="BPHE "+Locale.Option(plateDirection)+"   Q "+D5(b.Duty)+" kW   ΔP "+D5(b.Drop)+" kPa   面积 "+D5(b.Area)+
                    " m²   平均 U / h "+D5(b.MeanU)+" / "+D5(b.MeanH)+" W/(m²·K)\r\n出口 "+D5(b.Outlet.T-273.15)+" °C   "+D5(b.Outlet.P)+
                    " kPa   外侧 "+D5(b.ExternalOut)+" °C   外侧 ΔP "+D5(b.ExternalDrop)+" kPa";
            }else{
                var a=coilFields.Select(FieldValue).ToArray();
                var s=new WetCoilSpec{File=designFluid.FileName,Evap=a[0],Superheat=a[1],Flow=a[2],Air=a[3],RH=a[4],
                    Volume=a[5],Pressure=a[6],Face=a[7],Rows=Whole(a[8]),Outer=a[9],FinFraction=a[10]/100,Inner=a[11],
                    AirH=a[12],RefH=a[13],FinParameter=a[14],CellsPerRow=Whole(a[15])};
                var w=await Task.Run(()=>WetCoilSolver.Run(s,token),token);
                token.ThrowIfCancellationRequested();
                var data=new Sheet("沿风向 %","干球 °C","露点 °C","壁温 °C","制冷剂 °C","出口含湿量 g/kg","冷量 kW",
                    "析水 kg/h","表面效率","分区","迎面风速 m/s","干空气 kg/s","制冷剂入口焓 kJ/kg","出风量 m³/h","凝水平均焓 kJ/kg");
                foreach(var v in w.Cells)data.Add(v.Position,v.Dry,v.Dew,v.Surface,v.RefT,v.Omega*1000,
                    v.Duty,v.Condensate,v.Efficiency,v.Wet?"湿":"干",w.Velocity,w.AirMass,w.Inlet.H,w.OutletVolume,w.DrainH);
                tables[3]=data;
                reports[3]="总 / 显 / 潜热 "+D5(w.Duty)+" / "+D5(w.Sensible)+" / "+D5(w.Latent)+" kW   SHR "+D5(w.SHR)+
                    "   析水 "+D5(w.Condensate)+" kg/h\r\n出风 "+D5(w.AirOut.Dry)+" °C   RH "+D5(w.RH)+"%   露点 "+
                    D5(w.AirOut.Dew)+" °C   湿球 "+D5(w.WetBulb)+" °C   湿面积 "+D5(w.WetPercent)+"%";
            }
        }
        static void ComponentPlot(Plot p,Sheet data,string unit,params int[] columns)
        {
            p.XName=data.Header[0];p.YName=unit;
            foreach(int col in columns){
                var line=new Curve{Title=data.Header[col],Color=p.Colors[p.Lines.Count],Width=2.3f,Marked=data.Rows.Count==1};
                foreach(var row in data.Rows)if(Number.Valid((double)row[col]))
                    line.Points.Add(new XY{X=(double)row[0],Y=(double)row[col]});
                if(line.Points.Count!=0)p.Lines.Add(line);
            }
        }
        void DrawComponents(int i)
        {
            bool plate=achpKind.SelectedIndex==0;
            int[][] cols=plate?new[]{new[]{1,2},new[]{3},new[]{4,5},new[]{6},new[]{7,8}}:
                new[]{new[]{1,2,3,4},new[]{5},new[]{6},new[]{7}};
            string[] units=plate?new[]{"温度 / °C","热流 / W/m²","W/(m²·K)","ΔP / kPa","ΔP / kPa"}:
                new[]{"温度 / °C","g/kg 干空气","冷量 / kW","凝结水 / kg/h"};
            ComponentPlot(designPlot,tables[3],units[i],cols[i]);
        }
        double mapCond;
        void SeriesDesign(string title,IEnumerable<XY> points,bool right=false,bool dots=false)
        {
            var line=new Curve{Title=title,Color=designPlot.Colors[designPlot.Lines.Count],Right=right,Width=2.3f,Marked=dots};
            line.Points.AddRange(points);if(line.Points.Count>0)designPlot.Lines.Add(line);
        }
        void TernaryOption(int count){
            if(count==3&&designView.Items.Count==2)designView.Items.Add("三元组成三角相图");
            if(count!=3&&designView.Items.Count==3){
                if(designView.SelectedIndex==2)designView.SelectedIndex=0;
                designView.Items.RemoveAt(2);
            }
        }
        static XY CompositionPoint(double[] fractions){
            PointF p=TernaryProjector.Project(fractions[0],fractions[1],fractions[2]);
            return new XY{X=p.X,Y=p.Y,Break=true,Note=string.Join(" / ",fractions.Select(v=>Number.Show(v*100,5)+"%"))};
        }
        static IEnumerable<XY> LayerPoints(IEnumerable<TubeNode> nodes,Func<TubeNode,double> value){
            bool gap=false;
            foreach(var n in nodes){
                double v=value(n);
                if(Number.Valid(v)){yield return new XY{X=n.Z,Y=v,Break=gap};gap=false;}
                else gap=true;
            }
        }
        void DrawDesign()
        {
            var g=designPlot;int index=designView.SelectedIndex;
            g.Lines.Clear();g.Empty="当前视图暂无可绘制的数据";g.Ternary=null;g.RName="";g.Caption="";
            if(index<0||tables[designMode]==null){g.Reset();return;}
            if(designMode==0){
                if(index==0){
                    g.XName="评估次数";g.YName="综合分";
                    SeriesDesign("可行最优",optimizer.History.Select((v,i)=>new XY{X=i+1,Y=v}).Where(x=>Number.Valid(x.Y)));
                }else if(index==2){
                    g.Ternary=optimizer.Components;
                    g.XName="投影 X";g.YName="投影 Y";
                    SeriesDesign("搜索历史",optimizer.Compositions.Select(CompositionPoint),false,true);
                    g.Lines[0].Color=Color.FromArgb(126,175,185);
                    SeriesDesign("帕累托前沿",ranking.Select(v=>CompositionPoint(v.Blend.Mole)),false,true);
                    g.Lines[1].Color=Color.FromArgb(213,74,28);
                }else{
                    g.XName="GWP100";g.YName="COP";
                    SeriesDesign("非支配解",ranking.Select(v=>new XY{X=v.Gwp,Y=v.Cop,Break=true}),false,true);
                }
            }else if(designMode==1){
                g.XName="管长 / m";
                var nodes=tubeResult.Nodes;
                if(index==0){
                    g.YName="温度 / °C";
                    SeriesDesign("制冷剂",nodes.Select(n=>new XY{X=n.Z,Y=n.State.T-273.15}));
                    SeriesDesign("内壁",nodes.Select(n=>new XY{X=n.Z,Y=n.Wall-273.15}));
                    SeriesDesign("外侧",nodes.Select(n=>new XY{X=n.Z,Y=n.Outer-273.15}));
                }else{
                    if(index==5){
                        g.YName="质量干度 Q";
                        g.Empty="当前工况无两相段，干度不适用。";
                        var quality=LayerPoints(nodes,n=>n.State.TwoPhase?n.State.Q:double.NaN).ToArray();
                        if(quality.Length>0)SeriesDesign("两相段干度",quality,false,true);
                    }else if(index==4){
                        g.YName="物性比";g.RName="Ri";
                        if(!nodes.Any(n=>Number.Valid(n.Richardson))){
                            g.Caption="未启用分层或无单相段 · 显示主体温度";
                            g.YName="主体温度 / K";g.RName="";
                            SeriesDesign("主体温度",nodes.Select(n=>new XY{X=n.Z,Y=n.State.T}));
                        }else{
                            SeriesDesign("cp_bar/cp_b",LayerPoints(nodes,n=>n.CpBarRatio));
                            SeriesDesign("ρ_w/ρ_b",LayerPoints(nodes,n=>n.RhoWallRatio));
                            SeriesDesign("Ri",LayerPoints(nodes,n=>n.Richardson),true);
                        }
                    }else{
                    g.YName=index==1?"h / W/(m²·K)":index==2?"ΔP / kPa":"ΔP / Δz (kPa/m)";
                    SeriesDesign(Locale.Option(designView),nodes.Select(n=>new XY{X=n.Z,Y=index==1?n.Htc:index==2?nodes[0].State.P-n.State.P:n.Gradient,Note=n.State.Phase}));
                    }
                }
            }else if(designMode==3){
                DrawComponents(index);
            }else{
                var m=compressor;
                if(index<2){
                    string unit=index==0?"kg/s":"W";
                    g.XName="实测 / "+unit;g.YName="预测 / "+unit;
                    var vals=m.Data.Select(row=>new XY{X=row[index+2],Y=m.Predict(row[0],row[1],index),Break=true}).ToArray();
                    SeriesDesign("理想线",new[]{vals.Min(x=>x.X),vals.Max(x=>x.X)}.Select(v=>new XY{X=v,Y=v}));
                    SeriesDesign("样本",vals,false,true);
                }else{
                    g.XName="蒸发露点 / °C    (冷凝 "+Number.Show(mapCond,5)+" °C)";g.YName="kg/s";g.RName="W";
                    double min=m.Data.Min(a=>a[0]),max=m.Data.Max(a=>a[0]);
                    var temps=Enumerable.Range(0,61).Select(i=>min+(max-min)*i/60);
                    SeriesDesign("额定流量",temps.Select(x=>new XY{X=x,Y=m.Predict(x,mapCond,0)}));
                    SeriesDesign("功率",temps.Select(x=>new XY{X=x,Y=m.Predict(x,mapCond,1)}),true);
                }
            }
            g.Reset();
        }
    }
}
