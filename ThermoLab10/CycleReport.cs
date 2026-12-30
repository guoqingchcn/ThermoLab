using System;
using System.Linq;
using System.Drawing;
using System.Collections.Generic;

namespace RefpropQuery
{
    internal static class CycleReport
    {
        public static readonly Color[] Colors={Color.FromArgb(173,56,60),Color.FromArgb(211,103,27),Color.FromArgb(111,76,168),Color.FromArgb(22,117,176)};
        internal static Sheet Performance(CycleResult v)
        {
            var s=v.Spec;
            var t=new Sheet("部件","指标","结果","单位","说明");
            Action<string,string,double,string,string> add=(a,b,c,d,e)=>t.Add(a,b,c,d,e);
            add("整机","制冷 COP",v.COP,"1","制冷量 / 总电功率");
            add("整机","制热 COP",v.HP,"1","冷凝放热 / 总电功率");
            add("整机","制冷量",v.Cold,"kW","蒸发器吸热");
            add("整机","制热量",v.Heat,"kW","冷凝器放热");
            add("整机","总电功率",v.Total,"kW","压缩机 + 辅机");
            add("整机","辅机电功率",s.Aux,"kW","外置风机、水泵等");
            add("整机","质量流量",v.Flow,"kg/s","四部件共用");
            add("整机","质量流量",v.Flow*3600,"kg/h","");
            add("整机","能量残差",v.Residual,"kW","放热 − 吸热 − 工质压缩功率");
            add("整机","工质侧 COP",v.Cold/v.Work,"1","未计外部损失");
            add("整机","单位制冷量",v.Cold/v.Flow,"kJ/kg","h₁ − h₄");
            add("整机","单位容积制冷量",v.Cold/v.Flow*v.A.D,"kJ/m³","按吸气体积");
            add("整机","蒸发露点",v.Dew.T-273.15,"°C","蒸发器出口压力");
            add("整机","冷凝泡点",v.Bubble.T-273.15,"°C","冷凝器出口压力");
            if(s.Boundary==2){
                add("匹配","迭代次数",v.Iterations,"次","");
                add("匹配","最大 UA 偏差",100*v.MatchError,"%","相对给定值");
            }
            add("压缩机","压力比",v.Ratio,"1","排气绝压 / 吸气绝压");
            add("压缩机","排气温度",v.B.T-273.15,"°C","按等熵效率反算");
            add("压缩机","等熵比功",v.Ideal.H-v.A.H,"kJ/kg","h₂s − h₁");
            add("压缩机","实际比功",v.B.H-v.A.H,"kJ/kg","h₂ − h₁");
            add("压缩机","工质压缩功率",v.Work,"kW","绝热压缩");
            add("压缩机","输入电功率",v.Electric,"kW","不含辅机");
            add("压缩机","外部驱动损耗",v.Electric-v.Work,"kW","未计入冷凝器热负荷");
            add("压缩机","吸气体积流量",3600*v.Flow/v.A.D,"m³/h","");
            add("压缩机","每转排量",v.Displacement,"cm³/rev","按容积效率与转速换算");
            add("压缩机","所需理论输气量",3600*v.Flow/v.A.D*100/s.Vol,"m³/h","按容积效率换算");
            add("膨胀阀","节流压降",v.C.P-v.D.P,"kPa","阀前 − 阀后");
            add("膨胀阀","估算开度",v.Opening,"%",v.ValveNote!=""?v.ValveNote:Number.Valid(v.Opening)?"按同工况标定流量线性插值":"未提供阀门标定数据");
            add("膨胀阀","出口温度",v.D.T-273.15,"°C","等焓闪蒸");
            add("膨胀阀","闪蒸气质量分数",v.Quality*100,"%","两相区有效");
            add("膨胀阀","闪蒸气流量",v.Flow*v.Quality,"kg/s","");
            add("膨胀阀","阀后液体流量",v.Flow*(1-v.Quality),"kg/s","");
            add("膨胀阀","焓差",v.D.H-v.C.H,"kJ/kg","理想节流为零");
            add("膨胀阀","熵产率",v.Flow*(v.D.S-v.C.S)*1000,"W/K","绝热节流");
            foreach(bool ev in new[]{false,true}){
                var x=ev?v.Evap:v.Cond;var name=ev?"蒸发器":"冷凝器";
                add(name,"换热量",x.Duty,"kW",ev?"吸热":"放热");
                add(name,"气相段",x.Gas,"kW",ev?"过热":"去过热");
                add(name,"两相段",x.Latent,"kW",ev?"蒸发":"冷凝");
                add(name,"液相段",x.Liquid,"kW",ev?"预热":"过冷");
                add(name,"制冷剂压降",ev?s.DropE:s.DropC,"kPa","沿热负荷线性分配");
                add(name,"外侧入口",x.In,"°C","逆流");
                add(name,"外侧出口",x.Out,"°C","恒热容流率");
                add(name,"最小温差",x.Pinch,"K","分段采样，含相区分界");
                add(name,"所需 UA",x.UA,"kW/K","各段热负荷 / 对数平均温差之和");
            }
            foreach(string note in v.Notes)t.Add("提示",note,"","","");
            return t;
        }
        internal static Sheet States(CycleResult v,bool all){
            var t=new Sheet("状态 / 过程","温度 °C","绝压 kPa","比焓 kJ/kg","比熵 kJ/(kg·K)","密度 kg/m³","干度 kg/kg","相态","外侧 °C","换热进度 %");
            Action<string,StatePoint,double,double> add=(name,p,temp,f)=>
                t.Add(name,Math.Abs(p.T-273.15)<1e-9?0:p.T-273.15,p.P,p.H,p.S,p.D,p.Q>=0&&p.Q<=1?p.Q:double.NaN,p.Phase,temp,f);
            if(!all){
                var points=new[]{v.A,v.B,v.C,v.D,v.Ideal,v.Dew,v.Bubble};
                var names=new[]{"1  吸气","2  排气","3  阀前","4  阀后","2s  等熵排气","蒸发露点","冷凝泡点"};
                for(int i=0;i<points.Length;i++)add(names[i],points[i],double.NaN,double.NaN);
            }else for(int i=0;i<4;i++){
                var x=i==1?v.Cond:i==3?v.Evap:null;
                for(int j=0;j<v.Paths[i].Count;j++)
                    add(CycleResult.Components[i]+"  "+j,v.Paths[i][j],x==null?double.NaN:x.Other[j],x==null?double.NaN:100*x.Fraction[j]);
            }
            return t;
        }
        internal static Sheet Sweep(int k,List<CycleRow> rows){
            var t=new Sheet(new[]{CycleSpec.Variables[k],"结果"}.Concat(CycleResult.Metrics).Concat(new[]{"估算阀开度 %","说明"}).ToArray());
            foreach(var row in rows){
                var r=row.Result;
                var data=new List<object>{row.X,r==null?"计算失败":!r.Feasible?"温差交叉":r.Notes.Count>0?"有提示":"正常"};
                data.AddRange(r==null?new object[CycleResult.Metrics.Length]:r.Values().Cast<object>());
                data.Add(r==null?double.NaN:r.Opening);
                data.Add(r==null?row.Error:string.Join(" ",r.Notes));
                t.Add(data.ToArray());
            }
            return t;
        }
        internal static Sheet Full(CycleResult v,Fluid fluid,Sheet scan){
            var s=v.Spec;
            var table=new Sheet("类别","项目 / 过程","数值或温度","单位或绝压","说明或比焓","比熵","密度","干度","相态","外侧温度","换热进度","扫描 11","扫描 12","扫描 13","扫描 14","扫描 15","扫描 16","扫描 17","开度","信息");
            table.Add("工质",fluid.Code,fluid.Formula,fluid.ReportDescription);
            table.Add("判定",v.Feasible?"换热温差为正":"温差交叉，设定负荷不可实现","单级稳态，工质侧压缩功与外部电功分开计算");
            table.Add("输入",CycleSpec.Boundaries[s.Boundary],s.Low,s.High,"蒸发 / 冷凝侧设定或初值");
            table.Add("输入",CycleSpec.Modes[s.Mode],s.Target);
            if(!string.IsNullOrWhiteSpace(s.ValveData)){
                table.Add("阀标定","工质文件",s.ValveFluid);
                table.Add("阀标定","阀前后绝压 kPa",s.ValveHigh,s.ValveLow,"阀前温度 °C",s.ValveTemperature-273.15);
                foreach(var pair in CycleSolver.ValveCurve(s.ValveData))table.Add("阀标定","开度 % / 流量 kg/h",pair[0],pair[1]);
            }
            string[] keys={"过热 K","过冷 K","等熵效率 %","驱动效率 %","容积效率 %","转速 rpm","辅机 kW","蒸发压降 kPa","冷凝压降 kPa","蒸发外侧入口 °C","冷凝外侧入口 °C","蒸发热容流率 kW/K","冷凝热容流率 kW/K","指定蒸发 UA kW/K","指定冷凝 UA kW/K"};
            double[] val={s.SH,s.SC,s.Isen,s.Drive,s.Vol,s.Rpm,s.Aux,s.DropE,s.DropC,s.Source,s.Sink,s.CE,s.CC,s.UE,s.UC};
            for(int i=0;i<(s.Boundary==2?15:13);i++)table.Add("输入",keys[i],val[i]);
            Action<string,Sheet> append=(title,part)=>{
                table.Add(new object[]{title}.Concat(part.Header).ToArray());
                foreach(var row in part.Rows)table.Add(new object[]{title}.Concat(row).ToArray());
            };
            append("性能",Performance(v));append("状态点",States(v,false));append("分段",States(v,true));
            if(scan!=null)append("变工况",scan);
            return table;
        }
        internal static void Diagram(Plot p,CycleResult v,int mode){
            bool ts=mode==4;
            p.Lines.Clear();p.LogY=mode==3;
            p.Caption=v.Spec.Code+"    /    "+(ts?"T–s":"lg P–h")+"    /    COP "+Number.Show(v.COP,5);
            p.XName=ts?"比熵 (kJ/(kg·K))":"比焓 (kJ/kg)";
            p.YName=ts?"温度 (°C)":"绝压 (kPa)  ·  对数刻度";
            Func<StatePoint,XY> point=a=>new XY{X=ts?a.S:a.H,Y=ts?a.T-273.15:Math.Log10(a.P),Note=a.Phase+"    "+Number.Show(a.T-273.15,5)+" °C    "+Number.Show(a.P,6)+" kPa"};
            if(v.Dome!=null)foreach(var edge in v.Dome.Tracks){
                var line=new Curve{Title="饱和边界",Color=Color.FromArgb(141,165,179),Width=1.5f};
                bool gap=false;
                foreach(var a in edge.States){
                    if(a==null){gap=true;continue;}
                    var z=point(a);z.Break=gap;gap=false;line.Points.Add(z);
                }
                p.Lines.Add(line);
            }
            for(int i=0;i<4;i++){
                var line=new Curve{Title=CycleResult.Components[i],Color=Colors[i],Width=2.8f,Arrows=true,SingleArrow=true};
                line.Points.AddRange(v.Paths[i].Select(point));
                var z=line.Points[0];z.Label=(i+1).ToString(Number.Inv);z.LabelSide=new[]{1,0,2,3}[i];line.Points[0]=z;p.Lines.Add(line);
            }
            var ideal=new Curve{Title="等熵终点",Color=Ui.Muted,Marked=true};
            var ip=point(v.Ideal);ip.Label="2s";ip.LabelSide=2;ideal.Points.Add(ip);p.Lines.Add(ideal);
            p.Reset();
        }
        internal static void Temperature(Plot p,CycleResult v,bool ev){
            var x=ev?v.Evap:v.Cond;
            p.LogY=false;p.Lines.Clear();
            p.Caption=v.Spec.Code+"    /    "+(ev?"蒸发器":"冷凝器")+"  逆流换热";
            p.XName="沿制冷剂流向累计换热量 (kW)";p.YName="温度 (°C)";
            var a=new Curve{Title="制冷剂",Width=2.5f,Color=Colors[ev?3:1]};
            var b=new Curve{Title="二次流体  ←",Width=2,Color=Ui.Teal};
            for(int i=0;i<x.Fraction.Count;i++){
                double q=x.Duty*x.Fraction[i];
                a.Points.Add(new XY{X=q,Y=v.Paths[ev?3:1][i].T-273.15});
                b.Points.Add(new XY{X=q,Y=x.Other[i]});
            }
            p.Lines.Add(a);p.Lines.Add(b);p.Reset();
        }
    }
}
