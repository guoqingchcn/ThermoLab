using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace RefpropQuery
{
    internal sealed class Fluid
    {
        public string FileName, Code, Chinese, English, Formula, Key;
        internal double? NormalBoilingC;
        string alias;
        public string Alias { get { return FluidSafety.For(this).Summary+"    搜索 GWP<150 或 GWP<750\r\n"+alias; } set { alias=value; } }
        internal string ReportDescription { get { return FluidSafety.For(this).Summary+"    "+alias; } }
        public bool Custom { get { return FileName.StartsWith("@"); } }
        public bool Mix { get { return Custom || FileName.EndsWith(".MIX", StringComparison.OrdinalIgnoreCase); } }
        public override string ToString() { return Code + "   " + Chinese; }

        internal static string Normalize(string value)
        {
            const string subs = "₀₁₂₃₄₅₆₇₈₉";
            for (int i = 0; i < 10; i++) value = value.Replace(subs[i], (char)('0' + i));
            return Regex.Replace(value.ToUpperInvariant(), @"[\s_，,()\-·]+", "");
        }
        public static IEnumerable<Fluid> Search(IEnumerable<Fluid> list, string text)
        {
            list=FluidSafety.Filter(list,ref text);
            string key = Normalize(text);
            return list.Where(f => f.Key.Contains(key)).OrderBy(f => key == "" ? 0 :
                Normalize(f.Code) == key || f.Chinese == key || Normalize(f.Formula) == key ? 0 :
                Normalize(f.Code).StartsWith(key) || f.Chinese.StartsWith(key) ? 1 : 2);
        }
        public static List<Fluid> Read()
        {
            var names = Regex.Split(Names.Trim(), @"\s+").Select(v => v.Split('=')).ToDictionary(v => v[0], v => v[1]);
            var list = new List<Fluid>();
            foreach (var file in RefpropNative.Catalog())
            {
                var f = new Fluid { FileName = file, Code = Path.GetFileNameWithoutExtension(file).ToUpperInvariant() };
                var lines = File.ReadLines(Path.Combine(RefpropNative.Root, f.Mix ? "MIXTURES" : "FLUIDS", file)).Take(23).ToArray();
                string cn;
                f.Chinese = names.TryGetValue(f.Code, out cn) ? cn : f.Mix ? "混合制冷剂 " + f.Code : f.Code;
                if (f.Mix)
                {
                    f.English = lines[0].Trim();
                    f.Formula = string.Join(" / ", lines.Skip(3).TakeWhile(t => t.Trim().EndsWith(".FLD", StringComparison.OrdinalIgnoreCase))
                        .Select(t => Path.GetFileNameWithoutExtension(t.Trim())));
                    f.Alias = "混合物";
                }
                else
                {
                    var info = lines.Take(5).Select(s => s.Split('!')[0].Trim()).ToArray();
                    f.English = info[2];
                    f.Formula = info[3];
                    double triple,boiling;
                    if(lines.Length>7&&lines[7].IndexOf("normal boiling point",StringComparison.OrdinalIgnoreCase)>=0&&
                        Number.Try(lines[6].Split('!')[0].Trim(),out triple)&&Number.Try(lines[7].Split('!')[0].Trim(),out boiling)&&
                        boiling>0&&boiling>=triple)f.NormalBoilingC=boiling-273.15;
                    f.Alias = string.Join("  ", info[0], info[1], info[4], Regex.Match(lines[3], @"\{(.+?)\}").Groups[1].Value);
                }
                string extra;
                f.Key = Normalize(string.Join("|", f.Code, f.Chinese, f.English, f.Formula, f.alias,
                    Aliases.TryGetValue(f.Code, out extra) ? extra : ""));
                list.Add(f);
            }
            return list;
        }

        private static readonly Dictionary<string,string> Aliases = new Dictionary<string,string> {
            {"WATER","水蒸气|蒸汽|R718|shui"}, {"AIR","空气|kongqi"}, {"CO2","R744|二氧化碳|eryanghuatan"},
            {"AMMONIA","R717|氨气"}, {"PROPANE","R290|C3H8"}, {"METHANE","R50"}, {"NITROGEN","氮气|R728"},
            {"OXYGEN","氧气|R732"}, {"HYDROGEN","氢气|R702"}, {"ISOBUTAN","R600a|C4H10"},
            {"BUTANE","R600|C4H10"}, {"ETHANE","R170|C2H6"}, {"PROPYLEN","R1270|C3H6"}, {"ETHANOL","酒精|C2H5OH"}
        };
        private const string Names = @"
13BUTADIENE=1,3-丁二烯 1BUTENE=1-丁烯 1BUTYNE=1-丁炔 1PENTENE=1-戊烯 22DIMETHYLBUTANE=2,2-二甲基丁烷 23DIMETHYLBUTANE=2,3-二甲基丁烷 3METHYLPENTANE=3-甲基戊烷
ACETONE=丙酮 ACETYLENE=乙炔 AMMONIA=氨 ARGON=氩 BENZENE=苯 BUTANE=正丁烷 C11=正十一烷 C12=正十二烷 C16=正十六烷 C1CC6=甲基环己烷 C22=正二十二烷 C2BUTENE=顺-2-丁烯 C3CC6=正丙基环己烷
C4F10=全氟丁烷 C5F12=全氟戊烷 C6F14=全氟己烷 CF3I=三氟碘甲烷 CHLORINE=氯气 CHLOROBENZENE=氯苯 CO=一氧化碳 CO2=二氧化碳 COS=羰基硫 CYCLOBUTENE=环丁烯 CYCLOHEX=环己烷 CYCLOPEN=环戊烷 CYCLOPRO=环丙烷
D2=氘气 D2O=重水 D4=八甲基环四硅氧烷 D5=十甲基环五硅氧烷 D6=十二甲基环六硅氧烷 DEA=二乙醇胺 DECANE=正癸烷 DEE=乙醚 DMC=碳酸二甲酯 DME=二甲醚 EBENZENE=乙苯 EGLYCOL=乙二醇
ETHANE=乙烷 ETHANOL=乙醇 ETHYLENE=乙烯 ETHYLENEOXIDE=环氧乙烷 FLUORINE=氟气 H2S=硫化氢 HCL=氯化氢 HELIUM=氦 HEPTANE=正庚烷 HEXANE=正己烷 HYDROGEN=常氢 IBUTENE=异丁烯 IHEXANE=异己烷 IOCTANE=异辛烷 IPENTANE=异戊烷 ISOBUTAN=异丁烷 KRYPTON=氪
MD2M=十甲基四硅氧烷 MD3M=十二甲基五硅氧烷 MD4M=十四甲基六硅氧烷 MDM=八甲基三硅氧烷 MEA=单乙醇胺 METHANE=甲烷 METHANOL=甲醇 MLINOLEA=亚油酸甲酯 MLINOLEN=亚麻酸甲酯 MM=六甲基二硅氧烷 MOLEATE=油酸甲酯 MPALMITA=棕榈酸甲酯 MSTEARAT=硬脂酸甲酯 MXYLENE=间二甲苯
N2O=一氧化二氮 NEON=氖 NEOPENTN=新戊烷 NF3=三氟化氮 NITROGEN=氮 NONANE=正壬烷 NOVEC649=全氟己酮 OCTANE=正辛烷 ORTHOHYD=正氢 OXYGEN=氧 OXYLENE=邻二甲苯 PARAHYD=仲氢 PENTANE=正戊烷 PROPADIENE=丙二烯 PROPANE=丙烷 PROPYLEN=丙烯 PROPYLENEOXIDE=环氧丙烷 PROPYNE=丙炔 PXYLENE=对二甲苯
R11=三氯一氟甲烷 R1123=三氟乙烯 R113=三氯三氟乙烷 R114=二氯四氟乙烷 R115=一氯五氟乙烷 R116=六氟乙烷 R12=二氯二氟甲烷 R1216=六氟丙烯 R1224YDZ=顺-1-氯-2,3,3,3-四氟丙烯 R123=2,2-二氯-1,1,1-三氟乙烷 R1233ZDE=反-1-氯-3,3,3-三氟丙烯 R1234YF=2,3,3,3-四氟丙烯 R1234ZEE=反-1,3,3,3-四氟丙烯 R1234ZEZ=顺-1,3,3,3-四氟丙烯
R124=氯四氟乙烷 R1243ZF=3,3,3-三氟丙烯 R125=五氟乙烷 R13=一氯三氟甲烷 R1336MZZZ=顺-1,1,1,4,4,4-六氟-2-丁烯 R134A=1,1,1,2-四氟乙烷 R14=四氟甲烷 R141B=1,1-二氯-1-氟乙烷 R142B=1-氯-1,1-二氟乙烷 R143A=1,1,1-三氟乙烷 R150=1,2-二氯乙烷 R152A=1,1-二氟乙烷 R161=氟乙烷 R21=二氯一氟甲烷 R218=八氟丙烷 R22=一氯二氟甲烷 R227EA=七氟丙烷 R23=三氟甲烷
R236EA=1,1,1,2,3,3-六氟丙烷 R236FA=1,1,1,3,3,3-六氟丙烷 R245CA=1,1,2,2,3-五氟丙烷 R245FA=1,1,1,3,3-五氟丙烷 R32=二氟甲烷 R365MFC=1,1,1,3,3-五氟丁烷 R40=氯甲烷 R41=氟甲烷 RC318=八氟环丁烷 RE143A=甲基三氟甲醚 RE245CB2=甲基五氟乙醚 RE245FA2=三氟乙基二氟甲醚 RE347MCC=七氟丙基甲醚
SF6=六氟化硫 SO2=二氧化硫 T2BUTENE=反-2-丁烯 TOLUENE=甲苯 VINYLCHLORIDE=氯乙烯 WATER=水 XENON=氙
AIR=干空气 AMARILLO=阿马里洛天然气 EKOFISK=埃科菲斯克天然气 GLFCOAST=墨西哥湾沿岸天然气 HIGHCO2=高二氧化碳及氮含量天然气 HIGHN2=高氮天然气 NGSAMPLE=典型天然气";
    }
}
