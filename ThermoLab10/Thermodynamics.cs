using System;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
namespace RefpropQuery
{
    public sealed class Pin
    {
        public string Fluid,Pair,Label;
        public double A,B;
    }

    public sealed class Recipe
    {
        public string Name;
        public string[] Codes;
        public double[] Mole;
        internal Fluid Item()
        {
            string id=RefpropNative.Key(Codes,Mole,false);
            string desc=string.Join(" / ",Codes.Select((t,i)=>t+" "+Number.Show(Mole[i]*100,7)+"%"));
            return new Fluid{FileName=id,Code=Name,Chinese="自定义混合物",English="Custom blend",Formula=string.Join(" / ",Codes),
                Alias="摩尔组成   "+desc,Key=Fluid.Normalize(Name+"|自定义混合物|"+desc)};
        }
    }
    internal sealed class Composition
    {
        public string[] Names;
        public double[] Mole,Mass;
        public double M;
        public string[] Notes;
    }
    internal sealed class PhaseSplit
    {
        public Composition Feed,Liquid,Vapor;
        public double Qmol=double.NaN,Residual=double.NaN;
        public StatePoint L,V;
    }
    internal sealed class Boundary
    {
        public StatePoint Critical;
        public double MinT,MaxT,MaxP,MaxPointT,MaxPointP,MaxTP,MaxPT;
        public bool Estimate;
        public List<string> Notes=new List<string>();
    }

    internal static partial class RefpropNative
    {
        [DllImport(Library)] static extern void XMASSdll(double[] mol,[Out] double[] mass,out double m);
        [DllImport(Library)] static extern void XMOLEdll(double[] mass,[Out] double[] mol,out double m);
        [DllImport(Library)] static extern void SATSPLNdll(double[] z,out int err,[Out] byte[] msg,int len);
        [DllImport(Library)] static extern void CRITPdll(double[] z,out double t,out double p,out double d,out int err,[Out] byte[] msg,int len);
        [DllImport(Library)] static extern void MAXTdll(double[] z,out double t,out double p,out double d,out int err,[Out] byte[] msg,int len);
        [DllImport(Library)] static extern void MAXPdll(double[] z,out double t,out double p,out double d,out int err,[Out] byte[] msg,int len);
        [DllImport(Library)] static extern void LIMITSdll(byte[] method,double[] z,out double min,out double max,out double d,out double p,int len);
        [DllImport(Library)] static extern void THERMdll(ref double t,ref double d,double[] z,out double p,out double u,
            out double h,out double s,out double cv,out double cp,out double w,out double jt);
        [DllImport(Library)] static extern void SATDdll(ref double d,double[] z,ref int phase,out int root,
            out double t,out double p,out double dl,out double dv,[Out] double[] x,[Out] double[] y,out int err,[Out] byte[] msg,int len);
        static string[] componentNames;
        static bool spline;
        static string[] ReadNames(byte[] files,string path,int count)
        {
            var names=Encoding.ASCII.GetString(files).Split(new[]{'|','\0'},StringSplitOptions.RemoveEmptyEntries)
                .Select(t=>t.Trim()).Where(t=>t.EndsWith(".FLD",StringComparison.OrdinalIgnoreCase)).ToArray();
            if(names.Length!=count) names=File.ReadLines(path).Skip(3).Take(count).Select(s=>s.Trim()).ToArray();
            return names.Select(f=>Path.GetFileNameWithoutExtension(f).ToUpperInvariant()).ToArray();
        }
        internal static string Key(string[] codes,double[] values,bool mass)
        {
            if(codes==null||values==null||codes.Length<2||codes.Length>N||codes.Length!=values.Length)
                throw new ArgumentException("请选择 2 到 20 种纯流体。");
            if(codes.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=codes.Length||codes.Any(c=>!Regex.IsMatch(c,@"^[A-Z0-9_]+$")))
                throw new ArgumentException("存在重复或无效的组分。");
            double sum=values.Sum();
            if(!(sum>0)||!Number.Valid(sum)||values.Any(v=>!Number.Valid(v)||v<0))throw new ArgumentException("配比必须非负且合计大于零。");
            return (mass?"@M":"@N")+string.Join("|",codes.Select((c,i)=>c+":"+(values[i]/sum).ToString("R",Number.Inv)));
        }
        static double[] LoadRecipe(string file,StatePoint r)
        {
            string[][] tokens=file.Substring(2).Split('|').Select(t=>t.Split(':')).ToArray();
            var names=tokens.Select(t=>t[0]).ToArray();
            var values=tokens.Select(t=>Number.Parse(t[1],"配比")).ToArray();
            Key(names,values,false);
            var paths=names.Select(c=>Path.Combine(Root,"FLUIDS",c+".FLD")).ToArray();
            foreach(string path in paths)if(!File.Exists(path))throw new ArgumentException("缺少组分文件 "+path);
            int n=names.Length,err;
            byte[] msg=new byte[Short];
            SETPATHdll(Field(Root,Short),Short);
            SETUPdll(ref n,Field(string.Join("|",paths),Long),Field(Path.Combine(Root,"FLUIDS","HMX.BNC"),Short),Field("DEF",3),
                out err,msg,Long,Short,3,Short);
            Check(r,err,msg);
            double[] z=new double[N];values.CopyTo(z,0);
            if(file[1]=='M'){
                var mol=new double[N];
                XMOLEdll(z,mol,out r.M);
                z=mol;
            }
            else WMOLdll(z,out r.M);
            if(!(Math.Abs(z.Sum()-1)<1e-8 && r.M>0))throw new InvalidOperationException("未能换算混合物配比。");
            componentNames=names;
            composition=(double[])z.Clone();molarMass=r.M;setupNotes=r.Warnings.ToArray();active=file;
            return z;
        }
        static Composition Describe(double[] z)
        {
            var mass=new double[N];double m;
            XMASSdll(z,mass,out m);
            int n=componentNames.Length;
            if(!(Math.Abs(z.Take(n).Sum()-1)<1e-5 && Math.Abs(mass.Take(n).Sum()-1)<1e-5 && m>0))
                throw new InvalidOperationException("REFPROP 返回的组成未归一，无法显示相组成。");
            return new Composition{Names=(string[])componentNames.Clone(),Mole=z.Take(n).ToArray(),Mass=mass.Take(n).ToArray(),M=m,Notes=setupNotes};
        }
        internal static Composition Describe(string id)
        {
            lock (RefpropNative.Gate){return Describe(Load(id,new StatePoint()));}
        }
        static StatePoint Homogeneous(double t,double p,double d,double[] z,double q)
        {
            if(!(t>0&&d>0&&p>0))throw new Exception("相态温度、压力或密度无效。");
            var r=new StatePoint{T=t,P=p,Q=q};double jt,calculated;
            WMOLdll(z,out r.M);
            THERMdll(ref t,ref d,z,out calculated,out r.U,out r.H,out r.S,out r.Cv,out r.Cp,out r.W,out jt);
            r.D=d*r.M;r.H/=r.M;r.S/=r.M;r.U/=r.M;r.Cv/=r.M;r.Cp/=r.M;
            if(!Number.Valid(r.H)||!Number.Valid(r.S)||r.H<=-9999900||r.S<=-9999900)throw new Exception("无法获得相焓熵。");
            return r;
        }
        static PhaseSplit SplitState(double[] z,double[] x,double[] y,double q,double dl,double dv,StatePoint r)
        {
            var s=new PhaseSplit{Feed=Describe(z)};
            if(q>=0&&q<=1)
            {
                s.Qmol=q;
                s.Liquid=Describe(x);s.Vapor=Describe(y);
                s.L=Homogeneous(r.T,r.P,dl,x,0);s.V=Homogeneous(r.T,r.P,dv,y,1);
                s.Residual=Enumerable.Range(0,componentNames.Length).Max(i=>Math.Abs(z[i]-(1-q)*x[i]-q*y[i]));
                if(s.Residual>1e-5)r.Warnings.Add("摩尔衡算偏差超过 10⁻⁵，请检查相平衡结果。");
            }
            else if(q<0){s.Liquid=s.Feed;s.L=r;}
            else if(q>1&&q!=999){s.Vapor=s.Feed;s.V=r;}
            return s;
        }

        internal static Boundary Limits(string file)
        {
            lock (RefpropNative.Gate)
            {
                var state=new StatePoint();var z=Load(file,state);
                var b=new Boundary();b.Notes.AddRange(state.Warnings);
                double t,p,d;int err;
                byte[] message=new byte[Short];
                LIMITSdll(Field("EOS",3),z,out b.MinT,out b.MaxT,out d,out b.MaxP,3);
                if(componentNames.Length>1&&!spline){
                    SATSPLNdll(z,out err,message,Short);
                    spline=err<=0;
                    if(err!=0)b.Notes.Add(Detail(err,message));
                    if(!spline)b.Estimate=true;
                }
                CRITPdll(z,out t,out p,out d,out err,message,Short);
                if(err>0)throw new Exception(Detail(err,message));
                if(err<0){b.Estimate=true;b.Notes.Add(Detail(err,message));}
                b.Critical=Homogeneous(t,p,d,z,999);
                if(spline)
                {
                    MAXTdll(z,out t,out p,out d,out err,message,Short);
                    if(err==0&&t>0&&p>0){b.MaxPointT=t;b.MaxTP=p;}
                    else if(err!=0)b.Notes.Add(Detail(err,message));
                    MAXPdll(z,out t,out p,out d,out err,message,Short);
                    if(err==0&&t>0&&p>0){b.MaxPointP=p;b.MaxPT=t;}
                    else if(err!=0)b.Notes.Add(Detail(err,message));
                }
                return b;
            }
        }
        internal static StatePoint Trace(string file,double density,bool liquid)
        {
            lock (RefpropNative.Gate)
            {
                var r=new StatePoint();var z=Load(file,r);
                if(!spline)throw new Exception("未生成相边界样条。");
                int ph=0,root,err;double t,p,dl,dv,d=density/r.M;
                var msg=new byte[Short];var x=new double[N];var y=new double[N];
                SATDdll(ref d,z,ref ph,out root,out t,out p,out dl,out dv,x,y,out err,msg,Short);
                Check(r,err,msg);
                if(!(Math.Abs((liquid?dl:dv)-d)<Math.Max(1e-8,d*1e-4)))throw new Exception("相边界返回了另一密度根。");
                var state=Homogeneous(t,p,d,z,liquid?0:1);state.Warnings.AddRange(r.Warnings);
                return state;
            }
        }
    }
}
