using System;
using System.Collections.Generic;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.IO;

namespace RefpropQuery
{
    internal sealed partial class QueryForm : Form
    {
        internal readonly List<Fluid> all=Fluid.Read();
        internal readonly Properties props=new Properties();
        internal Preferences prefs;
        internal Fluid fluid;
        internal List<Fluid> group;
        internal int page;
        readonly string[] titles={"单点查询","饱和物性","批量计算","物性曲线","工质对比","历史记录","自定义混合物","热力学图","相平衡分析","制冷循环","高级循环与替代","配方寻优与部件","充注、复叠与动态","自由拓扑网络","系统设置"};
        Panel content;
        Label status;
        internal Button star,selector;
        internal Button[] nav=new Button[14];
        bool closeAfterWork;
        internal Panel pointPanel,satPanel,batchPanel,historyPanel;
        internal Grid pointGrid,satGrid,historyGrid;
        internal ComboBox pair,satPair;
        internal TextBox[] values=new TextBox[3];
        ComboBox[] units=new ComboBox[3];
        Label[] labels=new Label[3];
        Label pointLabel,satLabel,groupLabel,phaseBadge;
        Button[] pointActions,satActions;
        Button calculate,saturate,groupEdit,diff;
        internal List<Sample> points=new List<Sample>(),sats=new List<Sample>();
        internal bool updating,relative;
        string detail="",statusSource="";
        public QueryForm()
        {
            string warning=null;
            try { prefs=Preferences.Read(); }
            catch(Exception e){prefs=new Preferences();warning="设置文件读取失败，已采用默认值。"+e.Message;}
            if(!RefpropNative.References.Contains(prefs.ReferenceState))prefs.ReferenceState="DEF";
            RefpropNative.ReferenceState=prefs.ReferenceState;
            props.Set(prefs.Units,prefs.Atmosphere);
            foreach(var recipe in prefs.Recipes)all.Add(recipe.Item());
            fluid=FindFluid(prefs.Code)??all.First();
            group=GroupFrom(prefs.Group);
            if(group.Count==0)group.Add(fluid);
            updating=true;
            SuspendLayout();
            Text="ThermoLab 0.1.0  ·  热物性与热力循环工程工作台";
            try{var appIcon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);if(appIcon!=null)Icon=appIcon;}catch{}
            StartPosition=FormStartPosition.CenterScreen;
            AutoScaleMode=AutoScaleMode.None;
            Font=Ui.Face(10);ForeColor=Palette.Body;BackColor=Palette.CanvasBg;
            DoubleBuffered=true;
            ClientSize=new Size(1280,800);
            MinimumSize=SizeFromClientSize(new Size(1040,618));
            Locale.English=prefs.EnglishUI;
            Locale.Register(all);
            InitFrame();
            status.Click+=delegate{if(detail!="")Locale.Message(this,detail,"计算信息");};
            InitPoint(); InitBatch(); InitHistory();InitMix();InitProfessional();InitCycle();InitAdvanced();InitDesign();InitDynamics();InitNetwork();
            InitSettings();
            InitInspector();
            Locale.Bind(this);
            Info(); updating=false;
#if CHECKS
            if(Checks.LegacyView)SetAllModules(true);
#endif
            RefreshFeatures();
            Go(0);
            ResumeLayout(true);
            var screen=Screen.FromControl(this).WorkingArea;
            ClientSize=new Size(Math.Min(prefs.Width,screen.Width-22),Math.Min(prefs.Height,screen.Height-48));
            if(prefs.Big)WindowState=FormWindowState.Maximized;
            TopMost=prefs.Pinned;
            Shown+=delegate{ LayoutWorkbench();if(prefs.DefaultStartTab==9)Go(9);else Calculate(false); if(warning!=null)Status(warning,true); };
            FormClosing+=(s,e)=> {
                if(busy){closeAfterWork=true;CancelBatch();e.Cancel=true;Status("正在取消计算并回收子进程，随后自动关闭。");return;}
                if(WindowState==FormWindowState.Normal){prefs.Width=ClientSize.Width;prefs.Height=ClientSize.Height;}
                prefs.Big=WindowState==FormWindowState.Maximized;
                Save();
            };
        }

        internal Fluid FindFluid(string key){return all.FirstOrDefault(v=>v.Code==key);}
        List<Fluid> GroupFrom(string text){return text.Split(',').Select(FindFluid).Where(v=>v!=null).Distinct().ToList();}
        string Codes(){return string.Join(",",group.Select(v=>v.Code));}
        void Status(string msg,bool warn=false,string more="")
        {
            statusSource=msg;detail=more!=""?more:msg;
            FitStatus();
            status.ForeColor=warn?Palette.DangerInk:Ui.Muted;
            status.Cursor=Cursors.Hand;
        }
        void FitStatus(){
            string text=Locale.T(statusSource)??"";
            bool longMessage=text.IndexOfAny(new[]{'\r','\n'})>=0||
                TextRenderer.MeasureText(text,status.Font).Width>status.ClientSize.Width-status.Padding.Horizontal;
            status.Text=longMessage?"点击查看完整计算信息。":statusSource;
            Locale.Tip(tips,status,detail);
        }
        internal bool Save()
        {
            if(updating)return false;
            prefs.Code=fluid.Code; prefs.Group=Codes(); prefs.Units=props.Encode();
            prefs.ScanPair=lastPair;prefs.Scan=lastScan;prefs.Multi=batchMulti.Checked;
            prefs.Colors=plot.Colors.Select(c=>c.ToArgb()).ToArray();prefs.TypeSize=plot.TypeSize;
            prefs.Dash=plot.Dash;prefs.Dots=plot.Dots;prefs.Thick=plot.Thick;
            double a,b;
            if(GetInput(0,out a)&&GetInput(1,out b)){prefs.A=a;prefs.B=b;prefs.Pair=Pair;}
            if(GetInput(2,out a)){prefs.Sat=Sat;prefs.SatA=a;}
            try{prefs.Save();return true;}catch(Exception e){Status("设置保存失败  "+e.Message,true);return false;}
        }
        void Info()
        {
            selector.Text=fluid+"      ▾";
            star.Text=prefs.Stars.Contains(fluid.Code)?"★ 已收藏":"☆ 收藏";
            if(page==9)CycleHeader();
            if(page==10)AdvancedHeader();
            if(page==11)DesignHeader();
            if(page==13)NetworkHeader();
            groupLabel.Text="已选 "+group.Count+" 种    "+Codes().Replace(",","   /   ");
            if(batchPanel!=null)GroupInfo();
        }
        void Favorite(Fluid item)
        {
            if(!prefs.Stars.Remove(item.Code))prefs.Stars.Insert(0,item.Code);
            Info();Save();
        }
        void ChooseFluid()
        {
            if(page==4||((page==2||page==3)&&batchMulti.Checked)){ChooseGroup();return;}
            if(page==12){dynamics[dynamicsIndex].Pickers[0].PerformClick();return;}
            if(page==11&&designMode==0){
                var pick=Pick(new[]{(Fluid)benchmark.SelectedItem},false);
                if(pick!=null)benchmark.SelectedItem=pick[0];
                return;
            }
            if(page==6){CopyMixture();return;}
            if(page==13){PickNetwork();return;}
            if(page==10){PickAdvanced();return;}
            if(page==11){ChooseDesignFluid();return;}
            if(page==9){
                var picked=Pick(new[]{cycleFluid},false);
                if(picked!=null&&picked[0]!=cycleFluid){cycleFluid=picked[0];CycleHeader();InvalidateCycle();}
                return;
            }
            var result=Pick(new[]{fluid},false);
            if(result==null)return;
            bool changed=fluid!=result[0];
            fluid=result[0];Info();
            if(changed && !batchMulti.Checked) InvalidateBatch();
            points.Clear();sats.Clear();
            if(page==0)Calculate(true);
            if(page==1)CalculateSat(true);
            if(changed)ProFluidChanged();
            Save();
        }
        void ChooseGroup()
        {
            var result=Pick(group,true);
            if(result==null)return;
            group=result;Info();
            if(page==4)Calculate(true);
            if(batchMulti.Checked)InvalidateBatch();
            Save();
        }
        internal void Go(int index)
        {
            if(busy)return;
            if(index<0||index>14)throw new ArgumentOutOfRangeException("index");
            if(index>=10&&index<=13&&!Allowed(index))index=0;
            page=index;
            RouteHeader();
            pointPanel.Visible=page==0||page==4;
            satPanel.Visible=page==1;
            historyPanel.Visible=page==5;
            batchPanel.Visible=page==2||page==3;
            selector.Visible=star.Visible=true;
            AcceptButton=null;
            mixPanel.Visible=page==6;
            diagramPanel.Visible=page==7;
            phasePanel.Visible=page==8;
            cyclePanel.Visible=page==9;
            advancedPanel.Visible=page==10;
            designPanel.Visible=page==11;
            dynamicsPanel.Visible=page==12;
            networkPanel.Visible=page==13;
            if(page==14){SyncSettings();Status("选项变更自动保存。当地大气压在按回车或离开输入框时生效。");}
            else if(page==13)NetworkPage();
            else if(page==12)DynamicsPage();
            else if(page==11)DesignPage();
            else if(page==10)AdvancedPage();
            else if(page==9)CyclePage();
            else {Info();if(page>=6)ProPage();}
            if(page==0 || page==4)
            {
                bool compare=page==4;
                groupEdit.Visible=groupLabel.Visible=diff.Visible=compare;
                InfoPoint(compare);
                calculate.Text=compare?"对比工质":"查询物性";
                pointGrid.Top=compare?162:119;
                pointGrid.Height=pointPanel.Height-pointGrid.Top;
                AcceptButton=calculate;
                if(IsHandleCreated) Calculate(false);
            }
            if(page==1){AcceptButton=saturate;CalculateSat(false);}
            if(page==2||page==3)BatchPage();
            if(page==5){ShowHistory();Status("双击恢复工况。范围记录恢复至批量预览，外部导入的数据不写入历史。");}
            LayoutWorkbench();UpdateAvailability();
        }
        Panel PagePanel(){return Ui.Put(content,new Panel{Visible=false},0,0,947,595,Ui.All);}
        string Pair { get{return Ui.Pairs[pair.SelectedIndex];} }
        string Sat { get{return satPair.SelectedIndex==0?"PQ":"TQ";} }
        string keys="TPP";
        Property Input(int i){return props[keys[i]];}
        internal bool GetInput(int i,out double result)
        {
            if(!Number.Try(values[i].Text,out result))return false;
            result=Input(i).ToBase(result);
            return Number.Valid(result);
        }
        void SetInput(int i,double v)
        {
            var p=Input(i);
            units[i].Items.Clear(); units[i].Items.AddRange(p.Options);
            units[i].SelectedIndex=p.Index;
            labels[i].Text=p.Name+(p.Key=="P"?(p.Unit.EndsWith("(g)")?"  · 表压":"  · 绝压"):"");
            values[i].Text=Number.Valid(v)?Number.Show(p.ToDisplay(v)):"";
        }
        internal bool ChangeUnits(Action change)
        {
            var oldUnits=new Properties();oldUnits.Set(props.Encode(),prefs.Atmosphere);
            var v=new double[3];for(int i=0;i<3;i++)if(!GetInput(i,out v[i]))v[i]=double.NaN;
            updating=true;
            try{
                change();
                for(int i=0;i<3;i++)SetInput(i,v[i]);
                foreach(var g in new[]{pointGrid,satGrid,historyGrid,batchGrid})g.Digits=prefs.Precision;
            }finally{updating=false;}
            RenderBatch();
            if(page==0||page==4)RenderPoints();
            if(page==1)RenderSat();
            if(page==5)ShowHistory();
            ProUnits(oldUnits);
            RouteHeader();return Save();
        }
        internal void SetConditions(string code,double a,double b)
        {
            updating=true;
            pair.SelectedIndex=Array.IndexOf(Ui.Pairs,code);keys=code+keys[2];
            SetInput(0,a);SetInput(1,b);
            updating=false;
            ClearPoints();
        }
        void ClearPoints()
        {
            points.Clear();pointGrid.Bind(null);phaseBadge.Visible=false;pointLabel.Left=0;UpdateAvailability();pointLabel.Text="输入条件后点击查询";
            Status("输入已更新。按 Enter 重新计算。");
        }
        void ClearSat()
        {
            sats.Clear();satGrid.Bind(null);UpdateAvailability();satLabel.Text="按温度或压力查询泡点与露点";
            Status("请重新查询饱和物性。");
        }
        void PairChanged()
        {
            if(updating)return;
            var old=new Dictionary<char,double>{{'T',298.15},{'P',101.325},{'D',1},{'H',300},{'S',1},{'Q',0}};
            for(int i=0;i<2;i++){double d;if(GetInput(i,out d))old[keys[i]]=d;}
            SetConditions(Pair,old[Pair[0]],old[Pair[1]]);
        }
        Button[] Actions(Panel p,Grid grid,int y)
        {
            var copy=Ui.B(p,"复制全部",p.Width-214,y,101,delegate{
                if(grid.Data==null||grid.RowCount==0)throw new Exception("请先计算。");
                grid.Data.Copy();Status("已复制，可直接粘贴到 Excel。");
            });copy.Anchor=Ui.Right;
            var export=Ui.B(p,"导出表格",p.Width-104,y,104,()=>Export(grid.Data));export.Anchor=Ui.Right;
            return new[]{copy,export};
        }
        void Export(Sheet data)
        {
            if(data==null||data.Rows.Count==0)throw new Exception("请先生成数据。");
            using(var d=new SaveFileDialog {Filter=Locale.T("Excel 工作簿|*.xlsx|CSV 文件|*.csv"),FileName="ThermoLab_"+Locale.FileTitle(titles[page])+"_"+DateTime.Now.ToString("yyyyMMdd_HHmmss",Number.Inv)})
                if(d.ShowDialog(this)==DialogResult.OK){Files.Export(d.FileName,data);Status("已导出  "+d.FileName);}
        }
        void InitPoint()
        {
            pointPanel=PagePanel();satPanel=PagePanel();
            var p=pointPanel;var s=satPanel;
            Ui.L(p,"已知参数",0,0,170);Ui.L(s,"饱和条件",0,0,170);
            pair=Ui.C(p,1,27,184,Ui.PairLabels);
            satPair=Ui.C(s,1,27,184,"给定压力  PQ","给定温度  TQ");
            pair.SelectedIndex=Math.Max(0,Array.IndexOf(Ui.Pairs,prefs.Pair));
            satPair.SelectedIndex=prefs.Sat=="TQ"?1:0;
            keys=Pair+Sat[0];
            for(int i=0;i<3;i++)
            {
                int ix=i,x=i==1?446:204;Panel parent=i==2?s:p;
                labels[i]=Ui.L(parent,"",x,0,214);
                values[i]=Ui.T(parent,"",x,27,112);
                units[i]=Ui.C(parent,x+117,27,109);
                units[i].Font=Ui.Face(9.4f);
                SetInput(i,new[]{prefs.A,prefs.B,prefs.SatA}[i]);
                values[i].TextChanged+=delegate{if(!updating){CheckPointField(ix);if(ix==2)ClearSat();else ClearPoints();}};
                units[i].SelectedIndexChanged+=delegate{
                    if(updating||units[ix].SelectedIndex<0)return;
                    int target=units[ix].SelectedIndex;
                    ChangeUnits(delegate{Input(ix).Index=target;});
                };
            }
            pair.SelectedIndexChanged+=delegate{PairChanged();};
            satPair.SelectedIndexChanged+=delegate{
                if(updating)return;
                updating=true;keys=keys.Substring(0,2)+Sat[0];SetInput(2,Sat=="PQ"?101.325:298.15);updating=false;ClearSat();
            };
            calculate=Ui.B(p,"查询物性",691,22,135,()=>Calculate(true),true,36);
            saturate=Ui.B(s,"查询饱和物性",450,22,155,()=>CalculateSat(true),true,36);
            pointGrid=Ui.Put(p,new Grid{Digits=prefs.Precision},0,119,947,476,Ui.All);
            pointGrid.CellPainting+=(sender,e)=>{
                if(page!=0||e.ColumnIndex!=0||e.RowIndex<0||e.CellBounds.Width<245)return;
                int i=e.RowIndex;
                string tag=i==0?"热力学性质":i==9?"输运性质":i==13?"其他物性":i==20&&Extended?"物性偏导":"";
                if(tag=="")return;
                if(TextRenderer.MeasureText(Convert.ToString(e.FormattedValue),e.CellStyle.Font).Width+122>e.CellBounds.Width)return;
                e.Paint(e.ClipBounds,e.PaintParts);
                var badge=new Rectangle(e.CellBounds.Right-98,e.CellBounds.Top+(e.CellBounds.Height-22)/2,90,22);
                Palette.Round(e.Graphics,badge,5,Palette.PrimarySoft,Palette.PrimarySoft);
                TextRenderer.DrawText(e.Graphics,Locale.T(tag),pointGrid.ColumnHeadersDefaultCellStyle.Font,badge,Palette.Primary,
                    TextFormatFlags.VerticalCenter|TextFormatFlags.HorizontalCenter|TextFormatFlags.SingleLine);
                e.Handled=true;
            };
            satGrid=Ui.Put(s,new Grid{Digits=prefs.Precision},0,122,947,473,Ui.All);
            phaseBadge=Ui.L(p,"",0,79,118,27,9.5f,true,Palette.Primary);
            phaseBadge.TextAlign=ContentAlignment.MiddleCenter;phaseBadge.Visible=false;
            pointLabel=Ui.L(p,"",0,76,530,33,10,true,Ui.Ink);
            
            groupEdit=Ui.B(p,"选择对比工质",0,75,134,ChooseGroup);
            groupLabel=Ui.L(p,"",145,74,482,34,9.5f,true,Ui.Ink);
            diff=Ui.B(p,"显示相对差",672,75,154,delegate{relative=!relative;RenderPoints();});
            pointLabel.Visible=false;
            satLabel=Ui.L(s,"",0,69,589,50,9.5f,true,Ui.Ink);
            pointActions=Actions(p,pointGrid,76);
            satActions=Actions(s,satGrid,78);
            foreach(var input in new Control[]{pair,satPair,values[0],values[1],values[2],units[0],units[1],units[2]}){
                var host=input.Parent;int x=input.Left,w=input.Width;
                Ui.Put(host,new FramedInput(input),x,26,w,34);
            }
            calculate.Top=saturate.Top=25;
            InfoPoint(false);
        }
        void InfoPoint(bool compare)
        {
            pointLabel.Visible=true;
            pointLabel.Top=compare?117:76;
            if(compare){phaseBadge.Visible=false;pointLabel.Left=0;}
            foreach(Button b in pointPanel.Controls.OfType<Button>().Where(b=>Locale.Raw(b)=="复制全部"||Locale.Raw(b)=="导出表格")) b.Top=pointLabel.Top;
        }
        void Remember(string kind,string code,double a,double b)
        {
            var r=new Record{Time=DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss",Number.Inv),Kind=kind,Pair=code,A=a,B=b,Fluid=fluid.Code,
                Group=kind=="对比"||(kind=="范围"&&batchMulti.Checked)?Codes():"",Scan=kind=="范围"?(double[])lastScan.Clone():null};
            prefs.History.RemoveAll(h=>h.Kind==r.Kind&&h.Pair==code&&h.A==a&&h.B==b&&h.Group==r.Group&&h.Fluid==r.Fluid
                && (r.Scan==null||h.Scan!=null&&h.Scan.SequenceEqual(r.Scan)));
            prefs.History.Insert(0,r);
            if(prefs.History.Count>300)prefs.History.RemoveRange(300,prefs.History.Count-300);
            Save();
        }
        internal void Calculate(bool record)
        {
            InfoPoint(page==4);
            ClearPoints();
            CheckPointField(0);CheckPointField(1);
            double a,b;
            if(!GetInput(0,out a)||!GetInput(1,out b)){Status("请输入两项有效数字。",true);return;}
            foreach(var v in page==4?group:new List<Fluid>{fluid})
            {
                var sample=new Sample{Fluid=v,A=a,B=b};sample.Run(Pair);CheckSolid(sample,Pair);points.Add(sample);
            }
            RenderPoints();
            if(record&&points.Any(r=>r.State!=null))Remember(page==4?"对比":"单点",Pair,a,b);
        }
        void Notes(List<Sample> list,string ok)
        {
            string errors=string.Join("\r\n",list.Where(r=>r.Note!="").Select(r=>r.Fluid.Code+"  "+r.Note));
            if(errors.Length>0) Status("点击查看详情    "+errors.Split('\r')[0],true,errors);
            else Status(ok);
        }
        string Format(double v){return Number.Show(v,prefs.Precision);}
        internal void RenderPoints()
        {
            if(points.Count==0)return;
            var first=points[0];
            if(page==0)
            {
                if(first.State==null){FramedInput.Error(values[0],true);FramedInput.Error(values[1],true);pointLabel.Text="计算失败";Notes(points,"");return;}
                var d=new Sheet("物性参数","符号",fluid.Code+"  ·  "+first.State.Phase,"单位");
                if(fluid.Custom)d.KeepPrefix(2,fluid.Code.Length);
                foreach(var prop in VisibleProperties)d.Add(prop.Name,prop.Symbol,prop.Value(first.State),prop.Unit);
                AppendPhaseData(d,first.State);
                if(first.Note!=""){
                    d.Add("警告信息","",first.Note,"");
                    if(first.Note.Contains("冻结")||first.Note.Contains("干冰"))FramedInput.Error(values[0],true);
                }
                pointGrid.Bind(d,-34,-14,-30,-22);
                pointGrid.Numeric(2);
                string phase=first.State.Phase;
                bool critical=phase.Contains("临界"),mixed=phase.Contains("两相");
                bool vapor=phase.Contains("气")||phase.Contains("汽");
                phaseBadge.ForeColor=critical?Palette.WarnInk:mixed?Palette.OkInk:vapor?Color.Indigo:Palette.Primary;
                phaseBadge.BackColor=critical?Palette.WarnSoft:mixed?Palette.OkSoft:vapor?Color.Lavender:Palette.PrimarySoft;
                phaseBadge.Text=phase;phaseBadge.Visible=true;pointLabel.Left=130;
                UpdateAvailability();
                pointLabel.Text=fluid.Code+"     ·     "+Pair+"    "+(Pair.EndsWith("Q")?"干度按质量计":"");
                Notes(points,"选中数值可按 Ctrl+C 复制。表面张力对应饱和界面。“—” 表示无可用值。");
                return;
            }
            diff.Text=relative?"显示实际值":"显示相对差";
            pointLabel.Text=relative?"相对 "+first.Fluid.Code+" 的差异   ·   基准为零时不计算":"同一工况    /    蓝色为最小值，橙色为最大值";
            var sheet=new Sheet(new[]{"物性参数","单位"}.Concat(points.Select(r=>r.Fluid.Code)).ToArray());
            for(int i=0;i<points.Count;i++)if(points[i].Fluid.Custom)sheet.KeepPrefix(i+2,points[i].Fluid.Code.Length);
            sheet.Add(new object[]{"相态",""}.Concat(points.Select(r=>(object)(r.State==null?"计算失败":r.State.Phase))).ToArray());
            foreach(var p in VisibleProperties)
            {
                double basis=p.Value(first.State);
                sheet.Add(new object[]{p.Name,relative?"%":p.Unit}.Concat(points.Select(r=>{
                    double v=p.Value(r.State);
                    return (object)(relative?(basis==0?double.NaN:(v-basis)*100/Math.Abs(basis)):v);
                })).ToArray());
            }
            if(points.Any(r=>r.Note!=""))sheet.Add(new object[]{"信息",""}.Concat(points.Select(r=>(object)r.Note)).ToArray());
            pointGrid.Bind(sheet,150,120);UpdateAvailability();
            pointGrid.Columns[1].Frozen=true;
            for(int i=2;i<pointGrid.ColumnCount;i++)pointGrid.Numeric(i);
            for(int i=1;i<=VisibleProperties.Count();i++)
            {
                double[] vals=sheet.Rows[i].Skip(2).Cast<double>().Where(Number.Valid).ToArray();
                if(vals.Length<2||vals.Min()==vals.Max())continue;
                for(int j=2;j<sheet.Header.Length;j++){
                    double v=(double)sheet.Rows[i][j];
                    if(v==vals.Min())pointGrid[j,i].Style.BackColor=Color.FromArgb(216,235,253);
                    if(v==vals.Max())pointGrid[j,i].Style.BackColor=Color.FromArgb(255,233,203);
                }
            }
            Notes(points,relative?"相对差按（当前值 − 基准值）/ |基准值| 计算，采用当前显示单位。":"焓熵参考态 "+prefs.ReferenceState+"。比较绝对值前请核对参考态。");
        }
        internal void CalculateSat(bool record)
        {
            ClearSat();CheckPointField(2);
            double a;
            if(!GetInput(2,out a)){Status("请输入饱和条件。",true);return;}
            for(int i=0;i<2;i++){var r=new Sample{Fluid=fluid,A=a,B=i};r.Run(Sat);sats.Add(r);}
            RenderSat();
            if(record&&sats.All(r=>r.State!=null))Remember("饱和",Sat,a,0);
        }
        void RenderSat()
        {
            if(sats.Count==0)return;
            var l=sats[0].State;var v=sats[1].State;
            if(l==null||v==null){FramedInput.Error(values[2],true);satLabel.Text="未取得饱和端点，请检查工质和条件范围。";Notes(sats,"");return;}
            var d=new Sheet(fluid.Code+"  ·  物性参数","单位","饱和液体  /  泡点","饱和蒸气  /  露点");
            if(fluid.Custom)d.KeepPrefix(0,fluid.Code.Length);
            foreach(var p in VisibleProperties)d.Add(p.Name,p.Unit,p.Value(l),p.Value(v));
            var h=props["H"];
            string key=fluid.Mix?"端点比焓差":"汽化潜热";
            double dh=h.Value(v)-h.Value(l);
            d.Add(key,h.Unit,dh,"");d.Add("液气密度比","1",l.D/v.D,"");d.Add("液气黏度比","1",l.Viscosity/v.Viscosity,"");
            satLabel.Text=key+"   "+Format(dh)+" "+h.Unit+"       液气密度比   "+Format(l.D/v.D);
            if(fluid.Mix)
            {
                string label=Sat=="PQ"?"温度滑移":"泡露点压差";
                double delta=Sat=="PQ"?v.T-l.T:(l.P-v.P)*props["P"].Factor;
                string unit=Sat=="PQ"?"K":props["P"].Unit.Replace("(g)","");
                d.Add(label,unit,delta,"");
                satLabel.Text=Locale.Raw(satLabel)+"\r\n"+label+"   "+Format(delta)+" "+unit;
            }
            if(sats.Any(r=>r.Note!=""))d.Add("信息","",sats[0].Note,sats[1].Note);
            satGrid.Bind(d,-26,-18,-28,-28);satGrid.Numeric(2);satGrid.Numeric(3);UpdateAvailability();
            Notes(sats,fluid.Mix?"两端采用同一总体配比，泡点和露点可对应不同的温度或压力。":"两列均由 REFPROP 饱和闪蒸计算，质量干度分别为 0 和 1。");
        }

        internal TextBox historySearch;
        internal Button historyRestore,historyDelete,historyExport,historyClear,clearSearch;
        internal GuidePanel historyGuide;
        List<Record> records;
        void InitHistory()
        {
            historyPanel=PagePanel();
            var searchIcon=Ui.Put(historyPanel,new Panel(),0,3,30,30);
            searchIcon.Paint+=(s,e)=>{
                e.Graphics.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using(var pen=new Pen(Palette.Muted,2)){e.Graphics.DrawEllipse(pen,4,5,13,13);e.Graphics.DrawLine(pen,16,17,23,24);}
            };
            Ui.L(historyPanel,"查找记录",31,4,72);
            historySearch=Ui.T(historyPanel,"",0,0,140);
            Ui.Put(historyPanel,new FramedInput(historySearch),104,2,152,33);
            clearSearch=Ui.B(historyPanel,"×",261,2,35,delegate{historySearch.Clear();historySearch.Focus();});
            Locale.Tip(tips,clearSearch,"清空搜索条件");clearSearch.AccessibleName="清空搜索条件";
            historyRestore=Ui.B(historyPanel,"恢复工况",312,2,106,RestoreRecord,true);
            historyDelete=Ui.B(historyPanel,"删除选中",430,2,104,delegate{
                if(historyGrid.CurrentRow!=null){prefs.History.Remove(records[historyGrid.CurrentRow.Index]);Save();ShowHistory();}
            });
            historyClear=Ui.B(historyPanel,"清空记录",542,2,101,delegate{
                if(Locale.Message(this,"清空所有查询历史？","历史记录",MessageBoxButtons.YesNo)==DialogResult.Yes){
                    prefs.History.Clear();Save();ShowHistory();}
            });
            historyExport=Ui.B(historyPanel,"导出历史",656,2,119,()=>Export(historyGrid.Data));
            historyGrid=Ui.Put(historyPanel,new Grid{SelectionMode=DataGridViewSelectionMode.FullRowSelect,MultiSelect=false},0,56,947,539,Ui.All);
            historyGuide=Ui.Put(historyPanel,new GuidePanel(),0,56,947,539,Ui.All);
            historyGrid.SelectionChanged+=delegate{UpdateAvailability();};
            historyGrid.CurrentCellChanged+=delegate{UpdateAvailability();};
            historySearch.TextChanged+=delegate{ShowHistory();};
            historyGrid.CellDoubleClick+=(s,e)=>{if(e.RowIndex>=0)RestoreRecord();};
        }
        internal void ShowHistory()
        {
            records=new List<Record>();
            var table=new Sheet("查询时间","类型","工质","组合","条件一","条件二");
            foreach(var h in prefs.History)
            {
                var f=FindFluid(h.Fluid);
                if(f==null||!Ui.Pairs.Contains(h.Pair))continue;
                string names=string.IsNullOrEmpty(h.Group)?f.ToString():h.Group;
                if((names+" "+h.Time+" "+h.Pair+" "+h.Kind).IndexOf(historySearch.Text.Trim(),StringComparison.OrdinalIgnoreCase)<0)continue;
                var a=props[h.Pair[0]];var b=props[h.Pair[1]];
                if(h.Kind=="范围"&&h.Scan!=null&&h.Scan.Length==6)
                    table.Add(h.Time,h.Kind,names,h.Pair,Format(a.ToDisplay(h.Scan[0]))+" ~ "+Format(a.ToDisplay(h.Scan[1]))+" "+a.Unit,
                        Format(b.ToDisplay(h.Scan[3]))+" ~ "+Format(b.ToDisplay(h.Scan[4]))+" "+b.Unit);
                else table.Add(h.Time,h.Kind,names,h.Pair,Format(a.ToDisplay(h.A))+" "+a.Unit,h.Kind=="饱和"?"泡点 / 露点":Format(b.ToDisplay(h.B))+" "+b.Unit);
                records.Add(h);
            }
            table.Header=table.Header.Concat(new[]{"状态"}).ToArray();
            for(int i=0;i<table.Rows.Count;i++)table.Rows[i]=table.Rows[i].Concat(new object[]{"可恢复"}).ToArray();
            historyGrid.Bind(table,184,80,-1,76,165,175,90);
            historyGrid.Visible=records.Count>0;historyGuide.Visible=records.Count==0;
            historyGrid.CurrentCell=null;historyGrid.ClearSelection();
            if(prefs.History.Count==0)historyGuide.ShowGuide("暂无历史记录","完成物性查询或范围批量计算后，工况会自动出现在这里。\r\n从外部导入的原始数据不会写入历史。","选中记录后可恢复工况，也可以双击记录。");
            else historyGuide.ShowGuide("没有匹配的记录","试试工质名称、输入组合或日期。","点击搜索框右侧的 × 查看全部记录。");
            UpdateAvailability();
        }
        internal void RestoreRecord()
        {
            if(historyGrid.CurrentRow==null)return;
            var h=records[historyGrid.CurrentRow.Index];
            fluid=FindFluid(h.Fluid);
            ProFluidChanged();
            if(h.Kind=="范围"&&h.Scan!=null&&h.Scan.Length==6){
                lastScan=(double[])h.Scan.Clone();lastPair=h.Pair;
                batchMulti.Checked=!string.IsNullOrEmpty(h.Group);
                if(batchMulti.Checked){var list=GroupFrom(h.Group);if(list.Count>0)group=list;}
                Info();Use(FromLastScan());Go(2);Save();return;
            }
            if(h.Kind=="饱和"){
                satPair.SelectedIndex=h.Pair=="PQ"?0:1;updating=true;SetInput(2,h.A);updating=false;Go(1);
            }
            else {
                if(h.Kind=="对比"){var v=GroupFrom(h.Group);if(v.Count>0)group=v;}
                SetConditions(h.Pair,h.A,h.B);Go(h.Kind=="对比"?4:0);
            }
            Info();InvalidateBatch(); Save();
        }
    }
}
