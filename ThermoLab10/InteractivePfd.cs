using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace RefpropQuery
{
    internal enum PfdKind { Pipe,Node,Device }

    internal sealed class HitRegion
    {
        internal PfdKind Kind;
        internal int Index;
        internal RectangleF Box;
        internal PointF A,B;
        internal Point Center {get{return Point.Round(new PointF(Box.Left+Box.Width/2,Box.Top+Box.Height/2));}}
        internal bool Contains(Point p){
            if(Kind==PfdKind.Device)return Box.Contains(p);
            if(Kind==PfdKind.Node){
                var c=Center;
                return (p.X-c.X)*(p.X-c.X)+(p.Y-c.Y)*(p.Y-c.Y)<=Box.Width*Box.Width/4;
            }
            double x=B.X-A.X,y=B.Y-A.Y;
            double t=Math.Max(0,Math.Min(1,((p.X-A.X)*x+(p.Y-A.Y)*y)/Math.Max(.0001,x*x+y*y)));
            return Math.Pow(A.X+x*t-p.X,2)+Math.Pow(A.Y+y*t-p.Y,2)<=36;
        }
    }

    internal abstract class InteractivePfd:Control
    {
        internal readonly List<HitRegion> Hits=new List<HitRegion>();
        internal Action<int> DeviceDoubleClicked;
        internal Action<bool,int> Selected;
        internal HitRegion FocusedPart,Hover;
        internal Rectangle CardBounds {get;set;}
        Point cursor;
        protected InteractivePfd(){
            DoubleBuffered=ResizeRedraw=true;BackColor=Color.White;
            SetStyle(ControlStyles.StandardClick|ControlStyles.StandardDoubleClick,true);
        }
        internal void ClearFocus(){FocusedPart=Hover=null;Hits.Clear();CardBounds=Rectangle.Empty;Invalidate();}
        protected void Box(PfdKind kind,int index,float x,float y,float w,float h){
            Hits.Add(new HitRegion{Kind=kind,Index=index,Box=new RectangleF(x-w/2,y-h/2,w,h)});
        }
        protected void Segment(int index,float x,float y,float u,float v){
            if(x==u&&y==v)return;
            Hits.Add(new HitRegion{Kind=PfdKind.Pipe,Index=index,A=new PointF(x,y),B=new PointF(u,v),
                Box=new RectangleF(Math.Min(x,u),Math.Min(y,v),Math.Abs(u-x),Math.Abs(v-y))});
        }
        internal HitRegion Hit(Point p){
            for(int k=2;k>=0;k--)for(int j=Hits.Count-1;j>=0;j--)
                if((int)Hits[j].Kind==k&&Hits[j].Contains(p))return Hits[j];
            return null;
        }
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);Hover=null;Invalidate();}
        protected override void OnMouseMove(MouseEventArgs e){
            base.OnMouseMove(e);cursor=e.Location;Hover=Hit(cursor);
            Cursor=Hover==null?Cursors.Default:Cursors.Hand;Invalidate();
        }
        protected override void OnMouseClick(MouseEventArgs e){
            base.OnMouseClick(e);if(e.Button!=MouseButtons.Left)return;
            FocusedPart=Hit(e.Location);
            if(FocusedPart!=null&&Selected!=null)Selected(FocusedPart.Kind==PfdKind.Device,FocusedPart.Index);
            Invalidate();
        }
        protected override void OnMouseDoubleClick(MouseEventArgs e){
            base.OnMouseDoubleClick(e);var hit=Hit(e.Location);
            if(e.Button==MouseButtons.Left&&hit!=null&&hit.Kind==PfdKind.Device&&DeviceDoubleClicked!=null){
                Hover=null;Invalidate();DeviceDoubleClicked(hit.Index);
            }
        }
#if CHECKS
        internal void Simulate(Point p,int clicks){
            var e=new MouseEventArgs(MouseButtons.Left,clicks,p.X,p.Y,0);
            if(clicks==0)OnMouseMove(e);else if(clicks==1)OnMouseClick(e);else OnMouseDoubleClick(e);
        }
#endif
        protected static string Num(double x){return Number.Show(Math.Abs(x)<1e-10?0:x,7);}
        protected static string[] StreamInfo(string title,StatePoint p,double flow,double ex){
            return new[]{title+"   ·   "+p.Phase,
                "温度 T    "+Num(p.T-273.15)+" °C       压力 P    "+Num(p.P)+" kPa",
                "比焓 h    "+Num(p.H)+" kJ/kg",
                "比熵 s    "+Num(p.S)+" kJ/(kg·K)",
                "密度 ρ    "+Num(p.D)+" kg/m³       干度 Q    "+(p.Q>=0&&p.Q<=1?Num(p.Q):"—"),
                "质量流量 ṁ    "+Num(flow)+" kg/s",
                "比物理㶲 e    "+Num(ex)+" kJ/kg"};
        }
        protected static string[] DeviceInfo(string name,string drop,double work,double heat,Exchanger x,double entropy,double loss){
            var rows=new List<string>{name,"电功率    "+Num(work)+" kW       换热    "+Num(heat)+" kW","进出口压降    "+drop+" kPa"};
            if(x!=null){
                rows.Add("气 / 两相 / 液    "+Num(x.Gas)+" / "+Num(x.Latent)+" / "+Num(x.Liquid)+" kW");
                rows.Add("夹点    "+Num(x.Pinch)+" K       UA    "+Num(x.UA)+" kW/K");
                rows.Add("外侧    "+Num(x.In)+" → "+Num(x.Out)+" °C");
            }
            rows.Add("熵产率    "+Num(entropy)+" W/K       㶲损    "+Num(loss)+" kW");
            return rows.ToArray();
        }
        protected abstract string[] Describe(bool device,int index);
        static GraphicsPath Round(Rectangle b){
            var p=new GraphicsPath();
            p.AddArc(b.X,b.Y,16,16,180,90);p.AddArc(b.Right-16,b.Y,16,16,270,90);
            p.AddArc(b.Right-16,b.Bottom-16,16,16,0,90);p.AddArc(b.X,b.Bottom-16,16,16,90,90);
            p.CloseFigure();return p;
        }
        protected void Overlay(Graphics g){
            CardBounds=Rectangle.Empty;
            if(FocusedPart!=null)using(var pen=new Pen(Color.FromArgb(230,146,24),2.5f)){
                foreach(var h in Hits.Where(z=>z.Index==FocusedPart.Index&&(z.Kind==PfdKind.Device)==(FocusedPart.Kind==PfdKind.Device))){
                    var b=h.Box;b.Inflate(3,3);
                    if(h.Kind==PfdKind.Node)g.DrawEllipse(pen,b);
                    else if(h.Kind==PfdKind.Device)g.DrawRectangle(pen,b.X,b.Y,b.Width,b.Height);
                    else g.DrawLine(pen,h.A,h.B);
                }
            }
            if(Hover==null||Hits.Count==0)return;
            var rows=Describe(Hover.Kind==PfdKind.Device,Hover.Index);
            using(var title=new Font("Microsoft YaHei UI",14,FontStyle.Bold,GraphicsUnit.Pixel))
            using(var font=new Font("Microsoft YaHei UI",13,GraphicsUnit.Pixel))
            using(var ink=new SolidBrush(Ui.Ink))
            using(var teal=new SolidBrush(Ui.Teal))
            using(var rule=new Pen(Ui.Line))
            using(var format=new StringFormat{FormatFlags=StringFormatFlags.NoWrap,Trimming=StringTrimming.EllipsisCharacter}){
                var area=ClientRectangle;
                var host=Parent as Panel;
                if(host!=null&&host.AutoScroll)area.Intersect(new Rectangle(-Left,-Top,host.ClientSize.Width,host.ClientSize.Height));
                int w=Math.Min(area.Width-16,Math.Max(318,(int)rows.Max(v=>g.MeasureString(Locale.T(v),font).Width)+36));
                int step=Math.Min(23,(area.Height-31)/rows.Length),h=step*rows.Length+16;
                int x=cursor.X+18+w<=area.Right-8?cursor.X+18:Math.Max(area.Left+8,cursor.X-w-18);
                int y=Math.Max(area.Top+6,Math.Min(area.Bottom-h-9,cursor.Y-24));
                if(cursor.X>=x&&cursor.X<=x+w)y=cursor.Y+12+h<area.Bottom-8?cursor.Y+12:Math.Max(area.Top+6,cursor.Y-h-12);
                if(this is Circuit){
                    // Keep the live readout diagonally opposite the selected valve, node or line.
                    if(Hover.Kind==PfdKind.Device&&(Hover.Index==0||Hover.Index==2)){
                        step=Math.Min(step,Math.Max(17,((int)Hover.Box.Top-26)/rows.Length));
                        h=step*rows.Length+16;
                    }
                    x=cursor.X>=area.Left+area.Width/2?area.Left+8:area.Right-w-8;
                    y=cursor.Y>=area.Top+area.Height/2?area.Top+7:area.Bottom-h-9;
                    if(Hover.Kind==PfdKind.Device&&(Hover.Index==0||Hover.Index==2)){
                        var evaporator=Hits.First(z=>z.Kind==PfdKind.Device&&z.Index==3);
                        int top=(int)Hover.Box.Bottom+(area.Width<532?29:10);
                        int bottom=(int)evaporator.Box.Top-9;
                        int fit=Math.Min(step,(bottom-top-16)/rows.Length);
                        if(fit>=17){
                            step=fit;h=step*rows.Length+16;
                            x=(area.Width-w)/2;y=top+(bottom-top-h)/2;
                        }
                    }
                }
                var rect=CardBounds=new Rectangle(x,y,w,h);
                for(int i=5;i>=1;i--){
                    var b=rect;b.Inflate(i,i);b.Offset(0,2);
                    using(var path=Round(b))using(var shadow=new SolidBrush(Color.FromArgb(8,Ui.Nav)))g.FillPath(shadow,path);
                }
                using(var path=Round(rect)){g.FillPath(Brushes.White,path);g.DrawPath(rule,path);}
                for(int j=0;j<rows.Length;j++)
                    g.DrawString(Locale.T(rows[j]),j==0?title:font,j==0||j==rows.Length-1?teal:ink,
                        new RectangleF(x+13,y+7+step*j,w-22,step+2),format);
            }
        }
    }
    internal sealed partial class NetworkCanvas:InteractivePfd
    {
        internal FlowsheetNetwork Network;
        static readonly Color[] Palette={Ui.Teal,Color.FromArgb(206,88,35),Color.FromArgb(47,103,179),
            Color.FromArgb(131,76,164),Color.FromArgb(20,135,149)};
        internal static Color Tint(NetComponent u){
            return Palette[u is CompressorUnit?1:u is ExchangerUnit?(u.U.Evaporator?2:0):u is ValveUnit?3:4];
        }
        protected override string[] Describe(bool device,int index){
            var s=Network.Streams;
            if(Network.Components==null){
                if(!device)return new[]{s[index].Name,s[index].File,"右键添加边界约束或断开流股"};
                var unit=Network.Units[index];
                return new[]{unit.Name,"入口 "+unit.In.Length+"  ·  出口 "+unit.Out.Length,"拖动设备移动 · 双击编辑参数"};
            }
            if(!device){
                var a=s[index];
                return StreamInfo(a.Id+"   "+a.Name,a.State,a.Flow,a.SpecificExergy);
            }
            var u=Network.Components[index];
            string drop=string.Join(" / ",Enumerable.Range(0,Math.Max(u.In.Length,u.Out.Length)).Select(j=>
                Num(s[u.In[Math.Min(j,u.In.Length-1)]].P-s[u.Out[Math.Min(j,u.Out.Length-1)]].P)));
            return DeviceInfo(u.U.Name,drop,u.WorkKW,u is RegeneratorUnit?
                s[u.In[0]].Flow*(s[u.In[0]].H-s[u.Out[0]].H):u.HeatKW,u.Detail,u.SgenWK,u.ExergyLossKW);
        }
        protected override void OnPaint(PaintEventArgs e){base.OnPaint(e);Render(e.Graphics,null);}
        // Reverse DFS finish order cuts the return links. Longest-path ranks
        // keep joins downstream of both branches regardless of JSON unit order.
        static int[] Levels(NetComponent[] units,int[] dest){
            int n=units.Length;
            var marked=new bool[n];var order=new List<int>();
            Action<int> visit=null;
            visit=k=>{
                if(marked[k])return;
                marked[k]=true;
                foreach(int i in units[k].Out)if(i>=0)visit(dest[i]);
                order.Add(k);
            };
            foreach(int k in Enumerable.Range(0,n).OrderBy(i=>units[i] is CompressorUnit?0:1))visit(k);
            order.Reverse();
            var ranks=new int[n];var done=new bool[n];
            foreach(int k in order){
                done[k]=true;
                foreach(int i in units[k].Out)if(i>=0&&!done[dest[i]])
                    ranks[dest[i]]=Math.Max(ranks[dest[i]],ranks[k]+1);
            }
            return ranks;
        }
        internal Size LayoutSize(){
            if(Network==null||Network.Units.Count==0)return Size.Empty;
            var units=DrawingUnits();
            var dest=new int[Network.Streams.Length];
            for(int j=0;j<units.Length;j++)foreach(int k in units[j].In)if(k>=0)dest[k]=j;
            var levels=Levels(units,dest);
            bool auto=units.Any(unit=>!unit.U.CustomPos);
            int width=auto?(levels.Max()+1)*100+14:320;
            int height=auto?98+levels.GroupBy(i=>i).Max(group=>group.Count())*60:165;
            foreach(var unit in units.Where(item=>item.U.CustomPos)){
                width=Math.Max(width,(int)Math.Ceiling(unit.U.PosX)+65);
                height=Math.Max(height,(int)Math.Ceiling(unit.U.PosY)+35);
            }
            return new Size(width,Math.Max(165,height));
        }
        NetComponent[] DrawingUnits(){
            return Network.Components??Network.Units.Select(unit=>NetComponent.Make(unit,null)).ToArray();
        }
        static void Fill(Graphics g,StringBuilder svg,RectangleF b,Color color){
            using(var brush=new SolidBrush(color))g.FillRectangle(brush,b);
            if(svg!=null)svg.AppendFormat(Number.Inv,"<rect x='{0}' y='{1}' width='{2}' height='{3}' fill='#{4}'/>",
                b.X,b.Y,b.Width,b.Height,(color.ToArgb()&0xffffff).ToString("X6",Number.Inv));
        }
        internal void Render(Graphics g,StringBuilder svg){
            Hits.Clear();ports.Clear();CardBounds=Rectangle.Empty;
            int w=Width,h=Height;
            if(w<320||h<165)return;
            g.SmoothingMode=SmoothingMode.AntiAlias;g.Clear(Color.White);
            if(Network==null||Network.Units.Count==0){
                using(var c=new Plot.Canvas(g,svg,14))c.Text("拖入设备，或选中上方图元后点击此处",w/2,h/2,Ui.Muted,1);
                return;
            }
            var units=DrawingUnits();var s=Network.Streams;
            int[] dest=new int[s.Length],src=new int[s.Length];
            for(int i=0;i<units.Length;i++){
                foreach(int k in units[i].In)if(k>=0)dest[k]=i;
                foreach(int k in units[i].Out)if(k>=0)src[k]=i;
            }
            int[] level=Levels(units,dest);
            int count=level.Max()+1;
            bool manual=units.Any(unit=>unit.U.CustomPos);
            float pitch=(w-14f)/count,bw=manual?98:Math.Min(132,pitch-32),bh=48;
            if(manual&&units.Any(unit=>!unit.U.CustomPos))bw=Math.Min(bw,pitch-32);
            var center=new PointF[units.Length];
            var groups=Enumerable.Range(0,units.Length).GroupBy(i=>level[i]);
            foreach(var layer in groups){
                int row=0;
                foreach(int i in layer){
                    float y=h/2f;
                    if(layer.Count()>1)y=49+(h-98f)*(row+++.5f)/layer.Count();
                    else if(units[i] is PressureRegulatorUnit)y=49+(h-98f)*.25f;
                    center[i]=new PointF(7+pitch*(level[i]+.5f),y);
                    if(units[i].U.CustomPos)center[i]=new PointF(units[i].U.PosX,units[i].U.PosY);
                    if(moving==i&&dragged)center[i]=movingCenter;
                }
            }
            int returns=0;
            using(var c=new Plot.Canvas(g,svg,bw<95?12:14))
            using(var small=new Plot.Canvas(g,svg,11)){
                for(int k=0;k<s.Length;k++){
                    int i=src[k],j=dest[k];var a=center[i];var b=center[j];
                    var color=Tint(units[i]);
                    float start=a.X+bw/2,end=b.X-bw/2;
                    var line=new List<PointF>();
                    float ya=a.Y+(units[i].Out.Length>1?(Array.IndexOf(units[i].Out,k)==0?-11:11):0);
                    float yb=b.Y+(units[j].In.Length>1?(Array.IndexOf(units[j].In,k)==0?-11:11):0);
                    if(end-start<24){
                        bool top=returns%2==0;
                        float rail=top?14+returns%6*3:h-15-returns%6*3;
                        if(!manual){
                            var span=center.Where(pt=>pt.X+bw/2>=end-11&&pt.X-bw/2<=start+11);
                            float pad=bh/2+30+returns%6*4;
                            rail=top?Math.Max(rail,span.Min(pt=>pt.Y)-pad):Math.Min(rail,span.Max(pt=>pt.Y)+pad);
                        }
                        returns++;
                        line.Add(new PointF(start,ya));line.Add(new PointF(start+11,ya));
                        line.Add(new PointF(start+11,rail));line.Add(new PointF(end-11,rail));
                        line.Add(new PointF(end-11,yb));line.Add(new PointF(end,yb));
                    }else{
                        line.Add(new PointF(start,ya));
                        if(!manual&&level[j]-level[i]>1){
                            float lane=Math.Abs(a.Y-b.Y)<1?h-49:Math.Max(ya,yb);
                            line.Add(new PointF(start+16,ya));line.Add(new PointF(start+16,lane));
                            line.Add(new PointF(end-16,lane));line.Add(new PointF(end-16,yb));
                        }else{
                            line.Add(new PointF((start+end)/2,ya));line.Add(new PointF((start+end)/2,yb));
                        }
                        line.Add(new PointF(end,yb));
                    }
                    float longest=-1;PointF label=PointF.Empty;
                    for(int t=1;t<line.Count;t++){
                        var p=line[t-1];var q=line[t];
                        c.Line(color,p.X,p.Y,q.X,q.Y,2);
                        Segment(k,p.X,p.Y,q.X,q.Y);
                        float d=Math.Abs(q.X-p.X)+Math.Abs(q.Y-p.Y);
                        if(d>longest){longest=d;label=new PointF((p.X+q.X)/2,(p.Y+q.Y)/2);}
                        if(t==line.Count-1){
                            float dx=Math.Sign(q.X-p.X),dy=Math.Sign(q.Y-p.Y);
                            foreach(int sign in new[]{-1,1})c.Line(color,q.X,q.Y,q.X-6*dx+sign*4*dy,q.Y-6*dy+sign*4*dx,2);
                        }
                    }
                    if(end-start>=24&&Math.Abs(ya-yb)<1&&(manual||level[j]==level[i]+1))label=new PointF((start+end)/2,line[0].Y);
                    if(!manual&&level[j]-level[i]>1&&Math.Abs(a.Y-b.Y)<1)
                        label=new PointF(start+16+(end-start-32)*.27f,line[2].Y);
                    c.Dot(color,label.X,label.Y,10);small.Text(s[k].Id.ToString(Number.Inv),label.X,label.Y,Color.White,1);
                    Box(PfdKind.Node,k,label.X,label.Y,20,20);
                }
                for(int i=0;i<units.Length;i++){
                    var u=units[i];var p=center[i];var color=Tint(u);
                    var box=new RectangleF(p.X-bw/2,p.Y-bh/2,bw,bh);
                    Fill(g,svg,box,Color.FromArgb(242,247,249));
                    c.Line(color,box.Left,box.Top,box.Right,box.Top,3);
                    string name=u.U.Name;
                    while(name.Length>1&&c.Measure(name)>bw)name=name.Substring(0,name.Length-1);
                    c.Text(name,p.X,p.Y-9,color,1);
                    string note=Network.Components==null?u.In.Length+" 入 · "+u.Out.Length+" 出":
                        u is CompressorUnit?Number.Show(u.WorkKW,3)+" kW":u.Detail!=null?
                        Number.Show(u.HeatKW,3)+" kW":Number.Show(Math.Round(s[u.Out[0]].State.T-273.15,3),4)+" °C";
                    small.Text(note,p.X,p.Y+11,Ui.Ink,1);
                    Box(PfdKind.Device,i,p.X,p.Y,bw,bh);
                    DrawPorts(g,small,i,u,box);
                }
            }
            if(wire!=null)DrawWire(g);
            else if(!dragged)Overlay(g);
        }
        internal Bitmap Picture(StringBuilder svg){
            var size=LayoutSize();
            int w=Math.Max(1200,size.Width),h=Math.Max(500,size.Height);
            if(svg!=null)svg.AppendFormat(Number.Inv,"<svg xmlns='http://www.w3.org/2000/svg' font-family='Microsoft YaHei UI,sans-serif' viewBox='0 0 {0} {1}'><rect width='100%' height='100%' fill='white'/>",w,h);
            float scale=(float)Math.Min(3,Math.Min(16000.0/Math.Max(w,h),Math.Sqrt(30000000.0/w/h)));
            var img=new Bitmap((int)Math.Ceiling(w*scale),(int)Math.Ceiling(h*scale));
            try{
                using(var clone=new NetworkCanvas{Width=w,Height=h,Network=Network})
                using(var g=Graphics.FromImage(img)){g.ScaleTransform(scale,scale);clone.Render(g,svg);}
                return img;
            }catch{img.Dispose();throw;}
        }
        internal void Save(string path){
            string ext=Path.GetExtension(path).ToLowerInvariant();
            var svg=ext==".svg"?new StringBuilder():null;
            using(var img=Picture(svg)){
                if(svg!=null)File.WriteAllText(path,svg.Append("</svg>").ToString(),new UTF8Encoding(false));
                else if(ext==".pdf")Plot.Pdf(img,path);
                else img.Save(path,ImageFormat.Png);
            }
        }
    }
}
