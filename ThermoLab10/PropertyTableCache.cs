using System;
using System.Threading;

namespace RefpropQuery
{
    // Each tensor is an interpolating cubic spline in log pressure and quality
    // or fitted enthalpy. Only the constructor writes the coefficient arrays.
    internal sealed partial class FastFluidTable
    {
        struct Node
        {
            public double H,S,T,V;
            public Node(StatePoint p){H=p.H;S=p.S;T=p.T;V=1/p.D;}
            public static Node operator +(Node a,Node b){
                return new Node{H=a.H+b.H,S=a.S+b.S,T=a.T+b.T,V=a.V+b.V};
            }
            public static Node operator *(Node a,double b){
                return new Node{H=a.H*b,S=a.S*b,T=a.T*b,V=a.V*b};
            }
        }

        // Convert data to cubic B-spline controls. Not-a-knot end conditions
        // impose zero fourth differences at the first and last interior knots.
        interface IGrid {Node At(double u,double v);}
        sealed class Grid : IGrid
        {
            readonly Node[,] c;
            readonly int nx,ny;
            public Grid(int x,int y){nx=x;ny=y;c=new Node[x+2,y+2];}
            public void Put(int i,int j,Node v){c[i+1,j+1]=v;}
            static void Fit(Node[] a,int n,double[] fac){
                if(n==2){
                    a[0]=a[1]*2+a[2]*(-1);a[3]=a[2]*2+a[1]*(-1);return;
                }
                Node first=a[1],last=a[n],second=a[2],penultimate=a[n-1];
                a[2]=(a[2]*8+(a[1]+a[3])*(-1))*(1.0/6);
                a[n-1]=(a[n-1]*8+(a[n]+a[n-2])*(-1))*(1.0/6);
                fac[2]=0;
                for(int i=3;i<=n-2;i++){
                    fac[i]=1/(4-fac[i-1]);
                    a[i]=(a[i]*6+a[i-1]*(-1))*fac[i];
                }
                for(int i=n-2;i>=3;i--)a[i]=a[i]+a[i+1]*(-fac[i]);
                a[1]=second*6+a[2]*(-4)+a[3]*(-1);
                a[n]=penultimate*6+a[n-1]*(-4)+a[n-2]*(-1);
                a[0]=first*6+a[1]*(-4)+a[2]*(-1);
                a[n+1]=last*6+a[n]*(-4)+a[n-1]*(-1);
            }
            public void Finish(){
                var a=new Node[Math.Max(nx,ny)+2];var f=new double[a.Length];
                for(int i=1;i<=nx;i++){
                    for(int j=1;j<=ny;j++)a[j]=c[i,j];
                    Fit(a,ny,f);
                    for(int j=0;j<=ny+1;j++)c[i,j]=a[j];
                }
                for(int j=0;j<=ny+1;j++){
                    for(int i=1;i<=nx;i++)a[i]=c[i,j];
                    Fit(a,nx,f);
                    for(int i=0;i<=nx+1;i++)c[i,j]=a[i];
                }
            }
            // Derivative of the not-a-knot boundary curve at a pressure knot.
            public double EdgeSlope(int i,int j){
                return .5*(c[i+2,j+1].T-c[i,j+1].T);
            }
            struct Basis
            {
                public int I;
                public double A,B,C,D;
                public Basis(double x,int n){
                    x=Math.Max(0,Math.Min(1,x))*(n-1);
                    I=Math.Min(n-2,(int)x);
                    double t=x-I,r=1-t;
                    A=r*r*r/6;D=t*t*t/6;
                    B=2.0/3-t*t+3*D;C=2.0/3-r*r+3*A;
                }
                public Node Sum(Node a,Node b,Node c,Node d){return a*A+b*B+c*C+d*D;}
            }
            Node Row(int i,Basis y){
                int j=y.I;
                return y.Sum(c[i,j],c[i,j+1],c[i,j+2],c[i,j+3]);
            }
            public Node At(double u,double v){
                var x=new Basis(u,nx);var y=new Basis(v,ny);int i=x.I;
                return x.Sum(Row(i,y),Row(i+1,y),Row(i+2,y),Row(i+3,y));
            }
        }
        sealed class Band
        {
            public double Start,End,Curve;
            public Grid Wet;
            public IGrid Liquid,Gas;
            public double Pressure(double x){return Math.Exp(Start+(End-Start)*x*(1+Curve*(1-x)));}
            public double X(double p){double f=(Math.Log(p)-Start)/(End-Start);
                // A quadratic spacing of ln(P) concentrates knots at the critical end.
                return Curve==0?f:2*f/(1+Curve+Math.Sqrt(Math.Max(0,(1+Curve)*(1+Curve)-4*Curve*f)));}
        }
        readonly Band sub,super;
        public readonly string File;
        public readonly string ReferenceState;
        private int fallbackCount;
        public int FallbackCount {get{return Volatile.Read(ref fallbackCount);}}
        public readonly double MinP,MaxP,CriticalP,CriticalT;
        readonly double mass,saturationCap,criticalBand;
        // Keep at most one reusable table for interactive solves. A publication
        // is a single reference assignment, so concurrent readers never wait.
        static volatile FastFluidTable recent;
        internal static FastFluidTable ForCycle(string file,double lo,double hi,CancellationToken token){
            token.ThrowIfCancellationRequested();
            var previous=recent;
            if(previous!=null&&previous.epoch==RefpropNative.ReferenceEpoch&&previous.ReferenceState==RefpropNative.ReferenceState&&previous.File==file&&previous.MinP<=lo&&previous.MaxP>=hi)return previous;
            var result=new FastFluidTable(file,lo,hi,48,64,token);
            recent=result;
            return result;
        }
        public static FastFluidTable Build(string file,double pMin,double pMax,int nP=48,int nH=64){
            return new FastFluidTable(file,pMin,pMax,nP,nH,CancellationToken.None);
        }
        readonly bool legacy,mixture;
        readonly int epoch;
        internal FastFluidTable(string file,double lo,double hi,int np,int nh,CancellationToken token,bool baseline=false){
            legacy=baseline;
            if(!(lo>0&&hi>lo&&Number.Valid(hi))||np<5||nh<5)throw new ArgumentOutOfRangeException("grid");
            File=file;MinP=lo;MaxP=hi;
            lock(RefpropNative.Gate){
                epoch=RefpropNative.ReferenceEpoch;
                ReferenceState=RefpropNative.ReferenceState;
                var lim=RefpropNative.Limits(file);
                CriticalT=lim.Critical.T;CriticalP=lim.Critical.P;mass=lim.Critical.M;
                bool mix=mixture=file.StartsWith("@")||file.EndsWith(".MIX",StringComparison.OrdinalIgnoreCase);
                // SATP becomes singular at Pc. Never extrapolate a tie line across it.
                saturationCap=CriticalP*(mix ? 0.995:.999);
                criticalBand=CriticalP*.96;
                if(lo<criticalBand)sub=Make(lo,Math.Min(hi,saturationCap),np,nh,mix?9:2,lim,token);
                if(hi>=CriticalP){
                    // The supercritical band often spans only a small fraction of
                    // the total log pressure range. Retain at least half the rows.
                    double fraction=Math.Log(hi/Math.Max(lo,CriticalP))/Math.Log(hi/lo);
                    int rows=legacy?np:Math.Max(5,(int)Math.Ceiling(np*Math.Max(.5,fraction)));
                    super=Make(Math.Max(lo,CriticalP),Math.Max(hi,CriticalP*1.000001),rows,nh*2,0,lim,token);
                }
            }
        }
        Band Make(double lo,double hi,int np,int nh,int nq,Boundary lim,CancellationToken token){
            if(lo>=hi)throw new ArgumentException("压力区间过窄。");
            var b=new Band{Start=Math.Log(lo),End=Math.Log(hi)};
            if(nq>0&&hi>.86*CriticalP)b.Curve=1-Math.Sqrt(Math.Log(CriticalP/hi)/Math.Log(CriticalP/lo));
            var liquid=nq>0&&!legacy?new StatePoint[np,nh]:null;
            var gas=legacy?null:new StatePoint[np,nh];
            if(nq>0)b.Wet=new Grid(np,nq);
            if(legacy){b.Gas=new Grid(np,nh);if(nq>0)b.Liquid=new Grid(np,nh);}
            double tc=lim.Critical.T;
            for(int i=0;i<np;i++){
                token.ThrowIfCancellationRequested();
                double p=b.Pressure((double)i/(np-1));
                double low=Math.Max(lim.MinT+.1,tc*.52),high=Math.Min(lim.MaxT-.1,tc*1.42);
                double melt=RefpropNative.SolidT(File,p,false);
                if(Number.Valid(melt))low=Math.Max(low,melt+.1);
                if(nq>0){
                    var l=RefpropNative.Query(File,"PQ",p,0,false,true);
                    var g=RefpropNative.Query(File,"PQ",p,1,false,true);
                    if(!(g.H>l.H))throw new InvalidOperationException("气液边界无效。");
                    b.Wet.Put(i,0,new Node(l));b.Wet.Put(i,nq-1,new Node(g));
                    if(nq>2)FillWet(b.Wet,i,p,l,g,nq);
                    low=Math.Min(l.T-.01,low);
                    if(legacy){
                        Fill((Grid)b.Liquid,i,p,nh,l,low,true);
                        Fill((Grid)b.Gas,i,p,nh,g,high,false);
                    }else{
                        Sample(liquid,i,p,l,low,true);
                        Sample(gas,i,p,g,high,false);
                    }
                }else{
                    var first=RefpropNative.Query(File,"TP",low,p,false,true);
                    if(legacy)Fill((Grid)b.Gas,i,p,nh,first,high,false);
                    else Sample(gas,i,p,first,high,false);
                }
            }
            if(nq>0)b.Wet.Finish();
            if(legacy){
                ((Grid)b.Gas).Finish();
                if(nq>0)((Grid)b.Liquid).Finish();
            }else{
                b.Gas=new HermiteGrid(b,gas,false);
                if(nq>0)b.Liquid=new HermiteGrid(b,liquid,true);
            }
            return b;
        }

        // The saturation endpoints remain native PQ flashes. Sample inside the
        // measured glide in temperature, then interpolate the native mass qualities
        // onto the regular Q coordinates. This avoids nested equilibrium iterations
        // in PQ for blends. Reject wrong roots and fall back to PQ if necessary.
        void FillWet(Grid grid,int row,double p,StatePoint l,StatePoint g,int nq){
            const int steps=14;
            var a=new Node[steps+1];var q=new double[steps+1];
            a[0]=new Node(l);int count=1;
            if(g.T-l.T>1e-5){
                for(int k=1;k<steps;k++){
                    StatePoint state;
                    try{state=RefpropNative.Query(File,"TP",l.T+(g.T-l.T)*k/steps,p,false,true);}
                    catch(InvalidOperationException){continue;}
                    if(!(state.Q>q[count-1]+.015&&state.Q<.985&&state.H>a[count-1].H&&state.H<g.H))continue;
                    q[count]=state.Q;a[count++]=new Node(state);
                }
            }
            q[count]=1;a[count++]=new Node(g);
            double prev=l.H;
            for(int j=1;j<nq-1;j++){
                double target=(double)j/(nq-1);
                Node v=new Node();
                if(count>=6)v=Resample(a,q,count,target);
                if(!(v.V>0&&v.T>=l.T&&v.T<=g.T&&v.H>prev&&v.H<g.H))
                    v=new Node(RefpropNative.Query(File,"PQ",p,target,false,true));
                grid.Put(row,j,v);prev=v.H;
            }
        }
        static Node Resample(Node[] data,double[] x,int count,double target){
            int m=Array.BinarySearch(x,0,count,target);
            if(m>=0)return data[m];
            int first=Math.Max(0,Math.Min(count-4,(~m)-2));
            Node v=new Node();
            for(int k=first;k<first+4;k++){
                double w=1;
                for(int l=first;l<first+4;l++)if(k!=l)w*=(target-x[l])/(x[k]-x[l]);
                v=v+data[k]*w;
            }
            return v;
        }

        // Sampling TP in a known phase avoids a PH flash at every knot.
        // Resample the nonuniform enthalpies onto the fitted coordinate.
        void Fill(Grid grid,int i,double p,int n,StatePoint start,double end,bool reverse){
            // The dense enthalpy grid is resampled from TP flashes in each band.
            int count=p>=CriticalP&&File.EndsWith(".FLD",StringComparison.OrdinalIgnoreCase)?n:Math.Max(12,(n+1)/2);
            Node[] a=new Node[count];a[0]=new Node(start);
            for(int k=1;k<count;k++){
                double f=(double)k/(count-1);
                double t=start.T+(end-start.T)*f*(.45+.55*f);
                a[k]=new Node(RefpropNative.Query(File,"TP",t,p,false,true));
                if(!((a[k].H-a[k-1].H)*(reverse?-1:1)>0))throw new InvalidOperationException("单相网格焓非单调。");
            }
            if(reverse)Array.Reverse(a);
            var axis=new double[count];
            for(int k=0;k<count;k++)axis[k]=a[k].H;
            for(int j=0;j<n;j++){
                double h=a[0].H+(a[count-1].H-a[0].H)*j/(n-1);
                Node v=Resample(a,axis,count,h);
                v.H=h;grid.Put(i,j,v);
            }
        }
        Band Region(double p){
            if(!(p>=MinP&&p<=MaxP))throw new ArgumentOutOfRangeException("p");
            return p<CriticalP?sub:super;
        }
        StatePoint State(double p,Node v,double q){
            if(!(v.V>0&&v.T>0))throw new ArgumentOutOfRangeException("grid");
            var result=new StatePoint{M=mass,T=v.T,D=1/v.V,S=v.S,H=v.H,P=p,Q=q,U=v.H-p*v.V,
                W=double.NaN,Cp=double.NaN,Cv=double.NaN};
            return result;
        }
        public StatePoint EvalPQ(double p,double q){
            CheckReference();
            if(!(p>=MinP&&p<CriticalP))throw new ArgumentOutOfRangeException("p");
            if(!(q>=0&&q<=1))throw new ArgumentOutOfRangeException("q");
            if(p>MaxP)throw new ArgumentOutOfRangeException("p");
            if(p>=criticalBand)return Native("PQ",p,q);
            var b=Region(p);
            return State(p,b.Wet.At(b.X(p),q),q);
        }
        public StatePoint EvalPH(double p,double h){return Solve(p,h,0);}
        public StatePoint EvalPS(double p,double s){return Solve(p,s,1);}
        public StatePoint EvalTP(double t,double p){return Solve(p,t,2);}
        static double Value(Node v,int mode){return mode==0?v.H:mode==1?v.S:v.T;}
        StatePoint Native(string pair,double a,double b){
            lock(RefpropNative.Gate){
                CheckReference();
                Interlocked.Increment(ref fallbackCount);
                return RefpropNative.Query(File,pair,a,b,false,true);
            }
        }
        void CheckReference(){
            if(epoch!=RefpropNative.ReferenceEpoch||ReferenceState!=RefpropNative.TableReference)
                throw new InvalidOperationException("Property table reference state has changed.");
        }
        StatePoint Solve(double p,double target,int mode){
            CheckReference();
            if(!(p>=MinP&&p<=MaxP))throw new ArgumentOutOfRangeException("p");
            if(!Number.Valid(target))throw new ArgumentOutOfRangeException("target");
            if(p<criticalBand||p>=CriticalP){
                try{
                    StatePoint v=Interpolate(p,target,mode);
                    CheckReference();
                    return v;
                }catch(ArithmeticException){ /* non-monotonic slope or inversion failure */ }
                catch(ArgumentOutOfRangeException){if(p<criticalBand)throw;}
            }
            return mode==2?Native("TP",target,p):Native(mode==0?"PH":"PS",p,target);
        }
        StatePoint Interpolate(double p,double target,int mode){
            var b=Region(p);double x=b.X(p);
            IGrid g=b.Gas;double tag=998;
            if(b.Wet!=null){
                var l=b.Wet.At(x,0);var v=b.Wet.At(x,1);
                if(target<Value(l,mode)){g=b.Liquid;tag=-998;}
                else if(target<=Value(v,mode))g=b.Wet;
            }else tag=999;
            Node left=g.At(x,0),right=g.At(x,1);
            double min=Value(left,mode),max=Value(right,mode);
            if(!(max>min))throw new ArithmeticException("Degenerate table interval");
            if(!(target>=min-1e-10&&target<=max+1e-10))throw new ArgumentOutOfRangeException("target");
            double lo=0,hi=1,f=Math.Min(1,Math.Max(0,(target-min)/(max-min)));
            for(int j=0;j<24;j++){
                var v=g.At(x,f);double err=Value(v,mode)-target;
                if(Math.Abs(err)<1e-10){
                    if(g==b.Wet){
                        if(f<1e-4||f>1-1e-4||mode==2&&Math.Min(v.T-left.T,right.T-v.T)<.01)
                            throw new ArithmeticException("Saturation lip");
                        return State(p,v,f);
                    }
                    if(b.Wet==null)tag=v.T<CriticalT?-998:999;
                    var result=State(p,v,tag);
                    // Along an isobar dH = T dS = Cp dT. Test the local slopes,
                    // including both sides of the cell, before accepting a state.
                    double df=1e-5;
                    Node a=g.At(x,Math.Max(0,f-df)),z=g.At(x,Math.Min(1,f+df));
                    double dt=z.T-a.T,dh=z.H-a.H;
                    double cp=dh/dt, beta=(z.V-a.V)/(v.V*dt);
                    if(!(dh>0&&dt>0&&cp>0&&Number.Valid(cp)&&Number.Valid(beta)) ||
                        Math.Abs(v.T*(z.S-a.S)/dh-1)>1e-4 ||
                        Math.Abs(beta)>.05 ||
                        (b.Wet!=null&&Math.Abs(v.T-(g==b.Liquid?right.T:left.T))<.15) ||
                        (b.Wet==null&&(mixture||Math.Abs(v.T-CriticalT)<.12*CriticalT ||
                         Math.Abs(v.T-CriticalT*Math.Pow(p/CriticalP,.16))<.08*CriticalT)))
                        throw new ArithmeticException("Unsafe property slope or phase boundary");
                    if(f>df&&f<1-df&&Math.Abs((z.H-v.H)/(z.T-v.T)-(v.H-a.H)/(v.T-a.T))>cp*1e-4)
                        throw new ArithmeticException("Unresolved Cp gradient");
                    result.Cp=cp;result.Beta=beta;
                    return result;
                }
                if(err>0)hi=f;else lo=f;
                // At fixed pressure dh/ds = T. For the quality and temperature
                // inversions differentiate the very same polynomial numerically.
                double d;
                if(g is HermiteGrid)d=((HermiteGrid)g).Slope(x,f,mode);
                else if(mode==1&&g!=b.Wet)d=(right.H-left.H)/v.T;
                else{
                    double step=f>.5?-1e-5:1e-5;
                    d=(Value(g.At(x,f+step),mode)-Value(v,mode))/step;
                }
                double next=f-err/d;
                f=next>lo&&next<hi?next:(lo+hi)*.5;
            }
            throw new ArithmeticException("代理插值反算未收敛。");
        }
        internal StatePoint EvalTQ(double t,double q){
            CheckReference();
            if(sub==null||!(q>=0&&q<=1))throw new ArgumentOutOfRangeException("t");
            double l=0,h=1,tl=sub.Wet.At(0,q).T,th=sub.Wet.At(1,q).T;
            if(!(t>=tl&&t<=th&&th>tl))throw new ArgumentOutOfRangeException("t");
            double m=(t-tl)/(th-tl);
            for(int i=0;i<32;i++){
                var v=sub.Wet.At(m,q);
                if(Math.Abs(v.T-t)<1e-9){double p=sub.Pressure(m);return p>=criticalBand?Native("TQ",t,q):State(p,v,q);}
                if(v.T<t)l=m;else h=m;
                double step=m>.5?-1e-5:1e-5;
                double next=m+(t-v.T)*step/(sub.Wet.At(m+step,q).T-v.T);
                m=next>l&&next<h?next:(l+h)/2;
            }
            throw new ArgumentOutOfRangeException("t");
        }
    }

    internal partial class CycleSolver
    {
        FastFluidTable table;
        bool interpolate,exactPass;
        readonly bool explicitProxy;
        // A constant-pressure pure-fluid tie line is exactly linear in mass
        // quality for h, s, v and u. During the final pass both end states
        // are native PQ results. Never use this shortcut for a blend or dP.
        StatePoint Interior(double p,double h,StatePoint l,StatePoint v){
            if(l==null||h<=l.H||h>=v.H)return Flash("PH",p,h);
            double q=(h-l.H)/(v.H-l.H);
            return new StatePoint{P=p,T=l.T,H=h,Q=q,M=l.M,
                S=l.S+q*(v.S-l.S),U=l.U+q*(v.U-l.U),D=1/((1-q)/l.D+q/v.D),
                W=double.NaN,Cp=double.NaN,Cv=double.NaN};
        }
        internal CycleSolver(string id,CancellationToken cancel,FastFluidTable proxy):this(id,cancel){
            if(proxy!=null&&proxy.ReferenceState!=RefpropNative.ReferenceState)throw new ArgumentException("代理表参考态已失效。");
            if(proxy!=null&&proxy.File!=id)throw new ArgumentException("代理表与工质不符。");
            table=proxy;explicitProxy=proxy!=null;
        }
        StatePoint Approximate(string pair,double a,double b){
            switch(pair){
                case "PH":return table.EvalPH(a,b);
                case "PS":return table.EvalPS(a,b);
                case "PQ":return table.EvalPQ(a,b);
                case "TP":return table.EvalTP(a,b);
                case "TQ":return table.EvalTQ(a,b);
                default:throw new ArgumentException(pair);
            }
        }
        internal CycleResult Preview(CycleSpec spec){
            if(table==null||spec.Boundary!=0)throw new InvalidOperationException("云图需要指定蒸发与冷凝温度。");
            interpolate=true;
            try{return Evaluate(spec,spec.Low,spec.High,24);}
            finally{interpolate=false;}
        }
        CycleResult Matched(CycleSpec s,Action<string> report){
            if(!s.Fast&&!explicitProxy)return Match(s,24,report);
            var initial=s.Copy();
            int iterations=0;
            try{
                if(table==null){
                    double p1=FlashPressure(s.Low-15,1),p2=FlashPressure(s.High+15,0)+s.DropC;
                    table=FastFluidTable.ForCycle(file,p1*.95,p2*1.03,token);
                }
                interpolate=true;
                var approx=Match(s,24,report);
                initial.Low=approx.Dew.T-273.15;initial.High=approx.Bubble.T-273.15;
                iterations=approx.Iterations;
            }catch(OperationCanceledException){throw;}
            catch(Exception ex){
                if(report!=null)report("代理范围不足，切换原生求解    "+ex.Message);
                initial=s.Copy();
            }finally{interpolate=false;}
            // Recompute both exchangers and all state points with native flashes.
            // If the independently evaluated residual fails, continue native Newton.
            exactPass=iterations>0;
            try{
                var exact=Match(initial,24,report);
                exact.Spec=s;exact.Iterations+=iterations;
                return exact;
            }finally{exactPass=false;}
        }
        double FlashPressure(double t,double q){return RefpropNative.Query(file,"TQ",t+273.15,q,false,true).P;}
    }
}






