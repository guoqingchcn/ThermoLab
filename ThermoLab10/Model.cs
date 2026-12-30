using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Serialization;

namespace RefpropQuery
{
    public class Record
    {
        public string Time, Fluid, Pair, Kind, Group;
        public double A, B;
        public double[] Scan;
    }
    public class Preferences
    {
        public bool EnglishUI = false;
        public bool EnableAdvanced = false;
        public bool AdvDerivativesAndVle = false;
        public bool AdvCycleTopologies = false;
        public bool AdvComponentsAndBlend = false;
        public bool AdvChargeAndDynamics = false;
        public bool AdvFlowsheetNetwork = false;
        public bool AdvSurrogateAndMaps = false;
        public int DefaultStartTab = 0;
        public bool CompactRows = false;
        public bool ParallelBatch = true;
        public bool AutoHealthCheck = true;
        public string ReferenceState="DEF";
        public CycleSpec Cycle=new CycleSpec();
        public List<Recipe> Recipes=new List<Recipe>();
        public List<Pin> Pins=new List<Pin>();
        public string Code = "WATER", Pair = "TP", Sat = "PQ", Group = "WATER,AIR,CO2,R134A";
        public string Units = "", Columns = "", CurveX = "T", CurveY = "D", CurveY2 = "";
        public int Precision = 9, Width = 1280, Height = 800;
        public double Atmosphere = 101.325, A = 298.15, B = 101.325, SatA = 101.325;
        public bool Pinned, Big;
        public string ScanPair="TP";
        public double[] Scan;
        public int[] Colors;
        public int Dash, TypeSize=12;
        public bool Dots=true, Thick, Multi;
        public List<string> Stars = new List<string>();
        public List<Record> History = new List<Record>();
        static readonly string DefaultSettingsPath = ComputeDefaultPath();
        static string ComputeDefaultPath()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string dir = string.IsNullOrEmpty(appData)
                ? AppDomain.CurrentDomain.BaseDirectory
                : Path.Combine(appData, "ThermoLab");
            return Path.Combine(dir, "ThermoLab.settings.xml");
        }
        public static string PathName = DefaultSettingsPath;
        static readonly XmlSerializer Serializer = new XmlSerializer(typeof(Preferences));
        public static Preferences Read()
        {
            string source = PathName;
            if (!File.Exists(source) && string.Equals(PathName, DefaultSettingsPath, StringComparison.OrdinalIgnoreCase))
            {
                string legacy = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ThermoLab.settings.xml");
                if (File.Exists(legacy)) source = legacy;
            }
            if (!File.Exists(source)) return new Preferences();
            using (var r = XmlReader.Create(source, new XmlReaderSettings { MaxCharactersInDocument=2000000, XmlResolver=null }))
                return (Preferences)Serializer.Deserialize(r);
        }
        public void Save()
        {
            string dir = Path.GetDirectoryName(PathName);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string temp = PathName + "." + Guid.NewGuid().ToString("N") + ".tmp";
            using (var f = File.Create(temp)) Serializer.Serialize(f, this);
            if (File.Exists(PathName)) File.Replace(temp, PathName, null);
            else File.Move(temp, PathName);
        }
    }

    internal static class Number
    {
        public static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        public static bool Valid(double v) { return !double.IsInfinity(v) && !double.IsNaN(v); }
        public static string Show(double v, int digits = 14) { return Valid(v) ? v.ToString("G"+digits, Inv) : "—"; }
        public static bool Try(string text, out double v)
        {
            return double.TryParse(text, NumberStyles.Float, Inv, out v) && Valid(v);
        }
        public static double Parse(string text, string label)
        {
            double v;
            if (!Try(text, out v)) throw new ArgumentException(label + " 需要有效数字。");
            return v;
        }
    }

    internal class Property
    {
        public string Key, Name, Symbol;
        public Func<StatePoint,double> Get;
        public string[] Options;
        public double[] Factors;
        public int Index;
        public string Unit { get { return Options[Index]; } }
        public double Factor { get { return Factors[Index]; } }
        public string Title { get { return Name + " (" + Unit + ")"; } }
        public double Ambient;
        public double Offset { get { return Unit=="°C" ? -273.15 : Unit=="°F" ? -459.67 :
            Unit.EndsWith("(g)") ? -Ambient * Factor : 0; } }
        public double ToDisplay(double v) { return v * Factor + Offset; }
        public double ToBase(double v) { return (v - Offset) / Factor; }
        public double Value(StatePoint r) { return r == null ? double.NaN : ToDisplay(Get(r)); }
        public override string ToString() { return Symbol + "  " + Name; }
        public Property(string key, string name, string symbol, Func<StatePoint,double> get, string options, params double[] factors)
        {
            Key=key; Name=name; Symbol=symbol; Get=get; Options=options.Split('|'); Factors=factors;
            if (Options.Length!=Factors.Length) throw new Exception(key);
        }
    }

    internal class Properties : List<Property>
    {
        public Property this[string key] { get { return this.First(p=>p.Key==key); } }
        public Property this[char key] { get { return this[key.ToString()]; } }
        public string Encode() { return string.Join(";",this.Select(p=>p.Key+"="+p.Unit)); }
        public void Set(string spec, double atm)
        {
            foreach (var p in this)
            {
                p.Index=0; p.Ambient=atm;
                foreach (string item in spec.Split(';'))
                {
                    string[] kv=item.Split('=');
                    if(kv.Length==2 && kv[0]==p.Key) p.Index=Math.Max(0,Array.IndexOf(p.Options,kv[1]));
                }
            }
        }
        public Properties()
        {
            const string Energy="kJ/kg|J/kg|MJ/kg|kcal/kg|Btu/lb";
            const string Heat="kJ/(kg·K)|J/(kg·K)|kcal/(kg·K)|Btu/(lb·°F)";
            double[] e={1,1000,.001,1/4.184,1/2.326}, c={1,1000,1/4.184,1/4.1868};
            Add(new Property("T","温度","T",r=>r.T,"°C|K|°F",1,1,1.8));
            Add(new Property("P","压力","P",r=>r.P,"kPa|MPa|Pa|bar|atm|psi|mmHg|kPa(g)|MPa(g)|bar(g)|psi(g)",1,.001,1000,.01,1/101.325,1/6.894757293168,1/.133322387415,1,.001,.01,1/6.894757293168));
            Add(new Property("D","密度","ρ",r=>r.D,"kg/m³|g/cm³|g/L|lb/ft³",1,.001,1,.06242796058));
            Add(new Property("H","比焓","h",r=>r.H,Energy,e));
            Add(new Property("S","比熵","s",r=>r.S,Heat,c));
            Add(new Property("U","比内能","u",r=>r.U,Energy,e));
            Add(new Property("Cp","定压比热容","Cp",r=>r.Cp,Heat,c));
            Add(new Property("Cv","定容比热容","Cv",r=>r.Cv,Heat,c));
            Add(new Property("W","声速","w",r=>r.W,"m/s|km/h|ft/s",1,3.6,1/.3048));
            Add(new Property("Mu","动力黏度","μ",r=>r.Viscosity,"μPa·s|mPa·s|Pa·s|cP|kg/(m·s)",1,.001,.000001,.001,.000001));
            Add(new Property("Nu","运动黏度","ν",r=>r.Viscosity/r.D,"mm²/s|m²/s|cm²/s|cSt",1,1e-6,.01,1));
            Add(new Property("K","导热系数","λ",r=>r.Conductivity,"W/(m·K)|mW/(m·K)|kW/(m·K)",1,1000,.001));
            Add(new Property("Pr","普朗特数","Pr",r=>r.Cp*r.Viscosity*.001/r.Conductivity,"1",1));
            Add(new Property("Q","质量干度","Q",r=>r.Q>=0&&r.Q<=1?r.Q:double.NaN,"kg/kg|%",1,100));
            Add(new Property("M","摩尔质量","M",r=>r.M,"g/mol|kg/kmol|kg/mol",1,1,.001));
            Add(new Property("V","比容","v",r=>1/r.D,"m³/kg|L/kg|ft³/lb",1,1000,16.01846337));
            Add(new Property("Ratio","比热容比","Cp/Cv",r=>r.Cp/r.Cv,"1",1));
            Add(new Property("Alpha","热扩散率","α",r=>r.Conductivity/(r.D*r.Cp*1000),"m²/s|mm²/s|cm²/s",1,1e6,1e4));
            Add(new Property("Z","压缩因子","Z",r=>r.TwoPhase?double.NaN:r.P*r.M/(r.D*8.314462618*r.T),"1",1));
            Add(new Property("St","表面张力","σ",r=>r.Surface,"mN/m|N/m",1000,1));
            RefpropNative.AddProperties(this);
        }
    }

    internal sealed class Sample
    {
        public Fluid Fluid;
        public double A, B;
        public StatePoint State;
        public string Error;
        public string Note { get { return Error ?? string.Join("  ",State.Warnings); } }
        public void Run(string pair)
        {
            if(Error!=null) return;
            try { State=RefpropNative.Query(Fluid.FileName,pair,A,B); }
            catch(Exception ex) { Error=ex.Message; }
        }
    }
    internal sealed class Sheet
    {
        public string[] Header;
        public List<object[]> Rows = new List<object[]>();
        public Sheet(params string[] header) { Header=header; }
        public void Add(params object[] data) { Rows.Add(data); }
        public static string Str(object o)
        {
            if(o is double) return Number.Show((double)o,15);
            return Convert.ToString(o,Number.Inv) ?? "";
        }
        // The raw sheet also feeds calculations. Translate only generated text when presenting it.
        // Imported columns carry a literal prefix (the user's header) and literal values.
        HashSet<int> literal;
        Dictionary<int,int> headerPrefixes;
        internal void KeepPrefix(int column,int prefix){
            if(headerPrefixes==null)headerPrefixes=new Dictionary<int,int>();
            headerPrefixes[column]=prefix;
        }
        internal void KeepValues(int column,int prefix=0){
            if(literal==null)literal=new HashSet<int>();
            literal.Add(column);
            if(prefix>0)KeepPrefix(column,prefix);
        }
        internal void CopyLiterals(Sheet source,int offset){
            if(source.literal!=null)foreach(int k in source.literal)KeepValues(k+offset);
            if(source.headerPrefixes!=null)foreach(var p in source.headerPrefixes)KeepPrefix(p.Key+offset,p.Value);
        }
        internal string Display(int column,object value,bool heading=false){
            string s=Str(value);
            if(!Locale.English||!(value is string))return s;
            int prefix;
            if(heading&&headerPrefixes!=null&&headerPrefixes.TryGetValue(column,out prefix))
                return prefix>=s.Length?s:s.Substring(0,prefix)+Locale.T(s.Substring(prefix));
            if(!heading&&literal!=null&&literal.Contains(column))return s;
            return Locale.T(s);
        }
        internal string Heading(int column){return Display(column,Header[column],true);}
        internal void Copy(){
            string payload=Text();
#if CHECKS
            if(Checks.CopySink!=null){Checks.CopySink(payload);return;}
#endif
            System.Windows.Forms.Clipboard.SetText(payload);
        }
        public string Text()
        {
            return string.Join("\r\n",new[]{(object[])Header}.Concat(Rows).Select((row,i)=>
                string.Join("\t",row.Select((v,j)=>Files.SafeText(Display(j,v,i==0)).Replace("\t"," ").Replace("\r"," ").Replace("\n"," ")))));
        }
    }
}
