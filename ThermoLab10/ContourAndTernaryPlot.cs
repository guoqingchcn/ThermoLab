using System;
using System.Linq;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace RefpropQuery
{
    internal static class TernaryProjector
    {
        // Unit triangle with A at bottom left, B at bottom right and C above.
        const double Altitude=.86602540378443865;
        public static PointF Project(double a,double b,double c){
            double sum=a+b+c;
            if(!(a>=0&&b>=0&&c>=0&&sum>0&&Number.Valid(sum)))throw new ArgumentOutOfRangeException("composition");
            return new PointF((float)((b+.5*c)/sum),(float)(Altitude*c/sum));
        }
        public static double[] Inverse(PointF p){
            double c=p.Y/Altitude,b=p.X-.5*c,a=1-b-c;
            if(!(a>=-1e-7&&b>=-1e-7&&c>=-1e-7))throw new ArgumentOutOfRangeException("p");
            double[] v={Math.Max(0,a),Math.Max(0,b),Math.Max(0,c)};
            double sum=v.Sum();return v.Select(x=>x/sum).ToArray();
        }
        public static void Draw(Graphics g,RectangleF box,string a,string b,string c,int divisions=10){
            if(divisions<2)throw new ArgumentOutOfRangeException("divisions");
            float w=Math.Min(box.Width,(float)(box.Height/Altitude));
            float x=box.Left+(box.Width-w)/2,y=box.Top+(box.Height+(float)Altitude*w)/2;
            PointF[] corners={new PointF(x,y),new PointF(x+w,y),new PointF(x+w/2,y-(float)Altitude*w)};
            string[] names={a,b,c};
            using(var font=new Font("Microsoft YaHei UI",12,GraphicsUnit.Pixel))
            using(var pen=new Pen(Ui.Line))
            using(var center=new StringFormat{Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center}){
                for(int i=0;i<3;i++){
                    var u=corners[i];var v=corners[(i+1)%3];var t=corners[(i+2)%3];
                    for(int j=1;j<divisions;j++){
                        float f=(float)j/divisions;
                        var start=new PointF(u.X*f+v.X*(1-f),u.Y*f+v.Y*(1-f));
                        g.DrawLine(pen,start,new PointF(u.X*f+t.X*(1-f),u.Y*f+t.Y*(1-f)));
                        g.DrawString(Number.Show(f,3),font,Brushes.DimGray,start.X+(i==0?0:i==1?17:-17),start.Y+(i==0?12:0),center);
                    }
                    g.DrawString(names[i],font,Brushes.Teal,u.X,u.Y+(i==2?-17:22),center);
                }
                g.DrawPolygon(Pens.Teal,corners);
            }
        }
    }

    internal sealed class ContourPlot:Control
    {
        double[,] z;
        bool[,] mask;
        int nx,ny;
        double min,max,x0,x1,y0,y1;
        string title;
        public string XName="蒸发露点 (°C)",YName="冷凝泡点 (°C)";
        readonly ToolTip tip=new ToolTip{InitialDelay=0,ReshowDelay=0};
        readonly List<Segment> lines=new List<Segment>();
        struct Segment {public PointF A,B;public double Level;}
        public int SegmentCount{get{return lines.Count;}}
        static readonly Color[] colors={Color.FromArgb(68,1,84),Color.FromArgb(59,82,139),Color.FromArgb(33,145,140),
            Color.FromArgb(94,201,98),Color.FromArgb(253,231,37)};
        public ContourPlot(){
            DoubleBuffered=ResizeRedraw=true;BackColor=Color.White;Cursor=Cursors.Cross;
            MouseMove+=(s,e)=>{
                var r=Frame(Width,Height);
                if(z==null||!r.Contains(e.Location)){Locale.Tip(tip,this,"");return;}
                double a=(e.X-r.Left)/r.Width,b=(r.Bottom-e.Y)/r.Height;
                double v=Interpolate(a,b);
                string text=XName+"  "+Number.Show(x0+(x1-x0)*a,5)+"    "+YName+"  "+Number.Show(y0+(y1-y0)*b,5)+"\r\n"+
                    title+"  "+Number.Show(v,6)+(Blocked(a,b)?"    禁区":"");
                if(tip.GetToolTip(this)!=text)Locale.Tip(tip,this,text);
            };
        }
        protected override void Dispose(bool disposing){if(disposing)tip.Dispose();base.Dispose(disposing);}
        public void SetData(double[,] values,double xmin,double xmax,double ymin,double ymax,string name,bool[,] forbidden=null){
            int n=values.GetLength(0),m=values.GetLength(1);
            if(n<2||m<2||!(xmin<xmax&&ymin<ymax)||forbidden!=null&&(forbidden.GetLength(0)!=n||forbidden.GetLength(1)!=m))
                throw new ArgumentException("网格或边界不匹配。");
            var data=values.Cast<double>().Where(Number.Valid).ToArray();
            if(data.Length==0)throw new ArgumentException("没有有效网格数据。");
            nx=n-1;ny=m-1;min=data.Min();max=data.Max();
            if(max-min<1e-10*Math.Max(1,Math.Abs(min))){max+=.5;min-=.5;}
            z=values;mask=forbidden;x0=xmin;x1=xmax;y0=ymin;y1=ymax;title=name;
            lines.Clear();
            for(int k=1;k<10;k++)March(min+(max-min)*k/10);
            Invalidate();
        }
        bool Blocked(double a,double b){
            int i=(int)Math.Round(nx*a),j=(int)Math.Round(ny*b);
            return !Number.Valid(z[i,j])||mask!=null&&mask[i,j];
        }
        // Arguments are fractions of the two axis ranges.
        internal double Interpolate(double a,double b){
            if(!(a>=0&&a<=1&&b>=0&&b<=1))throw new ArgumentOutOfRangeException();
            a*=nx;b*=ny;
            int i=Math.Min(nx-1,(int)a),j=Math.Min(ny-1,(int)b);
            a-=i;b-=j;
            return ((1-a)*z[i,j]+a*z[i+1,j])*(1-b)+((1-a)*z[i,j+1]+a*z[i+1,j+1])*b;
        }
        void March(double level){
            int[] dx={0,1,1,0},dy={0,0,1,1};
            var v=new double[4];var hit=new PointF[4];
            for(int i=0;i<nx;i++)for(int j=0;j<ny;j++){
                for(int k=0;k<4;k++)v[k]=z[i+dx[k],j+dy[k]]-level;
                if(v.Any(t=>!Number.Valid(t)))continue;
                int count=0;
                for(int k=0;k<4;k++){
                    int l=(k+1)%4;
                    if((v[k]>=0)==(v[l]>=0))continue;
                    double f=v[k]/(v[k]-v[l]);
                    hit[count++]=new PointF((float)((i+dx[k]+f*(dx[l]-dx[k]))/nx),(float)((j+dy[k]+f*(dy[l]-dy[k]))/ny));
                }
                // Asymptotic decider for the two possible saddle connections.
                if(count==4&&v[0]*v[2]<v[1]*v[3]){var tmp=hit[1];hit[1]=hit[3];hit[3]=tmp;}
                for(int k=0;k<count;k+=2)if(hit[k]!=hit[k+1])lines.Add(new Segment{A=hit[k],B=hit[k+1],Level=level});
            }
        }
        Color Shade(double value){
            if(!Number.Valid(value))return Color.Gainsboro;
            double t=Math.Max(0,Math.Min(1,(value-min)/(max-min)))*4;
            int i=Math.Min(3,(int)t);t-=i;var a=colors[i];var b=colors[i+1];
            return Color.FromArgb((int)(a.R+(b.R-a.R)*t),(int)(a.G+(b.G-a.G)*t),(int)(a.B+(b.B-a.B)*t));
        }
        static string F(double n){return n.ToString("0.###",Number.Inv);}
        static string Hex(Color c){return "#"+(c.ToArgb()&0xffffff).ToString("X6",Number.Inv);}
        static RectangleF Frame(int w,int h){return new RectangleF(54,39,w-160,h-99);}
        static void Rect(StringBuilder s,RectangleF r,string fill){
            if(s!=null)s.Append("<rect x='"+F(r.X)+"' y='"+F(r.Y)+"' width='"+F(r.Width)+"' height='"+F(r.Height)+"' fill='"+fill+"'/>");
        }
        void Fill(Graphics g,RectangleF r,StringBuilder svg){
            int w=(int)r.Width,h=(int)r.Height;
            if(svg==null){
                using(var img=new Bitmap(w,h,PixelFormat.Format32bppArgb)){
                    int[] pixels=new int[w*h];
                    for(int j=0;j<h;j++)for(int i=0;i<w;i++)
                        pixels[j*w+i]=Shade(Interpolate((i+.5)/w,1-(j+.5)/h)).ToArgb();
                    var map=img.LockBits(new Rectangle(0,0,w,h),ImageLockMode.WriteOnly,img.PixelFormat);
                    try{Marshal.Copy(pixels,0,map.Scan0,pixels.Length);}finally{img.UnlockBits(map);}
                    g.DrawImage(img,r);
                }
            }else{
                svg.Append("<defs><pattern id='ban' patternUnits='userSpaceOnUse' width='8' height='8'><path d='M0 8 L8 0' stroke='#752632' stroke-width='1.5'/></pattern></defs>");
                // Horizontal gradient strips encode the field with vector primitives.
                for(int j=0;j<h;j++){
                    string id="g"+j.ToString(Number.Inv);
                    svg.Append("<linearGradient id='"+id+"'>");
                    for(int i=0;i<=nx*2;i++){
                        double x=(double)i/(nx*2);
                        svg.Append("<stop offset='"+F(100*x)+"%' stop-color='"+Hex(Shade(Interpolate(x,1-(j+.5)/h)))+"'/>");
                    }
                    svg.Append("</linearGradient>");
                    Rect(svg,new RectangleF(r.Left,r.Top+j,w,1.1f),"url(#"+id+")");
                }
            }
        }
        void Draw(Graphics g,int w,int h,StringBuilder svg){
            g.Clear(Color.White);
            if(z==null||w<300||h<175)return;
            var r=Frame(w,h);Fill(g,r,svg);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            using(var c=new Plot.Canvas(g,svg,13))
            using(var hatch=new HatchBrush(HatchStyle.ForwardDiagonal,Color.FromArgb(195,81,23,41),Color.FromArgb(54,255,255,255))){
                c.Text(YName,r.Left,18,Ui.Muted);
                c.Text(title,r.Right,18,Ui.Ink,2);
                c.Text(XName,r.Left+r.Width/2,h-16,Ui.Ink,1);
                for(int k=0;k<=5;k++){
                    float f=k/5f;
                    c.Text(Number.Show(x0+(x1-x0)*f,4),r.Left+f*r.Width,r.Bottom+16,Ui.Ink,1);
                    c.Text(Number.Show(y0+(y1-y0)*f,4),r.Left-7,r.Bottom-f*r.Height,Ui.Ink,2);
                    c.Text(Number.Show(min+(max-min)*f,4),r.Right+47,r.Bottom-f*r.Height,Ui.Ink);
                }
                for(int j=0;j<128;j++){
                    var bar=new RectangleF(r.Right+22,r.Top+j*r.Height/128,17,r.Height/128+1);
                    var color=Shade(max-(max-min)*j/127);
                    using(var brush=new SolidBrush(color))g.FillRectangle(brush,bar);
                    Rect(svg,bar,Hex(color));
                }
                var labels=new List<RectangleF>();
                foreach(var group in lines.GroupBy(s=>s.Level)){
                    string text=Number.Show(group.Key,4);float width=c.Measure(text)+8;
                    RectangleF label=RectangleF.Empty;
                    foreach(var s in group){
                        float a=r.Left+r.Width*s.A.X,b=r.Bottom-r.Height*s.A.Y,d=r.Left+r.Width*s.B.X,e=r.Bottom-r.Height*s.B.Y;
                        c.Line(Color.White,a,b,d,e,1.2f);
                        if(!label.IsEmpty||Blocked(s.A.X,s.A.Y))continue;
                        var box=new RectangleF((a+d-width)/2,(b+e)/2-10,width,20);
                        if(r.Contains(box)&&!Blocked((box.Right-r.Left)/r.Width,(r.Bottom-box.Bottom)/r.Height)&&!labels.Any(l=>l.IntersectsWith(box)))label=box;
                    }
                    if(!label.IsEmpty){
                        labels.Add(label);g.FillRectangle(Brushes.White,label);Rect(svg,label,"white");
                        c.Text(text,label.X+width/2,label.Y+10,Ui.Ink,1);
                    }
                }
                for(int i=0;i<=nx;i++)for(int j=0;j<=ny;j++)if(Blocked((double)i/nx,(double)j/ny)){
                    var area=RectangleF.Intersect(r,new RectangleF(r.Left+(i-.5f)*r.Width/nx,r.Bottom-(j+.5f)*r.Height/ny,r.Width/nx,r.Height/ny));
                    g.FillRectangle(hatch,area);Rect(svg,area,"url(#ban)");
                }
            }
        }
        protected override void OnPaint(PaintEventArgs e){base.OnPaint(e);Draw(e.Graphics,Width,Height,null);}
        public void Save(string path){
            if(z==null)throw new InvalidOperationException("无云图。");
            string ext=Path.GetExtension(path).ToLowerInvariant();
            var svg=ext==".svg"?new StringBuilder("<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 1040 650' font-family='Microsoft YaHei UI,sans-serif'><rect width='100%' height='100%' fill='white'/>"):null;
            using(var img=new Bitmap(3120,1950)){
                using(var g=Graphics.FromImage(img)){g.ScaleTransform(3,3);Draw(g,1040,650,svg);}
                if(svg!=null)File.WriteAllText(path,svg.Append("</svg>").ToString(),new UTF8Encoding(false));
                else if(ext==".pdf")Plot.Pdf(img,path);
                else img.Save(path,ImageFormat.Png);
            }
        }
    }

    internal sealed class OperatingMap
    {
        internal static readonly string[] Names={"制冷 COP","制冷量 (kW)","排气温度 (°C)","压力比"};
        internal readonly double[][,] Values=new double[4][,];
        internal bool[,] Ban;
        internal Sheet Data;
        internal const double Limit=120;
        internal static OperatingMap Scan(string file,CycleSpec input,CancellationToken token,int n=25){
            if(input.Mode==5)throw new ArgumentException("开度标定仅适用于固定工况，请切换负荷模式。");
            double lo=RefpropNative.Query(file,"TQ",243.15,1,false,true).P;
            double hi=RefpropNative.Query(file,"TQ",333.15,0,false,true).P;
            var tab=FastFluidTable.ForCycle(file,lo*.97,Math.Max(hi+input.DropC,lo+input.DropE)*1.02,token);
            var map=new OperatingMap{Ban=new bool[n,n],Data=new Sheet("蒸发露点 °C","冷凝泡点 °C","制冷 COP","制冷量 kW","排气温度 °C","压力比","判定")};
            for(int k=0;k<4;k++)map.Values[k]=new double[n,n];
            var notes=new string[n,n];
            Parallel.For(0,n,new ParallelOptions{CancellationToken=token},i=>{
                var solver=new CycleSolver(file,token,tab);
                var s=input.Copy();s.Boundary=0;s.Low=-30+45.0*i/(n-1);
                for(int j=0;j<n;j++){
                    token.ThrowIfCancellationRequested();
                    s.High=25+35.0*j/(n-1);
                    try{
                        var v=solver.Preview(s);
                        map.Values[0][i,j]=v.COP;map.Values[1][i,j]=v.Cold;
                        map.Values[2][i,j]=v.B.T-273.15;map.Values[3][i,j]=v.Ratio;
                        map.Ban[i,j]=!v.Feasible||v.B.T-273.15>Limit;
                        notes[i,j]=!v.Feasible?"温差交叉":map.Ban[i,j]?"排气超温":"可行";
                    }catch(OperationCanceledException){throw;}
                    catch(Exception ex){map.Fail(i,j,notes,ex);}
                }
            });
            for(int j=0;j<n;j++)for(int i=0;i<n;i++)
                map.Data.Add(-30+45.0*i/(n-1),25+35.0*j/(n-1),map.Values[0][i,j],map.Values[1][i,j],map.Values[2][i,j],map.Values[3][i,j],notes[i,j]);
            if(!map.Values[0].Cast<double>().Any(Number.Valid))throw new InvalidOperationException("所有工况求解失败。"+notes[0,0]);
            return map;
        }
        void Fail(int i,int j,string[,] notes,Exception ex){
            foreach(var v in Values)v[i,j]=double.NaN;
            Ban[i,j]=true;notes[i,j]=ex.Message;
        }
    }

    internal sealed partial class QueryForm
    {
        internal ContourPlot cloud;
        internal OperatingMap operating;
        ComboBox cloudMetric;
        void InitCloud(Panel p){
            cloud=Ui.Put(p,new ContourPlot{Visible=false},251,127,694,374,Ui.All);
            cloudMetric=Ui.C(p,445,0,174,OperatingMap.Names);
            cloudMetric.Visible=false;
            cloudMetric.SelectedIndexChanged+=delegate{if(cycleView.SelectedIndex==10)DrawCycle();};
        }
        void ShowCloud(){
            if(busy)return;
            if(operating!=null){DrawCycle();return;}
            CycleSpec spec;
            try{spec=ReadCycle();}catch(Exception e){cycleMessage.Text=e.Message;Status(e.Message,true);return;}
            string file=cycleFluid.FileName;var baseline=cycle;
            cycleMessage.Text="正在扫描 25 × 25 个温度工况…";
            Work(cyclePanel,scanCycle,(t,log)=>{
                if(baseline==null)baseline=new CycleSolver(file,t).Run(spec,true);
                return OperatingMap.Scan(file,spec,t);
            },map=>{
                cycle=baseline;cycleInput=spec.Copy();prefs.Cycle=spec.Copy();
                operating=map;DrawCycle();Save();
            });
        }
        void DisplayCloud(){
            if(operating==null){
                cycleMessage.Text="请先计算基准循环，选择二维运行包络以扫描。";return;
            }
            int k=cloudMetric.SelectedIndex;
            cloud.SetData(operating.Values[k],-30,15,25,60,OperatingMap.Names[k],operating.Ban);
            cloud.BringToFront();
            Status("扫描完成。移动鼠标可查看温度与当前指标，导出表格可查看各点判定。");
            cycleMessage.Text="代理表预览    ·    25 × 25 温度工况    ·    斜线区为夹点不可行、排气超过 120 °C 或求解失败。";
        }
    }
}


