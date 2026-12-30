using System;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace RefpropQuery
{
    internal static partial class RefpropNative
    {
        [DllImport(Library)] static extern void INFOdll(ref int i,out double m,out double tt,out double tb,
            out double tc,out double pc,out double dc,out double zc,out double ac,out double dip,out double gas);
        [DllImport(Library)] static extern void MELTPdll(ref double p,double[] z,out double t,out int err,[Out] byte[] msg,int len);
        [DllImport(Library)] static extern void MELTTdll(ref double t,double[] z,out double p,out int err,[Out] byte[] msg,int len);
        [DllImport(Library)] static extern void SUBLPdll(ref double p,double[] z,out double t,out int err,[Out] byte[] msg,int len);

        // Reuse SETUP only for identical ordered components, DEF reference and no cached spline.
        internal static string SelectBlend(string[] codes,double[] mole)
        {
            var id=Key(codes,mole,false);
            lock(RefpropNative.Gate){
                if(ReferenceState=="DEF"&&active!=null&&active.StartsWith("@N")&&!spline&&componentNames.SequenceEqual(codes)){
                    var z=new double[N];double sum=mole.Sum(),m;
                    for(int i=0;i<mole.Length;i++)z[i]=mole[i]/sum;
                    WMOLdll(z,out m);
                    if(!(m>0))throw new InvalidOperationException("摩尔质量无效。");
                    composition=z;molarMass=m;active=id;
                }else Load(id,new StatePoint());
                return id;
            }
        }
        internal static double TripleT(string file)
        {
            lock(RefpropNative.Gate){
                Load(file,new StatePoint());
                if(componentNames.Length!=1)return double.NaN;
                int i=1; double m,tt,tb,tc,pc,dc,zc,ac,dip,gas;
                INFOdll(ref i,out m,out tt,out tb,out tc,out pc,out dc,out zc,out ac,out dip,out gas);
                return tt;
            }
        }
        internal static double MeltPressure(string file,double t)
        {
            lock(RefpropNative.Gate){
                var z=Load(file,new StatePoint());int err;double p;
                if(componentNames.Length!=1)return double.NaN;
                MELTTdll(ref t,z,out p,out err,new byte[Short],Short);
                return err==0&&p>0?p:double.NaN;
            }
        }
        internal static double SolidT(string file,double p,bool sub)
        {
            lock(RefpropNative.Gate){
                var z=Load(file,new StatePoint());int err;double t;
                if(componentNames.Length!=1)return double.NaN;
                if(sub)SUBLPdll(ref p,z,out t,out err,new byte[Short],Short);
                else MELTPdll(ref p,z,out t,out err,new byte[Short],Short);
                // Water can return -503 for the low-pressure ice branch below Ttrp.
                return (err==0||err==-503)&&t>0?t:double.NaN;
            }
        }
        internal static string FreezeCheck(string file,double t,double p){
            double margin;return FreezeCheck(file,t,p,out margin);
        }
        internal static string FreezeCheck(string file,double t,double p,out double margin)
        {
            margin=double.NaN;
            if(!(t>0&&p>0))return "";
            double triple=TripleT(file);
            if(!(triple>0))return "";
            double limit=SolidT(file,p,false);
            string line="熔化线";
            if(!Number.Valid(limit)){
                limit=SolidT(file,p,true);line="升华线";
                if(!Number.Valid(limit)){limit=triple;line="三相点估计";}
            }
            margin=t-limit;
            if(margin>=2)return "";
            return (file.Equals("CO2.FLD",StringComparison.OrdinalIgnoreCase)?"干冰堵塞风险":"固相冻结风险")+
                " · "+line+" "+Number.Show(limit,7)+" K，裕量 "+Number.Show(t-limit,5)+" K";
        }
        internal static StatePoint TubeState(string file,double p,double h)
        {
            lock(RefpropNative.Gate){
                var r=Query(file,"PH",p,h,true);
                if(!r.TwoPhase)return r;
                var s=r.Split;
                double[] x=new double[N],y=new double[N];
                s.Liquid.Mole.CopyTo(x,0);s.Vapor.Mole.CopyTo(y,0);
                double dl=s.L.D/s.L.M,dv=s.V.D/s.V.M;
                var msg=new byte[Short];int err;
                foreach(var a in new[]{s.L,s.V}){
                    double d=a.D/a.M;
                    TRNPRPdll(ref r.T,ref d,a==s.L?x:y,out a.Viscosity,out a.Conductivity,out err,msg,Short);
                    Check(r,err,msg);
                }
                STNdll(ref r.T,ref dl,ref dv,x,y,out r.Surface,out err,msg,Short);
                if(err!=0){r.Surface=double.NaN;r.Warnings.Add(Detail(err,msg));}
                return r;
            }
        }
    }

    internal sealed class Azeotrope
    {
        internal double X,Y;
        internal StatePoint State;
        internal string Kind;
    }
    internal static class PhaseContinuation
    {
        static void Swap(ref double a,ref double b){double temp=a;a=b;b=temp;}
        // Brent-Dekker. Fall back to bisection if the proposed step is outside
        // the safeguarded interval or interpolation is no longer contracting.
        static double Brent(Func<double,double> f,double a,double b)
        {
            double fa=f(a),fb=f(b);
            if(fa*fb>0)throw new ArgumentException("根未包围。");
            if(Math.Abs(fa)<Math.Abs(fb)){Swap(ref a,ref b);Swap(ref fa,ref fb);}
            double c=a,fc=fa,d=c;
            bool bisect=true;
            for(int n=0;n<64;n++){
                if(fb==0||Math.Abs(a-b)<1e-9)return b;
                double s=fa!=fc&&fb!=fc?
                    a*fb*fc/((fa-fb)*(fa-fc))+b*fa*fc/((fb-fa)*(fb-fc))+c*fa*fb/((fc-fa)*(fc-fb))
                    :b-fb*(b-a)/(fb-fa);
                double span=Math.Abs(bisect?b-c:c-d);
                bisect=!Number.Valid(s)||(s-b)*(s-(3*a+b)/4)>=0||Math.Abs(s-b)>=span*.5||span<1e-10;
                if(bisect)s=(a+b)*.5;
                double fs=f(s);d=c;c=b;fc=fb;
                if(fa*fs<0){b=s;fb=fs;}else{a=s;fa=fs;}
                if(Math.Abs(fa)<Math.Abs(fb)){Swap(ref a,ref b);Swap(ref fa,ref fb);}
            }
            throw new InvalidOperationException("共沸根未收敛。");
        }
        internal static List<Azeotrope> Find(string[] pair,string kind,double fixedValue,bool mass,List<SweepRow> rows,CancellationToken token)
        {
            var result=new List<Azeotrope>();
            if(kind!="PQ"&&kind!="TQ")return result;
            Func<double,Azeotrope> at=x=>{
                token.ThrowIfCancellationRequested();
                var z=new[]{x,1-x};
                string file=mass?RefpropNative.Key(pair,z,true):RefpropNative.SelectBlend(pair,z);
                var state=RefpropNative.Query(file,kind,fixedValue,0,true,true);
                var v=state.Split.Vapor;
                if(v==null)throw new InvalidOperationException("无气相组成。");
                return new Azeotrope{X=x,Y=mass?v.Mass[0]:v.Mole[0],State=state};
            };
            Func<double,double> delta=x=>at(x).Y-x;
            // Probe just inside both pure endpoints, never accept a pure-component equality.
            double x0=0,f0=double.NaN;
            foreach(var row in rows){
                token.ThrowIfCancellationRequested();
                if(row.State==null){f0=double.NaN;continue;}
                double x=row.X,f=row.Y-x;
                try{
                    if(x==0||x==1){x=x==0?1e-5:1-1e-5;f=delta(x);}
                    if(Number.Valid(f0)&&f0*f<=0&&f0!=f){
                        double root=Brent(delta,x0,x);
                        var point=at(root);
                        double eps=Math.Min(.002,.4*Math.Min(root,1-root));
                        double left=delta(root-eps),right=delta(root+eps);
                        if(left*right<0&&Math.Abs(point.Y-root)<1e-6&&result.All(q=>Math.Abs(q.X-root)>1e-6)){
                            point.Kind=left>0?"正共沸（最低沸点 / 最高压）":"负共沸（最高沸点 / 最低压）";
                            result.Add(point);
                        }
                    }
                }catch(OperationCanceledException){throw;}
                catch(Exception ex){row.State.Warnings.Add("共沸区间未能确认 "+ex.Message);f=double.NaN;}
                x0=x;f0=f;
            }
            return result;
        }

        // SATD eliminates T,P at fixed density. Correct the predicted mid-step
        // onto the plane normal to the scaled secant in (rho/rhoc,T/Tc,P/Pc).
        internal static void Refine(string file,Track edge,DiagramData data,CancellationToken token)
        {
            var c=data.Limit.Critical;
            // Reconstruct isolated missed seed intervals with fresh SATD solves.
            // Keep a visible gap if the midpoint and off-center retries both fail.
            var input=edge.States.ToArray();
            bool liquid=edge.Kind=="L";
            Action<StatePoint,StatePoint,int> split=null;
            split=(a,b,depth)=>{
                token.ThrowIfCancellationRequested();
                if(a!=null&&b!=null&&depth<9){
                    double dd=(b.D-a.D)/c.D,dt=(b.T-a.T)/c.T,dp=(b.P-a.P)/c.P;
                    bool near=Math.Min(Math.Abs(a.D/c.D-1),Math.Abs(b.D/c.D-1))<=.3;
                    bool peak=Math.Max(a.P,b.P)>.995*data.Limit.MaxPointP&&data.Limit.MaxPointP>0
                        ||Math.Max(a.T,b.T)>.999*data.Limit.MaxPointT&&data.Limit.MaxPointT>0;
                    if(Math.Abs(dd)>(peak ? .006 : near ? .014 : .09)||Math.Abs(dp)>(near ? .012 : .06)){
                        double target=(dd*dd+dt*dt+dp*dp)/2,lo=0,hi=1,u=.5;
                        StatePoint mid=null;
                        for(int k=0;k<8;k++){
                            token.ThrowIfCancellationRequested();
                            try{mid=RefpropNative.Trace(file,a.D+u*(b.D-a.D),liquid);}
                            catch(Exception ex){
                                if(k<2){u=k==0 ? .48 : .52;continue;}
                                data.Miss(ex.Message);mid=null;break;
                            }
                            double r=u*dd*dd+(mid.T-a.T)/c.T*dt+(mid.P-a.P)/c.P*dp-target;
                            if(Math.Abs(r)<1e-4*target)break;
                            if(r>0)hi=u;else lo=u;
                            double next=u-r/(2*target);
                            u=next>lo&&next<hi?next:(lo+hi)*.5;
                        }
                        if(mid!=null){
                            data.Notice(mid);
                            split(a,mid,depth+1);split(mid,b,depth+1);return;
                        }
                        edge.States.Add(null);
                    }
                }
                edge.States.Add(b);
            };
            edge.States.Clear();edge.States.Add(input[0]);
            int last=0;
            for(int i=1;i<input.Length;i++){
                if(input[i]==null)continue;
                if(i-last>1){
                    double from=input[last].D,to=input[i].D;
                    for(int j=last+1;j<i;j++){
                        token.ThrowIfCancellationRequested();
                        try{
                            double d=from+(to-from)*(j-last-.15)/(i-last);
                            input[j]=RefpropNative.Trace(file,d,liquid);
                            data.Notice(input[j]);
                        }catch(Exception){/* Preserve failed-state break and the original diagnostic. */}
                    }
                }
                for(int j=last+1;j<=i;j++)split(input[j-1],input[j],0);
                last=i;
            }
        }
    }
}
