using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace RefpropQuery
{
    internal sealed partial class QueryForm
    {
        internal Panel settingsPanel,settingsScroll;
        internal readonly ToggleSwitch[] switches=new ToggleSwitch[10];
        internal Button resetSettings,unitDetails;
        internal ComboBox digitsBox,refBox,densityBox,startBox,languageBox;
        internal Button languageToggle;
        internal TextBox ambientBox;
        internal readonly ComboBox[] customUnits=new ComboBox[24];
        internal SegmentedPillBar presets;
        SurfaceCard modules,unitCard,layoutCard,detailsCard;
        bool syncing,detailsExpanded;
        object[] phaseOptions,mapOptions;
        static readonly string[] unitSpecs={"","T=K;P=Pa;H=J/kg;S=J/(kg·K);U=J/kg;Cp=J/(kg·K);Cv=J/(kg·K);Mu=Pa·s;Nu=m²/s;M=kg/mol;St=N/m","P=MPa;Mu=mPa·s;Q=%"};
        internal void SetAllModules(bool on){
            prefs.EnableAdvanced=prefs.AdvDerivativesAndVle=prefs.AdvCycleTopologies=prefs.AdvComponentsAndBlend=
                prefs.AdvChargeAndDynamics=prefs.AdvFlowsheetNetwork=prefs.AdvSurrogateAndMaps=on;
        }
        bool[] SwitchValues(){
            return new[]{prefs.EnableAdvanced,prefs.AdvDerivativesAndVle,prefs.AdvCycleTopologies,
                prefs.AdvComponentsAndBlend,prefs.AdvChargeAndDynamics,prefs.AdvFlowsheetNetwork,
                prefs.AdvSurrogateAndMaps,prefs.Pinned,prefs.AutoHealthCheck,prefs.ParallelBatch};
        }
        void Flip(int i){
            if(syncing)return;
            bool on=switches[i].Checked;
            switch(i){
                case 0:SetAllModules(on);break;
                case 1:prefs.AdvDerivativesAndVle=on;break;
                case 2:prefs.AdvCycleTopologies=on;break;
                case 3:prefs.AdvComponentsAndBlend=on;break;
                case 4:prefs.AdvChargeAndDynamics=on;break;
                case 5:prefs.AdvFlowsheetNetwork=on;break;
                case 6:prefs.AdvSurrogateAndMaps=on;break;
                case 7:TopMost=prefs.Pinned=on;break;
                case 8:prefs.AutoHealthCheck=on;break;
                case 9:prefs.ParallelBatch=on;break;
            }
            if(i>0&&i<=6)prefs.EnableAdvanced=SwitchValues().Skip(1).Take(6).Any(v=>v);
            RefreshFeatures();SyncSettings();Save();
        }
        ToggleSwitch Switch(Control p,int i,string title){
            var sw=switches[i]=Ui.Put(p,new ToggleSwitch{AccessibleName=title},p.Width-64,0,42,22,Ui.Right);
            sw.CheckedChanged+=delegate{Flip(i);};
            return sw;
        }
        void SetLanguage(bool english){
            if(syncing||prefs.EnglishUI==english)return;
            if(busy){SyncSettings();return;}
            Locale.English=prefs.EnglishUI=english;
            SuspendLayout();
            try{
                languageBox.SelectedIndex=english?1:0;
                if(defaultRecipeName)ResetRecipeName();
                languageToggle.Text=english?"中文":"EN";
                Locale.Bind(this);
                RouteHeader();
                LayoutWorkbench();
            }finally{ResumeLayout(true);}
            Save();
        }
        void InitSettings(){
            phaseOptions=mode.Items.Cast<object>().ToArray();
            mapOptions=cycleView.Items.Cast<object>().ToArray();
            settingsPanel=Ui.Put(this,new Panel{Visible=false,BackColor=Palette.CanvasBg},16,70,1100,690);
            settingsScroll=Ui.Put(settingsPanel,new Panel{AutoScroll=true},0,0,1100,625,Ui.All);
            modules=Ui.Put(settingsScroll,new SurfaceCard(),0,0,1080,312);
            Ui.L(modules,"功能模块与高级模式",22,9,420,30,12,true,Palette.Ink);
            Ui.L(modules,"启用高级工程仿真模块",22,41,184,34,10,true,Palette.Primary);
            Ui.L(modules,"总开关控制全部六项。单独开启任一项进入高级模式，全部关闭后回到标准模式。",211,41,785,34).Anchor=Ui.Wide;
            Switch(modules,0,"启用高级工程仿真模块").Top=47;
            Ui.Put(modules,new Panel{BackColor=Palette.Border},22,80,1036,1,Ui.Wide);
            string[] names={"物性偏导与二元相平衡","高级循环与替代对标","部件计算与配方寻优","充注量与动态仿真","自由拓扑网络","代理加速与运行包络"};
            string[] hints={"显示四项高阶偏导，开放二元相图和共沸扫描。","开放 IHX、跨临界、补气循环、㶲分析与 Drop-in。","开放混配寻优、微元换热器、AHRI 540、板换与湿盘管。","开放空泡模型、复叠、除霜、拉温及定充注量漂移。","在交互画布连接设备与流股，检查约束并求解网络。","开放 Hermite 代理选项和 25 × 25 二维运行云图。"};
            for(int i=0;i<6;i++){
                var row=Ui.Put(modules,new Panel(),22,86+i*36,1036,36,Ui.Wide);
                Ui.L(row,names[i],0,0,184,36,9.6f,true,Palette.Body);
                Ui.L(row,hints[i],189,0,784,36,9.1f).Anchor=Ui.Wide;
                Switch(row,i+1,names[i]).SetBounds(row.Width-42,7,42,22);
            }
            unitCard=Ui.Put(settingsScroll,new SurfaceCard(),0,324,550,292);
            layoutCard=Ui.Put(settingsScroll,new SurfaceCard(),562,324,518,292);
            Ui.L(unitCard,"物性单位与环境基准",20,10,420,33,11,true,Palette.Ink);
            presets=Ui.Put(unitCard,new SegmentedPillBar(),18,47,426,34);
            string[] unitsNames={"工程常用 (默认)","国际单位制 SI","制冷空调常用"};
            for(int i=0;i<3;i++){
                int n=i;
                Ui.B(presets,unitsNames[i],i*142,0,136,delegate{
                    ChangeUnits(()=>props.Set(unitSpecs[n],prefs.Atmosphere));SyncSettings();
                },false,32);
            }
            digitsBox=Ui.C(unitCard,0,0,120,Enumerable.Range(3,13).Select(n=>n.ToString(Number.Inv)).ToArray());
            ambientBox=Ui.T(unitCard,"",0,0,120);
            refBox=Ui.C(unitCard,0,0,120,RefpropNative.References);
            Ui.Put(unitCard,new LabeledField("有效数字",digitsBox,175),20,89,510,34,Ui.Wide);
            Ui.Put(unitCard,new LabeledField("当地大气压 (kPa)",ambientBox,175),20,130,510,34,Ui.Wide);
            Ui.Put(unitCard,new LabeledField("焓熵参考态",refBox,175),20,171,510,34,Ui.Wide);
            Ui.L(unitCard,"大气压用于表压 (g) 换算。切换参考态会清空计算结果。",20,208,510,29,8.8f).Anchor=Ui.Wide;
            unitDetails=Ui.B(unitCard,"",20,243,271,delegate{
                detailsExpanded=!detailsExpanded;LayoutSettings();
                if(detailsExpanded)settingsScroll.ScrollControlIntoView(detailsCard);
            });
            Ui.L(layoutCard,"界面布局与计算引擎",20,10,218,33,11,true,Palette.Ink);
            languageBox=Ui.C(layoutCard,layoutCard.Width-166,12,146,"简体中文","English");
            languageBox.Name="Language";languageBox.AccessibleName="语言 / Language";languageBox.Anchor=Ui.Right;
            languageBox.SelectedIndexChanged+=delegate{SetLanguage(languageBox.SelectedIndex==1);};
            startBox=Ui.C(layoutCard,0,0,150,"物性查询","制冷循环");
            densityBox=Ui.C(layoutCard,0,0,150,"舒适宽行距","紧凑高密度");
            Ui.Put(layoutCard,new LabeledField("启动页面",startBox,157),20,48,478,34,Ui.Wide);
            Ui.Put(layoutCard,new LabeledField("表格行高",densityBox,157),20,89,478,34,Ui.Wide);
            string[] normal={"主窗口置顶","自动热力体检提示","大批量多进程并行计算  (≥ 500 点)"};
            for(int i=0;i<3;i++){
                Ui.L(layoutCard,normal[i],20,137+46*i,320,34,9.5f,false,Palette.Body);
                Switch(layoutCard,7+i,normal[i]).Top=143+46*i;
            }
            detailsCard=Ui.Put(settingsScroll,new SurfaceCard{Visible=false},0,628,1080,1040);
            Ui.L(detailsCard,"自定义 24 项物性显示单位",20,9,394,30,11,true,Palette.Ink);
            for(int i=0;i<24;i++){
                int j=i,y=46+41*i;
                var box=customUnits[i]=Ui.C(detailsCard,0,0,210,props[i].Options);
                Ui.Put(detailsCard,new LabeledField(props[i].Name,box,210),20,y,1040,34,Ui.Wide);
                box.SelectedIndexChanged+=delegate{
                    if(syncing)return;
                    ChangeUnits(()=>props[j].Index=box.SelectedIndex);SyncSettings();
                };
            }
            var footer=Ui.Put(settingsPanel,new SurfaceCard(),0,634,1100,56,LowerLeft|AnchorStyles.Right);
            Ui.L(footer,"物性单位用于查询、批量、记录与热力学图。循环、部件及网络使用各字段标注的工程单位。",18,7,726,42);
            resetSettings=Ui.B(footer,"恢复默认设置",945,10,136,RestoreDefaults,false,36);resetSettings.Anchor=Ui.Right;
            foreach(var b in new[]{digitsBox,refBox,startBox,densityBox})b.SelectedIndexChanged+=delegate{ApplyOptions();};
            ambientBox.TextChanged+=delegate{double a;FramedInput.Error(ambientBox,!Number.Try(ambientBox.Text,out a)||a<=0);};
            ambientBox.Leave+=delegate{ApplyOptions();};
            ambientBox.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Enter){ApplyOptions();e.SuppressKeyPress=true;}};
            settingsPanel.SizeChanged+=delegate{LayoutSettings();};
            LayoutSettings();SyncSettings();
        }
        void LayoutSettings(){
            int y=settingsScroll.AutoScrollPosition.Y;
            int width=settingsPanel.Width-20;
            int split=(width-12)*52/100;
            modules.SetBounds(0,y,width,312);
            unitCard.SetBounds(0,324+y,split,292);
            layoutCard.SetBounds(split+12,324+y,width-split-12,292);
            detailsCard.SetBounds(0,628+y,width,1040);
            detailsCard.Visible=detailsExpanded;
            unitDetails.Text=(detailsExpanded?"收起":"展开")+"自定义 24 项物性显示单位明细";
        }
        void SyncSettings(){
            syncing=true;
            try{
                var state=SwitchValues();
                for(int i=0;i<state.Length;i++)switches[i].Checked=state[i];
                digitsBox.SelectedIndex=prefs.Precision-3;refBox.SelectedItem=prefs.ReferenceState;
                languageBox.SelectedIndex=prefs.EnglishUI?1:0;
                startBox.SelectedIndex=prefs.DefaultStartTab==9?1:0;densityBox.SelectedIndex=prefs.CompactRows?1:0;
                ambientBox.Text=Number.Show(prefs.Atmosphere);
                for(int i=0;i<24;i++)customUnits[i].SelectedIndex=props[i].Index;
                int match=-1;
                for(int i=0;i<3;i++){
                    var p=new Properties();p.Set(unitSpecs[i],prefs.Atmosphere);
                    if(p.Encode()==props.Encode())match=i;
                }
                presets.SelectItem(match);
            }finally{syncing=false;}
        }
        void ApplyOptions(){
            if(syncing||busy)return;
            double a;
            bool invalid=!Number.Try(ambientBox.Text,out a)||a<=0;
            if(invalid){a=prefs.Atmosphere;ambientBox.Text=Number.Show(a);}
            prefs.DefaultStartTab=startBox.SelectedIndex==1?9:0;
            prefs.CompactRows=densityBox.SelectedIndex==1;
            prefs.Precision=digitsBox.SelectedIndex+3;
            ResetReference(refBox.Text);
            bool saved=ChangeUnits(delegate{prefs.Atmosphere=a;props.Set(props.Encode(),a);});
            ApplyDensity(this);
            if(saved)Status(invalid?"当地大气压须大于零，已恢复原值。其他设置已保存。":"设置已自动保存。",invalid);
        }
        void RestoreDefaults(){
            SetAllModules(false);
            prefs.Pinned=TopMost=prefs.CompactRows=false;prefs.DefaultStartTab=0;
            prefs.AutoHealthCheck=prefs.ParallelBatch=true;prefs.Precision=9;
            ResetReference("DEF");
            ChangeUnits(delegate{prefs.Atmosphere=101.325;props.Set("",prefs.Atmosphere);});
            detailsExpanded=false;settingsScroll.AutoScrollPosition=Point.Empty;
            RefreshFeatures();SyncSettings();LayoutSettings();
            if(Save())Status("已恢复默认设置。配方、收藏和历史记录均已保留。");
        }
        void ApplyDensity(Control host){
            var grid=host as DataGridView;
            if(grid!=null){
                int size=prefs.CompactRows?29:36;
                grid.ColumnHeadersHeight=38;
                if(grid.RowTemplate.Height!=size){
                    grid.RowTemplate.Height=size;
                    for(int i=0;i<grid.RowCount;i++)grid.Rows[i].Height=size;
                }
                return;
            }
            foreach(Control c in host.Controls)ApplyDensity(c);
        }
        static void LimitChoices(ComboBox box,object[] items,int count){
            if(box.SelectedIndex>=count)box.SelectedIndex=0;
            while(box.Items.Count>count)box.Items.RemoveAt(box.Items.Count-1);
            while(box.Items.Count<count)box.Items.Add(items[box.Items.Count]);
        }
        internal void RefreshFeatures(){
            RefreshPhaseOptions();
            LimitChoices(cycleView,mapOptions,MapsEnabled?11:10);
            networkFast.Visible=driftFast.Visible=MapsEnabled;
            outputs=VisibleProperties.Where(p=>prefs.Columns==""||prefs.Columns.Split(',').Contains(p.Key)).ToList();
            if(outputs.Count==0)outputs=VisibleProperties.ToList();
            updating=true;
            try{
                foreach(var box in new[]{axisX,axisY,axisR}){
                    var saved=box.SelectedItem;
                    box.Items.Clear();if(box==axisR)box.Items.Add("关闭");
                    box.Items.AddRange(VisibleProperties.Cast<object>().ToArray());
                    box.SelectedItem=box.Items.Contains(saved)?saved:box==axisR?(object)"关闭":box==axisX?props["T"]:props["D"];
                }
            }finally{updating=false;}
            ApplyDensity(this);RenderBatch();
            if(page==0||page==4)RenderPoints();
            if(page==1)RenderSat();
            if(prefs.EnableAdvanced&&Allowed(10)&&Allowed(13)&&MapsEnabled)projectHint="";
            if(!Allowed(page)){Go(0);return;}
            RouteHeader();LayoutWorkbench();
        }
    }
}
