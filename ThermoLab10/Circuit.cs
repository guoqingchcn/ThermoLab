using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace RefpropQuery
{
    internal sealed class Circuit:InteractivePfd
    {
        internal CycleResult Result;
        internal StatePoint Dead;
        protected override string[] Describe(bool device,int index){
            var r=Result;
            var points=new[]{r.A,r.B,r.C,r.D};
            if(!device){
                var p=points[index-1];
                double ex=Dead==null?double.NaN:p.H-Dead.H-298.15*(p.S-Dead.S);
                return StreamInfo(index+"   "+new[]{"压缩机吸气","压缩机排气","冷凝器出口","膨胀阀出口"}[index-1],p,r.Flow,ex);
            }
            var a=points[index];var b=points[(index+1)%4];
            double ds=r.Flow*(b.S-a.S);
            var x=index==1?r.Cond:index==3?r.Evap:null;
            if(index==0)ds+=(r.Electric-r.Work)/298.15;
            if(x!=null)ds+=(index==1?r.Spec.CC:r.Spec.CE)*Math.Log((x.Out+273.15)/(x.In+273.15));
            return DeviceInfo(CycleResult.Components[index],Num(a.P-b.P),index==0?r.Electric:0,
                index==1?-r.Heat:index==3?r.Cold:0,x,ds*1000,ds*298.15);
        }
        static string N(double d){return Number.Show(Math.Abs(d)<1e-9?0:d,5);}
        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);
            Render(e.Graphics);
        }
        internal void Render(Graphics g){
            g.SmoothingMode=SmoothingMode.AntiAlias;
            Hits.Clear();CardBounds=Rectangle.Empty;
            int w=Width,h=Height;
            if(w<340||h<180)return;
            using(var title=new Font("Microsoft YaHei UI",14,FontStyle.Bold,GraphicsUnit.Pixel))
            using(var small=new Font("Microsoft YaHei UI",12,GraphicsUnit.Pixel))
            using(var center=new StringFormat{Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center}){
                Action<string,Font,Color,float,float> text=(s,font,col,x,y)=>{
                    using(var brush=new SolidBrush(col))g.DrawString(Locale.T(s),font,brush,x,y,center);
                };
                var r=Result;
                if(r==null){text("设置右侧工况，点击「求解循环」",title,Ui.Muted,w/2,h/2);return;}
                bool compact=w<532;
                int half=compact?62:77;
                float mx=w/2,my=(h-22)/2,l=half+3,rt=w-l,t=35,b=h-57;
                var colors=CycleReport.Colors;
                Action<float,float,float,float,Color> pipe=(x,y,u,v,col)=>{
                    using(var pen=new Pen(col,2.3f)){g.DrawLine(pen,x,y,u,v);}
                };
                Action<float,float,int,Color> arrow=(x,y,d,col)=>{
                    using(var brush=new SolidBrush(col))g.FillPolygon(brush,new[]{new PointF(x+6*d,y),new PointF(x-5*d,y-5),new PointF(x-5*d,y+5)});
                };
                for(int i=0;i<4;i++){
                    float x=i<2?l:rt,y=i==0||i==3?b:t;
                    var col=colors[(i+3)%4];var pt=new[]{r.A,r.B,r.C,r.D}[i];
                    Segment(i+1,mx+(x<mx?-half:half),y,x,y);
                    Segment(i+1,x,y,x,my+(y<my?-30:30));
                    Box(PfdKind.Node,i+1,x,y,22,22);
                    pipe(mx,y,x,y,col);pipe(x,y,x,my,col);
                    float ax=(mx+x)/2+(x<mx?-1:1)*(half-11)/2;
                    float labelX=compact&&w<414?ax+(x<mx?-11:11):ax;
                    arrow(ax,y,y==t?1:-1,col);
                    using(var brush=new SolidBrush(col))g.FillEllipse(brush,x-11,y-11,22,22);
                    text((i+1).ToString(Number.Inv),title,Color.White,x,y);
                    text(N(pt.T-273.15)+" °C",small,Ui.Ink,labelX,y-16);
                    text(N(pt.P)+" kPa",small,Ui.Muted,labelX,y+16);
                }
                Action<float,float,int,string> device=(x,y,index,sub)=>{
                    Box(PfdKind.Device,index,x,y,2*half,60);
                    var col=colors[index];
                    using(var bg=new SolidBrush(Color.FromArgb(19,col))) {
                        g.FillRectangle(Brushes.White,x-half,y-30,2*half,60);
                        g.FillRectangle(bg,x-half,y-30,2*half,60);
                    }
                    pipe(x-half,y-30,x+half,y-30,col);
                    text(CycleResult.Components[index],title,col,x,y-10);
                    text(sub,small,Ui.Ink,x,y+12);
                };
                device(l,my,0,N(r.Electric)+" kW 电功率");
                device(mx,t,1,N(r.Heat)+" kW 放热");
                device(rt,my,2,Number.Valid(r.Opening)?"估算开度 "+N(r.Opening)+" %":"压降 "+N(r.C.P-r.D.P)+" kPa");
                device(mx,b,3,N(r.Cold)+" kW 吸热");
                text("流量  "+N(r.Flow)+" kg/s",title,Ui.Ink,mx,my-(compact?Math.Min(49,h/2-91):25));
                text("压比  "+N(r.Ratio)+"     排气  "+N(r.B.T-273.15)+" °C",small,Ui.Muted,mx,my+(compact?Math.Min(49,h/2-91):0));
                if(w>=575)text(r.Feasible?"最小温差    蒸发 "+N(r.Evap.Pinch)+" K    冷凝 "+N(r.Cond.Pinch)+" K":"外侧温差交叉   ·   请检查换热条件",small,r.Feasible?Ui.Teal:Color.Firebrick,mx,my+25);
                text("④ 入口    ·    蒸发露点 "+N(r.Dew.T-273.15)+" °C    ·    ① 吸气过热 "+N(r.A.T-r.Dew.T)+" K",small,Ui.Muted,mx,h-11);
                Overlay(g);
            }
        }
    }
}

