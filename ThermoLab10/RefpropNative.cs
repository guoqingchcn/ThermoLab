using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace RefpropQuery
{
    internal sealed class StatePoint
    {
        // Mass-specific SI engineering units, except T (K), P (kPa), M (g/mol), viscosity (µPa s).
        public double T, P, D, U, H, S, Cv, Cp, W, Q, M;
        public PhaseSplit Split;
        public double JT=double.NaN, KappaT=double.NaN, Beta=double.NaN, IsentropicK=double.NaN;
        public double Viscosity = double.NaN, Conductivity = double.NaN, Surface = double.NaN;
        public readonly List<string> Warnings = new List<string>();
        public bool TwoPhase { get { return Q > 0 && Q < 1; } }
        public string Phase
        {
            get
            {
                if (Q == 999) return "超临界流体";
                if (Q == 998) return "气相";
                if (Q < 0) return "液相";
                if (Q > 1) return "气相";
                if (Q == 0) return "饱和液体";
                if (Q == 1) return "饱和蒸气";
                return "气液两相";
            }
        }

        public static string Format(double value)
        {
            return double.IsNaN(value) || double.IsInfinity(value) || value <= -9999900
                ? "—" : value.ToString("G9", Number.Inv);
        }
    }

    internal static partial class RefpropNative
    {
        internal const string Library = "REFPRP64.DLL";
        internal static readonly string Root = ResolveRoot();
        internal static string LibraryPath { get { return Path.Combine(Root, Library); } }
        internal const int N = 20, Short = 255, Long = 10000;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetDllDirectory(string lpPathName);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibrary(string lpFileName);

        static RefpropNative()
        {
            if (!File.Exists(LibraryPath)) throw new DllNotFoundException(LibraryPath);
            Field(Root,Short);
            if (!SetDllDirectory(Root) || LoadLibrary(LibraryPath)==IntPtr.Zero)
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error(),LibraryPath);
        }

        private static string ResolveRoot()
        {
            var candidates = new List<string>();
            string envRoot = Environment.GetEnvironmentVariable("REFPROP_ROOT");
            if (!string.IsNullOrWhiteSpace(envRoot)) candidates.Add(envRoot.Trim().Trim('"'));
            string envPrefix = Environment.GetEnvironmentVariable("RPPREFIX");
            if (!string.IsNullOrWhiteSpace(envPrefix)) candidates.Add(envPrefix.Trim().Trim('"'));
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            candidates.Add(Path.Combine(baseDir, "REFPROP"));
            candidates.Add(baseDir);
            candidates.Add(@"C:\Program Files (x86)\REFPROP");
            candidates.Add(@"D:\Program Files (x86)\REFPROP");
            candidates.Add(@"C:\Program Files\REFPROP");
            candidates.Add(@"D:\Program Files\REFPROP");
            candidates.Add(@"E:\Program Files (x86)\REFPROP");
            candidates.Add(@"E:\Program Files\REFPROP");
            foreach (string dir in candidates)
            {
                try
                {
                    if (!string.IsNullOrEmpty(dir) && File.Exists(Path.Combine(dir, Library)))
                        return dir.TrimEnd('\\', '/');
                }
                catch { }
            }
            return !string.IsNullOrWhiteSpace(envRoot)
                ? envRoot.Trim().Trim('"')
                : @"C:\Program Files (x86)\REFPROP";
        }

        [DllImport(Library)]
        private static extern void SETPATHdll(byte[] path, int pathLength);
        [DllImport(Library)]
        private static extern void SETUPdll(ref int count, byte[] files, byte[] mix, byte[] reference,
            out int error, [Out] byte[] message, int fileLen, int mixLen, int refLen, int msgLen);
        [DllImport(Library)]
        private static extern void SETMIXdll(byte[] name, byte[] mix, byte[] reference, out int count,
            [Out] byte[] files, [Out] double[] z, out int error, [Out] byte[] message,
            int nameLen, int mixLen, int refLen, int fileLen, int msgLen);
        [DllImport(Library)]
        private static extern void WMOLdll(double[] z, out double mass);
        [DllImport(Library)]
        private static extern void ABFLSHdll(byte[] ab, ref double a, ref double b, double[] z, ref int flags,
            out double t, out double p, out double d, out double dl, out double dv, [Out] double[] x,
            [Out] double[] y, out double q, out double u, out double h, out double s, out double cv,
            out double cp, out double w, out int error, [Out] byte[] message, int pairLen, int msgLen);
        [DllImport(Library)]
        private static extern void STNdll(ref double t, ref double dl, ref double dv, double[] x, double[] y,
            out double sigma, out int error, [Out] byte[] message, int msgLen);
        [DllImport(Library)]
        private static extern void TRNPRPdll(ref double t, ref double d, double[] z, out double eta,
            out double lambda, out int error, [Out] byte[] message, int msgLen);

        internal static string[] Catalog()
        {
            if (!File.Exists(LibraryPath)) throw new FileNotFoundException("未找到 " + LibraryPath + "（可通过环境变量 REFPROP_ROOT 指定 NIST REFPROP 安装目录）");
            var fluids = Directory.GetFiles(Path.Combine(Root, "FLUIDS"), "*.FLD");
            var mixtures = Path.Combine(Root, "MIXTURES");
            var mixes = Directory.Exists(mixtures) ? Directory.GetFiles(mixtures, "*.MIX") : new string[0];
            return fluids.Concat(mixes).Select(Path.GetFileName).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
        }

        // Fortran fixed-length strings use space padding and trailing lengths passed by value.
        internal static byte[] Field(string value, int length)
        {
            if (value.Length > length) throw new ArgumentException("REFPROP field too long: "+value);
            foreach(char ch in value)if(ch==0||ch>127)
                throw new ArgumentException("REFPROP requires an ASCII path or field: "+value);
            return Encoding.ASCII.GetBytes(value.PadRight(length));
        }

        internal static string Detail(int error, byte[] message)
        {
            return (error<0?"计算库警告  ":"计算库诊断  ")+"REFPROP " + error + "  " + Encoding.ASCII.GetString(message).Split('\0')[0].Trim();
        }

        internal static void Check(StatePoint state, int error, byte[] message)
        {
            if (error > 0) throw new InvalidOperationException(Detail(error, message));
            if (error < 0) state.Warnings.Add(Detail(error, message));
        }

        private static string active;
        private static double[] composition;
        private static double molarMass;
        private static string[] setupNotes;
        internal static double[] Load(string file, StatePoint result)
        {
            if (active == file && file != null)
            {
                result.M = molarMass;
                result.Warnings.AddRange(setupNotes);
                return (double[])composition.Clone();
            }
            active = null;
            spline=false;
            if(file!=null && file.StartsWith("@"))return LoadReferencedRecipe(file,result);
            bool mixture = file.EndsWith(".MIX", StringComparison.OrdinalIgnoreCase);
            if (file != Path.GetFileName(file) || (!mixture && !file.EndsWith(".FLD", StringComparison.OrdinalIgnoreCase)))
                throw new ArgumentException("请从列表选择工质。");
            string path = Path.Combine(Root, mixture ? "MIXTURES" : "FLUIDS", file);
            if (!File.Exists(path)) throw new FileNotFoundException("找不到工质文件 " + file);
            SETPATHdll(Field(Root, Short), Short);
            byte[] bnc = Field(Path.Combine(Root, "FLUIDS", "HMX.BNC"), Short);
            byte[] reference = Field("DEF", 3), msg = new byte[Short];
            double[] z = new double[N];
            int count = 1, error;
            var files=new byte[Long];
            if (mixture)
                SETMIXdll(Field(path, Short), bnc, reference, out count, files, z,
                    out error, msg, Short, Short, 3, Long, Short);
            else
            {
                z[0] = 1;
                SETUPdll(ref count, Field(path, Long), bnc, reference, out error, msg, Long, Short, 3, Short);
            }
            Check(result, error, msg);
            componentNames=mixture?ReadNames(files,path,count):new[]{Path.GetFileNameWithoutExtension(file)};
            if (count < 1 || count > N || !(Math.Abs(z.Sum() - 1) < 1e-6))
                throw new InvalidOperationException("工质组成无效，请检查数据库。");
            WMOLdll(z, out result.M);
            if (!(result.M > 0)) throw new InvalidOperationException("无法获取摩尔质量。");
            ApplyReference(z,result);
            composition = (double[])z.Clone();
            molarMass = result.M;
            setupNotes = result.Warnings.ToArray();
            active = file;
            return z;
        }

        // The DLL stores the active fluid globally. Keep setup, flash and transport together.
        internal static readonly object Gate = new object();
        public static StatePoint Query(string file, string pair, double a, double b, bool split=false, bool fast=false)
        {
            return QueryComposition(file,pair,a,b,split,fast,null);
        }
        internal static StatePoint QueryComposition(string file,string pair,double a,double b,bool split,bool fast,Composition branch)
        {
            return QueryCore(file,pair,a,b,split,fast,branch,false);
        }
#if CHECKS
        internal static StatePoint CheckBracket(string file,string pair,double a,double b)
        {
            return QueryCore(file,pair,a,b,true,false,null,true);
        }
#endif
        static StatePoint QueryCore(string file,string pair,double a,double b,bool split,bool fast,Composition branch,bool forceBracket)
        {
            if (!new[] { "TP", "TD", "PH", "PS", "PQ", "TQ", "TS", "HS" }.Contains(pair))
                throw new ArgumentException("不支持该输入组合。");
            if (double.IsNaN(a) || double.IsInfinity(a) || double.IsNaN(b) || double.IsInfinity(b))
                throw new ArgumentException("请输入有限数值。");
            if (a <= 0 && pair != "HS") throw new ArgumentException(pair[0] == 'T' ? "温度必须高于绝对零度。" : "绝对压力必须大于零。");
            if (pair == "TP" && b <= 0) throw new ArgumentException("绝对压力必须大于零。");
            if (pair == "TD" && b <= 0) throw new ArgumentException("密度必须大于零。");
            bool qualityInput = pair[1] == 'Q';
            if (qualityInput && (b < 0 || b > 1)) throw new ArgumentException("质量干度必须在 0 到 1 之间。");

            lock (RefpropNative.Gate)
            {
                var r = new StatePoint();
                double[] z = Load(file, r), x = new double[N], y = new double[N];
                if(branch!=null) {
                    if(!componentNames.SequenceEqual(branch.Names))throw new ArgumentException("支路组分不匹配。");
                    z=new double[N];branch.Mole.CopyTo(z,0);WMOLdll(z,out r.M);
                }
                // ABFLSH works in mol/L and J/mol here. Flag 200 selects mass quality as input.
                if (pair == "TD") b /= r.M;
                if (pair == "HS") { a *= r.M; b *= r.M; }
                if (pair == "PH" || pair == "PS" || pair == "TS") b *= r.M;
                double targetQuality=b;
                int flags = qualityInput ? 200 : 0, error;
                double d, dl, dv, q;
                byte[] msg = new byte[Short];
                // Retry a failed mass-quality flash in molar coordinates. At convergence
                // q_molar * M_vapor / M_bulk equals the prescribed mass fraction.
                bool recovered=false;
                for(int retry=0;;retry++){
                    double inputA=a,inputB=b;
                    int inputFlags=flags;
                    ABFLSHdll(Field(pair, 2), ref a, ref b, z, ref flags, out r.T, out r.P, out d, out dl, out dv,
                        x, y, out q, out r.U, out r.H, out r.S, out r.Cv, out r.Cp, out r.W, out error, msg, 2, Short);
                    // ABFLSH can report success with a substantial residual near dew.
                    bool missed=error<=0&&q>0&&q<1&&MissedTarget(pair,inputB,r.H,r.S,r.M);
                    if(componentNames.Length>1&&(error>0||forceBracket||missed)){
                        var v=RobustMixtureFlash(pair,inputA,inputB,z,inputFlags,r,
                            forceBracket?"bracket check":missed?"ABFLSH target residual":Detail(error,msg),forceBracket);
                        v.CopyTo(r);
                        d=v.D;dl=v.Dl;dv=v.Dv;x=v.X;y=v.Y;q=v.Q;
                        recovered=true;
                    }else Check(r, error, msg);
                    if (!(d > 0 && r.T > 0 && r.P > 0) || double.IsNaN(q) || q <= -9999900)
                        throw new InvalidOperationException("无法确定状态，请检查输入条件。");
                    r.D = d * r.M;
                    r.H /= r.M;
                    r.U /= r.M;
                    r.S /= r.M;
                    r.Q = q;
                    if (q > 0 && q < 1)
                    {
                        double vaporMass;
                        WMOLdll(y, out vaporMass);
                        r.Q = q * vaporMass / r.M;
                        if (!(r.Q > 0 && r.Q < 1)) throw new InvalidOperationException("质量干度计算失败。");
                    }
                    if(pair!="PQ"||targetQuality<=0||targetQuality>=1||!r.TwoPhase||componentNames.Length==1||
                        Math.Abs(r.Q-targetQuality)<=1e-5||retry>=10)break;
                    b=Math.Min(.999999999,q*targetQuality/r.Q);
                    flags=0;
                }
                if (qualityInput && Math.Abs(r.Q - targetQuality) > 1e-5)
                    throw new InvalidOperationException("干度计算未收敛，请检查饱和条件。"+Number.Show(r.Q)+" / "+Number.Show(targetQuality));
                if(split || (r.TwoPhase && !fast)) {
                    r.Split=SplitState(z,x,y,q,dl,dv,r);
                    if(r.TwoPhase) PhaseProperties(r,x,y,dl,dv);
                }
                if (qualityInput && !fast && (b == 0 || b == 1))
                {
                    double sigma;
                    STNdll(ref r.T, ref dl, ref dv, x, y, out sigma, out error, msg, Short);
                    if (error <= 0 && sigma >= 0) r.Surface = sigma;
                    if (error != 0) r.Warnings.Add(Detail(error, msg));
                }
                if(recovered&&!forceBracket)Interlocked.Increment(ref recoveries);
                if (r.TwoPhase)
                {
                    r.Cv = r.Cp = r.W = double.NaN;
                    return r;
                }
                r.Cv = r.Cv <= -9999900 ? double.NaN : r.Cv / r.M;
                r.Cp = r.Cp <= -9999900 ? double.NaN : r.Cp / r.M;
                if(fast)return r;
                Derivatives(r,d,z);
                double eta, lambda;
                TRNPRPdll(ref r.T, ref d, z, out eta, out lambda, out error, msg, Short);
                if (error != 0) r.Warnings.Add(Detail(error, msg));
                if (error <= 0)
                {
                    if (eta > 0) r.Viscosity = eta;
                    if (lambda > 0) r.Conductivity = lambda;
                }
                return r;
            }
        }
    }
}
