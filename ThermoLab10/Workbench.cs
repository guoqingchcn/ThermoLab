using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace RefpropQuery
{
    internal sealed partial class QueryForm
    {
        internal TopHeaderBar header;
        internal SegmentedPillBar pills;
        internal SurfaceCard sheetCard;
        internal Button settingsTab,projectButton,healthButton;
        internal SegmentedPillBar modeBar;
        internal Button unitScope;
        readonly ToolTip tips=new ToolTip{AutoPopDelay=16000};
        readonly int[] groups={0,0,2,2,0,5,5,7,7,9,10,11,12,13,14};
        readonly int[] topRoutes={0,2,7,9,5,10,11,12,13,14};
        readonly string[] topNames={"物性查询","批量与曲线","热力学图","制冷循环","记录与配方","高级循环","部件与寻优","充注与动态","自由拓扑","系统设置"};
        readonly string[] subNames={"单点查询","饱和泡露点","批量计算与导入","物性曲线绘制","多工质对比","历史记录台账","自定义混合工质","状态图  (lg P-h / T-s / h-s)","相平衡与包络线"};
        readonly List<ModernButton> primaryTabs=new List<ModernButton>();
        readonly Font navNormal=Ui.Face(9.3f),navStrong=Ui.Face(9.3f,true);
        internal NavigationPane navigation;
        internal SidebarToggle sidebarToggle;
        bool sidebarHidden;
        string projectHint="";
        bool arranging;
        internal bool MapsEnabled {get{return prefs.EnableAdvanced&&prefs.AdvSurrogateAndMaps;}}
        bool Extended {get{return prefs.EnableAdvanced&&prefs.AdvDerivativesAndVle;}}
        IEnumerable<Property> VisibleProperties {get{return props.Take(Extended?24:20);}}
        internal bool Allowed(int route){
            if(route<10||route==14)return true;
            return prefs.EnableAdvanced&&new[]{prefs.AdvCycleTopologies,prefs.AdvComponentsAndBlend,
                prefs.AdvChargeAndDynamics,prefs.AdvFlowsheetNetwork}[route-10];
        }
        void InitFrame(){
            header=new TopHeaderBar();Controls.Add(header);
            navigation=Ui.Put(this,new NavigationPane(),0,56,172,744);
            sidebarToggle=Ui.Put(header,new SidebarToggle(),10,10,36,36);
            sidebarToggle.Click+=delegate{ToggleSidebar();};
            tips.InitialDelay=320;
            Locale.Tip(tips,sidebarToggle,"显示/隐藏侧边栏    Ctrl+Shift+S");
            sheetCard=Ui.Put(this,new SurfaceCard(),16,68,983,680);
            content=Ui.Put(sheetCard,new Panel{BackColor=Color.White},18,60,947,595);
            pills=Ui.Put(sheetCard,new SegmentedPillBar(),18,13,900,34);
            for(int i=0;i<topRoutes.Length;i++){
                int target=topRoutes[i];
                var b=(ModernButton)Ui.B(navigation,topNames[i],0,0,150,()=>Go(target),false,40);
                b.TabStyle=true;b.Tag=target;b.NavIcon=i;primaryTabs.Add(b);
                if(target==14){
                    settingsTab=b;
                    b.Click+=delegate{if(!busy&&page==14)settingsScroll.AutoScrollPosition=Point.Empty;};
                }else nav[target]=b;
            }
            for(int i=0;i<subNames.Length;i++){
                int target=i;
                var b=Ui.B(pills,subNames[i],0,0,i==7?220:i==0?112:140,()=>Go(target),false,32);
                if(groups[i]!=i)nav[i]=b;
            }
            selector=Ui.B(header,"",0,0,172,ChooseFluid,false,32);
            star=Ui.B(header,"",0,0,33,()=>Favorite(HeaderFluid()),false,32);
            ((ModernButton)selector).Pill=((ModernButton)star).Pill=true;
            selector.TextChanged+=delegate{FormatFluid();};
            star.TextChanged+=delegate{FormatFluid();};
            ProjectMenu();
            modeBar=Ui.Put(header,new SegmentedPillBar(),0,11,177,34);
            Ui.B(modeBar,"标准",0,0,83,()=>ChangeMode(false));
            Ui.B(modeBar,"高级",88,0,89,()=>ChangeMode(true));
            Locale.Tip(tips,modeBar.Controls[0],"使用标准模式，关闭六个高级模块，保留工程数据");
            Locale.Tip(tips,modeBar.Controls[1],"开启全部高级模块，可到系统设置单独调整");
            languageToggle=Ui.B(header,prefs.EnglishUI?"中文":"EN",218,11,43,delegate{SetLanguage(!prefs.EnglishUI);},false,33);
            languageToggle.AccessibleName="语言 / Language";
            Locale.Tip(tips,languageToggle,"简体中文 / English");
            unitScope=Ui.B(header,"",268,11,180,delegate{
                if(busy)return;
                Go(14);settingsScroll.ScrollControlIntoView(unitCard);
            },false,33);
            unitScope.AccessibleName="系统设置 · 单位制与环境基准";
            healthButton=Ui.B(header,"本页体检 ▾",0,0,104,HealthMenu,false,32);
            Locale.Tip(tips,healthButton,"核对当前页面的结果。在此导出本页报告，数据和图像可在页内导出。");
            status=Ui.L(this,"",0,774,1280,26);
            status.Padding=new Padding(16,0,10,0);
            status.BackColor=Palette.HeaderFill;
            SizeChanged+=delegate{LayoutWorkbench();};
            Disposed+=delegate{tips.Dispose();navNormal.Dispose();navStrong.Dispose();};
        }
        void ChangeMode(bool on){
            if(busy)return;
            SetAllModules(on);
            RefreshFeatures();SyncSettings();
            if(Save())Status(on?"高级模式已开启。可在系统设置中单独调整六个模块。":"已切换至标准模式，工程中的高级参数保留。");
        }
        void ToggleSidebar(){
            sidebarHidden=!sidebarHidden;
            sidebarToggle.Collapsed=sidebarHidden;
            sidebarToggle.Invalidate();
            LayoutWorkbench();
        }
        Fluid HeaderFluid(){return page==9?cycleFluid:page==10?advFluid:page==11?(designMode==0?benchmark.SelectedItem as Fluid:designFluid):page==12?DynamicsFluid():page==13?networkFluid:fluid;}
        bool formattingFluid;
        void FormatFluid(){
            if(formattingFluid||star==null)return;
            var f=HeaderFluid();if(f==null&&page!=12)return;
            formattingFluid=true;
            try{
                string full=f==null?"":f.Code+" · "+(f.Code=="R134A"?"四氟乙烷":f.Chinese);
                bool multi=page==4||((page==2||page==3)&&batchMulti!=null&&batchMulti.Checked);
                bool local=page==6||f==null;
                bool reference=page==11&&designMode==0;
                string recipe=page==6?string.Join(" / ",amounts.Rows.Cast<DataGridViewRow>().Select(row=>Convert.ToString(row.Cells[0].Value))):"";
                string caption=multi?"对比工质（"+group.Count+"） ▾":page==12?DynamicsCaption():
                    reference?"对标工质 · "+f.Code+" ▾":page==6?"编辑配方 · "+(recipe==""?"选择混合物":TextRenderer.MeasureText(recipe,selector.Font).Width>selector.Width-110?amounts.RowCount+" 个组分":recipe)+" ▾":
                    (TextRenderer.MeasureText(Locale.T(full),selector.Font).Width+22<=selector.Width?full:f.Code)+" ▾";
                // FormatFluid is also a TextChanged handler. A language refresh can
                // re-enter it before the binding has finished updating the selector.
                selector.Text=Locale.T(caption);
                selector.Enabled=true;
                star.Enabled=!multi&&!local;
                star.Text=multi||local?"☆":prefs.Stars.Contains(f.Code)?"★":"☆";
                star.ForeColor=star.Text=="★"?Palette.WarnInk:Palette.Primary;
                Locale.Tip(tips,selector,multi?Codes():page==6?recipe+"  ·  从混合物复制配方":reference?"选择寻优对标工质，候选组分在左侧勾选":
                    page==12&&dynamicsIndex==0&&dynamics[0].Mode.SelectedIndex!=1?"选择新工质将切换至独立算例，原循环保持不变。":page==12?selector.Text:(page==5||page==14?"查询工质  ":"")+f.Code+" · "+f.Chinese);
                string favoriteHint=multi||local?"在单工质页面收藏当前工质":(star.Text=="★"?"取消收藏工质 ":"收藏当前工质 ")+f.Code;
                star.AccessibleName=Locale.T(favoriteHint);
                Locale.Tip(tips,star,favoriteHint);
            }finally{formattingFluid=false;}
        }
        void RouteHeader(){
            int enabled=SwitchValues().Skip(1).Take(6).Count(on=>on);
            modeBar.Controls[1].Text=enabled>0&&enabled<6?"高级 "+enabled+"/6":"高级";
            modeBar.SelectItem(enabled>0?1:0);
            healthButton.Enabled=page!=14;
            unitScope.Text=(page==12?"工程单位  ·  见参数标注":page>=9&&page<=13?"工程单位  ·  压力为绝压":
                page==14?"设置自动保存":page==6?"配比按所选基准":page==7||page==8?"物性单位  ·  图中使用绝压":
                "物性单位  ·  "+props["T"].Unit+"  /  "+props["P"].Unit)+"  ▾";
            Locale.Tip(tips,unitScope,"点击打开系统设置，调整单位制、有效数字与环境基准。物性单位用于物性查询、批量、记录和热力学图。循环、部件和网络按字段标注的工程单位计算。");
            foreach(var b in primaryTabs){
                int route=(int)b.Tag;b.Visible=Allowed(route);
                b.Active=route==groups[page];b.Font=b.Active?navStrong:navNormal;b.Invalidate();
            }
            int x=0;
            for(int i=0;i<subNames.Length;i++){
                Control button=pills.Controls[i];
                bool show=groups[i]==groups[page];button.Visible=show;
                if(show){button.Left=x;x+=button.Width+8;}
            }
            pills.Visible=x>0;pills.SelectItem(page);
            sheetCard.Visible=page!=9&&page!=14;
            settingsPanel.Visible=page==14;
        }
        void LayoutWorkbench(){
            if(arranging||settingsPanel==null||cycleLeft==null||IsDisposed)return;
            arranging=true;
            try{
                int w=ClientSize.Width,h=ClientSize.Height;
                if(w<1040||h<618)return;
                int rail=sidebarHidden?0:Math.Max(100,Math.Min(172,w-1020));
                navigation.Visible=!sidebarHidden;
                int y=16;
                navigation.NavCount=0;
                if(!sidebarHidden)navigation.SetBounds(0,56,rail,h-56);
                foreach(var b in primaryTabs.Where(c=>Allowed((int)c.Tag))){
                    navigation.NavCount++;
                    int inset=Locale.English?(rail>=156?10:rail>=132?2:1):(rail>=132?10:5);
                    b.SetBounds(inset,b==settingsTab?navigation.Height-56:y,navigation.Width-2*inset,41);
                    y+=46;
                }
                healthButton.SetBounds(w-104,11,93,33);
                projectButton.SetBounds(w-193,11,82,33);
                int standardWidth=Locale.English?83:68, advancedWidth=Locale.English?89:77;
                int modeWidth=standardWidth+5+advancedWidth;
                modeBar.SetBounds(w-201-modeWidth,11,modeWidth,34);
                modeBar.Controls[0].SetBounds(0,0,standardWidth,33);
                modeBar.Controls[1].SetBounds(standardWidth+5,0,advancedWidth,33);
                star.SetBounds(modeBar.Left-41,11,33,33);
                int fluidWidth=Math.Min(222,star.Left-268-12-(Locale.English?163:186));
                unitScope.Width=Math.Min(236,star.Left-268-fluidWidth-12);
                selector.SetBounds(star.Left-fluidWidth-5,11,fluidWidth,33);
                FormatFluid();
                int area=w-rail;
                status.SetBounds(rail,h-26,area,26);
            FitStatus();
                int top=70,body=h-top-38;
                int pad=area<1010?8:page<7?Math.Max(18,(area-1220)/2):14;
                int margin=area<1010?10:18;
                sheetCard.SetBounds(rail+pad,top,area-2*pad,body);
                int offset=page<9?61:14;
                content.SetBounds(margin,offset,sheetCard.Width-2*margin,body-offset-14);
                if(page==9)cyclePanel.SetBounds(rail+pad,top,area-2*pad,body);
                if(page==14){
                    int side=Math.Max(area<1010?8:16,(area-1190)/2);
                    settingsPanel.SetBounds(rail+side,top,area-2*side,body);
                }
            }finally{arranging=false;}
        }
        void CheckPointField(int i){
            double v;char k=keys[i];
            FramedInput.Error(values[i],!GetInput(i,out v)||("TPD".Contains(k)&&v<=0)||(k=='Q'&&(v<0||v>1)));
        }
        void ProjectNotice(LabProject p){
            projectHint="";
            var original=new AdvCycleSpec();
            bool custom=p.AdvCode!="R134A"||typeof(AdvCycleSpec).GetFields().Any(f=>!object.Equals(f.GetValue(p.AdvCycle),f.GetValue(original)));
            if(p.Network!=null&&!Allowed(13)||custom&&!Allowed(10)||(p.Cycle.Fast||p.Network!=null&&p.Network.Fast)&&!MapsEnabled){
                projectHint="该工程包含高级模块数据，已保留。可在系统设置中按需开启对应功能。";
            }
            CheckCycleHealth(false);
        }
        internal Sheet CurrentSheet(){
            switch(page){
                case 0:case 4:return pointGrid.Data;
                case 1:return satGrid.Data;
                case 2:return batchGrid.Data;
                case 3:return PlotData();
                case 5:return historyGrid.Data;
                case 6:
                    var c=ConvertEditor(false);var mix=new Sheet("配方","组分","质量 %","摩尔 %");
                    mix.KeepValues(0);
                    for(int i=0;i<c.Names.Length;i++)mix.Add(mixName.Text,c.Names[i],100*c.Mass[i],100*c.Mole[i]);
                    return mix;
                case 7:return diagramTable;
                case 8:return phaseTable;
                case 9:return cycle==null?null:CycleReport.Full(cycle,cycleFluid,scanTable);
                case 10:return advGrid.Data??(advanced==null?null:AdvancedData());
                case 11:return designMode==2&&residualGrid.Visible?residualGrid.Data:tables[designMode];
                case 12:var current=CurrentDynamics();return current==null?null:current.Data;
                case 13:return networkView.SelectedIndex<=2?networkGrid.Data:streamTable;
                default:return null;
            }
        }
        Sheet AdvancedData(){
            var result=new Sheet("状态点","T °C","P kPa","h kJ/kg","s kJ/(kg·K)");
            foreach(var item in advanced.Points){
                var v=item.Value;
                result.Add(item.Key,v.T-273.15,v.P,v.H,v.S);
            }
            return result;
        }
        internal void ExportCurrent(string path){
            bool pdf=path.EndsWith(".pdf",StringComparison.OrdinalIgnoreCase);
            if(!path.EndsWith(".csv",StringComparison.OrdinalIgnoreCase)){
                if(page==13){ExportNetwork(path);return;}
                if(page>=10&&page<=12){ExportReport(path);return;}
                if(page==9&&cycle!=null){
                    var pages=ReportExporter.CycleSheets(cycle,cycleFluid,scanTable);
                    if(pdf)ReportExporter.CyclePdf(path,cycle,pages);else ReportExporter.ExportWorkbook(path,pages);
                    return;
                }
            }
            var data=CurrentSheet();
            if(data==null||data.Rows.Count==0)throw new InvalidOperationException("当前视图暂无可导出的数据。");
            if(!pdf){Files.Export(path,data);return;}
            var info=new Sheet("项目","参数");info.Add("参考态",prefs.ReferenceState);
            ReportExporter.ExportPdfReport(path,titles[page],info,new List<KeyValuePair<string,Bitmap>>(),
                new[]{new KeyValuePair<string,Sheet>(titles[page],data)});
        }
        void UpdateAvailability(){
            if(settingsPanel==null||IsDisposed||Disposing||busy)return;
            foreach(var b in pointActions)b.Enabled=pointGrid.RowCount>0;
            foreach(var b in satActions)b.Enabled=satGrid.RowCount>0;
            foreach(var b in batchActions)b.Enabled=samples.Count>0;
            plotExport.Enabled=samples.Count>0;plotImage.Enabled=plot.Lines.Count>0;
            historyRestore.Enabled=historyDelete.Enabled=historyGrid.CurrentRow!=null&&historyGrid.SelectedRows.Count==1;
            historyExport.Enabled=historyGrid.RowCount>0;historyClear.Enabled=prefs.History.Count>0;
            clearSearch.Enabled=historySearch.TextLength>0;
            chartExport.Enabled=showChart.Enabled=diagramTable!=null&&diagramTable.Rows.Count>0;
            chartImage.Enabled=chart.Lines.Count>0;
            phaseCopy.Enabled=phaseExport.Enabled=showVle.Enabled=phaseTable!=null&&phaseTable.Rows.Count>0;
            saveVle.Enabled=vleChart.Lines.Count>0;
            int m=cycleView.SelectedIndex;
            cycleCopy.Enabled=cycleExport.Enabled=cycle!=null&&(m<8||(m==10?operating!=null:scanTable!=null));
            savePlot.Enabled=cycle!=null&&(m==0||(m==10?operating!=null:cyclePlot.Lines.Count>0));
            advReport.Enabled=advView.SelectedIndex==8?comparisons!=null&&comparisons.Count>0&&comparisons[0].Result!=null:advanced!=null;
            advImage.Enabled=advPlot.Lines.Count>0;
            bool result=tables[designMode]!=null&&tables[designMode].Rows.Count>0;
            designReport.Enabled=result&&!(designMode==2&&sampleGrid.Visible);componentImage.Enabled=result&&designPlot.Lines.Count>0;
            designSave.Enabled=result&&designMode==0&&ranking!=null&&designGrid.CurrentRow!=null&&designGrid.SelectedRows.Count==1;
            netImage.Enabled=netReport.Enabled=network!=null;
        }
        void HealthMenu(){
            if(busy)return;
            if(page==14)return;
            string message=HealthSummary();
            var menu=Locale.Menu();
            menu.Items.Add(titles[page]+"  ·  核对详情",null,delegate{Locale.Message(this,message,"本页体检");});
            bool ready=page==0||page==4?pointGrid.RowCount>0:page==1?satGrid.RowCount>0:page==2||page==3?samples.Count>0:
                page==5?historyGrid.RowCount>0:page==7?diagramTable!=null:page==8&&phaseTable!=null;
            if(page!=6)menu.Items.Add(new ToolStripSeparator());
            if(page>=9){
                menu.Items.Add("导出本页完整报告（Excel / PDF）…",null,delegate{
                    try{ReportDialog();}catch(Exception ex){Status(ex.Message,true);}
                }).Enabled=page==9?cycle!=null:page==10?advReport.Enabled:page==11?tables[designMode]!=null:
                    page==12?CurrentDynamics()!=null:network!=null;
            }
            if(page<9&&page!=6){
                const string format="PDF",ext="pdf";
                menu.Items.Add("导出本页核对表 "+format+"…",null,delegate{
                    try{
                        using(var dialog=new SaveFileDialog{FileName="ThermoLab_0.1.0_"+Locale.FileTitle(titles[page]),Filter=format+"|*."+ext})
                            if(dialog.ShowDialog(this)==DialogResult.OK){ExportCurrent(dialog.FileName);Status("已导出  "+dialog.FileName);}
                    }catch(Exception e){Status(e.Message,true);}
                }).Enabled=ready;
            }
            menu.Closed+=delegate{BeginInvoke(new Action(menu.Dispose));};
            menu.Show(healthButton,new Point(healthButton.Width,healthButton.Height),ToolStripDropDownDirection.BelowLeft);
        }
    }
}
