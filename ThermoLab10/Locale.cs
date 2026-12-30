using System;
using System.IO;
using System.Drawing;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows.Forms;

namespace RefpropQuery
{
    // Keep Chinese source strings, domain values and persisted identifiers independent of presentation.
    internal static class Locale
    {
        internal static bool English;
        static readonly Dictionary<string,string> words=new Dictionary<string,string>(StringComparer.Ordinal);
        static Dictionary<char,string[]> phrases;
        static readonly ConditionalWeakTable<object,Binding> bindings=new ConditionalWeakTable<object,Binding>();
#if CHECKS
        internal static readonly HashSet<string> Missing=new HashSet<string>();
#endif
        static Locale(){
            using(var reader=new StreamReader(typeof(Locale).Assembly.GetManifestResourceStream("ThermoLab.English.tsv"),Encoding.UTF8)){
                string line;
                while((line=reader.ReadLine())!=null){
                    int split=line.IndexOf('\t');
                    if(split>0)words.Add(line.Substring(0,split),line.Substring(split+1));
                }
            }
        }
        internal static void Register(IEnumerable<Fluid> fluids){
            if(phrases!=null)return;
            foreach(var f in fluids.Where(f=>!f.Custom&&!f.Mix&&!String.IsNullOrEmpty(f.Chinese)))
                if(Chinese(f.Chinese)&&!words.ContainsKey(f.Chinese))words[f.Chinese]=String.IsNullOrWhiteSpace(f.English)?f.Code:f.English;
            phrases=words.Keys.GroupBy(s=>s[0]).ToDictionary(g=>g.Key,g=>g.OrderByDescending(v=>v.Length).ToArray());
        }
        static bool Chinese(string s){return s.Any(c=>c>='\u3400'&&c<='\u9fff');}
        internal static string T(string s){
            if(!English||String.IsNullOrEmpty(s)||!Chinese(s))return s;
            string result;
            if(words.TryGetValue(s,out result))return result;
            var b=new StringBuilder();
            bool last=false;
            for(int i=0;i<s.Length;){
                string[] choices;
                string key=null;
                if(phrases!=null&&phrases.TryGetValue(s[i],out choices))
                    foreach(var v in choices)if(v.Length<=s.Length-i&&String.CompareOrdinal(s,i,v,0,v.Length)==0){key=v;break;}
                string part=key==null?s[i].ToString():words[key];
                if((last||key!=null)&&b.Length>0&&part.Length>0&&Char.IsLetterOrDigit(b[b.Length-1])&&Char.IsLetterOrDigit(part[0]))b.Append(' ');
                b.Append(part);
                last=key!=null;
                i+=key==null?1:key.Length;
            }
            result=b.ToString().Replace("（","(").Replace("）",")").Replace("，",", ").Replace("。",". ").Replace("：",": ").Replace("、",", ").Replace("？","?").Replace("；","; ");
#if CHECKS
            if(Chinese(result))lock(Missing)Missing.Add(s.Trim().Replace("\r","").Replace("\n"," / "));
#endif
            return result;
        }
        sealed class Binding
        {
            internal string Source,Display,Hint,AccessibleSource,AccessibleDisplay;
            internal ToolTip Tips;
            internal bool Busy,Bound;
            internal string Render(string value){
                if(value!=Display)Source=value;
                return Display=T(Source);
            }
            internal void Apply(Control c){
                if(Busy||c.IsDisposed)return;
                Busy=true;
                try{
                    string text=Render(c.Text);
                    if(c.Text!=text)c.Text=text;
                }finally{Busy=false;}
            }
        }
        static Binding State(object key){return bindings.GetValue(key,k=>new Binding());}
        internal static string Option(ComboBox box){
            return box.SelectedItem==null?box.Text:box.SelectedItem.ToString();
        }
        internal static string Raw(Control c){
            Binding binding;
            return bindings.TryGetValue(c,out binding)&&binding.Display==c.Text?binding.Source:c.Text;
        }
        internal static void Tip(ToolTip tips,Control c,string text){
            var b=State(c);b.Hint=text;b.Tips=tips;tips.SetToolTip(c,T(text));
        }
        internal static string FileTitle(string title){
            return String.Join("-",T(title).Split(Path.GetInvalidFileNameChars()));
        }
        internal static void Header(DataGridViewColumn col){
            var grid=col.DataGridView as Grid;
            var state=State(col);
            string text;
            if(grid!=null&&grid.Data!=null&&col.Index>=0&&col.Index<grid.Data.Header.Length){
                state.Source=grid.Data.Header[col.Index];
                text=state.Display=grid.Data.Heading(col.Index);
            }else text=state.Render(col.HeaderText);
            if(text!=col.HeaderText)col.HeaderText=text;
        }
        internal static string RawHeader(DataGridViewColumn col){return State(col).Source??col.HeaderText;}
        internal static void Bind(Control c){
            if(c.IsDisposed)return;
            var b=State(c);
            bool first=!b.Bound;
            b.Bound=true;
            if(!String.IsNullOrEmpty(c.AccessibleName)){
                if(c.AccessibleName!=b.AccessibleDisplay)b.AccessibleSource=c.AccessibleName;
                c.AccessibleName=b.AccessibleDisplay=T(b.AccessibleSource);
            }
            if(c is Label||c is ButtonBase||c is Form||c is GroupBox){
                if(c is CheckBox)((CheckBox)c).UseMnemonic=false;
                if(first)c.TextChanged+=delegate{b.Apply(c);};
                b.Apply(c);
            }
            if(b.Tips!=null)b.Tips.SetToolTip(c,T(b.Hint));
            var grid=c as DataGridView;
            if(grid!=null){
                foreach(DataGridViewColumn col in grid.Columns)Header(col);
                if(grid is Grid)((Grid)grid).QueueFit();
                grid.Invalidate();
                return;
            }
            var list=c as ListControl;
            if(list!=null&&list.Name!="Language"&&list.Name!="UserNames"){
                if(first){
                    list.FormattingEnabled=true;
                    list.Format+=delegate(object sender,ListControlConvertEventArgs e){if(e.Value is string||e.Value is Fluid||e.Value is Property)e.Value=T(Convert.ToString(e.Value));
                        var fluid=e.ListItem as Fluid;
                        if(English&&fluid!=null&&list is Candidates&&TextRenderer.MeasureText((string)e.Value,c.Font).Width>c.Width-42)
                            e.Value=fluid.Code;};
                }
                if(list is Choice)((Choice)list).RefreshText();
                if(list is Candidates)((Candidates)list).RefreshText();
                list.Invalidate();
            }
            if(first&&(c is Panel||c is Form||c is UserControl||c is GroupBox))
                c.ControlAdded+=delegate(object sender,ControlEventArgs e){Bind(e.Control);};
            foreach(Control child in c.Controls)Bind(child);
            c.Invalidate();
        }
        internal static ContextMenuStrip Menu(){
            var menu=new ContextMenuStrip();
            menu.Opening+=delegate{TranslateMenu(menu.Items);};
            return menu;
        }
        static void TranslateMenu(ToolStripItemCollection items){
            foreach(ToolStripItem item in items){
                item.Text=State(item).Render(item.Text);
                var sub=item as ToolStripDropDownItem;
                if(sub!=null&&sub.HasDropDownItems)TranslateMenu(sub.DropDownItems);
            }
        }
        internal static DialogResult Message(IWin32Window window,string body,string caption,MessageBoxButtons buttons=MessageBoxButtons.OK,
            MessageBoxIcon icon=MessageBoxIcon.None,MessageBoxDefaultButton button=MessageBoxDefaultButton.Button1){
            return MessageBox.Show(window,T(body),T(caption),buttons,icon,button);
        }
    }
    internal sealed class Choice:ComboBox
    {
        bool reloading;
        protected override void OnDropDown(EventArgs e){
            int widest=Width;
            foreach(object item in Items)
                widest=Math.Max(widest,TextRenderer.MeasureText(GetItemText(item),Font).Width+SystemInformation.VerticalScrollBarWidth+10);
            DropDownWidth=Math.Min(widest,Screen.FromControl(this).WorkingArea.Width);
            base.OnDropDown(e);
        }
        internal void RefreshText(){
            reloading=true;
            try{RefreshItems();}finally{reloading=false;}
        }
        protected override void OnSelectedIndexChanged(EventArgs e){if(!reloading)base.OnSelectedIndexChanged(e);}
        protected override void OnTextChanged(EventArgs e){if(!reloading)base.OnTextChanged(e);}
    }
    internal sealed class Candidates:CheckedListBox
    {
        bool reloading;
        protected override void OnItemCheck(ItemCheckEventArgs e){if(!reloading)base.OnItemCheck(e);}
        internal void RefreshText(){
            reloading=true;
            try{RefreshItems();}finally{reloading=false;}
        }
    }
}
