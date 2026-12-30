using System;
using System.IO;
using System.Drawing;
using System.Windows.Forms;
using System.Linq;
using System.Collections.Generic;
using Tab=System.Collections.Generic.KeyValuePair<string,RefpropQuery.Sheet>;
using Chart=System.Collections.Generic.KeyValuePair<string,System.Drawing.Bitmap>;

namespace RefpropQuery
{
    internal sealed partial class QueryForm
    {
        void ReportDialog(){
            if(busy)return;
            using(var d=new SaveFileDialog{FileName="ThermoLab10_"+Locale.FileTitle(titles[page]),
                Filter=Locale.T("多表计算书与图表|*.xlsx|多页 PDF 计算书|*.pdf")+(page==9?Locale.T("|完整循环 CSV|*.csv"):"")}){
                if(d.ShowDialog(this)!=DialogResult.OK)return;
                ExportCurrent(d.FileName);
                Status("已导出    "+d.FileName);
            }
        }
        // Snapshot the same data and chart styles used by each view. Render a detached
        // plot at a fixed size so window dimensions never affect the printed figure.
        static void Picture(List<Chart> charts,string name,Plot source){
            if(source.Lines.Count==0)return;
            using(var p=new Plot{Width=950,Height=500,TypeSize=14,Dots=source.Dots,LogY=source.LogY,
                Categories=source.Categories,Ternary=source.Ternary,XName=source.XName,YName=source.YName,RName=source.RName,Caption=name}){
                p.Lines.AddRange(source.Lines);
                p.Reset();
                if(source.Ternary==null){
                    p.X.Min=source.X.Min;p.X.Max=source.X.Max;p.Y.Min=source.Y.Min;p.Y.Max=source.Y.Max;
                }
                var bitmap=new Bitmap(1900,1064);
                charts.Add(new Chart(name,bitmap));
                using(var g=Graphics.FromImage(bitmap)){g.ScaleTransform(2,2);p.Render(g,null,32);}
            }
        }
        void AdvancedReport(List<Tab> tabs,List<Chart> charts,Sheet summary){
            int prior=advView.SelectedIndex;
            var saved=advanced;
            if(prior==8&&comparisons!=null)advanced=comparisons[0].Result;
            if(advanced==null)throw new InvalidOperationException("请先计算当前构型。");
            summary.Add("基准工质",advFluid.Code);
            summary.Add("循环构型",advKind.Text);
            summary.Add("制冷 COP",advanced.COP);
            summary.Add("计算提示",string.Join("  ",advanced.Notes));
            try{
                if(comparisons!=null){
                    tabs.Add(new Tab("Drop-in 替代对标",DropInComparator.Matrix(comparisons,false)));
                    tabs.Add(new Tab("替代相对差",DropInComparator.Matrix(comparisons,true)));
                }
                for(int i=0;i<8;i++){
                    advView.SelectedIndex=i;DrawAdvanced();
                    if(advGrid.Data!=null&&advGrid.Data.Rows.Count>0&&i!=3&&i!=5)
                        tabs.Add(new Tab(advView.Text,advGrid.Data));
                    if(i>=3)Picture(charts,advView.Text,advPlot);
                }
            }finally{advanced=saved;advView.SelectedIndex=prior;DrawAdvanced();}
        }
        void DesignReport(List<Tab> tabs,List<Chart> charts,Sheet summary){
            int prior=designView.SelectedIndex;
            if(tables[designMode]==null)throw new InvalidOperationException("请先运行计算。");
            summary.Add("模型",designTitles[designMode]);
            summary.Add(designMode==0?"对标工质":"工质",designMode==0?benchmark.Text:designFluid.Code);
            summary.Add("计算摘要",reports[designMode]);
            if(designMode==1){
                summary.Add("分层与浮升力",tubeLayers.Checked?tubeOrientation.Text+" · 以入口密度液柱为压强基准":"关闭");
                summary.Add("模型提示",string.Join("  ",tubeResult.Notes));
            }
            tabs.Add(new Tab(designTitles[designMode],tables[designMode]));
            if(designMode==2)tabs.Add(new Tab("逐工况残差",MapResiduals()));
            if(designMode==0){
                var history=new Sheet(new[]{"评估序号","可行最优分"}.Concat(optimizer.Components.Select(n=>n+" 摩尔分数")).ToArray());
                for(int i=0;i<optimizer.History.Count;i++)
                    history.Add(new object[]{i+1,optimizer.History[i]}.Concat(optimizer.Compositions[i].Cast<object>()).ToArray());
                tabs.Add(new Tab("搜索历史",history));
            }else if(designMode==2){
                var inputs=new Sheet("蒸发 °C","冷凝 °C","实测 kg/s","实测 W","拟合 kg/s","拟合 W");
                foreach(var a in compressor.Data)inputs.Add(a[0],a[1],a[2],a[3],
                    compressor.Predict(a[0],a[1],0),compressor.Predict(a[0],a[1],1));
                tabs.Add(new Tab("样本与拟合",inputs));
            }
            try{
                for(int i=0;i<designView.Items.Count;i++){
                    designView.SelectedIndex=i;DrawDesign();
                    Picture(charts,designView.Text,designPlot);
                }
            }finally{designView.SelectedIndex=prior;}
        }
        void DynamicsReport(List<Tab> tabs,List<Chart> charts,Sheet summary){
            var d=dynamics[dynamicsIndex];var result=d.Result;
            if(result==null)throw new InvalidOperationException("请先运行计算。");
            summary.Add("模型",d.Tab.Text);summary.Add("计算摘要",result.Summary);summary.Add("说明",result.Note);
            for(int i=0;i<d.Boxes.Count;i++)if(d.Boxes[i].Enabled)summary.Add(d.Labels[i].Text,d.Get(i));
            var seen=new HashSet<Sheet>();
            foreach(var v in result.Views.OrderBy(x=>x.Draw!=null)){
                if(v.Data!=null&&seen.Add(v.Data))tabs.Add(new Tab(v.Title,v.Data));
                if(v.Draw!=null)using(var plot=new Plot{Dots=false}){
                    v.Draw(plot);plot.Reset();Picture(charts,v.Title,plot);
                }
            }
            if(result.Flash!=null){
                using(var plot=new Plot{XName="压缩级",YName="轴功率 kW",Dots=false}){
                    int i=0;
                    foreach(var m in new[]{result.Flash.Low,result.Flash.High}){
                        var c=new Curve{Title=i==0?"低压级":"高压级",Width=14,Color=plot.Colors[i++]};
                        c.Points.Add(new XY{X=i,Y=0});c.Points.Add(new XY{X=i,Y=m.Shaft,Label=Number.Show(m.Shaft,6)});
                        plot.Lines.Add(c);
                    }
                    plot.Reset();plot.X.Min=0;plot.X.Max=3;Picture(charts,"两级轴功率",plot);
                }
            }
        }
        internal void ExportReport(string path){
            var tabs=new List<Tab>();var charts=new List<Chart>();
            var summary=new Sheet("项目","工况与结果");
            summary.Add("工作台",titles[page]);summary.Add("焓熵参考态",prefs.ReferenceState);
            try{
                if(page==10)AdvancedReport(tabs,charts,summary);
                else if(page==11)DesignReport(tabs,charts,summary);
                else if(page==12)DynamicsReport(tabs,charts,summary);
                else throw new InvalidOperationException("请选择高级工作台。");
                if(path.EndsWith(".pdf",StringComparison.OrdinalIgnoreCase))
                    ReportExporter.ExportPdfReport(path,titles[page]+"    工程计算书",summary,charts,tabs);
                else{
                    tabs.Insert(0,new Tab("工况与概览",summary));
                    ReportExporter.ExportWorkbook(path,tabs,charts);
                }
            }finally{foreach(var item in charts)item.Value.Dispose();}
        }
    }
}
