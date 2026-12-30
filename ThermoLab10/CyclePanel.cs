using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows.Forms;
using System.Threading;

namespace RefpropQuery
{
    internal sealed partial class QueryForm
    {
        internal Panel cyclePanel;
        internal Fluid cycleFluid;
        internal CycleResult cycle;
        internal CycleSpec cycleInput;
        internal ComboBox boundaryBox,capacityBox,cycleView,metric;
        internal TextBox[] cycleBoxes=new TextBox[7];
        internal Plot cyclePlot;
        internal Grid cycleGrid;
        internal List<CycleRow> cycles;
        internal Sheet scanTable;
        internal int scanVariable;
        Label cycleMessage,lowLabel,highLabel;
        Label[] cards=new Label[4];
        Button runCycle,scanCycle,savePlot,applyRow,valveButton;
        internal Circuit circuit;
        bool fillingCycle,visitedCycle;
        const AnchorStyles LowerLeft=AnchorStyles.Left|AnchorStyles.Bottom;
        const AnchorStyles LowerRight=AnchorStyles.Right|AnchorStyles.Bottom;
        void InitCycle()
        {
            cyclePanel=Ui.Put(this,new Panel{Visible=false,BackColor=Palette.CanvasBg},14,70,1252,692);
            cycleFluid=FindFluid(prefs.Cycle.Code)??FindFluid("R134A");
            InitCycleColumns();
            var p=cycleCenter;
            boundaryBox.SelectedIndexChanged+=delegate{
                bool press=boundaryBox.SelectedIndex==1;
                lowLabel.Text=press?"蒸发绝压 kPa":"蒸发露点 °C";
                highLabel.Text=press?"冷凝绝压 kPa":"冷凝泡点 °C";
                if(fillingCycle)return;
                if(press!=(cycleInput.Boundary==1)){
                    var prior=cycle;
                    cycleBoxes[0].Text=press?(prior==null?"300":Number.Show(prior.A.P)):(prior==null?"0":Number.Show(prior.Dew.T-273.15));
                    cycleBoxes[1].Text=press?(prior==null?"1000":Number.Show(prior.C.P)):(prior==null?"40":Number.Show(prior.Bubble.T-273.15)); 
                }
                cycleInput.Boundary=boundaryBox.SelectedIndex;InvalidateCycle();
            };
            capacityBox.SelectedIndexChanged+=delegate{
                if(fillingCycle)return;
                int selected=capacityBox.SelectedIndex;
                cycleBoxes[6].Text=Number.Show(selected==5&&cycle!=null&&Number.Valid(cycle.Opening)?cycle.Opening:CycleSpec.Defaults[selected]);InvalidateCycle();
            };
            foreach(var box in cycleBoxes)box.TextChanged+=delegate{if(!fillingCycle)InvalidateCycle();};
            cycleView=Ui.C(p,251,0,183,"循环流程图","部件性能","状态点","lg P–h  压焓图","T–s  温熵图","蒸发器温度分布","冷凝器温度分布","过程采样数据","变工况曲线","变工况数据","二维运行包络云图");
            metric=Ui.C(p,445,0,174,CycleResult.Metrics);
            valveButton=Ui.B(p,"阀门标定",445,0,112,ValveDialog);
            scanCycle=Ui.B(p,"变工况扫描",810,0,135,ScanDialog);scanCycle.Anchor=Ui.Right;
            circuit=Ui.Put(p,new Circuit(),251,127,694,374,Ui.All);
            circuit.DeviceDoubleClicked=index=>{
                if(busy||cycle==null)return;
                if(index==2)ValveDialog();
                else {ComponentsDialog();if(cycle==null)BuildCycle();}
            };
            cyclePlot=Ui.Put(p,new Plot{Dots=false,Empty="没有可用曲线，请查看数据中的原因。"},251,127,694,374,Ui.All);
            cycleGrid=Ui.Put(p,new Grid{SelectionMode=DataGridViewSelectionMode.FullRowSelect,MultiSelect=false},251,127,694,374,Ui.All);
            InitCloud(p);
            cycleMessage=new Label();
            cyclePanel.Disposed+=delegate{cycleMessage.Dispose();};
            savePlot=Ui.B(p,"保存图像",251,554,106,SaveCyclePlot);savePlot.Anchor=LowerLeft;
            applyRow=Ui.B(p,"代入选中工况",251,554,136,ApplyRow);applyRow.Anchor=LowerLeft;
            cycleCopy=Ui.B(p,"复制数据",570,554,108,delegate{
                if(cycle==null)throw new Exception("请先计算循环。");
                var sheet=cycleView.SelectedIndex==10?(operating==null?null:operating.Data):cycleView.SelectedIndex>=8?scanTable:cycleView.SelectedIndex==2?CycleReport.States(cycle,false):
                    cycleView.SelectedIndex>=3?CycleReport.States(cycle,true):CycleReport.Performance(cycle);
                if(sheet==null)throw new Exception("请先扫描。");
                sheet.Copy();Status("表格已复制。");
            });
            cycleExport=Ui.B(p,"导出表格",688,554,112,delegate{
                if(cycle==null)throw new Exception("请先计算循环。");
                Export(cycleView.SelectedIndex==10?(operating==null?null:operating.Data):cycleView.SelectedIndex>=8?scanTable:cycleView.SelectedIndex==1?CycleReport.Performance(cycle):
                    CycleReport.States(cycle,cycleView.SelectedIndex>=3));
            });
            cycleView.SelectedIndexChanged+=delegate{DrawCycle();if(cycleView.SelectedIndex==10)ShowCloud();};
            metric.SelectedIndexChanged+=delegate{if(cycleView.SelectedIndex==8)DrawCycle();};
            LoadCycle(prefs.Cycle);
        }

        internal void LoadCycle(CycleSpec s){
            fillingCycle=true;cycleInput=s.Copy();
            try{
                boundaryBox.SelectedIndex=s.Boundary;capacityBox.SelectedIndex=s.Mode;
                double[] v={s.Low,s.High,s.SH,s.SC,s.Isen,s.Drive,s.Target};
                for(int i=0;i<v.Length;i++)cycleBoxes[i].Text=Number.Show(v[i]);
            }finally{fillingCycle=false;}
            InvalidateCycle();
        }
        internal void CycleHeader(){
            selector.Text=cycleFluid+"      ▾";
            star.Text=prefs.Stars.Contains(cycleFluid.Code)?"★ 已收藏":"☆ 收藏";
        }
        void CyclePage(){
            CycleHeader();AcceptButton=runCycle;
            if(!visitedCycle){visitedCycle=true;BuildCycle();}
            else DrawCycle();
        }
        void InvalidateCycle(){
            operating=null;cycle=null;cycles=null;scanTable=null;
            if(cycleView.SelectedIndex>=8)cycleView.SelectedIndex=0;
            DrawCycle();
        }
        CycleSpec ReadCycle(){
            var s=cycleInput.Copy();s.Fast=MapsEnabled&&cycleInput.Fast;s.Code=cycleFluid.Code;s.Mode=capacityBox.SelectedIndex;s.Boundary=boundaryBox.SelectedIndex;
            s.Low=Number.Parse(cycleBoxes[0].Text,lowLabel.Text);s.High=Number.Parse(cycleBoxes[1].Text,highLabel.Text);
            s.SH=Number.Parse(cycleBoxes[2].Text,"过热度");s.SC=Number.Parse(cycleBoxes[3].Text,"过冷度");
            s.Isen=Number.Parse(cycleBoxes[4].Text,"等熵效率");s.Drive=Number.Parse(cycleBoxes[5].Text,"驱动效率");
            s.Target=Number.Parse(cycleBoxes[6].Text,"设定值");s.Validate();return s;
        }
        internal void BuildCycle(){
            if(busy){CancelBatch();return;}
            InvalidateCycle();
            try{
                var spec=ReadCycle();var id=cycleFluid.FileName;
                cycleMessage.Text="正在求解四个部件和换热分段…";
                Work(cyclePanel,runCycle,(token,report)=>new CycleSolver(id,token).Run(spec,true,report),result=>{
                    cycle=result;cycleInput=spec.Copy();prefs.Cycle=spec.Copy();DrawCycle();Save();
                });
            }catch(Exception e){cycleMessage.Text=e.Message;CycleError(e.Message);Status(e.Message,true);}
        }
        void ComponentsDialog(){
            using(var f=Ui.Dialog("部件参数及外侧条件",694,489)){
                var s=cycleInput;
                Ui.L(f,"压缩机与辅机",20,12,310,32,11,true,Ui.Ink);
                Ui.L(f,"逆流换热器",353,12,310,32,11,true,Ui.Ink);
                string[] names={"容积效率 (%)","转速 (rpm)","辅机总电功率 (kW)","蒸发器压降 (kPa)","冷凝器压降 (kPa)","蒸发外侧入口 (°C)","冷凝外侧入口 (°C)","蒸发热容流率 (kW/K)","冷凝热容流率 (kW/K)","蒸发 UA (kW/K)","冷凝 UA (kW/K)"};
                double[] v={s.Vol,s.Rpm,s.Aux,s.DropE,s.DropC,s.Source,s.Sink,s.CE,s.CC,s.UE,s.UC};
                var fields=new TextBox[v.Length];
                for(int i=0;i<v.Length;i++){
                    int x=i<5?20:353,y=54+43*(i<5?i:i-5);
                    Ui.L(f,names[i],x,y,185);
                    fields[i]=Ui.T(f,Number.Show(v[i]),x+186,y,117);
                    if(i>=9)fields[i].Enabled=boundaryBox.SelectedIndex==2;
                }
                var fast=Toggle(f,"UA 迭代启用 Hermite 代理",20,269,306,s.Fast);
                fast.Visible=MapsEnabled;fast.Enabled=boundaryBox.SelectedIndex==2;
                Ui.L(f,"膨胀阀按等焓节流计算，压降由两端压力决定。压缩机驱动损失排向环境。\r\n热容流率为外侧质量流量 × 比热。指定温度或绝压时反算所需 UA。\r\n匹配 UA 时，请输入蒸发露点、冷凝泡点的初值，并设置两侧 UA。",20,317,655,91,9.5f);
                Ui.B(f,"应用参数",510,429,150,delegate{
                    for(int i=0;i<v.Length;i++)v[i]=Number.Parse(fields[i].Text,names[i]);
                    if(v[0]<=0||v[0]>100||v[1]<=0||v[2]<0||v[3]<0||v[4]<0||v.Skip(7).Any(d=>d<=0)||v[5]<=-273.15||v[6]<=-273.15)throw new Exception("请检查效率、转速、压降、温度及换热参数。");
                    s.Fast=fast.Checked;s.Vol=v[0];s.Rpm=v[1];s.Aux=v[2];s.DropE=v[3];s.DropC=v[4];s.Source=v[5];s.Sink=v[6];s.CE=v[7];s.CC=v[8];s.UE=v[9];s.UC=v[10];
                    f.DialogResult=DialogResult.OK;
                },true);
                if(f.ShowDialog(this)==DialogResult.OK)InvalidateCycle();
            }
        }
        void ValveDialog(){
            if(cycle==null)throw new Exception("请先计算循环，再提供相同工况的阀门流量标定数据。");
            var v=cycle;
            using(var f=Ui.Dialog("膨胀阀   /   同工况开度估算",612,477)){
                Ui.L(f,cycleFluid.Code+"    阀前 "+Number.Show(v.C.P,7)+" kPa    阀后 "+Number.Show(v.D.P,7)+" kPa    进液 "+Number.Show(v.C.T-273.15,6)+" °C",19,13,575,33,10,true,Ui.Ink);
                Ui.L(f,"请粘贴以上工况的实测数据，每行两列，开度 (%) 和质量流量 (kg/h)。\r\n允许空格、逗号或制表符分隔。按流量线性插值，超出标定范围不外推。",20,54,575,61);
                var data=Ui.Put(f,new TextBox{Multiline=true,AcceptsReturn=true,ScrollBars=ScrollBars.Vertical,MaxLength=20000},21,126,568,211);
                if(CycleSolver.SameValve(v,cycleFluid.FileName))data.Text=v.Spec.ValveData;
                Ui.L(f,"目标流量  "+Number.Show(v.Flow*3600,7)+" kg/h    "+(v.ValveNote!=""?v.ValveNote:"标定后可由流量估算开度，也可按开度计算流量。"),20,345,572,43);
                Ui.B(f,"移除标定",20,413,121,delegate{data.Clear();f.DialogResult=DialogResult.OK;});
                Ui.B(f,"应用标定",449,413,140,delegate{CycleSolver.ValveCurve(data.Text);f.DialogResult=DialogResult.OK;},true);
                if(f.ShowDialog(this)!=DialogResult.OK)return;
                cycleInput.ValveData=data.Text;cycleInput.ValveHigh=v.C.P;cycleInput.ValveLow=v.D.P;
                cycleInput.ValveTemperature=v.C.T;cycleInput.ValveFluid=cycleFluid.FileName;
                if(string.IsNullOrWhiteSpace(data.Text)&&v.Spec.Mode==5){
                    capacityBox.SelectedIndex=2;cycleBoxes[6].Text=Number.Show(v.Flow);
                }
            }
            BuildCycle();
        }
        void ScanDialog(){
            if(busy){CancelBatch();return;}
            if(cycle==null)throw new Exception("请先计算基准循环。");
            var spec=cycle.Spec;
            using(var f=Ui.Dialog("变工况扫描",552,325)){
                int[] allowed=Enumerable.Range(0,CycleSpec.Variables.Length).Where(spec.Allowed).ToArray();
                Ui.L(f,"扫描变量",20,20,122);
                var k=Ui.C(f,148,20,365,allowed.Select(i=>CycleSpec.Variables[i]).ToArray());
                Ui.L(f,"起始值",20,73,112);var a=Ui.T(f,"",148,73,119);
                Ui.L(f,"终止值",283,73,85);var b=Ui.T(f,"",387,73,126);
                Ui.L(f,"采样点数",20,121,114);
                var count=Ui.Put(f,new NumericUpDown{Minimum=2,Maximum=101,Value=11},148,121,119,29);
                Ui.L(f,"保留其他输入及负荷模式。温差交叉与失败点在曲线上断开。\r\n可在「变工况数据」中选中任意成功行，代入并重新求解。",20,164,509,66);
                Action suggest=delegate{
                    int i=allowed[k.SelectedIndex];double z=spec.Get(i);
                    double span=i==0||i==1||i==8||i==9?5:i==2||i==3?3:i==6||i==7?10:Math.Max(.01,z*.1);
                    a.Text=Number.Show(i==0||i==1||i==8||i==9?z-span:Math.Max(0,z-span));
                    b.Text=Number.Show(i==4||i==12||i==13||i==16?Math.Min(100,z+span):z+span);
                };
                k.SelectedIndexChanged+=delegate{suggest();};suggest();
                double from=0,to=0;
                Ui.B(f,"开始扫描",353,251,160,delegate{
                    from=Number.Parse(a.Text,"起始值");to=Number.Parse(b.Text,"终止值");
                    if(from==to)throw new Exception("起止值应不同。");
                    f.DialogResult=DialogResult.OK;
                },true);
                if(f.ShowDialog(this)==DialogResult.OK)StartScan(allowed[k.SelectedIndex],from,to,(int)count.Value);
            }
        }
        internal void StartScan(int variable,double from,double to,int n){
            var spec=cycle.Spec;string id=cycleFluid.FileName;
            cycles=null;scanTable=null;scanVariable=variable;
            cycleView.SelectedIndex=8;DrawCycle();cycleMessage.Text="正在扫描…";
            Work(cyclePanel,scanCycle,(token,msg)=>new CycleSolver(id,token).Sweep(spec,variable,from,to,n,msg),rows=>{
                cycles=rows;scanTable=CycleReport.Sweep(variable,rows);
                cycleView.SelectedIndex=rows.Any(a=>a.Result!=null&&a.Result.Feasible)?8:9;DrawCycle();
            });
        }
        internal void ApplyRow(){
            if(cycles==null||cycleGrid.CurrentRow==null)return;
            var row=cycles[cycleGrid.CurrentRow.Index];
            if(row.Result==null)throw new Exception(row.Error);
            LoadCycle(row.Spec);cycleView.SelectedIndex=0;BuildCycle();
        }
        void SaveCyclePlot(){
            if(cycle==null)return;
            if(cycleView.SelectedIndex!=0){
                if(cycleView.SelectedIndex!=10&&cyclePlot.Lines.Count==0)throw new Exception("暂无图表。");
                using(var dlg=new SaveFileDialog{Filter=Locale.T("高清 PNG|*.png|矢量 SVG|*.svg|PDF 文档|*.pdf"),FileName="ThermoLab_"+cycleFluid.Code+Locale.T("_循环图")})
                    if(dlg.ShowDialog(this)==DialogResult.OK){if(cycleView.SelectedIndex==10)cloud.Save(dlg.FileName);else cyclePlot.Save(dlg.FileName);}
                return;
            }
            using(var dlg=new SaveFileDialog{Filter=Locale.T("PNG 图像|*.png"),FileName="ThermoLab_"+cycleFluid.Code+Locale.T("_流程图")})
                if(dlg.ShowDialog(this)==DialogResult.OK)using(var img=new Bitmap(circuit.Width,circuit.Height)){
                    circuit.DrawToBitmap(img,circuit.ClientRectangle);img.Save(dlg.FileName,System.Drawing.Imaging.ImageFormat.Png);
                }
        }
        internal void DrawCycle(){
            try{RenderCycleView();}finally{UpdateAvailability();}
        }
        void RenderCycleView(){
            var v=cycle;int m=cycleView.SelectedIndex;
            bool scan=m==8||m==9;
            cloud.Visible=m==10&&operating!=null;cloudMetric.Visible=m==10;
            bool table=m==1||m==2||m==7||m==9;
            if(circuit.Result!=v){
                circuit.ClearFocus();circuit.Dead=null;
                if(v!=null)try{circuit.Dead=RefpropNative.Query(cycleFluid.FileName,"TP",298.15,101.325,false,true);}
                catch(Exception e){v.Notes.Add("死态物性不可用 "+e.Message);}
            }
            circuit.Visible=v==null||m==0;circuit.Result=v;circuit.Invalidate();
            cyclePlot.Visible=v!=null&&!table&&m!=0&&m!=10;cycleGrid.Visible=v!=null&&table;
            metric.Visible=m==8;valveButton.Visible=m!=8&&m!=10;savePlot.Visible=!table&&v!=null;applyRow.Visible=m==9&&cycles!=null;
            cyclePlot.Lines.Clear();cyclePlot.Reset();cycleGrid.Bind(null);
            var values=v==null?null:new[]{v.Cold,v.Total,v.COP,v.HP};
            for(int i=0;i<4;i++)cards[i].Text=v==null?"—":Number.Show(values[i],5);
            UpdateStates();
            if(v==null){
                CheckCycleHealth(false);
                cycleMessage.Text="按字段标注的单位输入，压力为绝压。";
                if(page==9)Status("点击「示例」加载 R134A 默认参数。顶部单独选择循环工质，「当前工质」沿用查询页工质。");
                return;
            }
            cycleGrid.Digits=prefs.Precision;
            cycleMessage.ForeColor=v.Feasible?Ui.Muted:Color.Firebrick;
            cycleMessage.Text=(v.Feasible?"":"温差交叉，负荷不可实现   ")+(v.Spec.Boundary==2?"UA 匹配 "+v.Iterations+" 次    ":"")+
                "蒸发 "+Number.Show(v.Dew.T-273.15,5)+" °C    冷凝 "+Number.Show(v.Bubble.T-273.15,5)+" °C    制热 "+Number.Show(v.Heat,5)+" kW    能量残差 "+(Math.Abs(v.Residual)<1e-10?"< 1E-10":Number.Show(Math.Abs(v.Residual),3))+" kW";
            CheckCycleHealth(false);
            if(m==10){DisplayCloud();return;}
            if(m==1){cycleGrid.Bind(CycleReport.Performance(v),92,164,161,95,275);cycleGrid.Numeric(2);}
            if(m==2||m==7)cycleGrid.Bind(CycleReport.States(v,m==7),128,126,123,126,155,127,125,108,111,124);
            if(m==3||m==4)CycleReport.Diagram(cyclePlot,v,m);
            if(m==5||m==6)CycleReport.Temperature(cyclePlot,v,m==5);
            if(scan){
                if(cycles==null){cycleMessage.Text="请点击右上角「变工况扫描」。";return;}
                if(m==9)cycleGrid.Bind(scanTable);
                int j=metric.SelectedIndex,valid=0;
                var curve=new Curve{Title=CycleResult.Metrics[j],Color=Ui.Teal,Marked=true,Width=2.4f};
                bool gap=false;
                foreach(var row in cycles){
                    var r=row.Result;
                    if(r==null||!r.Feasible){gap=true;continue;}
                    valid++;
                    double y=r.Values()[j];if(!Number.Valid(y)){gap=true;continue;}
                    curve.Points.Add(new XY{X=row.X,Y=y,Break=gap});gap=false;
                }
                cyclePlot.LogY=false;cyclePlot.XName=CycleSpec.Variables[scanVariable];cyclePlot.YName=CycleResult.Metrics[j];
                cyclePlot.Caption=cycleFluid.Code+"    /    "+cyclePlot.XName+"    /    "+cyclePlot.YName;
                if(curve.Points.Count>0)cyclePlot.Lines.Add(curve);
                cyclePlot.Reset();
                cycleMessage.Text="基准值见性能摘要    ·    可行 "+valid+" / "+cycles.Count+"    ·    温差交叉 "+cycles.Count(x=>x.Result!=null&&!x.Result.Feasible)+"    ·    失败 "+cycles.Count(x=>x.Result==null);
                cycleMessage.ForeColor=valid<cycles.Count?Color.Firebrick:Ui.Muted;
                Status("变工况数据可查看每点的结果和异常原因。曲线仅连接换热温差为正的连续点。",valid<cycles.Count);return;
            }
            string hint=m==3||m==4?"压缩路径采用等熵效率近似，节流按等焓平衡态采样。滚轮缩放，双击复位。":"单级稳态循环   ·   压力均为绝压，COP 按含辅机的总电功率计算。";
            Status(v.Notes.Count>0?"收到 "+v.Notes.Count+" 条提示，点击查看详情。":hint,v.Notes.Count>0,string.Join("\r\n",v.Notes));
        }
    }
}




