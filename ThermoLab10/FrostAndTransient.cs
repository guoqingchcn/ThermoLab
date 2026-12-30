using System;
using System.Collections.Generic;
using System.Threading;

namespace RefpropQuery
{
    internal sealed class MoistAir
    {
        const double Pressure=101.325;
        internal double Dry,Dew,Omega,Enthalpy,Density;
        internal static double Saturation(double t,bool ice)
        {
            return .61094*Math.Exp(ice?22.587*t/(273.86+t):17.625*t/(243.04+t));
        }
        internal static double Humidity(double pressure,double total=Pressure){return .62198*pressure/(total-pressure);}
        internal static double DewPoint(double omega,double total)
        {
            if(omega==0)return double.NegativeInfinity;
            double log=Math.Log(total*omega/(.62198+omega)/.61094);
            return 243.04*log/(17.625-log);
        }
        readonly double atmospheric;
        internal static double H(double t,double w){return 1.006*t+w*(2501+1.86*t);}
        internal MoistAir(double t,double rh,double total=Pressure)
        {
            if(!(t>=-50 && t<=60 && rh>=0 && rh<=100))throw new ArgumentException("干球温度须在 −50 至 60 °C，相对湿度须在 0 至 100%。");
            double pv=Saturation(t,false)*rh/100;
            if(!(total>pv))throw new ArgumentException("大气压须大于水蒸气分压。");
            atmospheric=total;
            Omega=Humidity(pv,total);Dry=t;Dew=DewPoint(Omega,total);Enthalpy=H(t,Omega);
            Density=(total-pv)/(.287042*(273.15+t)); // kg dry air per m3 moist air
        }
        internal double Available(double wall)
        {
            if(wall>=0 && wall>=Dew)return 0;
            return Math.Max(0,Omega-Humidity(Saturation(wall,wall<0),atmospheric));
        }
    }

    internal sealed class FrostSpec
    {
        internal string File="R134A.FLD";
        internal double Air=2,RH=85,Volume=2400,Area=24,Pitch=3,Minutes=120,Step=1,Defrost=5,WattsKW=2,
            ReverseKW=0,Cond=40,Displacement=70;
        // kJ/K, mass fractions, kW and Pa. Residual water drains at 0 C after the cycle.
        internal double MetalCapacity=6,Retained=.05,Evaporated=.01,LossKW=.1,DesignPa=80,ShutoffPa=160;
    }
    internal sealed class FrostRow
    {
        internal double Time,Wall,Evap,UA,Airflow,Mass,Rate,Thickness,Density,K,Heat,Power,Average,Cyclic,Error;
        internal double PressurePa,Seconds,Metal,Ice,Fusion,Vapor,Loss,Surplus,Input,RetainedKg,DrainKg,EvapKg;
        internal double Balance {get{return Input-(Metal+Ice+Fusion+Vapor+Loss+Surplus);}}
        internal void Budget(FrostSpec s){
            if(Mass<=0||s.Defrost==0)return;
            double net=s.WattsKW+s.ReverseKW-s.LossKW;
            if(!(net>0))throw new InvalidOperationException("净除霜热量不足，无法清除积霜。");
            double lift=Math.Max(0,-Wall);
            Metal=s.MetalCapacity*lift;Ice=Mass*2.1*lift;Fusion=333.55*Mass;
            EvapKg=Mass*s.Evaporated;RetainedKg=Mass*s.Retained;DrainKg=Mass-EvapKg-RetainedKg;
            Vapor=2501*EvapKg;
            double required=Metal+Ice+Fusion+Vapor;
            Seconds=Math.Max(60*s.Defrost,required/net);
            Input=Seconds*(s.WattsKW+s.ReverseKW);
            Loss=Seconds*s.LossKW;
            Surplus=Math.Max(0,net*Seconds-required); // rejected to surroundings after completion
            if(!(Math.Abs(Balance)<=1e-9*Math.Max(1,Input)))throw new InvalidOperationException("除霜能量不闭合。");
        }
        internal double COP{get{return Heat/Power;}}
    }
    internal sealed class FrostRun
    {
        internal MoistAir Air;
        internal List<FrostRow> Rows=new List<FrostRow>();
        internal FrostRow Best;
        internal List<DefrostPoint> Cycle=new List<DefrostPoint>();
        internal sealed class DefrostPoint
        {
            internal double Time,Heat,Power,Mass;
            internal bool Defrost;
        }
        // A scheduled reverse cycle has a specified duration, net indoor
        // heat extraction and electric power. Linear melt approximates complete
        // recovery. Duplicate times preserve the change of operating mode.
        internal void CloseCycle(FrostSpec s)
        {
            var trigger=Best??Rows[Rows.Count-1];
            foreach(var r in Rows){
                if(r.Time>trigger.Time)break;
                Cycle.Add(new DefrostPoint{Time=r.Time,Heat=r.Heat,Power=r.Power,Mass=r.Mass});
            }
            if(Best==null || s.Defrost==0)return;
            int count=(int)Math.Min(20000,Math.Ceiling(trigger.Seconds/(60*s.Step)));
            for(int i=0;i<=count;i++){
                double seconds=trigger.Seconds*i/count;
                double fusion=Math.Max(0,seconds*(s.WattsKW+s.ReverseKW-s.LossKW)-trigger.Metal-trigger.Ice);
                double remaining=i==count?0:Math.Max(0,trigger.Mass-fusion/333.55);
                Cycle.Add(new DefrostPoint{Time=trigger.Time+seconds/60,Mass=remaining,
                    Heat=-s.ReverseKW,Power=s.WattsKW,Defrost=true});
            }
        }
    }
    internal sealed class LoadSpec
    {
        internal string File="R134A.FLD";
        internal bool Heating=false;
        internal double Capacity=1000,Leak=.06,Ambient=25,Initial=16,Set=3,Band=1,
            Interval=180,Startup=45,Minutes=180,Step=30,Displacement=60,Approach=7;
    }
    internal sealed class LoadRow
    {
        internal double Seconds,Temperature,LowP,HighP,Power,Useful,Ambient,Energy,Delivered,Ingress,Duty;
        internal bool On;
        internal double COP{get{return Energy>0?Delivered/Energy:double.NaN;}}
    }
    internal sealed class LoadRun
    {
        internal List<LoadRow> Rows=new List<LoadRow>();
        internal double Error;
        internal int Starts;
    }
    internal sealed class DynamicsSolver
    {
        readonly CancellationToken token;
        readonly Action<string> report;
        internal DynamicsSolver(CancellationToken cancel,Action<string> progress=null){token=cancel;report=progress;}
        void Progress(double time,double end,int index)
        {
            token.ThrowIfCancellationRequested();
            if(report!=null && index%10==0)report("逐步求解循环    "+Number.Show(time,6)+" / "+Number.Show(end,6)+" min");
        }
        static void Horizon(double duration,double dt)
        {
            if(!(duration>0 && dt>0 && dt<=duration && duration/dt<=20000 && Number.Valid(duration)))
                throw new ArgumentException("请检查时长与时间步，允许 1 至 20000 步。");
        }
        CycleResult Cycle(string file,double te,double tc,double volume)
        {
            token.ThrowIfCancellationRequested();
            return new CycleSolver(file,token).Run(new CycleSpec{Code=file,Low=te,High=tc,Target=volume,Mode=3,SH=3,SC=3,Aux=.1},false);
        }

        // Fixed displacement. Solve Qe(Te) = air sensible + latent load at each
        // step. Air-film effectiveness from NTU and a Lewis number of one.
        void Match(FrostSpec s,MoistAir air,FrostRow row,double guess)
        {
            double open=Math.Max(.08,1-2*row.Thickness/(s.Pitch*.001));
            // Equal fan and system pressure. Resistance scales as v_gap^2 / D_h.
            double system=s.DesignPa/(open*open*open);
            double ratio=Math.Sqrt(s.ShutoffPa/(s.ShutoffPa-s.DesignPa+system));
            row.Airflow=s.Volume*ratio;
            row.PressurePa=system*ratio*ratio;
            double flow=row.Airflow*air.Density/3600;
            double film=.035*s.Area*Math.Pow(row.Airflow/s.Volume,.68);
            double resistance=(.004+row.Thickness/row.K)*1000/s.Area;
            row.UA=1/(1/film+resistance);
            double contact=flow*(1-Math.Exp(-film/(flow*(1.006+1.86*air.Omega))));
            double high=Math.Min(s.Air,s.Cond-4),low=high-65;
            double t=Math.Min(high,guess),old=t,previous=0;
            for(int i=0;i<30;i++){
                var c=Cycle(s.File,t,s.Cond,s.Displacement);
                double wall=t+c.Cold*resistance;
                double water=air.Available(wall);
                double frost=wall<0?water:0;
                double q=contact*(air.Enthalpy-MoistAir.H(wall,air.Omega-water)
                    +frost*(333.55-2.1*wall)-(water-frost)*4.186*wall);
                double error=c.Cold-q;
                if(Math.Abs(error)<1e-6){
                    row.Wall=wall;row.Evap=t;row.Heat=c.Heat;row.Power=c.Total;
                    row.Rate=contact*frost;row.Error=error;return;
                }
                if(error>0)high=t;else low=t;
                double next=i==0?t-Math.Sign(error)*.5:t-error*(t-old)/(error-previous);
                if(!(next>low && next<high))next=(high+low)*.5;
                previous=error;old=t;t=next;
            }
            throw new InvalidOperationException("湿空气与蒸发器热平衡未收敛，请核对风量和工况。");
        }
        internal FrostRun Frost(FrostSpec s)
        {
            Horizon(s.Minutes,s.Step);
            if(!Number.Valid(s.Volume+s.Area+s.Pitch+s.Defrost+s.WattsKW+s.ReverseKW+s.Displacement+s.Cond) || !(s.Volume>0 && s.Area>0 && s.Pitch>0 && s.Defrost>=0 && s.WattsKW>=0 && s.ReverseKW>=0 && s.Displacement>0 && s.Cond>s.Air))
                throw new ArgumentException("请检查风量、面积、片距、排量及除霜参数。");
            if(!(s.ShutoffPa>s.DesignPa&&s.DesignPa>0&&s.MetalCapacity>=0&&s.LossKW>=0&&
                s.Evaporated>=0&&s.Retained>=0&&s.Evaporated+s.Retained<=1&&
                Number.Valid(s.ShutoffPa+s.MetalCapacity+s.LossKW)))throw new ArgumentException("风机或除霜参数无效。");
            var run=new FrostRun{Air=new MoistAir(s.Air,s.RH)};
            double heat=0,energy=0;
            FrostRow last=null;
            for(int j=0;;j++){
                double time=Math.Min(j*s.Step,s.Minutes);
                Progress(time,s.Minutes,j);
                double dt=last==null?0:(time-last.Time)*60;
                var r=new FrostRow{Time=time};
                if(last!=null){
                    // Deposit successive layers. Effective density of fresh frost
                    // increases with exposure time and depends on surface temperature.
                    double added=last.Rate*dt;
                    double fresh=85+75*(1-Math.Exp(-last.Time/55))+30*Math.Exp(Math.Min(0,last.Wall)/8);
                    r.Mass=last.Mass+added;
                    r.Thickness=last.Thickness+added/(s.Area*fresh);
                }
                r.Density=r.Thickness>0?r.Mass/(s.Area*r.Thickness):0;
                // Yonko-Sepsy conductivity polynomial, W/(m K), kg/m3.
                r.K=.02422+7.214e-4*r.Density+1.1797e-6*r.Density*r.Density;
                Match(s,run.Air,r,last==null?s.Air-9:last.Evap);
                if(last!=null){
                    heat+=dt*.5*(last.Heat+r.Heat);
                    energy+=dt*.5*(last.Power+r.Power);
                    r.Budget(s);
                    double def=r.Seconds;
                    double useful=heat-def*s.ReverseKW;
                    r.Average=useful/(time*60+def);
                    r.Cyclic=useful/(energy+def*s.WattsKW);
                    if(def>0 && (run.Best==null || r.Average>run.Best.Average))run.Best=r;
                }else r.Average=r.Cyclic=double.NaN;
                run.Rows.Add(r);last=r;
                if(time>=s.Minutes)break;
            }
            run.CloseCycle(s);
            return run;
        }

        CycleResult AtLoad(LoadSpec s,double t)
        {
            return Cycle(s.File,s.Heating?s.Ambient-s.Approach:t-s.Approach,
                s.Heating?t+s.Approach:s.Ambient+s.Approach,s.Displacement);
        }
        static double StartupMean(double age,double dt,double tau)
        {
            return tau==0?1:1-Math.Exp(-age/tau)*tau*(1-Math.Exp(-dt/tau))/dt;
        }
        static double Capacity(LoadSpec s,CycleResult c){return s.Heating?c.Heat:c.Cold;}
        internal LoadRun Load(LoadSpec s)
        {
            double end=s.Minutes*60;
            Horizon(end,s.Step);
            if(!(s.Capacity>0 && s.Band>0 && s.Leak>=0 && s.Interval>=0 && s.Startup>=0 &&
                 s.Displacement>0 && s.Approach>0 && s.Step*s.Leak<s.Capacity &&
                 Number.Valid(s.Ambient+s.Set+s.Initial+s.Band+s.Interval+s.Startup)))
                throw new ArgumentException("请核对热容、漏热、温度与控制参数，步长需小于热时间常数。");
            var run=new LoadRun();
            double sign=s.Heating?1:-1,t=s.Initial,elapsed=0,change=-s.Interval;
            bool on=false;
            double onTime=0,electric=0,delivered=0,ambient=0,low=0,high=0;
            for(int j=0;;j++){
                Progress(elapsed/60,s.Minutes,j);
                double demand=sign*(s.Set-t);
                if(elapsed<end && elapsed>=change+s.Interval && (on?demand<=-s.Band:demand>=s.Band)){
                    on=!on;change=elapsed;
                    if(on)run.Starts++;
                }
                double age=elapsed-change;
                var c=on?AtLoad(s,t):null;
                if(on){low=c.A.P;high=c.C.P;}
                else if(j==0){
                    double pressure=RefpropNative.Query(s.File,"TQ",273.15+.5*(t+s.Ambient),1,false,true).P;
                    low=high=pressure;
                }
                double leak=s.Leak*(s.Ambient-t);
                double ramp=s.Startup==0?1:1-Math.Exp(-age/s.Startup);
                run.Rows.Add(new LoadRow{Seconds=elapsed,Temperature=t,On=on,LowP=low,HighP=high,
                    Power=on?c.Total:0,Useful=on?Capacity(s,c)*ramp:0,Ambient=leak,
                    Energy=electric/3600,Delivered=delivered/3600,Ingress=ambient/3600,
                    Duty=elapsed>0?100*onTime/elapsed:0});
                if(elapsed>=end)break;
                double dt=Math.Min(s.Step,end-elapsed);
                double unlock=change+s.Interval;
                if(unlock>elapsed)dt=Math.Min(dt,unlock-elapsed);
                // Locate the first threshold crossing on the same Heun trajectory
                // used for storage, power and heat. Commit only the accepted interval.
                double lower=0,upper=dt,q=0,p=0;
                for(int k=0;;k++){
                    double factor=on?StartupMean(age,dt,s.Startup):0;
                    q=on?Capacity(s,c)*factor:0;p=on?c.Total:0;
                    double predictor=t+dt*(leak+sign*q)/s.Capacity;
                    if(on){
                        var trial=AtLoad(s,predictor);
                        q=.5*(q+Capacity(s,trial)*factor);
                        p=.5*(p+trial.Total);
                    }
                    double meanLeak=.5*(leak+s.Leak*(s.Ambient-predictor));
                    double trialT=t+dt*(meanLeak+sign*q)/s.Capacity;
                    bool cross=(on?-1:1)*sign*(s.Set-trialT)>=s.Band;
                    if(elapsed<unlock||(!cross&&k==0)||(cross&&upper-lower<1e-7)){
                        leak=meanLeak;break;
                    }
                    if(k>=60)throw new InvalidOperationException("启停事件定位未收敛。");
                    if(cross)upper=dt;else lower=dt;
                    dt=upper-lower<1e-7?upper:.5*(upper+lower);
                }
                if(on)onTime+=dt;
                else{
                    double shift=.5*(high-low)*(1-Math.Exp(-dt/90));
                    high-=shift;low+=shift;
                }
                t+=dt*(leak+sign*q)/s.Capacity;
                electric+=dt*p;delivered+=dt*q;ambient+=dt*leak;
                elapsed=Math.Min(end,elapsed+dt);
            }
            run.Error=sign*delivered+ambient-s.Capacity*(t-s.Initial);
            return run;
        }
    }
}
