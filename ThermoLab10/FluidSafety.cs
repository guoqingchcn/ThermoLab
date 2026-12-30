using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text.RegularExpressions;

namespace RefpropQuery
{
    internal sealed class FluidSafety
    {
        // GWP100 screening basis: EPA AIM AR4 exchange values and AR4 ODS.
        // Unsaturated compounds and hydrocarbons: EU 2024/573 Annex II & VI
        // (AR6, WMO rounded zeros). ODP: Montreal Protocol, EPA SNAP for HCFO.
        // Groups: ASHRAE Handbook 2025 Ch.29. A blank group stays unassigned.
        static readonly Dictionary<string,FluidSafety> Table =
            new Dictionary<string,FluidSafety>(StringComparer.OrdinalIgnoreCase);
        internal readonly double Gwp, Odp;
        internal readonly string Group, Source;
        static readonly string[] Flames={"1","2L","2","3"};
        FluidSafety(double gwp,double odp,string group,string source)
        {
            Gwp=gwp; Odp=odp; Group=group; Source=source;
        }
        static void Add(string name,double gwp,string group,double odp=0,string source="AR4")
        {
            Table.Add(name,new FluidSafety(gwp,odp,group,source));
        }
        static FluidSafety()
        {
            Add("R32",675,"A2L"); Add("R125",3500,"A1"); Add("R134A",1430,"A1");
            Add("R143A",4470,"A2L"); Add("R152A",124,"A2"); Add("R227EA",3220,"A1");
            Add("R245FA",1030,"B1"); Add("R23",14800,"A1"); Add("R41",92,"未分级"); // ASHRAE 34-2024 Addendum i, Table 4-3
            Add("R1234YF",.501,"A2L",0,"AR6"); Add("R1234ZEE",1.37,"A2L",0,"AR6");
            Add("R1233ZDE",3.88,"A1",.00034,"AR6"); // Upper end of EPA SNAP ODP range. Add("R1336MZZZ",2.08,"A1",0,"AR6");
            Add("CO2",1,"A1",0,"基准"); Add("AMMONIA",0,"B2L",0,"AR6");
            Add("PROPANE",.02,"A3",0,"AR6"); Add("ISOBUTAN",0,"A3",0,"WMO 约值");
            Add("BUTANE",.006,"A3",0,"AR6"); Add("PROPYLEN",0,"A3",0,"WMO 约值");
            Add("ETHANE",.437,"A3",0,"AR6"); Add("WATER",0,"A1",0,"直接排放约定");
            Add("AIR",0,"A1",0,"直接排放约定"); Add("R22",1810,"A1",.055);
            Add("R12",10900,"A1",1); Add("R11",4750,"A1",1); Add("R123",77,"B1",.02);
            Blend("R410A","R32 R125",50,50);
            Blend("R407C","R32 R125 R134A",23,25,52);
            Blend("R404A","R125 R143A R134A",44,52,4);
            Blend("R507A","R125 R143A",50,50);
            Blend("R407A","R32 R125 R134A",20,40,40);
            Blend("R407F","R32 R125 R134A",30,30,40);
            Blend("R513A","R1234YF R134A",56,44);
            Blend("R450A","R134A R1234ZEE",42,58);
        }
        static void Blend(string code,string names,params double[] weights)
        {
            var info=Weighted(names.Split(' '),weights);
            Add(code,info.Gwp,"A1",info.Odp,info.Source);
        }
        internal static FluidSafety Lookup(string name)
        {
            FluidSafety data;
            return Table.TryGetValue(Path.GetFileNameWithoutExtension(name),out data)
                ? data : new FluidSafety(double.NaN,double.NaN,"未知","无数据");
        }
        internal static FluidSafety Weighted(string[] codes,double[] mass)
        {
            double total=mass.Sum(),g=0,o=0;
            if(codes.Length!=mass.Length||!(total>0)||!Number.Valid(total)||mass.Any(w=>w<0))
                throw new ArgumentException("无效质量组成。");
            var sources=new SortedSet<string>();
            bool toxic=false,unknown=false;
            int flame=-1;
            for(int i=0;i<codes.Length;i++){
                if(mass[i]==0)continue;
                var v=Lookup(codes[i]);
                g+=mass[i]*v.Gwp; o+=mass[i]*v.Odp;
                sources.Add(v.Source);
                int k=Array.IndexOf(Flames,v.Group != null && v.Group.Length > 1 ? v.Group.Substring(1) : "");
                unknown|=k<0; toxic|=v.Group!=null&&v.Group.StartsWith("B"); flame=Math.Max(flame,k);
            }
            string risk="组分上限 "+(flame<0?"":(toxic?"B":"A")+Flames[flame])+(unknown?" 含未定级组分":"");
            return new FluidSafety(g/total,o/total,risk,string.Join("+",sources));
        }
        internal static FluidSafety For(Fluid fluid)
        {
            if(!fluid.Custom)return Lookup(fluid.Code);
            try{
                var c=RefpropNative.Describe(fluid.FileName);
                return Weighted(c.Names,c.Mass);
            }catch(Exception){return Lookup("");}
        }
        internal string Summary {
            get{return "GWP100 "+Number.Show(Gwp,8)+" ("+Source+")   ODP "+Number.Show(Odp,6)+"   "+Group;}
        }
        internal static IEnumerable<Fluid> Filter(IEnumerable<Fluid> list,ref string text)
        {
            var match=Regex.Match(text,@"(?i)\bGWP(?:100)?\s*<\s*(\d+(?:\.\d+)?)");
            if(!match.Success)return list;
            double limit=0;
            if(!Number.Try(match.Groups[1].Value,out limit))return Enumerable.Empty<Fluid>();
            text=text.Remove(match.Index,match.Length);
            return list.Where(f=>For(f).Gwp<limit);
        }
    }
}
