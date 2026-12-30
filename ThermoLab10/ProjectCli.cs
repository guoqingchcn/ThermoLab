using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace RefpropQuery
{
    internal sealed class LabProject
    {
        public int Version;
        public FlowsheetNetwork Network;
        public int NetworkKind=4;
        public string Code,Group,Units;
        public bool Multi;
        public double Atmosphere;
        public int Precision;
        public CycleSpec Cycle;
        public string ReferenceState="DEF",AdvCode="R134A";
        public AdvCycleSpec AdvCycle=new AdvCycleSpec();
        public List<Recipe> Recipes;
        public List<Pin> Pins;
        internal static LabProject Capture(Preferences p){
            return new LabProject{Version=1,ReferenceState=p.ReferenceState,Code=p.Code,Group=p.Group,Units=p.Units,Multi=p.Multi,
                Atmosphere=p.Atmosphere,Precision=p.Precision,Cycle=p.Cycle,Recipes=p.Recipes,Pins=p.Pins};
        }
        internal void Apply(Preferences p){
            p.ReferenceState=RefpropNative.ReferenceState=ReferenceState;
            p.Code=Code;p.Group=Group;p.Units=Units;p.Multi=Multi;p.Atmosphere=Atmosphere;
            p.Precision=Precision;p.Cycle=Cycle;p.Recipes=Recipes;p.Pins=Pins;
        }
        internal void Save(string path){ProjectCli.Json(path,this);}
        internal static LabProject Open(string path){
            var v=ProjectCli.Read<LabProject>(path);
            if(v==null||v.Version!=1||v.Recipes==null||v.Pins==null||v.Cycle==null||v.Group==null||v.Units==null||
                !(v.Atmosphere>0&&Number.Valid(v.Atmosphere))||v.Precision<3||v.Precision>15)
                throw new InvalidDataException("工程格式或版本无效。");
            v.Cycle.Validate();
            if(v.AdvCycle==null)v.AdvCycle=new AdvCycleSpec();
            if(!RefpropNative.References.Contains(v.ReferenceState)||!Enum.IsDefined(typeof(Topology),v.AdvCycle.Kind))
                throw new InvalidDataException("参考态或高级循环构型无效。");
            v.AdvCycle.Validate();
            var ids=new HashSet<string>(RefpropNative.Catalog().Select(f=>Path.GetFileNameWithoutExtension(f).ToUpperInvariant()));
            foreach(var r in v.Recipes){
                if(r==null||string.IsNullOrWhiteSpace(r.Name)||r.Name.Contains(",")||ids.Any(id=>string.Equals(id,r.Name,StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidDataException("混合物名称重复或为空。");
                r.Item();
                if(r.Codes.Any(c=>!File.Exists(Path.Combine(RefpropNative.Root,"FLUIDS",c+".FLD"))))
                    throw new InvalidDataException("工程包含未知组分。");
                ids.Add(r.Name);
            }
            if(!ids.Contains(v.AdvCode)||!ids.Contains(v.Code)||!ids.Contains(v.Cycle.Code)||v.Group.Split(',').Any(s=>!ids.Contains(s))||
                v.Pins.Any(p=>p==null||!ids.Contains(p.Fluid)||string.IsNullOrWhiteSpace(p.Label)||
                !(Ui.Pairs.Contains(p.Pair)||p.Pair=="TS"||p.Pair=="HS")||!Number.Valid(p.A)||!Number.Valid(p.B)))
                throw new InvalidDataException("工质或标记点不可用。");
            if(v.Network!=null){
                if(v.NetworkKind<0||v.NetworkKind>4)throw new InvalidDataException("网络类型无效。");
                QueryForm.ValidateNetwork(v.Network,Fluid.Read().Concat(v.Recipes.Select(r=>r.Item())),v.ReferenceState);
            }
            return v;
        }
    }

    internal static class ProjectCli
    {
        static JavaScriptSerializer Serializer(){return new JavaScriptSerializer{MaxJsonLength=64000000,RecursionLimit=32};}
        internal static T Read<T>(string path){return Serializer().Deserialize<T>(File.ReadAllText(path,new UTF8Encoding(false,true)));}
        internal static void Json(string path,object value){
            var bytes=new UTF8Encoding(false).GetBytes(Serializer().Serialize(value));
            ReportExporter.Atomic(path,s=>s.Write(bytes,0,bytes.Length));
        }
        static Fluid Find(string code){
            string file=RefpropNative.Catalog().FirstOrDefault(s=>string.Equals(s,code,StringComparison.OrdinalIgnoreCase)||
                string.Equals(Path.GetFileNameWithoutExtension(s),code,StringComparison.OrdinalIgnoreCase));
            if(file==null)throw new ArgumentException("未知工质 "+code);
            return new Fluid{FileName=file,Code=Path.GetFileNameWithoutExtension(file).ToUpperInvariant()};
        }
        static readonly string[] Fields={"Fluid","Pair","A","B","T","P","D","H","S","U","Q","M","Cp","Cv","W","Viscosity","Conductivity","Surface","Phase","Warnings","JT","KappaT","Beta","IsentropicK","PhaseCode","SolidMarginK","SolidRisk","Metastable"};
        static object[] Values(Sample sample,string pair,bool strictSolid){
            var s=sample.State;
            double margin;
            string risk=RefpropNative.FreezeCheck(sample.Fluid.FileName,s.T,s.P,out margin);
            if(strictSolid&&margin<0)throw new InvalidDataException(risk);
            return new object[]{sample.Fluid.Code,pair,sample.A,sample.B,s.T,s.P,s.D,s.H,s.S,s.U,s.Q>=0&&s.Q<=1?(object)s.Q:null,s.M,s.Cp,s.Cv,s.W,
                s.Viscosity,s.Conductivity,s.Surface,s.Phase,string.Join(" ",s.Warnings),s.JT,s.KappaT,s.Beta,s.IsentropicK,s.Q,margin,risk,margin<0};
        }
        static void Output(string path,List<Sample> rows,string pair,bool single,bool strictSolid){
            ParallelWorkerPool.Run(rows,pair,CancellationToken.None);
            int fail=rows.FindIndex(s=>s.Error!=null);
            if(fail>=0)throw new InvalidDataException("数据行 "+(fail+1).ToString(Number.Inv)+"  "+rows[fail].Error);
            string ext=Path.GetExtension(path).ToLowerInvariant();
            if(ext==".json"){
                var points=rows.Select(s=>Fields.Zip(Values(s,pair,strictSolid),(key,value)=>new{key,value})
                    .ToDictionary(t=>t.key,t=>t.value is double&&!Number.Valid((double)t.value)?null:t.value)).ToArray();
                Json(path,single&&points.Length==1?(object)points[0]:points);
            }else if(ext==".xlsx"||ext==".csv"){
                var sheet=new Sheet(Fields);
                foreach(var s in rows)sheet.Add(Values(s,pair,strictSolid));
                Files.Export(path,sheet);
            }else throw new ArgumentException("输出格式应为 .json、.csv 或 .xlsx。");
        }
        internal static int Run(string[] args){
            try{
                Thread.CurrentThread.CurrentCulture=Number.Inv;
                if(args.Length<2||args.Length%2!=0)throw new ArgumentException("用法  /cli point|batch|cycle|network --参数 值");
                var options=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
                string op=args[1].ToLowerInvariant();
                string[] keys=op=="network"?new[]{"--spec","--out"}:op=="cycle"?new[]{"--spec","--out","--pdf"}:op=="point"?new[]{"--fluid","--solid","--pair","--a","--b","--out"}:
                    op=="batch"?new[]{"--fluid","--solid","--pair","--in","--out"}:new string[0];
                for(int i=2;i<args.Length;i+=2){
                    if(!keys.Contains(args[i],StringComparer.OrdinalIgnoreCase))throw new ArgumentException("未知参数 "+args[i]);
                    options.Add(args[i],args[i+1]);
                }
                Func<string,string> get=k=>{
                    string v;
                    if(!options.TryGetValue("--"+k,out v)||string.IsNullOrWhiteSpace(v))throw new ArgumentException("缺少 --"+k);
                    return v;
                };
                string output=get("out");
                if(op=="network"){
                    var path=get("spec");
                    if(!output.EndsWith(".xlsx",StringComparison.OrdinalIgnoreCase))
                        throw new ArgumentException("网络报告需要 .xlsx 文件。");
                    var project=path.EndsWith(".tlab",StringComparison.OrdinalIgnoreCase)?LabProject.Open(path):null;
                    var model=project==null?Read<FlowsheetNetwork>(path):project.Network;
                    if(model==null)throw new InvalidDataException("缺少拓扑网络。");
                    IEnumerable<Fluid> fluids=Fluid.Read();
                    if(project!=null)fluids=fluids.Concat(project.Recipes.Select(r=>r.Item()));
                    QueryForm.ValidateNetwork(model,fluids,model.Reference);
                    RefpropNative.ReferenceState=model.Reference;
                    QueryForm.NetworkWorkbook(output,new NetworkSolver(model,CancellationToken.None).Solve());
                }else if(op=="cycle"){
                    if(!output.EndsWith(".xlsx",StringComparison.OrdinalIgnoreCase))throw new ArgumentException("循环报告需要 .xlsx 文件。");
                    CycleSpec spec;
                    Fluid fluid;
                    if(get("spec").EndsWith(".tlab",StringComparison.OrdinalIgnoreCase)){
                        var project=LabProject.Open(get("spec"));spec=project.Cycle;RefpropNative.ReferenceState=project.ReferenceState;
                        fluid=Fluid.Read().Concat(project.Recipes.Select(r=>r.Item())).FirstOrDefault(f=>f.Code==spec.Code);
                    }else{
                        spec=Read<CycleSpec>(get("spec"));
                        if(spec==null)throw new InvalidDataException("循环参数为空。");
                        string target=Find(spec.Code).FileName;
                        fluid=Fluid.Read().FirstOrDefault(f=>string.Equals(f.FileName,target,StringComparison.OrdinalIgnoreCase));
                    }
                    if(fluid==null)throw new ArgumentException("未知循环工质。");
                    spec.Code=fluid.Code;
                    var v=new CycleSolver(fluid.FileName,CancellationToken.None).Run(spec,true);
                    var sheets=ReportExporter.CycleSheets(v,fluid,null);
                    if(options.ContainsKey("--pdf")){
                        string pdf=get("pdf");
                        if(!pdf.EndsWith(".pdf",StringComparison.OrdinalIgnoreCase))throw new ArgumentException("需要 PDF 文件名。");
                        ReportExporter.CyclePdf(pdf,v,sheets);
                    }
                    ReportExporter.ExportWorkbook(output,sheets);
                }else{
                    string pair=get("pair").ToUpperInvariant();
                    var f=Find(get("fluid"));
                    var rows=new List<Sample>();
                    if(op=="point"){
                        var a=get("a").Split(',');var b=get("b").Split(',');
                        if(a.Length!=b.Length&&a.Length!=1&&b.Length!=1)throw new ArgumentException("列表长度不一致。");
                        for(int i=0;i<Math.Max(a.Length,b.Length);i++)rows.Add(new Sample{Fluid=f,
                            A=Number.Parse(a[i%a.Length],"a"),B=Number.Parse(b[i%b.Length],"b")});
                    }else{
                        var data=Files.Import(get("in"),null);
                        for(int i=0;i<data.Count;i++){
                            var row=data[i];
                            if(row.Length<2)throw new InvalidDataException("输入文件至少需要两列。");
                            double x,y;
                            if(i==0&&!Number.Try(row[0],out x)&&!Number.Try(row[1],out y))continue;
                            rows.Add(new Sample{Fluid=f,A=Number.Parse(row[0],"A"),B=Number.Parse(row[1],"B")});
                        }
                        if(rows.Count==0)throw new InvalidDataException("输入没有数据行。");
                    }
                    string solid;
                if(!options.TryGetValue("--solid",out solid))solid="strict";
                if(solid!="strict"&&solid!="research")throw new ArgumentException("--solid strict|research");
                Output(output,rows,pair,op=="point",solid=="strict");
                }
                return 0;
            }catch(Exception ex){Console.Error.WriteLine("ThermoLab  "+ex.GetBaseException().Message);return 1;}
        }
    }

    internal sealed partial class QueryForm
    {
        internal readonly ToolStripMenuItem saveNetwork=new ToolStripMenuItem("工程包含当前网络"){Checked=true,CheckOnClick=true};
        void ProjectMenu(){
            var menu=Locale.Menu();
            menu.Items.Add(saveNetwork);
            menu.Opening+=delegate{
                saveNetwork.Enabled=netDraft!=null;
                saveNetwork.Text=Locale.T(netDraft==null?"尚未创建网络":netDraft.Reference==prefs.ReferenceState?"工程包含当前网络":"工程包含当前网络（参考态不同）");
            };
            menu.Items.Add("保存工程…",null,delegate{ProjectDialog(true);});
            menu.Items.Add("打开工程…",null,delegate{ProjectDialog(false);});
            var b=projectButton=Ui.B(header,"工程 ▾",0,0,72,delegate{},false,32);
            b.Click+=delegate{if(!busy)menu.Show(b,0,b.Height);};
            b.Disposed+=delegate{menu.Dispose();};
        }
        void ProjectDialog(bool save){
            try{
                using(FileDialog d=save?(FileDialog)new SaveFileDialog():new OpenFileDialog()){
                    d.Filter=Locale.T("ThermoLab 工程|*.tlab");d.DefaultExt="tlab";
                    if(d.ShowDialog(this)!=DialogResult.OK)return;
                    if(save){
                        var project=CaptureProject();
                        if(netDraft!=null&&saveNetwork.Checked&&project.Network==null){
                            Status("尚未保存。请先切回网络参考态 "+netDraft.Reference+"，或在工程菜单取消包含当前网络。",true);
                            return;
                        }
                        project.Save(d.FileName);
                    }else RestoreProject(LabProject.Open(d.FileName));
                    Status((save?"已保存工程    ":projectHint+"  已打开工程    ")+d.FileName);
                }
            }catch(Exception e){Status(e.Message,true);}
        }
        internal LabProject CaptureProject(){
            var p=LabProject.Capture(prefs);
            p.Cycle=ReadCycle();if(!MapsEnabled)p.Cycle.Fast=cycleInput.Fast;p.Code=fluid.Code;p.Group=Codes();
            p.Units=props.Encode();p.Multi=batchMulti.Checked;
            p.AdvCycle=ReadAdvanced();p.AdvCode=advFluid.Code;
            if(saveNetwork.Checked&&netDraft!=null&&netDraft.Reference==p.ReferenceState){
                ReadNetwork();ValidateNetwork(netDraft,all,p.ReferenceState);
                p.Network=netDraft.Copy();p.NetworkKind=networkKind.SelectedIndex;
            }
            return p;
        }
        void ClearDependentResults(){
            for(int i=0;i<tables.Length;i++)InvalidateDesign(i);
            lastCascade=lastFlash=null;chargeSource=null;
            foreach(var item in dynamics)InvalidateDynamics(item);
        }
        void RestoreAdvanced(LabProject p){
            advFluid=FindFluid(p.AdvCode);
            design=p.AdvCycle.Copy();
            int k=(int)design.Kind;
            settingAdvanced=true;
            try{
                advKind.SelectedIndex=k;advAuto.Checked=design.Optimize;ConfigureAdvanced();
                double[] values={design.Evap,k==1?design.Outlet:design.Cond,design.SH,
                    k==1?(design.High>0?design.High:9000):design.SC,
                    k==0?design.Effect:k==1?design.CC:design.MidFactor,design.Capacity};
                for(int i=0;i<values.Length;i++)advBoxes[i].Text=values[i].ToString("R",Number.Inv);
            }finally{settingAdvanced=false;}
            ClearAdvanced();
        }
        internal void RestoreProject(LabProject p){
            ClearDependentResults();
            foreach(var old in all.Where(f=>f.Custom).ToArray())ReplaceRecipeReferences(old);
            all.RemoveAll(f=>f.Custom);
            all.AddRange(p.Recipes.Select(r=>r.Item()));
            p.Apply(prefs);RefreshRecipes();RestoreAdvanced(p);
            fluid=FindFluid(p.Code);group=GroupFrom(p.Group);
            cycleFluid=FindFluid(p.Cycle.Code);LoadCycle(p.Cycle);
            batchMulti.Checked=p.Multi;
            ClearPoints();ClearSat();InvalidateBatch();
            diagram=null;phaseTable=null;lastFluid=null;
            ChangeUnits(()=>props.Set(p.Units,p.Atmosphere));
            RestoreNetwork(p.Network,p.NetworkKind);
            if(p.Network!=null)saveNetwork.Checked=true;
            ProjectNotice(p);
            Info();ProFluidChanged();Go(page);if(projectHint!="")Status(projectHint);
            if(page==13&&p.Network!=null&&!busy)RunNetwork();
        }
    }
}


