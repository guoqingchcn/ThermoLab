using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using System.Security;

namespace RefpropQuery
{
    internal sealed partial class QueryForm
    {
        Panel plots;
        Button plotExport,plotImage;
        internal Plot plot;
        internal ComboBox axisX,axisY,axisR;
        void InitPlot()
        {
            plots=Ui.Put(batchPanel,new Panel(),0,42,947,510,Ui.All);
            var options=props.Cast<object>().ToArray();
            Ui.L(plots,"横轴",0,2,42);axisX=Ui.C(plots,42,1,153,options);
            Ui.L(plots,"左轴",210,2,42);axisY=Ui.C(plots,254,1,153,options);
            Ui.L(plots,"右轴",421,2,42);axisR=Ui.C(plots,465,1,153,new object[]{"关闭"}.Concat(options).ToArray());
            axisX.SelectedItem=props.FirstOrDefault(p=>p.Key==prefs.CurveX)??props["T"];
            axisY.SelectedItem=props.FirstOrDefault(p=>p.Key==prefs.CurveY)??props["D"];
            if(props.Any(p=>p.Key==prefs.CurveY2))axisR.SelectedItem=props[prefs.CurveY2];
            var style=Ui.B(plots,"样式",633,0,83,StyleDialog);
            Ui.B(plots,"复位",727,0,83,()=>plot.Reset());
            foreach(Control c in plots.Controls){c.Top+=470;c.Anchor=LowerLeft;}
            plot=Ui.Put(plots,new Plot(),0,0,947,458,Ui.All);
            if(prefs.Colors!=null&&prefs.Colors.Length==plot.Colors.Length)plot.Colors=prefs.Colors.Select(i=>Color.FromArgb(i)).ToArray();
            plot.Dash=prefs.Dash;plot.Dots=prefs.Dots;plot.Thick=prefs.Thick;plot.TypeSize=prefs.TypeSize;
            Locale.Tip(tips,style,"滚轮缩放，拖动平移，双击复位，悬停读数。");
            var b=Ui.B(tools,"查看数据",527,0,83,()=>Go(2));b.Anchor=Ui.Right;
            plotExport=b=Ui.B(tools,"导出绘图数据",617,0,121,delegate{Export(PlotData());});b.Anchor=Ui.Right;
            plotImage=b=Ui.B(tools,"保存图像",745,0,98,delegate{
                if(plot.Lines.Count==0)throw new Exception("当前没有可绘制的数据。");
                using(var d=new SaveFileDialog{Filter=Locale.T("高分辨率 PNG|*.png|矢量 SVG|*.svg|PDF 文档|*.pdf"),FileName="ThermoLab_"+prefs.CurveY}){
                    if(d.ShowDialog(this)==DialogResult.OK){plot.Save(d.FileName);Status("图像已保存  "+d.FileName);}
                }
            },true); b.Anchor=Ui.Right;
            foreach(var c in new[]{axisX,axisY,axisR})c.SelectedIndexChanged+=delegate{
                if(updating)return;
                prefs.CurveX=((Property)axisX.SelectedItem).Key;prefs.CurveY=((Property)axisY.SelectedItem).Key;
                prefs.CurveY2=axisR.SelectedIndex==0?"":((Property)axisR.SelectedItem).Key;DrawPlot();Save();
            };
        }
        void StyleDialog()
        {
            using(var f=Ui.Dialog("曲线样式",516,243))
            {
                Ui.L(f,"颜色",20,20,73);
                Color[] colors=(Color[])plot.Colors.Clone();
                for(int i=0;i<colors.Length;i++){
                    int ix=i;
                    var b=Ui.B(f,"",95+49*i,18,39,delegate{});
                    b.BackColor=colors[i];b.Click+=delegate{using(var d=new ColorDialog{Color=colors[ix]})
                        if(d.ShowDialog(f)==DialogResult.OK)colors[ix]=b.BackColor=d.Color;};
                }
                Ui.L(f,"线型",20,76,70);var dash=Ui.C(f,95,75,167,"左实线 / 右虚线","实线","虚线","点划线");dash.SelectedIndex=plot.Dash;
                Ui.L(f,"字号",288,75,65);var size=Ui.Put(f,new NumericUpDown{Minimum=10,Maximum=20,Value=plot.TypeSize},349,75,115,30);
                var dots=Ui.Put(f,new CheckBox{Text="显示数据点",Checked=plot.Dots},20,128,160,30);
                var bold=Ui.Put(f,new CheckBox{Text="加粗曲线",Checked=plot.Thick},202,128,160,30);
                Ui.B(f,"应用",346,183,140,delegate{
                    plot.Colors=colors;plot.Dash=dash.SelectedIndex;plot.TypeSize=(int)size.Value;plot.Dots=dots.Checked;plot.Thick=bold.Checked;DrawPlot();Save();f.Close();
                },true);f.ShowDialog(this);
            }
        }
        internal Sheet PlotData()
        {
            var fields=new[]{axisX.SelectedItem as Property,axisY.SelectedItem as Property,axisR.SelectedItem as Property}.Where(p=>p!=null).Distinct().ToArray();
            var table=new Sheet(new[]{"工质"}.Concat(fields.Select(p=>p.Title)).Concat(new[]{"计算信息"}).ToArray());
            foreach(var r in samples)table.Add(new object[]{r.Fluid.Code}.Concat(fields.Select(p=>(object)p.Value(r.State))).Concat(new object[]{r.Note}).ToArray());
            return table;
        }
        internal void DrawPlot()
        {
            var x=(Property)axisX.SelectedItem;var y=(Property)axisY.SelectedItem;var secondary=axisR.SelectedItem as Property;
            plot.Lines.Clear();
            plot.XName=x.Title;plot.YName=y.Title;plot.RName=secondary==null?"":secondary.Title;
            int index=0;
            foreach(var seq in samples.GroupBy(v=>v.Fluid))
            {
                int rowCount=0;
                foreach(var run in seq.GroupBy(s=>batch.BlockSize==0?0:rowCount++/batch.BlockSize))
                {
                string label=seq.Key.Code;
                if(batch.BlockSize!=0){
                    Property q=props[batch.Pair[1]];
                    label+="  "+Format(q.ToDisplay(run.First().B))+" "+q.Unit;
                }
                foreach(var p in new[]{y,secondary}.Where(t=>t!=null))
                {
                    var line=new Curve { Title=label+"  "+p.Symbol, Right=p==secondary&&p!=y,
                        Color=plot.Colors[index%plot.Colors.Length] };
                    bool gap=false;
                    foreach(var s in run)
                    {
                        double a=x.Value(s.State),b=p.Value(s.State);
                        if(!Number.Valid(a)||!Number.Valid(b)){gap=true;continue;}
                        line.Points.Add(new XY{X=a,Y=b,Break=gap});gap=false;
                    }
                    if(line.Points.Count>0)plot.Lines.Add(line);
                    index++;
                    if(p==secondary)break;
                }
                }
            }
            if(secondary==y)plot.RName="";
            plot.Reset();UpdateAvailability();
            if(page==3&&samples.Count>0&&plot.Lines.Count==0)Status("当前坐标轴没有可用数据，请更换物性参数或查看计算信息。",true);
        }
    }

    internal struct XY {public double X,Y;public bool Break;public string Note,Label;public int LabelSide;}
    internal class Curve
    {
        public string Title;public Color Color;public bool Right;
        public string Legend;
        public float Width;
        public int Pattern=-1;
        public bool Marked,Arrows,SingleArrow;
        public List<XY> Points=new List<XY>();
    }
    internal class Scale
    {
        public double Min,Max;
        public double Span {get{return Max-Min;}}
        public void Fit(IEnumerable<double> seq)
        {
            Min=double.MaxValue;Max=double.MinValue;
            foreach(double v in seq){Min=Math.Min(Min,v);Max=Math.Max(Max,v);}
            if(Min>Max){Min=0;Max=1;}
            double pad=Max==Min?Math.Max(.001,Math.Abs(Min)*.05):Span*.04;
            Min-=pad;Max+=pad;
        }
        public IEnumerable<double> Ticks(int count)
        {
            double raw=Span/count;
            double power=Math.Pow(10,Math.Floor(Math.Log10(raw)));
            double step=power*new double[]{1,2,2.5,5,10}.FirstOrDefault(t=>t>=raw/power);
            if(!Number.Valid(step)||step<=0)yield break;
            double first=Math.Ceiling(Min/step);
            for(int i=0;i<=count+1;i++){
                double value=(first+i)*step;
                if(value>Max)break;
                yield return value;
            }
        }
        public double Ratio(double value){return (value-Min)/Span;}
        public double Value(double ratio){return Min+ratio*Span;}
        public void Shift(double f){var d=f*Span;Min+=d;Max+=d;}
        public void Zoom(double relative,double factor)
        {
            double center=Value(relative);
            double a=center+(Min-center)*factor,b=center+(Max-center)*factor;
            if(b-a>Math.Abs(center)*1e-12 && Number.Valid(b-a)){Min=a;Max=b;}
        }
    }

    internal class Plot : Control
    {
        public readonly List<Curve> Lines=new List<Curve>();
        public Color[] Colors={Ui.Teal,Color.FromArgb(216,100,39),Color.FromArgb(49,97,183),Color.FromArgb(151,73,160),
            Color.FromArgb(148,124,21),Color.FromArgb(47,146,169),Color.FromArgb(199,61,98),Color.FromArgb(97,125,54)};
        public string XName="",YName="",RName="",Caption="";
        public string Empty="生成范围或导入数据后，点击「开始计算」绘制曲线";
        public bool LogY;
        public bool Crosshair {get;set;}
        internal void ZoomAt(double x,double y,double factor,Keys keys){
            if((keys&Keys.Control)==0)X.Zoom(x,factor);
            if((keys&Keys.Shift)==0){Y.Zoom(y,factor);R.Zoom(y,factor);}
            Invalidate();
        }
        Point? pointer;
        public Action<double,double> PickPoint;
        double DisplayY(double value){return LogY?Math.Pow(10,value):value;}
        public int Dash,TypeSize=12;
        public bool Dots=true,Thick;
        internal string[] Ternary;
        internal bool Categories;
        void RenderTriangle(Canvas c,int w,int h,int header){
            const float altitude=.8660254f;
            float side=Math.Min(w-230,(h-header-52)/altitude);
            frame=new RectangleF((w-130-side)*.5f,header+25,side,side*altitude);
            X.Min=Y.Min=0;X.Max=1;Y.Max=altitude;
            Func<double,double,double,PointF> project=(a,b,d)=>{
                var pt=TernaryProjector.Project(a,b,d);
                return Pixel(new XY{X=pt.X,Y=pt.Y},false);
            };
            for(int i=0;i<10;i++){
                double u=i*.1,v=1-u;
                var start=new[]{project(u,v,0),project(v,u,0),project(v,0,u)};
                var end=new[]{project(u,0,v),project(0,u,v),project(0,v,u)};
                for(int j=0;j<3;j++)c.Line(i==0?Ui.Teal:Ui.Line,start[j].X,start[j].Y,end[j].X,end[j].Y,i==0?2:1);
            }
            c.Text(Ternary[0],frame.Left,frame.Bottom+13,Ui.Ink,1);
            c.Text(Ternary[1],frame.Right,frame.Bottom+13,Ui.Ink,1);
            c.Text(Ternary[2],frame.Left+side/2,frame.Top-13,Ui.Ink,1);
            float x=w-138,y=header+(h-header)/2-32;
            c.Text("摩尔分数 · 每格 10%",x-6,y,Ui.Muted);
            foreach(var line in Lines){
                y+=27;c.Dot(line.Color,x,y);c.Text(line.Title,x+12,y,Ui.Ink);
                foreach(var point in line.Points){
                    var pos=Pixel(point,false);
                    c.Dot(line.Color,pos.X,pos.Y,line==Lines[0]?2f:3.5f);
                }
            }
        }
        internal Scale X=new Scale(),Y=new Scale(),R=new Scale();
        RectangleF frame;
        Point? drag;
        ToolTip tip=new ToolTip{InitialDelay=0,ReshowDelay=0,AutoPopDelay=10000};
        public Plot()
        {
            DoubleBuffered=ResizeRedraw=true;BackColor=Color.White;Cursor=Cursors.Cross;
            MouseDoubleClick+=delegate{Reset();};
            MouseDown+=(s,e)=>{
                if(!Categories&&Ternary==null&&e.Button==MouseButtons.Left){drag=e.Location;Capture=true;Focus();}
                if(e.Button==MouseButtons.Right&&Lines.Count>0&&frame.Contains(e.Location)&&PickPoint!=null)
                    PickPoint(X.Value((e.X-frame.Left)/frame.Width),DisplayY(Y.Value((frame.Bottom-e.Y)/frame.Height)));
            };
            MouseUp+=delegate{drag=null;Capture=false;};
            MouseCaptureChanged+=delegate{if(!Capture)drag=null;};
            MouseWheel+=(s,e)=>{
                if(Categories||Ternary!=null||!frame.Contains(e.Location))return;
                double a=(e.X-frame.Left)/frame.Width,b=(frame.Bottom-e.Y)/frame.Height,k=e.Delta>0 ? 0.8:1.25;
                ZoomAt(a,b,k,ModifierKeys);
            };
            MouseMove+=MovePointer;
            MouseLeave+=delegate{pointer=null;if(Readout!=null)Readout("");Invalidate();};
            KeyDown+=(s,e)=>{if(PickPoint==null&&e.KeyCode==Keys.C&&e.Modifiers==Keys.None){Crosshair=!Crosshair;Invalidate();}};
        }
        protected override void Dispose(bool dispose){if(dispose)tip.Dispose();base.Dispose(dispose);}
        public void Reset(){
            X.Fit(Lines.SelectMany(l=>l.Points).Select(t=>t.X));
            Y.Fit(Lines.Where(l=>!l.Right).SelectMany(l=>l.Points).Select(t=>t.Y));
            if(Lines.Any(l=>l.Points.Any(pt=>pt.LabelSide==4))){
                X.Min=0;X.Max+=X.Span*.65;
                Y.Min=Math.Floor(Y.Min)+.25;Y.Max=Math.Ceiling(Y.Max)-.25;
            }
            R.Fit(Lines.Where(l=>l.Right).SelectMany(l=>l.Points).Select(t=>t.Y));
            Invalidate();
        }
        PointF Pixel(XY v,bool right)
        {
            return new PointF(frame.Left+(float)X.Ratio(v.X)*frame.Width,frame.Bottom-(float)(right?R:Y).Ratio(v.Y)*frame.Height);
        }
        internal Action<string> Readout;
        void MovePointer(object s,MouseEventArgs e)
        {
            if(frame.Width<1 || frame.Height<1)return;
            if(Categories){
                var bar=Lines.FirstOrDefault(l=>Math.Abs(Pixel(l.Points.Last(),false).Y-e.Y)<9);
                string note=bar==null?"":bar.Title+"    "+Number.Show(bar.Points.Last().X,7)+" g";
                if(note!=tip.GetToolTip(this))Locale.Tip(tip,this,note);
                return;
            }
            if(Crosshair){pointer=e.Location;Invalidate();}
            if(drag.HasValue){
                X.Shift((drag.Value.X-e.X)/frame.Width);double d=(e.Y-drag.Value.Y)/frame.Height;Y.Shift(d);R.Shift(d);
                drag=e.Location;Invalidate();return;
            }
            string t="";double dist=225;
            foreach(var l in Lines)foreach(var v in l.Points)
            {
                var p=Pixel(v,l.Right);double dx=p.X-e.X,dy=p.Y-e.Y;
                if(dx*dx+dy*dy<dist){dist=dx*dx+dy*dy;t=Readout!=null&&v.Note!=null?l.Title+"    "+v.Note:l.Title+"\r\n"+XName+"    "+Number.Show(v.X,9)+"\r\n"+(l.Right?RName:YName)+"    "+Number.Show(DisplayY(v.Y),9)+(v.Note==null?"":"\r\n"+v.Note);}
            }
            if(Readout!=null)Readout(t);else if(tip.GetToolTip(this)!=t)Locale.Tip(tip,this,t);
        }
        protected override void OnPaint(PaintEventArgs e){base.OnPaint(e);Render(e.Graphics,null);
            if(!Categories&&Crosshair&&pointer.HasValue&&frame.Contains(pointer.Value)&&Lines.Count>0){
                var p=pointer.Value;
                using(var c=new Canvas(e.Graphics,null,TypeSize)){
                    c.Line(Ui.Muted,frame.Left,p.Y,frame.Right,p.Y,1,1);
                    c.Line(Ui.Muted,p.X,frame.Top,p.X,frame.Bottom,1,1);
                    string label=Number.Show(X.Value((p.X-frame.Left)/frame.Width),7)+"   /   "+
                        Number.Show(DisplayY(Y.Value((frame.Bottom-p.Y)/frame.Height)),7);
                    float w=c.Measure(label)+14,x=Math.Max(frame.Left,frame.Right-w);
                    e.Graphics.FillRectangle(Brushes.Teal,x,frame.Top,w,TypeSize+12);
                    c.Text(label,x+6,frame.Top+TypeSize/2+6,Color.White);
                }
            }
        }
        static string F(double n){return n.ToString("0.###",Number.Inv);}
        internal void Render(Graphics g,StringBuilder svg,int header=0)
        {
            int w=ClientSize.Width,h=ClientSize.Height+header;
            if(w<250||h<135)return;
            g.SmoothingMode=SmoothingMode.AntiAlias;g.Clear(Color.White);
            using(var c=new Canvas(g,svg,TypeSize)){
                if(Lines.Count==0){c.Text(Empty,w/2,h/2,Ui.Muted,1);return;}
                if(header>0)c.Text(Caption,w/2,header/2,Ui.Ink,1);
                if(Ternary!=null){RenderTriangle(c,w,h,header);return;}
                if(Categories){RenderMassBars(c,w,h,header);return;}
                int pos=16,top=15+header;
                foreach(var l in Lines.GroupBy(v=>v.Legend??v.Title).Select(v=>v.First())){
                    string name=l.Legend??l.Title;
                    int len=(int)c.Measure(name)+57;
                    if(pos+len>w){top+=TypeSize+7;pos=16;}
                    if(top>header+(h-header)/4){c.Text("…",pos,top,Ui.Muted);break;}
                    c.Line(l.Color,pos,top,pos+24,top,2,Style(l));c.Text(name,pos+31,top,Ui.Ink);pos+=len;
                }
                top+=TypeSize+16;
                c.Text(YName,6,top,Ui.Muted);
                if(RName!="")c.Text(RName,w-6,top,Ui.Muted,2);
                float side=TypeSize*7.5f;
                frame=new RectangleF(side,top+22,w-side-(RName==""?54:side),Math.Max(35,h-top-82));
                int n=Math.Max(2,Math.Min(6,(int)frame.Height/(TypeSize+17)));
                foreach(double tick in VerticalTicks(n+1)){
                    float py=frame.Bottom-(float)Y.Ratio(tick)*frame.Height;
                    c.Line(Ui.Line,frame.Left,py,frame.Right,py);
                    c.Text(Number.Show(DisplayY(tick),7),frame.Left-9,py,Ui.Muted,2);
                }
                if(RName!="")foreach(double tick in R.Ticks(n+1)){
                    float py=frame.Bottom-(float)R.Ratio(tick)*frame.Height;
                    c.Line(Ui.Muted,frame.Right-4,py,frame.Right+2,py);
                    c.Text(Number.Show(tick,7),frame.Right+9,py,Ui.Muted);
                }
                int nx=Math.Max(2,Math.Min(9,(int)frame.Width/(TypeSize*7)));
                foreach(double tick in X.Ticks(nx+1)){
                    float px=frame.Left+frame.Width*(float)X.Ratio(tick);
                    c.Line(Ui.Line,px,frame.Top,px,frame.Bottom);
                    c.Text(Number.Show(tick,7),px,frame.Bottom+16,Ui.Muted,1);
                }
                c.Text(XName,w/2,h-14,Ui.Ink,1);
                var save=g.Save();g.SetClip(frame);
                if(svg!=null)svg.Append("<clipPath id='clip'><rect x='"+F(frame.X)+"' y='"+F(frame.Y)+"' width='"+F(frame.Width)+"' height='"+F(frame.Height)+"'/></clipPath><g clip-path='url(#clip)'>");
                foreach(var l in Lines){
                    PointF? prev=null;
                    int pi=-1;
                    foreach(var pt in l.Points){
                        pi++;
                        var p=Pixel(pt,l.Right);
                        if(prev.HasValue&&!pt.Break){
                            var q=prev.Value;
                            c.Line(l.Color,q.X,q.Y,p.X,p.Y,l.Width>0?l.Width:(Thick?3.5f:2),Style(l));
                            if(l.Arrows&&(!l.SingleArrow||pi==l.Points.Count/2)){
                                double a=Math.Atan2(p.Y-q.Y,p.X-q.X);
                                float mx=(p.X+q.X)/2,my=(p.Y+q.Y)/2;
                                foreach(double offset in new[]{-.51,.51})
                                    c.Line(l.Color,mx,my,mx-(float)Math.Cos(a+offset)*9,my-(float)Math.Sin(a+offset)*9,2);
                            }
                        }
                        if(l.Marked||Dots&&l.Points.Count<=250||l.Points.Count==1||l.SingleArrow&&pi==0)c.Dot(l.Color,p.X,p.Y);
                        prev=p;
                    }
                }
                var placed=new List<RectangleF>();
                foreach(var l in Lines.OrderByDescending(a=>a.Marked))foreach(var v in l.Points.Where(a=>a.Label!=null)){
                    var p=Pixel(v,l.Right);
                    if(!frame.Contains(p))continue;
                    float width=c.Measure(v.Label)+3,height=TypeSize+(v.LabelSide==4?1:5);
                    foreach(int sideIndex in new[]{v.LabelSide,0,1,2,3}.Distinct()){
                        float left=sideIndex==4?p.X+9:sideIndex<2?p.X+4:p.X-width-4;
                        float topY=p.Y+(sideIndex==4?0:sideIndex%2==0?-11:11);
                        var area=new RectangleF(left,topY-height/2,width,height);
                        if(!frame.Contains(area)||placed.Any(a=>a.IntersectsWith(area)))continue;
                        placed.Add(area);
                        c.Text(v.Label,left+1,topY,Color.White);c.Text(v.Label,left,topY,l.Color);
                        break;
                    }
                }
                g.Restore(save);if(svg!=null)svg.Append("</g>");
            }
        }
        void RenderMassBars(Canvas c,int w,int h,int header){
            int top=header+5;
            if(h-header>245){c.Text(Lines[0].Legend,10,top+13,Ui.Muted);top+=31;}
            float left=Math.Max(78,Lines.Max(l=>c.Measure(l.Title))+18);
            frame=new RectangleF(left,top,w-left-104,h-top-48);
            float step=frame.Height/Lines.Count;
            X.Min=0;X.Max=Math.Max(1,Lines.Max(l=>l.Points.Last().X)*1.04);
            Y.Min=.5;Y.Max=Lines.Count+.5;
            foreach(double tick in X.Ticks(6)){
                float x=frame.Left+(float)X.Ratio(tick)*frame.Width;
                c.Line(Ui.Line,x,frame.Top,x,frame.Bottom);
                c.Text(Number.Show(tick,5),x,frame.Bottom+12,Ui.Muted,1);
            }
            foreach(var line in Lines){
                var value=line.Points.Last();var end=Pixel(value,false);
                c.Text(line.Title,frame.Left-10,end.Y,Ui.Ink,2);
                if(value.X>0)c.Line(line.Color,frame.Left,end.Y,end.X,end.Y,Math.Min(16,step*.48f));
                c.Text(Number.Show(value.X,5)+" g",end.X+9,end.Y,Ui.Teal);
            }
            c.Text(XName,w/2,h-11,Ui.Ink,1);
        }
        IEnumerable<double> VerticalTicks(int n){
            if(!LogY||Y.Span<.7)return Y.Ticks(n);
            var ticks=new List<double>();
            if(Y.Min < -300||Y.Max>300)return Y.Ticks(n);
            double[] marks=Y.Span>n*.57?new[]{1.0}:Y.Span>n*.26?new[]{1.0,3.0}:new[]{1.0,2.0,5.0};
            for(int i=(int)Math.Floor(Y.Min);i<=Y.Max;i+=Math.Max(1,(int)Math.Ceiling(Y.Span/(n+1))))
                foreach(double m in marks){double t=i+Math.Log10(m);if(t>=Y.Min&&t<=Y.Max)ticks.Add(t);}
            return ticks;
        }
        int Style(Curve l){return l.Pattern>=0?l.Pattern:Dash==0?(l.Right?1:0):Dash-1;}

        internal class Canvas : IDisposable
        {
            Graphics g;StringBuilder svg;Font font;
            public Canvas(Graphics g,StringBuilder svg,int size){this.g=g;this.svg=svg;font=new Font("Microsoft YaHei UI",size,GraphicsUnit.Pixel);}
            static string Hex(Color c){return "#"+(c.ToArgb()&0xffffff).ToString("X6",Number.Inv);}
            public float Measure(string text){return g.MeasureString(Locale.T(text),font).Width;}
            public void Text(string text,float x,float y,Color col,int align=0)
            {
                text=Locale.T(text);x-=Measure(text)*align/2;
                using(var b=new SolidBrush(col))g.DrawString(text,font,b,x,y-font.GetHeight(g)/2);
                if(svg!=null)svg.Append("<text x='"+F(x)+"' y='"+F(y+font.Size*.35)+"' font-size='"+F(font.Size)+"' fill='"+Hex(col)+"'>"+SecurityElement.Escape(text)+"</text>");
            }
            public void Line(Color col,float a,float b,float c,float d,float weight=1,int style=0)
            {
                using(var pen=new Pen(col,weight)){
                    pen.DashStyle=style==1?DashStyle.Dash:style==2?DashStyle.DashDot:DashStyle.Solid;
                    g.DrawLine(pen,a,b,c,d);
                }
                if(svg!=null)svg.Append("<line x1='"+F(a)+"' y1='"+F(b)+"' x2='"+F(c)+"' y2='"+F(d)+"' stroke='"+Hex(col)+"' stroke-width='"+F(weight)+"' "+(style==0?"":style==1?"stroke-dasharray='6 3'":"stroke-dasharray='6 3 2 3'")+"/>");
            }
            public void Dot(Color color,float x,float y,float radius=3)
            {
                using(var b=new SolidBrush(color))g.FillEllipse(b,x-radius,y-radius,2*radius,2*radius);
                if(svg!=null)svg.Append("<circle cx='"+F(x)+"' cy='"+F(y)+"' r='"+F(radius)+"' fill='"+Hex(color)+"'/>");
            }
            public void Dispose(){font.Dispose();}
        }
        public void Save(string path)
        {
            string ext=Path.GetExtension(path).ToLowerInvariant();
            int scale=3,header=Caption==""?0:TypeSize+20;
            using(var img=new Bitmap(Width*scale,(Height+header)*scale)){
                var svg=ext==".svg"?new StringBuilder("<svg xmlns='http://www.w3.org/2000/svg' font-family='Microsoft YaHei UI,sans-serif' viewBox='0 0 "+Width+" "+(Height+header)+"'><rect width='100%' height='100%' fill='white'/>"):null;
                var oldFrame=frame;
                try{using(var g=Graphics.FromImage(img)){g.ScaleTransform(scale,scale);Render(g,svg,header);}}
                finally{frame=oldFrame;}
                if(svg!=null)File.WriteAllText(path,svg.Append("</svg>").ToString(),new UTF8Encoding(false));
                else if(ext==".pdf")Pdf(img,path);
                else img.Save(path,ImageFormat.Png);
            }
        }
        // Embed a high-resolution rendering so CJK glyphs also work on machines without the UI font.
        internal static void Pdf(Bitmap img,string path)
        {
            using(var data=new MemoryStream())
            using(var file=File.Create(path)){
                img.Save(data,ImageFormat.Jpeg);
                var offsets=new List<long>();
                Action<string> write=text=>{var bytes=Encoding.ASCII.GetBytes(text);file.Write(bytes,0,bytes.Length);};
                Action<string> obj=text=>{offsets.Add(file.Position);write(offsets.Count+" 0 obj\n"+text+"\n");};
                string size=F(img.Width/4.0)+" "+F(img.Height/4.0);
                write("%PDF-1.4\n");
                obj("<< /Type /Catalog /Pages 2 0 R >>\nendobj");
                obj("<< /Type /Pages /Count 1 /Kids [3 0 R] >>\nendobj");
                obj("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 "+size+"] /Resources << /XObject << /Im 4 0 R >> >> /Contents 5 0 R >>\nendobj");
                obj("<< /Type /XObject /Subtype /Image /Width "+img.Width+" /Height "+img.Height+" /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length "+data.Length+" >>\nstream");
                data.WriteTo(file);write("\nendstream\nendobj\n");
                string content="q "+F(img.Width/4.0)+" 0 0 "+F(img.Height/4.0)+" 0 0 cm /Im Do Q\n";
                obj("<< /Length "+content.Length+" >>\nstream\n"+content+"endstream\nendobj");
                long xref=file.Position;
                write("xref\n0 6\n0000000000 65535 f \n");
                foreach(long off in offsets)write(off.ToString("D10",Number.Inv)+" 00000 n \n");
                write("trailer\n<< /Size 6 /Root 1 0 R >>\nstartxref\n"+xref+"\n%%EOF\n");
            }
        }
    }
}



