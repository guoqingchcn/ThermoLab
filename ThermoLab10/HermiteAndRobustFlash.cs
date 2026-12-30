using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace RefpropQuery
{
    internal sealed partial class FastFluidTable
    {
        // Curvilinear mapping (u,xi) -> (P,h). Keep h as a fourth cubic:
        // this avoids any resampling of nodal values or first derivatives.
        // Parameterizing each isobar by T lets TPRHO use a known phase.
        sealed class HermiteGrid : IGrid
        {
            readonly int nx,ny;
            readonly Node[] coefficients;
            struct Jet
            {
                public Node Value,Du,Dxi,Cross;
            }
            static Node Direction(StatePoint a,double dp,double dh)
            {
                double v=1/a.D;
                return new Node{H=dh,T=dh/a.Cp+a.JT*dp,
                    S=dh/a.T-v/a.T*dp,
                    V=v*a.Beta/a.Cp*dh+v*(a.Beta*a.JT-a.KappaT)*dp};
            }

            // Centered differences of *analytic first derivatives* in cell units.
            // Use one-sided fourth-order stencils at the outer two rows.
            static Node Mixed(Jet[,] a,int i,int j,bool alongP)
            {
                int k=alongP?i:j, n=a.GetLength(alongP?0:1);
                int sign=k<n/2?1:-1;
                int z=sign==1?k:n-1-k;
                int start=z<2?k-sign*z:k-2*sign;
                int x=alongP?start:i,y=alongP?j:start;
                Node p=alongP?a[x,y].Dxi:a[x,y].Du;
                if(alongP)x+=sign;else y+=sign;
                Node q=alongP?a[x,y].Dxi:a[x,y].Du;
                if(alongP)x+=sign;else y+=sign;
                Node r=alongP?a[x,y].Dxi:a[x,y].Du;
                if(alongP)x+=sign;else y+=sign;
                Node s=alongP?a[x,y].Dxi:a[x,y].Du;
                if(alongP)x+=sign;else y+=sign;
                Node t=alongP?a[x,y].Dxi:a[x,y].Du;
                if(z==0)return (p*(-25)+q*48+r*(-36)+s*16+t*(-3))*(sign/12.0);
                if(z==1)return (p*(-3)+q*(-10)+r*18+s*(-6)+t)*(sign/12.0);
                return (p+q*(-8)+s*8+t*(-1))*(sign/12.0);
            }

            static void Cubic(Node[] c,int offset,int stride,Node a,Node b,Node da,Node db)
            {
                c[offset]=a;
                c[offset+stride]=da;
                c[offset+2*stride]=(b+a*(-1))*3+da*(-2)+db*(-1);
                c[offset+3*stride]=(a+b*(-1))*2+da+db;
            }

            public HermiteGrid(Band band,StatePoint[,] data,bool liquid)
            {
                nx=data.GetLength(0)-1;ny=data.GetLength(1)-1;
                var jets=new Jet[nx+1,ny+1];
                var edge=new Grid(nx+1,2);
                for(int i=0;i<=nx;i++){
                    edge.Put(i,0,new Node(data[i,0]));
                    edge.Put(i,1,new Node(data[i,ny]));
                }
                edge.Finish();
                for(int i=0;i<=nx;i++){
                    double u=(double)i/nx;
                    double dp=band.Pressure(u)*(band.End-band.Start)*(1+band.Curve*(1-2*u))/nx;
                    double dt0=edge.EdgeSlope(i,0),dt1=edge.EdgeSlope(i,1);
                    for(int j=0;j<=ny;j++){
                        var a=data[i,j];
                        double f=(double)j/ny;
                        double shape=liquid?1-f:f;
                        double blend=shape*(.45+.55*shape);
                        if(liquid)blend=1-blend;
                        double dt=dt0*(1-blend)+dt1*blend;
                        double dxi=(data[i,ny].T-data[i,0].T)*(.45+1.1*shape)/ny;
                        // dh = cp (dT - muJT dP), including the moving boundary.
                        jets[i,j]=new Jet{Value=new Node(a),
                            Du=Direction(a,dp,a.Cp*(dt-a.JT*dp)),
                            Dxi=Direction(a,0,a.Cp*dxi)};
                    }
                }
                for(int i=0;i<=nx;i++)for(int j=0;j<=ny;j++)
                    jets[i,j].Cross=(Mixed(jets,i,j,true)+Mixed(jets,i,j,false))*.5;

                coefficients=new Node[checked(nx*ny*16)];
                Node[] tmp=new Node[16];
                for(int i=0;i<nx;i++)for(int j=0;j<ny;j++){
                    for(int k=0;k<2;k++){
                        Jet a=jets[i+k,j],b=jets[i+k,j+1];
                        Cubic(tmp,k*4,1,a.Value,b.Value,a.Dxi,b.Dxi);
                        Cubic(tmp,k*4+8,1,a.Du,b.Du,a.Cross,b.Cross);
                    }
                    for(int k=0;k<4;k++)
                        Cubic(coefficients,16*(i*ny+j)+k,4,tmp[k],tmp[4+k],tmp[8+k],tmp[12+k]);
                }
            }
            Node Row(int i,double y)
            {
                var c=coefficients;
                return ((c[i+3]*y+c[i+2])*y+c[i+1])*y+c[i];
            }
            public Node At(double x,double y)
            {
                x=Math.Max(0,Math.Min(nx,x*nx));y=Math.Max(0,Math.Min(ny,y*ny));
                int i=Math.Min(nx-1,(int)x),j=Math.Min(ny-1,(int)y),k=16*(i*ny+j);
                x-=i;y-=j;
                return ((Row(k+12,y)*x+Row(k+8,y))*x+Row(k+4,y))*x+Row(k,y);
            }
            // Derivative of the same bicubic used by the bracketed inverse.
            public double Slope(double x,double y,int mode)
            {
                x=Math.Max(0,Math.Min(nx,x*nx));y=Math.Max(0,Math.Min(ny,y*ny));
                int i=Math.Min(nx-1,(int)x),j=Math.Min(ny-1,(int)y),k=16*(i*ny+j);
                x-=i;y-=j;
                double d=0;
                for(int m=k+12;m>=k;m-=4)
                    d=d*x+(3*Value(coefficients[m+3],mode)*y+2*Value(coefficients[m+2],mode))*y+
                        Value(coefficients[m+1],mode);
                return d*ny;
            }
        }

        void Sample(StatePoint[,] grid,int i,double p,StatePoint start,double end,bool reverse)
        {
            int n=grid.GetLength(1)-1;
            grid[i,reverse?n:0]=RefpropNative.Knot(File,start.T,p,0,start,0);
            for(int k=1;k<=n;k++){
                double f=(double)k/n,t=start.T+(end-start.T)*f*(.45+.55*f);
                int j=reverse?n-k:k;
                var previous=grid[i,reverse?j+1:j-1];
                grid[i,j]=RefpropNative.Knot(File,t,p,reverse||p>=CriticalP&&t<CriticalT?1:2,null,previous.D/previous.M*Math.Exp(-previous.Beta*(t-previous.T)));
                if((grid[i,j].H-grid[i,reverse?j+1:j-1].H)*(reverse?-1:1)<=0)
                    throw new InvalidOperationException("Single-phase grid enthalpy is not monotone.");
            }
        }
    }

    internal static partial class RefpropNative
    {
        internal static string TableReference {get{return Volatile.Read(ref referenceCode);}}

        [DllImport(Library)]
        static extern void TPRHOdll(ref double t,ref double p,double[] z,ref int phase,ref int guess,
            ref double d,out int error,[Out] byte[] message,int length);

        // Called inside the table constructor's native transaction. Reuse the
        // exact density of PQ endpoints, avoiding ambiguous TP boundary roots.
        internal static StatePoint Knot(string file,double t,double p,int phase,StatePoint known,double seed)
        {
            lock(RefpropNative.Gate){
                var r=known??new StatePoint{T=t,P=p,M=molarMass};
                double d=r.D/r.M;
                if(known==null)d=seed;
                double calc,pd;
                for(int step=0;;step++){
                    if(step==3||!(d>0)){
                        int guess=0,err;
                        var msg=new byte[Short];
                        TPRHOdll(ref t,ref p,composition,ref phase,ref guess,ref d,out err,msg,Short);
                        if(err>0||!(d>0))return Query(file,"TP",t,p,false,false);
                        step=3;
                    }
                    double u,cv,w,zz,a,g,pdd,pt,dt,dp,ptt,ptd,x,y;
                    THERM2dll(ref t,ref d,composition,out calc,out u,out r.H,out r.S,out cv,out r.Cp,out w,
                        out zz,out r.JT,out a,out g,out r.KappaT,out r.Beta,out pd,out pdd,out pt,
                        out dt,out dp,out ptt,out ptd,out x,out y);
                    if(known!=null||step==3||Math.Abs(calc-p)<2e-10*Math.Max(1,p))break;
                    double correction=(calc-p)/pd;
                    // Halley's density step using THERM2 pressure derivatives.
                    double next=d-correction/(1-.5*correction*pdd/pd);
                    d=pd>0&&Math.Abs(next/d-1)<.15?next:0;
                }
                r.H/=r.M;r.S/=r.M;r.Cp/=r.M;r.D=d*r.M;
                if(!(pd>0&&r.Cp>0&&Math.Abs(calc-p)<1e-5*Math.Max(p,1)&&Number.Valid(r.JT+r.Beta+r.KappaT)))
                    throw new InvalidOperationException("Invalid THERM2 knot "+file+" T="+Number.Show(t)+" P="+Number.Show(p));
                return r;
            }
        }
    }
    internal static partial class RefpropNative
    {
        [DllImport(Library)]
        static extern void LIMITXdll(byte[] method,ref double t,ref double d,ref double p,double[] z,
            out double min,out double max,out double dmax,out double pmax,out int error,
            [Out] byte[] message,int methodLength,int messageLength);

        static int recoveries;
        internal static int RobustRecoveryCount {get{return Volatile.Read(ref recoveries);}}

        // Native units through the whole recovery path: mol/L, J/mol and mole quality.
        // Only the independent variable of the outer PQ solve is mass quality.
        sealed class FlashResult
        {
            internal double T,P,D,Dl,Dv,Q,U,H,S,Cv,Cp,W;
            internal readonly double[] X=new double[N],Y=new double[N];
            internal double Target(string pair){return pair=="TP"?T:pair=="PH"?H:S;}
            internal void CopyTo(StatePoint state)
            {
                state.T=T;state.P=P;state.U=U;state.H=H;state.S=S;
                state.Cv=Cv;state.Cp=Cp;state.W=W;
            }
        }

        // All private native helpers below execute in QueryComposition's Gate.
        // A raw flash must never recursively enter the public retry policy.
        static FlashResult Raw(string pair,double a,double b,double[] z,int flags)
        {
            var v=new FlashResult();
            int err;
            var msg=new byte[Short];
            ABFLSHdll(Field(pair,2),ref a,ref b,z,ref flags,out v.T,out v.P,out v.D,
                out v.Dl,out v.Dv,v.X,v.Y,out v.Q,out v.U,out v.H,out v.S,
                out v.Cv,out v.Cp,out v.W,out err,msg,2,Short);
            if(err>0)throw new InvalidOperationException(Detail(err,msg));
            if(!(v.D>0&&v.T>0&&v.P>0&&v.Q> -9999900&&Number.Valid(v.H+v.S+v.Q)))
                throw new InvalidOperationException("Invalid ABFLSH result.");
            if(pair=="PQ"&&v.Q>0&&v.Q<1&&!Balanced(v,z,1e-8))
                throw new InvalidOperationException("PQ split violates mole balance.");
            return v;
        }
        static bool Balanced(FlashResult v,double[] z,double tolerance)
        {
            for(int i=0;i<componentNames.Length;i++)
                if(!(Math.Abs(z[i]-(1-v.Q)*v.X[i]-v.Q*v.Y[i])<tolerance))return false;
            return true;
        }
        static void Domain(double t,double d,double p,double[] z)
        {
            double min,max,dmax,pmax;
            int err;
            var msg=new byte[Short];
            LIMITXdll(Field("EOS",3),ref t,ref d,ref p,z,out min,out max,out dmax,out pmax,
                out err,msg,3,Short);
            if(err>0||Math.Abs(err)>=16||t<min||t>max||p>pmax)
                throw new InvalidOperationException(Detail(err,msg)+" EOS T="+Number.Show(t)+
                    " K ["+Number.Show(min)+", "+Number.Show(max)+"], P="+Number.Show(p)+" kPa");
        }

        static FlashResult SingleRoot(double t,double p,double[] z,int phase)
        {
            int guess=0,err;
            double d=0,calc,jt;
            var msg=new byte[Short];
            TPRHOdll(ref t,ref p,z,ref phase,ref guess,ref d,out err,msg,Short);
            if(err>0||!(d>0))throw new InvalidOperationException(Detail(err,msg));
            var v=new FlashResult{T=t,P=p,D=d,Q=phase==1?-998:998};
            THERMdll(ref t,ref d,z,out calc,out v.U,out v.H,out v.S,out v.Cv,out v.Cp,out v.W,out jt);
            if(!(v.Cp>0&&v.W>0&&Number.Valid(v.S+v.H)&&Math.Abs(calc-p)<1e-6*Math.Max(p,1)))
                throw new InvalidOperationException("TPRHO/THERM unstable or inconsistent root.");
            return v;
        }
        static void Swap(ref double a,ref double b){double temp=a;a=b;b=temp;}

        // Brent-Dekker. b is the endpoint with smaller residual, c,d are
        // previous iterates. Reject interpolation steps without sufficient progress.
        static double Brent(Func<double,double> f,double a,double b,double fa,double fb,double tol)
        {
            if(Math.Abs(fa)<=tol)return a;
            if(Math.Abs(fb)<=tol)return b;
            if(!(fa*fb<0))throw new InvalidOperationException("Target outside flash bracket.");
            if(Math.Abs(fa)<Math.Abs(fb)){Swap(ref a,ref b);Swap(ref fa,ref fb);}
            double c=a,fc=fa,d=c;
            bool bisect=true;
            for(int i=0;i<80;i++){
                double s;
                if(fa!=fc&&fb!=fc)
                    s=a*fb*fc/((fa-fb)*(fa-fc))+b*fa*fc/((fb-fa)*(fb-fc))+c*fa*fb/((fc-fa)*(fc-fb));
                else s=b-fb*(b-a)/(fb-fa);
                double span=Math.Abs(bisect?b-c:c-d);
                bisect=!Number.Valid(s)||(s-b)*(s-(3*a+b)/4)>=0||
                    Math.Abs(s-b)>=span*.5||span<1e-13;
                if(bisect)s=(a+b)/2;
                if(s==a||s==b)break;
                double fs=f(s);
                if(!Number.Valid(fs))throw new InvalidOperationException("Nonfinite flash residual.");
                if(Math.Abs(fs)<=tol)return s;
                d=c;c=b;fc=fb;
                if(fa*fs<0){b=s;fb=fs;}else{a=s;fa=fs;}
                if(Math.Abs(fa)<Math.Abs(fb)){Swap(ref a,ref b);Swap(ref fa,ref fb);}
            }
            throw new InvalidOperationException("Brent flash did not converge, residual="+Number.Show(fb));
        }

        static FlashResult QualityRoot(double p,double massQ,double[] z,double mass)
        {
            // Some DLL versions do not honor flag 200 consistently. Invert
            // q_mass=q_mol*M_v/M_feed without ever feeding a mass q as mole q.
            if(massQ==0||massQ==1){
                FlashResult v=Raw("PQ",p,massQ,z,200);
                if(Math.Abs(v.Q-massQ)>1e-8)throw new InvalidOperationException("Wrong PQ endpoint.");
                return v;
            }
            Func<FlashResult,double> error=delegate(FlashResult s){
                double mv;WMOLdll(s.Y,out mv);
                return s.Q*mv/mass-massQ;
            };
            try{
                FlashResult v=Raw("PQ",p,massQ,z,200);
                if(Math.Abs(error(v))<1e-10)return v;
            }catch(InvalidOperationException){
                // A mass flash can fail even when the molar solver converges.
            }
            double q=Brent(delegate(double u){return error(Raw("PQ",p,u,z,0));},
                0,1,-massQ,1-massQ,1e-10);
            return Raw("PQ",p,q,z,0);
        }

        static FlashResult BracketFlash(string pair,double a,double b,double[] z,double mass)
        {
            if(pair!="TP"&&pair!="PH"&&pair!="PS")
                throw new InvalidOperationException("Pressure bracket unavailable for "+pair);
            double p=pair=="TP"?b:a,target=pair=="TP"?a:b;
            if(pair=="TP")Domain(target,0,p,z);
            FlashResult l=QualityRoot(p,0,z,mass),v=QualityRoot(p,1,z,mass);
            double left=l.Target(pair)-target,right=v.Target(pair)-target;
            double tol=pair=="TP"?2e-7:pair=="PH"?2e-5:2e-7;
            if(!(right>left&&v.T>=l.T))throw new InvalidOperationException("Ambiguous bubble/dew bracket.");
            if(Math.Abs(left)<=tol)return l;
            if(Math.Abs(right)<=tol)return v;
            if(left<0&&right>0){
                Func<double,FlashResult> equilibrium=delegate(double quality){
                    try{return QualityRoot(p,quality,z,mass);}
                    catch(InvalidOperationException){
                        // Both PQ formulations may fail (PQFL2 226). Invert
                        // native TP mass quality along this same isobaric glide.
                        if(!(v.T-l.T>1e-6))throw;
                        double temp=Brent(delegate(double t){
                            var state=Raw("TP",t,p,z,0);
                            if(state.Q<0)return -quality;
                            if(state.Q>1)return 1-quality;
                            double mv;WMOLdll(state.Y,out mv);
                            return state.Q*mv/mass-quality;
                        },l.T,v.T,-quality,1-quality,1e-9);
                        return Raw("TP",temp,p,z,0);
                    }
                };
                FlashResult root;
                try{
                    double q=Brent(delegate(double quality){
                        return equilibrium(quality).Target(pair)-target;
                    },0,1,left,right,tol);
                    root=equilibrium(q);
                }catch(InvalidOperationException){
                    // For narrow glides PQ can be noisy at the last few ulps.
                    // Keep the original bracket and solve in temperature.
                    if(pair=="TP"||v.T-l.T<1e-6)throw;
                    double t=Brent(delegate(double temp){
                        return Raw("TP",temp,p,z,0).Target(pair)-target;
                    },l.T,v.T,left,right,tol);
                    root=Raw("TP",t,p,z,0);
                }
                if(!(root.Q>0&&root.Q<1&&Math.Abs(root.Target(pair)-target)<=tol))
                    throw new InvalidOperationException("Equilibrium root outside flash tolerance.");
                return root;
            }
            int phase=left>0?1:2;
            if(pair=="TP")return SingleRoot(target,p,z,phase);
            double min,max,dmax,pmax;
            LIMITSdll(Field("EOS",3),z,out min,out max,out dmax,out pmax,3);
            double edge=phase==1?l.T:v.T,fe=phase==1?left:right;
            Func<double,double> residual=delegate(double t){
                return SingleRoot(t,p,z,phase).Target(pair)-target;
            };
            // Expand away from saturation, avoiding a blind trial at Tmin.
            for(double step=2;step<1e5;step*=2){
                double end=phase==1?Math.Max(edge-step,min):Math.Min(edge+step,max);
                double other=residual(end);
                if(other*fe<=0)
                    return SingleRoot(Brent(residual,edge,end,fe,other,tol),p,z,phase);
                if(end==min||end==max)break;
            }
            throw new InvalidOperationException("Enthalpy or entropy outside EOS temperature limits.");
        }

        static bool MissedTarget(string pair,double b,double h,double s,double mass)
        {
            return (pair=="PH"&&Math.Abs(h-b)>1e-4*mass)||(pair=="PS"&&Math.Abs(s-b)>1e-6*mass);
        }

        static FlashResult RobustMixtureFlash(string pair,double a,double b,double[] z,
            int flags,StatePoint r,string original,bool forceBracket)
        {
            lock(RefpropNative.Gate){
                bool branch=!System.Linq.Enumerable.SequenceEqual(z,composition);
                string detail=original;
                try{
                    if(!spline||branch){
                        int err;
                        var msg=new byte[Short];
                        SATSPLNdll(z,out err,msg,Short);
                        spline=!branch&&err<=0;
                        if(err!=0)detail+=" / "+Detail(err,msg);
                    }
                    FlashResult v=null;
                    if(!forceBracket){
                        try{v=Raw(pair,a,b,z,flags);}
                        catch(InvalidOperationException e){detail+=" / retry "+e.Message;}
                    }
                    if(v!=null&&MissedTarget(pair,b,v.H,v.S,r.M))v=null;
                    if(v==null)v=BracketFlash(pair,a,b,z,r.M);
                    Domain(v.T,v.D,v.P,z);
                    if(v.Q>=0&&v.Q<=1&&!Balanced(v,z,1e-6))
                        throw new InvalidOperationException("Recovered split violates mole balance.");
                    r.Warnings.Add("Mixture flash recovered: "+detail);
                    return v;
                }catch(InvalidOperationException e){
                    throw new InvalidOperationException(detail+" / "+e.Message,e);
                }finally{
                    // A branch envelope belongs to another composition. Force
                    // SETUP on the next feed access, including a cached recipe.
                    if(branch){spline=false;active=null;}
                }
            }
        }
    }
}
