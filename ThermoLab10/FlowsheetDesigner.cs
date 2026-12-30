using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace RefpropQuery
{
    internal sealed partial class QueryForm
    {
        internal Panel toolShelf;
        readonly List<DesignerSnapshot> undo=new List<DesignerSnapshot>(),redo=new List<DesignerSnapshot>();
        sealed class DesignerSnapshot
        {
            internal FlowsheetNetwork Draft;
            internal int Kind;
            internal FlowsheetNetwork Result;
        }
        void InitDesigner(){
            toolShelf=Ui.Put(networkPanel,new Panel(),0,109,945,30,Ui.Wide);
            int left=0;
            var tips=new ToolTip();
            toolShelf.Disposed+=delegate{tips.Dispose();};
            string[] commands={"清空画布","自动排版","撤销","重做"};
            for(int index=0;index<12;index++){
                int kind=index;
                if(kind==8){Ui.Put(toolShelf,new Panel{BackColor=Palette.Border},left+7,3,1,23);left+=16;}
                int width=kind>=10?46:kind==5?80:kind>=8?72:66;
                string title=kind<8?"+ "+FlowsheetDesigner.Titles[kind]:commands[kind-8];
                var button=Ui.B(toolShelf,title,left,0,width,delegate{
                    if(kind<8){
                        networkCanvas.CancelGesture();networkCanvas.Tool=kind;networkCanvas.Focus();
                        Status("已选 "+FlowsheetDesigner.Titles[kind]+" · 点击画布空白处放置，Esc 取消");
                    }else if(kind==8)ClearCanvas();
                    else if(kind==9)ArrangeNetwork();
                    else History(kind==10);
                },false,29);
                button.Font=Ui.Face(8.5f,true);
                if(kind==8){button.ForeColor=Palette.DangerInk;button.BackColor=Palette.DangerSoft;}
                left+=width+2;
                if(kind>=8)continue;
                Locale.Tip(tips,button,"拖入或点击后放置 · "+(kind==5?"2 入 2 出 (H/C)":kind==6?"1 入 2 出":kind==7?"2 入 1 出":"1 入 1 出"));
                Point down=Point.Empty;
                button.MouseDown+=delegate(object sender,MouseEventArgs args){down=args.Location;};
                button.MouseMove+=delegate(object sender,MouseEventArgs args){
                    if(args.Button==MouseButtons.Left&&button.Capture&&
                        (Math.Abs(args.X-down.X)>4||Math.Abs(args.Y-down.Y)>4)){
                        button.Capture=false;
                        button.DoDragDrop(new DataObject(NetworkCanvas.ToolFormat,kind),DragDropEffects.Copy);
                    }
                };
            }
            networkCanvas.PlaceUnit=(kind,at)=>ChangeTopology(draft=>{FlowsheetDesigner.Place(draft,kind,at);return true;});
            networkCanvas.JoinPorts=(from,to)=>ChangeTopology(draft=>FlowsheetDesigner.Connect(draft,from.Unit,from.Slot,to.Unit,to.Slot));
            networkCanvas.DeletePart=part=>ChangeTopology(draft=>{
                FlowsheetDesigner.Delete(draft,part.Kind==PfdKind.Device,part.Index);return true;
            });
            networkCanvas.MoveUnit=(index,center)=>ChangeLayout(model=>{
                var spec=model.Units[index];spec.CustomPos=true;
                spec.PosX=Math.Min(32000,center.X);spec.PosY=Math.Min(32000,center.Y);
            });
            networkCanvas.AddBoundary=EditAnchors;
        }
        void ShowDraft(){
            string diagnosis=FlowsheetDesigner.Diagnose(netDraft);
            netSummary.ForeColor=diagnosis.StartsWith("自由度完备")?Ui.Teal:Color.FromArgb(156,83,9);
            netSummary.Text="  "+diagnosis;
            streamTable=new Sheet("编号","流股","工质","边界约束");
            for(int index=0;index<netDraft.Streams.Length;index++){
                var stream=netDraft.Streams[index];
                streamTable.Add(stream.Id,stream.Name,stream.File,string.Join(" · ",netDraft.Anchors.Where(anchor=>anchor.Stream==index)
                    .Select(anchor=>AnchorTitle(anchor.Kind)+" "+Number.Show(anchor.Value))));
            }
            deviceTable=new Sheet("设备","入口编号","出口编号");
            Func<int[],string> names=slots=>string.Join(" / ",slots.Select(slot=>slot<0?"待连":netDraft.Streams[slot].Id.ToString(Number.Inv)));
            foreach(var unit in netDraft.Units)deviceTable.Add(unit.Name,names(unit.In),names(unit.Out));
            if(networkView.SelectedIndex<=2)networkGrid.Bind(networkView.SelectedIndex==2?deviceTable:streamTable,130,180,140,-1);
            networkCanvas.Invalidate();
        }
        void ClearHistory(){
            undo.Clear();redo.Clear();networkCanvas.CancelGesture();
        }
        void Push(List<DesignerSnapshot> stack){
            if(netDraft==null)return;
            stack.Add(new DesignerSnapshot{Draft=netDraft.Copy(),Kind=networkKind.SelectedIndex,Result=network});
            if(stack.Count>30)stack.RemoveAt(0);
        }
        void History(bool backward){
            var stack=backward?undo:redo;
            if(stack.Count==0||busy)return;
            networkCanvas.CancelGesture();
            var snapshot=stack.Last();
            Push(backward?redo:undo);
            stack.RemoveAt(stack.Count-1);
            RestoreNetwork(snapshot.Draft,snapshot.Kind,true);
            NetworkHeader();
            var saved=snapshot.Result;
            if(saved==null)return;
            if(saved.Reference!=RefpropNative.ReferenceState){
                Status("已恢复网络草稿。焓熵参考态已变化，请切回原参考态后重新求解。",true);
                return;
            }
            // Moves share one solved state. The draft holds each history entry's own coordinates.
            for(int i=0;i<saved.Units.Count;i++){
                var unit=saved.Units[i];var layout=snapshot.Draft.Units[i];
                unit.CustomPos=layout.CustomPos;unit.PosX=layout.PosX;unit.PosY=layout.PosY;
            }
            DisplayNetworkResult(saved);
        }
        internal bool DesignerKey(Keys key){
            if(key==Keys.Escape){networkCanvas.CancelGesture();return true;}
            if(quickValues.Any(box=>box.Focused))return false;
            if(key==(Keys.Control|Keys.Z)||key==(Keys.Control|Keys.Y)){
                History(key==(Keys.Control|Keys.Z));return true;
            }
            if(key==Keys.Delete&&networkCanvas.FocusedPart!=null){
                networkCanvas.DeletePart(networkCanvas.FocusedPart);return true;
            }
            return false;
        }
        void SetCustom(FlowsheetNetwork model){
            model.Designed=true;model.DraftFile=networkFluid.FileName;
            netLoading=true;
            try{
                if(networkKind.Items.Count==4)networkKind.Items.Add("自定义网络");
                networkKind.SelectedIndex=4;
            }finally{netLoading=false;}
        }
        internal void ClearCanvas(){
            var blank=new FlowsheetNetwork{Name="自由拓扑",Reference=RefpropNative.ReferenceState,Streams=new NetStream[0]};
            Push(undo);redo.Clear();SetCustom(blank);
            BindNetwork(blank);ResetNetworkResult();networkViewport.AutoScrollPosition=Point.Empty;
        }
        internal void ApplyEdit(FlowsheetNetwork next){
            Push(undo);redo.Clear();
            if(next.Designed)SetCustom(next);
            BindNetwork(next);
            if(next.Designed)ResetNetworkResult();else RunNetwork();
        }
        void ChangeTopology(Func<FlowsheetNetwork,bool> change){
            if(busy||netDraft==null)return;
            try{
                ReadNetwork();
                var next=netDraft.Copy();
                next.Designed=true;next.DraftFile=networkFluid.FileName;
                if(change(next))ApplyEdit(next);
            }catch(Exception error){Status(error.Message,true);}
        }
        void ChangeLayout(Action<FlowsheetNetwork> change){
            if(netDraft==null||busy)return;
            Push(undo);redo.Clear();change(netDraft);
            if(network!=null)change(network);
            networkCanvas.ClearFocus();SizeNetworkCanvas();
        }
        void ArrangeNetwork(){
            ChangeLayout(model=>{
                foreach(var unit in model.Units){unit.CustomPos=false;unit.PosX=unit.PosY=0;}
            });
            networkViewport.AutoScrollPosition=Point.Empty;
        }
    }

    internal sealed partial class NetworkCanvas
    {
        internal sealed class Port
        {
            internal int Unit,Slot;
            internal bool Output,Free;
            internal Point Center;
        }
        readonly List<Port> ports=new List<Port>();
        internal Action<int,Point> PlaceUnit,MoveUnit;
        internal Action<Port,Port> JoinPorts;
        internal Action<HitRegion> DeletePart;
        internal Action<int> AddBoundary;
        internal int Tool=-1;
        int moving=-1;
        bool dragged;
        Point origin,mouse,originalCenter,movingCenter;
        Port wire;
        internal const string ToolFormat="ThermoLab10.Unit";

        internal NetworkCanvas(){
            AllowDrop=true;
            DragEnter+=delegate(object sender,DragEventArgs args){
                if(args.Data.GetDataPresent(ToolFormat))args.Effect=DragDropEffects.Copy;
            };
            DragDrop+=delegate(object sender,DragEventArgs args){
                if(!args.Data.GetDataPresent(ToolFormat))return;
                Tool=-1;
                PlaceUnit((int)args.Data.GetData(ToolFormat),PointToClient(new Point(args.X,args.Y)));
            };
        }
        static int DistanceSquared(Point first,Point second){
            int dx=first.X-second.X,dy=first.Y-second.Y;
            return dx*dx+dy*dy;
        }
        Port NearPort(Point point){
            return ports.Where(port=>DistanceSquared(port.Center,point)<=144)
                .OrderBy(port=>DistanceSquared(port.Center,point)).FirstOrDefault();
        }
        void DrawPorts(Graphics graphics,Plot.Canvas text,int index,NetComponent unit,RectangleF box)
        {
            foreach(bool output in new[]{false,true}){
                var slots=output?unit.Out:unit.In;
                for(int slot=0;slot<slots.Length;slot++){
                    int left=(int)Math.Round(output?box.Right:box.Left);
                    int top=(int)Math.Round(box.Top+box.Height/2)+(slots.Length==1?0:slot==0?-11:11);
                    var port=new Port{Unit=index,Slot=slot,Output=output,Free=slots[slot]<0,Center=new Point(left,top)};
                    ports.Add(port);
                    int radius=DistanceSquared(mouse,port.Center)<=144?7:4;
                    var color=port.Free?Color.DarkOrange:Ui.Teal;
                    using(var pen=new Pen(color,2))
                    using(var brush=new SolidBrush(port.Free?Color.White:color)){
                        if(output){
                            var triangle=new[]{new Point(left-radius,top-radius),new Point(left+radius,top),new Point(left-radius,top+radius)};
                            graphics.FillPolygon(brush,triangle);graphics.DrawPolygon(pen,triangle);
                        }else{
                            graphics.FillEllipse(brush,left-radius,top-radius,2*radius,2*radius);
                            graphics.DrawEllipse(pen,left-radius,top-radius,2*radius,2*radius);
                        }
                    }
                    if(unit is RegeneratorUnit)text.Text(slot==0?"H":"C",left+(output?-11:11),top,Ui.Muted,1);
                }
            }
        }
        bool Compatible(Port target){
            return wire!=null&&target!=null&&!target.Output&&target.Free&&wire.Unit!=target.Unit;
        }
        void DrawWire(Graphics graphics){
            var target=NearPort(mouse);
            var end=Compatible(target)?target.Center:mouse;
            var start=wire.Center;
            int mid=(start.X+end.X)/2;
            using(var pen=new Pen(Compatible(target)?Ui.Teal:Color.DarkOrange,2){DashStyle=DashStyle.Dash})
                graphics.DrawLines(pen,new[]{start,new Point(mid,start.Y),new Point(mid,end.Y),end});
        }
        internal void CancelGesture(){
            wire=null;moving=-1;dragged=false;Tool=-1;Capture=false;
            Hover=null;Cursor=Cursors.Default;Invalidate();
        }
        protected override void OnMouseDown(MouseEventArgs args){
            base.OnMouseDown(args);
            if(Network==null)return;
            Focus();
            mouse=origin=args.Location;
            var hit=Hit(mouse);
            if(args.Button==MouseButtons.Right){
                CancelGesture();FocusedPart=hit;
                if(hit==null)return;
                var menu=Locale.Menu();
                menu.Closed+=delegate{menu.Dispose();};
                if(hit.Kind==PfdKind.Device)menu.Items.Add("编辑设备参数",null,delegate{DeviceDoubleClicked(hit.Index);});
                else menu.Items.Add("为此流股添加边界约束",null,delegate{AddBoundary(hit.Index);});
                menu.Items.Add(hit.Kind==PfdKind.Device?"删除此设备":"断开此流股",null,delegate{DeletePart(hit);});
                menu.Show(this,mouse);return;
            }
            if(args.Button!=MouseButtons.Left)return;
            var port=NearPort(mouse);
            if(port!=null){
                if(port.Output&&port.Free){wire=port;Capture=true;Hover=null;Invalidate();}
                return;
            }
            if(Tool>=0&&hit==null){
                int kind=Tool;CancelGesture();PlaceUnit(kind,mouse);return;
            }
            if(hit!=null&&hit.Kind==PfdKind.Device){
                moving=hit.Index;originalCenter=hit.Center;Capture=true;
            }
        }
        protected override void OnMouseMove(MouseEventArgs args){
            mouse=args.Location;
            if(moving>=0&&(dragged||DistanceSquared(origin,mouse)>16)){
                dragged=true;Hover=null;Cursor=Cursors.SizeAll;
                movingCenter=new Point(Math.Max(64,originalCenter.X+mouse.X-origin.X),Math.Max(34,originalCenter.Y+mouse.Y-origin.Y));
                Invalidate();return;
            }
            base.OnMouseMove(args);
            if(wire!=null||NearPort(mouse)!=null||Tool>=0){
                Hover=null;Cursor=Cursors.Cross;
            }
        }
        protected override void OnMouseLeave(EventArgs args){
            if(wire==null)mouse=Point.Empty;
            base.OnMouseLeave(args);
        }
        protected override void OnMouseClick(MouseEventArgs args){
            if(wire==null&&!dragged)base.OnMouseClick(args);
        }
        protected override void OnMouseUp(MouseEventArgs args){
            base.OnMouseUp(args);
            if(args.Button!=MouseButtons.Left)return;
            var from=wire;var target=NearPort(args.Location);
            bool join=Compatible(target);
            int index=moving;
            bool move=dragged;
            if(wire!=null||moving>=0)CancelGesture();
            if(join)JoinPorts(from,target);
            else if(move)MoveUnit(index,movingCenter);
        }
#if CHECKS
        internal Point PortAt(int index,bool output,int slot){
            return ports.Single(port=>port.Unit==index&&port.Output==output&&port.Slot==slot).Center;
        }
        internal void DragBetween(Point start,Point end,Action preview=null){
            OnMouseDown(new MouseEventArgs(MouseButtons.Left,1,start.X,start.Y,0));
            OnMouseMove(new MouseEventArgs(MouseButtons.Left,0,end.X,end.Y,0));
            Refresh();
            if(preview!=null)preview();
            OnMouseUp(new MouseEventArgs(MouseButtons.Left,1,end.X,end.Y,0));
            Refresh();
        }
#endif
    }

    internal static class FlowsheetDesigner
    {
        internal static readonly string[] Titles={"压缩机","冷凝器","蒸发器","膨胀阀","背压阀","内回热器","分流器","混合器"};
        static readonly string[] Types={"Compressor","Exchanger","Exchanger","Valve","Regulator","Regenerator","Splitter","Mixer"};

        internal static UnitSpec Place(FlowsheetNetwork draft,int kind,Point center)
        {
            string title=Titles[kind];
            int serial=draft.Units.Where(unit=>unit.Name.StartsWith(title+" ",StringComparison.Ordinal))
                .Select(unit=>{int number;return int.TryParse(unit.Name.Substring(title.Length+1),System.Globalization.NumberStyles.Integer,Number.Inv,out number)?number:0;})
                .DefaultIfEmpty(0).Max()+1;
            var spec=new UnitSpec{Type=Types[kind],Name=title+" "+serial,CustomPos=true,
                PosX=Math.Max(64,center.X),PosY=Math.Max(34,center.Y),Evaporator=kind==2,
                External=kind==1?25:12,EqualPressure=kind==7,
                In=kind==5||kind==7?new[]{-1,-1}:new[]{-1},
                Out=kind==5||kind==6?new[]{-1,-1}:new[]{-1}};
            draft.Units.Add(spec);
            return spec;
        }

        internal static bool Connect(FlowsheetNetwork draft,int from,int outlet,int to,int inlet)
        {
            if(from==to||from<0||to<0||from>=draft.Units.Count||to>=draft.Units.Count||draft.Streams.Length>=300)return false;
            var outputs=draft.Units[from].Out;
            var inputs=draft.Units[to].In;
            if(outlet<0||inlet<0||outlet>=outputs.Length||inlet>=inputs.Length||outputs[outlet]!=-1||inputs[inlet]!=-1)return false;
            int index=draft.Streams.Length;
            var stream=new NetStream{Id=index+1,Name=draft.Units[from].Name+" 出"+(outlet+1),File=draft.DraftFile};
            draft.Streams=draft.Streams.Concat(new[]{stream}).ToArray();
            outputs[outlet]=inputs[inlet]=index;
            return true;
        }

        internal static void Delete(FlowsheetNetwork draft,bool device,int index)
        {
            var removed=new HashSet<int>(device?draft.Units[index].In.Concat(draft.Units[index].Out):new[]{index});
            var keep=new List<NetStream>();
            var map=new int[draft.Streams.Length];
            for(int stream=0;stream<map.Length;stream++){
                map[stream]=-1;
                if(removed.Contains(stream))continue;
                map[stream]=keep.Count;
                keep.Add(draft.Streams[stream]);
                draft.Streams[stream].Id=keep.Count;
            }
            if(device)draft.Units.RemoveAt(index);
            foreach(var unit in draft.Units)
                foreach(var ports in new[]{unit.In,unit.Out})
                    for(int slot=0;slot<ports.Length;slot++)if(ports[slot]>=0)ports[slot]=map[ports[slot]];
            draft.Anchors.RemoveAll(anchor=>removed.Contains(anchor.Stream));
            foreach(var anchor in draft.Anchors)anchor.Stream=map[anchor.Stream];
            draft.Streams=keep.ToArray();
        }

        internal static string Diagnose(FlowsheetNetwork draft)
        {
            if(draft==null||draft.Units.Count==0)return "拓扑未闭合 · 从图元栏拖入设备，或选中图元后点击画布";
            draft.Unknowns=3*draft.Streams.Length;
            draft.Equations=0;
            int open=0;
            string example=null;
            foreach(var unit in draft.Units){
                foreach(var ports in new[]{unit.Out,unit.In}){
                    int count=ports.Count(slot=>slot<0);
                    if(count>0&&example==null)example=unit.Name+(ports==unit.Out?" 出口 → …":" 入口 ← …");
                    open+=count;
                }
            }
            if(open>0)return "拓扑未闭合 · 还有 "+open+" 个端口待连线（如："+example+"）";
            var reached=new HashSet<int>();
            var pending=new List<UnitSpec>(draft.Units);
            while(pending.Count>0){
                var next=pending.FirstOrDefault(unit=>reached.Count==0||unit.In.Concat(unit.Out).Any(reached.Contains));
                if(next==null)return "拓扑未闭合 · 存在孤立子图，请连接各组设备";
                if(next.In.Intersect(next.Out).Any())return "拓扑未闭合 · 设备不可自连";
                reached.UnionWith(next.In.Concat(next.Out));pending.Remove(next);
            }
            var probe=new FlowsheetNetwork{Units=draft.Units,Streams=draft.Streams,Anchors=draft.Anchors,Auxiliary=draft.Auxiliary};
            try{new NetworkSolver(probe,CancellationToken.None).Prepare(false);}
            catch(Exception error){return "网络检查 · "+error.Message;}
            draft.Equations=probe.Equations;
            int missing=draft.Unknowns-draft.Equations;
            if(missing>0)return "拓扑已闭合 · 欠定：未知量 3N = "+draft.Unknowns+"，当前方程 M = "+draft.Equations+
                "，还需补充 "+missing+" 个边界约束（右键流股或点「约束」添加）";
            if(missing<0)return "超定：当前方程 M = "+draft.Equations+" 超出未知量 3N = "+draft.Unknowns+"，请移除 "+(-missing)+" 个冗余约束";
            return "自由度完备 (3N = M = "+draft.Unknowns+") · 点击「计算网络」或按 Enter 求解";
        }

        static void PropagatePressure(FlowsheetNetwork draft)
        {
            var streams=draft.Streams;
            for(int step=0;step<streams.Length;step++){
                bool changed=false;
                foreach(var unit in draft.Units){
                    if(unit.Type=="Compressor"||unit.Type=="Valve"||unit.Type=="Regulator"||
                        unit.Type=="Mixer"&&!unit.EqualPressure)continue;
                    for(int side=0;side<Math.Max(unit.In.Length,unit.Out.Length);side++){
                        var inlet=streams[unit.In[Math.Min(side,unit.In.Length-1)]];
                        var outlet=streams[unit.Out[Math.Min(side,unit.Out.Length-1)]];
                        double drop=unit.Type=="Regenerator"&&side==1?unit.ColdDrop:unit.Type=="Exchanger"||unit.Type=="Regenerator"?unit.Drop:0;
                        if(inlet.P>drop&&outlet.P==0){outlet.P=inlet.P-drop;changed=true;}
                        if(outlet.P>0&&inlet.P==0){inlet.P=outlet.P+drop;changed=true;}
                    }
                }
                if(!changed)break;
            }
        }

        internal static void InitializeGuess(FlowsheetNetwork draft,NetFlash flash)
        {
            var streams=draft.Streams;
            var fixedH=new bool[streams.Length];
            var fixedFlow=new bool[streams.Length];
            foreach(var stream in streams){stream.P=0;stream.Flow=.05;}
            foreach(var anchor in draft.Anchors){
                var stream=streams[anchor.Stream];
                switch(anchor.Kind){
                    case "P":stream.P=anchor.Value;break;
                    case "DewC":case "BubbleC":
                        stream.P=flash.Get(stream.File,"TQ",anchor.Value+273.15,anchor.Kind=="DewC"?1:0).P;break;
                    case "Flow":stream.Flow=anchor.Value;fixedFlow[anchor.Stream]=true;break;
                }
            }
            PropagatePressure(draft);
            foreach(var unit in draft.Units.Where(spec=>spec.Type=="Exchanger")){
                var outlet=streams[unit.Out[0]];
                if(outlet.P>0)continue;
                var temp=draft.Anchors.FirstOrDefault(anchor=>anchor.Stream==unit.Out[0]&&anchor.Kind=="T");
                double satC=temp!=null?temp.Value+(unit.Evaporator?-unit.Offset:unit.Offset):unit.Evaporator?0:40;
                outlet.P=flash.Get(outlet.File,"TQ",273.15+satC,unit.Evaporator?1:0).P;
                PropagatePressure(draft);
            }
            foreach(var unit in draft.Units.Where(spec=>spec.Type=="Compressor")){
                var high=streams[unit.Out[0]];
                var low=streams[unit.In[0]];
                if(high.P==0)high.P=flash.Get(high.File,"TQ",313.15,0).P;
                if(low.P==0)low.P=flash.Get(low.File,"TQ",273.15,1).P;
            }
            PropagatePressure(draft);
            foreach(var stream in streams)
                if(stream.P==0)stream.P=flash.Get(stream.File,"TQ",273.15,1).P;
            foreach(var anchor in draft.Anchors.Where(item=>item.Kind=="H"||item.Kind=="T")){
                var stream=streams[anchor.Stream];
                stream.H=anchor.Kind=="H"?anchor.Value:flash.Get(stream.File,"TP",anchor.Value+273.15,stream.P).H;
                fixedH[anchor.Stream]=true;
            }
            foreach(var unit in draft.Units.Where(spec=>spec.Type=="Exchanger")){
                int index=unit.Out[0];
                if(fixedH[index])continue;
                var stream=streams[index];
                var sat=flash.Get(stream.File,"PQ",stream.P,unit.Evaporator?1:0);
                stream.H=unit.Offset==0?sat.H:flash.Get(stream.File,"TP",sat.T+(unit.Evaporator?1:-1)*unit.Offset,stream.P).H;
                fixedH[index]=unit.Mode=="Offset";
            }
            for(int step=0;step<streams.Length+2;step++){
                foreach(var unit in draft.Units){
                    var inlet=streams[unit.In[0]];
                    var outlet=streams[unit.Out[0]];
                    for(int side=0;side<unit.Out.Length;side++){
                        int index=unit.Out[side];
                        if(fixedH[index])continue;
                        double enthalpy=streams[unit.In[unit.Type=="Regenerator"?side:0]].H;
                        if(unit.Type=="Compressor"){
                            if(inlet.H==0)continue;
                            enthalpy+=(flash.Get(inlet.File,"PS",outlet.P,flash.PH(inlet).S).H-inlet.H)/unit.Efficiency;
                        }else if(unit.Type=="Mixer"){
                            var other=streams[unit.In[1]];
                            enthalpy=(inlet.Flow*inlet.H+other.Flow*other.H)/(inlet.Flow+other.Flow);
                        }else if(unit.Type=="Exchanger"){
                            if(unit.Mode!="Duty")continue;
                            enthalpy+=unit.Duty/inlet.Flow;
                        }
                        streams[index].H=enthalpy;
                    }
                }
                foreach(var anchor in draft.Anchors.Where(item=>item.Kind=="Heat")){
                    var unit=draft.Units.First(spec=>spec.Out.Contains(anchor.Stream));
                    double change=streams[anchor.Stream].H-streams[unit.In[0]].H;
                    if(change*anchor.Value>0){
                        streams[anchor.Stream].Flow=anchor.Value/change;
                        fixedFlow[anchor.Stream]=true;
                    }
                }
                foreach(var unit in draft.Units){
                    if(unit.Type=="Splitter"||unit.Type=="Mixer"){
                        int trunk=unit.Type=="Splitter"?unit.In[0]:unit.Out[0];
                        var branches=unit.Type=="Splitter"?unit.Out:unit.In;
                        if(fixedFlow[branches[0]]&&fixedFlow[branches[1]]){
                            streams[trunk].Flow=branches.Sum(index=>streams[index].Flow);fixedFlow[trunk]=true;
                        }else if(fixedFlow[trunk]){
                            double ratio=unit.Ratio>0?unit.Ratio:.5;
                            for(int side=0;side<2;side++){
                                int branch=branches[side],other=branches[1-side];
                                if(fixedFlow[branch])continue;
                                double flow=streams[trunk].Flow;
                                streams[branch].Flow=fixedFlow[other]&&flow>streams[other].Flow?flow-streams[other].Flow:flow*(side==0?ratio:1-ratio);
                                fixedFlow[branch]=unit.Ratio>0||fixedFlow[other];
                            }
                        }
                    }else for(int side=0;side<unit.In.Length;side++){
                        int start=unit.In[side],end=unit.Out[side];
                        if(fixedFlow[start]&&!fixedFlow[end]){streams[end].Flow=streams[start].Flow;fixedFlow[end]=true;}
                        if(fixedFlow[end]&&!fixedFlow[start]){streams[start].Flow=streams[end].Flow;fixedFlow[start]=true;}
                    }
                }
            }
        }
    }
}
