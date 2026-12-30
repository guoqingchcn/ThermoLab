using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using System.Collections.Generic;

namespace RefpropQuery
{
    internal sealed partial class QueryForm
    {
        internal SurfaceCard cycleLeft,cycleCenter,cycleRight;
        internal DiagnosticCard diagnostic;
        readonly ModernButton[] stateItems=new ModernButton[4];
        readonly LabeledField[] cycleFields=new LabeledField[7];
        readonly string[] stateNames={"压缩机吸气","压缩机排气","冷凝器出口","膨胀阀出口"};
        int selectedState;
        Button cycleCopy,cycleExport,componentButton;
        FramedInput boundaryFrame;
        LabeledField capacityField;
        Panel leftStats;
        internal Button ihxLink;
        void OpenIhx(){
            if(busy)return;
            if(!Allowed(10)){
                prefs.EnableAdvanced=prefs.AdvCycleTopologies=true;
                RefreshFeatures();SyncSettings();Save();
            }
            advKind.SelectedIndex=0;advView.SelectedIndex=0;Go(10);
        }

        static IEnumerable<Control> BusyPeers(Panel root,Button cancelButton){
            Control child=cancelButton;
            while(child!=root&&child.Parent!=null){
                foreach(Control c in child.Parent.Controls)if(c!=child&&c.Enabled)yield return c;
                child=child.Parent;
            }
        }
        void InitCycleColumns(){
            cycleLeft=Ui.Put(cyclePanel,new SurfaceCard(),0,0,216,692);
            cycleCenter=Ui.Put(cyclePanel,new SurfaceCard(),228,0,734,558);
            cycleRight=Ui.Put(cyclePanel,new SurfaceCard(),974,0,278,692);
            diagnostic=Ui.Put(cyclePanel,new DiagnosticCard(),228,570,734,122);
            Ui.L(cycleLeft,"性能摘要",14,6,180,25,10.5f,true,Palette.Ink);
            Ui.B(cycleLeft,"R134A  ·  标准示例",13,147,190,delegate{
                cycleFluid=FindFluid("R134A");CycleHeader();LoadCycle(new CycleSpec());BuildCycle();
            }).Anchor=Ui.Wide;
            Ui.B(cycleLeft,"上次工况",13,185,190,delegate{
                cycleFluid=FindFluid(prefs.Cycle.Code)??FindFluid("R134A");CycleHeader();LoadCycle(prefs.Cycle);BuildCycle();
            }).Anchor=Ui.Wide;
            Ui.B(cycleLeft,"当前工质",13,223,190,delegate{cycleFluid=fluid;CycleHeader();InvalidateCycle();}).Anchor=Ui.Wide;
            Ui.L(cycleLeft,"关键状态点",14,259,184,30,10.5f,true,Palette.Ink);
            for(int i=0;i<4;i++){
                int n=i;
                var b=stateItems[i]=(ModernButton)Ui.B(cycleLeft,"",13,170+64*i,190,delegate{
                    selectedState=n;
                    cycleView.SelectedIndex=0;
                    circuit.FocusedPart=circuit.Hits.FirstOrDefault(h=>h.Kind==PfdKind.Node&&h.Index==n+1);
                    circuit.Invalidate();UpdateStates();
                },false,56);
                b.StateCard=true;b.Font=Ui.Face(9,true);
            }
            Ui.L(cycleRight,"单级循环",15,6,97,28,11,true,Palette.Ink);
            ihxLink=Ui.B(cycleRight,"单级内回热 IHX  ›",117,5,147,OpenIhx,false,29);
            Locale.Tip(tips,ihxLink,"切换构型，使用高级循环页独立的工质和参数。需要时自动开启高级循环模块。");
            boundaryBox=Ui.C(cycleRight,0,0,240,CycleSpec.Boundaries);
            boundaryFrame=Ui.Put(cycleRight,new FramedInput(boundaryBox),14,40,250,34);
            capacityBox=Ui.C(cycleRight,0,0,140,"制冷量 kW","制热量 kW","质量流量 kg/s","排量 cm³/rev","电功率 kW","阀门开度 %");
            capacityBox.DropDownWidth=210;
            capacityField=Ui.Put(cycleRight,new LabeledField("负荷基准",capacityBox,101),14,350,250,34);
            string[] labels={"蒸发露点 °C","冷凝泡点 °C","吸气过热 K","液体过冷 K","等熵效率 %","驱动效率 %","设定值"};
            for(int i=0;i<7;i++){
                cycleBoxes[i]=Ui.T(cycleRight,"",0,0,110);
                cycleFields[i]=Ui.Put(cycleRight,new LabeledField(labels[i],cycleBoxes[i],101),14,0,250,34);
            }
            lowLabel=cycleFields[0].Caption;highLabel=cycleFields[1].Caption;
            componentButton=Ui.B(cycleRight,"部件参数及外侧条件",14,340,250,ComponentsDialog,false,32);
            runCycle=Ui.B(cycleRight,"求解循环",14,636,250,BuildCycle,true,40);
            leftStats=Ui.Put(cycleLeft,new Panel{BackColor=Palette.PrimarySoft},13,33,190,108);
            string[] captions={"制冷量 kW","电功率 kW","制冷 COP","制热 COP"};
            for(int i=0;i<4;i++){
                int x=i%2*94+6,y=i>=2?2:55;
                Ui.L(leftStats,captions[i],x,y,89,20,8.8f);
                cards[i]=Ui.L(leftStats,"—",x,y+20,89,28,11.5f,true,Palette.Primary);
            }
        }
        void InitInspector(){
            circuit.Selected=(device,i)=>{selectedState=device?i:i-1;UpdateStates();};
            cyclePanel.SizeChanged+=delegate{LayoutInspector();};
            LayoutInspector();
        }
        void LayoutInspector(){
            int w=cyclePanel.Width,h=cyclePanel.Height;
            int left=w>1150?238:216,right=w>1150?300:278,center=w-left-right-24;
            int dh=h<540?106:130,main=h-dh-12;
            cycleLeft.SetBounds(0,0,left,h);
            cycleCenter.SetBounds(left+12,0,center,main);
            diagnostic.SetBounds(left+12,h-dh,center,dh);
            cycleRight.SetBounds(w-right,0,right,h);
            int step=Math.Min(110,(h-296)/4);
            for(int i=0;i<4;i++)stateItems[i].SetBounds(13,290+step*i,left-26,step-4);
            leftStats.Width=left-26;
            int row=Math.Min(48,(h-76-64-42)/8);
            int height=Math.Min(34,row-4),width=right-28;
            boundaryFrame.Width=width;
            for(int i=0;i<6;i++)cycleFields[i].SetBounds(14,76+i*row,width,height);
            capacityField.SetBounds(14,76+6*row,width,height);
            cycleFields[6].SetBounds(14,76+7*row,width,height);
            int y=76+8*row;
            componentButton.SetBounds(14,y,width,32);
            runCycle.SetBounds(14,h-51,right-28,39);
            bool narrow=center<490;
            cycleView.SetBounds(13,14,narrow?148:175,28);
            cycleView.DropDownWidth=190;
            metric.SetBounds(cycleView.Right+6,14,narrow?128:165,28);cloudMetric.Bounds=metric.Bounds;
            metric.DropDownWidth=cloudMetric.DropDownWidth=190;
            valveButton.SetBounds(cycleView.Right+8,11,102,32);scanCycle.SetBounds(center-(narrow?108:127),11,narrow?95:114,32);
            foreach(Control c in new Control[]{cyclePlot,cycleGrid,circuit,cloud})c.SetBounds(12,53,center-24,main-106);
            savePlot.SetBounds(13,main-43,98,32);applyRow.SetBounds(13,main-43,119,32);
            cycleCopy.SetBounds(center-227,main-43,102,32);
            cycleExport.SetBounds(center-118,main-43,105,32);
        }
        void UpdateStates(){
            var states=cycle==null?null:new[]{cycle.A,cycle.B,cycle.C,cycle.D};
            for(int i=0;i<4;i++){
                var b=stateItems[i];var s=states==null?null:states[i];
                b.Active=i==selectedState;
                b.ForeColor=b.Active?Palette.Primary:Palette.Body;
                b.BackColor=b.Active?Palette.PrimarySoft:Palette.Surface;
                b.Text="0"+(i+1).ToString(Number.Inv)+"    "+stateNames[i]+"\r\n"+
                    (s==null?"—":Number.Show(Math.Abs(s.T-273.15)<1e-9?0:s.T-273.15,5)+" °C    "+Number.Show(s.P,5)+" kPa");
            }
        }
        List<string> CheckInputs(){
            var errors=new List<string>();
            double[] v=new double[7];
            for(int i=0;i<7;i++){
                bool bad=!Number.Try(cycleBoxes[i].Text,out v[i])||(i<2?v[i]<=(boundaryBox.SelectedIndex==1?0:-273.15):
                    i<4?v[i]<0:i<6?v[i]<=0||v[i]>100:v[i]<=0||capacityBox.SelectedIndex==5&&v[i]>100);
                FramedInput.Error(cycleBoxes[i],bad);
                if(bad)errors.Add(Locale.Raw(cycleFields[i].Caption)+" 超出有效范围");
            }
            if(errors.Count==0&&v[0]>=v[1]){
                errors.Add("蒸发侧设定须低于冷凝侧，请核对温度或绝压。");
                FramedInput.Error(cycleBoxes[0],true);FramedInput.Error(cycleBoxes[1],true);
            }
            return errors;
        }
        void CycleError(string msg){
            var errors=CheckInputs();
            if(errors.Count==0){errors.Add(msg);FramedInput.Error(cycleBoxes[0],true);FramedInput.Error(cycleBoxes[1],true);}
            diagnostic.Set(new[]{projectHint},errors);
        }
        internal void CheckCycleHealth(bool manual){
            if(fillingCycle)return;
            var issues=CheckInputs();var notes=new List<string>();
            bool pending=cycle==null||!prefs.AutoHealthCheck&&!manual;
            if(pending)notes.Add(cycle==null?"输入参数后求解循环，核对能量残差与逆流夹点。":"自动体检已关闭，点击「本页体检」手动核对。");
            else{
                var v=cycle;
                string balance="能量残差  "+Number.Show(v.Residual,4)+" kW";
                (Math.Abs(v.Residual)>1e-6?issues:notes).Add(balance);
                string pinch="逆流夹点    蒸发 "+Number.Show(v.Evap.Pinch,4)+" K    /    冷凝 "+Number.Show(v.Cond.Pinch,4)+" K";
                (v.Feasible?notes:issues).Add(pinch+(v.Feasible?"":"  ·  温差交叉或零夹点"));
                if(v.Evap.Pinch<=1e-7)FramedInput.Error(cycleBoxes[0],true);
                if(v.Cond.Pinch<=1e-7)FramedInput.Error(cycleBoxes[1],true);
                double temp=v.B.T-273.15;
                (temp>=design.Alarm?issues:notes).Add("压缩机排气  "+Number.Show(temp,5)+" °C    /    提示线 "+Number.Show(design.Alarm,5)+" °C");
                if(temp>=design.Alarm)FramedInput.Error(cycleBoxes[4],true);
                if(!cycleFluid.Mix){
                    double triple=RefpropNative.TripleT(cycleFluid.FileName);
                    if(triple>0)notes.Add("阀后三相点温度裕量  "+Number.Show(v.D.T-triple,5)+" K");
                    string warning=RefpropNative.FreezeCheck(cycleFluid.FileName,v.D.T,v.D.P);
                    if(warning!=""){issues.Add(warning);FramedInput.Error(cycleBoxes[0],true);}
                }
                foreach(string note in v.Notes){
                    if(!v.Feasible&&note.Contains("温差交叉"))notes.Add(note);
                    else issues.Add(note);
                }
                var group=FluidSafety.For(cycleFluid).Group;
                notes.Add("安全类别  "+group+(group.EndsWith("1")?"":"  ·  需用充注量模块核对房间面积与实际充注量。"));
                if(chargeSource==v&&dynamics[0].Mode.SelectedIndex==0&&dynamics[0].Result!=null){
                    var screen=dynamics[0].Result.Note;
                    (screen.Contains("超出")||screen.Contains("A3  超过")?issues:notes).Add(screen);
                }
                if(netDraft!=null){
                    var dof=FlowsheetDesigner.Diagnose(netDraft);
                    (dof.StartsWith("自由度完备")?notes:issues).Add("独立网络  ·  "+dof);
                }
                if(!string.IsNullOrWhiteSpace(cycleMessage.Text))notes.Add(Locale.Raw(cycleMessage));
            }
            if(projectHint!="")notes.Insert(0,projectHint);
            diagnostic.Set(notes,issues,pending);
        }
        string HealthSummary(){
            string recheck="核对提示  ·  请先计算当前工况";
            if(page==9){CheckCycleHealth(true);return diagnostic.Details;}
            if(page==13){
                if(netDraft==null)return recheck;
                return FlowsheetDesigner.Diagnose(netDraft)+"\r\n"+(network==null?recheck:
                    "能量残差 "+D5(network.EnergyResidual)+" kW  ·  㶲残差 "+D5(network.ExergyResidual)+" kW\r\n最大归一残差 "+D5(network.Norm));
            }
            if(page==10)return advanced==null?recheck:"能量残差 "+D5(advanced.Residual)+" kW  ·  "+(advanced.Feasible?"夹点通过":"夹点交叉")+"\r\n"+string.Join("\r\n",advanced.Notes);
            if(page==12)return dynamics[dynamicsIndex].Result==null?recheck:dynamicsSummary.Text+"\r\n"+dynamicsNote.Text;
            if(page==11)return tables[designMode]==null?recheck:reports[designMode];
            if(page==7)return diagSummary.Text;
            if(page==8)return vleSummary.Text;
            if(page==6){ConvertEditor(false);return editorInfo.Text;}
            if(page==5)return "筛选后可恢复记录  "+historyGrid.RowCount.ToString(Number.Inv);
            var rows=page==1?sats:page==2||page==3?samples:points;
            if(rows.Count==0)return recheck;
            return "共 "+rows.Count.ToString(Number.Inv)+" 个状态点  ·  失败 "+rows.Count(s=>s.State==null).ToString(Number.Inv)+
                "  ·  提示 "+rows.Count(s=>s.Note!="").ToString(Number.Inv)+"\r\n"+string.Join("\r\n",rows.Select(s=>s.Note).Where(s=>s!="").Distinct());
        }
    }
}
