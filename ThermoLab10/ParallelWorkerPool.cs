using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace RefpropQuery
{
    // One request block at a time per pipe. The receiver consumes the entire
    // request before writing anything so large strings cannot deadlock the pipes.
    internal static class ParallelWorkerPool
    {
        const int Block=24;
        internal static string Executable {get{string root=AppDomain.CurrentDomain.BaseDirectory;
            return Path.Combine(root,"ThermoLab10.exe");}}
        internal static int Degree {get{return Math.Min(4,Math.Max(2,Environment.ProcessorCount));}}

        static void Send(BinaryWriter w,StatePoint s){
            w.Write(s.T);w.Write(s.P);w.Write(s.D);w.Write(s.U);w.Write(s.H);w.Write(s.S);
            w.Write(s.Cv);w.Write(s.Cp);w.Write(s.W);w.Write(s.Q);w.Write(s.M);
            w.Write(s.Viscosity);w.Write(s.Conductivity);w.Write(s.Surface);
            w.Write(s.JT);w.Write(s.KappaT);w.Write(s.Beta);w.Write(s.IsentropicK);
            w.Write(s.Warnings.Count);
            foreach(string note in s.Warnings)w.Write(note);
        }
        static StatePoint Receive(BinaryReader b){
            var s=new StatePoint{T=b.ReadDouble(),P=b.ReadDouble(),D=b.ReadDouble(),U=b.ReadDouble(),
                H=b.ReadDouble(),S=b.ReadDouble(),Cv=b.ReadDouble(),Cp=b.ReadDouble(),W=b.ReadDouble(),
                Q=b.ReadDouble(),M=b.ReadDouble(),Viscosity=b.ReadDouble(),Conductivity=b.ReadDouble(),Surface=b.ReadDouble(),
                JT=b.ReadDouble(),KappaT=b.ReadDouble(),Beta=b.ReadDouble(),IsentropicK=b.ReadDouble()};
            int n=b.ReadInt32();
            for(int i=0;i<n;i++)s.Warnings.Add(b.ReadString());
            return s;
        }
        internal static int Worker(){
            try{
                using(var input=new BinaryReader(new BufferedStream(Console.OpenStandardInput())))
                using(var output=new BinaryWriter(new BufferedStream(Console.OpenStandardOutput()))){
                    while(true){
                        int n=input.ReadInt32();
                        if(n==0)return 0;
                        if(n<0||n>Block)return 2;
                        string pair=input.ReadString();
                        RefpropNative.ReferenceState=input.ReadString();
                        string splineFile=input.ReadString();
                        var rows=new Sample[n];
                        for(int i=0;i<n;i++)rows[i]=new Sample{Fluid=new Fluid{FileName=input.ReadString()},A=input.ReadDouble(),B=input.ReadDouble()};
                        foreach(var s in rows){
                            if(s.Fluid.FileName==splineFile&&RefpropNative.ActiveSpline!=splineFile)RefpropNative.Limits(splineFile);
                            s.Run(pair);
                            output.Write(s.Error==null);
                            if(s.Error!=null)output.Write(s.Error);else Send(output,s.State);
                        }
                        output.Flush();
                    }
                }
            }catch(EndOfStreamException){return 0;}catch(IOException){return 1;}
        }
        static void Stop(Process p){
            try{if(!p.HasExited)p.Kill();}
            catch(InvalidOperationException){}
            catch(System.ComponentModel.Win32Exception){if(!p.HasExited)throw;}
        }
        internal static void Run(IList<Sample> rows,string pair,CancellationToken token,Action<int> progress=null,
            Action<int> started=null,bool parallel=true){
            token.ThrowIfCancellationRequested();
            if(!parallel||rows.Count<500){
                for(int i=0;i<rows.Count;i++){
                    token.ThrowIfCancellationRequested();rows[i].Run(pair);
                    if(progress!=null)progress(i+1);
                }
                return;
            }
            int done=0;
            object sync=new object();
            int degree=Degree;
            using(var group=CancellationTokenSource.CreateLinkedTokenSource(token)){
                try{
                    Parallel.For(0,degree,new ParallelOptions{MaxDegreeOfParallelism=degree,CancellationToken=group.Token},index=>{
                        var info=new ProcessStartInfo(Executable,"/worker"){UseShellExecute=false,CreateNoWindow=true,
                            RedirectStandardInput=true,RedirectStandardOutput=true};
                        using(var p=Process.Start(info)){
                            try{
                                using(group.Token.Register(()=>Stop(p))){
                                    if(started!=null)lock(sync)started(p.Id);
                                    var writer=new BinaryWriter(new BufferedStream(p.StandardInput.BaseStream));
                                    var reader=new BinaryReader(new BufferedStream(p.StandardOutput.BaseStream));
                                    int end=(int)((long)rows.Count*(index+1)/degree);
                                    for(int pos=(int)((long)rows.Count*index/degree);pos<end;pos+=Block){
                                        group.Token.ThrowIfCancellationRequested();
                                        int count=Math.Min(Block,end-pos);
                                        var work=new List<Sample>(count);
                                        for(int i=0;i<count;i++)if(rows[pos+i].Error==null)work.Add(rows[pos+i]);
                                        if(work.Count>0){
                                            writer.Write(work.Count);writer.Write(pair);writer.Write(RefpropNative.ReferenceState);
                                            writer.Write(RefpropNative.ActiveSpline);
                                            foreach(var s in work){writer.Write(s.Fluid.FileName);writer.Write(s.A);writer.Write(s.B);}
                                            writer.Flush();
                                            foreach(var s in work){
                                                if(reader.ReadBoolean())s.State=Receive(reader);
                                                else s.Error=reader.ReadString();
                                            }
                                        }
                                        lock(sync){done+=count;if(progress!=null)progress(done);}
                                    }
                                    writer.Write(0);writer.Flush();
                                    if(!p.WaitForExit(3000)||p.ExitCode!=0)throw new IOException("计算子进程异常退出。");
                                }
                            }catch{group.Cancel();throw;}
                            finally{Stop(p);p.WaitForExit();}
                        }
                    });
                }catch(AggregateException e){token.ThrowIfCancellationRequested();throw e.Flatten().InnerExceptions[0];}
            }
        }
    }
}
