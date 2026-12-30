using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.IO;
using System.Web.Script.Serialization;
using Tab=System.Collections.Generic.KeyValuePair<string,RefpropQuery.Sheet>;
namespace RefpropQuery {
 partial class Verifier {
 static string[] names={"","Case1_ConjugateTube","Case2_SupercriticalCO2","Case3_3DMicrochannel","Case1_Turbulent","Case1_Uniform","Case6_TurbulentSupercriticalCO2","Case7_BuoyancySupercriticalCO2","Case7_ZeroGravity"};
 static List<Tab> tabs=new List<Tab>();
 static Sheet Add(string title,string header){
 var sheet=new Sheet(header.Split('|'));tabs.Add(new Tab(title,sheet));return sheet;
 }
 static List<string> fails=new List<string>();
 static void Gate(bool ok,string message){if(!ok)fails.Add(message);}
 static double Err(double x,double y){return (x/y-1)*100;}
 static double[] Parse(string line,char sep){
 var a=line.Split(sep).Select(v=>double.Parse(v,Number.Inv)).ToArray();
 foreach(double d in a)if(double.IsInfinity(d)||double.IsNaN(d))throw new InvalidDataException(line);
 return a;
 }
 static double Interp(double[][] tab,double T,int col){
 double index=(T-tab[0][0])*5;int i=Math.Max(0,Math.Min(tab.Length-2,(int)index));
 return tab[i][col]+(index-i)*(tab[i+1][col]-tab[i][col]);
 }
 static double At(TubeResult r,double z,Func<TubeNode,double> value){
 double u=z/r.Nodes.Last().Z*(r.Nodes.Count-1);int i=Math.Min((int)u,r.Nodes.Count-2);
 return value(r.Nodes[i])*(1-(u-i))+value(r.Nodes[i+1])*(u-i);
 }
 static double Rth(double ti,double to,double ta,double q){return (ti-to)/(Math.Log((ti-ta)/(to-ta))*q);}
 static void PropertyPlot(double[][] tab){
 using(var chart=new Plot()){
 chart.Width=1000;chart.Height=460;chart.Dots=false;chart.TypeSize=15;
 chart.Caption="CO2   /   9 MPa   /   REFPROP";chart.XName="T (K)";chart.YName="cp (kJ/kg/K)";chart.RName="rho (kg/m³)";
 for(int j=0;j<2;j++){
 var line=new Curve{Title=j==0?"cp":"rho",Color=chart.Colors[j],Right=j==1,Width=2};
 foreach(var v in tab)if(v[0]>=298&&v[0]<=329)line.Points.Add(new XY{X=v[0],Y=j==0?v[2]/1000:v[1]});
 chart.Lines.Add(line);
 }
 chart.Reset();chart.Save("results/CO2_REFPROP.svg");chart.Save("results/CO2_REFPROP.png");
 }
 }
 // Integrate area density from the archived axisymmetric fluid field
    // (201 axial planes; radial stations 0..64 are fluid, 65..80 solid).
    static double Gravity(string key,double length){
        var field=File.ReadLines("results/fields/"+key+".csv").Skip(1)
            .Select(line=>double.Parse(line.Split(',')[5],Number.Inv)).ToArray();
        if(field.Length!=201*81)throw new InvalidDataException(key+" field size");
        double sum=0;
        for(int j=0;j<=200;j++){
            double rho=0;
            for(int k=0;k<=64;k++)
                rho+=(k==0||k==64?1:k%2==0?2:4)*2*k/64.0*field[j*81+k];
            sum+=(j==0||j==200?1:j%2==0?2:4)*(rho/192-field[0]);
        }
        return -9.80665*length*sum/600;
    }
    static int Compare(){
 var js=new JavaScriptSerializer();
 var cap=js.Deserialize<Dictionary<string,object>>(File.ReadAllText("results/license_capabilities.json"));
 if(!(bool)cap["coreSolved"])throw new Exception("Probe failed");
 var summary=Add("对标结果","算例|模型|散热 W|偏差 %|静压降 Pa|偏差 %|出口 K|温差 K|热阻 K/W|偏差 %|壁剪切或余项 Pa|动量 Pa|折算重力 Pa|闭合差 Pa");
 var checks=Add("守恒与网格","算例|网格|单元数|求解 s|供给 kg/s|出口 kg/s|质量偏差 %|焓降 W|外壁 W|能量偏差 %|压降 Pa|网格 Q %|网格 P %|起点流量偏差 %|供给焓温 K|供给位置 m");
 var inputs=Add("工况","算例|介质|压力 Pa|入口 K|宽或直径 m|高度 m|壁厚 m|长度 m|壁 k W/mK|外侧 h W/m²K|外温 K|流量 kg/s|入口 Re");
 var profiles=Add("沿程","算例|z m|杯温 K|焓温 K|1D K|壁温 K|1D 壁 K|累计压降 Pa|1D 压降 Pa|局部 Nu|1D Nu|截面最低 K|截面最高 K|修正温度 K|修正压降 Pa|动量变化 Pa|1D 摩擦 Pa|1D 动量 Pa|焓差 Nu|修正壁温 K|修正 Nu");
 var props=Add("REFPROP","算例|T K|密度 kg/m³|比热 J/kgK|黏度 Pa s|导热 W/mK|焓 J/kg");
 var shape=Add("截面分析","宽高比|Po 解析|Nu T|Nu H1|Po FEM 中后段");
 var gate=Add("判定","状态|未满足条件");
 var zone=Add("中后段","算例|模型|起点 m|终点 m|换热 W|偏差 %|压降 Pa|偏差 %|平均 Nu|偏差 %");
 var developed=Add("同入口段校核","算例|段初温度 K|段初比焓 kJ/kg|段初压力 kPa|FEM W|1D W|偏差 %|FEM Pa|1D Pa|偏差 %|全程推进段热量偏差 %|全程推进诊断");
 double qDown=0,pDown=0,qModel=0,pModel=0;
 foreach(int i in new[]{1,5,2,3,4,6,7,8}){
 if(!(bool)cap["turbulence"])throw new Exception("CFD required");
 int id=i==5?1:i;
 var s=Spec(id);string key=names[i];
 if(!File.Exists("mph/"+key+".mph"))throw new Exception("Missing model "+key);
 var tab=File.ReadLines("props/case"+id+".txt").Skip(1).Select(line=>Parse(line,' ')).ToArray();
 if(tab.Length!=221)throw new Exception("Missing SI data");
 if(i==2)PropertyPlot(tab);
 if(i!=5)foreach(var row in tab)props.Add(key,row[0],row[1],row[2],row[3],row[4],row[5]);
 s.CircularReference=i==3;
 var r=new TubeExchangerSolver(s).Run(CancellationToken.None);
 s.CircularReference=false;
 s.SupercriticalStratification=i==2||i>=6;s.ZeroGravity=i==8;s.Orientation=i>=7?1:0;
 var alt=i==3||s.SupercriticalStratification?new TubeExchangerSolver(s).Run(CancellationToken.None):null;
 string altName=i==3?"Shah-London":"V9";
 double per=i==3?2*(s.Diameter+s.Height):Math.PI*s.Diameter,A=i==3?s.Diameter*s.Height:Math.PI*s.Diameter*s.Diameter/4,dh=4*A/per,ti=r.Nodes[0].State.T;
 inputs.Add(key,s.File,s.Pressure*1000,ti,s.Diameter,s.Height,s.Wall,s.Length,s.Metal,s.ExternalH,s.ExternalT,s.Flow,s.Flow*dh/A/Interp(tab,ti,3));
 bool grad=i!=3&&i!=4&&i!=6;
 var all=File.ReadLines("results/case"+i+"_comsol.csv").Skip(1).Select(line=>{
 if(line.Split(',').Length!=20||line.EndsWith(",")==grad)throw new InvalidDataException(line);
 return Parse(grad?line:line.Substring(0,line.Length-1),',');}).ToArray();
 if(all.Length!=202)throw new Exception("Incomplete FEM");
 double q0=0,p0=0,n0=0;
 for(int j=0;j<=1;j++){
 var a=all.Where(v=>v[0]==j).ToArray();var x=a.First();var y=a.Last();
 if(a.Length!=101||a.Where((v,k)=>Math.Abs(v[3]-s.Length*k/100)>1e-9||v[1]!=x[1]||v[10]!=x[10]||!v.Skip(14).Take(5).SequenceEqual(x.Skip(14).Take(5))).Any())throw new Exception("Bad mesh or station");
 double q=x[10],p=x[8]-y[8],H=x[16]-y[5],mass=Math.Max(Math.Max(Math.Abs(Err(x[15],s.Flow)),Math.Abs(Err(y[4],s.Flow))),Math.Abs(Err(y[4],x[15]))),energy=Math.Abs(Err(H,q));
 Gate(Math.Abs(x[18]-ti)<.15,key+" inlet temperature");
 Gate(Math.Abs(Err(x[4],s.Flow))<.2,key+" thermal section mass");
 double dq=Math.Abs(Err(q0,q)),dp=Math.Abs(Err(p0,p));
 checks.Add(key,j==0?"标准":"加密",x[1],x[2],x[15],y[4],mass,H,q,energy,p,j==0?null:(object)dq,j==0?null:(object)dp,Err(x[4],s.Flow),x[18],x[14]);
 Console.WriteLine("{0} {1} Q={2:G6} dp={3:G6} mass={4:G4}% energy={5:G4}% grid={6:G4}/{7:G4}%",key,j,q,p,mass,energy,j==0?0:dq,j==0?0:dp);
 Gate(mass<.2,key+" mesh "+j+" mass");Gate(energy<.5,key+" mesh "+j+" energy");Gate((i==7||p>0)&&q*(ti-s.ExternalT)>0&&x[1]>0&&x[2]>0,key+" sign/data");
 Gate(a.All(v=>v[12]>=tab[0][0]&&v[13]<=tab.Last()[0]),key+" table range");
 if(j==0){n0=x[1];q0=q;p0=p;continue;}
 Gate(x[1]>2*n0&&dq<1.5&&dp<1.5,key+" grid");
 int t=i==2||i>=6?7:6;
 double rt=Rth(ti,y[t],s.ExternalT,q),mom=(y[11]-x[11])/A;
 double gravity=i==7?Gravity(key,s.Length):0;
            double remainder=p-mom-gravity;
            summary.Add(key,"COMSOL",q,null,p,null,y[t],null,rt,null,remainder,mom,gravity,p-remainder-mom-gravity);
 foreach(var sol in new[]{r,alt}){
 if(sol==null)continue;
 double duty=-sol.Duty*1000,drop=sol.ReducedDrop*1000,rr=Rth(ti,sol.Outlet.T,s.ExternalT,duty);
 double eq=Err(duty,q),ep=Err(drop,p),er=Err(rr,rt);
 double grav=1000*(sol.Nodes.Sum(u=>u.Gravity)-sol.ReferenceHead);
                double closure=drop-1000*sol.Nodes.Sum(u=>u.Friction+u.Accel)-grav;
                Gate(Math.Abs(closure)<1e-5&&sol.Residual<1e-6,key+" pressure/energy closure");
                summary.Add(key,sol==r?"ThermoLab":altName,duty,eq,drop,ep,sol.Outlet.T,sol.Outlet.T-y[t],rr,er,1000*sol.Nodes.Sum(u=>u.Friction),1000*sol.Nodes.Sum(u=>u.Accel),grav,closure);
 Console.WriteLine("1D Q={0:F3}% P={1:F3}% R={2:F3}%",eq,ep,er);
 if(sol==alt){
 if(i==3)Gate(Math.Abs(eq)<1&&Math.Abs(ep)<2.5&&Math.Abs(er)<1.1,key+" corrected");
 if(i==2)Gate(Math.Abs(eq)<3&&Math.Abs(ep)<5,key+" layered");
 if(i==6)Gate(Math.Abs(eq)<8&&Math.Abs(ep)<8&&Math.Abs(eq)<.9*Math.Abs(Err(-1000*r.Duty,q))&&Math.Abs(ep)<.9*Math.Abs(Err(1000*r.Drop,p)),key+" turbulent improvement");
 if(i>=7)Gate(Math.Abs(ep)<5&&Math.Abs(drop-p)<1&&Math.Abs(eq)<2,key+" gravity magnitude");
                    if(i==8)Gate(Math.Abs((pModel-drop)-(pDown-p))<1&&Math.Abs((qModel-duty)-(qDown-q))<.04,key+" gravity increment");
                    if(i==7){
 qDown=q;pDown=p;qModel=duty;pModel=drop;
 double ri=sol.Nodes.Max(v=>v.Richardson);
 Gate(ri>=.15&&ri<=1.2&&sol.Notes.Any(n=>n.Contains("Ri_max")),key+" Ri");
 }
 if(i==8)Gate((qDown-q)*(qModel-duty)>0&&(pDown-p)*(pModel-drop)>0,key+" gravity direction");
 }else if(i>=6)Console.WriteLine("Uncorrected reference, gravity disabled");

 else Gate(Math.Abs(eq)<(i==2||i==4?30:15)&&Math.Abs(ep)<(i==5?20:i==2||i==4?30:12),key+" 1D envelope");
 }
 if(i==6)Gate(y[t]<313.15,key+" pseudocritical crossing");
 if(i==2)Gate(y[t]<313.15&&Math.Abs(y[t]-305)<5,key+" CO2 outlet");
 if(i==3){
 double sum=0;
 for(int k=40;k<90;k++){
 double den=Interp(tab,a[k][t],1),mu=Interp(tab,a[k][t],3);
 sum+=2*den*dh*dh*(a[k][8]-a[k+1][8]-(a[k+1][11]-a[k][11])/A)/(s.Length/100*(s.Flow/A)*mu);
 }
 shape.Add(s.Diameter/s.Height,Po(s),NuT(s),NuH(s),sum/50);
 }
 double meanNu=0;
 for(int k=0;k<a.Length;k++){
 var v=a[k];double z=v[3];int lo=Math.Max(0,k-1),hi=Math.Min(100,k+1);
 double scale=dh/(Interp(tab,v[t],4)*(v[t]-v[9]));
 double nuH=s.Flow*(a[lo][5]/a[lo][4]-a[hi][5]/a[hi][4])/(per*(a[hi][3]-a[lo][3]))*scale;
 double nu=grad?v[19]*scale:nuH;
 if(k>=50&&k<=85)meanNu+=nu/36;
 double fr=0,ac=0;for(int l=0;l<s.Cells;l++){double f=Math.Max(0,Math.Min(1,z/s.Length*s.Cells-l));fr+=f*r.Nodes[l].Friction*1000;ac+=f*r.Nodes[l].Accel*1000;}
 profiles.Add(key,z,v[6],v[7],At(r,z,u=>u.State.T),v[9],At(r,z,u=>u.Wall),x[8]-v[8],At(r,z,u=>(s.Pressure-u.State.P)*1000),k==0?null:(object)nu,At(r,z,u=>u.Htc*dh/u.State.Conductivity),v[12],v[13],alt==null?null:(object)At(alt,z,u=>u.State.T),alt==null?null:(object)At(alt,z,u=>(s.Pressure-u.State.P-alt.ReferenceHead*u.Z/s.Length)*1000),(v[11]-x[11])/A,fr,ac,k==0?null:(object)nuH,alt==null?null:(object)At(alt,z,u=>u.Wall),alt==null?null:(object)At(alt,z,u=>u.Htc*dh/u.State.Conductivity));
 }
 var left=a[50];var right=a[85];
 double zl=left[3],zr=right[3],fq=s.Flow*(left[5]/left[4]-right[5]/right[4]),fp=left[8]-right[8];
 zone.Add(key,"COMSOL",zl,zr,fq,null,fp,null,meanNu,null);
 if(i==1||i==5)Gate(Math.Abs(Err(meanNu,3.66))<10,key+" downstream Nu");
 foreach(var sol in new[]{r,alt}){
 if(sol==null)continue;
 double qq=s.Flow*1000*(At(sol,zl,u=>u.State.H)-At(sol,zr,u=>u.State.H));
 double pp=1000*(At(sol,zl,u=>u.State.P)-At(sol,zr,u=>u.State.P)-sol.ReferenceHead*(zr-zl)/s.Length);
 double nn=Enumerable.Range(50,36).Average(k=>At(sol,a[k][3],u=>u.Htc*dh/u.State.Conductivity));
 zone.Add(key,sol==r?"ThermoLab":altName,zl,zr,qq,Err(qq,fq),pp,Err(pp,fp),nn,Err(nn,meanNu));
 if(i==1||i==5){
 // A local correlation check must use the same inlet state at z/L = 0.5.
 // Retain the independent full-length prediction and its accumulated mismatch.
 var sub=Spec(id);
 sub.Length=zr-zl;sub.Pressure=s.Pressure+left[8]/1000;
 sub.Enthalpy=left[5]/left[4]/1000;
 var local=new TubeExchangerSolver(sub).Run(CancellationToken.None);
 double localQ=-1000*local.Duty,localP=1000*local.Drop;
 double eqLocal=Err(localQ,fq),epLocal=Err(localP,fp),eqFull=Err(qq,fq);
 string flag=Math.Abs(eqFull)<20?"范围内":"超过 20%";
 developed.Add(key,local.Nodes[0].State.T,sub.Enthalpy,sub.Pressure,fq,localQ,eqLocal,fp,localP,epLocal,eqFull,flag);
 Console.WriteLine("{0} downstream matched Q={1:F3}% P={2:F3}% cumulative Q={3:F3}% {4}",key,eqLocal,epLocal,eqFull,Math.Abs(eqFull)<20?"":"WARNING: accumulated error above 20%");
 Gate(Math.Abs(eqLocal)<20&&Math.Abs(epLocal)<12&&Math.Abs(Err(pp,fp))<12,key+" developed heat/pressure");
 }
 }
 }}
 if(fails.Count==0)gate.Add("PASS","");foreach(string msg in fails)gate.Add("FAIL",msg);
 ReportExporter.ExportWorkbook("results/COMSOL_vs_ThermoLab_Validation.xlsx",tabs);
 File.WriteAllText("results/report.json",js.Serialize(tabs.Select(z=>new {name=z.Key,header=z.Value.Header,rows=z.Value.Rows})));
 foreach(var f in fails)Console.WriteLine("FAIL "+f);
 return fails.Count>0?3:0;
 }
 }
}
