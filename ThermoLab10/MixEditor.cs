using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace RefpropQuery
{
    internal sealed partial class QueryForm
    {
        Panel mixPanel;
        internal TextBox mixFilter;
        internal TextBox mixName;
        internal ListBox ingredients;
        internal DataGridView amounts;
        internal ComboBox mixBasis,recipes;
        Label total,editorInfo;
        bool preparingMix,defaultRecipeName;
        void InitMix()
        {
            var p=mixPanel=PagePanel();
            Ui.L(p,"保存的配方",0,3,95,27,10,true,Ui.Ink);
            recipes=Ui.C(p,103,3,223);recipes.Name="UserNames";
            RefreshRecipes();
            Ui.B(p,"加载",335,0,73,delegate{LoadRecipe();});
            Ui.B(p,"删除",415,0,71,DeleteRecipe);
            Ui.B(p,"从混合物复制",496,0,155,CopyMixture);
            Ui.B(p,"清空编辑区",660,0,135,delegate{Populate(new string[0],new double[0],true);mixName.Clear();});
            Ui.Put(p,new Panel{BackColor=Ui.Line},0,49,947,1,Ui.Wide);
            InitSafetyFilter(p);
            mixFilter=Ui.T(p,"",0,100,191);
            Ui.Put(p,new FramedInput(mixFilter),0,100,193,33);
            var reset=Ui.B(p,"×",198,100,38,delegate{mixFilter.Clear();mixFilter.Focus();});
            reset.AccessibleName="清空组分搜索";reset.Enabled=false;
            Ui.L(p,"搜索中文名、代号或化学式",0,134,236,25,9);
            mixFilter.AccessibleName="搜索纯流体";
            ingredients=Ui.Put(p,new ListBox{IntegralHeight=true,ItemHeight=44,DrawMode=DrawMode.OwnerDrawFixed,HorizontalScrollbar=false,BorderStyle=BorderStyle.FixedSingle},
                0,162,236,370,AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Bottom);
            Locale.Tip(tips,ingredients,"沸点为 101.325 kPa 下的正常沸点，仅显示目录中有记录的数值。");
            var add=Ui.B(p,"添加所选组分   →",0,550,236,AddIngredient,false,38);
            add.Anchor=AnchorStyles.Bottom|AnchorStyles.Left;
            ingredients.DrawItem+=(s,e)=>{
                if(e.Index<0||e.Index>=ingredients.Items.Count)return;
                var f=(Fluid)ingredients.Items[e.Index];var gwp=FluidSafety.Lookup(f.Code).Gwp;
                e.DrawBackground();
                bool selected=(e.State&DrawItemState.Selected)!=0;
                var bounds=Rectangle.Inflate(e.Bounds,-4,0);
                var flags=TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix;
                bounds.Height=22;
                string name=Locale.T(f.ToString());
                if(TextRenderer.MeasureText(name,ingredients.Font).Width>bounds.Width){
                    name=f.Code+"   "+f.Formula;
                    if(TextRenderer.MeasureText(name,ingredients.Font).Width>bounds.Width)name=f.Code;
                }
                TextRenderer.DrawText(e.Graphics,name,ingredients.Font,bounds,e.ForeColor,flags|TextFormatFlags.EndEllipsis);
                bounds.Y+=20;
                string note=Number.Valid(gwp)?"GWP "+Number.Show(gwp,5):"GWP —";
                if(f.NormalBoilingC.HasValue)note+="   沸点 "+Number.Show(f.NormalBoilingC.Value,5)+" °C";
                TextRenderer.DrawText(e.Graphics,Locale.T(note),total.Font,bounds,selected?e.ForeColor:Ui.Muted,flags|TextFormatFlags.EndEllipsis);
                e.DrawFocusRectangle();
            };
            int hoverIngredient=-1;
            ingredients.MouseMove+=(s,e)=>{
                int index=ingredients.IndexFromPoint(e.Location);
                if(hoverIngredient==index)return;
                hoverIngredient=index;
                var f=index<0?null:ingredients.Items[index] as Fluid;
                Locale.Tip(tips,ingredients,(f==null?"":f+"   "+f.Formula+"\r\n")+
                    "沸点为 101.325 kPa 下的正常沸点，仅显示目录中有记录的数值。");
            };
            ingredients.MouseLeave+=delegate{hoverIngredient=-1;};
            mixFilter.TextChanged+=delegate{reset.Enabled=mixFilter.TextLength>0;FilterIngredients();};
            mixFilter.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Enter){add.PerformClick();e.SuppressKeyPress=true;}};
            ingredients.DoubleClick+=delegate{add.PerformClick();};
            FilterIngredients();
            Ui.L(p,"配方名称",263,65,180);
            mixName=Ui.T(p,"",263,100,256);mixName.MaxLength=30;
            Ui.L(p,"输入基准",539,65,142);
            mixBasis=Ui.C(p,539,100,166,"质量百分比","摩尔百分比");
            Ui.B(p,"移除选中",719,97,104,delegate{
                if(amounts.CurrentRow!=null)amounts.Rows.RemoveAt(amounts.CurrentRow.Index);RefreshTotal();
            });
            amounts=Ui.Put(p,new TableView{
                BackgroundColor=Color.White,AllowUserToAddRows=false,AllowUserToDeleteRows=false,
                AllowUserToResizeRows=false,RowHeadersVisible=false,MultiSelect=false,
                AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill,BorderStyle=BorderStyle.None,
                EnableHeadersVisualStyles=false,
                EditMode=DataGridViewEditMode.EditOnEnter,
                ColumnHeadersDefaultCellStyle=new DataGridViewCellStyle{BackColor=Ui.Pale,ForeColor=Ui.Ink,Font=Ui.Face(9,true),Padding=new Padding(5,0,0,0)},
                DefaultCellStyle=new DataGridViewCellStyle{SelectionForeColor=Ui.Teal,SelectionBackColor=Ui.Mint,Padding=new Padding(6,0,0,0)}
            },263,138,684,239,Ui.Wide);
            amounts.ColumnHeadersHeight=35;amounts.RowTemplate.Height=33;
            string[] names={"代号","组分名称","输入比例 (%)","质量 (%)","摩尔 (%)"};
            for(int i=0;i<5;i++){
                amounts.Columns.Add("C"+i,names[i]);
                var col=amounts.Columns[i];col.SortMode=DataGridViewColumnSortMode.NotSortable;col.ReadOnly=i!=2;
                col.FillWeight=i==1?133:100;
            }
            amounts.Columns[2].DefaultCellStyle.BackColor=Color.FromArgb(255,247,221);
            amounts.Columns[2].DefaultCellStyle.Font=Ui.Numeric;
            amounts.CellEndEdit+=delegate{RefreshTotal();};
            total=Ui.L(p,"",263,387,402,32,10,true,Ui.Teal);total.Anchor=AnchorStyles.Left|AnchorStyles.Bottom;
            var normalize=Ui.B(p,"归一至 100%",679,386,144,()=>ConvertEditor(true));
            normalize.Anchor=AnchorStyles.Left|AnchorStyles.Bottom;
            editorInfo=Ui.L(p,"",263,425,677,67);
            editorInfo.Anchor=AnchorStyles.Left|AnchorStyles.Right|AnchorStyles.Bottom;
            var desc=Ui.L(p,"输入百分数或比例，保存时自动归一。修改已存配方时，请换用新名称以保留历史。",263,499,684,38);
            desc.Anchor=AnchorStyles.Left|AnchorStyles.Right|AnchorStyles.Bottom;
            var save=Ui.B(p,"保存并使用",263,550,171,delegate{CommitMix();},true,38);
            save.Anchor=AnchorStyles.Left|AnchorStyles.Bottom;
            var check=Ui.B(p,"换算并校验",445,550,150,()=>ConvertEditor(false),false,38);
            check.Anchor=AnchorStyles.Left|AnchorStyles.Bottom;
            var export=Ui.B(p,"导出配方",607,550,138,delegate{
                var c=ConvertEditor(false);
                var d=new Sheet("配方","组分","质量百分比 (%)","摩尔百分比 (%)","模型信息");
                d.KeepValues(0);
                for(int i=0;i<c.Names.Length;i++)d.Add(mixName.Text,c.Names[i],100*c.Mass[i],100*c.Mole[i],string.Join(" ",c.Notes));
                Export(d);
            },false,38);export.Anchor=AnchorStyles.Left|AnchorStyles.Bottom;
            mixBasis.SelectedIndexChanged+=delegate{
                if(preparingMix||amounts.Rows.Count<2)return;
                try{
                    var c=InputComposition(mixBasis.SelectedIndex!=0);
                    WriteAmounts(c,true);
                }catch(Exception e){
                    preparingMix=true;mixBasis.SelectedIndex=1-mixBasis.SelectedIndex;preparingMix=false;
                    Status(e.Message,true);
                }
            };
            total.Anchor=normalize.Anchor=AnchorStyles.Top|AnchorStyles.Left;
            editorInfo.Anchor=desc.Anchor=Ui.Wide;
            Action layout=delegate{
                int rows=Math.Max(1,amounts.RowCount),row=amounts.RowTemplate.Height;
                editorInfo.Height=p.Height<480?48:67;
                int reserved=amounts.Top+6+total.Height+2+editorInfo.Height+1+desc.Height+52;
                int available=Math.Max(row,p.Height-reserved-amounts.ColumnHeadersHeight-2);
                amounts.Height=amounts.ColumnHeadersHeight+Math.Min(rows,available/row)*row+2;
                total.Top=normalize.Top=amounts.Bottom+6;
                editorInfo.Top=total.Bottom+2;desc.Top=editorInfo.Bottom+1;
            };
            p.SizeChanged+=delegate{layout();};total.TextChanged+=delegate{layout();};
            p.VisibleChanged+=delegate{if(p.Visible)layout();};
            amounts.RowHeightChanged+=delegate{if(!preparingMix)layout();};
            Populate(new[]{"R32","R125"},new[]{.5,.5},true);
            mixName.TextChanged+=delegate{defaultRecipeName=false;};
            ResetRecipeName();
        }
        void ResetRecipeName(){
            mixName.Text=Locale.T("配方-01");
            defaultRecipeName=true;
        }
        void CopyMixture(){
            var chosen=Pick(new Fluid[0],false,true);
            if(chosen==null)return;
            var item=chosen[0];
            var c=RefpropNative.Describe(item.FileName);
            Populate(c.Names,c.Mole,false);mixName.Text=item.Code+Locale.T("-副本");
        }
        void FilterIngredients()
        {
            ingredients.BeginUpdate();ingredients.Items.Clear();
            ingredients.Items.AddRange(Fluid.Search(all.Where(f=>!f.Mix),mixFilter.Text+SafetyFilter()).Cast<object>().ToArray());
            if(ingredients.Items.Count>0)ingredients.SelectedIndex=0;ingredients.EndUpdate();
        }
        void RefreshRecipes()
        {
            recipes.Items.Clear();
            foreach(var r in prefs.Recipes)recipes.Items.Add(r.Name);
            if(recipes.Items.Count>0)recipes.SelectedIndex=0;
        }
        void AddIngredient()
        {
            var f=ingredients.SelectedItem as Fluid;if(f==null)return;
            if(amounts.RowCount>=20)throw new Exception("最多可选 20 种组分。");
            if(amounts.Rows.Cast<DataGridViewRow>().Any(r=>(string)r.Cells[0].Value==f.Code))throw new Exception("该组分已在列表中。");
            int i=amounts.Rows.Add(f.Code,f.Chinese,"1","","");
            amounts.CurrentCell=amounts[2,i];amounts.Focus();RefreshTotal();
        }
        void RefreshTotal()
        {
            if(preparingMix)return;
            double sum=0;
            foreach(DataGridViewRow row in amounts.Rows){
                double d;if(!Number.Try(Convert.ToString(row.Cells[2].Value,Number.Inv),out d)||d<0)sum=double.NaN;
                else sum+=d;
                row.Cells[3].Value=row.Cells[4].Value="";
            }
            editorInfo.ForeColor=Ui.Muted;
            editorInfo.Text="双击左侧组分添加，在浅黄色列中填写配比。可切换基准对照质量与摩尔组成。";
            if(page==6)FormatFluid();
            total.Text=amounts.RowCount+" 个组分     合计 "+Number.Show(sum,9)+" %";
        }
        internal void Populate(string[] codes,double[] values,bool mass)
        {
            preparingMix=true;
            try{
                amounts.Rows.Clear();mixBasis.SelectedIndex=mass?0:1;
                for(int i=0;i<codes.Length;i++){
                    var f=FindFluid(codes[i]);if(f==null||f.Mix)throw new Exception("未找到纯流体 "+codes[i]);
                    amounts.Rows.Add(f.Code,f.Chinese,Number.Show(100*values[i],15),"","");
                }
            }finally{preparingMix=false;}
            RefreshTotal();
            if(codes.Length>=2)try{ConvertEditor(false);}catch(Exception ex){editorInfo.Text=ex.Message;editorInfo.ForeColor=Color.Firebrick;}
        }
        Composition InputComposition(bool mass)
        {
            amounts.EndEdit();
            var rows=amounts.Rows.Cast<DataGridViewRow>().ToArray();
            var codes=rows.Select(r=>(string)r.Cells[0].Value).ToArray();
            var weights=rows.Select(r=>Number.Parse(Convert.ToString(r.Cells[2].Value,Number.Inv),"比例")).ToArray();
            if(weights.Any(v=>v<=0))throw new Exception("各组分比例须大于 0。未参与的组分请移除。");
            return RefpropNative.Describe(RefpropNative.Key(codes,weights,mass));
        }
        void WriteAmounts(Composition c,bool normalize)
        {
            if(normalize){
                for(int i=0;i<c.Names.Length;i++)amounts[2,i].Value=Number.Show(100*(mixBasis.SelectedIndex==0?c.Mass[i]:c.Mole[i]),15);
                RefreshTotal();
            }
            for(int i=0;i<c.Names.Length;i++){
                amounts[3,i].Value=Format(c.Mass[i]*100);amounts[4,i].Value=Format(c.Mole[i]*100);
            }
            string note=string.Join("\r\n",c.Notes);
            editorInfo.ForeColor=c.Notes.Length>0?Color.Firebrick:Ui.Teal;
            editorInfo.Text=FluidSafety.Weighted(c.Names,c.Mass).Summary+"\r\n摩尔质量 "+Format(c.M)+" g/mol    "+(note==""?"已完成配比换算，初始化时未收到模型警告。":note);
            if(page==6)Status(note!=""?"模型警告，点击查看完整信息。":"已按输入比例换算组成。",note!="",note);
        }
        internal Composition ConvertEditor(bool normalize)
        {
            var c=InputComposition(mixBasis.SelectedIndex==0);WriteAmounts(c,normalize);return c;
        }
        internal void CommitMix()
        {
            string name=mixName.Text.Trim();
            if(!Regex.IsMatch(name,@"^[\p{L}\p{N}][\p{L}\p{N}_. \-]{0,29}$"))
                throw new Exception("名称请用中英文或数字开头，可包含空格、点、短横线及下划线。");
            var c=ConvertEditor(true);
            var item=new Recipe{Name=name,Codes=c.Names,Mole=c.Mole};
            var existing=all.FirstOrDefault(f=>string.Equals(f.Code,name,StringComparison.OrdinalIgnoreCase));
            if(existing!=null){
                var saved=prefs.Recipes.FirstOrDefault(r=>r.Name==existing.Code);
                if(saved==null||!saved.Codes.SequenceEqual(c.Names)||!saved.Mole.Zip(c.Mole,(a,b)=>Math.Abs(a-b)<=1e-12*Math.Max(a,b)).All(equal=>equal))
                    throw new Exception("已有同名工质。请换一个配方名称。");
                Activate(existing);return;
            }
            prefs.Recipes.Add(item);
            try{prefs.Save();}catch{prefs.Recipes.Remove(item);throw;}
            var created=item.Item();all.Add(created);RefreshRecipes();recipes.SelectedItem=name;Activate(created);
        }
        void Activate(Fluid item){
            fluid=item;Info();ProFluidChanged();InvalidateBatch();Save();Go(0);
        }
        void LoadRecipe(){
            if(recipes.SelectedIndex<0)throw new Exception("尚无自定义配方。");
            var r=prefs.Recipes[recipes.SelectedIndex];mixName.Text=r.Name;
            Populate(r.Codes,r.Mole,false);
        }
        void DeleteRecipe()
        {
            if(recipes.SelectedIndex<0)return;
            var recipe=prefs.Recipes[recipes.SelectedIndex];var f=FindFluid(recipe.Name);
            if(Locale.Message(this,"删除配方 “"+f.Code+"” 及其关联的历史、收藏和标记点？","删除配方",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            if(cycleFluid==f){cycleFluid=FindFluid("R134A");prefs.Cycle=new CycleSpec();LoadCycle(prefs.Cycle);}
            ReplaceRecipeReferences(f);
            prefs.Recipes.Remove(recipe);prefs.Stars.Remove(f.Code);prefs.Pins.RemoveAll(a=>a.Fluid==f.Code);
            prefs.History.RemoveAll(h=>h.Fluid==f.Code||(h.Group??"").Split(',').Contains(f.Code));
            all.Remove(f);group.Remove(f);if(fluid==f)fluid=FindFluid("WATER")??all.First();if(group.Count==0)group.Add(fluid);
            ProFluidChanged();InvalidateBatch();RefreshRecipes();Info();Save();Status("已删除所选配方。");
        }
    }
}
