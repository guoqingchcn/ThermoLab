using System;
using System.Collections.Generic;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.IO;
using System.Threading.Tasks;
using System.Threading;

namespace RefpropQuery
{
    internal class BatchInput
    {
        public string Pair, Name;
        public int I,J;
        public int BlockSize;
        public bool Generated;
        public Sheet Input;
        public double Fx,Fy,Ox,Oy;
        public string SourceA,SourceB;
        public BatchInput(Properties props,string pair,string name)
        {
            Pair=pair;Name=name;I=0;J=1;
            SetUnits(props[pair[0]],props[pair[1]]);
            Input=new Sheet("输入 "+SourceA,"输入 "+SourceB);
        }
        public void SetUnits(Property x,Property y){
            Fx=x.Factor;Fy=y.Factor;Ox=x.Offset;Oy=y.Offset;
            SourceA=InputTitle(x);SourceB=InputTitle(y);
        }
        static string InputTitle(Property p)
        {
            return p.Title+(p.Unit.EndsWith("(g)")?" 大气压 "+Number.Show(p.Ambient)+" kPa":"");
        }
        public Sample Make(Fluid fluid,object[] row)
        {
            var r=new Sample{Fluid=fluid};
            double a,b;
            if(row.Length<=I||!Number.Try(Sheet.Str(row[I]),out a))r.Error=SourceA+" 输入无效";
            else if(row.Length<=J||!Number.Try(Sheet.Str(row[J]),out b))r.Error=SourceB+" 输入无效";
            else {r.A=(a-Ox)/Fx;r.B=(b-Oy)/Fy;}
            return r;
        }
        public static double[] Range(double a,double b,double step)
        {
            if(a==b)return new[]{a};
            double count=(b-a)/step;
            if(!Number.Valid(count)||count<0)throw new Exception("步长不能为零，方向须与起止值一致。");
            if(count>=100000)throw new Exception("单次范围请控制在 10 万行以内。");
            return Enumerable.Range(0,1+(int)Math.Floor(count+1e-9)).Select(i=>a+i*step).ToArray();
        }
        public static BatchInput Scan(Properties props,string pair,double[] v)
        {
            var a=Range(v[0],v[1],v[2]);var b=Range(v[3],v[4],v[5]);
            if((long)a.Length*b.Length>100000)throw new Exception("请增大步长，单次范围最多生成 10 万行。");
            var result=new BatchInput(props,pair,"范围生成");
            if(a.Length>1 && b.Length>1)result.BlockSize=a.Length;
            foreach(double y in b)foreach(double x in a)result.Input.Add(x,y);
            return result;
        }
    }

    internal sealed partial class QueryForm
    {
        internal BatchInput batch;
        internal Grid batchGrid;
        internal CheckBox batchMulti;
        internal List<Sample> samples=new List<Sample>();
        internal List<Property> outputs;
        internal bool busy;
        internal Action<int> WorkerStarted {get;set;}
        CancellationTokenSource cancel;
        internal Button batchButton;
        Button chooseMany;
        internal GuidePanel batchGuide;
        Panel tools,results;
        Control[] tableActions,plotActions;
        Button[] batchActions;
        Label failureKey,warningKey;
        Label summary;
        double[] lastScan={293.15,363.15,5,101.325,101.325,10};
        string lastPair="TP";
        BatchInput FromLastScan()
        {
            double[] v=lastScan.Select((value,i)=>{
                var p=props[lastPair[i/3]];
                return i%3==2?value*p.Factor:p.ToDisplay(value);
            }).ToArray();
            var data=BatchInput.Scan(props,lastPair,v);data.Generated=true;return data;
        }
        void InitBatch()
        {
            batchPanel=PagePanel();
            tools=Ui.Put(batchPanel,new Panel(),104,0,843,34,Ui.Wide);
            Ui.B(tools,"范围生成",0,0,82,RangeDialog);
            Ui.B(tools,"导入 Excel",90,0,94,ImportFile);
            Ui.B(tools,"粘贴数据",192,0,82,()=>MapDialog(null,Files.Delimited(Clipboard.GetText())));
            batchMulti=Toggle(tools,"多工质",288,1,69,false);
            chooseMany=Ui.B(tools,"选择工质",363,0,106,ChooseGroup);
            batchButton=Ui.B(batchPanel,"开始计算",0,0,94,StartBatch,true,33);
            Ui.Put(tools,new Panel{BackColor=Palette.InputBorder},280,6,1,21);
            summary=Ui.L(batchPanel,"",0,553,589,41,9.5f,true,Ui.Ink);summary.Anchor=LowerLeft|AnchorStyles.Right;
            batchMulti.Checked=prefs.Multi;
            batchMulti.CheckedChanged+=delegate{GroupInfo();InvalidateBatch();};
            results=Ui.Put(batchPanel,new Panel(),0,42,947,510,Ui.All);
            batchGrid=Ui.Put(results,new Grid{Digits=prefs.Precision},0,0,947,510,Ui.All);
            batchGuide=Ui.Put(results,new GuidePanel(),470,0,477,510);
            results.Resize+=delegate{LayoutBatchPreview();};
            int first=tools.Controls.Count;
            Ui.B(tools,"输出列",477,0,68,OutputDialog);
            Ui.B(tools,"绘制曲线",566,0,77,()=>Go(3));
            Ui.Put(tools,new Panel{BackColor=Palette.InputBorder},555,6,1,21);
            failureKey=Ui.L(batchPanel,"● 失败",593,559,61,33,8.8f,false,Palette.DangerInk);
            warningKey=Ui.L(batchPanel,"● 警告",659,559,61,33,8.8f,false,Palette.WarnInk);
            failureKey.Anchor=warningKey.Anchor=LowerRight;
            failureKey.TextAlign=warningKey.TextAlign=ContentAlignment.MiddleCenter;
            Locale.Tip(tips,failureKey,"红色行表示计算失败。");
            Locale.Tip(tips,warningKey,"黄色行表示计算结果含警告。");
            batchActions=Actions(batchPanel,batchGrid,559);
            foreach(var button in batchActions)button.Anchor=LowerRight;
            tableActions=tools.Controls.Cast<Control>().Skip(first).Concat(batchActions).ToArray();
            outputs=props.Where(p=>prefs.Columns==""||prefs.Columns.Split(',').Contains(p.Key)).ToList();
            if(outputs.Count==0)outputs=props.ToList();
            if(prefs.Scan!=null && prefs.Scan.Length==6 && Ui.Pairs.Contains(prefs.ScanPair)){
                lastPair=prefs.ScanPair;lastScan=(double[])prefs.Scan.Clone();
            }
            batch=FromLastScan();
            first=tools.Controls.Count;
            InitPlot();
            plotActions=tools.Controls.Cast<Control>().Skip(first).ToArray();
            GroupInfo();RenderBatch();
        }
        void LayoutBatchPreview()
        {
            bool preview=samples.Count==0;
            int width=preview?results.Width*(batch.Input.Header.Length>2?58:48)/100:results.Width;
            batchGrid.SetBounds(0,0,width,results.Height);
            batchGuide.Visible=preview;
            if(preview)batchGuide.SetBounds(width+14,0,results.Width-width-14,results.Height);
        }
        void GroupInfo()
        {
            chooseMany.Enabled=batchMulti.Checked;
            chooseMany.Text="对比工质  ("+group.Count+")";
            if(page==2||page==3){FormatFluid();}
        }
        void BatchPage()
        {
            results.Visible=page==2;plots.Visible=page==3;
            foreach(var c in tableActions)c.Visible=page==2;
            foreach(var c in plotActions)c.Visible=page==3;
            GroupInfo();RenderBatch();AcceptButton=batchButton;
        }
        internal void InvalidateBatch()
        {
            samples.Clear();RenderBatch();
        }
        internal void Use(BatchInput data)
        {
            if(data.Input.Rows.Count==0)throw new Exception("没有可计算的数据行。");
            batch=data;InvalidateBatch();
        }
        internal void StartBatch()
        {
            if(busy){CancelBatch();return;}
            if(batch==null)return;
            var fluids=batchMulti.Checked?group:new List<Fluid>{fluid};
            int total=checked(fluids.Count*batch.Input.Rows.Count);
            if(total>200000)throw new Exception("一次最多计算 20 万个状态点，请分批运行。");
            cancel=new CancellationTokenSource();
            var token=cancel.Token;
            busy=true;
            header.Enabled=pills.Enabled=tools.Enabled=selector.Enabled=star.Enabled=navigation.Enabled=results.Enabled=plots.Enabled=false;
            batchButton.Text="取消计算";
            var input=batch;
            Status("正在计算  0 / "+total);
            Task.Factory.StartNew(delegate{
                var done=new List<Sample>();
                var timer=System.Diagnostics.Stopwatch.StartNew();
                foreach(var f in fluids)
                    foreach(var row in input.Input.Rows)
                    {
                        if(token.IsCancellationRequested)return done;
                        done.Add(input.Make(f,row));
                    }
                try{
                    ParallelWorkerPool.Run(done,input.Pair,token,n=>{
                        if(timer.ElapsedMilliseconds>150||n==total){
                            BeginInvoke(new Action(()=>Status("正在计算   "+n+" / "+total)));timer.Restart();
                        }
                    },WorkerStarted,prefs.ParallelBatch);
                }catch(OperationCanceledException){if(!token.IsCancellationRequested)throw;}
                return done;
            },CancellationToken.None,TaskCreationOptions.None,TaskScheduler.Default).ContinueWith(t=>BeginInvoke(new Action(delegate{
                try{
                header.Enabled=pills.Enabled=tools.Enabled=selector.Enabled=star.Enabled=navigation.Enabled=results.Enabled=plots.Enabled=true;
                batchButton.Text="开始计算";cancel.Dispose();cancel=null;
                if(t.IsFaulted){Console.Error.WriteLine(t.Exception);Status(t.Exception.GetBaseException().Message,true);return;}
                if(token.IsCancellationRequested){Status("已取消计算，保留原有数据。");return;}
                samples=t.Result;
                RenderBatch();
                if(input.Generated)Remember("范围",input.Pair,lastScan[0],lastScan[3]);else Save();
                }catch(Exception e){Console.Error.WriteLine(e);Status(e.Message,true);}
                finally{busy=false;FormatFluid();UpdateAvailability();if(closeAfterWork)Close();}
            })));
        }
        void CancelBatch(){if(cancel!=null){cancel.Cancel();if(page<6)batchButton.Text="正在停止…";}}
        protected override bool ProcessCmdKey(ref Message msg,Keys keyData)
        {
            if(keyData==(Keys.Control|Keys.Shift|Keys.S)){
                if(sidebarToggle.Enabled)sidebarToggle.PerformClick();
                return true;
            }
            if(!busy&&page==13&&networkView.SelectedIndex==0&&DesignerKey(keyData))return true;
            if(!busy&&(page==2||page==3)&&keyData==(Keys.Control|Keys.V)){
                try{MapDialog(null,Files.Delimited(Clipboard.GetText()));}
                catch(Exception e){Status(e.Message,true);}
                return true;
            }
            return base.ProcessCmdKey(ref msg,keyData);
        }
        internal Sheet BatchTable()
        {
            if(samples.Count==0)return batch.Input;
            var head=new[]{"工质","相态","计算信息"}.Concat(batch.Input.Header).Concat(outputs.Select(p=>p.Title)).ToArray();
            var sheet=new Sheet(head);
            sheet.CopyLiterals(batch.Input,3);
            sheet.KeepValues(0);
            int index=0;
            foreach(var s in samples){
                var row=new object[head.Length];
                row[0]=s.Fluid.Code;row[1]=s.State==null?"失败":s.State.Phase;row[2]=s.Note;
                var raw=batch.Input.Rows[index++%batch.Input.Rows.Count];raw.CopyTo(row,3);
                int i=3+batch.Input.Header.Length;
                foreach(var prop in outputs)row[i++]=prop.Value(s.State);
                sheet.Add(row);
            }
            return sheet;
        }
        internal void RenderBatch()
        {
            if(batch==null)return;
            int failed=samples.Count(v=>v.Error!=null),warnings=samples.Count(v=>v.State!=null&&v.State.Warnings.Count>0);
            string source=batch.Name+" · "+batch.Pair+"   "+Files.Col(batch.I)+" → "+batch.SourceA+"   "+Files.Col(batch.J)+" → "+batch.SourceB;
            string subject=batchMulti.Checked?group.Count+" 种工质":fluid.Code;
            summary.Text=source+"   ·   "+batch.Input.Rows.Count+" 行   "+subject;
            Locale.Tip(tips,summary,source+"   "+(batchMulti.Checked?Codes():fluid.Code));
            if(page==2||page==3){
                if(samples.Count==0)Status("已载入输入数据，点击“开始计算”。更改输出单位不会改变已导入的工况。");
                else Status("已完成 "+samples.Count+" 个状态点    ·    成功 "+(samples.Count-failed)+"    失败 "+failed+"    警告 "+warnings+"    ·    原始输入列随结果一并导出。",failed+warnings>0);
            }
            if(page==3){DrawPlot();return;}
            if(page!=2 && !updating)return;
            LayoutBatchPreview();
            if(samples.Count==0){
                if(batch.Input.Header.Length<=3)batchGrid.Bind(batch.Input,Enumerable.Repeat(-1,batch.Input.Header.Length).ToArray());
                else batchGrid.Bind(batch.Input);
                batchGuide.ShowGuide("待计算   ·   "+batch.Input.Rows.Count+" 行输入",
                    "已载入"+batch.Name+"。核对左侧工况与输入单位，可通过「输出列」选择所需物性。\r\n计算完成后，结果表将在此展开。",
                    "点击左上角「开始计算」或按 Enter。完成后可绘制曲线或导出表格。");
            }else batchGrid.Bind(BatchTable());
            UpdateAvailability();
            if(samples.Count!=0)
            {
                batchGrid.Columns[0].Width=105;batchGrid.Columns[1].Width=111;
                batchGrid.Columns[2].Width=failed+warnings>0?265:100;
                batchGrid.Columns[1].Frozen=true;
                for(int i=3+batch.Input.Header.Length;i<batchGrid.ColumnCount;i++)batchGrid.Numeric(i);
                for(int i=0;i<samples.Count;i++)
                    if(samples[i].Note!="")batchGrid.Rows[i].DefaultCellStyle.BackColor=samples[i].Error==null?Palette.WarnSoft:Palette.DangerSoft;
            }
        }

        void RangeDialog()
        {
            using(var f=Ui.Dialog("生成工况范围",722,372))
            {
                Ui.L(f,"输入组合",20,21,87);
                var code=Ui.C(f,113,21,201,Ui.PairLabels);
                code.SelectedIndex=Array.IndexOf(Ui.Pairs,lastPair);
                Ui.L(f,"固定某个参数时，将其起点和终点设为相同值。",327,20,382);
                Ui.L(f,"参数",20,73,187);Ui.L(f,"起点",225,73,125);Ui.L(f,"终点",384,73,125);Ui.L(f,"步长",544,73,130);
                var input=new TextBox[6];
                var fields=new Label[2];
                for(int i=0;i<2;i++){
                    fields[i]=Ui.L(f,"",20,106+55*i,198,31,10,true,Ui.Ink);
                    for(int j=0;j<3;j++)input[3*i+j]=Ui.T(f,"",225+j*160,107+55*i,145);
                }
                Action fill=delegate{
                    string ab=Ui.Pairs[code.SelectedIndex];
                    for(int i=0;i<2;i++){
                        var p=props[ab[i]];fields[i].Text=p.Title;
                        double[] v=ab==lastPair?lastScan.Skip(3*i).Take(3).ToArray():
                            p.Key=="T"?new double[]{293.15,363.15,5}:p.Key=="P"?new double[]{101.325,101.325,10}:
                            p.Key=="Q"?new double[]{0,0,.1}:p.Key=="H"?new double[]{100,500,20}:new double[]{1,5,.25};
                        for(int j=0;j<3;j++)input[3*i+j].Text=Number.Show(j==2?v[j]*p.Factor:p.ToDisplay(v[j]));
                    }
                };
                fill();code.SelectedIndexChanged+=delegate{fill();};
                Ui.L(f,"两项都变化时，生成所有组合。递减请使用负步长，最多生成 10 万行。\r\n绘制连续曲线时，建议固定一项，例如等压改变温度。",20,211,676,55);
                f.AcceptButton=Ui.B(f,"生成并预览",530,299,163,delegate{
                    string ab=Ui.Pairs[code.SelectedIndex];
                    double[] v=input.Select(x=>Number.Parse(x.Text,"范围")).ToArray();
                    var data=BatchInput.Scan(props,ab,v);
                    lastPair=ab;
                    for(int i=0;i<6;i++){
                        var p=props[ab[i/3]];lastScan[i]=i%3==2?v[i]/p.Factor:p.ToBase(v[i]);
                    }
                    data.Generated=true;Use(data);Save();f.DialogResult=DialogResult.OK;
                },true,38);
                f.ShowDialog(this);
            }
        }
        void OutputDialog()
        {
            using(var f=Ui.Dialog("选择批量输出列",388,544))
            {
                var checks=new List<CheckBox>();
                var list=Ui.Put(f,new Panel{AutoScroll=true},20,16,348,442);
                foreach(var p in VisibleProperties)
                    checks.Add(Toggle(list,p.Title,2,checks.Count*34,318,outputs.Contains(p)));
                Ui.B(f,"全选",22,475,88,delegate{foreach(var c in checks)c.Checked=true;});
                Ui.B(f,"清空",119,475,88,delegate{foreach(var c in checks)c.Checked=false;});
                Ui.B(f,"确定",248,475,120,delegate{
                    var chosen=VisibleProperties.Where((p,i)=>checks[i].Checked).ToList();
                    if(chosen.Count==0)throw new Exception("请至少选择一列。");
                    outputs=chosen; prefs.Columns=string.Join(",",outputs.Select(p=>p.Key));RenderBatch();Save();f.Close();
                },true);
                f.ShowDialog(this);
            }
        }

        void ImportFile()
        {
            using(var open=new OpenFileDialog{Filter=Locale.T("工作簿或数据表|*.xlsx;*.csv;*.tsv;*.txt|Excel 工作簿|*.xlsx|文本表格|*.csv;*.tsv;*.txt")})
                if(open.ShowDialog(this)==DialogResult.OK)MapDialog(open.FileName,null);
        }
        internal static BatchInput Map(Properties props,List<string[]> rows,bool header,int a,int b,string pair,string name)
        {
            if(a<0||b<0||a==b)throw new Exception("请选择两个不同的输入列。");
            if(rows.Count<=(header?1:0))throw new Exception("没有可计算的数据行。");
            var data=new BatchInput(props,pair,name){I=a,J=b};
            int n=rows.Max(r=>r.Length);
            if(a>=n||b>=n)throw new Exception("输入列超出数据范围。");
            data.Input=new Sheet(Enumerable.Range(0,n).Select(j=>header&&j<rows[0].Length&&rows[0][j]!=""?rows[0][j]:"列 "+Files.Col(j)).ToArray());
            for(int j=0;j<n;j++)data.Input.KeepValues(j,header&&j<rows[0].Length?rows[0][j].Length:0);
            data.Input.Header[a]+=" ["+data.SourceA+"]";
            data.Input.Header[b]+=" ["+data.SourceB+"]";
            foreach(string[] row in rows.Skip(header?1:0)){
                var raw=new object[n];
                for(int j=0;j<row.Length;j++){
                    double v;
                    raw[j]=(j==a||j==b)&&Number.Try(row[j],out v)&&Number.Show(v,15)==row[j]?(object)v:row[j];
                }
                data.Input.Add(raw);
            }
            return data;
        }
        internal void MapDialog(string path,List<string[]> pasted)
        {
            using(var f=Ui.Dialog("导入数据与列映射",848,542))
            {
                bool book=path!=null&&path.EndsWith(".xlsx",StringComparison.OrdinalIgnoreCase);
                Ui.L(f,"工作表",20,19,74);
                var tabs=Ui.C(f,96,19,220,book?Files.Sheets(path):new[]{path==null?"剪贴板":Path.GetFileName(path)});
                if(tabs.Items.Count==0)throw new Exception("工作簿中没有可用的工作表。");
                tabs.Enabled=book;
                if(path!=null)tabs.Name="UserNames";
                var header=Ui.Put(f,new CheckBox{Text="首行为标题",Checked=true},336,18,145,28);
                var code=Ui.C(f,582,19,240,Ui.PairLabels);
                code.SelectedIndex=pair.SelectedIndex;
                var cols=new ComboBox[2];var u=new ComboBox[2];var lab=new Label[2];
                for(int i=0;i<2;i++){
                    int x=19+410*i;
                    lab[i]=Ui.L(f,"",x,70,79,28,9.5f,true,Ui.Ink);
                    cols[i]=Ui.C(f,x+80,70,190);u[i]=Ui.C(f,x+276,70,115);
                }
                var preview=Ui.Put(f,new Grid(),20,122,804,277);
                var info=Ui.L(f,"",18,406,810,42);
                List<string[]> rows=null;
                Action fields=delegate{
                    for(int i=0;i<2;i++){
                        var p=props[Ui.Pairs[code.SelectedIndex][i]];
                        lab[i].Text=p.Name;u[i].Items.Clear();u[i].Items.AddRange(p.Options);u[i].SelectedIndex=p.Index;
                    }
                };
                Action render=delegate{
                    if(rows==null||rows.Count==0)return;
                    int n=rows.Max(r=>r.Length);
                    var names=Enumerable.Range(0,n).Select(i=>Files.Col(i)+(header.Checked&&i<rows[0].Length?"  "+rows[0][i]:"")).ToArray();
                    var d=new Sheet(names);
                    foreach(var row in rows.Skip(header.Checked?1:0).Take(25))d.Add(row);
                    preview.Bind(d);
                    for(int i=0;i<2;i++){cols[i].Items.Clear();cols[i].Items.AddRange(names);if(n>i)cols[i].SelectedIndex=i;}
                    info.Text="共 "+(rows.Count-(header.Checked?1:0))+" 行，预览前 25 行。请核对输入列和单位。公式使用已保存的计算值，原始列按值保留。";
                };
                Action load=delegate{
                    rows=null;preview.Bind(null);
                    var data=pasted??Files.Import(path,Locale.Option(tabs));
                    if(data.Count==0||data.Max(r=>r.Length)<2)throw new Exception("请提供至少两列数据。");
                    rows=data;double v;
                    header.Checked=!rows[0].Any(t=>Number.Try(t,out v));
                    render();
                };
                fields();load();
                tabs.SelectedIndexChanged+=delegate{try{load();}catch(Exception ex){info.Text=ex.Message;}};
                header.CheckedChanged+=delegate{render();};code.SelectedIndexChanged+=delegate{fields();};
                Ui.B(f,"确认导入",672,476,153,delegate{
                    if(rows==null)throw new Exception("请先选择有数据的工作表。");
                    var p=new Properties();p.Set(props.Encode(),prefs.Atmosphere);
                    string ab=Ui.Pairs[code.SelectedIndex];
                    for(int i=0;i<2;i++)p[ab[i]].Index=u[i].SelectedIndex;
                    Use(Map(p,rows,header.Checked,cols[0].SelectedIndex,cols[1].SelectedIndex,ab,Locale.Option(tabs)));
                    f.Close();
                },true,37);
                f.ShowDialog(this);
            }
        }
    }
}


