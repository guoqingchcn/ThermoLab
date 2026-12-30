using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Windows.Forms;

namespace RefpropQuery
{
    internal static class Palette
    {
        internal static readonly Color CanvasBg=Color.FromArgb(245,247,251), Surface=Color.White,
            HeaderFill=Color.FromArgb(241,245,249), Hover=Color.FromArgb(248,250,252),
            Border=Color.FromArgb(226,232,240), InputBorder=Color.FromArgb(209,217,230),
            Primary=Color.FromArgb(29,78,216), PrimaryHover=Color.FromArgb(30,64,175),
            PrimarySoft=Color.FromArgb(238,243,255), Ink=Color.FromArgb(17,24,39),
            Body=Color.FromArgb(51,65,85), Tab=Color.FromArgb(71,85,105), Muted=Color.FromArgb(100,116,139),
            OkInk=Color.FromArgb(21,128,61), OkSoft=Color.FromArgb(240,253,244),
            WarnInk=Color.FromArgb(180,83,9), WarnSoft=Color.FromArgb(255,251,235),
            DangerInk=Color.FromArgb(220,38,38), DangerSoft=Color.FromArgb(254,242,242);

        internal static void Round(Graphics g,Rectangle box,int radius,Color fill,Color stroke)
        {
            if(box.Width<2||box.Height<2)return;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.TextRenderingHint=TextRenderingHint.ClearTypeGridFit;
            int d=Math.Min(2*radius,Math.Min(box.Width-1,box.Height-1));
            int x=box.Left,y=box.Top,r=box.Right-1-d,b=box.Bottom-1-d;
            using(var path=new GraphicsPath()){
                path.AddArc(x,y,d,d,180,90);path.AddArc(r,y,d,d,270,90);
                path.AddArc(r,b,d,d,0,90);path.AddArc(x,b,d,d,90,90);path.CloseFigure();
                using(var brush=new SolidBrush(fill))g.FillPath(brush,path);
                using(var pen=new Pen(stroke))g.DrawPath(pen,path);
            }
        }
    }

    internal class SurfaceCard:Panel
    {
        internal Color Accent;
        public SurfaceCard(){DoubleBuffered=true;ResizeRedraw=true;BackColor=Palette.Surface;}
        protected override void OnPaintBackground(PaintEventArgs e){
            var g=e.Graphics;
            g.Clear(Parent==null?Palette.CanvasBg:Parent.BackColor);
            Palette.Round(g,ClientRectangle,10,BackColor,Palette.Border);
            if(!Accent.IsEmpty)Palette.Round(g,new Rectangle(1,9,3,Height-18),1,Accent,Accent);
        }
    }
    internal sealed class NavigationPane:Panel
    {
        internal int NavCount;
        public NavigationPane(){DoubleBuffered=true;ResizeRedraw=true;BackColor=Palette.Surface;}
        protected override void OnPaint(PaintEventArgs e){
            using(var p=new Pen(Palette.Border)){
                e.Graphics.DrawLine(p,Width-1,0,Width-1,Height);
                e.Graphics.DrawLine(p,14,Height-66,Width-15,Height-66);
            }
        }
    }
    internal sealed class SidebarToggle:Button
    {
        internal bool Collapsed;
        bool hover;
        public SidebarToggle(){
            DoubleBuffered=true;ResizeRedraw=true;Cursor=Cursors.Hand;
            AccessibleName="显示/隐藏侧边栏";
            AccessibleDescription="Ctrl+Shift+S";
        }
        protected override void OnMouseEnter(EventArgs e){hover=true;Invalidate();base.OnMouseEnter(e);}
        protected override void OnMouseLeave(EventArgs e){hover=false;Invalidate();base.OnMouseLeave(e);}
        protected override void OnPaint(PaintEventArgs e){
            var g=e.Graphics;
            g.Clear(Parent.BackColor);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            if(hover)using(var brush=new SolidBrush(Palette.HeaderFill))g.FillEllipse(brush,0,0,35,35);
            var ink=hover?Palette.Ink:Palette.Body;
            Palette.Round(g,new Rectangle(9,11,18,15),3,Color.Transparent,ink);
            using(var pen=new Pen(ink,1.4f))g.DrawLine(pen,14,11,14,25);
            if(!Collapsed)using(var brush=new SolidBrush(Color.FromArgb(30,ink)))g.FillRectangle(brush,10,12,4,12);
            if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(ClientRectangle,-2,-2));
        }
    }
    internal sealed class TopHeaderBar:Panel
    {
        readonly Font brand=Ui.Face(13,true);
        readonly Image logo;
        public TopHeaderBar(){
            DoubleBuffered=true;ResizeRedraw=true;Dock=DockStyle.Top;Height=56;BackColor=Color.White;
            try{
                using(var s=typeof(TopHeaderBar).Assembly.GetManifestResourceStream("ThermoLab.AppIcon.png"))
                    if(s!=null)using(var raw=Image.FromStream(s))logo=new Bitmap(raw);
            }catch{}
        }
        protected override void Dispose(bool disposing){if(disposing){brand.Dispose();if(logo!=null)logo.Dispose();}base.Dispose(disposing);}
        protected override void OnPaint(PaintEventArgs e){
            var g=e.Graphics;
            using(var p=new Pen(Palette.Border))g.DrawLine(p,0,55,Width,55);
            if(logo!=null){
                var prev=g.InterpolationMode;
                g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                g.SmoothingMode=SmoothingMode.HighQuality;
                g.DrawImage(logo,new Rectangle(54,11,34,34));
                g.InterpolationMode=prev;
            }else{
                var state=g.Save();
                g.TranslateTransform(42,0);
                Palette.Round(g,new Rectangle(14,13,30,30),8,Palette.Primary,Palette.Primary);
                g.Restore(state);
            }
            TextRenderer.DrawText(g,"ThermoLab",brand,new Rectangle(93,0,116,55),Palette.Ink,
                TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding);
        }
    }
    internal class ModernButton:Button
    {
        internal bool TabStyle,Pill,Active,StateCard;
        internal bool ShowNavIcon {get{return TabStyle&&Width>=(Locale.English?136:112);}}
        internal int NavIcon;
        void DrawNavIcon(Graphics g,Color color){
            var state=g.Save();
            g.TranslateTransform(12,(Height-18)/2);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            using(var p=new Pen(color,1.5f){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round}){
                switch(NavIcon){
                    case 0:
                        g.DrawEllipse(p,1,1,11,11);g.DrawLine(p,11,11,16,16);break;
                    case 1:
                        g.DrawLines(p,new[]{new Point(1,2),new Point(1,16),new Point(17,16)});
                        g.DrawLines(p,new[]{new Point(4,11),new Point(8,7),new Point(11,9),new Point(16,3)});break;
                    case 2:
                        g.DrawRectangle(p,1,2,16,14);g.DrawBezier(p,3,13,6,-3,9,6,15,13);
                        g.DrawLine(p,5,9,12,9);break;
                    case 3:
                        g.DrawArc(p,2,2,14,14,184,148);g.DrawLine(p,15,2,15,6);g.DrawLine(p,11,6,15,6);
                        g.DrawArc(p,2,2,14,14,4,148);g.DrawLine(p,3,12,3,16);g.DrawLine(p,3,12,7,12);break;
                    case 4:
                        g.DrawRectangle(p,3,1,12,16);g.DrawLine(p,6,5,12,5);
                        g.DrawLine(p,6,9,12,9);g.DrawLine(p,6,13,9,13);break;
                    case 5:
                        g.DrawEllipse(p,1,1,16,16);g.DrawEllipse(p,5,5,8,8);g.DrawLine(p,9,9,16,2);break;
                    case 6:
                        for(int i=0;i<4;i++)g.DrawRectangle(p,1+9*(i%2),1+9*(i/2),6,6);break;
                    case 7:
                        g.DrawLines(p,new[]{new Point(1,10),new Point(5,10),new Point(8,2),new Point(11,16),new Point(14,8),new Point(17,8)});break;
                    case 8:
                        g.DrawEllipse(p,7,1,4,4);g.DrawEllipse(p,1,12,4,4);g.DrawEllipse(p,13,12,4,4);
                        g.DrawLine(p,9,5,9,9);g.DrawLines(p,new[]{new Point(3,12),new Point(3,9),new Point(15,9),new Point(15,12)});break;
                    case 9:
                        g.DrawEllipse(p,3,3,12,12);g.DrawEllipse(p,7,7,4,4);
                        for(int i=0;i<8;i++){
                            double a=i*Math.PI/4;
                            float x=(float)Math.Cos(a),y=(float)Math.Sin(a);
                            g.DrawLine(p,9+6*x,9+6*y,9+8*x,9+8*y);
                        }break;
                }
            }
            g.Restore(state);
        }
        bool hover;
        public ModernButton(){DoubleBuffered=true;ResizeRedraw=true;UseVisualStyleBackColor=false;}
        protected override void OnMouseEnter(EventArgs e){hover=true;Invalidate();base.OnMouseEnter(e);}
        protected override void OnMouseLeave(EventArgs e){hover=false;Invalidate();base.OnMouseLeave(e);}
        protected override void OnPaint(PaintEventArgs e){
            var g=e.Graphics;
            g.Clear(Parent.BackColor);
            Color ink=ForeColor;
            if(TabStyle){
                ink=Active||hover?Palette.Primary:Palette.Tab;
                if(Active||hover){
                    var bg=Active?Palette.PrimarySoft:Palette.HeaderFill;
                    Palette.Round(g,ClientRectangle,8,bg,bg);
                }
                if(Active)Palette.Round(g,new Rectangle(0,10,3,Height-20),1,Palette.Primary,Palette.Primary);
                if(ShowNavIcon)DrawNavIcon(g,Enabled?ink:Palette.Muted);
            }else{
                bool solid=BackColor==Palette.Primary;
                var fill=!Enabled?Palette.HeaderFill:hover?(solid?Palette.PrimaryHover:Palette.PrimarySoft):BackColor;
                Palette.Round(g,ClientRectangle,Pill?Height/2:7,fill,solid?fill:StateCard&&Active?Palette.PrimarySoft:
                    hover&&Enabled?Palette.Primary:Palette.InputBorder);
                if(StateCard&&Active)Palette.Round(g,new Rectangle(1,6,3,Height-12),1,Palette.Primary,Palette.Primary);
            }
            var bounds=ClientRectangle;
            var flags=TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding|TextFormatFlags.VerticalCenter;
            if(ShowNavIcon){bounds.X=38;bounds.Width-=40;flags|=TextFormatFlags.Left;}
            else if(StateCard||TextAlign==ContentAlignment.MiddleLeft){bounds.Inflate(-10,0);flags|=TextFormatFlags.Left;}
            else flags|=TextFormatFlags.HorizontalCenter;
            if(!Text.Contains("\n"))flags|=TextFormatFlags.SingleLine;
            TextRenderer.DrawText(g,Text,Font,bounds,Enabled?ink:Palette.Muted,flags);
            if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(ClientRectangle,-5,-4));
        }
    }
    internal sealed class SegmentedPillBar:Panel
    {
        public SegmentedPillBar(){BackColor=Color.White;DoubleBuffered=true;}
        internal void SelectItem(int index){
            for(int i=0;i<Controls.Count;i++){
                var b=(ModernButton)Controls[i];b.Pill=true;
                b.BackColor=i==index?Palette.Primary:Palette.Surface;
                b.ForeColor=i==index?Color.White:Palette.Body;
                b.Invalidate();
            }
        }
    }
    internal class FramedInput:Panel
    {
        readonly Control editor;
        bool error;
        internal FramedInput(Control field){
            DoubleBuffered=true;ResizeRedraw=true;
            editor=field;
            BackColor=field.BackColor=Color.White;
            var t=field as TextBox;
            if(t!=null){
                t.BorderStyle=BorderStyle.None;t.AutoSize=false;
                t.Height=Math.Max(t.PreferredHeight,t.Font.Height+2);
            }
            Controls.Add(field);
            field.GotFocus+=delegate{Invalidate();};
            field.LostFocus+=delegate{Invalidate();};
            field.SizeChanged+=delegate{CenterEditor();};
        }
        protected override void OnResize(EventArgs e){base.OnResize(e);CenterEditor();}
        void CenterEditor(){
            if(editor==null)return;
            int inset=editor is ComboBox?5:9;
            editor.SetBounds(inset,Math.Max(1,(Height-editor.Height)/2),Math.Max(10,Width-inset*2),editor.Height);
        }
        protected override void OnPaintBackground(PaintEventArgs e){
            e.Graphics.Clear(Parent.BackColor);
            Palette.Round(e.Graphics,ClientRectangle,6,BackColor,error?Palette.DangerInk:ContainsFocus?Palette.Primary:Palette.InputBorder);
        }
        internal static void Error(Control field,bool bad){
            var box=field.Parent as FramedInput;
            field.BackColor=bad?Palette.DangerSoft:Palette.Surface;
            if(box!=null){box.error=bad;box.BackColor=field.BackColor;box.Invalidate();}
        }
    }
    internal sealed class LabeledField:Panel
    {
        internal readonly Label Caption;
        internal LabeledField(string name,Control field,int labelWidth){
            DoubleBuffered=true;Size=new Size(labelWidth+154,34);
            Caption=Ui.L(this,name,0,0,labelWidth-4,34,9.3f,false,Palette.Body);
            Caption.Anchor=AnchorStyles.Left|AnchorStyles.Top|AnchorStyles.Bottom;
            Ui.Put(this,new FramedInput(field),labelWidth,0,154,34,Ui.All);
        }
    }
    internal sealed class ToggleSwitch:CheckBox
    {
        public ToggleSwitch(){DoubleBuffered=true;AutoSize=false;Cursor=Cursors.Hand;Size=new Size(42,22);}
        protected override void OnPaint(PaintEventArgs e){
            var g=e.Graphics;g.Clear(Parent.BackColor);
            Color fill=Checked?Palette.Primary:Color.FromArgb(203,213,225);
            Palette.Round(g,ClientRectangle,11,fill,Focused&&ShowFocusCues?Palette.Primary:fill);
            g.FillEllipse(Brushes.White,Checked?23:3,3,16,16);
        }
        internal void Toggle(){if(Enabled)OnClick(EventArgs.Empty);}
    }
    internal sealed class GuidePanel:SurfaceCard
    {
        readonly Label heading,body,foot;
        string[] stages;
        internal GuidePanel(){
            Size=new Size(480,240);BackColor=Palette.Hover;
            heading=Ui.L(this,"",28,30,424,32,12,true,Palette.Ink);
            body=Ui.L(this,"",28,72,424,74,10,false,Palette.Body);
            foot=Ui.L(this,"",28,158,424,46,9.3f,false,Palette.Primary);
            SizeChanged+=delegate{Arrange();};
        }
        void Arrange(){
            int x=Math.Min(34,Width/12),w=Width-x*2,y=Math.Max(8,(Height-156)/2);
            if(stages!=null){
                y=Math.Max(12,(Height-254)/2);
                heading.SetBounds(x,y,w,32);
                body.SetBounds(x,y+42,w,48);
                foot.SetBounds(x,Height-y-44,w,42);
                return;
            }
            heading.SetBounds(x,y,w,32);
            body.SetBounds(x,y+38,w,68);
            foot.SetBounds(x,y+109,w,43);
        }
        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);
            if(stages==null)return;
            int gap=24,n=stages.Length,w=(body.Width-gap*(n-1))/n;
            int h=Math.Min(78,foot.Top-body.Bottom-24),y=(foot.Top+body.Bottom-h)/2;
            if(w<1||h<12)return;
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            var flags=TextFormatFlags.NoPrefix|TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine;
            for(int i=0;i<n;i++){
                var rect=new Rectangle(body.Left+(w+gap)*i,y,w,h);
                Palette.Round(g,rect,8,Color.White,Palette.InputBorder);
                TextRenderer.DrawText(g,Locale.T(stages[i]),body.Font,rect,Palette.Primary,flags);
                if(i<n-1)TextRenderer.DrawText(g,"→",heading.Font,new Rectangle(rect.Right,y,gap,h),Palette.Muted,flags);
            }
        }
        internal void ShowGuide(string title,string text,string action,string[] flow=null){
            stages=flow;Arrange();Invalidate();
            heading.Text=title;body.Text=text;foot.Text=action;
        }
    }
    internal sealed class DiagnosticCard:SurfaceCard
    {
        readonly Label title;
        readonly Label[] lines=new Label[3];
        internal string Details="";
        internal int Issues;
        internal DiagnosticCard(){
            Size=new Size(480,122);
            title=Ui.L(this,"核对提示",16,6,348,30,10.5f,true);title.Anchor=Ui.Wide;
            for(int i=0;i<lines.Length;i++){
                lines[i]=Ui.L(this,"",17,37+21*i,448,21);
                lines[i].Anchor=Ui.Wide;
            }
            Ui.B(this,"全部提示",375,8,90,delegate{Locale.Message(FindForm(),Details,title.Text);},false,27).Anchor=Ui.Right;
        }
        internal void Set(IEnumerable<string> notes,IEnumerable<string> alerts,bool pending=false){
            var errors=alerts.Distinct().ToList();
            Issues=errors.Count;
            Accent=Issues>0?Palette.DangerInk:pending?Palette.WarnInk:Palette.OkInk;
            title.ForeColor=Accent;
            title.Text="核对提示  ·  "+(Issues>0?Issues.ToString(Number.Inv)+" 项标红":pending?"待核对":"热力校核通过");
            var rows=errors.Concat(notes).Where(x=>!string.IsNullOrEmpty(x)).Distinct().ToList();
            Details=string.Join("\r\n",rows.Select(x=>"•  "+x));
            for(int i=0;i<lines.Length;i++){
                lines[i].Text=i<rows.Count?"•  "+rows[i].Split('\r','\n')[0]:"";
                lines[i].ForeColor=i<Issues?Palette.DangerInk:Palette.Body;
            }
            Invalidate();
        }
    }
}
