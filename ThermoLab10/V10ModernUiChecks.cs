using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Windows.Forms;

namespace RefpropQuery
{
    internal sealed partial class QueryForm
    {
        internal string TestStatus { get{return status.Text+"\n"+Locale.T(detail);} }
        internal void TestCopy(){pointActions[0].PerformClick();}
        internal bool TestSidebarShortcut(){
            var msg=new Message();
            return ProcessCmdKey(ref msg,Keys.Control|Keys.Shift|Keys.S);
        }
    }
    internal static class V10ModernUiChecks
    {
        static void Require(bool condition,string label){
            if(!condition)throw new InvalidOperationException("V10 "+label);
        }
        static void Wait(QueryForm f){
            var timer=Stopwatch.StartNew();
            do{Application.DoEvents();Thread.Sleep(5);}while(f.busy&&timer.Elapsed.TotalSeconds<150);
            Require(!f.busy,"timeout page "+f.page);
            f.PerformLayout();f.Refresh();Application.DoEvents();
        }
        static void Disjoint(Control container,string path,List<string> issues){
            var viewport=container as ScrollableControl;
            var region=viewport!=null&&viewport.AutoScroll?viewport.DisplayRectangle:container.ClientRectangle;
            var children=container.Controls.Cast<Control>().Where(c=>c.Visible).ToArray();
            foreach(Control a in children){
                string name=a.GetType().Name+" "+a.Text.Split('\n')[0]+a.Bounds;
                if(a.Width<=0||a.Height<=0||!region.Contains(a.Bounds))issues.Add(path+" bounds "+region+" / "+name);
                foreach(Control b in children.TakeWhile(c=>c!=a))
                    if(a.Bounds.IntersectsWith(b.Bounds))issues.Add(path+" overlap "+name+" / "+b.Text+b.Bounds);
                var button=a as ModernButton;
                if(button!=null&&(button.TabStyle||a.Parent is SegmentedPillBar)){
                    var size=TextRenderer.MeasureText(a.Text,a.Font,Size.Empty,TextFormatFlags.SingleLine|TextFormatFlags.NoPadding);
                    if(size.Width+2>a.Width-(button.ShowNavIcon?40:0))issues.Add(path+" clipped "+name+" required "+size.Width);
                }
                if(a is Panel||a is GroupBox||a is UserControl)Disjoint(a,path+"/"+a.GetType().Name,issues);
            }
        }
        static void OneColumn(IEnumerable<Control> items,int count,string label){
            var rows=items.ToArray();
            Require(rows.Length==count&&rows.All(c=>c.Visible&&c.Left==rows[0].Left&&c.Width==rows[0].Width)
                &&rows.Select(c=>c.Top).Distinct().Count()==count,label);
        }
        static void CheckArrangement(QueryForm f){
            if(f.page==2||f.page==3){
                var tools=f.batchMulti.Parent;
                Require(f.batchPanel.Controls.OfType<Button>().Count(b=>b.Visible&&b.Top>f.batchGrid.Height&&(Locale.Raw(b)=="复制全部"||Locale.Raw(b)=="导出表格"))==(f.page==2?2:0),"batch result actions");
                var actions=tools.Controls.OfType<Button>().Where(c=>c.Visible).ToArray();
                Require(actions.Length==(f.page==2?6:7)&&actions.All(c=>c.Top==0&&c.Height==33)&&
                    f.batchMulti.Visible&&f.batchMulti.Bottom<=33,"single batch toolbar");
                foreach(var c in tools.Controls.Cast<Control>().Where(c=>c.Visible&&!(c is CheckBox)&&!(c is Panel)))
                    Require(TextRenderer.MeasureText(c.Text,c.Font,Size.Empty,TextFormatFlags.NoPadding|
                        TextFormatFlags.SingleLine).Width<=c.Width,"toolbar text "+c.Text);
            }
            if(f.page==7)OneColumn(f.view.Parent.Controls.Cast<Control>().Where(c=>c.Left==0&&
                (c is Button||c is CheckBox||c==f.view)),6,"diagram options");
            if(f.page==9)OneColumn(f.cycleRight.Controls.OfType<LabeledField>(),8,"cycle inputs");
            if(f.page==14)OneColumn(f.switches.Skip(1).Take(6).Select(sw=>sw.Parent),6,"module switches");
        }
        [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr mode);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr window,int flags);
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor,int type,out uint x,out uint y);
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr window);
        [DllImport("user32.dll")] static extern bool LogicalToPhysicalPointForPerMonitorDPI(IntPtr window,ref Point point);
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h,int msg,IntPtr w,IntPtr l);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h,IntPtr dc);
        [DllImport("gdi32.dll")] static extern uint GetPixel(IntPtr dc,int x,int y);
        static bool audit;
        static readonly HashSet<string> issues125=new HashSet<string>(),visited=new HashSet<string>();
        static int pixels,misses,entered,scrolled;
        static IntPtr Pack(Point p){return (IntPtr)((p.X&65535)|(p.Y<<16));}
        static void LiveGrid(DataGridView g,string id){
            if(g.RowCount==0||g.ColumnCount==0)return;
            DataGridViewCellEventHandler enter=(s,e)=>{if(e.RowIndex>=0)entered++;};
            ScrollEventHandler scroll=(s,e)=>{if(e.OldValue!=e.NewValue)scrolled++;};
            int first=g.FirstDisplayedScrollingRowIndex;
            if(first<0)return;
            g.CellMouseEnter+=enter;g.Scroll+=scroll;
            int col=Math.Max(0,g.FirstDisplayedScrollingColumnIndex);
            var box=g.GetCellDisplayRectangle(col,first,true);
            var cursor=new Point(box.Left+9,box.Top+7);
            for(int step=0;step<5;step++){
                if(step==2||step==3)
                    SendMessage(g.Handle,0x20A,(IntPtr)((step==2?-120:120)<<16),Pack(g.PointToScreen(cursor)));
                else SendMessage(g.Handle,0x200,IntPtr.Zero,Pack(new Point(cursor.X,cursor.Y+(step==1?box.Height:0))));
                g.Update();
                int start=g.FirstDisplayedScrollingRowIndex;
                if(start<0)continue;
                var dc=GetDC(g.Handle);
                try{
                    for(int row=start;row<Math.Min(start+3,g.RowCount);row++){
                        var rect=g.GetCellDisplayRectangle(col,row,false);
                        if(rect.Bottom>g.ClientSize.Height-17||rect.Top<g.ColumnHeadersHeight||rect.Width<16)continue;
                        foreach(var pt in new[]{new Point(rect.Left+6,rect.Bottom-1),new Point(rect.Right-1,rect.Top+5)}){
                            if(pt.X<0||pt.X>=g.Width-17)continue;
                            uint color=GetPixel(dc,pt.X,pt.Y);
                            pixels++;
                            if(color!=(uint)ColorTranslator.ToWin32(g.GridColor)){
                                if(misses++<8)Console.WriteLine("Pixel mismatch "+id+" step "+step+" "+pt+" actual "+color.ToString("X"));
                            }
                        }
                    }
                }finally{ReleaseDC(g.Handle,dc);}
            }
            SendMessage(g.Handle,0x2A3,IntPtr.Zero,IntPtr.Zero);
            g.CellMouseEnter-=enter;g.Scroll-=scroll;
            g.FirstDisplayedScrollingRowIndex=first;
        }
        static void AuditDisplay(Control parent,string id){
            foreach(Control c in parent.Controls){
                if(!c.Visible)continue;
                var grid=c as DataGridView;
                if(grid!=null){
                    string key=id+"-"+grid.ColumnCount+"-"+(grid.ColumnCount==0?"":grid.Columns[0].HeaderText);
                    if(grid.RowCount>0&&visited.Add(key))LiveGrid(grid,id);
                    foreach(DataGridViewColumn col in grid.Columns){
                        if(!col.Visible)continue;
                        int want=col.GetPreferredWidth(DataGridViewAutoSizeColumnMode.ColumnHeader,true);
                        if(want>col.Width+2)issues125.Add(id+" header "+col.HeaderText+" "+want+"/"+col.Width);
                        if(grid.RowCount>0){
                            int wide=col.GetPreferredWidth(DataGridViewAutoSizeColumnMode.DisplayedCellsExceptHeader,true);
                            if(wide>col.Width+2)issues125.Add(id+" values "+col.HeaderText+" "+wide+"/"+col.Width);
                        }
                    }
                    continue;
                }
                if(c is Panel||c is GroupBox||c is UserControl){AuditDisplay(c,id);continue;}
                if(Locale.English&&(c is ComboBox||c is Label||c is ButtonBase)&&c.Name!="Language"&&c.Text!="中文"&&c.Text.Any(ch=>ch>=0x3400&&ch<=0x9fff))
                    issues125.Add(id+" untranslated "+c.Text);
                if(c.Text.Length==0)continue;
                var button=c as ModernButton;
                int w=c.ClientSize.Width-c.Padding.Horizontal,h=c.ClientSize.Height-c.Padding.Vertical;
                var flags=TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix;
                if(button!=null)w-=button.ShowNavIcon?40:button.StateCard||button.TextAlign==ContentAlignment.MiddleLeft?20:2;
                else if(c is Label){flags|=TextFormatFlags.WordBreak;w-=4;}
                else if(c is ComboBox)w-=SystemInformation.VerticalScrollBarWidth+4;
                else if(c is CheckBox)w-=18;
                else if(c is TextBox&&!((TextBox)c).Multiline)w-=3;
                else continue;
                var need=TextRenderer.MeasureText(c.Text,c.Font,new Size(Math.Max(1,w),10000),flags);
                if(need.Width>w+1||need.Height>h+1)issues125.Add(id+" "+c.GetType().Name+" "+c.Text.Replace("\r","").Replace("\n"," ").Substring(0,Math.Min(42,c.Text.Replace("\r","").Length))+" "+need.Width+"x"+need.Height+" / "+w+"x"+h);
            }
        }
        static void CheckResidualWidths(QueryForm f){
            var grid=f.residualGrid;
            Wait(f);Geometry(f);
            string id="AHRI "+f.ClientSize.Width+" "+(Locale.English?"EN":"ZH");
            foreach(DataGridViewColumn c in grid.Columns){
                int need=c.GetPreferredWidth(DataGridViewAutoSizeColumnMode.AllCells,true);
                for(int row=0;row<grid.RowCount;row++){
                    var cell=grid[c.Index,row];var style=cell.InheritedStyle;
                    int width=TextRenderer.MeasureText(Convert.ToString(cell.FormattedValue),style.Font).Width;
                    need=Math.Max(need,width+style.Padding.Horizontal+2);
                }
                if(need>c.Width)issues125.Add(id+" "+c.HeaderText+" "+need+"/"+c.Width);
            }
            if(grid.DisplayedColumnCount(false)!=8)issues125.Add(id+" missing full column");
            Console.WriteLine(id+" widths "+string.Join(",",grid.Columns.Cast<DataGridViewColumn>().Select(c=>c.Width)));
        }
        static string previewDir,reportDir;
        static bool HasChinese(string text){
            return text.Any(c=>c>=0x3400&&c<=0x9fff);
        }
        static void CheckReport(QueryForm f,string id,bool pdf,bool csv){
            string stem=Path.Combine(reportDir,id);
            if(csv){
                string data=f.CurrentSheet().Text();
                Require(!HasChinese(data),"copy "+id);
                f.ExportCurrent(stem+".csv");
                var content=File.ReadAllText(stem+".csv");
                Require(!HasChinese(content)&&content.Length>20,"CSV "+id);
            }
            f.ExportCurrent(stem+".xlsx");
            int pages=0;
            using(var book=ZipFile.OpenRead(stem+".xlsx")){
                foreach(var entry in book.Entries.Where(x=>x.FullName.EndsWith(".xml"))){
                    using(var reader=new StreamReader(entry.Open())){
                        string xml=reader.ReadToEnd();
                        if(HasChinese(xml))Console.WriteLine(id+" untranslated "+Regex.Match(xml,@"[^<>]*[\u3400-\u9fff][^<>]*").Value);
                        Require(!HasChinese(xml),"workbook "+id);
                    }
                }
            }
            if(pdf){
                f.ExportCurrent(stem+".pdf");
                string raw=Encoding.ASCII.GetString(File.ReadAllBytes(stem+".pdf"));
                foreach(Match match in Regex.Matches(raw,"/ThermoLabCaption <FEFF([0-9A-F]+)>")){
                    var hex=match.Groups[1].Value;
                    string caption=Encoding.BigEndianUnicode.GetString(Enumerable.Range(0,hex.Length/2).Select(i=>Convert.ToByte(hex.Substring(i*2,2),16)).ToArray());
                    Require(!HasChinese(caption)&&caption.Length>1,"PDF "+id+" "+caption);
                    pages++;
                }
                Require(pages>0,"PDF captions "+id);
            }
            Console.WriteLine("English export {0}, {1} worksheets, {2} PDF pages, CSV/TSV {3}",id,Files.Sheets(stem+".xlsx").Length,pages,csv);
        }
        static void CheckText(QueryForm f){
            var source=f.pointGrid.Data;
            string original=source.Text();
            Require(original.StartsWith("Property\t")&&original.Contains("Temperature\t"),"point headings and properties");
            var transfer=new DataObject();
            Checks.CopySink=t=>transfer.SetText(t);
            try{
                f.TestCopy();
                Require(transfer.GetText()==original,"copy all EN");
                f.pointGrid.ClearSelection();f.pointGrid[0,0].Selected=true;
                var one=f.pointGrid.GetClipboardContent();
                Require(one!=null&&!HasChinese(one.GetText()),"Ctrl+C EN");
                CheckReport(f,"point",true,true);
                Require(Files.Sheets(Path.Combine(reportDir,"point.xlsx"))[0]=="Properties","tab name");
                f.languageToggle.PerformClick();Wait(f);f.TestCopy();
                Require(transfer.GetText().StartsWith("物性参数\t")&&source.Header[0]=="物性参数","copy ZH");
                f.ExportCurrent(Path.Combine(reportDir,"point-zh.xlsx"));
                Require(Files.Sheets(Path.Combine(reportDir,"point-zh.xlsx"))[0]=="物性数据","Chinese workbook");
                string value=f.values[1].Text;
                f.values[1].Text="-1";f.Calculate(false);
                Require(f.TestStatus.Contains("绝对压力必须大于零"),"calculation message ZH");
                f.languageToggle.PerformClick();Wait(f);
                Require(!HasChinese(f.TestStatus)&&f.TestStatus.Contains("Absolute pressure must be positive"),"calculation message EN "+f.TestStatus);
                f.languageToggle.PerformClick();Wait(f);
                Require(f.TestStatus.Contains("绝对压力必须大于零"),"calculation message restored");
                f.languageToggle.PerformClick();Wait(f);
                f.values[1].Text=value;f.Calculate(false);
                Require(original==f.pointGrid.Data.Text(),"round trip data");
                var native=RefpropNative.Detail(-1,Encoding.ASCII.GetBytes("test warning"));
                Require(Locale.T(native)=="Library warning  REFPROP -1  test warning","preserve diagnostic code and text");
                var batch=QueryForm.Map(new Properties(),new List<string[]>{new[]{"温度","压力","项目"},new[]{"25","101","液相"}},true,0,1,"TP","input");
                var blend=new Sheet("水-自定义  ·  液相");
                blend.KeepPrefix(0,"水-自定义".Length);
                Require(blend.Heading(0)=="水-自定义  ·  Liquid","blend name in phase column");
                string copied=batch.Input.Text();
                Require(copied.StartsWith("温度 [Temperature")&&copied.EndsWith("液相"),"literal input "+copied);
                Console.WriteLine("Copy button (isolated data object), Ctrl+C, imported fields and bilingual calculation errors PASS");
            }finally{Checks.CopySink=null;}
        }
        static void Preview(QueryForm f,int page){
            if(previewDir==null)return;
            // ThermoLab uses a 96-DPI client surface. Preview its 5:4 enlargement
            // separately from the real monitor-DPI test (no Windows setting changes).
            var origin=f.PointToScreen(Point.Empty);
            origin.Offset(-f.Left,-f.Top);
            using(var raw=new Bitmap(f.Width,f.Height))
            using(var output=new Bitmap((f.ClientSize.Width*5+2)/4,(f.ClientSize.Height*5+2)/4)){
                f.DrawToBitmap(raw,new Rectangle(Point.Empty,raw.Size));
                using(var g=Graphics.FromImage(output)){
                    g.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
                    g.PixelOffsetMode=System.Drawing.Drawing2D.PixelOffsetMode.Half;
                    g.DrawImage(raw,new Rectangle(Point.Empty,output.Size),new Rectangle(origin,f.ClientSize),GraphicsUnit.Pixel);
                }
                output.Save(Path.Combine(previewDir,"en-"+f.ClientSize.Width+"-"+page+".png"),System.Drawing.Imaging.ImageFormat.Png);
            }
        }
        internal static void CheckEnglish(string dir,bool equivalent=false){
            Checks.LegacyView=false;
            audit=true;
            try{
                using(var f=new QueryForm{Opacity=0,ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=new Point(24,24)}){
                    f.Show();Wait(f);f.ClientSize=new Size(1280,800);Wait(f);
                    Point a=f.PointToScreen(Point.Empty),b=f.PointToScreen(new Point(1280,800));
                    if(equivalent){
                        Require(GetDpiForWindow(f.Handle)==96,"96 DPI render surface");
                        previewDir=Directory.CreateDirectory(Path.Combine(dir,"equivalent-125")).FullName;
                        Console.WriteLine("125% equivalent preview only, 96 DPI application surface, scale 5:4");
                    }else{
                        Require(LogicalToPhysicalPointForPerMonitorDPI(f.Handle,ref a)&&LogicalToPhysicalPointForPerMonitorDPI(f.Handle,ref b)&&b.X-a.X==1600&&b.Y-a.Y==1000,"125% mapping");
                        Console.WriteLine("125% 1280x800 logical / 1600x1000 physical");
                    }
                    string input=f.values[0].Text;
                    var data=f.pointGrid.Data;
                    f.languageToggle.PerformClick();Wait(f);
                    Require(f.prefs.EnglishUI&&f.settingsTab.Text=="Settings"&&f.languageBox.SelectedIndex==1&&f.values[0].Text==input&&data==f.pointGrid.Data,"live switch");
                    Require(f.pointGrid.Columns[0].HeaderText=="Property","localized table");
                    reportDir=Directory.CreateDirectory(Path.Combine(dir,"language-output")).FullName;
                    CheckText(f);
                    ((Button)f.modeBar.Controls[1]).PerformClick();Wait(f);
                    f.ClientSize=new Size(1140,690);Wait(f);Navigate(f,11);
                    f.SelectDesign(2);Wait(f);
                    f.designRun.PerformClick();Wait(f);
                    ((Button)f.viewStrip.Controls[4]).PerformClick();Wait(f);
                    Require(f.residualGrid.Visible,"initial AHRI fit");
                    foreach(int width in new[]{1280,1160,1040}){
                        f.ClientSize=new Size(width,width==1040?618:width==1160?738:800);
                        CheckResidualWidths(f);
                        f.languageToggle.PerformClick();CheckResidualWidths(f);
                        f.languageToggle.PerformClick();CheckResidualWidths(f);
                    }
                    Checks.Snap(f,"en-ahri-small");
                    f.SelectDesign(0);Wait(f);
                    Walk(f,true);
                    Navigate(f,6);Require(f.mixName.Text=="Blend-01","default blend name");
                    f.mixName.Text="水-自定义";f.languageToggle.PerformClick();Wait(f);
                    Require(f.mixName.Text=="水-自定义"&&f.settingsTab.Text=="系统设置","preserve name");
                    f.languageToggle.PerformClick();Wait(f);Require(f.mixName.Text=="水-自定义","custom name");
                    Navigate(f,11);f.SelectDesign(2);Wait(f);
                    f.designRun.PerformClick();Wait(f);Geometry(f);
                    ((Button)f.viewStrip.Controls[4]).PerformClick();Wait(f);Geometry(f);
                    var fit=f.residualGrid.Data;
                    var sample=f.sampleGrid[2,0].Value;
                    Require(fit!=null&&fit.Rows.Count>=10,"fitted residuals");
                    f.languageToggle.PerformClick();Wait(f);f.languageToggle.PerformClick();Wait(f);
                    Require(fit==f.residualGrid.Data&&Equals(sample,f.sampleGrid[2,0].Value)&&f.residualGrid.Visible,"preserve fitted data");
                    CheckResidualWidths(f);
                    Checks.Snap(f,"en-ahri");
                    CheckReport(f,"ahri",true,true);
                    InspectResults(f);
                    Navigate(f,13);var network=f.network;
                    CheckReport(f,"network",true,true);
                    f.languageToggle.PerformClick();Wait(f);f.languageToggle.PerformClick();Wait(f);
                    Require(network!=null&&network==f.network,"preserve solved network");
                    Geometry(f);
                    f.Close();
                }
                using(var f=new QueryForm{Opacity=0,ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=new Point(24,24)}){
                    f.Show();Wait(f);
                    Require(f.prefs.EnglishUI&&f.settingsTab.Text=="Settings"&&f.languageBox.SelectedIndex==1,"saved English");
                    Navigate(f,14);f.languageBox.SelectedIndex=0;Wait(f);
                    Require(!f.prefs.EnglishUI&&f.settingsTab.Text=="系统设置"&&f.languageToggle.Text=="EN","restore Chinese");
                }
            }finally{
                audit=false;
                File.WriteAllLines(Path.Combine(dir,"english-issues.txt"),issues125.OrderBy(v=>v));
                File.WriteAllLines(Path.Combine(dir,"english-missing.txt"),Locale.Missing.OrderBy(v=>v));
                Console.WriteLine("Grid enter events {0}, scroll events {1}",entered,scrolled);
                Console.WriteLine("Grid states {0}, divider pixels {1}, errors {2}, layout issues {3}, missing {4}",visited.Count,pixels,misses,issues125.Count,Locale.Missing.Count);
            }
            Require(pixels>0&&misses==0&&issues125.Count==0&&Locale.Missing.Count==0,"English display audit");
        }
        internal static void CheckDisplay(string dir){
            using(var probe=new Form{Opacity=0,ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=new Point(30,30)}){
                probe.Show();
                var handle=probe.Handle;
                uint x,y;
                var old=SetThreadDpiAwarenessContext((IntPtr)(-4));
                try{Require(GetDpiForMonitor(MonitorFromWindow(handle,2),0,out x,out y)==0&&x==120&&y==120,"requires actual 125% display");}
                finally{SetThreadDpiAwarenessContext(old);}
                Console.WriteLine("Monitor "+x+"x"+y+" DPI, application window "+GetDpiForWindow(handle)+" DPI");
            }
            audit=true;
            try{RunLayout(dir);}
            finally{
                audit=false;
                File.WriteAllLines(Path.Combine(dir,"dpi125-issues.txt"),issues125.OrderBy(v=>v));
                Console.WriteLine("Actual cell-enter events "+entered+", scroll events "+scrolled);
                Console.WriteLine("Live grid states {0}, divider samples {1}, mismatches {2}, text warnings {3}",visited.Count,pixels,misses,issues125.Count);
            }
            Require(entered>0&&scrolled>0&&pixels>0&&misses==0&&issues125.Count==0,"125% audit");
        }
        internal static void Geometry(QueryForm f){
            if(audit){Application.DoEvents();AuditDisplay(f,f.ClientSize.Width+"-"+f.page);}
            var issues=new List<string>();
            Require(f.header.Height==56&&f.header.Dock==DockStyle.Top,"top bar");
            CheckArrangement(f);
            Disjoint(f,f.ClientSize+" / "+f.page,issues);
            if(Locale.English){foreach(var issue in issues)issues125.Add(issue);return;}
            Require(issues.Count==0,string.Join("\r\n",issues));
        }
        static void Navigate(QueryForm f,int page){
            if(page==14)f.settingsTab.PerformClick();
            else{
                int group=new[]{0,0,2,2,0,5,5,7,7,9,10,11,12,13}[page];
                if(group!=page){f.nav[group].PerformClick();Wait(f);}
                f.nav[page].PerformClick();
            }
            Wait(f);Require(f.page==page,"route "+page);Geometry(f);
        }
        static bool Clean(Preferences p){
            return !(p.EnableAdvanced||p.AdvDerivativesAndVle||p.AdvCycleTopologies||p.AdvComponentsAndBlend||
                p.AdvChargeAndDynamics||p.AdvFlowsheetNetwork||p.AdvSurrogateAndMaps);
        }
        static void MouseEvent(Control control,string name,EventArgs e){
            var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
            control.GetType().GetMethod(name,flags,null,new[]{e.GetType()},null).Invoke(control,new object[]{e});
            Application.DoEvents();
        }
        static void Dividers(Grid grid){
            for(int i=0;i<3;i++){
                if(i==2)grid.FirstDisplayedScrollingRowIndex=5;
                int row=grid.FirstDisplayedScrollingRowIndex+1;
                MouseEvent(grid,"OnCellMouseEnter",new DataGridViewCellEventArgs(i%2,row));
                var rect=grid.GetCellDisplayRectangle(0,row,true);
                using(var bitmap=new Bitmap(grid.Width,grid.Height)){
                    grid.DrawToBitmap(bitmap,grid.ClientRectangle);
                    Require(bitmap.GetPixel(rect.Left+8,rect.Bottom-1).ToArgb()==grid.GridColor.ToArgb()&&
                        bitmap.GetPixel(rect.Right-1,rect.Top+6).ToArgb()==grid.GridColor.ToArgb(),"grid dividers after hover and scroll");
                }
            }
            grid.FirstDisplayedScrollingRowIndex=0;
        }
        static void CheckComponents(QueryForm f,bool enabled){
            var saved=Checks.Modal;bool found=false;
            try{
                Checks.Modal=d=>{
                    if(audit)AuditDisplay(d,"dialog-components");
                    var box=d.Controls.OfType<CheckBox>().Single(b=>b.Text.Contains("Hermite"));
                    found=box.Visible==enabled&&(!enabled||box.Enabled);d.Close();
                };
                f.cycleRight.Controls.OfType<Button>().Single(b=>Locale.Raw(b)=="部件参数及外侧条件").PerformClick();
                Require(found,"UA option in component dialog");
            }finally{Checks.Modal=saved;}
        }
        static void CheckContext(QueryForm f){
            Navigate(f,6);
            Require(f.selector.Text.Contains("R32")&&f.selector.Text.Contains("R125"),"editor caption");
            foreach(string key in new[]{"水","WATER","H2O"}){
                f.mixFilter.Text=key;Wait(f);
                Require(f.ingredients.Items.Cast<Fluid>().Any(x=>x.Code=="WATER"&&x.NormalBoilingC>99&&x.NormalBoilingC<101),"filter "+key);
            }
            Require(f.amounts.DisplayedRowCount(false)==2,"complete recipe rows");
            f.mixFilter.Text="R32";Wait(f);Checks.Snap(f,"v10-recipe");f.mixFilter.Clear();
            var original=f.fluid;
            f.fluid=f.FindFluid("WATER");f.Go(8);Wait(f);Geometry(f);
            Require(f.mode.Items.Count==2&&!f.frac.Visible&&!f.mode.Text.Contains("组成")&&f.phaseGuide.Visible,"water context");
            f.flashPair.SelectedIndex=4;f.flashA.Text="101.325";f.flashB.Text="0.5";f.BuildEquilibrium();Wait(f);Geometry(f);

            Require(f.equilibrium!=null&&f.equilibrium.TwoPhase&&f.phaseTable.Header.Length==5&&!f.phaseGuide.Visible,"pure flash");
            Checks.Snap(f,"v10-water");
            f.fluid=f.FindFluid("R410A");f.Go(8);Wait(f);
            Require(f.mode.Items.Count==5&&f.frac.Visible,"binary VLE");
            f.mode.SelectedIndex=3;f.fluid=f.FindFluid("R407C");f.Go(8);Wait(f);
            Require(f.mode.Items.Count==2&&f.mode.SelectedIndex==0&&f.frac.Visible,"ternary VLE");
            f.fluid=original;f.Go(8);Wait(f);
            f.unitScope.PerformClick();Wait(f);Require(f.page==14,"unit settings shortcut");
            Navigate(f,12);f.SelectDynamics(0);Wait(f);
            var cycle=f.cycle;
            Require(f.ChargePicker.Enabled&&f.selector.Enabled&&f.selector.Text.Contains(cycle.Spec.Code),"charge link");
            foreach(var group in f.chargeSections){group.PerformClick();Wait(f);Geometry(f);group.PerformClick();Wait(f);}
            f.RunDynamics();Wait(f);Geometry(f);
            var plot=f.dynamicsPlot;var values=plot.Lines.Select(l=>l.Points.Last().X).ToArray();
            Require(plot.Categories&&plot.YName==""&&values.Length==8&&values.SequenceEqual(values.OrderByDescending(v=>v)),"charge bars");
            Checks.Snap(f,"v10-charge");
            var previous=Checks.Modal;
            try{
                bool cancelled=false;
                Checks.Modal=d=>{cancelled=true;d.Close();};f.ChargePicker.PerformClick();Wait(f);
                Require(cancelled&&f.DynamicsMode.SelectedIndex==0&&plot.Categories,"cancel picker");
                Checks.Modal=d=>{d.Controls.OfType<TextBox>().First().Text="R32";((Button)d.AcceptButton).PerformClick();};
                f.selector.PerformClick();Wait(f);
                Require(f.DynamicsMode.SelectedIndex==1&&f.selector.Text.Contains("R32")&&cycle==f.cycle&&!plot.Categories,"standalone picker");
                f.DynamicsMode.SelectedIndex=0;Wait(f);
                Require(f.selector.Text.Contains(cycle.Spec.Code),"relink");
            }finally{Checks.Modal=previous;}
            Console.WriteLine("V10 contextual fluid pickers, charge chart, pure/binary/ternary VLE, recipe search PASS");
        }
        static void DefaultMode(QueryForm f){
            Navigate(f,0);
            Require(Clean(f.prefs)&&f.navigation.NavCount==6&&f.navigation.Controls.OfType<ModernButton>().Count(b=>b.TabStyle&&b.Visible)==6&&f.nav.Skip(10).All(x=>!x.Visible),"default nav");
            Require(f.pointGrid.RowCount==20&&f.mode.Items.Count==2&&f.axisX.Items.Count==20,"core properties");
            Navigate(f,9);
            Require(f.cycle!=null&&!f.MapsEnabled&&f.cycleView.Items.Count==10&&!f.cloud.Visible,"default cycle");
        }
        static void Sidebar(QueryForm f,bool snapshot=false){
            var tabs=f.navigation.Controls.OfType<ModernButton>().Where(b=>b.Visible).ToArray();
            Require(f.navigation.Visible&&f.navigation.Left==0&&tabs.Length==f.navigation.NavCount&&
                tabs.All(b=>b.Left==tabs[0].Left)&&tabs.Last()==f.settingsTab&&tabs.Count(b=>b.Active)==1,"left navigation");
            Control active=f.page==14?f.settingsPanel:f.page==9?f.cyclePanel:f.sheetCard;
            int page=f.page,width=active.Width;
            string input=f.values[0].Text;
            f.sidebarToggle.PerformClick();Wait(f);Geometry(f);
            Require(!f.navigation.Visible&&f.sidebarToggle.Visible&&active.Visible&&active.Width>width&&f.page==page,"collapse");
            if(snapshot)Checks.Snap(f,"v10-sidebar-hidden");
            Require(f.TestSidebarShortcut(),"keyboard toggle");
            Wait(f);Geometry(f);
            Require(f.navigation.Visible&&active.Visible&&active.Width==width&&f.page==page&&f.values[0].Text==input,"restore");
        }
        static void InspectResults(QueryForm f){
            f.ClientSize=new Size(1040,618);
            Navigate(f,0);
            var saved=Checks.Modal;
            Checks.Modal=d=>{d.Refresh();Application.DoEvents();AuditDisplay(d,"dialog-"+d.Text);d.Close();};
            try{
                f.selector.PerformClick();
                Navigate(f,2);
                f.batchMulti.Parent.Controls.OfType<Button>().First(b=>Locale.Raw(b)=="范围生成").PerformClick();
                f.batchMulti.Parent.Controls.OfType<Button>().First(b=>Locale.Raw(b)=="输出列").PerformClick();
                f.StartBatch();Wait(f);Geometry(f);
                if(Locale.English)CheckReport(f,"batch",false,true);
                Navigate(f,7);
                f.view.Parent.Controls.OfType<Button>().First(b=>Locale.Raw(b)=="参数设置").PerformClick();
                var data=f.view.Parent.Controls.OfType<Button>().First(b=>Locale.Raw(b)=="查看数据");
                data.PerformClick();Wait(f);Geometry(f);data.PerformClick();
                if(Locale.English)CheckReport(f,"diagram",false,true);
                Navigate(f,8);
                f.fluid=f.FindFluid("R410A");f.Go(8);Wait(f);
                f.flashPair.SelectedIndex=4;f.flashA.Text="101.325";f.flashB.Text="0.5";
                f.BuildEquilibrium();Wait(f);Geometry(f);
                if(Locale.English)CheckReport(f,"flash",false,true);
                f.fluid=f.FindFluid("WATER");f.Go(8);Wait(f);
                Navigate(f,9);
                f.LoadCycle(new CycleSpec());f.BuildCycle();Wait(f);Views(f,f.cycleView);
                if(Locale.English){
                    CheckReport(f,"cycle",true,true);
                    f.languageToggle.PerformClick();Wait(f);
                    f.ExportCurrent(Path.Combine(reportDir,"cycle-zh.xlsx"));
                    Require(Files.Sheets(Path.Combine(reportDir,"cycle-zh.xlsx"))[0]=="1_工况与概览","cycle restored");
                    f.languageToggle.PerformClick();Wait(f);
                }
                Navigate(f,10);f.advKind.SelectedIndex=0;f.AdvancedExample();f.RunAdvanced();Wait(f);
                Require(f.advanced!=null,"IHX solve");Views(f,f.advView);
                if(Locale.English)CheckReport(f,"ihx",true,true);
                Navigate(f,12);
                for(int i=0;i<5;i++){
                    f.SelectDynamics(i);Wait(f);f.RunDynamics();Wait(f);
                    Require(f.dynamicsView.Items.Count>0,"results "+i);Views(f,f.dynamicsView);
                    if(Locale.English){Checks.Snap(f,"en-dynamics-"+i);CheckReport(f,"dynamics-"+i,i==0,false);}
                }
                Navigate(f,13);
                f.networkPanel.Controls.OfType<Button>().First(b=>Locale.Raw(b)=="约束").PerformClick();
                Navigate(f,14);
            }finally{Checks.Modal=saved;}
        }
        static void Walk(QueryForm f,bool full){
            foreach(var size in new[]{new Size(1280,800),new Size(1160,738),new Size(1040,618)}){
                f.ClientSize=size;Wait(f);Require(f.ClientSize==size,"actual size "+f.ClientSize);
                foreach(int page in new[]{0,1,4,2,3,7,8,9,5,6,10,11,12,13,14}){
                    if(!full&&page>=10&&page<14)continue;
                    Navigate(f,page);
                    if(audit&&full&&page==6){
                        Require(f.amounts.DisplayedRowCount(false)>=Math.Min(2,f.amounts.RowCount),"mixture rows "+size);
                        Require(f.ingredients.ClientSize.Height%f.ingredients.ItemHeight==0,"partial ingredient "+size);
                    }
                    if(audit&&full&&Locale.English)Preview(f,page);
                    if(audit&&full&&size.Width==1280)Checks.Snap(f,(Locale.English?"en-":"dpi125-")+page);
                    if(audit&&full&&size.Width==1040)Checks.Snap(f,(Locale.English?"en-small-":"zh-small-")+page);
                    if(!full&&(page==2||page==3||page==7||page==9||page==14))
                        Checks.Snap(f,"layout-"+size.Width+"-"+page);
                    if(page==0||page==2||page==3||page==7||page==9||page==14)Sidebar(f);
                    if(page==7)Views(f,f.view);
                    if(page==8)Views(f,f.mode);
                    if(page==9){Views(f,f.cycleView);Views(f,f.boundaryBox);}
                    if(page==10){Views(f,f.advKind);Views(f,f.advView);}
                    if(page==11)for(int i=0;i<4;i++){
                        f.SelectDesign(i);Wait(f);Geometry(f);Views(f,f.designView);
                        if(i==3)Views(f,f.achpKind);
                    }
                    if(page==12)for(int i=0;i<5;i++){
                        f.SelectDynamics(i);Wait(f);Geometry(f);
                        Views(f,f.DynamicsMode);Views(f,f.dynamicsView);
                    }
                    if(page==13)Views(f,f.networkView);
                    if(page==14){
                        Require(f.settingsScroll.AutoScrollPosition.Y==0,"settings starts at top");
                        f.unitDetails.PerformClick();Wait(f);Geometry(f);
                        OneColumn(f.customUnits.Select(c=>c.Parent.Parent),24,"unit settings");
                        f.unitDetails.PerformClick();Wait(f);Geometry(f);
                    }
                }
                Console.WriteLine("V10 {0} {1} routes and subviews disjoint",size,full?"full":"clean");
            }
        }
        static void Views(QueryForm f,ComboBox box){
            if(box==null||box.Items.Count==0)return;
            int initial=box.SelectedIndex;
            for(int i=0;i<box.Items.Count;i++){box.SelectedIndex=i;Wait(f);Geometry(f);}
            box.SelectedIndex=initial;Wait(f);
        }
        internal static void Run(string dir){
            V9Checks.Baseline("ThermoLab7","baseline.sha256",425);
            V9Checks.Baseline("ThermoLab8","baseline_v8.sha256",420);
            V9Checks.Baseline("ThermoLab9","baseline_prev.sha256",437);
            RunLayout(dir);
        }
        internal static void RunLayout(string dir){
            string path=Preferences.PathName,reference=RefpropNative.ReferenceState;
            bool legacy=Checks.LegacyView;
            try{
                Checks.LegacyView=false;
                Preferences.PathName=Path.Combine(dir,"v10-"+Guid.NewGuid().ToString("N")+".xml");
                using(var f=new QueryForm{Opacity=0,ShowInTaskbar=false}){
                    if(audit){f.StartPosition=FormStartPosition.Manual;f.Location=new Point(24,24);}
                    f.Show();Wait(f);f.ClientSize=new Size(1280,800);Wait(f);
                    Require(Clean(f.prefs)&&f.page==0&&f.navigation.NavCount==6,"fresh settings");
                    if(audit){
                        Point a=f.PointToScreen(Point.Empty),b=f.PointToScreen(new Point(f.ClientSize.Width,f.ClientSize.Height));
                        Require(LogicalToPhysicalPointForPerMonitorDPI(f.Handle,ref a)&&LogicalToPhysicalPointForPerMonitorDPI(f.Handle,ref b),"physical coordinates");
                        Console.WriteLine("Logical "+f.ClientSize+" physical "+(b.X-a.X)+"x"+(b.Y-a.Y));
                        Require(b.X-a.X==1600&&b.Y-a.Y==1000,"125% mapping");
                    }
                    Checks.Snap(f,"v10-clean-point");Dividers(f.pointGrid);
                    foreach(string ext in new[]{"xlsx","csv","pdf"}){
                        var file=Path.Combine(dir,"v10-point."+ext);
                        f.ExportCurrent(file);
                        Require(new FileInfo(file).Length>100,"point export "+ext);
                    }
                    Navigate(f,5);Require(f.historyGuide.Visible&&!f.historyRestore.Enabled&&!f.historyDelete.Enabled&&!f.historyExport.Enabled,"empty history");
                    Checks.Snap(f,"v10-history");
                    Navigate(f,2);Checks.Snap(f,"v10-batch");
                    Require(f.batchGuide.Visible&&f.batchButton.Top==0&&f.batchGrid.Width<f.batchPanel.Width*0.6,"batch preview");
                    Navigate(f,7);Checks.Snap(f,"v10-diagram");
                    int series=f.chart.Lines.Count;f.isoQ.Checked=false;Wait(f);
                    Require(f.chart.Lines.Count<series,"immediate chart update");
                    f.isoQ.Checked=true;Wait(f);
                    Require(f.chart.Lines.Count==series,"restore isolines");
                    DefaultMode(f);CheckComponents(f,false);Checks.Snap(f,"v10-clean-cycle");
                    Require(f.diagnostic.Accent==Palette.OkInk,"initial health "+f.diagnostic.Details);
                    foreach(int width in new[]{1040,1280}){
                        f.ClientSize=new Size(width,width==1040?618:800);Wait(f);
                        var valve=f.circuit.Hits.First(h=>h.Kind==PfdKind.Device&&h.Index==2);
                        f.circuit.Simulate(valve.Center,0);Wait(f);
                        Require(!valve.Box.IntersectsWith(f.circuit.CardBounds)&&f.circuit.CardBounds.Width>300,"valve readout clear");
                        if(width==1280)Require(!f.circuit.Hits.Any(h=>h.Kind!=PfdKind.Pipe&&h.Box.IntersectsWith(f.circuit.CardBounds)),"hover clear of equipment");
                        Checks.Snap(f,"v10-valve-"+width);
                        f.circuit.Simulate(Point.Empty,0);Wait(f);
                    }
                    f.cycleBoxes[4].Text="125";f.BuildCycle();Wait(f);
                    Geometry(f);
                    Require(f.cycleBoxes[4].BackColor==Palette.DangerSoft&&f.diagnostic.Accent==Palette.DangerInk&&f.diagnostic.Issues>0,"alert");
                    f.LoadCycle(new CycleSpec{Low=10});f.BuildCycle();Wait(f);
                    Require(f.cycle!=null&&!f.cycle.Feasible&&f.cycleBoxes[0].BackColor==Palette.DangerSoft&&
                        f.diagnostic.Accent==Palette.DangerInk&&f.diagnostic.Details.Contains("温差交叉"),"pinch crossing");
                    Checks.Snap(f,"v10-clean-alert");
                    f.LoadCycle(new CycleSpec());f.BuildCycle();Wait(f);
                    Require(f.cycleBoxes[0].BackColor==Color.White&&f.cycleBoxes[4].BackColor==Color.White&&f.diagnostic.Accent==Palette.OkInk,"recovery");
                    f.ihxLink.PerformClick();Wait(f);Geometry(f);
                    Require(f.page==10&&f.advKind.SelectedIndex==0&&f.advancedGuide.Visible&&!f.advReport.Enabled&&!f.Allowed(11),"IHX entry");
                    Checks.Snap(f,"v10-ihx");
                    ((Button)f.modeBar.Controls[1]).PerformClick();Wait(f);Require(f.Allowed(11),"header advanced");
                    CheckContext(f);
                    Navigate(f,11);
                    Require(f.selector.Text.Contains("对标")&&!f.designSave.Enabled&&!f.designReport.Enabled&&f.designGuide.Visible,"blend empty");
                    Checks.Snap(f,"v10-blend");
                    f.SelectDesign(1);Wait(f);Geometry(f);Checks.Snap(f,"v10-tube");
                    foreach(var section in f.tubeSections){section.PerformClick();Wait(f);Geometry(f);}
                    foreach(var section in f.tubeSections){section.PerformClick();Wait(f);Geometry(f);}
                    f.designRun.PerformClick();Wait(f);Geometry(f);
                    Require(f.tubeResult!=null&&f.designReport.Enabled&&!f.designGuide.Visible,"tube result");
                    ((Button)f.viewStrip.Controls[5]).PerformClick();Wait(f);
                    Require(f.designView.SelectedIndex==5&&f.designPlot.Lines.Count==1,"tube quality");Checks.Snap(f,"v10-quality");
                    f.SelectDesign(2);Wait(f);Geometry(f);Checks.Snap(f,"v10-ahri");
                    Require(f.sampleGrid.Visible&&f.sampleGrid.RowCount>10&&f.designRun.Enabled&&!f.designReport.Enabled,"map samples");
                    object originalFlow=f.sampleGrid[2,0].Value;
                    f.sampleGrid[2,0].Value="-1";Wait(f);Require(!f.designRun.Enabled,"invalid sample");
                    f.sampleGrid[2,0].Value=originalFlow;Wait(f);Require(f.designRun.Enabled,"valid samples");
                    f.designRun.PerformClick();Wait(f);Geometry(f);
                    ((Button)f.viewStrip.Controls[2]).PerformClick();Wait(f);
                    Require(f.designReport.Enabled&&!f.sampleGrid.Visible&&f.designPlot.YName.Contains("W"),"power view");
                    Checks.Snap(f,"v10-power");
                    ((Button)f.viewStrip.Controls[4]).PerformClick();Wait(f);Geometry(f);
                    Require(f.residualGrid.Visible&&f.residualGrid.RowCount==f.sampleGrid.RowCount-1&&f.CurrentSheet()==f.residualGrid.Data,"residual export");
                    foreach(int width in new[]{1040,1280}){
                        f.ClientSize=new Size(width,width==1040?618:800);Wait(f);Geometry(f);
                        var grid=f.residualGrid;
                        Require(grid.DisplayedColumnCount(false)==8,"residual columns "+width+" client "+grid.ClientSize+" "+string.Join(",",grid.Columns.Cast<DataGridViewColumn>().Select(c=>c.Width+"/"+c.MinimumWidth)));
                        foreach(int column in new[]{4,7})for(int row=0;row<grid.RowCount;row++){
                            int needed=TextRenderer.MeasureText(grid[column,row].Value.ToString(),grid.DefaultCellStyle.Font).Width;
                            Require(needed+2<=grid.Columns[column].Width,"residual exponent "+needed+" in "+grid.Columns[column].Width);
                        }
                    }
                    Checks.Snap(f,"v10-residuals");
                    ((Button)f.viewStrip.Controls[0]).PerformClick();Wait(f);
                    Require(f.sampleGrid.Visible&&!f.designReport.Enabled,"edit samples");
                    f.sampleGrid[2,0].Value="-1";Wait(f);
                    Require(!f.designReport.Enabled&&f.sampleGrid.Visible&&!f.designRun.Enabled,"map input invalidates fit");
                    f.sampleGrid[2,0].Value=originalFlow;Wait(f);
                    for(int i=1;i<f.sampleGrid.RowCount-1;i++){
                        f.sampleGrid[0,i].Value=f.sampleGrid[0,0].Value;f.sampleGrid[1,i].Value=f.sampleGrid[1,0].Value;
                    }
                    Require(!f.designRun.Enabled,"duplicate temperatures are one condition");
                    f.sampleGrid.Parent.Controls.OfType<Panel>().First(c=>c.Visible&&c.Controls.OfType<Button>().Any(b=>Locale.Raw(b)=="示例")).Controls.OfType<Button>().First(b=>Locale.Raw(b)=="示例").PerformClick();
                    Require(f.designRun.Enabled,"reload example");
                    ((Button)f.modeBar.Controls[0]).PerformClick();Wait(f);Require(Clean(f.prefs)&&f.page==0,"header standard");
                    Navigate(f,14);Checks.Snap(f,"v10-settings-default");Sidebar(f,true);
                    ((Button)f.presets.Controls[1]).PerformClick();
                    Require(f.props["P"].Unit=="Pa"&&f.props["T"].Unit=="K","SI");
                    f.customUnits[1].SelectedItem="bar(g)";f.ambientBox.Text="98.1";f.digitsBox.SelectedIndex=12;
                    f.refBox.SelectedItem="IIR";f.switches[8].Toggle();f.switches[9].Toggle();Wait(f);
                    var config=Preferences.Read();
                    Require(config.Precision==15&&config.Atmosphere==98.1&&config.ReferenceState=="IIR"&&!config.ParallelBatch&&!config.AutoHealthCheck&&
                        Math.Abs(f.props["P"].ToDisplay(98.1))<1e-10,"settings controls");
                    f.refBox.SelectedItem="DEF";Navigate(f,2);
                    f.Use(BatchInput.Scan(f.props,"TP",new[]{298.15,348.15,.1,0.0,0.0,0.0}));
                    int workers=0;f.WorkerStarted=id=>Interlocked.Increment(ref workers);
                    f.StartBatch();Wait(f);
                    Require(f.samples.Count>=500&&workers==0&&f.samples.All(v=>v.State!=null),"serial preference");
                    Require(!f.batchGuide.Visible&&f.batchGrid.Width==f.batchPanel.Width,"batch results");
                    Navigate(f,0);f.Calculate(true);Wait(f);
                    Navigate(f,5);Require(!f.historyRestore.Enabled&&f.historyExport.Enabled,"history no selection");
                    f.historyGrid.CurrentCell=f.historyGrid[0,0];Wait(f);Require(f.historyRestore.Enabled,"history selection");
                    f.historySearch.Text="___no_matching_query___";Wait(f);Require(f.historyGuide.Visible&&!f.historyRestore.Enabled&&!f.historyExport.Enabled,"empty filter");
                    f.clearSearch.PerformClick();Wait(f);Require(!f.historyGuide.Visible&&!f.historyRestore.Enabled,"clear filter");
                    Navigate(f,14);f.resetSettings.PerformClick();Wait(f);
                    Walk(f,false);
                    f.switches[1].Toggle();Wait(f);
                    Require(f.prefs.EnableAdvanced&&f.mode.Items.Count==2&&f.navigation.NavCount==6,"independent VLE");
                    f.switches[1].Toggle();f.switches[0].Toggle();Wait(f);
                    Require(f.navigation.NavCount==10&&f.nav.Skip(10).All(b=>b.Visible&&b.Enabled),"expanded navigation");
                    f.switches[3].Toggle();Wait(f);Require(f.navigation.NavCount==9&&!f.nav[11].Visible,"selective lock");
                    f.switches[3].Toggle();f.startBox.SelectedIndex=1;f.densityBox.SelectedIndex=1;Wait(f);
                    var saved=Preferences.Read();
                    Require(saved.EnableAdvanced&&saved.AdvCycleTopologies&&saved.AdvComponentsAndBlend&&saved.AdvChargeAndDynamics&&
                        saved.AdvFlowsheetNetwork&&saved.AdvSurrogateAndMaps&&saved.AdvDerivativesAndVle&&saved.CompactRows&&saved.DefaultStartTab==9,"XML");
                    using(var reopened=new QueryForm{ShowInTaskbar=false,Opacity=0}){
                        if(audit){reopened.StartPosition=FormStartPosition.Manual;reopened.Location=new Point(24,24);}
                        reopened.Show();Wait(reopened);
                        Require(reopened.page==9&&reopened.navigation.NavCount==10&&reopened.cycle!=null,"restart");
                        reopened.Close();
                    }
                    f.ClientSize=new Size(1280,800);Navigate(f,0);
                    Require(f.pointGrid.RowCount==24&&f.pointGrid.Rows[0].Height==29,"derivatives / density");
                    Navigate(f,9);f.boundaryBox.SelectedIndex=2;Wait(f);
                    CheckComponents(f,true);
                    Require(f.MapsEnabled&&f.boundaryBox.SelectedIndex==2&&f.cycleView.Items.Count==11,"UA / maps");
                    f.LoadCycle(new CycleSpec());f.BuildCycle();Wait(f);
                    Navigate(f,13);Require(f.network!=null,"network");
                    Checks.Snap(f,"v10-advanced-unlocked");
                    int initialHeight=f.networkGrid.Height;
                    var grip=f.networkSplitter;
                    MouseEvent(grip,"OnMouseDown",new MouseEventArgs(MouseButtons.Left,1,50,6,0));
                    MouseEvent(grip,"OnMouseMove",new MouseEventArgs(MouseButtons.Left,1,50,-54,0));
                    MouseEvent(grip,"OnMouseUp",new MouseEventArgs(MouseButtons.Left,1,50,6,0));Geometry(f);
                    Require(initialHeight>=180&&f.networkGrid.Height==initialHeight+60,"split drag");
                    MouseEvent(grip,"OnDoubleClick",EventArgs.Empty);
                    Require(initialHeight==f.networkGrid.Height,"split reset");
                    var project=f.CaptureProject();
                    project.AdvCycle.Kind=Topology.Flash;project.AdvCycle.MidFactor=1.025;
                    project.Cycle.Fast=true;project.Network.Fast=true;
                    string projectFile=Path.Combine(dir,"v10-hidden.tlab");project.Save(projectFile);
                    f.prefs.AdvFlowsheetNetwork=false;f.RefreshFeatures();Wait(f);
                    Require(f.page==0&&!f.nav[13].Visible,"dismiss active advanced page");
                    f.prefs.AdvFlowsheetNetwork=true;f.RefreshFeatures();
                    Walk(f,true);
                    if(audit)InspectResults(f);
                    f.resetSettings.PerformClick();Wait(f);
                    Require(Clean(Preferences.Read())&&f.prefs.ReferenceState=="DEF"&&!f.prefs.CompactRows&&f.prefs.DefaultStartTab==0,"restore defaults");
                    f.LoadCycle(new CycleSpec());f.BuildCycle();Wait(f);
                    DefaultMode(f);
                    f.RestoreProject(LabProject.Open(projectFile));Wait(f);
                    var retained=f.CaptureProject();
                    Require(retained.AdvCycle.Kind==Topology.Flash&&retained.AdvCycle.MidFactor==1.025&&retained.Network.Fast&&retained.Cycle.Fast,"hidden options");
                    Require(f.CaptureProject().Network.Streams.Length==project.Network.Streams.Length&&Clean(f.prefs)&&f.diagnostic.Details.Contains("高级模块数据"),"project retention");
                    f.Close();
                }
            }finally{Checks.LegacyView=legacy;Preferences.PathName=path;RefpropNative.ReferenceState=reference;}
        }
    }
}
