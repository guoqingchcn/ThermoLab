using System;
using System.Runtime.InteropServices;

namespace RefpropQuery
{
    internal static partial class RefpropNative
    {
        [DllImport(Library)]
        static extern void SETREFdll(byte[] code,ref int flag,double[] z,ref double h,ref double s,
            ref double t,ref double p,out int error,[Out] byte[] msg,int len,int msgLen);
        [DllImport(Library)]
        static extern void THERM2dll(ref double t,ref double d,double[] z,out double p,out double u,
            out double h,out double s,out double cv,out double cp,out double w,out double compressibility,
            out double jt,out double a,out double g,out double kappa,out double beta,
            out double dpdd,out double dpdd2,out double dpdt,out double dddt,out double dddp,
            out double dpdt2,out double dpdtd,out double spare3,out double spare4);

        internal static readonly string[] References={"DEF","IIR","ASH","NBP"};
        internal static volatile int ReferenceEpoch;
        internal static void EnsureEpoch(int epoch){
            if(ReferenceEpoch!=epoch)throw new InvalidOperationException("Reference state changed during solve.");
        }
        static string referenceCode="DEF";
        internal static string ActiveSpline {get{lock (RefpropNative.Gate)return spline?active:"";}}
        internal static string ReferenceState {
            get { lock(RefpropNative.Gate) return referenceCode; }
            set {
                if(Array.IndexOf(References,value)<0) throw new ArgumentException("未知焓熵参考态");
                lock(RefpropNative.Gate) {
                    if(value==referenceCode)return;
                    referenceCode=value;
                ReferenceEpoch++;
                    // Force a fresh SETUP / SETMIX and SETREF on the next request, even for the same ID.
                    active=null;
                    spline=false;
                }
            }
        }

        // Called exclusively from Load, inside the same native transaction as the flash.
        static void ApplyReference(double[] z,StatePoint r)
        {
            int flag=referenceCode=="DEF" || componentNames.Length==1 ? 1 : 2,err;
            double h=0,s=0,t=0,p=0;
            var msg=new byte[Short];
            // SETREF uses the saturation root. Warm it identically in fresh workers
            // and in the UI process, even after a previous mixture envelope.
            if(flag==2){
                SATSPLNdll(z,out err,msg,Short);
                spline=err<=0;
            }
            SETREFdll(Field(referenceCode,3),ref flag,z,ref h,ref s,ref t,ref p,out err,msg,3,Short);
            Check(r,err,msg);
        }
        static double[] LoadReferencedRecipe(string file,StatePoint r)
        {
            double[] z=LoadRecipe(file,r);
            active=null;
            ApplyReference(z,r);
            setupNotes=r.Warnings.ToArray();
            active=file;
            return z;
        }

        static void Derivatives(StatePoint r,double d,double[] z)
        {
            double t=r.T,p,u,h,s,cv,cp,w,zz,a,g,pd,pdd,pt,dt,dp,ptt,ptd,x,y;
            THERM2dll(ref t,ref d,z,out p,out u,out h,out s,out cv,out cp,out w,out zz,
                out r.JT,out a,out g,out r.KappaT,out r.Beta,out pd,out pdd,out pt,out dt,out dp,
                out ptt,out ptd,out x,out y);
            if(w>0 && r.W>0) r.IsentropicK=w*w*r.D/(1000*r.P);
        }
        static void Transport(StatePoint phase,double d,double[] z,StatePoint overall)
        {
            Derivatives(phase,d,z);
            double t=phase.T,eta,lambda;
            int err;
            var msg=new byte[Short];
            TRNPRPdll(ref t,ref d,z,out eta,out lambda,out err,msg,Short);
            if(err!=0)overall.Warnings.Add(phase.Phase+" "+Detail(err,msg));
            if(err<=0 && eta>0)phase.Viscosity=eta;
            if(err<=0 && lambda>0)phase.Conductivity=lambda;
        }
        static void PhaseProperties(StatePoint r,double[] x,double[] y,double dl,double dv)
        {
            Transport(r.Split.L,dl,x,r);
            Transport(r.Split.V,dv,y,r);
            // One shared interface at equilibrium, with both densities and both compositions.
            double t=r.T,sigma;
            int err;
            var msg=new byte[Short];
            STNdll(ref t,ref dl,ref dv,x,y,out sigma,out err,msg,Short);
            if(err!=0)r.Warnings.Add(Detail(err,msg));
            if(err<=0 && sigma>=0)r.Surface=r.Split.L.Surface=r.Split.V.Surface=sigma;
        }

        internal static void AddProperties(Properties p)
        {
            p.Add(new Property("JT","焦耳–汤姆逊系数","μJT",r=>r.JT,"K/kPa|K/MPa",1,1000));
            p.Add(new Property("KappaT","等温压缩率","κT",r=>r.KappaT,"1/kPa|1/MPa",1,1000));
            p.Add(new Property("Beta","体膨胀系数","β",r=>r.Beta,"1/K",1));
            p.Add(new Property("IsentropicK","等熵指数","k",r=>r.IsentropicK,"1",1));
        }
    }
}
