using System;
using System.Linq;
using System.Threading;

namespace RefpropQuery
{
    internal static partial class RefpropNative
    {
        // STN needs both equilibrium phase compositions at this local PH state.
        internal static double Stage5Surface(string file,StatePoint r)
        {
            lock (RefpropNative.Gate)
            {
                Load(file,new StatePoint());
                var s=r.Split;
                double t=r.T,dl=s.L.D/s.L.M,dv=s.V.D/s.V.M,sigma;
                int err;var msg=new byte[Short];
                var x=new double[N];var y=new double[N];s.Liquid.Mole.CopyTo(x,0);s.Vapor.Mole.CopyTo(y,0);
                STNdll(ref t,ref dl,ref dv,x,y,out sigma,out err,msg,Short);
                if(err>0 || !(sigma>0))throw new InvalidOperationException("无法取得局部表面张力。"+Detail(err,msg));
                return sigma;
            }
        }
    }

    internal enum VoidModel { Homogeneous,Zivi,Smith,RouhaniAxelsson }
    internal sealed class ChargeSpec
    {
        // Litres. Last two volumes are static vessels, with liquid *volume* fractions.
        internal double[] Volumes={1.8,2.4,.6,.25,.3,.5,.35};
        internal double Receiver=.5,Separator=.05,OilKg=0,Solubility=.08,Diameter=8,Area=20,Height=1.8;
        internal int Circuits=4;
        internal double[] LineDeltaT=new double[3];
        internal VoidModel Model=VoidModel.Zivi;
    }
    internal sealed class ChargeResult
    {
        internal double[] Kg=new double[8];
        internal double Flux,CondFlux,LiquidKg,AreaLimit=double.NaN;
        internal string Notice;
        internal double[] Condenser=new double[4],Evaporator=new double[4],Liquid=new double[4];
        internal string SurfaceError;
        internal double Total{get{return Kg.Sum();}}
    }
    internal static class ChargeEstimator
    {
        internal static readonly string[] Names={"冷凝器","蒸发器","吸气管","排气管","液体管","储液器","气液分离器","油中溶解"};
        internal static readonly string[] Models={"Homogeneous 均相","Zivi 滑移","Smith 环状夹带","Rouhani–Axelsson 漂移流"};

        internal static double Alpha(VoidModel model,double x,double l,double v,double d,double flux,double sigma)
        {
            if(!Number.Valid(x+l+v+d+flux+sigma)||!(x>=0 && x<=1 && l>v && v>0))throw new ArgumentException("干度或气液密度无效。");
            if(x==0 || x==1)return x;
            double r=l/v,slip=1;
            switch(model){
                case VoidModel.Homogeneous:break;
                case VoidModel.Zivi:slip=Math.Pow(r,1.0/3);break;
                case VoidModel.Smith:slip=.4+.6*Math.Sqrt((r*x+.4*(1-x))/(x+.4*(1-x)));break;
                case VoidModel.RouhaniAxelsson:
                    if(!(d>0 && flux>0 && sigma>0))throw new ArgumentException("漂移流模型要求正管径、质量通量和表面张力。");
                    const double g=9.80665;
                    double c0=1+.2*(1-x)*Math.Pow(g*d*l*l/(flux*flux),.25);
                    double drift=1.18*(1-x)*Math.Pow(g*sigma*(l-v)/(l*l),.25);
                    return (x/v)/(c0*(x/v+(1-x)/l)+drift/flux);
                default:throw new ArgumentOutOfRangeException("model");
            }
            return x/(x+slip*(1-x)/r);
        }

        // Uniform heat flux per internal volume. Split each panel exactly at the
        // phase transitions already found by CycleSolver. Midpoint PH quadrature.
        static void Integrate(string file,CycleResult cycle,bool evap,double volume,ChargeSpec s,ChargeResult result,CancellationToken token,FastFluidTable table)
        {
            if(volume==0)return;
            var path=cycle.Paths[evap?3:1];
            // Uniform heat flux per unit internal volume. Fraction is heat duty, not measured length.
            var f=(evap?cycle.Evap:cycle.Cond).Fraction;
            var kg=evap?result.Evaporator:result.Condenser;
            for(int j=1;j<f.Count;j++){
                var a=path[j-1];var b=path[j];
                int n=(int)Math.Ceiling((f[j]-f[j-1])*160);
                double dv=volume*.001*(f[j]-f[j-1])/n;
                for(int k=0;k<n;k++){
                    token.ThrowIfCancellationRequested();
                    double z=(k+.5)/n;
                    double pressure=a.P+z*(b.P-a.P),enthalpy=a.H+z*(b.H-a.H);
                    // End-point phase densities are local only for a pure fluid.
                    if(table!=null && file.EndsWith(".FLD",StringComparison.OrdinalIgnoreCase) &&
                        s.Model!=VoidModel.RouhaniAxelsson){
                        // Only the selected void model is needed for a provisional mass residual.
                        var state=table.EvalPH(pressure,enthalpy);
                        double density=state.D;
                        if(state.TwoPhase){
                            double liquid=table.EvalPQ(pressure,0).D,vapor=table.EvalPQ(pressure,1).D;
                            double voidage=Alpha(s.Model,state.Q,liquid,vapor,s.Diameter*.001,result.Flux,0);
                            result.Liquid[(int)s.Model]+=dv*(1-voidage)*liquid;
                            density=voidage*vapor+(1-voidage)*liquid;
                        }
                        kg[(int)s.Model]+=dv*density;
                        continue;
                    }
                    var p=RefpropNative.Query(file,"PH",pressure,enthalpy,true,true);
                    if(!p.TwoPhase){
                        for(int m=0;m<kg.Length;m++)kg[m]+=dv*p.D;
                        continue;
                    }
                    double l=p.Split.L.D,v=p.Split.V.D;
                    double sigma=0;
                    if(result.SurfaceError==null){
                        try{sigma=RefpropNative.Stage5Surface(file,p);}
                        catch(InvalidOperationException ex){
                            if(s.Model==VoidModel.RouhaniAxelsson)throw;
                            result.SurfaceError=ex.Message;
                        }
                    }
                    for(int m=0;m<kg.Length;m++){
                        if(m==(int)VoidModel.RouhaniAxelsson && result.SurfaceError!=null){
                            kg[m]=result.Liquid[m]=double.NaN;continue;
                        }
                        double alpha=Alpha((VoidModel)m,p.Q,l,v,s.Diameter*.001,evap?result.Flux:result.CondFlux,sigma);
                        if(!(alpha>0 && alpha<1))throw new InvalidOperationException("空泡份额超出范围。");
                        kg[m]+=dv*(alpha*v+(1-alpha)*l);
                        result.Liquid[m]+=dv*(1-alpha)*l;
                    }
                }
            }
        }

        // Optional measured temperature difference to the other end of a line.
        // This only refines inventory and does not alter the supplied cycle.
        static double Pipe(string file,StatePoint start,double litres,double delta,bool gas,CancellationToken token)
        {
            if(litres==0 || delta==0)return .001*litres*start.D;
            double sum=0;
            for(int j=0;j<48;j++){
                token.ThrowIfCancellationRequested();
                var r=RefpropNative.Query(file,"TP",start.T+delta*(j+.5)/48,start.P,false,true);
                if(gas?r.Q<1:r.Q>0)throw new ArgumentException("连接管跨越相界，请核对远端温差。");
                sum+=r.D;
            }
            return .001*litres*sum/48;
        }

        static double Vessel(string file,double p,double litres,double fill)
        {
            if(litres==0)return 0;
            var point=RefpropNative.Query(file,"PQ",p,0,true,true);
            return .001*litres*(fill*point.Split.L.D+(1-fill)*point.Split.V.D);
        }

        internal static void Screen(string file,ChargeSpec s,ChargeResult r)
        {
            // Simplified unventilated area screen only. No allowance for mitigation,
            // charge release fractions, equipment class, or national deviations.
            bool a3=false;double lfl;
            switch(file.ToUpperInvariant()){
                case "R32.FLD":lfl=.306;break;
                case "R1234YF.FLD":lfl=.289;break;
                case "R290.FLD":case "PROPANE.FLD":a3=true;lfl=.038;break;
                case "ISOBUTAN.FLD":a3=true;lfl=.043;break;
                default:r.Notice="该工质未配置可燃性筛查，请核对安全类别与现场适用规范。";return;
            }
            double limit=2.5*Math.Pow(lfl,1.25)*s.Height*Math.Sqrt(s.Area);
            r.AreaLimit=limit;
            r.Notice=(a3?"A3  "+(r.Total>.15?"超过":"未超过")+" 150 g 预警线":"A2L")+
                "  ·  "+(r.Total>r.AreaLimit?"超出":"未超")+"房间面积估算值 "+Number.Show(1000*r.AreaLimit,5)+
                " g。IEC 60335-2-40 初筛，须按适用版本、安装和通风条件复核。";
        }
        // Only the two external exchangers belong to the two-stage inventory.
        // The separator volume represents the intermediate flash vessel.
        static CycleResult ExternalPaths(string file,StageResult flash)
        {
            var c=new CycleResult{A=flash.Low.Inlet,B=flash.High.Outlet,C=flash.Liquid,D=flash.EvapIn,
                Flow=flash.Low.Flow,Evap=new Exchanger(),Cond=new Exchanger()};
            foreach(bool evap in new[]{true,false}){
                var a=evap?c.D:c.B;var b=evap?c.A:c.C;
                var path=c.Paths[evap?3:1];var f=(evap?c.Evap:c.Cond).Fraction;
                path.Add(a);f.Add(0);
                for(int i=0;i<2;i++){
                    var sat=RefpropNative.Query(file,"PQ",a.P,evap?i:1-i,false,true);
                    double z=(sat.H-a.H)/(b.H-a.H);
                    if(z>1e-9 && z<1-1e-9){path.Add(sat);f.Add(z);}
                }
                path.Add(b);f.Add(1);
            }
            return c;
        }

        internal static ChargeResult Run(string file,CycleResult c,ChargeSpec s,CancellationToken token,StageResult flash=null,FastFluidTable table=null)
        {
            if(flash!=null)c=ExternalPaths(file,flash);
            if(c==null || c.Flow<=0 || c.Paths[1].Count<2 || c.Paths[3].Count<2)throw new ArgumentException("请先求解循环。");
            if(s.LineDeltaT.Length!=3 || s.LineDeltaT.Any(z=>!Number.Valid(z)) || s.Volumes.Length!=7 || s.Volumes.Any(z=>!Number.Valid(z)||z<0) ||
               new[]{s.Receiver,s.Separator,s.OilKg,s.Solubility,s.Diameter,s.Area,s.Height}.Any(z=>!Number.Valid(z)||z<0) ||
               s.Receiver>1 || s.Separator>1 || s.Diameter==0 || s.Circuits<1 || s.Area==0 || s.Height==0)
                throw new ArgumentException("请检查容积、油量、液位、并联管数和房间尺寸。");
            var r=new ChargeResult{Flux=4*c.Flow/(s.Circuits*Math.PI*Math.Pow(s.Diameter*.001,2))};
            r.CondFlux=flash==null?r.Flux:r.Flux*flash.FlowRatio;
            var v=s.Volumes;
            Integrate(file,c,false,v[0],s,r,token,table);
            Integrate(file,c,true,v[1],s,r,token,table);
            int selected=(int)s.Model;
            r.Kg[0]=r.Condenser[selected];r.Kg[1]=r.Evaporator[selected];r.LiquidKg=r.Liquid[selected];
            r.Kg[2]=Pipe(file,c.A,v[2],s.LineDeltaT[0],true,token);
            r.Kg[3]=Pipe(file,c.B,v[3],s.LineDeltaT[1],true,token);
            r.Kg[4]=Pipe(file,c.C,v[4],s.LineDeltaT[2],false,token);
            r.Kg[5]=Vessel(file,c.C.P,v[5],s.Receiver);
            r.Kg[6]=Vessel(file,flash==null?c.A.P:flash.Mid,v[6],s.Separator);
            r.Kg[7]=s.OilKg*s.Solubility;
            if(!(r.Total>0 && Number.Valid(r.Total)))throw new ArgumentException("总充注量必须为有限正数。");
            Screen(file,s,r);
            return r;
        }
    }
}

