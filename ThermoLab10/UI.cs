using System;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;
using System.IO;

namespace RefpropQuery
{
    // Paint the dividers after the native cell, including on partial hover/scroll redraws.
    internal class TableView : DataGridView
    {
        internal TableView(){
            DoubleBuffered=true;
            CellBorderStyle=DataGridViewCellBorderStyle.None;
            GridColor=Color.FromArgb(218,226,237);
        }
        protected override void OnColumnAdded(DataGridViewColumnEventArgs e){
            base.OnColumnAdded(e);
            Locale.Header(e.Column);
        }
        protected override void OnCellFormatting(DataGridViewCellFormattingEventArgs e){
            base.OnCellFormatting(e);
            if(e.Value is string&&e.ColumnIndex>=0&&Columns[e.ColumnIndex].ReadOnly)
                {
                    var grid=this as Grid;
                    e.Value=grid!=null&&grid.Data!=null?grid.Data.Display(e.ColumnIndex,e.Value):Locale.T((string)e.Value);
                }
        }
        protected override void OnCellPainting(DataGridViewCellPaintingEventArgs e){
            if(e.RowIndex<0||e.ColumnIndex<0){base.OnCellPainting(e);return;}
            var box=e.CellBounds;
            // A partial bottom row can otherwise show only the upper half of a
            // number. Keep its dividers and background until the text fits.
            int bottom=HorizontalScrollBar.Visible?HorizontalScrollBar.Top:ClientSize.Height;
            if(ReadOnly&&box.Bottom>bottom&&box.Top+(box.Height+e.CellStyle.Font.Height)/2+1>bottom){
                e.Paint(e.ClipBounds,e.PaintParts & ~(DataGridViewPaintParts.ContentForeground|DataGridViewPaintParts.ContentBackground));
            }else{
                base.OnCellPainting(e);
                if(!e.Handled)e.Paint(e.ClipBounds,e.PaintParts);
            }
            using(var line=new Pen(GridColor)){
                var state=e.Graphics.Save();
                e.Graphics.SetClip(e.ClipBounds,System.Drawing.Drawing2D.CombineMode.Intersect);
                e.Graphics.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.None;
                e.Graphics.DrawLine(line,box.Left,box.Bottom-1,box.Right-1,box.Bottom-1);
                e.Graphics.DrawLine(line,box.Right-1,box.Top,box.Right-1,box.Bottom-1);
                if(e.ColumnIndex==0)e.Graphics.DrawLine(line,box.Left,box.Top,box.Left,box.Bottom-1);
                e.Graphics.Restore(state);
            }
            e.Handled=true;
        }
    }
    internal class Grid : TableView
    {
        public Sheet Data;
        public int Digits=9;
        public Grid()
        {
            DoubleBuffered=true;
            BackgroundColor=Color.White;
            BorderStyle=BorderStyle.None;
            AllowUserToAddRows=AllowUserToDeleteRows=AllowUserToResizeRows=false;
            RowHeadersVisible=false; ReadOnly=true;
            EnableHeadersVisualStyles=false;
            ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            ColumnHeadersHeight=38;
            ColumnHeadersBorderStyle=DataGridViewHeaderBorderStyle.None;
            ColumnHeadersDefaultCellStyle=new DataGridViewCellStyle { BackColor=Ui.Pale, ForeColor=Palette.Tab,
                SelectionBackColor=Ui.Pale, SelectionForeColor=Palette.Tab, Font=Ui.Face(9,true), Padding=new Padding(8,0,6,0) };
            DefaultCellStyle=new DataGridViewCellStyle { BackColor=Color.White, ForeColor=Palette.Body, Font=Ui.Face(9.5f),
                SelectionBackColor=Ui.Mint, SelectionForeColor=Ui.Ink, Padding=new Padding(8,0,6,0) };
            RowTemplate.Height=36;
            int hover=-1;
            Scroll+=delegate{hover=-1;Invalidate();QueueFit();};
            VisibleChanged+=delegate{QueueFit();};
            SizeChanged+=delegate{QueueFit();};
            RowsRemoved+=delegate{hover=-1;};
            CellMouseEnter+=(s,e)=>{if(e.RowIndex==hover)return;int old=hover;hover=e.RowIndex;
                if(old>=0&&old<RowCount)InvalidateRow(old);if(hover>=0)InvalidateRow(hover);};
            MouseLeave+=delegate{int old=hover;hover=-1;if(old>=0&&old<RowCount)InvalidateRow(old);};
            CellFormatting+=(s,e)=>{
                if(e.RowIndex==hover&&e.CellStyle.BackColor==Color.White)e.CellStyle.BackColor=Palette.Hover;
                if(e.ColumnIndex<0||!(e.Value is string))return;
                var title=Locale.RawHeader(Columns[e.ColumnIndex]);
                if(!title.Contains("相态")&&!title.Contains("状态")&&!title.Contains("信息")&&title!="类型")return;
                string value=(string)e.Value;
                e.CellStyle.ForeColor=value.Contains("失败")||value.Contains("错误")||value.Contains("越界")?Palette.DangerInk:
                    value.Contains("警")||value.Contains("复核")||title.Contains("信息")&&value.Length>0?Palette.WarnInk:
                    value.Contains("两相")||value.Contains("气液")?Palette.Primary:Palette.OkInk;
            };
            VirtualMode=true;
            CellValueNeeded+=(s,e)=> {
                if(Data==null || e.RowIndex>=Data.Rows.Count || e.ColumnIndex>=Data.Rows[e.RowIndex].Length) return;
                object v=Data.Rows[e.RowIndex][e.ColumnIndex];
                e.Value=v is double ? Number.Show((double)v,Digits) : v;
            };
            ClipboardCopyMode=DataGridViewClipboardCopyMode.EnableWithoutHeaderText;
        }
        // Measure only the rows on screen, even for large virtual batches. Defer until
        // the view has applied its numeric fonts, frozen columns and final bounds.
        bool fitPending;
        internal void QueueFit(){
            if(fitPending||Data==null||!Visible||!IsHandleCreated||Disposing||IsDisposed)return;
            fitPending=true;
            BeginInvoke(new Action(delegate{
                try{
                    if(Data==null||!Visible||Disposing||IsDisposed||ColumnCount==0)return;
                    foreach(DataGridViewColumn col in Columns){
                        if(!col.Visible)continue;
                        bool fill=col.AutoSizeMode==DataGridViewAutoSizeColumnMode.Fill;
                        int preferred=col.GetPreferredWidth((fill||col.Frozen)&&RowCount<=100?
                            DataGridViewAutoSizeColumnMode.AllCells:DataGridViewAutoSizeColumnMode.DisplayedCells,true);
                        int limit=col.Frozen?Math.Max(150,ClientSize.Width/3):8192;
                        int width=Math.Min(preferred,limit);
                        // A sibling's new minimum can shrink a previously fitting fill column.
                        if(fill){
                            if(width>col.MinimumWidth)col.MinimumWidth=width;
                        }else if(width>col.Width)col.Width=width;
                    }
                }finally{fitPending=false;}
            }));
        }
        public void Bind(Sheet data,params int[] sizes)
        {
            SuspendLayout();
            RowCount=0; Columns.Clear(); Data=data;
            if(data!=null)
            {
                for(int i=0;i<data.Header.Length;i++)
                {
                    int w=i<sizes.Length?sizes[i]:Math.Max(142,TextRenderer.MeasureText(data.Header[i],ColumnHeadersDefaultCellStyle.Font).Width+28);
                    var col=new DataGridViewTextBoxColumn { Name="C"+i, HeaderText=data.Header[i], SortMode=DataGridViewColumnSortMode.NotSortable };
                    if (w<0) { col.AutoSizeMode=DataGridViewAutoSizeColumnMode.Fill; col.FillWeight=-w; col.MinimumWidth=95; }
                    else col.Width=w;
                    Columns.Add(col);
                }
                RowCount=data.Rows.Count;
                ClearSelection();
            }
            ResumeLayout();QueueFit();
        }
        // Reserve a stable identifier when scrolling very wide engineering tables.
        // Measure values in QueueFit without rounding or altering the exported sheet.
        public void BindEngineering(Sheet sheet,int keys){
            if(sheet==null){Bind(null);return;}
            if(!engineeringStyle){
                engineeringStyle=true;
                DefaultCellStyle=new DataGridViewCellStyle(DefaultCellStyle){
                    Font=Ui.Face(9),Padding=new Padding(2,0,2,0)
                };
                ColumnHeadersDefaultCellStyle=new DataGridViewCellStyle(ColumnHeadersDefaultCellStyle){
                    Font=Ui.Face(8.75f,true),Padding=new Padding(2,0,2,0)
                };
            }
            var widths=Enumerable.Range(0,sheet.Header.Length).Select(i=>i<keys?42:-1).ToArray();
            Bind(sheet,widths);
            for(int i=0;i<Columns.Count;i++){
                var col=Columns[i];
                if(i<keys)col.Frozen=true;
                else col.MinimumWidth=42;
                if(sheet.Rows.Count>0&&sheet.Rows[0][i] is double){
                    col.DefaultCellStyle.Alignment=DataGridViewContentAlignment.MiddleRight;
                    col.HeaderCell.Style.Alignment=DataGridViewContentAlignment.MiddleRight;
                }
            }
        }
        bool engineeringStyle;
        public void Numeric(int i)
        {
            Columns[i].DefaultCellStyle.Alignment=DataGridViewContentAlignment.MiddleRight;
            Columns[i].HeaderCell.Style.Alignment=DataGridViewContentAlignment.MiddleRight;
            Columns[i].DefaultCellStyle.Font=Ui.Numeric;
            Columns[i].DefaultCellStyle.ForeColor=Ui.Teal;
        }
    }
    internal static class Ui
    {
        public static readonly Color Ink=Palette.Ink, Muted=Palette.Muted, Teal=Palette.Primary,
            Mint=Palette.PrimarySoft, Line=Palette.Border, Pale=Palette.HeaderFill, Nav=Palette.Surface;
        public static Font Face(float size,bool bold=false) { return new Font("Microsoft YaHei UI",size,bold?FontStyle.Bold:FontStyle.Regular); }
        public static readonly Font Numeric=new Font("Consolas",10.5f,FontStyle.Bold);
        public const AnchorStyles Wide=AnchorStyles.Left|AnchorStyles.Right|AnchorStyles.Top;
        public const AnchorStyles All=Wide|AnchorStyles.Bottom;
        public const AnchorStyles Right=AnchorStyles.Right|AnchorStyles.Top;
        public static T Put<T>(Control parent,T control,int x,int y,int w,int h,AnchorStyles anchor=AnchorStyles.Top|AnchorStyles.Left) where T:Control
        {
            control.SetBounds(x,y,w,h);
            parent.Controls.Add(control);
            control.Anchor=anchor;
            return control;
        }
        public static Label L(Control p,string t,int x,int y,int w,int h=26,float size=9,bool bold=false,Color? c=null)
        {
            return Put(p,new Label { UseMnemonic=false,Text=t, ForeColor=c??Muted, Font=Face(size,bold), AutoEllipsis=true,
                TextAlign=ContentAlignment.MiddleLeft,BackColor=Color.Transparent },x,y,w,h);
        }
        public static Button B(Control p,string t,int x,int y,int w,Action action,bool main=false,int h=33)
        {
            var b=Put(p,new ModernButton { Text=t, Font=Face(9.5f,true), FlatStyle=FlatStyle.Flat, BackColor=main?Teal:Color.White,
                ForeColor=main?Color.White:Palette.Body, Cursor=Cursors.Hand },x,y,w,h);
            b.FlatAppearance.BorderSize=0;
#if CHECKS
            b.Click+=delegate{action();};
#else
            b.Click+=delegate { try {action();} catch(Exception e) { Locale.Message(p.FindForm(),e.Message,"操作提示",MessageBoxButtons.OK,MessageBoxIcon.Information); } };
#endif
            return b;
        }
        public static ComboBox C(Control p,int x,int y,int w,params object[] options)
        {
            var c=Put(p,new Choice{FlatStyle=FlatStyle.Flat,BackColor=Color.White,DropDownStyle=ComboBoxStyle.DropDownList,IntegralHeight=false,DropDownHeight=310},x,y,w,28);
            c.Items.AddRange(options);
            if(options.Length>0)c.SelectedIndex=0;
            return c;
        }
        public static TextBox T(Control p,string t,int x,int y,int w)
        {
            return Put(p,new TextBox{Text=t},x,y,w,28);
        }
        public static Form Dialog(string title,int w,int h)
        {
            var f=new Form { Text=title, StartPosition=FormStartPosition.CenterParent, Font=Face(10), ForeColor=Ink, BackColor=Color.White,
                MinimizeBox=false,MaximizeBox=false, ShowInTaskbar=false,FormBorderStyle=FormBorderStyle.FixedDialog,KeyPreview=true,ClientSize=new Size(w,h) };
            f.Shown+=delegate{Locale.Bind(f);};
            f.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Escape)f.Close();};
#if CHECKS
            f.Opacity=0;
            f.Shown+=delegate{ Checks.Modal(f); };
#endif
            return f;
        }
        public static string[] Pairs={"TP","TD","PH","PS","PQ","TQ"};
        public static string[] PairLabels={"TP   温度 + 压力","TD   温度 + 密度","PH   压力 + 比焓","PS   压力 + 比熵","PQ   压力 + 干度","TQ   温度 + 干度"};
    }

    internal sealed partial class QueryForm
    {
        internal List<Fluid> Pick(IEnumerable<Fluid> initial,bool multi,bool mixturesOnly=false)
        {
            var selected=initial.ToList();
            using(var f=Ui.Dialog(multi?"选择对比工质":mixturesOnly?"选择要复制的混合工质":"工质目录",830,570))
            {
                var search=Ui.T(f,"",20,20,417);
                var category=Ui.C(f,448,20,154,"全部工质","纯流体","预定义混合物","★  我的收藏","自定义混合物");
                if(mixturesOnly){category.Items[0]="全部混合物";category.Items.RemoveAt(1);}
                var count=Ui.L(f,"",620,18,194,29,9,true,Ui.Teal);
                Ui.L(f,"支持中文名、英文名、化学式、CAS 号与制冷剂代号。双击行"+(multi?"可增删工质，首项为对比基准。":"可直接选择。"),18,54,792);
                var g=Ui.Put(f,new Grid { SelectionMode=DataGridViewSelectionMode.FullRowSelect, MultiSelect=false },20,88,790,361);
                List<Fluid> visible=null;
                var hint=Ui.L(f,"",18,452,792,44);
                Action filter=delegate {
                    var seq=mixturesOnly?all.Where(v=>v.Mix&&(category.SelectedIndex==0||category.SelectedIndex==1&&!v.Custom||category.SelectedIndex==2&&prefs.Stars.Contains(v.Code)||category.SelectedIndex==3&&v.Custom)):all.Where(v=>category.SelectedIndex==0 || category.SelectedIndex==1&&!v.Mix ||
                        category.SelectedIndex==2&&v.Mix&&!v.Custom || category.SelectedIndex==3&&prefs.Stars.Contains(v.Code) || category.SelectedIndex==4&&v.Custom);
                    visible=Fluid.Search(seq,search.Text).ToList();
                    var d=new Sheet(multi?"选中":"收藏","代号",Locale.English?"Name":"中文名称","化学式 / 组分",Locale.English?"Fluid file":"英文名称");
                    foreach(var v in visible)d.Add(multi?(selected.Contains(v)?"✓":""):(prefs.Stars.Contains(v.Code)?"★":""),v.Code,v.Chinese,v.Formula,Locale.English?v.FileName:v.English);
                    g.Bind(d,64,161,190,180,-1);
                    count.Text=visible.Count+" 项"+(multi?"    已选 "+selected.Count+" 项":"");
                    if(g.RowCount>0)g.CurrentCell=g[1,0];
                    hint.Text=multi?"已选    "+string.Join("   /   ",selected.Select(v=>v.Code)):"";
                    if(!multi&&visible.Count>0) hint.Text=visible[0].Alias;
                };
                Action accept=delegate {
                    if(multi && selected.Count<1) throw new Exception("请至少选择一种工质。");
                    if(!multi)
                    {
                        if(g.CurrentRow==null)return;
                        selected=new List<Fluid>{visible[g.CurrentRow.Index]};
                    }
                    f.DialogResult=DialogResult.OK;
                };
                Action toggle=delegate {
                    if(g.CurrentRow==null)return;
                    int i=g.CurrentRow.Index;
                    if(!multi){ accept();return; }
                    var item=visible[i];
                    if(!selected.Remove(item))selected.Add(item);
                    g.Data.Rows[i][0]=selected.Contains(item)?"✓":"";
                    g.InvalidateRow(i);
                    count.Text=visible.Count+" 项    已选 "+selected.Count+" 项";
                    hint.Text="已选    "+string.Join("   /   ",selected.Select(v=>v.Code));
                };
                category.SelectedIndexChanged+=delegate{filter();};search.TextChanged+=delegate{filter();};
                g.CellDoubleClick+=(s,e)=>{if(e.RowIndex>=0 && e.ColumnIndex!=0)toggle();};
                g.CellClick+=(s,e)=>{if(multi&&e.RowIndex>=0 && e.ColumnIndex==0)toggle();};
                g.SelectionChanged+=delegate{ if(!multi && g.CurrentRow!=null && g.CurrentRow.Index<visible.Count)hint.Text=visible[g.CurrentRow.Index].Alias; };
                Ui.B(f,multi?"添加 / 移除":"收藏 / 取消收藏",20,512,146,delegate{
                    if(multi)toggle();
                    else if(g.CurrentRow!=null){Favorite(visible[g.CurrentRow.Index]);filter();}
                });
                if(multi)Ui.B(f,"清空选择",178,512,108,delegate{selected.Clear();filter();});
                f.AcceptButton=Ui.B(f,"确定选择",678,511,132,accept,true);
                search.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Down)g.Focus();else if(e.KeyCode==Keys.Enter&&multi){toggle();e.SuppressKeyPress=true;}};
                filter();
                return f.ShowDialog(this)==DialogResult.OK?selected:null;
            }
        }

        internal void UnitDialog(){AdvancedUnits();}
    }
}
