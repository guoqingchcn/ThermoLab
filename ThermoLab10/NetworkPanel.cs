using System;
using System.Collections.Generic;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.IO;
using System.Threading;
using Tab=System.Collections.Generic.KeyValuePair<string,RefpropQuery.Sheet>;
using Chart=System.Collections.Generic.KeyValuePair<string,System.Drawing.Bitmap>;

namespace RefpropQuery
{
    internal sealed partial class QueryForm
    {
        internal Panel networkPanel;
        internal NetworkCanvas networkCanvas;
        internal Panel networkViewport,networkSplitter;
        double gridShare=.42;
        void LayoutNetworkSplit(){
            bool split=networkView.SelectedIndex==0;
            networkSplitter.Visible=split;
            int width=networkPanel.Width-2,bottom=networkPanel.Height-44,y=109;
            if(split){
                int space=bottom-141-12;
                int rows=Math.Min(space-113,Math.Max(92,(int)Math.Round(space*gridShare)));
                y=bottom-rows;
                networkViewport.SetBounds(0,141,width,space-rows);
                networkSplitter.SetBounds(0,y-12,width,12);
            }
            networkGrid.SetBounds(0,y,width,bottom-y);
        }
        void InitNetworkSplit(){
            var grip=networkSplitter=Ui.Put(networkPanel,new Panel{Cursor=Cursors.HSplit,BackColor=Palette.HeaderFill},0,0,945,12);
            Locale.Tip(tips,grip,"拖动调整画布和表格高度，双击恢复默认比例");
            grip.Paint+=(s,e)=>{
                using(var pen=new Pen(Palette.Muted,2))
                    e.Graphics.DrawLine(pen,grip.Width/2-24,6,grip.Width/2+24,6);
            };
            int start=0,height=0;
            grip.MouseDown+=(s,e)=>{
                if(e.Button!=MouseButtons.Left)return;
                start=grip.PointToScreen(e.Location).Y;height=networkGrid.Height;grip.Capture=true;
            };
            grip.MouseMove+=(s,e)=>{
                if(!grip.Capture||e.Button!=MouseButtons.Left)return;
                int space=networkPanel.Height-197;
                gridShare=Math.Max(92,Math.Min(space-113,height+start-grip.PointToScreen(e.Location).Y))/(double)Math.Max(1,space);
                LayoutNetworkSplit();
            };
            grip.MouseUp+=delegate{grip.Capture=false;};
            grip.DoubleClick+=delegate{grip.Capture=false;gridShare=.42;LayoutNetworkSplit();};
            networkPanel.SizeChanged+=delegate{LayoutNetworkSplit();};
            LayoutNetworkSplit();
        }
        internal ComboBox networkKind,networkView;
        internal Grid networkGrid;
        internal Plot networkPlot;
        internal FlowsheetNetwork network;
        internal FlowsheetNetwork netDraft;
        Fluid networkFluid;
        internal Label netSummary;
        internal Button netRun;
        Button netReport,netImage;
        readonly TextBox[] quickValues=new TextBox[4];
        readonly Label[] quickLabels=new Label[4];
        readonly string[] shownQuick=new string[4];
        readonly Action<double>[] setQuick=new Action<double>[4];
        bool netLoading;
        internal CheckBox networkFast;
        Sheet streamTable,deviceTable;

        void InitNetwork(){
            networkFluid=FindFluid("R134A");
            var p=networkPanel=PagePanel();
            
            networkKind=Ui.C(p,0,1,214,FlowsheetNetwork.Templates);
            networkKind.SelectedIndex=1;
            networkView=Ui.C(p,222,1,156,"交互流程图","流股与比㶲","设备衡算","lg P–h 压焓图","T–s 温熵图");
            Ui.B(p,"约束",386,0,68,EditAnchors,false,30);
            Ui.B(p,"导入 JSON",462,0,94,()=>NetworkJson(false),false,30);
            Ui.B(p,"保存 JSON",564,0,94,()=>NetworkJson(true),false,30);
            var units=Ui.B(p,"设备 ▾",666,0,65,delegate{},false,30);
            var menu=Locale.Menu();
            units.Disposed+=delegate{menu.Dispose();};
            units.Click+=delegate{
                if(netDraft==null)return;
                menu.Items.Clear();
                for(int i=0;i<netDraft.Units.Count;i++){
                    int k=i;
                    menu.Items.Add(netDraft.Units[i].Name,null,delegate{
                        try{ReadNetwork();EditUnit(k);}catch(Exception ex){Status(ex.Message,true);}
                    });
                }
                menu.Show(units,0,units.Height);
            };
            netRun=Ui.B(p,"计算网络",739,0,83,RunNetwork,true,31);
            for(int i=0;i<4;i++){
                quickLabels[i]=Ui.L(p,"",i*207,37,124,27,9,false,Ui.Ink);
                quickValues[i]=Ui.T(p,"",i*207+126,38,73);
                quickValues[i].TextChanged+=delegate{if(!netLoading)ResetNetworkResult();};
            }
            netSummary=Ui.L(p,"",0,72,945,34,9.5f,true,Ui.Teal);netSummary.Anchor=Ui.Wide;
            netSummary.BackColor=Ui.Pale;
            netRun.TextChanged+=delegate{if(Locale.Raw(netRun)=="计算网络"&&network==null&&Locale.Raw(netSummary).Contains("正在求解"))netSummary.Text="  已取消计算。";};
            networkViewport=Ui.Put(p,new Panel{AutoScroll=true},0,141,945,311);
            networkCanvas=Ui.Put(networkViewport,new NetworkCanvas(),0,0,945,343);
            InitDesigner();
            networkViewport.SizeChanged+=delegate{SizeNetworkCanvas();};
            networkPlot=Ui.Put(p,new Plot{Dots=false,Visible=false},0,109,945,442,Ui.All);
            networkGrid=Ui.Put(p,new Grid{SelectionMode=DataGridViewSelectionMode.FullRowSelect,MultiSelect=false},0,456,945,95);
            InitNetworkSplit();
            networkCanvas.Selected=LocateNetworkRow;
            networkCanvas.DeviceDoubleClicked=EditUnit;
            Ui.L(p,"拖动 ▷ 到 ○ 连线  ·  双击调参  ·  右键编辑  ·  Del 删除",0,558,372,31).Anchor=LowerLeft;
            networkFast=Ui.Put(p,new CheckBox{Text="Hermite 初值"},376,558,130,31,LowerLeft);
            networkFast.CheckedChanged+=delegate{if(!netLoading)ResetNetworkResult();};
            netImage=Ui.B(p,"保存图像",655,558,130,SaveNetworkImage);netImage.Anchor=LowerRight;
            netReport=Ui.B(p,"导出数据",796,558,149,()=>Export(CurrentSheet()));netReport.Anchor=LowerRight;
            networkKind.SelectedIndexChanged+=delegate{if(!netLoading&&networkKind.SelectedIndex>=0&&networkKind.SelectedIndex<4)LoadNetworkTemplate();};
            networkView.SelectedIndexChanged+=delegate{ShowNetwork();};
        }
        void SizeNetworkCanvas(){
            var min=networkCanvas.LayoutSize();
            var size=networkViewport.Size;
            if(min.Width>size.Width)size.Height-=SystemInformation.HorizontalScrollBarHeight;
            if(min.Height>size.Height)size.Width-=SystemInformation.VerticalScrollBarWidth;
            if(min.Width>size.Width)size.Height=networkViewport.Height-SystemInformation.HorizontalScrollBarHeight;
            networkCanvas.Size=new Size(Math.Max(min.Width,size.Width),Math.Max(min.Height,size.Height));
        }
        void NetworkHeader(){
            selector.Text=networkFluid+"      ▾";
            star.Text=prefs.Stars.Contains(networkFluid.Code)?"★ 已收藏":"☆ 收藏";
        }
        void NetworkPage(){
            NetworkHeader();AcceptButton=netRun;
            if(netDraft==null)LoadNetworkTemplate();
            else if(netDraft.Reference!=RefpropNative.ReferenceState){
                ResetNetworkResult();
                Status("焓熵参考态已变化，请重载模板或导入同参考态网络。",true);
            }else ShowNetwork();
        }
        void PickNetwork(){
            var pick=Pick(new[]{networkFluid},false);
            if(pick==null||pick[0]==networkFluid)return;
            if(networkKind.SelectedIndex>=4){Status("自定义网络请在 JSON 中同步更换工质与焓初值。",true);return;}
            networkFluid=pick[0];NetworkHeader();LoadNetworkTemplate();
        }
        void LoadNetworkTemplate(){
            try{
                ClearHistory();
                netDraft=null;ResetNetworkResult();
                if(networkKind.Items.Count>4&&networkKind.SelectedIndex<4)networkKind.Items.RemoveAt(4);
                BindNetwork(FlowsheetNetwork.Create(networkKind.SelectedIndex,networkFluid.FileName));
                RunNetwork();
            }catch(Exception e){Status(e.Message,true);netSummary.Text=e.Message;}
        }
        void ResetNetworkResult(){
            network=null;networkCanvas.Network=netDraft;networkCanvas.ClearFocus();
            if(netDraft==null)networkViewport.AutoScrollPosition=Point.Empty;
            SizeNetworkCanvas();
            streamTable=deviceTable=null;networkGrid.Bind(null);UpdateAvailability();
            networkPlot.Lines.Clear();networkPlot.Reset();
            if(netDraft!=null)ShowDraft();
        }
        static string AnchorTitle(string kind){
            switch(kind){
                case "DewC":return "露点 °C";
                case "BubbleC":return "泡点 °C";
                case "Heat":return "负荷 kW";
                case "P":return "压力 kPa";
                case "H":return "比焓 kJ/kg";
                case "Flow":return "流量 kg/s";
                case "T":return "温度 °C";
                default:throw new Exception("未知锚点 "+kind);
            }
        }
        void BindNetwork(FlowsheetNetwork model){
            netDraft=model;
            netLoading=true;
            try{
                networkFast.Checked=model.Fast;
                int count=0;
                Action<string,double,Action<double>> field=(label,value,put)=>{
                    if(count>=4)return;
                    int i=count++;
                    quickLabels[i].Text=label;
                    quickValues[i].Text=shownQuick[i]=Number.Show(value,12);setQuick[i]=put;
                };
                foreach(var anchor in model.Anchors.OrderBy(a=>a.Kind=="BubbleC"?1:0)){
                    var a=anchor;var stream=model.Streams[a.Stream];
                    field(stream.Name+" "+AnchorTitle(a.Kind),a.Value,z=>a.Value=z);
                }
                foreach(var u in model.Units.Where(k=>k.Type=="Exchanger"&&k.Mode=="Duty")){
                    var hx=u;field(hx.Name+" kW",hx.Duty,z=>hx.Duty=z);
                }
                var comp=model.Units.FirstOrDefault(k=>k.Type=="Compressor");
                if(comp!=null)field("等熵效率 %",100*comp.Efficiency,z=>comp.Efficiency=z/100);
                for(int j=0;j<4;j++){
                    quickLabels[j].Visible=quickValues[j].Visible=j<count;
                    if(j>=count)setQuick[j]=null;
                }
            }finally{netLoading=false;}
        }
        void ReadNetwork(){
            if(netDraft==null)throw new Exception("请先选择可用模板或导入网络。");
            netDraft.Fast=networkFast.Checked;
            for(int j=0;j<4;j++){
                if(setQuick[j]==null||quickValues[j].Text==shownQuick[j])continue;
                setQuick[j](Number.Parse(quickValues[j].Text,quickLabels[j].Text));
                shownQuick[j]=quickValues[j].Text;
            }
        }
        internal void RunNetwork(){
            if(busy){CancelBatch();return;}
            try{
                ReadNetwork();
                if(netDraft.Reference!=RefpropNative.ReferenceState)throw new Exception("焓熵参考态不同，请重新加载。");
                if(netDraft.Designed&&!FlowsheetDesigner.Diagnose(netDraft).StartsWith("自由度完备")){
                    ResetNetworkResult();return;
                }
                var model=netDraft.Copy();if(!MapsEnabled)model.Fast=false;
                ResetNetworkResult();
                netSummary.Text="  正在求解端口方程与逆流换热分段…";
                string failure=null;
                Work(networkPanel,netRun,(token,progress)=>{
                    try{return new NetworkSolver(model,token).Solve(progress);}
                    catch(OperationCanceledException){return null;}
                    catch(Exception ex){failure=ex.Message;return null;}
                },result=>{
                    if(result==null){netSummary.Text="  "+failure;Status(failure,true);return;}
                    var draft=result.Copy();if(!MapsEnabled)draft.Fast=netDraft.Fast;BindNetwork(draft);
                    DisplayNetworkResult(result);
                });
            }catch(Exception e){Status(e.Message,true);netSummary.Text=e.Message;}
        }
        void DisplayNetworkResult(FlowsheetNetwork result){
            network=networkCanvas.Network=result;
            SizeNetworkCanvas();
            BuildNetworkTables();
            ShowNetwork();
        }
        void BuildNetworkTables(){
            BuildNetworkTables(network,out streamTable,out deviceTable);
        }
        static void BuildNetworkTables(FlowsheetNetwork network,out Sheet streamTable,out Sheet deviceTable){
            streamTable=new Sheet("编号","流股","相态","T °C","P kPa","h kJ/kg","s kJ/(kg·K)","ρ kg/m³","Q","ṁ kg/s","e kJ/kg","工质");
            foreach(var s in network.Streams){
                var p=s.State;
                streamTable.Add(s.Id,s.Name,p.Phase,p.T-273.15,s.P,s.H,p.S,p.D,p.Q>=0&&p.Q<=1?(object)p.Q:"—",
                    s.Flow,s.SpecificExergy,s.File);
            }
            deviceTable=new Sheet("设备","电功 kW","轴功 kW","吸热 kW","熵产 W/K","㶲损 kW","入口编号","出口编号","气相 kW","两相 kW",
                "液相 kW","夹点 K","UA kW/K","外侧入 °C","外侧出 °C","外侧增㶲 kW","内回热 kW");
            Func<int[],string> ids=ports=>string.Join(" / ",ports.Select(k=>network.Streams[k].Id.ToString(Number.Inv)));
            foreach(var u in network.Components){
                var x=u.Detail;var a=network.Streams[u.In[0]];
                deviceTable.Add(u.U.Name,u.WorkKW,u.ShaftKW,u.HeatKW,u.SgenWK,u.ExergyLossKW,ids(u.In),ids(u.Out),
                    x==null?null:(object)x.Gas,x==null?null:(object)x.Latent,x==null?null:(object)x.Liquid,
                    x==null?null:(object)x.Pinch,x==null?null:(object)x.UA,x==null?null:(object)x.In,x==null?null:(object)x.Out,
                    u.ExternalExergy,u is RegeneratorUnit?a.Flow*(a.H-network.Streams[u.Out[0]].H):0);
            }
        }
        void LocateNetworkRow(bool device,int index){
            if(streamTable==null||deviceTable==null)return;
            var sheet=device?deviceTable:streamTable;
            if(networkGrid.Data!=sheet)networkGrid.BindEngineering(sheet,device?1:2);
            if(index>=0&&index<networkGrid.RowCount){
                networkGrid.CurrentCell=networkGrid[0,index];networkGrid.Rows[index].Selected=true;
                if(!networkGrid.Rows[index].Displayed)networkGrid.FirstDisplayedScrollingRowIndex=index;
            }
        }
        void ShowNetwork(){
            UpdateAvailability();
            int view=networkView.SelectedIndex;
            bool pfd=view==0;
            toolShelf.Visible=networkViewport.Visible=pfd;SizeNetworkCanvas();
            networkPlot.Visible=view>2;
            networkGrid.Visible=view<=2;
            LayoutNetworkSplit();
            if(network==null){if(netDraft!=null&&!busy)ShowDraft();return;}
            var n=network;
            netSummary.ForeColor=Ui.Teal;
            netSummary.Text="   "+n.Name+"     制冷 "+Number.Show(n.Cold,5)+" kW     放热 "+Number.Show(n.Heat,5)+
                " kW     用电 "+Number.Show(n.Electric+n.Auxiliary,5)+" kW     COP "+Number.Show(n.COP,5)+
                "     㶲损 "+Number.Show(n.Components.Sum(c=>c.ExergyLossKW),5)+" kW";
            var focus=networkCanvas.FocusedPart;
            if(view<=2){
                bool device=view==2||pfd&&focus!=null&&focus.Kind==PfdKind.Device;
                LocateNetworkRow(device,focus!=null&&(focus.Kind==PfdKind.Device)==device?focus.Index:-1);
                networkCanvas.Invalidate();
            }else NetworkCurves(networkPlot,view==4);
            Status(n.Equations+" 个独立方程   ·   "+n.Iterations+" 次迭代   ·   最大残差 "+Number.Show(n.Norm,3)+
                "   ·   能量 / 㶲偏差 "+Number.Show(n.EnergyResidual,3)+" / "+Number.Show(n.ExergyResidual,3)+" kW   ·   吸热为正");
        }
        void NetworkCurves(Plot plot,bool ts){NetworkCurves(network,plot,ts);}
        static void NetworkCurves(FlowsheetNetwork network,Plot plot,bool ts){
            plot.Lines.Clear();plot.LogY=!ts;
            plot.XName=ts?"s  kJ/(kg·K)":"h  kJ/kg";plot.YName=ts?"T  °C":"P  kPa  ·  对数刻度";
            plot.Caption=network.Name+"   "+(ts?"T–s":"lg P–h");
            int j=0;
            foreach(var u in network.Components){
                int side=0;
                foreach(var path in u.Paths){
                    var line=new Curve{Title=u.U.Name,Color=plot.Colors[j%plot.Colors.Length],Arrows=true,SingleArrow=true};
                    int outlet=u.Out[Math.Min(side++,u.Out.Length-1)];
                    foreach(var p in path)line.Points.Add(new XY{X=ts?p.S:p.H,Y=ts?p.T-273.15:Math.Log10(p.P),
                        Note=p.Phase,Label=p==path.Last()?network.Streams[outlet].Id.ToString(Number.Inv):null});
                    plot.Lines.Add(line);
                }
                j++;
            }
            plot.Reset();
        }
        void EditAnchors(){EditAnchors(-1);}
        void EditAnchors(int selected){
            ReadNetwork();
            var next=netDraft.Copy();
            using(var f=Ui.Dialog("网络约束",670,485)){
                Ui.L(f,"每行一个约束，选中整行按 Delete 删除。负荷取换热器出口，吸热为正，放热为负。",16,10,640,30);
                var grid=Ui.Put(f,new TableView{BackgroundColor=Color.White,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill,
                    AllowUserToAddRows=true,AllowUserToDeleteRows=true},18,46,634,297);
                var stream=new DataGridViewComboBoxColumn{HeaderText="流股",SortMode=DataGridViewColumnSortMode.NotSortable};
                var kind=new DataGridViewComboBoxColumn{HeaderText="约束",SortMode=DataGridViewColumnSortMode.NotSortable};
                foreach(var a in netDraft.Streams)stream.Items.Add(a.Id+"  "+Locale.T(a.Name));
                string[] options={"DewC","BubbleC","P","H","Flow","Heat","T"};
                foreach(var k in options)kind.Items.Add(Locale.T(AnchorTitle(k)));
                grid.Columns.Add(stream);grid.Columns.Add(kind);grid.Columns.Add("v","给定值");
                foreach(var a in netDraft.Anchors)grid.Rows.Add(stream.Items[a.Stream],Locale.T(AnchorTitle(a.Kind)),Number.Show(a.Value));
                if(selected>=0){
                    int row=grid.Rows.Add(stream.Items[selected],Locale.T(AnchorTitle("P")),"");
                    grid.CurrentCell=grid[1,row];
                }
                Ui.L(f,"辅机电功率 kW",18,355,135);
                var aux=Ui.T(f,Number.Show(netDraft.Auxiliary),159,356,90);
                Ui.L(f,"流量锁定与负荷约束通常只需其一。",265,352,390,32);
                Ui.B(f,netDraft.Designed?"应用约束":"应用并重算",500,424,152,delegate{
                    grid.EndEdit();
                    var list=new List<NetAnchor>();
                    foreach(DataGridViewRow row in grid.Rows){
                        if(row.IsNewRow)continue;
                        int i=stream.Items.IndexOf(row.Cells[0].Value),k=kind.Items.IndexOf(row.Cells[1].Value);
                        if(i<0||k<0)throw new Exception("请选择流股与约束类型");
                        list.Add(new NetAnchor{Stream=i,Kind=options[k],Value=Number.Parse(Convert.ToString(row.Cells[2].Value),"给定值")});
                    }
                    next.Auxiliary=Number.Parse(aux.Text,"辅机电功率");next.Anchors=list;
                    f.DialogResult=DialogResult.OK;
                },true);
                if(f.ShowDialog(this)==DialogResult.OK)ApplyEdit(next);
            }
        }

        void EditUnit(int index){
            if(busy||netDraft==null)return;
            ReadNetwork();
            var next=netDraft.Copy();var u=next.Units[index];
            var current=network==null?null:network.Components[index];
            using(var f=Ui.Dialog("设备参数   /   "+u.Name,525,500)){
                var read=new List<Action>();int y=15;
                Action<string,double,Action<double>> field=(label,value,set)=>{
                    Ui.L(f,label,19,y,300,29,9.5f,false,Ui.Ink);
                    var box=Ui.T(f,Number.Show(value),330,y,157);
                    read.Add(()=>set(Number.Parse(box.Text,label)));y+=39;
                };
                if(u.Type=="Compressor"){
                    field("等熵效率 %",100*u.Efficiency,x=>u.Efficiency=x/100);
                    field("驱动效率 %",100*u.Drive,x=>u.Drive=x/100);
                    field("每转排量 cm³（0 关闭锁流）",u.Displacement,x=>u.Displacement=x);
                    field("转速 rpm",u.Rpm,x=>u.Rpm=x);
                    field("容积效率 %",100*u.Vol,x=>u.Vol=x/100);
                }else if(u.Type=="Exchanger"){
                    var modes=new[]{"Offset","Duty","UA"};
                    var mode=Ui.C(f,20,y,468,u.Evaporator?"出口过热度":"出口过冷度","指定换热量","逆流 UA 匹配");
                    mode.SelectedIndex=Array.IndexOf(modes,u.Mode);y+=40;
                    read.Add(()=>u.Mode=modes[mode.SelectedIndex]);
                    field("出口过热 / 过冷 K",u.Offset,x=>u.Offset=x);
                    field("换热量 kW（放热为负）",current==null||u.Mode=="Duty"?u.Duty:current.HeatKW,x=>u.Duty=x);
                    field("传热能力 UA kW/K",current==null||u.Mode=="UA"?u.UA:current.Detail.UA,x=>u.UA=x);
                    field("外侧入口 °C",u.External,x=>u.External=x);
                    field("外侧热容流率 kW/K",u.Capacity,x=>u.Capacity=x);
                    field("压降 kPa",u.Drop,x=>u.Drop=x);
                    var boxes=f.Controls.OfType<TextBox>().OrderBy(t=>t.Top).Take(3).ToArray();
                    Action enabled=delegate{for(int i=0;i<3;i++)boxes[i].Enabled=i==mode.SelectedIndex;};
                    mode.SelectedIndexChanged+=delegate{enabled();};enabled();
                }else if(u.Type=="Splitter"){
                    field("第一出口分流比（0 由负荷决定）",u.Ratio,x=>u.Ratio=x);
                }else if(u.Type=="Regenerator"){
                    field("回热效能 %",100*u.Effect,x=>u.Effect=x/100);
                    field("热侧压降 kPa",u.Drop,x=>u.Drop=x);
                    field("冷侧压降 kPa",u.ColdDrop,x=>u.ColdDrop=x);
                }else if(u.Type=="Mixer"){
                    var mode=Ui.C(f,20,y,468,"出口取两入口较低压力","两入口与出口等压");
                    mode.SelectedIndex=u.EqualPressure?1:0;y+=40;
                    read.Add(()=>u.EqualPressure=mode.SelectedIndex==1);
                }
                var linked=next.Anchors.Where(a=>u.Out.Contains(a.Stream)).ToList();
                if(u.Type=="Valve"||u.Type=="Regulator"){
                    var downstream=next.Units.FirstOrDefault(k=>u.Out[0]>=0&&k.In.Contains(u.Out[0]));
                    if(downstream==null){Status("阀后流股未连接。",true);return;}
                    if(downstream.Type=="Mixer"){
                        int other=downstream.In.First(i=>i!=u.Out[0]);
                        downstream=next.Units.FirstOrDefault(k=>other>=0&&k.Out.Contains(other));
                    }
                    if(downstream!=null)linked.AddRange(next.Anchors.Where(a=>downstream.Out.Contains(a.Stream)&&new[]{"P","DewC","BubbleC"}.Contains(a.Kind)));
                }
                foreach(var item in linked.Distinct().Take((390-y)/39)){
                    var a=item;field(next.Streams[a.Stream].Name+"  "+AnchorTitle(a.Kind),a.Value,x=>a.Value=x);
                }
                Ui.L(f,"端口按流股编号连接，阀门等焓降压。切换锁流、分流或换热模式后，可在「约束」增删锚点以匹配自由度。",19,384,478,52);
                Ui.B(f,netDraft.Designed?"应用参数":"应用并重算",336,449,152,delegate{
                    foreach(var action in read)action();
                    f.DialogResult=DialogResult.OK;
                },true);
                if(f.ShowDialog(this)==DialogResult.OK)ApplyEdit(next);
            }
        }
        void NetworkJson(bool save){
            if(save){
                ReadNetwork();
                using(var d=new SaveFileDialog{Filter=Locale.T("拓扑与工况 JSON|*.json"),FileName="ThermoLab10_network"})
                    if(d.ShowDialog(this)==DialogResult.OK)ProjectCli.Json(d.FileName,netDraft);
            }else using(var d=new OpenFileDialog{Filter=Locale.T("拓扑与工况 JSON|*.json")})
                if(d.ShowDialog(this)==DialogResult.OK)ImportNetwork(d.FileName);
        }
        internal void ImportNetwork(string path){
            var g=ProjectCli.Read<FlowsheetNetwork>(path);
            ValidateNetwork(g,all,RefpropNative.ReferenceState);
            RestoreNetwork(g,4);
            NetworkHeader();RunNetwork();
        }
        internal static void ValidateNetwork(FlowsheetNetwork g,IEnumerable<Fluid> fluids,string reference){
            if(g==null||g.Streams==null||!g.Designed&&g.Streams.Length<2||g.Streams.Length>300||g.Units==null||g.Anchors==null||
                g.Designed&&!fluids.Any(fluid=>fluid.FileName==g.DraftFile)||
                g.Streams.Any(s=>s==null||!fluids.Any(a=>a.FileName==s.File))||
                g.Anchors.Any(a=>a==null||a.Stream<0||a.Stream>=g.Streams.Length)||g.Units.Any(u=>u==null||string.IsNullOrWhiteSpace(u.Name)||u.In==null||u.Out==null||
                !Number.Valid(u.PosX)||!Number.Valid(u.PosY)||u.CustomPos&&(u.PosX<0||u.PosY<0||u.PosX>32000||u.PosY>32000)||
                u.In.Concat(u.Out).Any(i=>i<(g.Designed?-1:0)||i>=g.Streams.Length)))
                throw new Exception("网络 JSON 无效，请核对工质、端口和从零开始的流股索引。");
            foreach(var slots in new[]{g.Units.SelectMany(unit=>unit.In),g.Units.SelectMany(unit=>unit.Out)})
                if(!slots.Where(index=>index>=0).OrderBy(index=>index).SequenceEqual(Enumerable.Range(0,g.Streams.Length)))
                    throw new Exception("流股端口缺失或重复占用。");
            if(g.Reference!=reference||!RefpropNative.References.Contains(g.Reference))throw new Exception("请切换至文件采用的焓熵参考态 "+g.Reference);
            foreach(var a in g.Anchors)AnchorTitle(a.Kind);
            foreach(var u in g.Units)NetComponent.Make(u,null);
        }
        void RestoreNetwork(FlowsheetNetwork g,int kind,bool history=false){
            if(!history)ClearHistory();
            netDraft=null;ResetNetworkResult();
            networkFluid=g==null?FindFluid("R134A"):all.First(a=>a.FileName==(g.Designed?g.DraftFile:g.Streams[0].File));
            netLoading=true;
            try{
                if(networkKind.Items.Count>4)networkKind.Items.RemoveAt(4);
                if(g!=null&&kind==4)networkKind.Items.Add("自定义网络");
                networkKind.SelectedIndex=g==null?1:kind;
                networkView.SelectedIndex=0;
            }finally{netLoading=false;}
            if(g!=null){BindNetwork(g.Copy());ResetNetworkResult();}
        }
        void SaveNetworkImage(){
            if(network==null)throw new Exception("请先计算网络。");
            using(var d=new SaveFileDialog{Filter=Locale.T("高清 PNG|*.png|矢量 SVG|*.svg|PDF 图纸|*.pdf"),FileName="ThermoLab10_PFD"})
                if(d.ShowDialog(this)==DialogResult.OK){
                    if(networkView.SelectedIndex>2)networkPlot.Save(d.FileName);else networkCanvas.Save(d.FileName);
                }
        }
        internal void ExportNetwork(string path){
            WriteNetwork(path,network,networkCanvas,streamTable,deviceTable);
        }
        internal static void NetworkWorkbook(string path,FlowsheetNetwork n){
            Sheet streams,devices;
            BuildNetworkTables(n,out streams,out devices);
            using(var canvas=new NetworkCanvas{Network=n}){
                var min=canvas.LayoutSize();
                canvas.Size=new Size(Math.Max(950,min.Width),Math.Max(500,min.Height));
                WriteNetwork(path,n,canvas,streams,devices);
            }
        }
        static void WriteNetwork(string path,FlowsheetNetwork n,NetworkCanvas networkCanvas,Sheet streamTable,Sheet deviceTable){
            var summary=new Sheet("项目","工况与结果");
            summary.Add("网络",n.Name);summary.Add("工质",string.Join(", ",n.Streams.Select(a=>a.File).Distinct()));
            summary.Add("焓熵参考态",n.Reference);summary.Add("㶲死态","25 °C / 101.325 kPa");
            summary.Add("制冷 COP",n.COP);summary.Add("制热 COP",n.Heat/(n.Electric+n.Auxiliary));
            summary.Add("吸热 kW",n.Cold);summary.Add("放热 kW",n.Heat);summary.Add("压缩机电功 kW",n.Electric);
            summary.Add("辅机电功 kW",n.Auxiliary);summary.Add("设备总㶲损 kW",n.Components.Sum(c=>c.ExergyLossKW));
            summary.Add("整机㶲损 kW",n.TotalDestroyed);
            summary.Add("能量闭合差 kW",n.EnergyResidual);summary.Add("㶲闭合差 kW",n.ExergyResidual);
            summary.Add("独立方程 / 迭代次数",n.Equations+" / "+n.Iterations);summary.Add("最大归一残差",n.Norm);
            summary.Add("边界","换热以吸热为正。驱动损失排入环境，辅机仅计入系统 COP。");
            foreach(var a in n.Anchors)summary.Add(n.Streams[a.Stream].Name+" "+AnchorTitle(a.Kind),a.Value);
            var tabs=new List<Tab>{new Tab("流股物性与比㶲",streamTable),new Tab("设备衡算",deviceTable)};
            var charts=new List<Chart>();
            try{
                charts.Add(new Chart("网络流程图",networkCanvas.Picture(null)));
                foreach(bool ts in new[]{false,true})using(var p=new Plot{Width=950,Height=500,Dots=false}){
                    NetworkCurves(n,p,ts);Picture(charts,ts?"T–s 温熵图":"lg P–h 压焓图",p);
                }
                if(path.EndsWith(".pdf",StringComparison.OrdinalIgnoreCase))
                    ReportExporter.ExportPdfReport(path,"自由拓扑网络    工程计算书",summary,charts,tabs);
                else{
                    tabs.Insert(0,new Tab("工况与概览",summary));ReportExporter.ExportWorkbook(path,tabs,charts);
                }
            }finally{foreach(var chart in charts)chart.Value.Dispose();}
        }
    }
}
