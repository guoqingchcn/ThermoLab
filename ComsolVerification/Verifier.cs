using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Collections.Generic;
namespace RefpropQuery {
 partial class Verifier {
 internal static double Po(TubeInput s){
 double a=Math.Min(s.Height,s.Diameter)/Math.Max(s.Height,s.Diameter);
 return 96*(1+a*(-1.3553+a*(1.9467+a*(-1.7012+a*(.9564-.2537*a)))));
 }
 internal static double NuT(TubeInput s){
 double a=Math.Min(s.Height,s.Diameter)/Math.Max(s.Height,s.Diameter);
 return 7.541*(1+a*(-2.610+a*(4.970+a*(-5.119+a*(2.702-.548*a)))));
 }
 internal static double NuH(TubeInput s){
 double a=Math.Min(s.Height,s.Diameter)/Math.Max(s.Height,s.Diameter);
 return 8.235*(1+a*(-2.0421+a*(3.0853+a*(-2.4765+a*(1.0578-.1861*a)))));
 }
 static string F(double x){return x.ToString("G17",Number.Inv);}
 static TubeInput Spec(int i){
 bool c=i==2||i>=6,r=i==3,t=i==4;
 var s=new TubeInput{File=c?"CO2.FLD":"R134A.FLD",Tubes=1,Cells=64,Pressure=c?9000:400,Diameter=c? 0.0006:r? 0.0016:t? 0.008:.004,Height=r? 0.0008:0,Wall=c? 0.0003:r? 0.0002:.0006,Metal=c?16.2:385,Length=c? 0.180:r? 0.15:.6,ExternalFlow=100000,ExternalH=c?800:r?12:1800,ExternalT=c?298.15:r?318.15:293.15,Roughness=0};
 if(i>=6){s.Diameter=i==6 ? .002 : .0012;s.Wall=i==6 ? .0005 : .0003;s.Length=i==6 ? .40 : .18;s.ExternalH=i==6?2500:65;}
 if(i==9){s.Diameter=.002;s.Wall=.0005;s.Length=.68;s.ExternalH=2500;}
 var a=RefpropNative.Query(s.File,"TP",c?328.15:r?298.15:318.15,s.Pressure);
 double area=r?s.Height*s.Diameter:Math.PI*s.Diameter*s.Diameter/4, dh=r?4*area/(2*(s.Height+s.Diameter)):s.Diameter;
 s.Enthalpy=a.H;s.Flow=(i==6||i==9?18000:i>=7?2100:c?1300:r?900:t?16000:1400)*area*a.Viscosity*1e-6/dh;
 return s;
 }
 static void Export(int i){
 var s=Spec(i);var b=RefpropNative.Query(s.File,"PH",s.Pressure,s.Enthalpy);
 double peak=0,pc=0;
 using(var w=new StreamWriter("props/case"+i+".txt")){
 w.WriteLine("% K kg/m3 J/kg/K Pa*s W/m/K J/kg");
 for(int j=0;j<=220;j++){
 double temp=289.15+j*.2;
 var a=RefpropNative.Query(s.File,"TP",temp,s.Pressure);
 if(a.TwoPhase||!(a.D>0&&a.Cp>0&&a.Conductivity>0&&a.Viscosity>0))throw new Exception("bad property");
 if(a.Cp>peak){peak=a.Cp;pc=a.T;}
 w.WriteLine(string.Join(" ",new[]{temp,a.D,1000*a.Cp,a.Viscosity*1e-6,a.Conductivity,1000*a.H}.Select(F)));
 }}
 var x=new TubeExchangerSolver(s).Run(CancellationToken.None);
 Console.WriteLine("case{0} {1:G6} kg/s inlet={2:G6} rho={3:G6} cpMax={4:G6} kJ/kg/K @ {5} K Q={6:G6}W out={7:G7}K dp={8:G6}Pa",i,s.Flow,b.T,b.D,peak,pc,-1000*x.Duty,x.Outlet.T,x.Drop*1000);
 File.WriteAllText("props/case"+i+".cfg",string.Join(",",new[]{s.Diameter,s.Height,s.Wall,s.Metal,s.Length,s.ExternalH,s.ExternalT,s.Flow,1000*s.Pressure,b.T,b.D}.Select(F)));
 }
 [STAThread]
 static int Main(string[] args){
 Thread.CurrentThread.CurrentCulture=CultureInfo.InvariantCulture;
 try{
 if(args.Length==1&&args[0]=="/export-props"){foreach(int i in new[]{1,2,3,4,6,7,8,9})Export(i);return 0;}
 if(args.Length==1&&args[0]=="/sizing"){
 var spec=Spec(6);
 spec.SupercriticalStratification=true;
 using(var w=new StreamWriter("results/extended/v9_length.csv")){
 w.WriteLine("cells,length_m,outlet_K,Q_W,dp_Pa,energy_residual");
 foreach(int cells in new[]{64,128,256}){
 spec.Cells=cells;
 foreach(double length in new[]{.4,.52,.56,.6,.64,.68}){
 spec.Length=length;
 var fit=new TubeExchangerSolver(spec).Run(CancellationToken.None);
 string row=string.Join(",",new double[]{cells,length,fit.Outlet.T,-1000*fit.Duty,1000*fit.Drop,fit.Residual}.Select(F));
 w.WriteLine(row);w.Flush();Console.WriteLine(row);
 }
 }
 }
 return 0;}
 if(args.Length==1&&args[0]=="/layers"){
 foreach(int i in new[]{2,6,7,8}){
 var s=Spec(i);s.SupercriticalStratification=true;s.ZeroGravity=i==8;s.Orientation=i>=7?1:0;
 var r=new TubeExchangerSolver(s).Run(CancellationToken.None);
 Console.WriteLine("{0} Q={1:G8} P={2:G8} out={3:G8} Tpc={4:G8} Ri={5:G8} fr={6:G8} acc={7:G8} gravity={8:G8}",i,-1000*r.Duty,1000*r.ReducedDrop,r.Outlet.T,r.Nodes[0].Tpc,r.Nodes.Max(n=>n.Richardson),1000*r.Nodes.Sum(n=>n.Friction),1000*r.Nodes.Sum(n=>n.Accel),1000*(r.Nodes.Sum(n=>n.Gravity)-r.ReferenceHead));
 }
 return 0;}
 if(args.Length==1&&args[0]=="/compare")return Compare();
 return 2;
 }catch(Exception exception){
 Console.Error.WriteLine(exception.GetType().Name+" "+exception.Message);return 1;
 }
 }
 }
}
