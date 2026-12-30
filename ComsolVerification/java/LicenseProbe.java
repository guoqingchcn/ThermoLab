import com.comsol.model.*;
import com.comsol.model.util.*;
import java.io.*;
import java.util.Arrays;
public class LicenseProbe {
 static String dir="D:/Codex/REFPROP/ComsolVerification/results/";
 static void log(String s){ModelUtil.serverLog("CV "+s);}



 public static void main(String[] a)throws Exception{
 boolean ok=false,t=false; String kind="";
 try{
 Model m=ModelUtil.create("Probe");m.component().create("c",true);
 var c=m.component("c");var g=c.geom().create("g",2);g.axisymmetric(true);
 for(int i=0;i<2;i++){var f=g.create("a"+i,"Rectangle");f.set("size",new double[]{.001,.01});f.set("pos",new double[]{i*.001,0});}g.run();
 var s=c.physics().create("spf","LaminarFlow","g");s.selection().set(1);
 var h=c.physics().create("ht","HeatTransfer","g");
 log(Arrays.toString(s.prop().tags())+" "+Arrays.toString(h.feature().tags()));
 
 var in=s.create("in","InletBoundary",1);in.selection().set(2);in.set("U0in","0.02[m/s]");
 s.create("out","OutletBoundary",1).selection().set(3);
 var fl=h.create("fl","FluidHeatTransferModel",2);fl.selection().set(1);
 h.create("ti","TemperatureBoundary",1).selection().set(2);h.feature("ti").set("T0","310[K]");
 h.create("out","ConvectiveOutflow",1).selection().set(3);
 var q=h.create("q","HeatFluxBoundary",1);q.selection().set(7);q.set("q0_input","100[W/m^2/K]*(293[K]-T)");
 var mat=c.material().create("mat","Common").propertyGroup("def");
 mat.set("density","1000[kg/m^3]");mat.set("dynamicviscosity","0.001[Pa*s]");mat.set("heatcapacity","4200[J/kg/K]");mat.set("thermalconductivity","1[W/m/K]");mat.set("ratioofspecificheat","1");
 var n=c.multiphysics().create("nitf","NonIsothermalFlow",2);
 c.mesh().create("mesh").autoMeshSize(5);
 m.study().create("study").create("stat","Stationary");m.study("study").run();log("Core solved");var a1=m.result().numerical().create("a1","Interp");a1.set("expr",new String[]{"w","p","T"});a1.set("coord",new double[][]{{0.0005,0.0002},{0.001,0.002}});var data=a1.getData();log(Arrays.deepToString(data));ok=data[0][0][0]>0&&data[2][0][0]>293&&Double.isFinite(data[1][0][0]);
 }catch(Throwable e){log(e.toString());for(StackTraceElement x:e.getStackTrace())if(x.toString().contains("LicenseProbe"))log(x.toString());}
 for(String id:new String[]{"TurbulentFlowkeps","TurbulentFlowkEpsilon","TurbulentFlowKEpsilon","TurbulentFlowLowRekEpsilon"})try{
 Model b=ModelUtil.create("Turb");b.component().create("c",true);b.component("c").geom().create("g",2);var s=b.component("c").physics().create("spf",id,"g");t=true;kind=id;log("created "+id);break;}catch(Throwable e){log(id+" "+e);}
 log("{\"coreSolved\":"+ok+",\"turbulence\":"+t+",\"interface\":\""+kind+"\",\"version\":\""+ModelUtil.getComsolVersion()+"\"}");
 if(!ok)throw new Exception("core solve failed");
 }
}
